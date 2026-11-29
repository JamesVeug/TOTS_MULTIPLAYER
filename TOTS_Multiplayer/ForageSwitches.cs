using System.Collections.Generic;
using System.Linq;
using RealtimeService;
using TotS;
using TotS.Streaming;
using TotS.Items;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// BUG-70: a forage spawner's own decisions on a game that does not decide its area. Some spawners are switched on and off
/// by the game's conditional actions (<c>EnableForageableSpawnerAction</c>: Butterfly Cups by "the day period is Night"; off
/// as the action is made at every scene load, a hide; on, a forced refresh), each game by its own conditions and clock; and
/// a spawner decides a refresh as its scene loads with this game's date and season. A replica that did either showed or hid
/// items the authority did not (a Butterfly Cups shown on the host and hidden on the client after a night). Now, in a shared
/// world, on a game that does not decide the area (and on a client loading the host's world as it joins):
/// <list type="bullet">
/// <item>the conditional switch sets the spawner's on/off flag only (what the game's later refreshes read); the area's
/// authority hides or shows the items with the game's code and announces it (<see cref="ForageRefreshHandler"/>);</item>
/// <item>the refresh as the scene loads is skipped (the scene shows the host's copy, G-12).</item>
/// </list>
/// Either is remembered while the spawner is loaded; once this game decides its area (a claim granted, the host gone or
/// letting the area go, the world no longer shared) the game's own step runs then: the load's refresh, or a hide when the
/// spawner is off and not hidden yet, or the switch-on's refresh when it is on and not refreshed yet. The button
/// hunt (<c>ButtonHuntController</c>) switches spawners too, but the game never activates it, so it needs nothing.
/// </summary>
public static class ForageSwitches
{
    private sealed class Deferred
    {
        public ItemSpawnerLocation Location;
        public string AreaKey;
        public bool LoadRefresh;
        public bool Switched;
        public bool Force;
    }

    private const float CheckSeconds = 0.5f;

    private static readonly Dictionary<int, Deferred> s_Deferred = new Dictionary<int, Deferred>();
    private static float s_NextCheck;

    public static int SwitchesKeptAsFlag { get; private set; }
    public static int LoadRefreshesSkipped { get; private set; }
    public static int RunOnceDeciding { get; private set; }
    public static int Waiting => s_Deferred.Count;

    /// <summary>
    /// The spawner's area, when this game is a replica of it: in a shared world and not its authority, or a client loading
    /// the host's world (a join: the host's copy is what the area holds).
    /// </summary>
    private static bool IsReplica(ItemSpawnerLocation location, out string areaKey)
    {
        areaKey = null;
        if (location == null || !TryGetArea(location, out areaKey))
        {
            return false;
        }

        // A-18e: an egg spawner is the shown home's decider's
        return WorldActionService.JoiningAsClient || (WorldActionService.InSharedWorld && !HomeEggs.DecidesSpawner(location, areaKey));
    }

    /// <summary>
    /// The spawner's area. The game makes and starts a spawner's conditional actions before its scene's streamed data is
    /// read, when the object has no streamed scene yet (<c>WorldActionService.TryGetArea</c> finds none); its Unity scene's
    /// path is then the streamed scene's key.
    /// </summary>
    public static bool TryGetArea(ItemSpawnerLocation location, out string areaKey)
    {
        if (WorldActionService.TryGetArea(location.gameObject, out areaKey, out _))
        {
            return true;
        }

        string path = location.gameObject.scene.path;
        if (string.IsNullOrEmpty(path) || !Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) || streaming?.m_Scenes == null)
        {
            return false;
        }

        foreach (string key in streaming.m_Scenes.Keys)
        {
            if (string.Equals(key, path, System.StringComparison.OrdinalIgnoreCase))
            {
                areaKey = key;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Prefix of <c>EnableForageableSpawnerAction.SetEnabled</c>: on a replica, the flag only (true: the game's switch is
    /// skipped).
    /// </summary>
    public static bool KeepSwitchAsFlag(ItemSpawnerLocation location, bool enabled, bool force)
    {
        if (!IsReplica(location, out string areaKey))
        {
            return false;
        }

        if (location.m_SpawnedItemsEnabled != enabled)
        {
            SwitchesKeptAsFlag++;
            ForageTrace.Note(location, $"conditional switch {(enabled ? "on" : "off")} kept as the flag only (a replica: the area's authority shows or hides)");
        }

        location.m_SpawnedItemsEnabled = enabled;
        Deferred entry = EntryFor(location, areaKey);
        entry.Switched = true;
        entry.Force = force;
        return true;
    }

    /// <summary>The refresh as a spawner's scene loads, on a replica (true: skipped).</summary>
    public static bool SkipLoadRefresh(ItemSpawnerLocation location)
    {
        if (!IsReplica(location, out string areaKey))
        {
            return false;
        }

        Deferred entry = EntryFor(location, areaKey);
        if (!entry.LoadRefresh)
        {
            entry.LoadRefresh = true;
            LoadRefreshesSkipped++;
        }

        return true;
    }

    private static Deferred EntryFor(ItemSpawnerLocation location, string areaKey)
    {
        int id = location.GetInstanceID();
        if (!s_Deferred.TryGetValue(id, out Deferred entry))
        {
            entry = new Deferred { Location = location, AreaKey = areaKey };
            s_Deferred[id] = entry;
        }

        return entry;
    }

    /// <summary>Every frame (postfix of <c>ItemSpawnerManager.Update</c>); looks twice a second.</summary>
    public static void Tick()
    {
        if (s_Deferred.Count == 0 || Time.unscaledTime < s_NextCheck || WorldActionService.JoiningAsClient)
        {
            return;
        }

        s_NextCheck = Time.unscaledTime + CheckSeconds;
        Dictionary<string, bool> decides = new Dictionary<string, bool>();
        foreach (KeyValuePair<int, Deferred> pair in s_Deferred.ToList())
        {
            Deferred entry = pair.Value;
            if (entry.Location == null)
            {
                s_Deferred.Remove(pair.Key); // its scene unloaded
                continue;
            }

            bool egg = HomeEggs.IsEggLocation(entry.Location);
            string decideKey = egg ? "egg:" + entry.AreaKey : entry.AreaKey;
            if (!decides.TryGetValue(decideKey, out bool here))
            {
                here = HomeEggs.DecidesSpawner(entry.Location, entry.AreaKey) && WorldActionService.IsAreaLive(entry.AreaKey);
                decides[decideKey] = here;
            }

            if (!here)
            {
                continue;
            }

            s_Deferred.Remove(pair.Key);
            Run(entry);
        }
    }

    private static void Run(Deferred entry)
    {
        ItemSpawnerLocation location = entry.Location;
        if (entry.Switched)
        {
            if (!location.m_SpawnedItemsEnabled && location.m_CurrentState != ItemSpawnerLocation.RefreshState.RemoveAll)
            {
                RunOnceDeciding++;
                ForageTrace.Note(location, "deciding the area now: off by its conditions, so hidden (the game's switch)");
                location.SwitchState(ItemSpawnerLocation.RefreshState.RemoveAll);
                return;
            }

            if (location.m_SpawnedItemsEnabled && location.m_CurrentState != ItemSpawnerLocation.RefreshState.Refresh)
            {
                RunOnceDeciding++;
                ForageTrace.Note(location, "deciding the area now: on by its conditions, so refreshed (the game's switch)");
                if (entry.Force)
                {
                    location.RefreshItems();
                }
                else
                {
                    location.TryRefresh();
                }

                return;
            }
        }

        if (entry.LoadRefresh)
        {
            RunOnceDeciding++;
            ForageTrace.Note(location, "deciding the area now: the refresh its scene's load skipped");
            location.TryRefresh();
        }
    }
}
