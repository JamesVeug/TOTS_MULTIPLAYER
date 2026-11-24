using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Lab42.Platforms;
using TotS;
using TotS.Activities;
using TotS.Animals;
using TotS.Character;
using TotS.Character.NPCCharacter;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The background villagers and animals in a shared world (backlog A-14, <see cref="BackgroundSync"/>): a client spawns none of
/// its own; on the host every player counts as the player for the spawners, the pool, the despawn checks and the chickens; an
/// animal shown from the host's packets runs no state machine; no player's dialogue or cutscene stops them.
/// </summary>
[HarmonyPatch]
public static class Background_Patches
{
    /// <summary>A client showing the host's places none of its own.</summary>
    [HarmonyPatch(typeof(TertiaryNPCSpawner), nameof(TertiaryNPCSpawner.AddNPCs))]
    [HarmonyPrefix]
    public static bool BeforeAddNPCs() => BackgroundSync.MaySpawn();

    /// <summary>Nor those a scene's saved state names (the host's, as a client loads its world or an area).</summary>
    [HarmonyPatch(typeof(TertiaryNPCSpawner), nameof(TertiaryNPCSpawner.AddSpecificNPCs))]
    [HarmonyPrefix]
    public static bool BeforeAddSpecificNPCs() => BackgroundSync.MaySpawn();

    /// <summary>On the host a spawner near a remote hobbit has the priority it would have near the host's own player.</summary>
    [HarmonyPatch(typeof(DistanceToPlayerRequestPriorityModifier), nameof(DistanceToPlayerRequestPriorityModifier.GetPriorityModifierValue))]
    [HarmonyPostfix]
    public static void AfterDistancePriority(DistanceToPlayerRequestPriorityModifier __instance, ref double __result)
    {
        if (!BackgroundSync.HostRuns || __instance.m_IsGlobal || __instance.m_Spawner == null)
        {
            return;
        }

        __result = BackgroundSync.PriorityFor(__instance.m_Spawner.transform.position, __instance.m_DistanceThreshold, __result);
    }

    /// <summary>On the host the pool does not take an instance from beside a remote hobbit to place it elsewhere.</summary>
    [HarmonyPatch(typeof(NPCPool), nameof(NPCPool.GetRelocatableInstances))]
    [HarmonyPostfix]
    public static void AfterRelocatableInstances(NPCPool __instance, List<NPCInstanceInfo> __result)
    {
        if (BackgroundSync.HostRuns && __instance.m_Settings != null)
        {
            BackgroundSync.KeepNearRemotes(__result, __instance.m_Settings.MinDistanceFromPlayerToAllowRelocateSq);
        }
    }

    /// <summary>On the host a spawner that thins out keeps those a remote hobbit could see.</summary>
    [HarmonyPatch(typeof(TertiaryNPCSpawner), nameof(TertiaryNPCSpawner.CanPlayerSeeNPC))]
    [HarmonyPostfix]
    public static void AfterCanPlayerSeeNPC(NPCHub npcHub, ref bool __result)
    {
        if (!__result && npcHub != null && BackgroundSync.HostRuns)
        {
            __result = BackgroundSync.NearRemote(npcHub.transform.position, BackgroundSync.SeeDistanceSq);
        }
    }

    // Inside TertiaryNPCCharacterActivities' update: its pending despawns check the host's camera only
    private static bool s_InActivitiesUpdate;

    [HarmonyPatch(typeof(TertiaryNPCCharacterActivities), nameof(TertiaryNPCCharacterActivities.ScriptUpdate))]
    [HarmonyPrefix]
    public static void BeforeActivitiesUpdate() => s_InActivitiesUpdate = true;

    [HarmonyPatch(typeof(TertiaryNPCCharacterActivities), nameof(TertiaryNPCCharacterActivities.ScriptUpdate))]
    [HarmonyFinalizer]
    public static void AfterActivitiesUpdate() => s_InActivitiesUpdate = false;

    /// <summary>
    /// On the host a background villager whose activities are over vanishes once off the camera for 10 s: not while a remote
    /// hobbit could see it (it would vanish in front of that player).
    /// </summary>
    [HarmonyPatch(typeof(BoundsOffCameraTimer), nameof(BoundsOffCameraTimer.Update))]
    [HarmonyPostfix]
    public static void AfterOffCameraUpdate(BoundsOffCameraTimer __instance, ref bool __result)
    {
        if (__result && s_InActivitiesUpdate && BackgroundSync.HostRuns && BackgroundSync.HoldDespawn(__instance.m_Colliders))
        {
            __instance.m_CountdownTimer.Reset();
            __result = false;
        }
    }

    /// <summary>
    /// The game freezes every animal's movement in its dialogue, map and menu states; in a shared world those leave them moving
    /// (they are everyone's), as A-02 does for the villagers. The method's own logic, with the frozen behaviour replaced.
    /// </summary>
    [HarmonyPatch(typeof(AnimalMovement), nameof(AnimalMovement.StateChanging))]
    [HarmonyPrefix]
    public static bool BeforeAnimalStateChanging(AnimalMovement __instance, GameStateManager.GameState newState)
    {
        if (!BackgroundSync.Shared || newState == null)
        {
            return true;
        }

        switch (NpcSync.MovementBehaviour(newState.GetCapabilityAI().GetAIMovementBehaviour()))
        {
            case GameStateManager.IStateCapabilityAI.GameStateAIMovementBehaviour.Frozen:
                __instance.Pause();
                break;
            case GameStateManager.IStateCapabilityAI.GameStateAIMovementBehaviour.FreeMovement:
                __instance.Resume();
                break;
        }

        return false;
    }

    /// <summary>
    /// The game puts every background villager and animal back while a state disables the AI (a cutscene); in a shared world the
    /// host's keep going for the others (each player watches their own cutscenes, A-09).
    /// </summary>
    [HarmonyPatch(typeof(NPCManager), nameof(NPCManager.UpdateTertiaryNPCs))]
    [HarmonyPrefix]
    public static bool BeforeUpdateTertiaryNPCs(NPCManager __instance, GameStateManager.IStateCapabilityAI stateCapabilityAI)
    {
        if (!BackgroundSync.HostRuns || stateCapabilityAI == null ||
            stateCapabilityAI.GetAIAvailabilityBehaviour() != GameStateManager.IStateCapabilityAI.GameStateAIAvailabilityBehaviour.Disabled)
        {
            return true;
        }

        __instance.m_Active = true;
        foreach (TertiaryNPCSpawner spawner in __instance.m_AllSpawners)
        {
            __instance.ActivateTertiaryNPCSpawner(spawner);
        }

        return false;
    }

    /// <summary>A spawner a scene registers while the host's own state disables the AI starts anyway in a shared world.</summary>
    [HarmonyPatch(typeof(NPCManager), nameof(NPCManager.RegisterSpawner))]
    [HarmonyPostfix]
    public static void AfterRegisterSpawner(NPCManager __instance, TertiaryNPCSpawner spawner)
    {
        if (spawner != null && BackgroundSync.HostRuns && __instance.m_SpawnState == spawner.RequiredSpawnState)
        {
            spawner.ActivateTertiarySpawner();
        }
    }

    /// <summary>
    /// A villager shown as a puppet (a named one another game drives, A-02, or a background one shown from the host's packets) and,
    /// on a client that shows the host's background, any background villager in the pool, start no activities of their own (a
    /// spawner's repeat, a greeting).
    /// </summary>
    [HarmonyPatch(typeof(NPCActivityRunner), nameof(NPCActivityRunner.Run))]
    [HarmonyPrefix]
    public static bool BeforeActivitiesRun(NPCActivityRunner __instance) => !RunsNothing(__instance);

    private static bool RunsNothing(NPCActivityRunner runner) => BackgroundSync.RunnerHeld(runner) || NpcPuppet.RunsNoActivities(runner);

    /// <summary>Nor runs any left from before (one left over a world reload throws every frame).</summary>
    [HarmonyPatch(typeof(NPCActivityRunner), nameof(NPCActivityRunner.ScriptUpdate))]
    [HarmonyPrefix]
    public static bool BeforeActivitiesUpdate(NPCActivityRunner __instance)
    {
        if (!RunsNothing(__instance))
        {
            return true;
        }

        if (__instance.m_Runner != null)
        {
            __instance.m_Runner = null; // dropped, not cancelled: a broken activity's cancel may throw too
        }

        return false;
    }

    /// <summary>An animal shown from the host's packets runs no state machine (the game's greeting cool-down would enter it again).</summary>
    [HarmonyPatch(typeof(StateMachine), nameof(StateMachine.Enter))]
    [HarmonyPrefix]
    public static bool BeforeStateMachineEnter(StateMachine __instance) => !AnimalPuppet.IsHeld(__instance);

    /// <summary>The host's chicken takes flight: the others play its startle too.</summary>
    [HarmonyPatch(typeof(ChickenFleeState), nameof(ChickenFleeState.Enter))]
    [HarmonyPostfix]
    public static void AfterFleeEnter(ChickenFleeState __instance) => BackgroundSync.NoteStartle(__instance.m_Hub);

    [HarmonyPatch(typeof(ChickenFollowState), nameof(ChickenFollowState.Enter))]
    [HarmonyPostfix]
    public static void AfterFollowEnter(ChickenFollowState __instance) => BackgroundSync.NoteStartle(__instance.m_Hub);
}

/// <summary>
/// A chicken runs from (or follows) the game's active player (<c>PlayerManager.ActivePlayer</c>, read in its flight, avoidance and
/// follow states): on the host of a shared world the nearest hobbit, remote ones included (<see cref="BackgroundSync.ScaringPlayer"/>),
/// so a client's hobbit herds the host's chickens.
/// </summary>
[HarmonyPatch]
public static class ChickenScare_Patch
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(ChickenFleeState), nameof(ChickenFleeState.ChickenFlee));
        yield return AccessTools.Method(typeof(ChickenAvoidanceState), nameof(ChickenAvoidanceState.ChickenAvoidance));
        yield return AccessTools.PropertyGetter(typeof(ChickenFollowState), nameof(ChickenFollowState.Target));
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        MethodInfo activePlayer = AccessTools.PropertyGetter(typeof(TotS.PlayerManager), nameof(TotS.PlayerManager.ActivePlayer));
        MethodInfo scaring = AccessTools.Method(typeof(BackgroundSync), nameof(BackgroundSync.ScaringPlayer));
        int replaced = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if ((instruction.opcode == OpCodes.Callvirt || instruction.opcode == OpCodes.Call) && instruction.operand is MethodInfo method && method == activePlayer)
            {
                // [manager] → [manager, this] → ScaringPlayer(manager, this)
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
                yield return new CodeInstruction(OpCodes.Call, scaring);
                replaced++;
                continue;
            }

            yield return instruction;
        }

        if (replaced == 0)
        {
            Debug.LogWarning($"[Background] {original.DeclaringType?.Name}.{original.Name}: no read of the active player found to replace.");
        }
    }
}
