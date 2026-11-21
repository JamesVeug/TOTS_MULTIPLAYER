using System.Linq;
using System.Reflection;
using HarmonyLib;
using Lab42.Platforms;
using TotS;
using TotS.Character.NPCCharacter;
using TotS.Scenarios;
using TotS.Speech;

namespace Multiplayer;

/// <summary>
/// The named villagers in a shared world (backlog A-02, <see cref="NpcSync"/>): a villager another game drives does not run
/// its own AI here; a dialogue on this game takes the villager it talks to; the game's dialogues and menus do not freeze the
/// villagers; on the host a remote hobbit keeps villagers near it animating.
/// </summary>
[HarmonyPatch]
public static class Npc_Patches
{
    /// <summary>A puppet's registry is not ticked: no scenario starts, no activity runs, nothing spawns it but its driver's packets.</summary>
    [HarmonyPatch(typeof(NPCManager.NPCData), nameof(NPCManager.NPCData.UpdateRegistry))]
    [HarmonyPrefix]
    public static bool BeforeUpdateRegistry(NPCManager.NPCData __instance)
    {
        return NpcSync.BeforeUpdateRegistry(__instance);
    }

    /// <summary>This game's dialogue registers its scenario on each villager in it: this game drives them for the dialogue.</summary>
    [HarmonyPatch(typeof(NPCManager), nameof(NPCManager.TryRegisterScenario), typeof(ulong), typeof(IScenario))]
    [HarmonyPostfix]
    public static void AfterRegisterScenario(ulong npc, IScenario scenario, bool __result)
    {
        if (__result && scenario is DialogueManager.DialogueScenario)
        {
            NpcSync.OnLocalDialogueScenario(npc, registered: true);
        }
    }

    /// <summary>The dialogue's clean-up takes its scenario off again: the villager goes back to its driver (the host).</summary>
    [HarmonyPatch(typeof(NPCManager), nameof(NPCManager.TryDeregisterScenario), typeof(ulong), typeof(IScenario))]
    [HarmonyPostfix]
    public static void AfterDeregisterScenario(ulong npc, IScenario scenario)
    {
        if (scenario is DialogueManager.DialogueScenario)
        {
            NpcSync.OnLocalDialogueScenario(npc, registered: false);
        }
    }

    /// <summary>
    /// The game freezes every villager's movement in its dialogue, map and menu states; in a shared world those leave the
    /// villagers moving (they are everyone's). The method's own logic, with the frozen behaviour replaced.
    /// </summary>
    [HarmonyPatch(typeof(NPCMovement), nameof(NPCMovement.UpdateMovementRequestState))]
    [HarmonyPrefix]
    public static bool BeforeUpdateMovementRequestState(NPCMovement __instance, GameStateManager.GameState currState)
    {
        if (!NpcSync.Shared || currState == null)
        {
            return true;
        }

        GameStateManager.IStateCapabilityAI.GameStateAIMovementBehaviour behaviour = NpcSync.MovementBehaviour(currState.GetCapabilityAI().GetAIMovementBehaviour());
        __instance.m_MovementBehaviour = behaviour;
        switch (behaviour)
        {
            case GameStateManager.IStateCapabilityAI.GameStateAIMovementBehaviour.Frozen:
                if (__instance.m_ActiveMovementRequest != null && !__instance.m_ActiveMovementRequest.IsPaused)
                {
                    __instance.Pause();
                }

                break;
            case GameStateManager.IStateCapabilityAI.GameStateAIMovementBehaviour.FreeMovement:
                if (__instance.m_ActiveMovementRequest != null && __instance.m_ActiveMovementRequest.IsPaused)
                {
                    __instance.Resume();
                }

                break;
        }

        return false;
    }

    /// <summary>The game pauses every villager's operating when a dialogue starts; in a shared world only those in it pause.</summary>
    [HarmonyPatch(typeof(NPC), nameof(NPC.DialogueEntered))]
    [HarmonyPrefix]
    public static bool BeforeDialogueEntered(NPC __instance)
    {
        return NpcSync.ShouldPauseForDialogue(__instance);
    }

    /// <summary>A puppet's art offset (sitting) is its driver's, put on after the game's own art update.</summary>
    [HarmonyPatch(typeof(NPCMovement), nameof(NPCMovement.UpdateArtPosition))]
    [HarmonyPostfix]
    public static void AfterUpdateArtPosition(NPCMovement __instance)
    {
        NpcPuppet puppet = __instance.m_NPCHub != null ? __instance.m_NPCHub.GetComponent<NpcPuppet>() : null;
        if (puppet != null && puppet.HasArtOffset)
        {
            puppet.ApplyArtOffset(__instance.m_ArtTransform);
        }
    }

    /// <summary>A villager this game drives warped: the others put it there at once.</summary>
    [HarmonyPatch(typeof(NPCMovement), nameof(NPCMovement.WarpWrapper))]
    [HarmonyPostfix]
    public static void AfterWarp(NPCMovement __instance)
    {
        NpcSync.OnWarped(__instance);
    }

    /// <summary>On the host a villager near a remote hobbit keeps animating when the host's own player is far.</summary>
    [HarmonyPatch(typeof(NPCPlayerDistanceDriver.NPCAnimatorDistanceDriver), nameof(NPCPlayerDistanceDriver.NPCAnimatorDistanceDriver.OnDistanceEnd))]
    [HarmonyPrefix]
    public static bool BeforeAnimatorDistanceEnd(NPCPlayerDistanceDriver.NPCAnimatorDistanceDriver __instance)
    {
        return !NpcSync.KeepAnimating(__instance.m_Character);
    }
}

/// <summary>A villager's Use (<c>NPCDialogue</c>'s explicit <c>Interactable.IVerbQuickInteract.QuickInteractEnd</c>, Used): one talker per villager (A-02).</summary>
[HarmonyPatch]
public static class NPCDialogueUse_Patch
{
    public static MethodBase TargetMethod() =>
        AccessTools.GetDeclaredMethods(typeof(NPCDialogue)).First(m => m.Name.EndsWith("QuickInteractEnd"));

    [HarmonyPrefix]
    public static bool Prefix(NPCDialogue __instance, Interactable __0, Holdable.QuickUsingEndReason __1, Interactable.QuickInteractingArgs __2)
    {
        return __1 != Holdable.QuickUsingEndReason.Used || NpcTalkHandler.BeforeTalk(__instance, __0, __2);
    }
}

/// <summary>A villager's Talk prompt (<c>NPCDialogue</c>'s explicit touch start): disabled while another player talks to them (A-02).</summary>
[HarmonyPatch]
public static class NPCDialogueTouchStart_Patch
{
    public static MethodBase TargetMethod() =>
        AccessTools.GetDeclaredMethods(typeof(NPCDialogue)).First(m => m.Name.EndsWith("TouchStart"));

    [HarmonyPostfix]
    public static void Postfix(NPCDialogue __instance)
    {
        if (NpcSync.Shared)
        {
            NpcSync.RefreshPrompt(__instance);
        }
    }
}
