using HarmonyLib;
using TotS;
using TotS.Character.NPCCharacter;
using TotS.Cutscenes;
using TotS.Timeline;
using UnityEngine.Playables;

namespace Multiplayer;

/// <summary>
/// Cutscenes in a shared world (backlog A-09, <see cref="CutsceneSync"/>): no cutscene suppresses the villagers or sets the shared
/// clock for the others. Outside a shared world every patch here leaves the game alone.
/// </summary>
[HarmonyPatch]
public static class Cutscene_Patches
{
    /// <summary>
    /// The game state changed: the game suppresses every named villager for a state whose AI is <c>Disabled</c> (a cutscene manager
    /// scene). Skipped in a shared world: the villagers are everyone's.
    /// </summary>
    [HarmonyPatch(typeof(NPCManager), nameof(NPCManager.UpdatePrimaryNPCs))]
    [HarmonyPrefix]
    public static bool BeforeUpdatePrimaryNPCs(NPCManager __instance, GameStateManager.IStateCapabilityAI stateCapabilityAI)
    {
        return CutsceneSync.BeforeUpdatePrimaryNPCs(__instance, stateCapabilityAI);
    }

    /// <summary>A cutscene manager scene's markers: its time markers do not set the shared clock in a shared world (its sun's do).</summary>
    [HarmonyPatch(typeof(CutsceneController), nameof(CutsceneController.OnNotify))]
    [HarmonyPrefix]
    public static bool BeforeOnNotify(CutsceneController __instance, INotification notification)
    {
        return !(notification is DateTimeOverrideMarker marker && CutsceneSync.SkipTimeMarker(__instance, marker));
    }

    /// <summary>A cutscene manager scene's reset of the clock at its end: skipped with its markers in a shared world (let through for a scene whose markers set the clock).</summary>
    [HarmonyPatch(typeof(CutsceneResetDateTimeOverrides), nameof(CutsceneResetDateTimeOverrides.CutsceneFinished))]
    [HarmonyPrefix]
    public static bool BeforeResetDateTime(CutsceneResetDateTimeOverrides __instance)
    {
        return !CutsceneSync.SkipTimeReset(__instance);
    }
}
