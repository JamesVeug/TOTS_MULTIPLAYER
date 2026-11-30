using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Audio;
using TotS.Items;
using TotS.UI;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// What a storage action asks or did (backlog G-15, the data of a <see cref="WorldActionKind.StorageMove"/>): items moved
/// from one of the game's inventories to another, at least one of them the household's, or thrown away from a household one.
/// <code>
/// [format: byte = 1][op: byte][from: string][to: string][name: string]
/// [count: int32]([item ID: uint64])...
/// [record count: int32]([item ID: uint64][item type: string][length: int32][Item.WriteSaveGame bytes])...
/// </code>
/// A request carries the records of items that leave a player's own inventory (the host may not have them yet); a result
/// carries the records of every item moved, so every game can show them where they went.
/// </summary>
public sealed class StorageMove
{
    private const byte Format = 1;

    public enum Op : byte
    {
        /// <summary>From one inventory to another (the storage screen's transfer, <c>InventoryManager.Transfer</c>).</summary>
        Move = 1,

        /// <summary>Thrown away from a household inventory (the storage screen's trash).</summary>
        Trash = 2,

        /// <summary>
        /// New items put into a household inventory by a reward (A-05: a letter's attachment, a giver's reward): made on the
        /// requester's game (its ID range), which has put them there already. <see cref="From"/> is empty.
        /// </summary>
        Add = 3,

        /// <summary>
        /// Taken out of a household inventory by the story (A-01: a hand-in at a villager, a quest's cost, a swap for a
        /// decoration): the requester's game has done it already, told and not asked. Every other game takes them out of its
        /// copy and destroys them (they are in no inventory any more). <see cref="To"/> is empty.
        /// </summary>
        Taken = 4,
    }

    public Op Kind = Op.Move;
    public string From = "";
    public string To = "";

    /// <summary>The items' type, for logs ("Carrot").</summary>
    public string Name = "";

    public readonly List<ulong> Ids = new List<ulong>();
    public readonly List<AreaState.ItemRecord> Records = new List<AreaState.ItemRecord>();

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write((byte)Kind);
            writer.Write(From ?? "");
            writer.Write(To ?? "");
            writer.Write(Name ?? "");
            writer.Write(Ids.Count);
            foreach (ulong id in Ids)
            {
                writer.Write(id);
            }

            writer.Write(Records.Count);
            foreach (AreaState.ItemRecord record in Records)
            {
                writer.Write(record.ID);
                writer.Write(record.Type ?? "");
                writer.Write(record.Data.Length);
                writer.Write(record.Data);
            }
        }

        return stream.ToArray();
    }

    public static StorageMove Deserialize(byte[] bytes)
    {
        bytes ??= Array.Empty<byte>();
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"storage move format {format}, this version reads {Format}");
        }

        StorageMove move = new StorageMove
        {
            Kind = (Op)reader.ReadByte(),
            From = reader.ReadString(),
            To = reader.ReadString(),
            Name = reader.ReadString(),
        };

        int count = reader.ReadInt32();
        if (count < 0 || count > bytes.Length)
        {
            throw new InvalidDataException($"{count} items in {bytes.Length} bytes");
        }

        for (int i = 0; i < count; i++)
        {
            move.Ids.Add(reader.ReadUInt64());
        }

        int records = reader.ReadInt32();
        if (records < 0 || records > bytes.Length)
        {
            throw new InvalidDataException($"{records} item records in {bytes.Length} bytes");
        }

        for (int i = 0; i < records; i++)
        {
            ulong id = reader.ReadUInt64();
            string type = reader.ReadString();
            int length = reader.ReadInt32();
            if (length < 0 || length > bytes.Length)
            {
                throw new InvalidDataException($"item record {id} of {length} bytes");
            }

            move.Records.Add(new AreaState.ItemRecord(id, type, reader.ReadBytes(length)));
        }

        return move;
    }

    /// <summary>A copy for the result: the same move, with the items the authority actually moved and their records.</summary>
    public StorageMove Done(IEnumerable<ulong> ids, bool withRecords)
    {
        StorageMove done = new StorageMove { Kind = Kind, From = From, To = To, Name = Name };
        done.Ids.AddRange(ids);
        if (withRecords)
        {
            foreach (ulong id in done.Ids)
            {
                if (AreaState.TryMakeItemRecord(id, out AreaState.ItemRecord record))
                {
                    done.Records.Add(record);
                }
            }
        }

        return done;
    }

    public override string ToString() =>
        Kind == Op.Trash ? $"{Ids.Count} {Name} thrown away from the {From}" :
        Kind == Op.Taken ? $"{Ids.Count} {Name} taken from the {From} by the story" :
        Kind == Op.Add ? $"{Ids.Count} new {Name} into the {To}" : $"{Ids.Count} {Name} from the {From} to the {To}";
}

/// <summary>
/// The household's inventories in a shared world (backlog G-15), a <see cref="IWorldActionHandler"/> of a global action:
/// the storage, pantry, chicken trough and every other inventory of the game that is not a player's own
/// (<see cref="PlayerInventory.Keys"/>) belong to the household, which is the host's world, so the host decides every change
/// to them. A client's move is a request the host checks against what is still there; the first request to reach the host
/// wins.
/// <list type="bullet">
/// <item><b>On the host</b> the game's own <c>InventoryManager.Transfer</c> (and the storage screen's trash) runs as always
/// and is announced (<c>InventoryManager_Patches</c>, <c>Inventory_Patches</c>).</item>
/// <item><b>On a client</b> it asks instead and changes nothing (<see cref="RequestMoves"/>). The host moves the items in its
/// own inventories, and keeps that player's mirror (G-14) in step: an item put into the household leaves the player's
/// record (not destroyed: the same item, under the same ID, is now in the household), an item taken out enters it. The
/// requester then runs the game's own <c>Transfer</c> (<see cref="Grant"/>), and every other game repeats the household's
/// half (<see cref="ApplyResult"/>).</item>
/// <item>A refusal plays the storage screen's own failed-transfer sound.</item>
/// </list>
/// </summary>
public sealed class StorageMoveHandler : IWorldActionHandler, IWorldActionLateGrant
{
    /// <summary>The area name a storage action carries, for logs (its key is empty: a global action).</summary>
    public const string AreaName = "the household";

    /// <summary>What the requester's game remembers about its move until the answer comes.</summary>
    private sealed class MoveContext
    {
        public StorageMove Move;
    }

    /// <summary>The host's own move, as it was before the game's code ran.</summary>
    public sealed class OwnMoves
    {
        public string To;
        public readonly List<(string from, List<ulong> ids, string name)> Groups = new List<(string, List<ulong>, string)>();
    }

    // While the requester's game runs the game's own code for a granted move
    private static bool s_Granting;

    public WorldActionKind Kind => WorldActionKind.StorageMove;

    /// <summary>True while this mod runs the game's own code to carry out a granted move here.</summary>
    public static bool Granting => s_Granting;

    /// <summary>True while the storage screen's trash runs (<c>StorageUIScreen.ConfirmStorageTrash</c>).</summary>
    public static bool InScreenTrash { get; set; }

    // ---- counts for the status
    public static int Requested { get; private set; }
    public static int GrantedHere { get; private set; }
    /// <summary>Answers that came after this game had given up on them, acted on late (BUG-89).</summary>
    public static int GrantedLate { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int AppliedFromOthers { get; private set; }
    public static int MirrorItemsLeftOut { get; private set; }

    /// <summary>The last refusal shown here: "1 Carrot from the Pantry to the Backpack: gone (...)".</summary>
    public static string LastRefusal { get; private set; } = "";

    /// <summary>The last storage action this game did, asked for or applied, for the status.</summary>
    public static string LastMove { get; private set; } = "";

    // ------------------------------------------------------------------ inventories

    private static bool TryGetManager(out GameInventoryManager manager)
    {
        return GameInventoryManager.TryGetInstance(out manager) && manager != null;
    }

    /// <summary>One of the game's own inventories by ID (the manager's list), or null.</summary>
    public static GameInventory Find(GameInventoryManager manager, string id)
    {
        if (manager == null || string.IsNullOrEmpty(id))
        {
            return null;
        }

        foreach (KeyValuePair<string, GameInventory> pair in manager.m_Inventories)
        {
            if (string.Equals(pair.Key, id, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }

    /// <summary>
    /// One of the game's own inventories that belongs to the household (storage, pantry, chicken trough, tools, ...): every
    /// inventory of the <c>InventoryManager</c> that is not a player's own. A shop's or any other inventory is neither.
    /// </summary>
    public static bool IsHousehold(GameInventoryManager manager, GameInventory inventory)
    {
        return inventory != null && !PlayerInventory.IsPersonal(inventory.ID) && Find(manager, inventory.ID) == inventory;
    }

    private static bool IsHousehold(GameInventoryManager manager, string id)
    {
        return !PlayerInventory.IsPersonal(id) && Find(manager, id) != null;
    }

    private static Item FindItem(ulong id) => ForagePickHandler.FindItem(id);

    private static string NameOf(Item item)
    {
        if (item?.ItemType == null)
        {
            return "?";
        }

        try
        {
            string name = item.ItemType.DisplayName();
            return string.IsNullOrEmpty(name) ? item.ItemType.name : name;
        }
        catch (Exception)
        {
            return item.ItemType.name;
        }
    }

    /// <summary>
    /// An open storage screen shows the change by itself (its grids follow the inventories), except its stack count
    /// ("Pantry (7/500)"), which the game sets only in its own handlers: set it again.
    /// </summary>
    private static void RefreshOpenScreen()
    {
        try
        {
            OpenScreen()?.SetCapacityText();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[StorageMove] Could not refresh the storage screen: " + e.Message);
        }
    }

    private static bool Contains(GameInventory inventory, Item item) => inventory != null && item != null && inventory.Items.Contains(item);

    /// <summary>The household inventory of this game that holds the item, or null.</summary>
    private static GameInventory HouseholdHolding(GameInventoryManager manager, Item item)
    {
        foreach (KeyValuePair<string, GameInventory> pair in manager.m_Inventories)
        {
            if (!PlayerInventory.IsPersonal(pair.Key) && pair.Value.Items.Contains(item))
            {
                return pair.Value;
            }
        }

        return null;
    }

    // ------------------------------------------------------------------ the game's side

    /// <summary>
    /// Prefix half of <c>InventoryManager.Transfer</c> in a shared world. A move that touches no household inventory runs
    /// as always. On the host (which decides the household) it runs and is announced afterwards; items that are in no
    /// inventory any more (another player took them a moment ago) are left out. On a client it is asked of the host instead,
    /// one request per inventory the items come from, and nothing moves until the answer. Returns whether the game's own
    /// Transfer should run.
    /// </summary>
    public static bool BeforeTransfer(GameInventoryManager manager, ref IEnumerable<Item> items, GameInventory to, out OwnMoves own)
    {
        own = null;
        List<Item> list = items.Where(i => i != null).ToList();
        List<(GameInventory from, List<Item> items)> groups = new List<(GameInventory, List<Item>)>();
        List<Item> nowhere = new List<Item>();
        foreach (Item item in list)
        {
            if (!manager.TryGetInventory(item, out GameInventory from))
            {
                nowhere.Add(item);
                continue;
            }

            int index = groups.FindIndex(g => g.from == from);
            if (index < 0)
            {
                groups.Add((from, new List<Item> { item }));
            }
            else
            {
                groups[index].items.Add(item);
            }
        }

        bool household = IsHousehold(manager, to) || groups.Any(g => IsHousehold(manager, g.from));
        if (!household)
        {
            return true;
        }

        // A-18c: a move with a home's store is decided by that home's decider
        string home = HomeRules.TagStore(to.ID) ?? groups.Select(g => HomeRules.TagStore(g.from.ID)).FirstOrDefault(h => h != null);
        if (HomeRules.BlocksAccess(home))
        {
            // A-18d: the home's owner has not let this player change it (a toast says so)
            PlayFailedSound();
            return false;
        }

        if (WorldActionService.IsAuthorityFor("", home))
        {
            if (nowhere.Count > 0)
            {
                // The game's Transfer would throw for an item in no inventory: a client took it out a moment ago
                Debug.Log($"[StorageMove] {nowhere.Count} {NameOf(nowhere[0])} to move to the {to.ID} are in no inventory any more (another player took them); left out.");
                list = list.Except(nowhere).ToList();
                items = list;
                if (list.Count == 0)
                {
                    PlayFailedSound();
                    return false;
                }
            }

            own = new OwnMoves { To = to.ID };
            foreach ((GameInventory from, List<Item> moved) in groups)
            {
                own.Groups.Add((from.ID, moved.Select(i => (ulong)i.ID).ToList(), NameOf(moved[0])));
            }

            return true;
        }

        foreach ((GameInventory from, List<Item> moved) in groups)
        {
            if (from == to)
            {
                continue;
            }

            StorageMove move = new StorageMove { Kind = StorageMove.Op.Move, From = from.ID, To = to.ID, Name = NameOf(moved[0]) };
            move.Ids.AddRange(moved.Select(i => (ulong)i.ID));
            if (!IsHousehold(manager, from))
            {
                AddRecords(move);
            }

            Ask(move);
        }

        return false;
    }

    /// <summary>The host's own move ran (postfix of Transfer): tells everyone what moved.</summary>
    public static void AfterOwnTransfer(OwnMoves own)
    {
        if (own == null || !TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        GameInventory to = Find(manager, own.To);
        foreach ((string from, List<ulong> ids, string name) in own.Groups)
        {
            List<ulong> moved = ids.Where(id => Contains(to, FindItem(id))).ToList();
            if (moved.Count == 0)
            {
                continue;
            }

            StorageMove done = new StorageMove { Kind = StorageMove.Op.Move, From = from, To = own.To, Name = name }.Done(moved, withRecords: true);
            Announce(done);
        }
    }

    /// <summary>
    /// Prefix half of the storage screen's trash (<c>Inventory.Remove(items, destroyItem: true)</c> inside
    /// <c>StorageUIScreen.ConfirmStorageTrash</c>) in a shared world, for a household inventory. The host throws them away
    /// and announces it (<paramref name="own"/> for the postfix); a client asks. Returns whether the game's own Remove should run.
    /// </summary>
    public static bool BeforeScreenTrash(GameInventory from, IEnumerable<Item> items, out OwnMoves own)
    {
        own = null;
        if (!TryGetManager(out GameInventoryManager manager) || !IsHousehold(manager, from))
        {
            return true;
        }

        List<Item> list = items.Where(i => i != null && Contains(from, i)).ToList();
        if (list.Count > 0 && HomeRules.BlocksAccess(HomeRules.TagStore(from.ID)))
        {
            PlayFailedSound();
            return false;
        }

        if (WorldActionService.IsAuthorityFor("", HomeRules.TagStore(from.ID)))
        {
            if (list.Count > 0)
            {
                own = new OwnMoves();
                own.Groups.Add((from.ID, list.Select(i => (ulong)i.ID).ToList(), NameOf(list[0])));
            }

            return true;
        }

        if (list.Count > 0)
        {
            StorageMove move = new StorageMove { Kind = StorageMove.Op.Trash, From = from.ID, Name = NameOf(list[0]) };
            move.Ids.AddRange(list.Select(i => (ulong)i.ID));
            Ask(move);
        }

        return false;
    }

    /// <summary>The host's own trash ran: tells everyone which items went.</summary>
    public static void AfterOwnTrash(GameInventory from, OwnMoves own)
    {
        if (own == null || own.Groups.Count == 0)
        {
            return;
        }

        (_, List<ulong> ids, string name) = own.Groups[0];
        List<ulong> gone = ids.Where(id => !Contains(from, FindItem(id))).ToList();
        if (gone.Count == 0)
        {
            return;
        }

        StorageMove done = new StorageMove { Kind = StorageMove.Op.Trash, From = from.ID, Name = name };
        done.Ids.AddRange(gone);
        Announce(done);
    }

    // ------------------------------------------------------------------ a reward's items (A-05)

    /// <summary>What every household inventory held when a reward started giving its items.</summary>
    public sealed class RewardSnapshot
    {
        public readonly Dictionary<string, HashSet<ulong>> Before = new Dictionary<string, HashSet<ulong>>();
    }

    // Nesting of the reward methods patched (one award calls another): only the outermost looks
    private static int s_RewardDepth;

    // ---- counts for the status
    public static int RewardItemsAnnounced { get; private set; }
    public static int RewardItemsAsked { get; private set; }

    /// <summary>
    /// Prefix half of a reward giving its items (<c>RewardsDatabase.RewardsLevel.AwardItems</c>, <c>AwardVariations</c>:
    /// a letter's attachment, a giver's reward) in a shared world: notes what every household inventory holds, so the
    /// postfix finds the items the reward put there. Null when there is nothing to watch (not in a shared world, or nested).
    /// </summary>
    public static RewardSnapshot BeforeReward()
    {
        if (s_RewardDepth++ > 0 || !(WorldActionService.InSharedWorld || HomeLayer.ShowsOther) || !TryGetManager(out GameInventoryManager manager))
        {
            return null;
        }

        RewardSnapshot snapshot = new RewardSnapshot();
        foreach (KeyValuePair<string, GameInventory> pair in manager.m_Inventories)
        {
            // The Quest inventory's changes are all told by QuestItems (A-01), a reward's among them
            if (pair.Value != null && !PlayerInventory.IsPersonal(pair.Key) && !QuestItems.IsQuestInventory(pair.Key))
            {
                snapshot.Before[pair.Key] = new HashSet<ulong>(pair.Value.Items.Where(i => i != null).Select(i => (ulong)i.ID));
            }
        }

        return snapshot;
    }

    /// <summary>
    /// Finalizer half (runs whatever happened): the items the reward put into a household inventory are the household's.
    /// The host's own are announced; a client's are told to the host (<see cref="StorageMove.Op.Add"/>), which puts them
    /// into its inventory, and every game into its copy. The reward's items in the player's own inventories are G-14's.
    /// </summary>
    public static void AfterReward(RewardSnapshot snapshot)
    {
        s_RewardDepth = Math.Max(0, s_RewardDepth - 1);
        if (snapshot == null || !TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        bool host = WorldActionService.IsAuthorityFor("");
        foreach (KeyValuePair<string, HashSet<ulong>> pair in snapshot.Before)
        {
            GameInventory inventory = Find(manager, pair.Key);
            List<Item> added = inventory?.Items.Where(i => i != null && !pair.Value.Contains(i.ID)).ToList() ?? new List<Item>();
            if (added.Count == 0)
            {
                continue;
            }

            if (!WorldActionService.InSharedWorld)
            {
                // A-18b: alone, showing another home: a reward's household items go into this player's own home
                HomeLayer.MoveIntoOwnHome(inventory, added, "");
                continue;
            }

            StorageMove move = new StorageMove { Kind = StorageMove.Op.Add, To = inventory.ID, Name = NameOf(added[0]) };
            move.Ids.AddRange(added.Select(i => (ulong)i.ID));
            AddRecords(move);

            // A-18b: a reward's household items go into the player's own home (the host's, for a player with none)
            string home = HomeLayer.IsHomeStore(inventory.ID) && WorldActionService.InSharedWorld
                ? HomeLayer.MoveIntoOwnHome(inventory, added, host ? "" : HomeRules.OwnHomeOf(NetworkPlayerSaveDataManager.LocalUserID))
                : null;
            if (host)
            {
                RewardItemsAnnounced += move.Ids.Count;
                Announce(move, home);
            }
            else
            {
                RewardItemsAsked += move.Ids.Count;
                Ask(move, home);
            }
        }
    }

    /// <summary>
    /// The home a move changes (A-18b): one of a home's stores on either side. A reward's new items (op Add) go into the store
    /// of the home this game shows, where the game's code put them; the story's takings (op Taken) are from the Quest inventory.
    /// </summary>
    private static string HomeOf(StorageMove move) => HomeRules.TagStore(move.From) ?? HomeRules.TagStore(move.To);

    private static void AddRecords(StorageMove move)
    {
        foreach (ulong id in move.Ids)
        {
            if (AreaState.TryMakeItemRecord(id, out AreaState.ItemRecord record))
            {
                move.Records.Add(record);
            }
        }
    }

    private static void Ask(StorageMove move) => Ask(move, HomeOf(move));

    private static void Ask(StorageMove move, string home)
    {
        if (move.Ids.Count == 0)
        {
            return;
        }

        if (WorldActionService.Request(WorldActionKind.StorageMove, "", AreaName, move.Ids[0], move.Serialize(), new MoveContext { Move = move }, home))
        {
            Requested++;
            LastMove = $"asked the host: {move}";
            Debug.Log($"[StorageMove] Asked the host: {move}.");
        }
    }

    /// <summary>
    /// A change this game's own code made to a household inventory already (told, not asked): the host announces it, a
    /// client tells the host, which repeats it and tells everyone (A-05's reward items, A-01's quest items).
    /// </summary>
    internal static void Tell(StorageMove move)
    {
        if (move == null || move.Ids.Count == 0)
        {
            return;
        }

        if (WorldActionService.IsAuthorityFor(""))
        {
            Announce(move);
        }
        else
        {
            Ask(move);
        }
    }

    private static void Announce(StorageMove done) => Announce(done, HomeOf(done));

    private static void Announce(StorageMove done, string home)
    {
        AnnouncedHere++;
        LastMove = $"done here (the host decides the household): {done}";
        WorldActionService.Announce(WorldActionKind.StorageMove, "", AreaName, done.Ids[0], done.Serialize(), home: home);
    }

    // ------------------------------------------------------------------ the host

    /// <summary>
    /// The items of a request that can be moved now, against this game's live inventories, or a refusal. Items taken out
    /// of the household must still be there (a part still there is moved: the first request wins the rest); items put into
    /// it must not be in the household already nor in another player's inventory, must belong in that inventory
    /// (<c>StorageAspect.ValidInventories</c>, the storage screen's rule) and must fit.
    /// </summary>
    private static List<Item> Resolve(WorldAction action, StorageMove move, out string refusal, out string code)
    {
        refusal = null;
        code = null;
        List<Item> items = new List<Item>();
        if (!TryGetManager(out GameInventoryManager manager))
        {
            refusal = "no world loaded on the host";
            code = WorldAction.Reasons.NoAuthority;
            return items;
        }

        if (move.Kind == StorageMove.Op.Add)
        {
            return ResolveAdd(move, manager, out refusal, out code);
        }

        GameInventory from = Find(manager, move.From);
        bool removal = move.Kind == StorageMove.Op.Trash || move.Kind == StorageMove.Op.Taken;
        GameInventory to = move.Kind == StorageMove.Op.Move ? Find(manager, move.To) : null;
        if (from == null || (move.Kind == StorageMove.Op.Move && to == null))
        {
            refusal = $"no inventory {(from == null ? move.From : move.To)} here";
            code = WorldAction.Reasons.Unknown;
            return items;
        }

        bool fromHousehold = IsHousehold(manager, from);
        if (removal ? !fromHousehold : !fromHousehold && !IsHousehold(manager, to))
        {
            refusal = "no household inventory in it: nothing for the host to decide";
            code = WorldAction.Reasons.Unknown;
            return items;
        }

        if (fromHousehold)
        {
            items.AddRange(move.Ids.Select(FindItem).Where(item => Contains(from, item)));
            if (items.Count == 0)
            {
                refusal = $"{(move.Ids.Count == 1 ? "it is" : "they are")} no longer in the {from.ID} (someone took {(move.Ids.Count == 1 ? "it" : "them")} first)";
                code = WorldAction.Reasons.Gone;
            }
        }
        else
        {
            // Out of the requester's own inventory: the host has the item from the request's record, or the player's mirror
            AreaState.ApplyItemRecords(move.Records);
            string requester = WorldActionService.UserIdOf(action.RequesterActor);
            NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
            foreach (ulong id in move.Ids)
            {
                Item item = FindItem(id);
                if (item == null)
                {
                    continue;
                }

                GameInventory holding = HouseholdHolding(manager, item);
                // (the mirrors are the host's: a home's decider, A-18c, takes the request's word)
                bool someoneElse = WorldActionService.LocalIsHost && players != null && players.AllPlayerData.Any(p => p != null && p.HasInventory &&
                    !string.Equals(p.UserID, requester, StringComparison.OrdinalIgnoreCase) && p.Inventory.AllIds.Contains(id));
                if (holding == null && !someoneElse && !manager.TryGetInventory(item, out _))
                {
                    items.Add(item);
                }
            }

            if (items.Count == 0)
            {
                refusal = "the items are not this player's to give (in the household already, or in someone's inventory)";
                code = WorldAction.Reasons.Gone;
            }
        }

        if (refusal != null || move.Kind != StorageMove.Op.Move || !IsHousehold(manager, to))
        {
            return items;
        }

        Item wrong = items.FirstOrDefault(item => !(item.GetAspect<StorageAspect>()?.ValidInventories?.Contains(to.EditorName) ?? false));
        if (wrong != null)
        {
            refusal = $"a {NameOf(wrong)} does not go in the {to.ID}";
            code = WorldAction.Reasons.NotAllowed;
        }
        else if ((s_DecidingHome == null || HomeRules.ShowsHere(s_DecidingHome)) && !to.CanAdd(items))
        {
            refusal = $"the {to.ID} is full";
            code = WorldAction.Reasons.NoRoom;
        }

        return items;
    }

    // The home of the request being decided (A-18b): an Add for a home the host does not show goes into that home's store
    private static string s_DecidingHome;

    /// <summary>The rule (A-18b) does not refuse a reward's items (op Add) or the story's takings (op Taken): told, not decided.</summary>
    public static bool IsTold(WorldAction action)
    {
        if (action.Kind != WorldActionKind.StorageMove)
        {
            return false;
        }

        try
        {
            StorageMove move = StorageMove.Deserialize(action.Data);
            return move.Kind == StorageMove.Op.Add || move.Kind == StorageMove.Op.Taken;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// A reward's new items for a household inventory (<see cref="StorageMove.Op.Add"/>): those the host does not have in an
    /// inventory yet and no player's record holds; they must fit.
    /// </summary>
    private static List<Item> ResolveAdd(StorageMove move, GameInventoryManager manager, out string refusal, out string code)
    {
        refusal = null;
        code = null;
        List<Item> items = new List<Item>();
        GameInventory to = Find(manager, move.To);
        if (to == null || !IsHousehold(manager, to))
        {
            refusal = $"no household inventory {move.To} here";
            code = WorldAction.Reasons.Unknown;
            return items;
        }

        AreaState.ApplyItemRecords(move.Records);
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        foreach (ulong id in move.Ids)
        {
            Item item = FindItem(id);
            if (item == null || manager.TryGetInventory(item, out _))
            {
                continue; // unknown, or in an inventory here already (a repeat)
            }

            if (players != null && players.AllPlayerData.Any(p => p != null && p.HasInventory && p.Inventory.AllIds.Contains(id)))
            {
                continue;
            }

            items.Add(item);
        }

        if (items.Count == 0)
        {
            refusal = "the household has them already (or someone's inventory does)";
            code = WorldAction.Reasons.Gone;
        }
        else if ((s_DecidingHome == null || HomeRules.ShowsHere(s_DecidingHome)) && !to.CanAdd(items))
        {
            // (A-18b: a home the host does not show takes them into its record's store, the live one's room aside)
            refusal = $"the {to.ID} is full";
            code = WorldAction.Reasons.NoRoom;
        }

        return items;
    }

    public string Validate(WorldAction action, out string reasonCode)
    {
        StorageMove move = StorageMove.Deserialize(action.Data);
        s_DecidingHome = action.Home;
        try
        {
            Resolve(action, move, out string refusal, out reasonCode);
            return refusal;
        }
        finally
        {
            s_DecidingHome = null;
        }
    }

    public byte[] Apply(WorldAction request)
    {
        using IDisposable quiet = QuestItems.Quiet();
        StorageMove move = StorageMove.Deserialize(request.Data);
        List<Item> items = Resolve(request, move, out _, out _);
        TryGetManager(out GameInventoryManager manager);
        GameInventory from = Find(manager, move.From);
        List<ulong> ids = items.Select(i => (ulong)i.ID).ToList();
        StorageMove done;
        if (move.Kind == StorageMove.Op.Add && request.Home != null && !HomeRules.ShowsHere(request.Home) &&
            HomeLayer.AddToHiddenStore(request.Home, move.To, ids))
        {
            done = move.Done(ids, withRecords: true); // A-18b: into a home the host does not show now
        }
        else if (move.Kind == StorageMove.Op.Add)
        {
            GameInventory into = Find(manager, move.To);
            foreach (Item item in items)
            {
                into.AddFromTransfer(item);
            }

            done = move.Done(ids, withRecords: true);
            RefreshOpenScreen();
        }
        else if (move.Kind == StorageMove.Op.Trash || move.Kind == StorageMove.Op.Taken)
        {
            done = move.Done(ids, withRecords: false);
            from.Remove(items, destroyItem: true);
        }
        else
        {
            GameInventory to = Find(manager, move.To);
            if (IsHousehold(manager, from))
            {
                from.Remove(items);
            }

            if (IsHousehold(manager, to))
            {
                foreach (Item item in items)
                {
                    to.AddFromTransfer(item);
                }
            }

            KeepMirrorInStep(request.RequesterActor, move, ids);
            done = move.Done(ids, withRecords: true);
        }

        DecidedForOthers++;
        LastMove = $"done here for {request.RequesterName}: {done}";
        Debug.Log($"[StorageMove] Done here for {request.RequesterName}: {done}.");
        return done.Serialize();
    }

    /// <summary>
    /// The requester's mirror (G-14) follows the move at once, so a save on the host never holds an item twice or loses it:
    /// an item put into the household leaves the player's record, an item taken out enters it. The player's next
    /// inventory message says the same.
    /// </summary>
    private static void KeepMirrorInStep(int actor, StorageMove move, List<ulong> ids)
    {
        string user = WorldActionService.UserIdOf(actor);
        NetworkPlayerData record = NetworkPlayerSaveDataManager.Instance?.FindRecord(user);
        if (record == null || !record.HasInventory)
        {
            return;
        }

        if (record.Inventory.Ids.TryGetValue(move.From, out List<ulong> fromIds))
        {
            fromIds.RemoveAll(ids.Contains);
        }

        if (record.Inventory.Ids.TryGetValue(move.To, out List<ulong> toIds))
        {
            toIds.AddRange(ids.Where(id => !toIds.Contains(id)));
        }
    }

    /// <summary>
    /// The host: a client's inventory message lists an item that is in a household inventory here (a message the client
    /// sent before the host's answer to its move reached it): the household's copy wins, so the item is left out of the
    /// player's record. Returns how many were left out.
    /// </summary>
    public static int LeaveOutHouseholdItems(PlayerInventory state, GameInventoryManager manager)
    {
        int left = 0;
        foreach (List<ulong> ids in state.Ids.Values)
        {
            left += ids.RemoveAll(id =>
            {
                Item item = FindItem(id);
                return item != null && HouseholdHolding(manager, item) != null;
            });
        }

        MirrorItemsLeftOut += left;
        return left;
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        using IDisposable quiet = QuestItems.Quiet();
        StorageMove move = StorageMove.Deserialize(result.Data);
        if (!TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        if (move.Kind == StorageMove.Op.Add)
        {
            ApplyAdd(result, move, manager);
            return;
        }

        GameInventory from = Find(manager, move.From);
        if (from == null)
        {
            return;
        }

        int changed = 0;
        if (move.Kind == StorageMove.Op.Trash || move.Kind == StorageMove.Op.Taken)
        {
            List<Item> trashed = move.Ids.Select(FindItem).Where(item => Contains(from, item)).ToList();
            if (trashed.Count > 0 && IsHousehold(manager, from))
            {
                changed = from.Remove(trashed, destroyItem: true);
            }
        }
        else
        {
            GameInventory to = Find(manager, move.To);
            AreaState.ApplyItemRecords(move.Records);
            foreach (ulong id in move.Ids)
            {
                Item item = FindItem(id);
                if (item == null)
                {
                    continue;
                }

                if (IsHousehold(manager, from) && Contains(from, item))
                {
                    from.Remove(item);
                    changed++;
                }
                else if (IsHousehold(manager, from) && result.RequesterActor != LocalActor && !manager.TryGetInventory(item, out _))
                {
                    CookingSync.NoteTakenElsewhere(id); // out of this game's copy already: maybe in its cooking slot (A-06)
                }

                if (to == null || !IsHousehold(manager, to) || Contains(to, item))
                {
                    continue; // into a player's own inventory: only the requester's game has it (its Grant put it there)
                }

                if (manager.TryGetInventory(item, out GameInventory other))
                {
                    if (!IsHousehold(manager, other))
                    {
                        Debug.LogWarning($"[StorageMove] {result}: item {id} is in this player's {other.ID} here; not put into the {to.ID} as well.");
                        continue;
                    }

                    other.Remove(item);
                }

                to.AddFromTransfer(item);
                changed++;
            }
        }

        if (changed > 0)
        {
            RefreshOpenScreen();
        }

        if (changed > 0 && result.DoneByActor != LocalActor && result.RequesterActor != LocalActor)
        {
            AppliedFromOthers++;
            LastMove = $"applied ({(result.IsAuthorityOwn ? result.DoneByName : result.RequesterName)}): {move}";
            Debug.Log($"[StorageMove] Applied here: {move} ({(result.IsAuthorityOwn ? "by " + result.DoneByName : "asked by " + result.RequesterName)}).");
        }
    }

    /// <summary>A reward's new items into a household inventory (A-05): every game puts them into its copy (the requester has them).</summary>
    private static void ApplyAdd(WorldAction result, StorageMove move, GameInventoryManager manager)
    {
        GameInventory to = Find(manager, move.To);
        if (to == null || !IsHousehold(manager, to))
        {
            return;
        }

        if (result.Home != null && !HomeRules.ShowsHere(result.Home))
        {
            // A-18b: into a home this game does not show (the requester put them there already)
            AreaState.ApplyItemRecords(move.Records);
            HomeLayer.AddToHiddenStore(result.Home, move.To, move.Ids);
            return;
        }

        AreaState.ApplyItemRecords(move.Records);
        int changed = 0;
        foreach (ulong id in move.Ids)
        {
            Item item = FindItem(id);
            if (item == null || Contains(to, item))
            {
                continue;
            }

            if (manager.TryGetInventory(item, out GameInventory other))
            {
                Debug.LogWarning($"[StorageMove] {result}: item {id} is in the {other.ID} here; not put into the {to.ID} as well.");
                continue;
            }

            to.AddFromTransfer(item);
            changed++;
        }

        if (changed > 0)
        {
            RefreshOpenScreen();
        }

        if (changed > 0 && result.DoneByActor != LocalActor && result.RequesterActor != LocalActor)
        {
            AppliedFromOthers++;
            LastMove = $"applied ({(result.IsAuthorityOwn ? result.DoneByName : result.RequesterName)}): {move}";
            Debug.Log($"[StorageMove] Applied here: {move} ({(result.IsAuthorityOwn ? "by " + result.DoneByName : "from " + result.RequesterName)}).");
        }
    }

    private static int LocalActor => WorldActionService.LocalActorNumber;

    public void Grant(WorldAction result, object requestContext)
    {
        using IDisposable quiet = QuestItems.Quiet();
        StorageMove move = StorageMove.Deserialize(result.Data);
        if (!TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        if (move.Kind == StorageMove.Op.Add)
        {
            // The reward put them there already: the host has them now too
            ApplyAdd(result, move, manager);
            GrantedHere++;
            LastMove = $"the host has them too: {move}";
            return;
        }

        if (move.Kind == StorageMove.Op.Taken)
        {
            // This game took them out already (told, not asked): its copy is what the host now has
            GrantedHere++;
            LastMove = $"the host took them out too: {move}";
            return;
        }

        GameInventory from = Find(manager, move.From);
        GameInventory to = Find(manager, move.To);
        AreaState.ApplyItemRecords(move.Records);
        List<Item> items = move.Ids.Select(FindItem).Where(i => i != null).ToList();
        if (move.Kind == StorageMove.Op.Trash)
        {
            List<Item> trashed = items.Where(i => Contains(from, i)).ToList();
            s_Granting = true;
            try
            {
                from?.Remove(trashed, destroyItem: true);
            }
            finally
            {
                s_Granting = false;
            }

            GrantedHere++;
            LastMove = $"granted: {move}";
            RefreshOpenScreen();
            return;
        }

        if (from == null || to == null)
        {
            Debug.LogWarning($"[StorageMove] {result}: granted, but this game has no inventory {(from == null ? move.From : move.To)}.");
            return;
        }

        // What fits where it goes (a player's backpack can have filled meanwhile), in order
        List<Item> fits = new List<Item>();
        List<Item> left = new List<Item>();
        foreach (Item item in items)
        {
            if (Contains(to, item))
            {
                continue; // there already
            }

            if (to.CanAdd(fits.Concat(new[] { item })))
            {
                fits.Add(item);
            }
            else
            {
                left.Add(item);
            }
        }

        // The game's own Transfer for the items this game shows where they were; the others go straight in
        List<Item> transfer = fits.Where(i => Contains(from, i)).ToList();
        List<Item> direct = fits.Except(transfer).ToList();
        s_Granting = true;
        try
        {
            if (transfer.Count > 0)
            {
                manager.Transfer(transfer, to);
            }

            foreach (Item item in direct)
            {
                if (manager.TryGetInventory(item, out GameInventory other))
                {
                    other.Remove(item);
                }

                to.AddFromTransfer(item);
            }
        }
        finally
        {
            s_Granting = false;
        }

        GrantedHere++;
        LastMove = $"granted after {result.DoneByName} decided it: {move}";
        RefreshOpenScreen();
        if (left.Count == 0 || !IsHousehold(manager, from))
        {
            if (left.Count > 0)
            {
                Debug.LogWarning($"[StorageMove] {result}: {left.Count} item(s) no longer fit the {to.ID}; they stay in the {from.ID}.");
            }

            return;
        }

        // Taken out of the household for this player, but its inventory filled up meanwhile: they go back
        Debug.LogWarning($"[StorageMove] {result}: {left.Count} {NameOf(left[0])} no longer fit the {to.ID}; putting them back into the {from.ID}.");
        StorageMove back = new StorageMove { Kind = StorageMove.Op.Move, From = to.ID, To = from.ID, Name = NameOf(left[0]) };
        back.Ids.AddRange(left.Select(i => (ulong)i.ID));
        AddRecords(back);
        Ask(back);
    }

    /// <summary>
    /// BUG-89 (E-6.2): the host moved them after this game had given up on the answer (its failed sound has played). The
    /// host's move stands, so this game makes it too, as <see cref="Grant"/> does: a take-out into the backpack (else it is in
    /// no inventory here), a put-in out of it (else it is in two places).
    /// </summary>
    public void GrantLate(WorldAction result, object requestContext)
    {
        GrantedLate++;
        Debug.LogWarning($"[StorageMove] {result}: the host's answer came after this game had given up on it; moving now.");
        Grant(result, requestContext);
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        StorageMove move = (requestContext as MoveContext)?.Move;
        RefusedHere++;
        LastRefusal = $"{(move != null ? move.ToString() : $"item {refusal.Target}")}: {refusal.ReasonCode} ({refusal.Reason}" +
                      (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        if (move != null && move.Kind == StorageMove.Op.Add)
        {
            RefusedAdd(move, refusal);
            return;
        }

        if (move != null && move.Kind == StorageMove.Op.Taken)
        {
            Debug.Log($"[StorageMove] The host did not take out what the story took here: {LastRefusal}.");
            return;
        }

        PlayFailedSound();
        if (refusal.ReasonCode == WorldAction.Reasons.NoRoom)
        {
            OpenScreen()?.m_TransferIcon?.TriggerAnimation("CantTransferFull");
        }

        Debug.Log($"[StorageMove] This player's move was refused: {LastRefusal}.");
    }

    /// <summary>
    /// The host did not take a reward's items into its household inventory (A-05). Already there: nothing to do. No room:
    /// they go into this player's backpack if they fit (the player's own, G-14), else they stay where the reward put them,
    /// in this game's copy only.
    /// </summary>
    private static void RefusedAdd(StorageMove move, WorldAction refusal)
    {
        Debug.Log($"[StorageMove] The host did not take this player's reward items: {LastRefusal}.");
        if (refusal.ReasonCode != WorldAction.Reasons.NoRoom || !TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        GameInventory to = Find(manager, move.To);
        List<Item> items = move.Ids.Select(FindItem).Where(i => Contains(to, i)).ToList();
        string hiddenHome = null;
        if (items.Count == 0)
        {
            // A-18b: the reward went into this player's own home, not shown here (its copy's store)
            foreach (string home in new[] { HomeRules.OwnHomeOf(NetworkPlayerSaveDataManager.LocalUserID), "" }.Where(h => h != null).Distinct())
            {
                List<ulong> taken = HomeLayer.TakeFromHiddenStore(home, move.To, move.Ids);
                if (taken.Count > 0)
                {
                    hiddenHome = home;
                    items = taken.Select(FindItem).Where(i => i != null).ToList();
                    break;
                }
            }

            if (items.Count == 0)
            {
                return;
            }
        }

        GameInventory backpack = manager.Backpack;
        if (backpack != null && backpack.CanAdd(items))
        {
            if (hiddenHome == null)
            {
                to.Remove(items);
            }

            backpack.AddRange(items, showGainedItemPrompt: true);
            Debug.LogWarning($"[StorageMove] The host's {to.ID} is full: {items.Count} {NameOf(items[0])} from this player's reward went into the backpack instead.");
        }
        else
        {
            if (hiddenHome != null)
            {
                HomeLayer.AddToHiddenStore(hiddenHome, move.To, items.Select(i => (ulong)i.ID));
            }

            Debug.LogWarning($"[StorageMove] The host's {to.ID} is full and so is this player's backpack: {items.Count} {NameOf(items[0])} " +
                             "from this player's reward stay in this game's copy only.");
        }
    }

    private static StorageUIScreen OpenScreen() =>
        UnityEngine.Object.FindObjectsOfType<StorageUIScreen>().FirstOrDefault(s => s != null && s.isActiveAndEnabled);

    /// <summary>The storage screen's own sound for a transfer that cannot happen.</summary>
    private static void PlayFailedSound()
    {
        try
        {
            Clip clip = Singleton<AudioManager>.Instance?.AudioLibrary?.PantryTroughSfxCollection?.FailedToTransfer;
            if (clip != null && SFXController.Instance != null)
            {
                SFXController.Instance.PlayGlobalUISound(clip);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[StorageMove] Could not play the failed-transfer sound: " + e.Message);
        }
    }
}
