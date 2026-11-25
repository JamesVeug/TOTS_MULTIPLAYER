using System.Collections.Generic;
using HarmonyLib;
using Lab42.Performance;
using TotS.Navigation;
using TotS.Scriptable_Objects.Map.Navigation;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The game's own guide-bird defects (BUG-50), seen with this mod removed. Every world load after the first in a
/// process threw: the game keeps the birds' pool in a static field of <see cref="NavigationIndicator"/>, but moves each
/// bird it makes or gets back into the <c>StreamingWorld</c> scene, so the birds die with the world while the pool
/// lives on and hands them out; taking one runs <see cref="NavigationBird.Initialise"/> on a destroyed animator
/// (up to one throw per bird, and no bird at that indicator meanwhile). A multiplayer session loads worlds often
/// (a join after playing alone, a client's resync or reconnect), so a pool whose birds have died is dropped here
/// before the game uses it, and the game's own <c>OnEnable</c> makes a new one.
/// Two smaller throws of the same code are guarded too: an indicator whose graph node is not registered yet
/// (<c>EnsureInitialised</c> passes the missing node on), and a bird still waiting to fly in for a turn the player's
/// path no longer takes, or while there is no player.
/// </summary>
[HarmonyPatch]
public static class GuideBird_Patches
{
    /// <summary>Every bird the game's pool made, to tell when they died with the world they were moved into.</summary>
    private static readonly List<NavigationBird> s_PoolBirds = new();

    // Counted so that each guard logs once
    private static int s_MissingNodesSkipped;
    private static int s_StaleTurnsFaced;

    [HarmonyPatch(typeof(NavigationIndicator), nameof(NavigationIndicator.BirdPoolEvent))]
    [HarmonyPostfix]
    private static void BirdPoolEvent_Postfix(NavigationBird newEffect, GeneralPoolEventEnum ev)
    {
        if (ev == GeneralPoolEventEnum.CreatedItem)
        {
            s_PoolBirds.Add(newEffect);
        }
    }

    [HarmonyPatch(typeof(NavigationIndicator), nameof(NavigationIndicator.OnEnable))]
    [HarmonyPrefix]
    private static void OnEnable_Prefix() => DropDeadPool();

    [HarmonyPatch(typeof(NavigationIndicator), nameof(NavigationIndicator.TurnOn))]
    [HarmonyPrefix]
    private static void TurnOn_Prefix(NavigationIndicator __instance)
    {
        // TurnOn takes a bird from the pool when the indicator has none
        if (__instance.m_instancedBird == null && DropDeadPool())
        {
            __instance.OnEnable(); // the game's own: makes the pool when there is none
        }
    }

    /// <summary>Drops the game's pool when any bird it made has been destroyed. True if it did.</summary>
    private static bool DropDeadPool()
    {
        if (NavigationIndicator.m_BirdPool == null)
        {
            return false;
        }

        int dead = 0;
        foreach (NavigationBird bird in s_PoolBirds)
        {
            if (bird == null)
            {
                dead++;
            }
        }

        if (dead == 0)
        {
            return false;
        }

        // The birds still alive are those never moved into the world, in the pool's own container
        if (NavigationIndicator.m_BirdContainer != null)
        {
            Object.Destroy(NavigationIndicator.m_BirdContainer);
        }

        Debug.Log($"[GuideBirds] {dead} of the {s_PoolBirds.Count} guide birds were destroyed with an earlier world; the game's bird pool is made again (BUG-50).");
        NavigationIndicator.m_BirdContainer = null;
        NavigationIndicator.m_BirdPool = null;
        s_PoolBirds.Clear();
        return true;
    }

    /// <summary><c>EnsureInitialised</c> calls this with the node it did not find.</summary>
    [HarmonyPatch(typeof(NavigationNodeIndicators), nameof(NavigationNodeIndicators.SetVisibility))]
    [HarmonyPrefix]
    private static bool SetVisibility_Prefix(NavigationGraphNode navigationGraphNode)
    {
        if (navigationGraphNode != null)
        {
            return true;
        }

        if (s_MissingNodesSkipped++ == 0)
        {
            Debug.Log("[GuideBirds] A guide-bird indicator asked to show the paths of a graph node that is not registered yet; skipped (BUG-50; counted after this one).");
        }

        return false;
    }

    /// <summary>
    /// A bird turned on for a turn keeps trying to fly in, every frame, until the player is near; meanwhile the path can
    /// change, and the node's status no longer has a turn to face. It then faces the indicator's own way, as the game
    /// does when the configuration does not face the path.
    /// </summary>
    [HarmonyPatch(typeof(NavigationIndicator), nameof(NavigationIndicator.CalculatedFacingDirection))]
    [HarmonyPrefix]
    private static bool CalculatedFacingDirection_Prefix(NavigationIndicator __instance, NavigationConfig config, NodeNavigationStatus nodeStatus, ref Vector3 __result)
    {
        if (__instance.IsEndIndicator || !config.FacePathDirection || (nodeStatus != null && nodeStatus.IsTurn))
        {
            return true;
        }

        if (s_StaleTurnsFaced++ == 0)
        {
            Debug.Log("[GuideBirds] A guide bird flew in for a turn the path no longer takes; it faces the indicator's way (BUG-50; counted after this one).");
        }

        __result = __instance.FacingDirection.normalized;
        return false;
    }

    /// <summary>With no player (a world being replaced) a waiting bird waits, as it does while the player is far.</summary>
    [HarmonyPatch(typeof(NavigationBird), nameof(NavigationBird.TooFarAwayForFlyIn))]
    [HarmonyPrefix]
    private static bool TooFarAwayForFlyIn_Prefix(ref bool __result)
    {
        if (TotS.PlayerManager.TryGetActivePlayer(out TotS.Player player) && player != null && player.Transform != null)
        {
            return true;
        }

        __result = true;
        return false;
    }
}
