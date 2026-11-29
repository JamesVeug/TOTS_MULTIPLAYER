using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RealtimeService;
using TotS;
using TotS.Foraging;
using TotS.Items;
using TotS.Scripts.Foraging;
using UnityEngine;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// One egg spawner's state in one home (A-18e, <see cref="HomeEggs"/>): what the game keeps in the spawner's three behaviours
/// (<c>ItemSpawnerLocation</c>, <c>ItemSpawner</c>, <c>SpawnCountOverrideOnePerUnlockedChicken</c>), as the game saves them,
/// plus the two fields it does not save (the location's state, the spawner's activation flag).
/// </summary>
public sealed class EggSpawnerState
{
    /// <summary>The spawner's area (a world tile's key) and its static item ID there: the same on every game.</summary>
    public string AreaKey = "";
    public ulong Target;

    public long LastRefresh;
    public int DaysToRefresh;
    public byte LocationState;
    public bool ForceSpawn;
    public int InitialCount = -1;
    public bool Prevent;

    /// <summary>The laying streak (better eggs after days of feed).</summary>
    public float Streak;

    /// <summary>The spawner's eggs (item IDs; an egg's harvestable state and quality are its item's own data).</summary>
    public List<ulong> Items = new List<ulong>();

    public string Key => HomeEggs.KeyOf(AreaKey, Target);

    /// <summary>
    /// A spawner of a home that has none kept yet (a new home, or one from before A-18e): as the game leaves a spawner with no
    /// saved data (<c>ClearPersistentData</c>): no eggs, its refresh due at once.
    /// </summary>
    public static EggSpawnerState Fresh(string areaKey, ulong target) => new EggSpawnerState
    {
        AreaKey = areaKey ?? "",
        Target = target,
        LastRefresh = HomeEggs.Today(),
        DaysToRefresh = int.MinValue,
        LocationState = (byte)ItemSpawnerLocation.RefreshState.Unknown,
        InitialCount = -1,
    };

    public EggSpawnerState Clone() => new EggSpawnerState
    {
        AreaKey = AreaKey,
        Target = Target,
        LastRefresh = LastRefresh,
        DaysToRefresh = DaysToRefresh,
        LocationState = LocationState,
        ForceSpawn = ForceSpawn,
        InitialCount = InitialCount,
        Prevent = Prevent,
        Streak = Streak,
        Items = Items.ToList(),
    };

    public void Write(BinaryWriter writer)
    {
        writer.Write(AreaKey ?? "");
        writer.Write(Target);
        writer.Write(LastRefresh);
        writer.Write(DaysToRefresh);
        writer.Write(LocationState);
        writer.Write(ForceSpawn);
        writer.Write(InitialCount);
        writer.Write(Prevent);
        writer.Write(Streak);
        writer.Write(Items.Count);
        foreach (ulong id in Items)
        {
            writer.Write(id);
        }
    }

    public static EggSpawnerState Read(BinaryReader reader)
    {
        EggSpawnerState state = new EggSpawnerState
        {
            AreaKey = reader.ReadString(),
            Target = reader.ReadUInt64(),
            LastRefresh = reader.ReadInt64(),
            DaysToRefresh = reader.ReadInt32(),
            LocationState = reader.ReadByte(),
            ForceSpawn = reader.ReadBoolean(),
            InitialCount = reader.ReadInt32(),
            Prevent = reader.ReadBoolean(),
            Streak = reader.ReadSingle(),
        };

        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            state.Items.Add(reader.ReadUInt64());
        }

        return state;
    }
}

/// <summary>
/// Each home's eggs (A-18e, <c>docs/systems/22-homes.md</c>, section 13). The game's egg spawners (one per chicken,
/// <c>SpawnCountOverrideOnePerUnlockedChicken</c>, at the coop) are static items of a homestead tile, one set for every home:
/// at a refresh each takes one feed of the live chicken trough for an egg. Now:
/// <list type="bullet">
/// <item><b>A home's eggs are its items</b>: <see cref="HomeLayer"/> keeps them with its placed items (hidden and shown with
/// the home, in its snapshots and copies, the base's switched off and still written by their tile).</item>
/// <item><b>The spawners' state is each home's</b> (<see cref="EggSpawnerState"/>, in <see cref="HomeRecord.Eggs"/>; the
/// base's kept here while another home shows, and given to the game's writes then). A switch takes the old home's state
/// out of the live spawners and puts the new home's in.</item>
/// <item><b>Laying:</b> the shown home's decider (<c>WorldActionService.IsAuthorityFor(area, home)</c>: the host for the home
/// it shows, else the first client showing it, A-18c) refreshes the spawners with the game's own code from that home's
/// trough, which its game shows, and announces it with the home (<see cref="ForageRefreshHandler"/>, with the feed eaten);
/// the other games showing that home take it. A home nobody shows lays nothing, as a place no player is near: when its
/// decider comes to show it, the game's own refresh catches up (<see cref="CatchUp"/>), once, as after a load.</item>
/// <item><b>A pick</b> of an egg is a home action, decided by the home's decider (<c>ForageableItem_Patches</c>), checked
/// against who may change the home (A-18d) as a harvest is.</item>
/// </list>
/// </summary>
internal static class HomeEggs
{
    private static readonly Dictionary<string, EggSpawnerState> s_Base = new Dictionary<string, EggSpawnerState>(StringComparer.Ordinal);
    private static readonly HashSet<ItemType> s_EggTypes = new HashSet<ItemType>();
    private static float s_NextTypeScan;

    public static int Swaps { get; private set; }
    public static int CatchUps { get; private set; }
    public static int BaseWrites { get; private set; }
    public static int FeedTaken { get; private set; }
    public static string LastSwap { get; private set; } = "";

    public static string KeyOf(string areaKey, ulong target) => $"{areaKey}#{target}";

    public static long Today() =>
        Singleton<TotS.DateTime.DateTimeManager>.TryGetInstance(out TotS.DateTime.DateTimeManager clock) && clock != null
            ? clock.CurrentDateTime.Date.GetTotalDays()
            : 0L;

    // ------------------------------------------------------------------ what an egg spawner and an egg are

    private static SpawnCountOverrideOnePerUnlockedChicken ChickenOf(ItemSpawner spawner) =>
        spawner != null ? spawner.GetComponent<SpawnCountOverrideOnePerUnlockedChicken>() : null;

    public static bool IsEggSpawner(ItemSpawner spawner) => ChickenOf(spawner) != null;

    public static bool IsEggLocation(ItemSpawnerLocation location) =>
        location != null && location.GetComponentInChildren<SpawnCountOverrideOnePerUnlockedChicken>(true) != null;

    /// <summary>An egg in the world (a chicken's, not yet picked): its item type is what an egg spawner grows.</summary>
    public static bool IsEgg(Item item)
    {
        if (item == null || item.CurrentContext != ForageableAspect.ContextId || item.ItemType == null)
        {
            return false;
        }

        if (s_EggTypes.Count == 0 && Time.unscaledTime >= s_NextTypeScan)
        {
            s_NextTypeScan = Time.unscaledTime + 5f;
            _ = LiveSpawners(live: false).ToList(); // notes the types
        }

        return s_EggTypes.Contains(item.ItemType);
    }

    /// <summary>
    /// The egg spawners loaded and live here (with <paramref name="live"/> false: loaded, its scene maybe not live yet, as at
    /// its post-load), with their area and static ID.
    /// </summary>
    public static IEnumerable<(ItemSpawner spawner, string areaKey, ulong target)> LiveSpawners(string onlyArea = null, bool live = true)
    {
        foreach (SpawnCountOverrideOnePerUnlockedChicken chicken in UnityEngine.Object.FindObjectsOfType<SpawnCountOverrideOnePerUnlockedChicken>())
        {
            ItemSpawner spawner = chicken != null ? chicken.m_Spawner : null;
            if (spawner == null || !ForageRefreshHandler.TryKey(spawner, out string areaKey, out _, out ulong target) ||
                (onlyArea != null && areaKey != onlyArea) || (live && !WorldActionService.IsAreaLive(areaKey)))
            {
                continue;
            }

            ItemType type = spawner.m_Location?.DatabaseEntry?.CollectedItemType;
            if (type != null)
            {
                s_EggTypes.Add(type);
            }

            yield return (spawner, areaKey, target);
        }
    }

    /// <summary>The home a change to the eggs changes, in a room: the one this game shows. Null outside a room.</summary>
    public static string Tag() => WorldActionService.InSharedWorld ? HomeRules.ShownKey : null;

    /// <summary>Whether this game lays (and decides picks of) the eggs of the home it shows, in that area.</summary>
    public static bool Decides(string areaKey) => WorldActionService.IsAuthorityFor(areaKey, Tag());

    /// <summary>A spawner's refresh at a date or season change runs here (an egg spawner: the shown home's decider).</summary>
    public static bool DecidesSpawner(ItemSpawnerLocation location, string areaKey) =>
        IsEggLocation(location) ? Decides(areaKey) : WorldActionService.IsAuthorityFor(areaKey);

    // ------------------------------------------------------------------ live state

    public static EggSpawnerState Capture(ItemSpawner spawner, string areaKey, ulong target)
    {
        ItemSpawnerLocation location = spawner.m_Location;
        SpawnCountOverrideOnePerUnlockedChicken chicken = ChickenOf(spawner);
        return new EggSpawnerState
        {
            AreaKey = areaKey,
            Target = target,
            LastRefresh = location != null ? location.m_LastRefreshDate : Today(),
            DaysToRefresh = location != null ? location.m_DaysRemainingToRefresh : int.MinValue,
            LocationState = (byte)(location != null ? location.m_CurrentState : ItemSpawnerLocation.RefreshState.Unknown),
            ForceSpawn = spawner.m_ForceSpawn,
            InitialCount = spawner.m_RefreshInitialHarvestableCount,
            Prevent = spawner.m_PreventForageableActivation,
            Streak = chicken != null ? chicken.m_CurrentStreakValue : 0f,
            Items = (spawner.m_CurrentItems ?? new List<Item>()).Where(i => i != null).Select(i => (ulong)i.ID).ToList(),
        };
    }

    /// <summary>Puts a home's state into a live spawner, as the game's own read leaves it (its items hooked again).</summary>
    public static void Apply(ItemSpawner spawner, EggSpawnerState state)
    {
        ItemManager manager = Singleton<ItemManager>.Instance;
        List<Item> items = state.Items.Select(id => manager.TryGetItem(ItemID.Create(id), out Item item) ? item : null).Where(i => i != null).ToList();
        foreach (Item old in (spawner.m_CurrentItems ?? new List<Item>()).Where(i => i != null))
        {
            spawner.UnhookItemEvents(old);
        }

        spawner.m_CurrentItems = items;
        foreach (Item item in items)
        {
            spawner.HookItemEvents(item);
        }

        spawner.m_ForceSpawn = state.ForceSpawn;
        spawner.m_RefreshInitialHarvestableCount = state.InitialCount;
        spawner.m_PreventForageableActivation = state.Prevent;
        if (Singleton<ItemSpawnerManager>.TryGetInstance(out ItemSpawnerManager queue) && queue != null)
        {
            queue.UnregisterItemSpawner(spawner); // a refresh still queued was the other home's
        }

        ItemSpawnerLocation location = spawner.m_Location;
        if (location != null)
        {
            location.m_LastRefreshDate = state.LastRefresh;
            location.m_DaysRemainingToRefresh = state.DaysToRefresh;
            location.m_CurrentState = (ItemSpawnerLocation.RefreshState)state.LocationState;
        }

        SpawnCountOverrideOnePerUnlockedChicken chicken = ChickenOf(spawner);
        if (chicken != null)
        {
            chicken.m_CurrentStreakValue = state.Streak;
            chicken.m_ItemUsedToMakeCurrentEgg = null;
            chicken.m_DateLastEggWasSpawned = default; // as after a load (the game does not save it)
        }
    }

    /// <summary>The live spawners' state merged into a home's list (spawners not loaded here keep their last state).</summary>
    public static List<EggSpawnerState> CaptureInto(List<EggSpawnerState> kept, string onlyArea = null)
    {
        Dictionary<string, EggSpawnerState> byKey = (kept ?? new List<EggSpawnerState>()).GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.Last());
        int live = 0;
        foreach ((ItemSpawner spawner, string areaKey, ulong target) in LiveSpawners(onlyArea))
        {
            byKey[KeyOf(areaKey, target)] = Capture(spawner, areaKey, target);
            live++;
        }

        return live == 0 && kept == null ? null : byKey.Values.ToList();
    }

    /// <summary>A home's state into the live spawners (a spawner it has none for: fresh); returns how many.</summary>
    public static int ApplyAll(List<EggSpawnerState> states, string why, string onlyArea = null)
    {
        Dictionary<string, EggSpawnerState> byKey = (states ?? new List<EggSpawnerState>()).GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.Last());
        int applied = 0;
        int eggs = 0;
        foreach ((ItemSpawner spawner, string areaKey, ulong target) in LiveSpawners(onlyArea).ToList())
        {
            EggSpawnerState state = byKey.TryGetValue(KeyOf(areaKey, target), out EggSpawnerState kept) ? kept : EggSpawnerState.Fresh(areaKey, target);
            Apply(spawner, state);
            applied++;
            eggs += spawner.m_CurrentItems.Count;
        }

        if (applied > 0)
        {
            Swaps++;
            LastSwap = $"{why}: {applied} egg spawner(s), {eggs} egg(s){(states == null ? " (none kept: fresh)" : "")}";
            if (Configs.Debug_TraceLogging)
            {
                Debug.Log($"[Homes] Eggs: {LastSwap}.");
            }
        }

        return applied;
    }

    // ------------------------------------------------------------------ the base (the game's own home) while another shows

    /// <summary>Leaving the game's own home: the base's spawner state kept here (the game's writes give it while another shows).</summary>
    public static void KeepBase(string onlyArea = null)
    {
        foreach ((ItemSpawner spawner, string areaKey, ulong target) in LiveSpawners(onlyArea, live: onlyArea == null))
        {
            s_Base[KeyOf(areaKey, target)] = Capture(spawner, areaKey, target);
        }
    }

    /// <summary>The base's states as kept (a copy or snapshot of the host's home taken while another shows).</summary>
    public static List<EggSpawnerState> BaseStates() => s_Base.Count == 0 ? null : s_Base.Values.Select(s => s.Clone()).ToList();

    /// <summary>A snapshot of the host's home from its decider (A-18c) while another shows here: its spawners' states become the base's.</summary>
    public static void KeepBaseStates(List<EggSpawnerState> states)
    {
        foreach (EggSpawnerState state in states ?? new List<EggSpawnerState>())
        {
            s_Base[state.Key] = state.Clone();
        }
    }

    /// <summary>Back at the game's own home: the base's state (the host's copy, else as kept) into the live spawners.</summary>
    public static int ApplyBase(List<EggSpawnerState> fromCopy, string why)
    {
        Dictionary<string, EggSpawnerState> states = new Dictionary<string, EggSpawnerState>(s_Base);
        foreach (EggSpawnerState state in fromCopy ?? new List<EggSpawnerState>())
        {
            states[state.Key] = state;
        }

        int applied = 0;
        foreach ((ItemSpawner spawner, string areaKey, ulong target) in LiveSpawners().ToList())
        {
            if (states.TryGetValue(KeyOf(areaKey, target), out EggSpawnerState state))
            {
                Apply(spawner, state);
                applied++;
            }
        }

        s_Base.Clear();
        if (applied > 0)
        {
            Swaps++;
            LastSwap = $"{why}: {applied} egg spawner(s) of the host's home back";
        }

        return applied;
    }

    /// <summary>
    /// A prefix's question on a spawner behaviour's write while another home shows: the base's state to write instead (null:
    /// write the live one).
    /// </summary>
    public static EggSpawnerState BaseFor(MonoBehaviour behaviour)
    {
        if (!HomeLayer.ShowsOther || s_Base.Count == 0 || behaviour == null)
        {
            return null;
        }

        ItemSpawner spawner = behaviour as ItemSpawner ?? behaviour.GetComponent<ItemSpawner>() ?? behaviour.GetComponentInChildren<ItemSpawner>(true);
        if (spawner == null || !IsEggSpawner(spawner) || !ForageRefreshHandler.TryKey(spawner, out string areaKey, out _, out ulong target))
        {
            return null;
        }

        if (!s_Base.TryGetValue(KeyOf(areaKey, target), out EggSpawnerState state))
        {
            return null;
        }

        BaseWrites++;
        return state;
    }

    public static void ResetWorld()
    {
        s_Base.Clear();
        s_EggTypes.Clear();
        s_NextTypeScan = 0f;
    }

    // ------------------------------------------------------------------ laying

    /// <summary>
    /// The refresh as an egg spawner's scene loads while another home shows here (true: skipped): the spawner has just read
    /// the base's state; <see cref="HomeLayer"/> puts the shown home's in, then <see cref="CatchUp"/> runs the game's refresh.
    /// </summary>
    public static bool SkipLoadRefresh(ItemSpawnerLocation location) => HomeLayer.ShowsOther && IsEggLocation(location);

    /// <summary>
    /// The game's own refresh of every live egg spawner (<c>ItemSpawnerLocation.TryRefresh</c>: only those whose day has
    /// come), on the game that decides the eggs of the home it shows: after a switch, a tile's load under another home, or
    /// this game coming to decide its home. A home nobody showed laid nothing meanwhile; this lays once, as the game does
    /// for a place no player was near.
    /// </summary>
    public static void CatchUp(string why, string onlyArea = null)
    {
        int ran = 0;
        foreach ((ItemSpawner spawner, string areaKey, ulong _) in LiveSpawners(onlyArea).ToList())
        {
            ItemSpawnerLocation location = spawner.m_Location;
            if (location == null || !Decides(areaKey) || HomeLayer.Busy)
            {
                continue;
            }

            long days = Today() - location.m_LastRefreshDate;
            if (location.m_SpawnedItemsEnabled && location.IsInSeason() && days >= location.m_DaysRemainingToRefresh)
            {
                ran++;
            }

            location.TryRefresh();
        }

        if (ran > 0)
        {
            CatchUps++;
            Debug.Log($"[Homes] Eggs of {HomeRules.HomeName(HomeRules.ShownKey)}: {ran} egg spawner(s) refreshed ({why}).");
        }
    }

    /// <summary>Whether an egg spawner's refresh is under way (its feed taken, its egg not made yet): a switch waits for it.</summary>
    public static bool Laying() =>
        LiveSpawners().Any(s => ChickenOf(s.spawner)?.m_ItemUsedToMakeCurrentEgg != null ||
                                (Singleton<ItemSpawnerManager>.TryGetInstance(out ItemSpawnerManager queue) && queue != null && queue.m_DirtyItemSpawners.Contains(s.spawner)));

    /// <summary>A prefix of <c>ItemSpawner.DoItemsRefresh</c>: the feed an egg spawner's refresh ate (before the game destroys it), else 0.</summary>
    public static ulong FeedEaten(ItemSpawner spawner, ItemSpawner.RefreshReason reason)
    {
        if (reason == ItemSpawner.RefreshReason.DestroyedOne)
        {
            return 0UL;
        }

        Item feed = ChickenOf(spawner)?.m_ItemUsedToMakeCurrentEgg;
        return feed != null ? (ulong)feed.ID : 0UL;
    }

    /// <summary>The streak of an egg spawner (NaN: not an egg spawner).</summary>
    public static float StreakOf(ItemSpawner spawner)
    {
        SpawnCountOverrideOnePerUnlockedChicken chicken = ChickenOf(spawner);
        return chicken != null ? chicken.m_CurrentStreakValue : float.NaN;
    }

    /// <summary>Another game showing this home: the decider's laying streak, taken by an egg spawner here.</summary>
    public static void TakeStreak(ItemSpawner spawner, float streak)
    {
        SpawnCountOverrideOnePerUnlockedChicken chicken = ChickenOf(spawner);
        if (chicken != null && !float.IsNaN(streak))
        {
            chicken.m_CurrentStreakValue = streak;
        }
    }

    /// <summary>
    /// Another game showing this home: the decider's refresh ate this feed of the home's trough (shown here): it goes from
    /// the trough here too, as the game's own refresh destroys it.
    /// </summary>
    public static void TakeFeed(IEnumerable<ulong> eaten)
    {
        TotS.Inventory.Inventory trough = GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) && inventories != null ? inventories.ChickenTrough : null;
        ItemManager manager = Singleton<ItemManager>.Instance;
        foreach (ulong id in eaten ?? Enumerable.Empty<ulong>())
        {
            if (!manager.TryGetItem(ItemID.Create(id), out Item feed) || trough == null || !trough.Items.Contains(feed))
            {
                continue;
            }

            trough.Remove(feed);
            manager.DestroyItem(feed);
            FeedTaken++;
        }
    }

    // ------------------------------------------------------------------ the test aid

    private static object Describe(EggSpawnerState state) => new
    {
        spawner = $"{System.IO.Path.GetFileNameWithoutExtension(state.AreaKey)}#{state.Target}",
        eggs = state.Items.Count,
        lastRefreshDay = state.LastRefresh,
        daysToRefresh = state.DaysToRefresh == int.MinValue ? "due" : state.DaysToRefresh.ToString(),
        streak = Math.Round(state.Streak, 2),
    };

    public static object Report()
    {
        List<(ItemSpawner spawner, string areaKey, ulong target)> live = LiveSpawners().ToList();
        return new
        {
            shown = HomeRules.HomeName(HomeRules.ShownKey),
            decidesHere = live.Count > 0 ? Decides(live[0].areaKey) : (bool?)null,
            live = live.Select(s => new
            {
                spawner = $"{System.IO.Path.GetFileNameWithoutExtension(s.areaKey)}#{s.target}",
                eggs = s.spawner.m_CurrentItems?.Count(i => i != null) ?? 0,
                eggIds = s.spawner.m_CurrentItems?.Where(i => i != null).Select(i => (ulong)i.ID).ToList(),
                shown = s.spawner.m_CurrentItems?.Count(i => i?.ContextGameObject != null && i.ContextGameObject.activeInHierarchy) ?? 0,
                lastRefreshDay = s.spawner.m_Location?.m_LastRefreshDate,
                daysToRefresh = s.spawner.m_Location?.m_DaysRemainingToRefresh,
                streak = Math.Round(ChickenOf(s.spawner)?.m_CurrentStreakValue ?? 0f, 2),
            }).ToList(),
            trough = GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) && inventories?.ChickenTrough != null ? inventories.ChickenTrough.Items.Count : -1,
            today = Today(),
            baseKept = s_Base.Values.Select(Describe).ToList(),
            swaps = Swaps,
            catchUps = CatchUps,
            baseWrites = BaseWrites,
            feedTakenFromOthers = FeedTaken,
            lastSwap = LastSwap,
        };
    }

    public static object Summarise(List<EggSpawnerState> states) => states?.Select(Describe).ToList();
}
