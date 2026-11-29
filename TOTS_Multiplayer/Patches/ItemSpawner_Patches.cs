using System;
using System.Linq;
using HarmonyLib;
using RealtimeService;
using TotS.DateTime;
using TotS.Scripts.DateTime;
using TotS.Events;
using TotS.Foraging;
using TotS.Items;
using TotS.Scripts.Foraging;
using TotS;

namespace Multiplayer;

/// <summary>
/// Forage spawners in a shared world (G-19, BUG-61, <see cref="ForageRefreshHandler"/>): only the game that decides a
/// spawner's area refreshes it at a date or season change, and announces the result; the others skip the game's own
/// refresh and take that one. BUG-70 (<see cref="ForageSwitches"/>): the others also skip the refresh as the spawner's
/// scene loads and keep the game's conditional switches as the spawner's flag only. A-18e (<see cref="HomeEggs"/>): an egg
/// spawner is the shown home's: refreshed by that home's decider, written as the base's while another home shows.
/// </summary>
[HarmonyPatch]
public static class ItemSpawner_Patches
{
    // Inside ItemSpawnerLocation.LoadEnded: its season listener is called at once (the season event's new-listener value),
    // which is the game's refresh as a scene loads, not a change of season
    [ThreadStatic] private static bool s_Loading;

    private static bool SkipHere(ItemSpawnerLocation location, string why)
    {
        if (s_Loading && HomeEggs.SkipLoadRefresh(location))
        {
            // A-18e: an egg spawner has just read the base's state under another home: the shown home's goes in, then its refresh
            ForageTrace.Detail(location, () => "skipped the game's refresh at its scene's load (another home shows: its eggs' state goes in first)");
            return true;
        }

        if (s_Loading)
        {
            // The refresh as the scene loads (BUG-70): on a replica the scene shows the host's copy (G-12); the game's own
            // decision here, with this game's date and season, could differ from the authority's
            if (!ForageSwitches.SkipLoadRefresh(location))
            {
                return false;
            }

            ForageTrace.Detail(location, () => "skipped the game's refresh at its scene's load (a replica; runs if this game comes to decide the area)");
            return true;
        }

        if (location == null || !WorldActionService.InSharedWorld ||
            !WorldActionService.TryGetArea(location.gameObject, out string areaKey, out string areaName) ||
            HomeEggs.DecidesSpawner(location, areaKey))
        {
            return false;
        }

        ForageRefreshHandler.CountSkipped($"{location.name} ({areaName}), {why}");
        ForageTrace.Detail(location, () => $"skipped the game's refresh at a {why}");
        return true;
    }

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.OnDateChanged))]
    [HarmonyPrefix]
    public static bool BeforeDateChanged(ItemSpawnerLocation __instance, DateChangedEvent obj)
    {
        if (!SkipHere(__instance, "date change"))
        {
            return true;
        }

        // What the game's handler keeps, without its refresh
        __instance.m_CurrentDateTime = obj.NewDateTime;
        __instance.m_CurrentSeason = obj.NewSeason;
        return false;
    }

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.OnSeasonChanged))]
    [HarmonyPrefix]
    public static bool BeforeSeasonChanged(ItemSpawnerLocation __instance, SeasonChangedEvent obj)
    {
        if (!SkipHere(__instance, "season change"))
        {
            return true;
        }

        __instance.m_CurrentSeason = obj.Season;
        return false;
    }

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.LoadEnded))]
    [HarmonyPrefix]
    public static void BeforeLoadEnded()
    {
        s_Loading = true;
    }

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.LoadEnded))]
    [HarmonyFinalizer]
    public static void AfterLoadEnded()
    {
        s_Loading = false;
    }

    /// <summary>A-18e: the feed an egg spawner's refresh ate, before the game's handler destroys it.</summary>
    [HarmonyPatch(typeof(ItemSpawner), nameof(ItemSpawner.DoItemsRefresh))]
    [HarmonyPrefix]
    public static void BeforeItemsRefresh(ItemSpawner __instance, ItemSpawner.RefreshReason reason, out ulong __state)
    {
        __state = HomeEggs.FeedEaten(__instance, reason);
    }

    /// <summary>The spawner made its items (or emptied them): the area's authority tells the others.</summary>
    [HarmonyPatch(typeof(ItemSpawner), nameof(ItemSpawner.DoItemsRefresh))]
    [HarmonyPostfix]
    public static void AfterItemsRefresh(ItemSpawner __instance, ItemSpawner.RefreshReason reason, ulong __state)
    {
        ForageTrace.Detail(__instance, () => $"items changed: {reason}");
        ForageRefreshHandler.AfterItemsRefresh(__instance, reason, __state);
    }

    // ------------------------------------------------------------------ A-18e: an egg spawner's write while another home shows

    /// <summary>The base's eggs (the game's own home's), not the shown home's, go into the tile's buffer (a save, an unload, an area copy).</summary>
    [HarmonyPatch(typeof(ItemSpawner), nameof(ItemSpawner.GetPersistentData))]
    [HarmonyPrefix]
    public static bool BeforeSpawnerWrite(ItemSpawner __instance, ref ItemSpawner.PersistentData __result)
    {
        EggSpawnerState state = HomeEggs.BaseFor(__instance);
        if (state == null)
        {
            return true;
        }

        __result = new ItemSpawner.PersistentData
        {
            forceSpawn = state.ForceSpawn,
            itemIDs = state.Items.ToList(),
            refreshInitialHarvestableCount = state.InitialCount,
        };
        return false;
    }

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.GetPersistentData))]
    [HarmonyPrefix]
    public static bool BeforeLocationWrite(ItemSpawnerLocation __instance, ref ItemSpawnerLocation.PersistentData __result)
    {
        EggSpawnerState state = HomeLayer.ShowsOther ? HomeEggs.BaseFor(__instance) : null;
        if (state == null)
        {
            return true;
        }

        __result = new ItemSpawnerLocation.PersistentData { lastRefreshDate = state.LastRefresh, refreshRateInDays = state.DaysToRefresh };
        return false;
    }

    [HarmonyPatch(typeof(SpawnCountOverrideOnePerUnlockedChicken), nameof(SpawnCountOverrideOnePerUnlockedChicken.GetPersistentData))]
    [HarmonyPrefix]
    public static bool BeforeChickenWrite(SpawnCountOverrideOnePerUnlockedChicken __instance, ref SpawnCountOverrideOnePerUnlockedChicken.PersistentData __result)
    {
        EggSpawnerState state = HomeLayer.ShowsOther ? HomeEggs.BaseFor(__instance) : null;
        if (state == null)
        {
            return true;
        }

        __result = new SpawnCountOverrideOnePerUnlockedChicken.PersistentData { CurrentStreakValue = state.Streak };
        return false;
    }

    /// <summary>BUG-70: on a replica the game's conditional switch of a spawner sets its flag only (<see cref="ForageSwitches"/>).</summary>
    [HarmonyPatch(typeof(EnableForageableSpawnerAction), nameof(EnableForageableSpawnerAction.SetEnabled))]
    [HarmonyPrefix]
    public static bool BeforeConditionalSwitch(EnableForageableSpawnerAction __instance, bool enabled)
    {
        return !ForageSwitches.KeepSwitchAsFlag(__instance.m_ItemSpawner, enabled, __instance.m_ForceRefreshOnSpawningEnabled);
    }

    [HarmonyPatch(typeof(TotS.Scripts.Foraging.ItemSpawnerManager), nameof(TotS.Scripts.Foraging.ItemSpawnerManager.Update))]
    [HarmonyPostfix]
    public static void AfterSpawnerManagerUpdate()
    {
        ForageSwitches.Tick();
    }

    // ------------------------------------------------------------------ BUG-70's trace (ForageTrace)

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.SetSpawnedItemsEnabled))]
    [HarmonyPrefix]
    public static void BeforeSetSpawnedItemsEnabled(ItemSpawnerLocation __instance, bool spawningEnabled, bool forceRefreshOnSpawningEnabled)
    {
        if (__instance != null && __instance.m_SpawnedItemsEnabled != spawningEnabled)
        {
            ForageTrace.Note(__instance, $"spawning {(spawningEnabled ? "on" : "off")}{(spawningEnabled && forceRefreshOnSpawningEnabled ? " (forced refresh)" : "")} " +
                                         $"via {ForageTrace.Caller()}; conditions: {ForageTrace.Conditions(__instance) ?? "none"}");
        }
    }

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.TryRefresh))]
    [HarmonyPrefix]
    public static void BeforeTryRefresh(ItemSpawnerLocation __instance)
    {
        if (__instance == null || __instance.DatabaseEntry == null)
        {
            return;
        }

        string outcome = !__instance.m_SpawnedItemsEnabled ? "nothing (spawning off)"
            : !__instance.IsInSeason() ? "RemoveAll (out of season)"
            : __instance.DaysSinceRefresh >= __instance.m_DaysRemainingToRefresh ? $"Refresh (due: {__instance.DaysSinceRefresh} >= {__instance.m_DaysRemainingToRefresh} days)"
            : null;
        if (outcome != null)
        {
            ForageTrace.Detail(__instance, () => $"TryRefresh{(s_Loading ? " at its scene's load" : "")} ({__instance.m_CurrentSeason}): {outcome}");
        }
    }

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.SwitchState))]
    [HarmonyPrefix]
    public static void BeforeLocationSwitchState(ItemSpawnerLocation __instance, ItemSpawnerLocation.RefreshState refreshState)
    {
        ForageTrace.Detail(__instance, () => $"location state -> {refreshState} via {ForageTrace.Caller()}");
    }

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.SetPersistentData))]
    [HarmonyPrefix]
    public static void BeforeLocationRead(ItemSpawnerLocation __instance, ItemSpawnerLocation.PersistentData data)
    {
        ForageTrace.Detail(__instance, () => $"location read (data {(data != null ? $"last {data.lastRefreshDate}, days {data.refreshRateInDays}" : "none")})");
    }

    [HarmonyPatch(typeof(ItemSpawnerLocation), nameof(ItemSpawnerLocation.ClearPersistentData))]
    [HarmonyPrefix]
    public static void BeforeLocationCleared(ItemSpawnerLocation __instance)
    {
        ForageTrace.Detail(__instance, () => "location cleared (no saved data)");
    }

    [HarmonyPatch(typeof(ItemSpawner), nameof(ItemSpawner.SetPersistentData))]
    [HarmonyPostfix]
    public static void AfterSpawnerRead(ItemSpawner __instance)
    {
        if (__instance?.m_CurrentItems != null && __instance.m_CurrentItems.Any(i => i != null && i.CurrentContext == CommonContexts.Null))
        {
            ForageTrace.Detail(__instance, () => "read its saved items, some hidden");
        }
    }

    [HarmonyPatch(typeof(ItemSpawner), nameof(ItemSpawner.RemoveAllItems))]
    [HarmonyPrefix]
    public static void BeforeRemoveAll(ItemSpawner __instance)
    {
        ForageTrace.Detail(__instance, () => $"RemoveAll via {ForageTrace.Caller()}");
    }

    [HarmonyPatch(typeof(ItemSpawner), nameof(ItemSpawner.QueueRefresh))]
    [HarmonyPostfix]
    public static void AfterQueueRefresh(ItemSpawner __instance)
    {
        ForageTrace.Detail(__instance, () => $"refresh queued via {ForageTrace.Caller()}");
    }

    [HarmonyPatch(typeof(ItemSpawner), nameof(ItemSpawner.OnDisable))]
    [HarmonyPrefix]
    public static void BeforeSpawnerDisabled(ItemSpawner __instance)
    {
        if (__instance?.m_CurrentItems != null && __instance.m_CurrentItems.Count > 0)
        {
            ForageTrace.Detail(__instance, () => "disabled (its scene unloads or its object is switched off)");
        }
    }
}
