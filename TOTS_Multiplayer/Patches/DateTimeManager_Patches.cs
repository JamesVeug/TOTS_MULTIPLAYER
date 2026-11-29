using HarmonyLib;
using RealtimeService;
using TotS;
using TotS.DateTime;
using TotS.DateTime.Weather;
using TotS.SaveGame;
using TotS.Scripts.DateTime;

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
    /// Every night starts here (the bed, passing out, the debug "next day", a festival's end). In a room the host starts
    /// the night for everyone and each game plays its own (G-19, <see cref="ClockService"/>, ClockService.Night.cs).
    /// </summary>
    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.DoDayTransition), new[] { typeof(string), typeof(int), typeof(Location) })]
    [HarmonyPrefix]
    public static bool BeforeDayTransitionByDays(DateTimeManager __instance, string dayTransitionSequenceID, int numberOfDaysToTransition)
    {
        return ClockService.BeforeDoDayTransition(__instance, dayTransitionSequenceID, null, numberOfDaysToTransition);
    }

    [HarmonyPatch(typeof(DateTimeManager), nameof(DateTimeManager.DoDayTransition), new[] { typeof(string), typeof(ShireDateTime), typeof(Location) })]
    [HarmonyPrefix]
    public static bool BeforeDayTransitionToDateTime(DateTimeManager __instance, string dayTransitionSequenceID, ShireDateTime newDateTime)
    {
        return ClockService.BeforeDoDayTransition(__instance, dayTransitionSequenceID, newDateTime, 0);
    }

    /// <summary>Not drowsy, not falling asleep, not passing out while waiting in bed or in the shared night (G-19).</summary>
    [HarmonyPatch(typeof(DateTimeManager.PlayerSleepController), nameof(DateTimeManager.PlayerSleepController.UpdatePlayerSleepState))]
    [HarmonyPrefix]
    public static bool BeforeUpdatePlayerSleepState()
    {
        return ClockService.SleepStateRuns();
    }
}

/// <summary>
/// The shared night (G-19, <see cref="ClockService"/>): the bed's confirmation waits for the others, the night ends on the
/// host's date and time, and a client in a room writes no autosave.
/// </summary>
[HarmonyPatch]
public static class DayTransitionController_Patches
{
    [HarmonyPatch(typeof(DayTransitionController), nameof(DayTransitionController.AdvanceDayTransitionSequence))]
    [HarmonyPrefix]
    public static bool BeforeAdvance(DayTransitionController __instance)
    {
        return ClockService.BeforeAdvanceSequence(__instance);
    }

    [HarmonyPatch(typeof(DayTransitionController), nameof(DayTransitionController.CancelDayTransitionSequence))]
    [HarmonyPrefix]
    public static void BeforeCancel()
    {
        ClockService.BeforeCancelSequence();
    }

    [HarmonyPatch(typeof(DayTransitionController), nameof(DayTransitionController.DoDateChange))]
    [HarmonyPrefix]
    public static void BeforeDateChange(DayTransitionController __instance)
    {
        ClockService.BeforeDoDateChange(__instance);
    }

    [HarmonyPatch(typeof(DayTransitionController), nameof(DayTransitionController.DoDateChange))]
    [HarmonyFinalizer]
    public static void AfterDateChange()
    {
        ClockService.AfterDoDateChange();
    }

    [HarmonyPatch(typeof(DayTransitionController), nameof(DayTransitionController.TeleportPlayer))]
    [HarmonyPrefix]
    public static void BeforeTeleport(DayTransitionController __instance)
    {
        ClockService.BeforeTeleportPlayer(__instance);
    }

    [HarmonyPatch(typeof(DayTransitionController), nameof(DayTransitionController.DoDayTransitionSequenceCompleted))]
    [HarmonyFinalizer]
    public static void AfterCompleted()
    {
        ClockService.AfterSequenceCompleted();
    }

    [HarmonyPatch(typeof(AutoSaveManager), nameof(AutoSaveManager.StartAutoSave))]
    [HarmonyPrefix]
    public static bool BeforeAutoSave()
    {
        return !ClockService.RefuseAutoSaveOnClient();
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
