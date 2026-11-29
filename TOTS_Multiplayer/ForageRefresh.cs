using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Foraging;
using TotS.Items;
using TotS.Scripts.Foraging;
using TotS.Streaming;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A forage spawner's refresh in a shared world (backlog G-19, BUG-61). A spawner (<c>ItemSpawnerLocation</c> with its
/// <c>ItemSpawner</c>) refreshes at a date or season change when its days are up: new forageables, places and counts drawn
/// at random. Only the game that decides the spawner's area does that now:
/// <list type="bullet">
/// <item>A game that does not decide the area skips the game's own refresh at a date or season change
/// (<c>ItemSpawner_Patches</c>; the refresh as a scene loads stays, G-12's copy makes it a no-op).</item>
/// <item>The area's authority refreshes with the game's code and, once the spawner has made its items
/// (<c>ItemSpawner.DoItemsRefresh</c>), announces the spawner's whole state: its refresh date and days, its counts, and each
/// of its items (record, shown or not, place, harvestable, quality).</item>
/// <item>Every game with the area loaded makes the spawner match: makes the items it lacks with the authority's IDs (G-09
/// ranges, so they never clash), shows, hides and places them, and destroys the spawner's items the authority no longer
/// has. A game without the area loaded takes nothing (its next load reads the host's copy, G-12); the host takes an owner's
/// item records.</item>
/// </list>
/// Target: the spawner's static item ID in its scene. Data:
/// <code>
/// [format: byte = 2][reason: byte][last refresh: int64][days to refresh: int32][location state: byte][force spawn: bool]
/// [initial count: int32][prevent activation: bool][item count: int32]
/// ([ID: uint64][type: string][record length: int32][record][shown: bool][position: 3 × float][rotation: 4 × float]
///  [harvestable: bool][destroy on forage: bool][quality: int32 (-1: none)])...
/// [streak: float (NaN: not an egg spawner)][feed eaten count: int32]([feed item ID: uint64])...
/// </code>
/// A-18e (<see cref="HomeEggs"/>): an egg spawner's refresh is the shown home's: decided by that home's decider, announced
/// with the home (only the games showing it take it), with the laying streak and the feed it ate from that home's trough
/// (taken from the trough on the games that take it).
/// </summary>
public sealed class ForageRefreshHandler : IWorldActionHandler
{
    private const byte Format = 2;

    public WorldActionKind Kind => WorldActionKind.ForageRefresh;

    public static int AnnouncedHere { get; private set; }
    public static int SkippedHere { get; private set; }
    public static int AppliedHere { get; private set; }
    public static int NotLoadedHere { get; private set; }
    public static int ItemsMade { get; private set; }
    public static int ItemsDestroyed { get; private set; }
    public static string LastApplied { get; private set; } = "";
    public static string LastSkipped { get; private set; } = "";

    // While this game's spawner is being made to match the authority's (its own refresh events are not announced)
    private static bool s_Applying;

    /// <summary>A game that does not decide the area skipped the game's own refresh of a spawner there.</summary>
    public static void CountSkipped(string what)
    {
        SkippedHere++;
        LastSkipped = what;
    }

    // ------------------------------------------------------------------ a spawner's identity

    /// <summary>The spawner's area and its static item's ID there (the same on every game: the scene's authored objects).</summary>
    public static bool TryKey(ItemSpawner spawner, out string areaKey, out string areaName, out ulong target)
    {
        areaKey = null;
        areaName = null;
        target = 0;
        if (spawner == null || spawner.StreamedItem is not StaticStreamedItem item ||
            !WorldActionService.TryGetArea(spawner.gameObject, out areaKey, out areaName))
        {
            return false;
        }

        target = (uint)item.StaticID;
        return true;
    }

    /// <summary>The loaded spawner with that static item ID in that area here, else null.</summary>
    public static ItemSpawner Find(string areaKey, ulong target)
    {
        if (!Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) || streaming?.m_Scenes == null || areaKey == null ||
            !streaming.m_Scenes.TryGetValue(areaKey, out StreamingScene scene) || scene?.StreamedScene == null)
        {
            return null;
        }

        int staticId = (int)(uint)target;
        foreach (StaticStreamedItem item in scene.StreamedScene.GetStaticItems())
        {
            if (item != null && item.StaticID == staticId && item.m_Behaviours != null)
            {
                return item.m_Behaviours.Values.OfType<ItemSpawner>().FirstOrDefault();
            }
        }

        return null;
    }

    public static string NameOf(ItemSpawner spawner)
    {
        ItemType type = spawner?.m_Location?.DatabaseEntry?.CollectedItemType;
        return type != null ? type.name : spawner != null ? spawner.name : "?";
    }

    // ------------------------------------------------------------------ the authority

    /// <summary>
    /// Postfix of <c>ItemSpawner.DoItemsRefresh</c>: the authority's spawner refreshed (or emptied out of season).
    /// <paramref name="feedEaten"/>: an egg spawner's feed this refresh ate (A-18e), or 0.
    /// </summary>
    public static void AfterItemsRefresh(ItemSpawner spawner, ItemSpawner.RefreshReason reason, ulong feedEaten = 0UL)
    {
        if (s_Applying || reason == ItemSpawner.RefreshReason.DestroyedOne || !WorldActionService.InSharedWorld ||
            !TryKey(spawner, out string areaKey, out string areaName, out ulong target))
        {
            return;
        }

        // A-18e: an egg spawner's refresh is the shown home's, decided by that home's decider
        string home = HomeEggs.IsEggSpawner(spawner) ? HomeEggs.Tag() : null;
        if (!WorldActionService.IsAuthorityFor(areaKey, home))
        {
            return;
        }

        try
        {
            byte[] data = Write(spawner, reason, feedEaten);
            AnnouncedHere++;
            WorldActionService.Announce(WorldActionKind.ForageRefresh, areaKey, areaName, target, data, home: home);
        }
        catch (Exception e)
        {
            Debug.LogError($"[Forage] Could not announce the refresh of {NameOf(spawner)} ({areaName}): {e}");
        }
    }

    private static byte[] Write(ItemSpawner spawner, ItemSpawner.RefreshReason reason, ulong feedEaten)
    {
        ItemSpawnerLocation location = spawner.m_Location;
        List<Item> items = (spawner.m_CurrentItems ?? new List<Item>()).Where(i => i != null).ToList();
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write((byte)reason);
            writer.Write(location != null ? location.m_LastRefreshDate : 0L);
            writer.Write(location != null ? location.m_DaysRemainingToRefresh : 0);
            writer.Write((byte)(location != null ? location.m_CurrentState : ItemSpawnerLocation.RefreshState.Unknown));
            writer.Write(spawner.m_ForceSpawn);
            writer.Write(spawner.m_RefreshInitialHarvestableCount);
            writer.Write(spawner.m_PreventForageableActivation);
            writer.Write(items.Count);
            foreach (Item item in items)
            {
                AreaState.TryMakeItemRecord(item.ID, out AreaState.ItemRecord record);
                writer.Write(item.ID);
                writer.Write(record.Type ?? "");
                writer.Write(record.Data?.Length ?? 0);
                writer.Write(record.Data ?? Array.Empty<byte>());

                GameObject shown = item.CurrentContext != CommonContexts.Null ? item.ContextGameObject : null;
                writer.Write(shown != null);
                Vector3 position = shown != null ? shown.transform.position : Vector3.zero;
                Quaternion rotation = shown != null ? shown.transform.rotation : Quaternion.identity;
                writer.Write(position.x);
                writer.Write(position.y);
                writer.Write(position.z);
                writer.Write(rotation.x);
                writer.Write(rotation.y);
                writer.Write(rotation.z);
                writer.Write(rotation.w);

                ForageableAspect.Instance forageable = item.GetAspect<ForageableAspect.Instance>();
                writer.Write(forageable != null && forageable.IsHarvestable());
                writer.Write(forageable == null || forageable.DestroyOnHarvest());
                writer.Write(item.TryGetAspect(out QualityAspect.Instance quality) ? quality.Quality : -1);
            }

            writer.Write(HomeEggs.StreakOf(spawner));
            writer.Write(feedEaten != 0UL ? 1 : 0);
            if (feedEaten != 0UL)
            {
                writer.Write(feedEaten);
            }
        }

        return stream.ToArray();
    }

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = WorldAction.Reasons.NotAllowed;
        return "a forage spawner's refresh is announced by its area's authority, never asked for";
    }

    public byte[] Apply(WorldAction request) => Array.Empty<byte>();

    // ------------------------------------------------------------------ every other game

    private sealed class Entry
    {
        public ulong ID;
        public AreaState.ItemRecord Record;
        public bool Shown;
        public Vector3 Position;
        public Quaternion Rotation;
        public bool Harvestable;
        public bool DestroyOnForage;
        public int Quality;
    }

    public void ApplyResult(WorldAction result)
    {
        if (WorldActionService.IsAuthorityFor(result.AreaKey, result.Home))
        {
            return;
        }

        using BinaryReader reader = new BinaryReader(new MemoryStream(result.Data ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            Debug.LogWarning($"[Forage] A refresh in {result.AreaName} in format {format}: this version reads {Format}.");
            return;
        }

        ItemSpawner.RefreshReason reason = (ItemSpawner.RefreshReason)reader.ReadByte();
        long lastRefresh = reader.ReadInt64();
        int daysToRefresh = reader.ReadInt32();
        ItemSpawnerLocation.RefreshState locationState = (ItemSpawnerLocation.RefreshState)reader.ReadByte();
        bool forceSpawn = reader.ReadBoolean();
        int initialCount = reader.ReadInt32();
        bool prevent = reader.ReadBoolean();
        int count = reader.ReadInt32();
        List<Entry> entries = new List<Entry>(count);
        for (int i = 0; i < count; i++)
        {
            ulong id = reader.ReadUInt64();
            string type = reader.ReadString();
            byte[] data = reader.ReadBytes(reader.ReadInt32());
            entries.Add(new Entry
            {
                ID = id,
                Record = new AreaState.ItemRecord(id, type, data),
                Shown = reader.ReadBoolean(),
                Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                Harvestable = reader.ReadBoolean(),
                DestroyOnForage = reader.ReadBoolean(),
                Quality = reader.ReadInt32(),
            });
        }

        float streak = reader.ReadSingle();
        int eatenCount = reader.ReadInt32();
        List<ulong> eaten = new List<ulong>(eatenCount);
        for (int i = 0; i < eatenCount; i++)
        {
            eaten.Add(reader.ReadUInt64());
        }

        // A-18e: an egg spawner's feed went from the home's trough (shown here, whether the coop's tile is loaded or not)
        HomeEggs.TakeFeed(eaten);

        ItemSpawner spawner = Find(result.AreaKey, result.Target);
        if (spawner == null || !WorldActionService.IsAreaLive(result.AreaKey))
        {
            NotLoadedHere++;
            if (WorldActionService.LocalIsHost)
            {
                // An owner's refresh: the host keeps the item records (the owner's snapshots carry the area itself)
                AreaState.ApplyItemRecords(entries.Where(e => !string.IsNullOrEmpty(e.Record.Type)).Select(e => e.Record));
            }

            return;
        }

        s_Applying = true;
        try
        {
            Match(spawner, entries, reason, lastRefresh, daysToRefresh, locationState, forceSpawn, initialCount, prevent, result);
            HomeEggs.TakeStreak(spawner, streak); // A-18e: the laying streak follows
        }
        catch (Exception e)
        {
            Debug.LogError($"[Forage] Could not take {result.DoneByName}'s refresh of {NameOf(spawner)} ({result.AreaName}): {e}");
        }
        finally
        {
            s_Applying = false;
        }
    }

    private static void Match(ItemSpawner spawner, List<Entry> entries, ItemSpawner.RefreshReason reason, long lastRefresh, int daysToRefresh,
                              ItemSpawnerLocation.RefreshState locationState, bool forceSpawn, int initialCount, bool prevent, WorldAction result)
    {
        ItemManager manager = Singleton<ItemManager>.Instance;

        // The items this game lacks, made with the authority's IDs
        AreaState.ApplyResult made = AreaState.ApplyItemRecords(entries.Where(e => !string.IsNullOrEmpty(e.Record.Type) && manager.GetItem(ItemID.Create(e.ID)) == null)
                                                                       .Select(e => e.Record));
        ItemsMade += made.Created;

        List<Item> items = new List<Item>(entries.Count);
        int shown = 0;
        int missing = 0;
        foreach (Entry entry in entries)
        {
            Item item = manager.GetItem(ItemID.Create(entry.ID));
            if (item == null)
            {
                missing++;
                continue;
            }

            items.Add(item);
            GameObject at = item.CurrentContext != CommonContexts.Null ? item.ContextGameObject : null;
            if (entry.Shown)
            {
                if (at != null && (at.transform.position - entry.Position).sqrMagnitude > 0.05f * 0.05f)
                {
                    item.SwitchToNullContext();
                    at = null;
                }

                if (at == null)
                {
                    item.SwitchContext(item.ItemType.InitialContext, entry.Position, entry.Rotation);
                }

                shown++;
            }
            else if (at != null || item.CurrentContext != CommonContexts.Null)
            {
                item.SwitchToNullContext();
            }

            ForageableAspect.Instance forageable = item.GetAspect<ForageableAspect.Instance>();
            if (forageable != null)
            {
                if (forageable.IsHarvestable() != entry.Harvestable)
                {
                    forageable.SetHarvestable(entry.Harvestable);
                }

                forageable.SetDestroyOnForage(entry.DestroyOnForage);
            }

            if (entry.Quality >= 0 && item.TryGetAspect(out QualityAspect.Instance quality))
            {
                quality.Quality = entry.Quality;
            }
        }

        // The spawner's own items the authority does not have (its own draws before G-19, or gone there): destroyed
        HashSet<ulong> keep = new HashSet<ulong>(items.Select(i => (ulong)i.ID));
        List<Item> old = (spawner.m_CurrentItems ?? new List<Item>()).Where(i => i != null).ToList();
        int destroyed = 0;
        foreach (Item item in old.Where(i => !keep.Contains(i.ID)))
        {
            spawner.UnhookItemEvents(item);
            spawner.m_CurrentItems.Remove(item);
            manager.DestroyItem(item);
            destroyed++;
        }

        ItemsDestroyed += destroyed;

        foreach (Item item in items.Where(i => old.All(o => o.ID != i.ID)))
        {
            spawner.HookItemEvents(item);
        }

        spawner.m_CurrentItems = items;
        spawner.m_ForceSpawn = forceSpawn;
        spawner.m_RefreshInitialHarvestableCount = initialCount;
        spawner.m_PreventForageableActivation = prevent;
        if (Singleton<ItemSpawnerManager>.TryGetInstance(out ItemSpawnerManager queue) && queue != null)
        {
            queue.UnregisterItemSpawner(spawner); // a refresh of its own still queued: the authority's is the one
        }

        ItemSpawnerLocation location = spawner.m_Location;
        if (location != null)
        {
            location.m_LastRefreshDate = lastRefresh;
            location.m_DaysRemainingToRefresh = daysToRefresh;
            location.m_CurrentState = locationState;
        }

        spawner.DoItemsRefresh(reason); // what listens to the spawner (bee hives' art, item finders, quest conditions)
        ForageTrace.Detail(spawner, () => $"took {result.DoneByName}'s refresh ({reason}, {shown} shown)");

        AppliedHere++;
        LastApplied = $"{NameOf(spawner)} ({result.AreaName}) from {result.DoneByName}: {items.Count} item(s), {shown} shown" +
                      (made.Created > 0 ? $", {made.Created} made" : "") + (destroyed > 0 ? $", {destroyed} of its own destroyed" : "") +
                      (missing > 0 ? $", {missing} missing" : "");
        if (Configs.Debug_TraceLogging)
        {
            Debug.Log($"[Forage] Took the refresh of {LastApplied}.");
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
    }
}
