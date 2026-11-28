using HarmonyLib;
using TotS;
using TotS.Clubs;
using TotS.Clubs.Missions;
using TotS.Customisation;
using TotS.DateTime;
using TotS.Scripts.DLC;
using TotS.Tutorialisation;
using TotS.UI;
using TotS.Unlock;

namespace Multiplayer;

/// <summary>
/// A player's own clubs, club missions and tutorials (backlog A-11, <see cref="PlayerProgress"/>): kept by the game's own
/// code on each game; a client's are sent to the host with its inventory message when the game reports a change, and a
/// joiner's own go in place of the host's once each system has read the world's save.
/// </summary>
[HarmonyPatch]
public static class Progress_Patches
{
    // ---- the game reports a change

    /// <summary>A club's XP changed (any source: a catch, a meal, a harvest, a forageable, a reward, a debug panel).</summary>
    [HarmonyPatch(typeof(ClubManager), nameof(ClubManager.ClubXPChanged))]
    [HarmonyPostfix]
    private static void ClubXPChanged_Postfix() => PlayerProgress.NoteChanged();

    /// <summary>A claimed mission counted something.</summary>
    [HarmonyPatch(typeof(ClubManager), nameof(ClubManager.ClubMissionUpdated))]
    [HarmonyPostfix]
    private static void ClubMissionUpdated_Postfix() => PlayerProgress.NoteChanged();

    /// <summary>A mission claimed from the board or handed in, or a new board.</summary>
    [HarmonyPatch(typeof(ClubMissionController), nameof(ClubMissionController.OnMissionsChanged))]
    [HarmonyPostfix]
    private static void OnMissionsChanged_Postfix() => PlayerProgress.NoteChanged();

    /// <summary>The tutorials skipped, or no longer (the Lorebook's setting, the debug skipper).</summary>
    [HarmonyPatch(typeof(Tutorials), nameof(Tutorials.Skip))]
    [HarmonyPostfix]
    private static void TutorialsSkip_Postfix() => PlayerProgress.NoteChanged();

    // ---- the game systems have read the world's save (at its read, or when they register later)

    /// <summary>
    /// Noted here, not only on the records' manager: the <c>TutorialManager</c> is one of the game's persistent systems and
    /// reads a world's save before the first world has made the manager.
    /// </summary>
    internal static void Read(string key)
    {
        PlayerProgress.MarkRead(key);
        NetworkPlayerSaveDataManager.Instance?.TryApplyOwnProgress(key, $"after the {key} read");
    }

    [HarmonyPatch(typeof(ClubManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void ClubManager_PostRead_Postfix() => Read(PlayerProgress.ClubsKey);

    [HarmonyPatch(typeof(ClubMissionController), nameof(ClubMissionController.PostReadSaveGame))]
    [HarmonyPostfix]
    private static void ClubMissionController_PostRead_Postfix() => Read(PlayerProgress.MissionsKey);

    [HarmonyPatch(typeof(TutorialManager), nameof(TutorialManager.PostReadSaveGame))]
    [HarmonyPostfix]
    private static void TutorialManager_PostRead_Postfix() => Read(PlayerProgress.TutorialsKey);

    // ---- BUG-84: the rest of the player's own (PlayerPersonal)

    /// <summary>The emote wheel as the game's prefab has it, before any read: a player new to a world gets it.</summary>
    [HarmonyPatch(typeof(EmoteManager), "OnEnable")]
    [HarmonyPrefix]
    private static void EmoteManager_OnEnable_Prefix(EmoteManager __instance) => PlayerPersonal.NoteDefaultEmotes(__instance);

    [HarmonyPatch(typeof(EmoteManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void EmoteManager_PostRead_Postfix() => Read(PlayerPersonal.EmotesKey);

    [HarmonyPatch(typeof(CharacterCustomisationManager), nameof(CharacterCustomisationManager.PostReadSaveGame))]
    [HarmonyPostfix]
    private static void Outfits_PostRead_Postfix() => Read(PlayerPersonal.OutfitsKey);

    [HarmonyPatch(typeof(TaskTrackerManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void TaskTracker_PostRead_Postfix() => Read(PlayerPersonal.PinnedTaskKey);

    [HarmonyPatch(typeof(PlayerDailyActivityTracker), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void DayActivity_PostRead_Postfix() => Read(PlayerPersonal.DayActivityKey);

    [HarmonyPatch(typeof(NewBadgeHandler), nameof(NewBadgeHandler.PostReadSaveGame))]
    [HarmonyPostfix]
    private static void Badges_PostRead_Postfix() => Read(PlayerPersonal.BadgesKey);

    [HarmonyPatch(typeof(MiscReferenceDataLookup), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void Misc_PostRead_Postfix() => Read(PlayerPersonal.MiscKey);

    [HarmonyPatch(typeof(SharedMealReferenceDataLookup), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void Meals_PostRead_Postfix() => Read(PlayerPersonal.MealsKey);

    [HarmonyPatch(typeof(DateTimeManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void Clock_PostRead_Postfix() => Read(PlayerPersonal.PassOutsKey);

    /// <summary>The tool wheel (A-18b: the tools are each player's).</summary>
    [HarmonyPatch(typeof(PlayerHandManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void PlayerHands_PostRead_Postfix() => Read(PlayerPersonal.PlayerHandsKey);
}

/// <summary>Unlocks (backlog A-11, <see cref="UnlockSync"/>): the household's, told to every game.</summary>
[HarmonyPatch]
public static class Unlock_Patches
{
    /// <summary>Every unlock goes through here: in a shared world the others repeat it.</summary>
    [HarmonyPatch(typeof(UnlockManager), nameof(UnlockManager.NotifyUnlockRequest))]
    [HarmonyPrefix]
    private static void NotifyUnlockRequest_Prefix(string unlockString, bool showPrompt, out UnlockSync.Before __state)
    {
        __state = UnlockSync.OnNotify(unlockString, showPrompt);
    }

    [HarmonyPatch(typeof(UnlockManager), nameof(UnlockManager.NotifyUnlockRequest))]
    [HarmonyFinalizer]
    private static void NotifyUnlockRequest_Finalizer(UnlockSync.Before __state)
    {
        UnlockSync.AfterNotify(__state);
    }

    /// <summary>This game's own DLC: its unlocks stay this game's.</summary>
    [HarmonyPatch(typeof(DLCManager), nameof(DLCManager.ApplyLatestDLC))]
    [HarmonyPrefix]
    private static void ApplyLatestDLC_Prefix() => UnlockSync.EnterNotShared();

    [HarmonyPatch(typeof(DLCManager), nameof(DLCManager.ApplyLatestDLC))]
    [HarmonyFinalizer]
    private static void ApplyLatestDLC_Finalizer() => UnlockSync.LeaveNotShared();

    /// <summary>The world's initial unlocks, which every game repeats itself at each load.</summary>
    [HarmonyPatch(typeof(InitialUnlocks), "Start")]
    [HarmonyPrefix]
    private static void InitialUnlocks_Prefix() => UnlockSync.EnterNotShared();

    [HarmonyPatch(typeof(InitialUnlocks), "Start")]
    [HarmonyFinalizer]
    private static void InitialUnlocks_Finalizer() => UnlockSync.LeaveNotShared();
}
