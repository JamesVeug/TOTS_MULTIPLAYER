using System;
using HarmonyLib;
using RealtimeService;
using TotS.DateTime;
using TotS.DateTime.Weather;
using TotS.Quests;

namespace Multiplayer;

/// <summary>
/// Festivals (A-10, <c>ClockService.Festival.cs</c>): the host's festival is everyone's. The game's three festival calls are
/// marked so that a client's clock calls inside them are followed rather than refused, and this game's festival is tracked;
/// a festival's day period is played by this mod in a shared world. Out of a shared world the game runs as it does.
/// </summary>
[HarmonyPatch]
public static class Festival_Patches
{
    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.ApplyFestivalChanges))]
    [HarmonyPrefix]
    public static void BeforeApplyFestivalChanges() => ClockService.EnterFestivalCall();

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.ApplyFestivalChanges))]
    [HarmonyPostfix]
    public static void AfterApplyFestivalChanges(DateTimeManager __instance, ShireDateTimeConstants.DayPeriod festivalDayPeriod,
        WeatherCondition festivalWeatherCondition)
    {
        ClockService.AfterFestivalStarts(__instance, festivalDayPeriod, festivalWeatherCondition);
    }

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.ApplyFestivalChanges))]
    [HarmonyFinalizer]
    public static Exception FinishApplyFestivalChanges(Exception __exception)
    {
        ClockService.LeaveFestivalCall();
        return __exception;
    }

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.SetFestivalDayPeriod))]
    [HarmonyPrefix]
    public static void BeforeSetFestivalDayPeriod() => ClockService.EnterFestivalCall();

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.SetFestivalDayPeriod))]
    [HarmonyFinalizer]
    public static Exception FinishSetFestivalDayPeriod(Exception __exception)
    {
        ClockService.LeaveFestivalCall();
        return __exception;
    }

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.RemoveFestivalTimeAndWeather))]
    [HarmonyPrefix]
    public static void BeforeRemoveFestival() => ClockService.EnterFestivalCall();

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.RemoveFestivalTimeAndWeather))]
    [HarmonyPostfix]
    public static void AfterRemoveFestival(DateTimeManager __instance) => ClockService.AfterFestivalEnds(__instance);

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.RemoveFestivalTimeAndWeather))]
    [HarmonyFinalizer]
    public static Exception FinishRemoveFestival(Exception __exception)
    {
        ClockService.LeaveFestivalCall();
        return __exception;
    }

    /// <summary>A festival's day period: in a shared world the host sets the time, a client waits for it in the dark.</summary>
    [HarmonyPatch(typeof(QuestChangeFestivalDayPeriod), nameof(QuestChangeFestivalDayPeriod.RunChangeSequence))]
    [HarmonyPrefix]
    public static bool BeforeRunChangeSequence(QuestChangeFestivalDayPeriod __instance)
    {
        return ClockService.BeforeFestivalPeriodChange(__instance);
    }
}
