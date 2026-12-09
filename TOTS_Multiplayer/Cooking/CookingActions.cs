using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Audio;
using TotS.Cooking;
using TotS.Items;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>
/// What a cooking action asks or did (backlog A-06, the data of a <see cref="WorldActionKind.Cooking"/>).
/// <code>
/// [format: byte = 1][op: byte][why: byte][kitchen key: string][kitchen name: string][holder actor: int32][holder name: string]
/// [inventory: string][name: string][count: int32]([item ID: uint64])...
/// [record count: int32]([item ID: uint64][item type: string][length: int32][Item.WriteSaveGame bytes])...
/// </code>
/// </summary>
public sealed class CookAction
{
    private const byte Format = 1;

    public enum Op : byte
    {
        /// <summary>A player starts cooking at a kitchen (its Use): the kitchen is theirs until they close it.</summary>
        Start = 1,

        /// <summary>The cook closed the kitchen (or left the room): it is free again.</summary>
        End = 2,

        /// <summary>Items taken out of a household inventory (the pantry) for a meal: its ingredients, or a seasoning.</summary>
        Take = 3,

        /// <summary>Items put into a household inventory (the pantry): a meal stored there, or items given back.</summary>
        Store = 4,
    }

    public enum Reason : byte
    {
        None = 0,

        /// <summary>Take: the ingredients the ingredient screen's confirmation commits.</summary>
        Ingredients = 1,

        /// <summary>Take: a seasoning picked at a seasoning station.</summary>
        Seasoning = 2,

        /// <summary>Store: the meal the result screen's Pantry button stores.</summary>
        Meal = 3,

        /// <summary>Store: items the host took for this game that it could not use (a late answer): they go back.</summary>
        PutBack = 4,
    }

    public Op Kind;
    public Reason Why;
    public string Kitchen = "";
    public string KitchenName = "";

    /// <summary>Start / End: the player who holds (held) the kitchen.</summary>
    public int Actor;
    public string ActorName = "";

    /// <summary>Take / Store: the household inventory (Pantry).</summary>
    public string Inventory = "";

    /// <summary>For logs: the recipe or the items' type.</summary>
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
            writer.Write((byte)Why);
            writer.Write(Kitchen ?? "");
            writer.Write(KitchenName ?? "");
            writer.Write(Actor);
            writer.Write(ActorName ?? "");
            writer.Write(Inventory ?? "");
            writer.Write(Name ?? "");
            writer.Write(Ids.Count);
            foreach (ulong id in Ids)
            {
                writer.Write(id);
            }

            ShopSync.WriteRecords(writer, Records);
        }

        return stream.ToArray();
    }

    public static CookAction Deserialize(byte[] bytes)
    {
        bytes ??= Array.Empty<byte>();
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"cooking action format {format}, this version reads {Format}");
        }

        CookAction action = new CookAction
        {
            Kind = (Op)reader.ReadByte(),
            Why = (Reason)reader.ReadByte(),
            Kitchen = reader.ReadString(),
            KitchenName = reader.ReadString(),
            Actor = reader.ReadInt32(),
            ActorName = reader.ReadString(),
            Inventory = reader.ReadString(),
            Name = reader.ReadString(),
        };

        int count = reader.ReadInt32();
        if (count < 0 || count > bytes.Length)
        {
            throw new InvalidDataException($"{count} items in {bytes.Length} bytes");
        }

        for (int i = 0; i < count; i++)
        {
            action.Ids.Add(reader.ReadUInt64());
        }

        ShopSync.ReadRecords(reader, bytes.Length, action.Records);
        return action;
    }

    /// <summary>A copy for the result, with the items the host actually moved (and their records, when asked).</summary>
    public CookAction Done(IEnumerable<ulong> ids, bool withRecords)
    {
        CookAction done = new CookAction
        {
            Kind = Kind, Why = Why, Kitchen = Kitchen, KitchenName = KitchenName, Actor = Actor, ActorName = ActorName, Inventory = Inventory, Name = Name,
        };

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

    public override string ToString() => Kind switch
    {
        Op.Start => $"{(string.IsNullOrEmpty(ActorName) ? "a player" : ActorName)} starts cooking at {KitchenName}",
        Op.End => $"{(string.IsNullOrEmpty(ActorName) ? "the cook" : ActorName)} leaves {KitchenName}",
        Op.Take => $"{Ids.Count} item(s) ({Name}) out of the {Inventory} for {(Why == Reason.Seasoning ? "a seasoning" : "a meal's ingredients")}",
        _ => $"{Ids.Count} {Name} into the {Inventory}{(Why == Reason.PutBack ? " (given back)" : "")}",
    };
}

/// <summary>
/// Cooking in a shared world (backlog A-06): which player holds which kitchen, on every game, and what the cook's game
/// holds in the ingredient screen's slots. The world action itself is <see cref="CookingHandler"/>.
/// </summary>
public static class CookingSync
{
    public const string AreaName = "the household";

    public sealed class Holder
    {
        public int Actor;
        public string Name;
        public string KitchenName;
        public float Since;
    }

    // Kitchen key → who cooks there. The host's is the real one; every other game's follows the results.
    private static readonly Dictionary<string, Holder> s_Kitchens = new Dictionary<string, Holder>();

    // Household items another player's action took (or moved) while this game may hold them in a cooking slot
    private static readonly HashSet<ulong> s_TakenElsewhere = new HashSet<ulong>();

    private static float s_NextTick;
    private static bool s_WasShared;

    public static IReadOnlyDictionary<string, Holder> Kitchens => s_Kitchens;

    public static int TakenElsewhereCount => s_TakenElsewhere.Count;

    /// <summary>Slot items that another player took meanwhile, kept out of the inventory they came from on a put-back.</summary>
    public static int NotPutBack { get; set; }

    /// <summary>The open ingredient screen (its slots hold items out of their inventories), or null.</summary>
    public static IngredientSelectUIScreen IngredientScreen { get; set; }

    /// <summary>An item the game is about to put back into an inventory that must stay out (it was taken from under a slot).</summary>
    [ThreadStatic] public static Item DontPutBack;

    public static bool Shared => WorldActionService.InSharedWorld;

    public static bool TryGetManager(out GameInventoryManager manager) => GameInventoryManager.TryGetInstance(out manager) && manager != null;

    public static Item FindItem(ulong id) => ForagePickHandler.FindItem(id);

    public static string NameOf(Item item) => ShopSync.NameOf(item);

    public static bool IsHousehold(GameInventory inventory) => TryGetManager(out GameInventoryManager manager) && StorageMoveHandler.IsHousehold(manager, inventory);

    // ------------------------------------------------------------------ kitchens

    /// <summary>
    /// A kitchen's key, the same on every game: the home this game shows (A-18e: every home has its own kitchen, at the same
    /// place), its scene's key and the controller's place in the scene.
    /// </summary>
    public static string KitchenKey(CookingController controller, out string name)
    {
        string home = HomeRules.ShownKey;
        string path = PathOf(controller.transform);
        string where = home.Length == 0 ? "the host's home" : HomeRules.PlayerName(home) + "'s home";
        if (WorldActionService.TryGetArea(controller.gameObject, out string key, out string area))
        {
            name = $"the kitchen in {area} ({where})";
            return home + "|" + key + "#" + path;
        }

        name = $"the kitchen of {where}"; // the home's is in no streamed scene
        return home + "|#" + path;
    }

    private static string PathOf(Transform transform)
    {
        StringBuilder path = new StringBuilder(transform.name);
        for (Transform parent = transform.parent; parent != null; parent = parent.parent)
        {
            path.Insert(0, parent.name + "/");
        }

        return path.ToString();
    }

    /// <summary>A request's target number for a kitchen and op (each op its own, so a release and a start do not collide).</summary>
    public static ulong TargetOf(string kitchen, CookAction.Op op)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in kitchen + "#" + (int)op)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    /// <summary>The player cooking at the kitchen now, or null.</summary>
    public static Holder HolderOf(string kitchen) => kitchen != null && s_Kitchens.TryGetValue(kitchen, out Holder holder) ? holder : null;

    /// <summary>Another player than this game's holds the kitchen.</summary>
    public static bool HeldByOther(string kitchen, out Holder holder)
    {
        holder = HolderOf(kitchen);
        return holder != null && holder.Actor != WorldActionService.LocalActorNumber;
    }

    public static void SetHolder(string kitchen, string kitchenName, int actor, string name)
    {
        Holder old = HolderOf(kitchen);
        if (old != null && old.Actor == actor)
        {
            return;
        }

        s_Kitchens[kitchen] = new Holder { Actor = actor, Name = name, KitchenName = kitchenName, Since = Time.realtimeSinceStartup };
        RefreshPrompts();
    }

    public static void ClearHolder(string kitchen, int actor)
    {
        Holder holder = HolderOf(kitchen);
        if (holder != null && (actor == 0 || holder.Actor == actor))
        {
            s_Kitchens.Remove(kitchen);
            RefreshPrompts();
        }
    }

    /// <summary>A kitchen another player cooks at shows its Use prompt disabled on this game.</summary>
    public static void RefreshPrompts()
    {
        try
        {
            foreach (CookingController controller in Object.FindObjectsOfType<CookingController>())
            {
                RefreshPrompt(controller);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Cooking] Could not refresh the kitchens' prompts: " + e.Message);
        }
    }

    public static void RefreshPrompt(CookingController controller)
    {
        if (controller == null || controller.m_InteractToolTip == null)
        {
            return;
        }

        controller.m_InteractToolTip.Enabled = !HeldByOther(KitchenKey(controller, out _), out _);
    }

    /// <summary>
    /// Every frame (<see cref="WorldActionService.EveryFrame"/>): the host frees every kitchen whose cook left the room;
    /// outside a shared world the table is emptied.
    /// </summary>
    public static void Tick()
    {
        bool shared = Shared;
        if (shared && !s_WasShared)
        {
            // BUG-75: the table was emptied when the world stopped being shared, or this game started cooking while alone in
            // the room; the host holds the kitchen it cooks at again before a joiner can ask for it
            CookingHandler.HoldOwnKitchen();
        }

        s_WasShared = shared;
        if (s_Kitchens.Count == 0 && s_TakenElsewhere.Count == 0)
        {
            return;
        }

        if (WorldActionService.LocalIsHost && s_Kitchens.Count > 0 && Time.realtimeSinceStartup >= s_NextTick)
        {
            s_NextTick = Time.realtimeSinceStartup + 1f;
            HashSet<int> inRoom = new HashSet<int>(WorldActionService.PlayersInRoom().Select(p => p.ActorID));
            foreach (KeyValuePair<string, Holder> pair in s_Kitchens.Where(p => !inRoom.Contains(p.Value.Actor)).ToList())
            {
                Debug.Log($"[Cooking] {pair.Value.Name} left the room while cooking at {pair.Value.KitchenName}: the kitchen is free again.");
                ClearHolder(pair.Key, pair.Value.Actor);
                CookingHandler.AnnounceEnd(pair.Key, pair.Value.KitchenName, pair.Value.Actor, pair.Value.Name);
            }
        }

        if (!Shared)
        {
            if (s_Kitchens.Count > 0)
            {
                s_Kitchens.Clear();
                RefreshPrompts();
            }

            s_TakenElsewhere.Clear();
        }
    }

    // ------------------------------------------------------------------ the ingredient screen's slots

    /// <summary>The ingredient screen is open with items in its slots.</summary>
    public static IngredientSelectUIScreen OpenIngredientScreen =>
        IngredientScreen != null && IngredientScreen.isActiveAndEnabled ? IngredientScreen : null;

    /// <summary>The items the open ingredient screen's slots hold, with the inventory each came from.</summary>
    public static List<(Item item, GameInventory from)> SlotItems()
    {
        List<(Item, GameInventory)> items = new List<(Item, GameInventory)>();
        IngredientSelectUIScreen screen = OpenIngredientScreen;
        if (screen?.m_IngredientSelectUIItems == null)
        {
            return items;
        }

        foreach (IngredientSelectUIItem slot in screen.m_IngredientSelectUIItems)
        {
            if (slot != null && slot.m_SelectedIngredient != null)
            {
                items.Add((slot.m_SelectedIngredient, slot.m_ItemSource));
            }
        }

        return items;
    }

    /// <summary>
    /// G-14's inventory message: backpack items held in the open ingredient screen's slots are still this player's
    /// (until the confirmation uses them), so the host's mirror does not lose them meanwhile.
    /// </summary>
    public static PlayerInventory WithSlots(PlayerInventory state)
    {
        if (IngredientScreen == null || !TryGetManager(out GameInventoryManager manager))
        {
            return state;
        }

        foreach ((Item item, GameInventory from) in SlotItems())
        {
            if (from != null && from == manager.Backpack && state.Ids.TryGetValue(from.ID, out List<ulong> ids) && !ids.Contains(item.ID))
            {
                ids.Add(item.ID);
            }
        }

        return state;
    }

    /// <summary>A household item left its inventory by another player's action while this game did not show it there.</summary>
    public static void NoteTakenElsewhere(ulong id)
    {
        if (Shared)
        {
            s_TakenElsewhere.Add(id);
        }
    }

    /// <summary>
    /// A slot's item another player took meanwhile (it was out of its inventory on this game, held in the slot): taken for
    /// another meal, moved by the storage screen, thrown away. The game's put-back must not put it back.
    /// </summary>
    public static bool TakenFromUnder(Item item)
    {
        if (item == null || !Shared)
        {
            return false;
        }

        if (FindItem(item.ID) == null)
        {
            return true; // destroyed
        }

        if (TryGetManager(out GameInventoryManager manager) && manager.TryGetInventory(item, out _))
        {
            return true; // put somewhere by another player's action
        }

        return s_TakenElsewhere.Contains(item.ID);
    }

    public static void ForgetTaken(IEnumerable<ulong> ids)
    {
        foreach (ulong id in ids)
        {
            s_TakenElsewhere.Remove(id);
        }
    }

    // ------------------------------------------------------------------ feedback

    /// <summary>The storage screen's sound for a transfer that cannot happen (the kitchen has none of its own).</summary>
    public static void PlayFailedSound()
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
            Debug.LogWarning("[Cooking] Could not play the failed sound: " + e.Message);
        }
    }

    /// <summary>Into an inventory with the game's code; an item that no longer fits goes in anyway, so nothing is lost.</summary>
    public static void PutIn(GameInventoryManager manager, GameInventory to, Item item, bool prompt)
    {
        if (manager.TryGetInventory(item, out GameInventory other))
        {
            if (other == to)
            {
                return;
            }

            other.Remove(item);
        }

        if (prompt ? to.Add(item, showGainedItemPrompt: true) : to.AddFromTransfer(item))
        {
            return;
        }

        to.SetInventory(item);
        to.m_Items.Add(item);
        manager.InventoryChanged(to);
        Debug.LogWarning($"[Cooking] {NameOf(item)} {item.ID} did not fit the {to.ID} any more; put in over its capacity so it is not lost.");
    }
}

/// <summary>
/// Cooking in a shared world (backlog A-06, <c>docs/systems/16-world-actions.md</c>, Cooking), a global action the host
/// decides: the kitchen (one cook at a time) and the household's half of a meal (pantry ingredients and seasonings taken
/// out, a meal stored in the pantry). The meal itself, its minigames and the cook's own backpack are the cook's game's.
/// <list type="bullet">
/// <item><b>The host's own player</b> acts with the game's code and it is announced.</item>
/// <item><b>A client</b> asks and its game waits for the answer: the kitchen's Use starts cooking only when granted
/// (<see cref="Grant"/> runs the game's own Use), the ingredient screen's confirmation and a pantry seasoning go ahead only
/// when the host has taken the items out of its pantry, a meal for the pantry goes in when the host has put it into its
/// own. Every game repeats the household's half (<see cref="ApplyResult"/>).</item>
/// </list>
/// </summary>
public sealed class CookingHandler : IWorldActionHandler
{
    private sealed class StartContext
    {
        public CookingController Controller;
        public Interactable Sender;
        public Interactable.QuickInteractingArgs Args;
    }

    private sealed class TakeContext
    {
        public CookAction Take;
        public IngredientSelectUIScreen Screen;
        public PrepAndCookSeasoningUIGrid Grid;
        public Item Seasoning;
    }

    private sealed class StoreContext
    {
        public CookAction Store;
        public Item Item;
    }

    /// <summary>The host's own commit or seasoning, as the game's code is about to run it.</summary>
    public sealed class OwnTake
    {
        public CookAction Take;
    }

    /// <summary>The host's own meal into the pantry: what the pantry held before the game's code ran.</summary>
    public sealed class OwnStore
    {
        public GameInventory To;
        public HashSet<ulong> Before;
    }

    private static TakeContext s_Commit;
    private static TakeContext s_Seasoning;
    private static readonly Dictionary<int, object> s_TimedOut = new Dictionary<int, object>();

    // While this mod runs the game's own code for a granted action
    private static bool s_Granting;

    public WorldActionKind Kind => WorldActionKind.Cooking;

    public static bool Granting => s_Granting;

    /// <summary>A client: the ingredient screen's confirmation waits for the host's answer.</summary>
    public static bool CommitPending => s_Commit != null;

    /// <summary>A client: a pantry seasoning waits for the host's answer.</summary>
    public static bool SeasoningPending => s_Seasoning != null;

    // ---- counts for the status
    public static int Requested { get; private set; }
    public static int GrantedHere { get; private set; }
    public static int GrantedLate { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int RefusedOwn { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int AppliedFromOthers { get; private set; }
    public static int ItemsTaken { get; private set; }
    public static int MealsStored { get; private set; }
    public static string LastAction { get; private set; } = "";
    public static string LastRefusal { get; private set; } = "";

    private static int LocalActor => WorldActionService.LocalActorNumber;

    private static string LocalName => WorldActionService.PlayersInRoom().FirstOrDefault(p => p.ActorID == LocalActor)?.Name ?? "this player";

    /// <summary>This game left or joined a room: what it was waiting for in the last one is forgotten.</summary>
    public static void OnRoomChanged()
    {
        s_Commit = null;
        s_Seasoning = null;
        s_TimedOut.Clear();
    }

    // ------------------------------------------------------------------ the game's side: the kitchen

    /// <summary>
    /// Prefix of the kitchen's Use (<c>CookingController.QuickInteractEnd</c>, Used) in a shared world. A kitchen another
    /// player cooks at is refused at once; the host's own Use runs (announced as cooking starts); a client asks the host.
    /// Returns whether the game's own Use should run.
    /// </summary>
    public static bool BeforeUse(CookingController controller, Interactable sender, Interactable.QuickInteractingArgs args)
    {
        if (s_Granting || controller == null || !CookingSync.Shared)
        {
            return true;
        }

        string kitchen = CookingSync.KitchenKey(controller, out string kitchenName);
        if (CookingSync.HeldByOther(kitchen, out CookingSync.Holder holder))
        {
            RefusedOwn++;
            LastRefusal = $"{kitchenName}: {holder.Name} is cooking there";
            Debug.Log($"[Cooking] {LastRefusal}; this player's Use is refused.");
            CookingSync.PlayFailedSound();
            return false;
        }

        if (HomeRules.BlocksKitchen())
        {
            // A-18e: a home whose decider is changing hands (its pantry has nobody to decide it for a moment)
            RefusedOwn++;
            CookingSync.PlayFailedSound();
            return false;
        }

        if (WorldActionService.IsAuthorityFor(""))
        {
            return true;
        }

        // A-18e: who cooks at which home's kitchen is the host's table (the kitchen's key names the home), so the request is
        // global: the host decides it whichever home it shows; the pantry's half goes to the home's decider
        CookAction start = new CookAction { Kind = CookAction.Op.Start, Kitchen = kitchen, KitchenName = kitchenName, Actor = LocalActor, ActorName = LocalName };
        StartContext context = new StartContext { Controller = controller, Sender = sender, Args = args };
        if (WorldActionService.Request(WorldActionKind.Cooking, "", CookingSync.AreaName, CookingSync.TargetOf(kitchen, CookAction.Op.Start), start.Serialize(), context))
        {
            Requested++;
            LastAction = $"asked the host: {start}";
            Debug.Log($"[Cooking] Asked the host to cook at {kitchenName}.");
        }

        return false;
    }

    /// <summary>
    /// The world became shared (a player joined) while this game cooks (BUG-75: started while alone in the room, or the table
    /// was emptied when the last other player left): the host holds the kitchen again and tells everyone, as at a start.
    /// </summary>
    public static void HoldOwnKitchen()
    {
        CookingManager cooking = CookingManager.Exists ? CookingManager.Instance : null;
        CookingController controller = cooking?.CurrentCookingController;
        if (controller == null || cooking.m_CookingGameState == null || !cooking.m_CookingGameState.Enabled || !WorldActionService.IsAuthorityFor(""))
        {
            return;
        }

        Debug.Log($"[Cooking] The world is shared again while this game cooks at {CookingSync.KitchenKey(controller, out _)}: holding it (BUG-75).");
        AfterStartCooking(controller);
    }

    /// <summary>Cooking started on this game (postfix of <c>CookingManager.StartCooking</c>): the host holds the kitchen and tells everyone.</summary>
    public static void AfterStartCooking(CookingController controller)
    {
        if (controller == null || !CookingSync.Shared || !WorldActionService.IsAuthorityFor(""))
        {
            return;
        }

        string kitchen = CookingSync.KitchenKey(controller, out string kitchenName);
        CookingSync.SetHolder(kitchen, kitchenName, LocalActor, LocalName);
        CookAction start = new CookAction { Kind = CookAction.Op.Start, Kitchen = kitchen, KitchenName = kitchenName, Actor = LocalActor, ActorName = LocalName };
        Announce(start, CookingSync.TargetOf(kitchen, CookAction.Op.Start));
    }

    /// <summary>Cooking ended on this game (postfix of <c>CookingManager.EndCooking</c>): the kitchen is free again.</summary>
    public static void AfterEndCooking(CookingController controller)
    {
        CookingSync.IngredientScreen = null;
        s_Commit = null;
        s_Seasoning = null;
        if (controller == null || !CookingSync.Shared)
        {
            return;
        }

        string kitchen = CookingSync.KitchenKey(controller, out string kitchenName);
        if (WorldActionService.IsAuthorityFor(""))
        {
            CookingSync.ClearHolder(kitchen, LocalActor);
            AnnounceEnd(kitchen, kitchenName, LocalActor, LocalName);
            return;
        }

        CookAction end = new CookAction { Kind = CookAction.Op.End, Kitchen = kitchen, KitchenName = kitchenName, Actor = LocalActor, ActorName = LocalName };
        if (WorldActionService.Request(WorldActionKind.Cooking, "", CookingSync.AreaName, CookingSync.TargetOf(kitchen, CookAction.Op.End), end.Serialize(), null))
        {
            Requested++;
            LastAction = $"told the host: {end}";
        }
    }

    /// <summary>The host: a kitchen is free again (its own cook closed it, or the cook left the room).</summary>
    public static void AnnounceEnd(string kitchen, string kitchenName, int actor, string name)
    {
        CookAction end = new CookAction { Kind = CookAction.Op.End, Kitchen = kitchen, KitchenName = kitchenName, Actor = actor, ActorName = name };
        Announce(end, CookingSync.TargetOf(kitchen, CookAction.Op.End));
    }

    // ------------------------------------------------------------------ the game's side: ingredients

    /// <summary>
    /// Prefix of the ingredient screen's confirmation (<c>IngredientSelectUIScreen.ConfirmEndIngredientSelect</c>) in a shared
    /// world. Without pantry items in the slots it runs as always. The host commits and announces the pantry items it used
    /// (<paramref name="own"/>, for the postfix); a client asks the host for them and commits only when granted. Returns
    /// whether the game's own confirmation should run.
    /// </summary>
    public static bool BeforeConfirmIngredients(IngredientSelectUIScreen screen, out OwnTake own)
    {
        own = null;
        if (s_Granting || screen == null || !CookingSync.Shared || !screen.AllIngredientsChosen())
        {
            return true;
        }

        if (s_Commit != null)
        {
            return false; // already asked; the answer commits it
        }

        List<(Item item, GameInventory from)> household = CookingSync.SlotItems().Where(s => CookingSync.IsHousehold(s.from)).ToList();
        if (household.Count == 0)
        {
            return true;
        }

        CookAction take = new CookAction
        {
            Kind = CookAction.Op.Take,
            Why = CookAction.Reason.Ingredients,
            Inventory = household[0].from.ID,
            Name = RecipeName(),
        };

        take.Ids.AddRange(household.Select(h => (ulong)h.item.ID));
        if (HomeRules.BlocksAccess(HomeRules.TagStore(take.Inventory)))
        {
            // A-18d: a meal's pantry ingredients change the home: only for a player its owner lets (a toast says so)
            RefuseCommit(screen, take, "the home's owner has not let this player change it");
            return false;
        }

        if (WorldActionService.IsAuthorityFor("", HomeRules.TagStore(take.Inventory)))
        {
            // The home's decider (A-18e: the host for the home it shows, else the first client showing it): its live pantry
            own = new OwnTake { Take = take };
            return true;
        }

        // An item another player took meanwhile: refused here at once
        Item gone = household.Select(h => h.item).FirstOrDefault(CookingSync.TakenFromUnder);
        if (gone != null)
        {
            RefuseCommit(screen, take, $"{CookingSync.NameOf(gone)} {gone.ID} was taken by another player meanwhile");
            return false;
        }

        TakeContext context = new TakeContext { Take = take, Screen = screen };
        if (WorldActionService.Request(WorldActionKind.Cooking, "", CookingSync.AreaName, take.Ids[0], take.Serialize(), context, HomeRules.TagStore(take.Inventory)))
        {
            s_Commit = context;
            Requested++;
            LastAction = $"asked the host: {take}";
            Debug.Log($"[Cooking] Asked the host for the pantry's ingredients: {take} ({string.Join(", ", household.Select(h => CookingSync.NameOf(h.item)))}).");
        }

        return false;
    }

    private static string RecipeName()
    {
        try
        {
            ItemType recipe = CookingManager.Instance?.ActiveRecipe;
            if (recipe == null)
            {
                return "a recipe";
            }

            string name = recipe.DisplayName();
            return string.IsNullOrEmpty(name) ? recipe.name : name;
        }
        catch (Exception)
        {
            return CookingManager.Instance?.ActiveRecipe?.name ?? "a recipe";
        }
    }

    /// <summary>The host's own confirmation ran: tells everyone which pantry items it used.</summary>
    public static void AfterConfirmIngredients(IngredientSelectUIScreen screen, OwnTake own)
    {
        if (own == null || CookingManager.Instance == null || CookingManager.Instance.UsedIngredients == null)
        {
            return;
        }

        HashSet<ulong> used = new HashSet<ulong>(CookingManager.Instance.UsedIngredients.Where(i => i != null).Select(i => (ulong)i.ID));
        List<ulong> ids = own.Take.Ids.Where(used.Contains).ToList();
        if (ids.Count == 0)
        {
            return; // the game did not commit
        }

        CookAction done = own.Take.Done(ids, withRecords: false);
        ItemsTaken += ids.Count;
        Announce(done, ids[0]);
    }

    /// <summary>A client's ingredient screen waits for the host's answer: undo and cancel wait too.</summary>
    public static bool BlockScreenInput() => s_Commit != null;

    private static void RefuseCommit(IngredientSelectUIScreen screen, CookAction take, string why)
    {
        RefusedHere++;
        LastRefusal = $"{take}: {why}";
        Debug.Log($"[Cooking] This player's meal was refused: {LastRefusal}. Back to the recipes, the ingredients put back.");
        CookingSync.PlayFailedSound();
        try
        {
            if (screen != null && screen.isActiveAndEnabled)
            {
                screen.OnCancelRecipe();
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Cooking] Could not go back to the recipes: " + e);
        }
    }

    /// <summary>
    /// Prefix of the game's put-back of a slot's item (<c>IngredientSelectUIItem.ClearSlot</c>, and the swap in
    /// <c>ConfirmIngredient</c>): an item another player took meanwhile must not go back into the inventory it came from.
    /// </summary>
    public static void BeforePutBack(Item item)
    {
        if (item != null && CookingSync.TakenFromUnder(item))
        {
            CookingSync.DontPutBack = item;
            CookingSync.NotPutBack++;
            Debug.Log($"[Cooking] {CookingSync.NameOf(item)} {item.ID} left its slot; another player took it meanwhile, so it does not go back.");
        }
    }

    // ------------------------------------------------------------------ the game's side: seasonings

    /// <summary>
    /// Prefix of a seasoning's pick (<c>PrepAndCookSeasoningUIGrid.ConfirmSeasoning</c>) in a shared world: a seasoning out of
    /// the pantry. The host takes it (announced by the postfix); a client asks the host and seasons only when granted.
    /// Returns whether the game's own pick should run.
    /// </summary>
    public static bool BeforeSeasoning(PrepAndCookSeasoningUIGrid grid, Item seasoning, out OwnTake own)
    {
        own = null;
        if (s_Granting || grid == null || seasoning == null || !CookingSync.Shared || !grid.m_CanProceed ||
            !CookingSync.TryGetManager(out GameInventoryManager manager))
        {
            return true;
        }

        if (s_Seasoning != null)
        {
            return false; // one at a time; the answer seasons it
        }

        GameInventory pantry = manager.Pantry;
        if (pantry == null || !pantry.Items.Contains(seasoning))
        {
            return true; // the backpack's: the player's own
        }

        if (HomeRules.BlocksAccess(HomeRules.TagStore(pantry.ID)))
        {
            CookingSync.PlayFailedSound(); // A-18d, as the ingredients
            return false;
        }

        CookAction take = new CookAction { Kind = CookAction.Op.Take, Why = CookAction.Reason.Seasoning, Inventory = pantry.ID, Name = CookingSync.NameOf(seasoning) };
        take.Ids.Add(seasoning.ID);
        if (WorldActionService.IsAuthorityFor("", HomeRules.TagStore(pantry.ID)))
        {
            own = new OwnTake { Take = take };
            return true;
        }

        TakeContext context = new TakeContext { Take = take, Grid = grid, Seasoning = seasoning };
        if (WorldActionService.Request(WorldActionKind.Cooking, "", CookingSync.AreaName, seasoning.ID, take.Serialize(), context, HomeRules.TagStore(take.Inventory)))
        {
            s_Seasoning = context;
            Requested++;
            LastAction = $"asked the host: {take}";
            Debug.Log($"[Cooking] Asked the host for {take}.");
        }

        return false;
    }

    /// <summary>The host's own seasoning ran: tells everyone it left the pantry.</summary>
    public static void AfterSeasoning(OwnTake own)
    {
        if (own == null || !CookingSync.TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        List<ulong> gone = own.Take.Ids.Where(id => !manager.Pantry.Items.Any(i => i != null && i.ID == id)).ToList();
        if (gone.Count == 0)
        {
            return;
        }

        ItemsTaken += gone.Count;
        Announce(own.Take.Done(gone, withRecords: false), gone[0]);
    }

    // ------------------------------------------------------------------ the game's side: the meal

    /// <summary>
    /// Prefix of <c>CookingManager.AddResultToInventory</c> in a shared world, for a household inventory (the pantry). The host
    /// stores it with the game's code (announced by the postfix); a client makes the meal (in its own ID range, as the game
    /// does) and asks the host to put it into the pantry. Returns whether the game's own code should run.
    /// </summary>
    public static bool BeforeStoreMeal(CookingManager cooking, GameInventory target, out OwnStore own)
    {
        own = null;
        if (s_Granting || cooking == null || target == null || !CookingSync.Shared || !CookingSync.IsHousehold(target))
        {
            return true;
        }

        if (WorldActionService.IsAuthorityFor("", HomeRules.TagStore(target.ID)))
        {
            own = new OwnStore { To = target, Before = new HashSet<ulong>(target.Items.Where(i => i != null).Select(i => (ulong)i.ID)) };
            return true;
        }

        // The game's own making of the meal (AddResultToInventory's first two lines)
        Item meal = cooking.FinishedVariation.CreateItem();
        meal.GetAspect<MealAspect.Instance>()?.SetMealTextureAndFlavourCombo(cooking.FinishedMealMetTextureTarget, cooking.FinishedMealAchievedFlavourCombo);
        CookAction store = new CookAction { Kind = CookAction.Op.Store, Why = CookAction.Reason.Meal, Inventory = target.ID, Name = CookingSync.NameOf(meal) };
        store.Ids.Add(meal.ID);
        if (AreaState.TryMakeItemRecord(meal.ID, out AreaState.ItemRecord record))
        {
            store.Records.Add(record);
        }

        StoreContext context = new StoreContext { Store = store, Item = meal };
        if (WorldActionService.Request(WorldActionKind.Cooking, "", CookingSync.AreaName, meal.ID, store.Serialize(), context, HomeRules.TagStore(store.Inventory)))
        {
            Requested++;
            LastAction = $"asked the host: {store}";
            Debug.Log($"[Cooking] Asked the host to store {store} (made here as item {meal.ID}).");
        }
        else
        {
            // Not asked (no longer shared): the game's own way
            CookingSync.TryGetManager(out GameInventoryManager manager);
            CookingSync.PutIn(manager, target, meal, prompt: true);
        }

        return false;
    }

    /// <summary>The host's own meal went into the pantry: tells everyone, with its record.</summary>
    public static void AfterStoreMeal(OwnStore own)
    {
        if (own?.To == null)
        {
            return;
        }

        List<ulong> added = own.To.Items.Where(i => i != null && !own.Before.Contains(i.ID)).Select(i => (ulong)i.ID).ToList();
        if (added.Count == 0)
        {
            return;
        }

        CookAction store = new CookAction { Kind = CookAction.Op.Store, Why = CookAction.Reason.Meal, Inventory = own.To.ID, Name = CookingSync.NameOf(CookingSync.FindItem(added[0])) };
        MealsStored++;
        Announce(store.Done(added, withRecords: true), added[0]);
    }

    private static void Announce(CookAction done, ulong target)
    {
        AnnouncedHere++;
        LastAction = $"done here (the host decides the kitchen and the household): {done}";
        Debug.Log($"[Cooking] Done here, telling everyone: {done}.");
        WorldActionService.Announce(WorldActionKind.Cooking, "", CookingSync.AreaName, target, done.Serialize(),
            home: done.Kind == CookAction.Op.Take || done.Kind == CookAction.Op.Store ? HomeRules.TagStore(done.Inventory) : null);
    }

    // ------------------------------------------------------------------ the host

    private static List<Item> Resolve(WorldAction action, CookAction cook, out GameInventory inventory, out string refusal, out string code)
    {
        refusal = null;
        code = null;
        inventory = null;
        List<Item> items = new List<Item>();
        switch (cook.Kind)
        {
            case CookAction.Op.Start:
                if (CookingSync.HolderOf(cook.Kitchen) is CookingSync.Holder holder && holder.Actor != action.RequesterActor)
                {
                    refusal = $"{holder.Name} is cooking at {cook.KitchenName}";
                    code = WorldAction.Reasons.NotReady;
                }

                return items;

            case CookAction.Op.End:
                return items;
        }

        if (!CookingSync.TryGetManager(out GameInventoryManager manager))
        {
            refusal = "no world loaded on the host";
            code = WorldAction.Reasons.NoAuthority;
            return items;
        }

        inventory = StorageMoveHandler.Find(manager, cook.Inventory);
        if (inventory == null || !StorageMoveHandler.IsHousehold(manager, inventory))
        {
            refusal = $"no household inventory {cook.Inventory} here";
            code = WorldAction.Reasons.Unknown;
            return items;
        }

        if (cook.Kind == CookAction.Op.Take)
        {
            // All or nothing: a meal needs every ingredient
            GameInventory from = inventory;
            items.AddRange(cook.Ids.Select(CookingSync.FindItem).Where(i => i != null && from.Items.Contains(i)));
            if (items.Count < cook.Ids.Count)
            {
                int missing = cook.Ids.Count - items.Count;
                refusal = $"{missing} of the {cook.Ids.Count} item(s) are no longer in the {inventory.ID} (someone took them first)";
                code = WorldAction.Reasons.Gone;
                items.Clear();
            }

            return items;
        }

        // Store: the requester's items (a new meal, or items given back) in no inventory here nor in another player's record
        AreaState.ApplyItemRecords(cook.Records.Where(r => CookingSync.FindItem(r.ID) == null));
        string requester = WorldActionService.UserIdOf(action.RequesterActor);
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        foreach (ulong id in cook.Ids)
        {
            Item item = CookingSync.FindItem(id);
            if (item == null)
            {
                continue;
            }

            bool held = manager.TryGetInventory(item, out _);
            bool someoneElse = players != null && players.AllPlayerData.Any(p => p != null && p.HasInventory &&
                !string.Equals(p.UserID, requester, StringComparison.OrdinalIgnoreCase) && p.Inventory.AllIds.Contains(id));
            if (!held && !someoneElse)
            {
                items.Add(item);
            }
        }

        if (items.Count == 0)
        {
            refusal = "the items are not this player's to store (unknown here, or in an inventory already)";
            code = WorldAction.Reasons.Gone;
        }
        else if (!inventory.CanAdd(items))
        {
            refusal = $"the {inventory.ID} is full";
            code = WorldAction.Reasons.NoRoom;
        }

        return items;
    }

    public string Validate(WorldAction action, out string reasonCode)
    {
        Resolve(action, CookAction.Deserialize(action.Data), out _, out string refusal, out reasonCode);
        return refusal;
    }

    public byte[] Apply(WorldAction request)
    {
        CookAction cook = CookAction.Deserialize(request.Data);
        List<Item> items = Resolve(request, cook, out GameInventory inventory, out _, out _);
        CookingSync.TryGetManager(out GameInventoryManager manager);
        CookAction done;
        switch (cook.Kind)
        {
            case CookAction.Op.Start:
                cook.Actor = request.RequesterActor;
                cook.ActorName = request.RequesterName;
                CookingSync.SetHolder(cook.Kitchen, cook.KitchenName, cook.Actor, cook.ActorName);
                done = cook;
                break;

            case CookAction.Op.End:
                cook.Actor = request.RequesterActor;
                cook.ActorName = request.RequesterName;
                CookingSync.ClearHolder(cook.Kitchen, cook.Actor);
                done = cook;
                break;

            case CookAction.Op.Take:
                inventory.Remove(items); // as the game's ingredient screen does: out of the pantry, not destroyed
                ItemsTaken += items.Count;
                done = cook.Done(items.Select(i => (ulong)i.ID), withRecords: false);
                break;

            default:
                foreach (Item item in items)
                {
                    CookingSync.PutIn(manager, inventory, item, prompt: false);
                }

                // The requester's mirror (G-14) never holds them as well
                NetworkPlayerData record = NetworkPlayerSaveDataManager.Instance?.FindRecord(WorldActionService.UserIdOf(request.RequesterActor));
                if (record != null && record.HasInventory)
                {
                    HashSet<ulong> stored = new HashSet<ulong>(items.Select(i => (ulong)i.ID));
                    foreach (List<ulong> ids in record.Inventory.Ids.Values)
                    {
                        ids.RemoveAll(stored.Contains);
                    }
                }

                if (cook.Why == CookAction.Reason.Meal)
                {
                    MealsStored += items.Count;
                }

                done = cook.Done(items.Select(i => (ulong)i.ID), withRecords: true);
                break;
        }

        DecidedForOthers++;
        LastAction = $"done here for {request.RequesterName}: {done}";
        Debug.Log($"[Cooking] Done here for {request.RequesterName}: {done}.");
        return done.Serialize();
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        CookAction cook = CookAction.Deserialize(result.Data);
        bool mine = result.RequesterActor != 0 && result.RequesterActor == LocalActor;
        if (mine && s_TimedOut.TryGetValue(result.RequestID, out object late))
        {
            s_TimedOut.Remove(result.RequestID);
            GrantedLate++;
            Debug.LogWarning($"[Cooking] {cook}: the host's answer came after this game had given up on it; the host's decision stands.");
            ApplyLate(cook, late);
        }

        switch (cook.Kind)
        {
            case CookAction.Op.Start:
                CookingSync.SetHolder(cook.Kitchen, cook.KitchenName, cook.Actor, cook.ActorName);
                break;

            case CookAction.Op.End:
                CookingSync.ClearHolder(cook.Kitchen, cook.Actor);
                break;
        }

        if (result.DoneByActor == LocalActor || !CookingSync.TryGetManager(out GameInventoryManager manager))
        {
            return; // this game did it: the game's code (or Apply) took care of its inventories
        }

        int changed = 0;
        GameInventory inventory = StorageMoveHandler.Find(manager, cook.Inventory);
        if (cook.Kind == CookAction.Op.Take && inventory != null)
        {
            foreach (ulong id in cook.Ids)
            {
                Item item = CookingSync.FindItem(id);
                if (item != null && inventory.Items.Contains(item))
                {
                    inventory.Remove(item);
                    changed++;
                }
                else if (!mine && item != null && !manager.TryGetInventory(item, out _))
                {
                    CookingSync.NoteTakenElsewhere(id); // maybe in this game's ingredient slot
                }
            }
        }
        else if (cook.Kind == CookAction.Op.Store && inventory != null)
        {
            AreaState.ApplyItemRecords(cook.Records.Where(r => CookingSync.FindItem(r.ID) == null));
            foreach (ulong id in cook.Ids)
            {
                Item item = CookingSync.FindItem(id);
                if (item == null || inventory.Items.Contains(item))
                {
                    continue;
                }

                if (manager.TryGetInventory(item, out GameInventory other) && !StorageMoveHandler.IsHousehold(manager, other) && !mine)
                {
                    Debug.LogWarning($"[Cooking] {cook}: item {id} is in this player's {other.ID} here; not put into the {inventory.ID} as well.");
                    continue;
                }

                CookingSync.PutIn(manager, inventory, item, prompt: false);
                changed++;
            }

            CookingSync.ForgetTaken(cook.Ids);
        }

        if (!mine && (changed > 0 || cook.Kind == CookAction.Op.Start || cook.Kind == CookAction.Op.End))
        {
            AppliedFromOthers++;
            LastAction = $"applied ({(result.IsAuthorityOwn ? result.DoneByName : result.RequesterName)}): {cook}";
            Debug.Log($"[Cooking] Applied here: {cook} ({(result.IsAuthorityOwn ? "by " + result.DoneByName : "asked by " + result.RequesterName)}).");
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        CookAction cook = CookAction.Deserialize(result.Data);
        GrantedHere++;
        switch (requestContext)
        {
            case StartContext start:
                GrantStart(cook, start);
                break;

            case TakeContext take when take.Take.Why == CookAction.Reason.Seasoning:
                if (s_Seasoning == take)
                {
                    s_Seasoning = null;
                }

                GrantSeasoning(cook, take);
                break;

            case TakeContext take:
                if (s_Commit == take)
                {
                    s_Commit = null;
                }

                GrantCommit(cook, take);
                break;

            case StoreContext store:
                GrantStore(cook, store);
                break;
        }
    }

    private static void GrantStart(CookAction cook, StartContext start)
    {
        CookingSync.SetHolder(cook.Kitchen, cook.KitchenName, LocalActor, LocalName);
        CookingManager cooking = CookingManager.Instance;
        if (start.Controller == null || !start.Controller.isActiveAndEnabled || cooking == null || cooking.m_CookingGameState == null || cooking.m_CookingGameState.Enabled)
        {
            Debug.LogWarning($"[Cooking] {cook}: granted, but this player can no longer start cooking there; freeing the kitchen.");
            AfterEndCooking(start.Controller);
            return;
        }

        s_Granting = true;
        try
        {
            ((Interactable.IVerbQuickInteract)start.Controller).QuickInteractEnd(start.Sender, Holdable.QuickUsingEndReason.Used, start.Args);
        }
        catch (Exception e)
        {
            Debug.LogError($"[Cooking] {cook}: the game's Use failed: {e}");
        }
        finally
        {
            s_Granting = false;
        }

        LastAction = $"cooking after the host's grant: {cook}";
        Debug.Log($"[Cooking] The host granted the kitchen: cooking at {cook.KitchenName}.");
    }

    private static void GrantCommit(CookAction cook, TakeContext take)
    {
        IngredientSelectUIScreen screen = take.Screen;
        if (screen != null && screen.isActiveAndEnabled && screen.AllIngredientsChosen())
        {
            s_Granting = true;
            try
            {
                screen.ConfirmEndIngredientSelect();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Cooking] {cook}: the game's confirmation failed: {e}");
            }
            finally
            {
                s_Granting = false;
            }

            ItemsTaken += cook.Ids.Count;
            LastAction = $"cooking after the host gave the pantry's ingredients: {cook}";
            Debug.Log($"[Cooking] The host gave the pantry's ingredients ({cook.Ids.Count}); preparing the meal.");
            return;
        }

        Debug.LogWarning($"[Cooking] {cook}: granted, but the ingredient screen is gone; giving them back to the {cook.Inventory}.");
        GiveBack(cook);
    }

    private static void GrantSeasoning(CookAction cook, TakeContext take)
    {
        PrepAndCookSeasoningUIGrid grid = take.Grid;
        if (grid != null && grid.isActiveAndEnabled && take.Seasoning != null)
        {
            s_Granting = true;
            try
            {
                grid.m_CanProceed = true; // it could when the player picked it
                grid.ConfirmSeasoning(take.Seasoning);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Cooking] {cook}: the game's seasoning failed: {e}");
            }
            finally
            {
                s_Granting = false;
            }

            ItemsTaken += cook.Ids.Count;
            LastAction = $"seasoned after the host gave it: {cook}";
            return;
        }

        Debug.LogWarning($"[Cooking] {cook}: granted, but the seasoning grid is gone; giving it back to the {cook.Inventory}.");
        GiveBack(cook);
    }

    private static void GrantStore(CookAction cook, StoreContext store)
    {
        if (!CookingSync.TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        GameInventory to = StorageMoveHandler.Find(manager, cook.Inventory);
        Item item = store.Item ?? CookingSync.FindItem(cook.Ids.FirstOrDefault());
        if (to == null || item == null)
        {
            return;
        }

        bool meal = cook.Why == CookAction.Reason.Meal;
        CookingSync.PutIn(manager, to, item, prompt: meal);
        if (meal)
        {
            MealsStored++;
            try
            {
                SFXController.Instance.PlayGlobalUISound(Singleton<AudioManager>.Instance.AudioLibrary.CookingUISfxCollection.MealStoreInBackpack);
            }
            catch (Exception)
            {
                // a sound only
            }
        }

        LastAction = $"stored after the host's answer: {cook}";
        Debug.Log($"[Cooking] The host stored it: {cook}.");
    }

    /// <summary>Items the host took for this game that it cannot use any more go back into the household inventory.</summary>
    private static void GiveBack(CookAction take)
    {
        CookAction back = new CookAction { Kind = CookAction.Op.Store, Why = CookAction.Reason.PutBack, Inventory = take.Inventory, Name = take.Name };
        back.Ids.AddRange(take.Ids);
        if (WorldActionService.Request(WorldActionKind.Cooking, "", CookingSync.AreaName, back.Ids[0], back.Serialize(), new StoreContext { Store = back },
                HomeRules.TagStore(back.Inventory)))
        {
            Requested++;
        }
    }

    /// <summary>A result that came after this game timed out its request: carried out now.</summary>
    private static void ApplyLate(CookAction cook, object context)
    {
        switch (context)
        {
            case TakeContext:
                // This game cancelled (the ingredients went back on its copy); the host took them: they go back
                GiveBack(cook);
                break;

            case StoreContext store when CookingSync.TryGetManager(out GameInventoryManager manager):
                // The meal went into this player's backpack meanwhile; the host's pantry has it
                GameInventory to = StorageMoveHandler.Find(manager, cook.Inventory);
                Item item = store.Item ?? CookingSync.FindItem(cook.Ids.FirstOrDefault());
                if (to != null && item != null)
                {
                    CookingSync.PutIn(manager, to, item, prompt: false);
                }

                break;

            case StartContext:
                // Granted after this game gave up: free the kitchen again
                AfterEndCooking(((StartContext)context).Controller);
                break;
        }
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        bool timedOut = refusal.ReasonCode == WorldAction.Reasons.NoAnswer;
        if (timedOut && requestContext != null && !(requestContext is TakeContext { Take.Why: CookAction.Reason.Seasoning }))
        {
            s_TimedOut[refusal.RequestID] = requestContext;
        }

        string why = $"{refusal.ReasonCode} ({refusal.Reason}" + (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        switch (requestContext)
        {
            case StartContext start:
                RefusedHere++;
                LastRefusal = $"the kitchen: {why}";
                Debug.Log($"[Cooking] This player's Use of the kitchen was refused: {why}.");
                CookingSync.PlayFailedSound();
                break;

            case TakeContext take when take.Take.Why == CookAction.Reason.Seasoning:
                if (s_Seasoning == take)
                {
                    s_Seasoning = null;
                }

                RefusedHere++;
                LastRefusal = $"{take.Take}: {why}";
                Debug.Log($"[Cooking] This player's seasoning was refused: {LastRefusal}.");
                CookingSync.PlayFailedSound();
                break;

            case TakeContext take:
                if (s_Commit == take)
                {
                    s_Commit = null;
                }

                RefuseCommit(take.Screen, take.Take, why);
                break;

            case StoreContext store:
                RefusedHere++;
                LastRefusal = $"{store.Store}: {why}";
                if (store.Item != null && CookingSync.TryGetManager(out GameInventoryManager manager) && store.Store.Why == CookAction.Reason.Meal)
                {
                    // Never lost: into this player's backpack instead
                    Debug.Log($"[Cooking] The pantry did not take the meal ({why}); it goes into this player's backpack.");
                    CookingSync.PutIn(manager, manager.Backpack, store.Item, prompt: true);
                }
                else
                {
                    Debug.LogWarning($"[Cooking] {LastRefusal}.");
                }

                break;
        }
    }
}
