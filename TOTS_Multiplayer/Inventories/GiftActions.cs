using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using TotS.Audio;
using TotS.Inventory;
using TotS.Items;
using TotS.Units;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// What a gift asks or did (backlog G-16, the data of a <see cref="WorldActionKind.Gift"/>): items from one player's backpack
/// to another player's.
/// <code>
/// [format: byte = 1][number: int32][giver user ID: string][giver name: string][receiver user ID: string][receiver name: string]
/// [name: string][via: string][count: int32]([item ID: uint64])...
/// [record count: int32]([item ID: uint64][item type: string][length: int32][Item.WriteSaveGame bytes])...
/// </code>
/// A request carries the records of the items (the host's mirror of the giver can be a moment behind); a result carries the
/// records of every item given, so the receiver's game can make them.
/// </summary>
public sealed class Gift
{
    private const byte Format = 1;

    /// <summary>The host's number for the gift, in the order it decided them (0 in a request).</summary>
    public int Number;

    public string GiverUser = "";
    public string GiverName = "";
    public string ReceiverUser = "";
    public string ReceiverName = "";

    /// <summary>The items' type, for logs ("Carrot").</summary>
    public string Name = "";

    /// <summary>How the giver gave it: "backpack screen", "multiplayer_give".</summary>
    public string Via = "";

    public readonly List<ulong> Ids = new List<ulong>();
    public readonly List<AreaState.ItemRecord> Records = new List<AreaState.ItemRecord>();

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(Number);
            writer.Write(GiverUser ?? "");
            writer.Write(GiverName ?? "");
            writer.Write(ReceiverUser ?? "");
            writer.Write(ReceiverName ?? "");
            writer.Write(Name ?? "");
            writer.Write(Via ?? "");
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

    public static Gift Deserialize(byte[] bytes)
    {
        bytes ??= Array.Empty<byte>();
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"gift format {format}, this version reads {Format}");
        }

        Gift gift = new Gift
        {
            Number = reader.ReadInt32(),
            GiverUser = reader.ReadString(),
            GiverName = reader.ReadString(),
            ReceiverUser = reader.ReadString(),
            ReceiverName = reader.ReadString(),
            Name = reader.ReadString(),
            Via = reader.ReadString(),
        };

        int count = reader.ReadInt32();
        if (count < 0 || count > bytes.Length)
        {
            throw new InvalidDataException($"{count} items in {bytes.Length} bytes");
        }

        for (int i = 0; i < count; i++)
        {
            gift.Ids.Add(reader.ReadUInt64());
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

            gift.Records.Add(new AreaState.ItemRecord(id, type, reader.ReadBytes(length)));
        }

        return gift;
    }

    /// <summary>A copy for the result: the gift as the host decided it, with its number and the items' records.</summary>
    public Gift Decided(int number)
    {
        Gift done = new Gift
        {
            Number = number, GiverUser = GiverUser, GiverName = GiverName, ReceiverUser = ReceiverUser, ReceiverName = ReceiverName, Name = Name, Via = Via,
        };
        done.Ids.AddRange(Ids);
        foreach (ulong id in done.Ids)
        {
            if (AreaState.TryMakeItemRecord(id, out AreaState.ItemRecord record))
            {
                done.Records.Add(record);
            }
        }

        return done;
    }

    public override string ToString() =>
        (Number > 0 ? $"gift #{Number}: " : "") + $"{Ids.Count} {Name} from {GiverName} to {ReceiverName}";
}

/// <summary>
/// Giving items to another player (backlog G-16), a <see cref="IWorldActionHandler"/> of a global action. The game has no
/// player-to-player exchange; this mod gives from the backpack: its own screen, standing next to the other player's hobbit
/// (<c>BackpackInventoryScreen_Patches</c>), or the control tool <c>multiplayer_give</c>.
/// <list type="bullet">
/// <item><b>The host decides</b> every gift: the giver must have the items (the host's own backpack, or the giver's mirror,
/// G-14) and the receiver must have room (the host's own backpack, or the receiver's mirror at the capacity its game
/// reported). It moves the items between the two players: its own backpack with the game's own code, a client's record by
/// ID. The items keep their IDs and records.</item>
/// <item><b>A client giver</b> takes the items out of its backpack when it asks (held for the gift, <see cref="EscrowIds"/>:
/// its inventory messages still list them as its own) and changes nothing else until the answer: a refusal puts them back,
/// the result lets them go.</item>
/// <item><b>The receiver's game</b> makes the items from the result's records and puts them into its backpack with the
/// game's own <c>Inventory.AddRange(items, showGainedItemPrompt: true)</c>: the "item gained" toast and the game's
/// item-added event.</item>
/// <item><b>Nothing doubles or goes missing when an inventory message is late</b>: each game's messages say the last gift
/// it had applied (<see cref="GiftsSeen"/>), and the host lays every gift a message does not reflect yet over it
/// (<see cref="OverlayUnseenGifts"/>) before it keeps it as that player's record.</item>
/// </list>
/// </summary>
public sealed class GiftHandler : IWorldActionHandler
{
    /// <summary>The area name a gift carries, for logs (its key is empty: a global action).</summary>
    public const string AreaName = "between players";

    /// <summary>How near another player's hobbit must be for the backpack screen to offer a gift (metres).</summary>
    public const float GiveRange = 3.5f;

    private const int MaxLedger = 500;

    /// <summary>One gift this game started, for the status (multiplayer_status worldActions.gifts).</summary>
    public sealed class Attempt
    {
        public string Via = "";
        public string Item = "";
        public string To = "";
        public int Count;
        public List<ulong> Ids = new List<ulong>();
        public float AskedAt = Time.realtimeSinceStartup;
        public float AnsweredAt = -1f;
        public int Number;
        public string Outcome = "";
    }

    private sealed class GiftContext
    {
        public Gift Gift;
        public Attempt Attempt;
    }

    /// <summary>The host: a gift decided for a client that the client's inventory messages may not show yet.</summary>
    private sealed class LedgerEntry
    {
        public int Number;
        public string GiverUser;     // null when the giver is the host
        public string ReceiverUser;  // null when the receiver is the host
        public List<ulong> Ids;
        public float At;
    }

    // ---- the giver (client): items held for gifts not answered yet, by ID
    private static readonly Dictionary<ulong, Item> s_Escrow = new Dictionary<ulong, Item>();

    // ---- the host
    private static int s_NextNumber;
    private static readonly List<LedgerEntry> s_Ledger = new List<LedgerEntry>();

    private static readonly List<Attempt> s_Attempts = new List<Attempt>();

    public WorldActionKind Kind => WorldActionKind.Gift;

    // ---- counts for the status
    public static int Asked { get; private set; }
    public static int GivenHere { get; private set; }
    public static int ReceivedHere { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int DecidedOnHost { get; private set; }
    public static int OverlaidItems { get; private set; }
    public static int ForcedIn { get; private set; }

    /// <summary>The highest gift number this game had applied as giver or receiver (sent with its inventory, G-14).</summary>
    public static int GiftsSeen { get; private set; }

    public static string LastGift { get; private set; } = "";
    public static string LastRefusal { get; private set; } = "";

    public static IReadOnlyList<Attempt> Attempts => s_Attempts;
    public static IEnumerable<ulong> EscrowIds => s_Escrow.Keys;
    public static int LedgerCount => s_Ledger.Count;

    /// <summary>The host's gifts that some client's messages do not show yet, for the status.</summary>
    public static IEnumerable<object> LedgerReport() =>
        s_Ledger.Select(e => (object)new { number = e.Number, giver = e.GiverUser ?? "host", receiver = e.ReceiverUser ?? "host", items = e.Ids.Count });

    // ------------------------------------------------------------------ helpers

    private static bool TryGetManager(out GameInventoryManager manager) => GameInventoryManager.TryGetInstance(out manager) && manager != null;

    private static Item FindItem(ulong id) => ForagePickHandler.FindItem(id);

    private static bool Same(string a, string b) => !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static string NameOf(Item item)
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

    private static string NameOf(IPlayer player) => string.IsNullOrEmpty(player?.Name) ? "actor " + player?.ActorID : player.Name;

    private static string LocalName => NameOf(WorldActionService.PlayersInRoom().FirstOrDefault(p => p.IsLocal));

    private static void Remember(Attempt attempt)
    {
        s_Attempts.Add(attempt);
        if (s_Attempts.Count > 10)
        {
            s_Attempts.RemoveAt(0);
        }
    }

    /// <summary>
    /// Another player's hobbit within <paramref name="range"/> metres of this game's hobbit, nearest first: the player
    /// (in the room) and the distance. Null when there is none.
    /// </summary>
    public static (IPlayer player, float distance)? NearestPlayer(float range)
    {
        if (!WorldActionService.InSharedWorld || !TotS.PlayerManager.TryGetActivePlayer(out TotS.Player own) || own == null)
        {
            return null;
        }

        (IPlayer, float)? best = null;
        foreach (RemotePlayer remote in RemotePlayer.All) // not FindObjectsOfType: about 55 ms in the world (BUG-73), at every selection
        {
            IPlayer player = WorldActionService.PlayerByUserId(remote.UserID);
            if (player == null || player.IsLocal || !remote.gameObject.activeInHierarchy)
            {
                continue;
            }

            float distance = Vector3.Distance(own.transform.position, remote.transform.position);
            if (distance <= range && (best == null || distance < best.Value.Item2))
            {
                best = (player, distance);
            }
        }

        return best;
    }

    // ------------------------------------------------------------------ the giver's game

    /// <summary>
    /// This game's player gives <paramref name="items"/> from its backpack to <paramref name="receiver"/>. The host decides
    /// it at once (it is the host); a client asks the host, holding the items out of its backpack until the answer.
    /// Returns null when given or asked, else why not (nothing changed). <paramref name="notMine"/> (a test aid) adds item
    /// IDs this game's backpack does not hold, so the host's own check refuses the gift.
    /// </summary>
    public static string Give(List<Item> items, IPlayer receiver, string via, out Attempt attempt, IEnumerable<ulong> notMine = null, bool staleMessage = false)
    {
        List<ulong> extra = notMine?.ToList() ?? new List<ulong>();
        attempt = new Attempt
        {
            Via = via ?? "", Item = items.Count > 0 ? NameOf(items[0]) : "?", To = NameOf(receiver), Count = items.Count + extra.Count,
            Ids = items.Select(i => (ulong)i.ID).Concat(extra).ToList(),
        };
        Remember(attempt);

        string refusal = GiveChecked(items, extra, receiver, via, attempt, staleMessage);
        if (refusal != null)
        {
            attempt.Outcome = "refused here: " + refusal;
            attempt.AnsweredAt = Time.realtimeSinceStartup;
        }

        return refusal;
    }

    private static string GiveChecked(List<Item> items, List<ulong> extra, IPlayer receiver, string via, Attempt attempt, bool staleMessage)
    {
        if (!WorldActionService.InSharedWorld)
        {
            return "not in a shared world (no other player, or not synced yet)";
        }

        if (receiver == null || receiver.IsLocal)
        {
            return "no other player to give to";
        }

        if (!TryGetManager(out GameInventoryManager manager))
        {
            return "no world loaded";
        }

        items = items.Where(i => i != null).Distinct().ToList();
        if (items.Count == 0)
        {
            return "nothing to give";
        }

        GameInventory backpack = manager.Backpack;
        Item notHeld = items.FirstOrDefault(i => !backpack.Items.Contains(i));
        if (notHeld != null)
        {
            return $"a {NameOf(notHeld)} ({notHeld.ID}) is not in this player's backpack";
        }

        Gift gift = new Gift
        {
            GiverUser = WorldActionService.LocalUserId ?? "",
            GiverName = LocalName,
            ReceiverUser = receiver.UserID ?? "",
            ReceiverName = NameOf(receiver),
            Name = NameOf(items[0]),
            Via = via ?? "",
        };
        gift.Ids.AddRange(items.Select(i => (ulong)i.ID));
        gift.Ids.AddRange(extra.Where(id => !gift.Ids.Contains(id)));

        if (WorldActionService.IsAuthorityFor(""))
        {
            // The host decides every gift: its own player's is decided and done here, then told to everyone
            List<Item> resolved = Resolve(gift, out string refusal, out string code);
            if (refusal != null)
            {
                RefusedHere++;
                LastRefusal = $"{gift}: {code} ({refusal}, refused here as the host)";
                Debug.Log($"[Gift] {LastRefusal}.");
                PlayFailedSound();
                return $"{code}: {refusal}";
            }

            Gift done = Move(gift, resolved);
            GivenHere++;
            attempt.Number = done.Number;
            attempt.Outcome = $"given (this game is the host): {done}";
            attempt.AnsweredAt = Time.realtimeSinceStartup;
            LastGift = $"given here as the host: {done}";
            Debug.Log($"[Gift] Given here as the host: {done}.");
            PlayGivenSound();
            WorldActionService.Announce(WorldActionKind.Gift, "", AreaName, done.Ids[0], done.Serialize());
            return null;
        }

        foreach (Item item in items)
        {
            if (AreaState.TryMakeItemRecord(item.ID, out AreaState.ItemRecord record))
            {
                gift.Records.Add(record);
            }
        }

        // The host checks the gift against its mirror of this player's backpack: bring it up to date first (the same
        // reliable channel, so it arrives before the request)
        PlayerInventoryService.SendNow();

        // Held out of the backpack until the answer: the player cannot use them meanwhile; the inventory messages still
        // list them as this player's
        backpack.Remove(items);
        foreach (Item item in items)
        {
            s_Escrow[item.ID] = item;
        }

        if (!WorldActionService.Request(WorldActionKind.Gift, "", AreaName, gift.Ids[0], gift.Serialize(), new GiftContext { Gift = gift, Attempt = attempt }))
        {
            PutBack(gift.Ids, "the request was not sent");
            return $"a gift of {NameOf(items[0])} {items[0].ID} is already waiting for the host's answer";
        }

        Asked++;
        attempt.Outcome = "asked the host";
        if (staleMessage)
        {
            // Test aid: a message sent after the request, before the answer: it still lists the held items as this player's
            PlayerInventoryService.SendNow();
            attempt.Outcome += "; sent a stale inventory right after";
        }

        LastGift = $"asked the host: {gift}";
        Debug.Log($"[Gift] Asked the host: {gift} (via {gift.Via}; held out of the backpack until the answer).");
        return null;
    }

    /// <summary>Items held for a gift go back into the backpack (refused, no answer, left the room).</summary>
    private static void PutBack(IEnumerable<ulong> ids, string why)
    {
        List<Item> back = new List<Item>();
        foreach (ulong id in ids)
        {
            if (s_Escrow.TryGetValue(id, out Item item))
            {
                s_Escrow.Remove(id);
                if (item != null)
                {
                    back.Add(item);
                }
            }
        }

        if (back.Count == 0 || !TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        PutInto(manager, manager.Backpack, back, asGift: false);
        Debug.Log($"[Gift] {back.Count} {NameOf(back[0])} back into the backpack ({why}).");
    }

    /// <summary>
    /// Into the backpack with the game's own code: as a gift (the "item gained" toast and the item-added event), or quietly
    /// (items coming back). Items that do not fit any more go in anyway, so nothing is lost; the game then treats the
    /// backpack as full until the player makes room.
    /// </summary>
    private static void PutInto(GameInventoryManager manager, GameInventory backpack, List<Item> items, bool asGift)
    {
        foreach (Item item in items)
        {
            if (manager.TryGetInventory(item, out GameInventory other) && other != backpack)
            {
                other.Remove(item);
            }
        }

        items = items.Where(i => !backpack.Items.Contains(i)).ToList();
        if (items.Count == 0)
        {
            return;
        }

        if (asGift && backpack.AddRange(items, showGainedItemPrompt: true))
        {
            return;
        }

        foreach (Item item in items)
        {
            if (asGift ? backpack.Add(item, showGainedItemPrompt: true) : backpack.AddFromTransfer(item))
            {
                continue;
            }

            backpack.m_Items.Add(item);
            manager.InventoryChanged(backpack);
            ForcedIn++;
            Debug.LogWarning($"[Gift] {NameOf(item)} {item.ID} did not fit the backpack any more; put in over its capacity so it is not lost.");
        }
    }

    /// <summary>The giver's inventory as it sends it (G-14): the game's, plus the items held for gifts not answered yet.</summary>
    public static PlayerInventory WithEscrow(PlayerInventory state)
    {
        if (s_Escrow.Count > 0)
        {
            List<ulong> backpack = state.Ids[GameInventoryManager.kBackpackInventoryID];
            backpack.AddRange(s_Escrow.Keys.Where(id => !backpack.Contains(id)));
        }

        return state;
    }

    /// <summary>This game left the room: items held for gifts go back (a world that is not shared any more is its own).</summary>
    public static void OnLeftRoom()
    {
        if (s_Escrow.Count > 0)
        {
            PutBack(s_Escrow.Keys.ToList(), "left the room before the answer");
        }

        s_Ledger.Clear();
        GiftsSeen = 0;
    }

    /// <summary>A join starts from the host's records: nothing seen yet.</summary>
    public static void OnJoined()
    {
        GiftsSeen = 0;
        s_Ledger.Clear();
    }

    // ------------------------------------------------------------------ the host

    /// <summary>
    /// The items of a gift, checked against this game's live state (the host's), or a refusal: the receiver is in the room
    /// and has room, the giver holds every item in its backpack (none of them in the household or another player's
    /// record).
    /// </summary>
    private static List<Item> Resolve(Gift gift, out string refusal, out string code)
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

        string hostUser = WorldActionService.LocalUserId;
        IPlayer receiver = WorldActionService.PlayerByUserId(gift.ReceiverUser);
        if (receiver == null)
        {
            refusal = $"{gift.ReceiverName} is not in the room";
            code = WorldAction.Reasons.Gone;
            return items;
        }

        if (Same(gift.ReceiverUser, gift.GiverUser))
        {
            refusal = "a player cannot give to themselves";
            code = WorldAction.Reasons.NotAllowed;
            return items;
        }

        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        bool giverIsHost = Same(gift.GiverUser, hostUser);
        bool receiverIsHost = Same(gift.ReceiverUser, hostUser);
        NetworkPlayerData giverRecord = giverIsHost ? null : players?.FindRecord(gift.GiverUser);
        NetworkPlayerData receiverRecord = receiverIsHost ? null : players?.FindRecord(gift.ReceiverUser);
        if (!giverIsHost && (giverRecord == null || !giverRecord.HasInventory))
        {
            refusal = $"the host has no inventory from {gift.GiverName} yet";
            code = WorldAction.Reasons.NotReady;
            return items;
        }

        if (!receiverIsHost && (receiverRecord == null || !receiverRecord.HasInventory))
        {
            refusal = $"the host has no inventory from {gift.ReceiverName} yet (still joining)";
            code = WorldAction.Reasons.NotReady;
            return items;
        }

        // The giver holds them: the host's own backpack, or the giver's mirror (which its game brought up to date first)
        List<ulong> ids = gift.Ids.Distinct().ToList();
        List<ulong> giverBackpack = giverRecord?.Inventory.Ids[GameInventoryManager.kBackpackInventoryID];
        if (giverRecord != null)
        {
            AreaState.ApplyItemRecords(gift.Records.Where(r => giverBackpack.Contains(r.ID)));
        }

        List<ulong> notHeld = new List<ulong>();
        foreach (ulong id in ids)
        {
            Item item = FindItem(id);
            bool held = item != null && (giverIsHost ? manager.Backpack.Items.Contains(item) : giverBackpack.Contains(id) && !manager.TryGetInventory(item, out _));
            bool elsewhere = players != null && players.AllPlayerData.Any(p => p != null && p.HasInventory && p != giverRecord && p.Inventory.AllIds.Contains(id));
            if (!held || elsewhere)
            {
                notHeld.Add(id);
            }
            else
            {
                items.Add(item);
            }
        }

        if (notHeld.Count > 0)
        {
            refusal = $"{notHeld.Count} of the {ids.Count} items are not in {gift.GiverName}'s backpack" + (giverIsHost ? "" : " (the host's copy)");
            code = WorldAction.Reasons.NotOwned;
            return items;
        }

        // The receiver has room: the host's own backpack, or the receiver's mirror at its game's capacity
        bool fits;
        if (receiverIsHost)
        {
            fits = manager.Backpack.CanAdd(items);
        }
        else
        {
            List<Item> held = receiverRecord.Inventory.Ids[GameInventoryManager.kBackpackInventoryID].Select(FindItem).Where(i => i != null).ToList();
            // Its game reports its capacity with its inventory; before it has, the host's own (the same world's unlocks)
            int capacity = receiverRecord.BackpackCapacity >= 0 ? receiverRecord.BackpackCapacity : (int)manager.Backpack.Capacity;
            fits = Fits(held, capacity, items);
        }

        if (!fits)
        {
            refusal = $"{gift.ReceiverName}'s backpack has no room for {items.Count} {gift.Name}";
            code = WorldAction.Reasons.NoRoom;
        }

        return items;
    }

    /// <summary>Whether <paramref name="gift"/> would fit a backpack of <paramref name="capacity"/> stacks holding <paramref name="held"/>, by the game's own stack rules.</summary>
    private static bool Fits(List<Item> held, int capacity, List<Item> gift)
    {
        bool infinite = capacity < 0 || capacity == int.MaxValue;
        GameInventory scratch = new GameInventory("GiftRoomCheck", infinite ? Capacity.MakeInfinite() : Capacity.Make(capacity), "GiftRoomCheck", new ItemStore(held));
        try
        {
            return scratch.CanAdd(gift);
        }
        finally
        {
            scratch.m_Index.Release();
        }
    }

    /// <summary>
    /// The host carries out a checked gift: the items leave the giver (the host's own backpack with the game's code, or a
    /// client's record) and enter the receiver (the host's own backpack with the game's code and its toast, or a client's
    /// record). Returns the gift as decided, with its number and records.
    /// </summary>
    private static Gift Move(Gift gift, List<Item> items)
    {
        TryGetManager(out GameInventoryManager manager);
        string hostUser = WorldActionService.LocalUserId;
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        List<ulong> ids = items.Select(i => (ulong)i.ID).ToList();
        Gift done = new Gift
        {
            GiverUser = gift.GiverUser, GiverName = gift.GiverName, ReceiverUser = gift.ReceiverUser, ReceiverName = gift.ReceiverName, Name = gift.Name, Via = gift.Via,
        };
        done.Ids.AddRange(ids);

        bool giverIsHost = Same(gift.GiverUser, hostUser);
        bool receiverIsHost = Same(gift.ReceiverUser, hostUser);
        if (giverIsHost)
        {
            manager.Backpack.Remove(items);
        }
        else
        {
            NetworkPlayerData giver = players.FindRecord(gift.GiverUser);
            foreach (List<ulong> list in giver.Inventory.Ids.Values)
            {
                list.RemoveAll(ids.Contains);
            }
        }

        if (receiverIsHost)
        {
            PutInto(manager, manager.Backpack, items, asGift: true);
            ReceivedHere++;
        }
        else
        {
            List<ulong> backpack = players.FindRecord(gift.ReceiverUser).Inventory.Ids[GameInventoryManager.kBackpackInventoryID];
            backpack.AddRange(ids.Where(id => !backpack.Contains(id)));
        }

        done = done.Decided(++s_NextNumber);
        s_Ledger.Add(new LedgerEntry
        {
            Number = done.Number,
            GiverUser = giverIsHost ? null : gift.GiverUser,
            ReceiverUser = receiverIsHost ? null : gift.ReceiverUser,
            Ids = ids,
            At = Time.realtimeSinceStartup,
        });

        if (s_Ledger.Count > MaxLedger)
        {
            Debug.LogWarning($"[Gift] {s_Ledger.Count} gifts not yet seen in the players' inventories; forgetting the oldest.");
            s_Ledger.RemoveAt(0);
        }

        DecidedOnHost++;
        return done;
    }

    public string Validate(WorldAction action, out string reasonCode)
    {
        Gift gift = Gift.Deserialize(action.Data);
        if (!Same(WorldActionService.UserIdOf(action.RequesterActor), gift.GiverUser))
        {
            reasonCode = WorldAction.Reasons.NotAllowed;
            return "only the giver can ask for a gift";
        }

        Resolve(gift, out string refusal, out reasonCode);
        if (refusal != null)
        {
            RefusedHere++;
            LastRefusal = $"{gift}: {reasonCode} ({refusal}, refused here as the host)";
        }

        return refusal;
    }

    public byte[] Apply(WorldAction request)
    {
        Gift gift = Gift.Deserialize(request.Data);
        List<Item> items = Resolve(gift, out _, out _);
        Gift done = Move(gift, items);
        LastGift = $"decided here for {request.RequesterName}: {done}";
        Debug.Log($"[Gift] Decided here for {request.RequesterName}: {done} (via {done.Via}).");
        return done.Serialize();
    }

    /// <summary>
    /// The host: a client's inventory message is about to become its record. Every gift the host decided that the message
    /// does not show yet (its game had not applied it when it sent it) is laid over it: a giver's lose the items, a
    /// receiver's gain them. Returns how many item IDs it changed.
    /// </summary>
    public static int OverlayUnseenGifts(string userId, PlayerInventory.Update update)
    {
        int changed = 0;
        foreach (LedgerEntry entry in s_Ledger)
        {
            if (entry.Number <= update.GiftsSeen)
            {
                continue;
            }

            if (Same(entry.GiverUser, userId))
            {
                foreach (List<ulong> list in update.State.Ids.Values)
                {
                    changed += list.RemoveAll(entry.Ids.Contains);
                }
            }

            if (Same(entry.ReceiverUser, userId))
            {
                HashSet<ulong> listed = new HashSet<ulong>(update.State.AllIds);
                List<ulong> backpack = update.State.Ids[GameInventoryManager.kBackpackInventoryID];
                foreach (ulong id in entry.Ids)
                {
                    if (!listed.Contains(id) && !update.Destroyed.Contains(id))
                    {
                        backpack.Add(id);
                        changed++;
                    }
                }
            }
        }

        OverlaidItems += changed;
        return changed;
    }

    /// <summary>The host: forgets the gifts both players' messages show now (or whose players left).</summary>
    public static void PruneLedger()
    {
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        bool Seen(string user, int number)
        {
            if (user == null || WorldActionService.PlayerByUserId(user) == null)
            {
                return true;
            }

            NetworkPlayerData record = players?.FindRecord(user);
            return record == null || record.GiftsSeen >= number;
        }

        s_Ledger.RemoveAll(e => Seen(e.GiverUser, e.Number) && Seen(e.ReceiverUser, e.Number));
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        if (WorldActionService.LocalIsHost)
        {
            return; // the host did both halves when it decided it
        }

        Gift gift = Gift.Deserialize(result.Data);
        string me = WorldActionService.LocalUserId;
        bool giver = Same(me, gift.GiverUser);
        bool receiver = Same(me, gift.ReceiverUser);
        if ((!giver && !receiver) || !TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        GiftsSeen = Math.Max(GiftsSeen, gift.Number);
        if (giver)
        {
            // Let go of the items held for it; a result after the request timed out takes back what was put back
            foreach (ulong id in gift.Ids)
            {
                s_Escrow.Remove(id);
            }

            List<Item> still = gift.Ids.Select(FindItem).Where(i => i != null && manager.Backpack.Items.Contains(i)).ToList();
            if (still.Count > 0)
            {
                manager.Backpack.Remove(still);
                Debug.LogWarning($"[Gift] {gift}: {still.Count} item(s) were back in this backpack (the request had timed out); taken out again.");
            }

            GivenHere++;
            LastGift = $"given: {gift}";
            Debug.Log($"[Gift] Given: {gift}.");
        }

        if (receiver)
        {
            AreaState.ApplyItemRecords(gift.Records);
            List<Item> items = gift.Ids.Select(FindItem).Where(i => i != null).ToList();
            int missing = gift.Ids.Count - items.Count;
            PutInto(manager, manager.Backpack, items, asGift: true);
            ReceivedHere++;
            LastGift = $"received: {gift}";
            Debug.Log($"[Gift] Received: {gift}" + (missing > 0 ? $"; {missing} item(s) had no record and could not be made" : "") + ".");
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        Gift gift = Gift.Deserialize(result.Data);
        if (requestContext is GiftContext context)
        {
            context.Attempt.Number = gift.Number;
            context.Attempt.Outcome = $"given after {result.DoneByName} decided it: {gift}";
            context.Attempt.AnsweredAt = Time.realtimeSinceStartup;
        }

        PlayGivenSound();
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        GiftContext context = requestContext as GiftContext;
        Gift gift = context?.Gift ?? Gift.Deserialize(refusal.Data);
        PutBack(gift.Ids, $"refused: {refusal.ReasonCode}");
        RefusedHere++;
        LastRefusal = $"{gift}: {refusal.ReasonCode} ({refusal.Reason}" + (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        if (context != null)
        {
            context.Attempt.Outcome = $"refused: {refusal.ReasonCode} ({refusal.Reason})";
            context.Attempt.AnsweredAt = Time.realtimeSinceStartup;
        }

        PlayFailedSound();
        Debug.Log($"[Gift] This player's gift was refused: {LastRefusal}.");
    }

    // ------------------------------------------------------------------ sounds

    /// <summary>The game's own sound for a gift given to an NPC.</summary>
    private static void PlayGivenSound()
    {
        try
        {
            Clip clip = Singleton<AudioManager>.Instance?.AudioLibrary?.InventoryUISfxCollection?.ConfirmGift;
            if (clip != null && SFXController.Instance != null)
            {
                SFXController.Instance.PlayGlobalUISound(clip);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Gift] Could not play the gift sound: " + e.Message);
        }
    }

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
            Debug.LogWarning("[Gift] Could not play the failed-transfer sound: " + e.Message);
        }
    }
}
