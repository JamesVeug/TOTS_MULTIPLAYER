using HarmonyLib;
using RealtimeService;
using TotS;

namespace Multiplayer;

/// <summary>
/// Tells the movement service when the local hobbit warps, so the others put its remote hobbit at the new place at
/// once instead of sliding it there (backlog G-05). Every warp of the game ends in one of these two methods:
/// <c>PlayerMovement.WarpToDestination</c> (the game's teleports, quests, cooking, bed, the debug panel, the agent
/// harness's <c>player_warp</c>) moves the hobbit in <c>MoveAgent</c>; character customisation uses
/// <c>WarpImmediately</c>. The service also treats any jump of more than 3 m in one frame as a warp.
/// </summary>
[HarmonyPatch]
public static class PlayerMovement_Patches
{
    [HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.MoveAgent))]
    [HarmonyPostfix]
    public static void MoveAgent_Postfix(PlayerMovement __instance)
    {
        HobbitMovementService.OnHobbitWarped(__instance.m_Player);
    }

    [HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.WarpImmediately))]
    [HarmonyPostfix]
    public static void WarpImmediately_Postfix(PlayerMovement __instance)
    {
        HobbitMovementService.OnHobbitWarped(__instance.m_Player);
    }
}
