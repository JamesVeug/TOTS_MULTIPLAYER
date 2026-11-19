using System;
using HarmonyLib;
using RealtimeService;
using TotS.DateTime;
using TotS.Scripts.DateTime;
using TotS.Events;
using TotS.Foraging;
using TotS.Items;

namespace Multiplayer;

/// <summary>
/// Forage spawners in a shared world (G-19, BUG-61, <see cref="ForageRefreshHandler"/>): only the game that decides a
/// spawner's area refreshes it at a date or season change, and announces the result; the others skip the game's own
/// refresh and take that one.
/// </summary>
[HarmonyPatch]
public static class ItemSpawner_Patches
{
    // Inside ItemSpawnerLocation.LoadEnded: its season listener is called at once (the season event's new-listener value),
    // which is the game's refresh as a scene loads, not a change of season
    [ThreadStatic] private static bool s_Loading;

    private static bool SkipHere(ItemSpawnerLocation location, string why)
    {
        if (s_Loading || location == null || !WorldActionService.InSharedWorld ||
            !WorldActionService.TryGetArea(location.gameObject, out string areaKey, out string areaName) ||
            WorldActionService.IsAuthorityFor(areaKey))
        {
            return false;
        }

        ForageRefreshHandler.CountSkipped($"{location.name} ({areaName}), {why}");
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

    /// <summary>The spawner made its items (or emptied them): the area's authority tells the others.</summary>
    [HarmonyPatch(typeof(ItemSpawner), nameof(ItemSpawner.DoItemsRefresh))]
    [HarmonyPostfix]
    public static void AfterItemsRefresh(ItemSpawner __instance, ItemSpawner.RefreshReason reason)
    {
        ForageRefreshHandler.AfterItemsRefresh(__instance, reason);
    }
}
