using HarmonyLib;
using RealtimeService;
using TotS;
using TotS.DateTime;
using TotS.DateTime.Weather;

namespace Multiplayer;

/// <summary>
/// The shared clock (G-10, <see cref="ClockService"/>). In a room with another player the host's clock is everyone's:
/// the host runs it by the shared rule, a client runs its own at the host's speed and follows the host's time, and a
/// client's own attempts to set the clock, the weather or the season, to start a night or to fall asleep are refused.
/// Out of a room every patch here leaves the game alone.
/// </summary>
[HarmonyPatch]
public static class DateTimeManager_Patches
{
    /// <summary>Whether the clock runs this frame (and, on a client, at what speed): the shared rule in a room.</summary>
    [HarmonyPatch(typeof(DateTimeManager), "Update")]
    [HarmonyPrefix]
    public static void BeforeUpdate(DateTimeManager __instance)
    {
        ClockService.BeforeClockUpdate(__instance);
    }

    /// <summary>
    /// The clock set outright (debug panel, cutscene times, festivals, the end of a night). Refused on a client in a
    /// room; on the host it is counted, so clients set theirs the same way.
    /// </summary>
    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.OverrideTimeWithoutSleepSequence))]
    [HarmonyPrefix]
    public static bool BeforeOverrideTime(ShireDateTime newDateTime)
    {
        return !ClockService.RefuseOnClient($"setting the clock to {ClockService.Text(newDateTime)}");
    }

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.OverrideTimeWithoutSleepSequence))]
    [HarmonyPostfix]
    public static void AfterOverrideTime()
    {
        ClockService.OnClockOverridden();
    }

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.SetWeatherConditionOverride))]
    [HarmonyPrefix]
    public static bool BeforeWeatherOverride(WeatherCondition festivalWeatherCondition)
    {
        return !ClockService.RefuseOnClient($"overriding the weather ({festivalWeatherCondition})");
    }

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.RemoveWeatherOverride))]
    [HarmonyPrefix]
    public static bool BeforeRemoveWeatherOverride()
    {
        return !ClockService.RefuseOnClient("removing the weather override");
    }

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.SetSeasonOverride))]
    [HarmonyPrefix]
    public static bool BeforeSeasonOverride(ShireDateTimeConstants.Season newSeason)
    {
        return !ClockService.RefuseOnClient($"overriding the season ({newSeason})");
    }

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.RemoveSeasonOverride))]
    [HarmonyPrefix]
    public static bool BeforeRemoveSeasonOverride()
    {
        return !ClockService.RefuseOnClient("removing the season override");
    }

    /// <summary>
    /// Every night (the bed, passing out, the debug "next day", a quest's day jump) starts by making a
    /// <c>DayTransitionController</c>; when there is none, nothing happens. A client in a room starts none (G-19).
    /// </summary>
    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.CreateDayTransitionController))]
    [HarmonyPrefix]
    public static bool BeforeCreateDayTransitionController(ref DayTransitionController __result)
    {
        if (!ClockService.RefuseNightOnClient())
        {
            return true;
        }

        __result = null;
        return false;
    }

    /// <summary>A client in a room is never drowsy, never falls asleep and never passes out by itself (G-19).</summary>
    [HarmonyPatch(typeof(DateTimeManager.PlayerSleepController), nameof(DateTimeManager.PlayerSleepController.UpdatePlayerSleepState))]
    [HarmonyPrefix]
    public static bool BeforeUpdatePlayerSleepState()
    {
        return !ClockService.SkipSleepOnClient();
    }
}

/// <summary>
/// In a room with another player, the pause menu and pausing modals do not pause the game (G-10, <see cref="ClockService"/>).
/// </summary>
[HarmonyPatch]
public static class GameStateManager_Patches
{
    [HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.UpdateTimeScale))]
    [HarmonyPostfix]
    public static void AfterUpdateTimeScale()
    {
        ClockService.KeepSessionRunning();
    }
}
