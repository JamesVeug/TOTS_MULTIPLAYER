using HarmonyLib;
using TotS;
using UnityEngine;

namespace Multiplayer;

[HarmonyPatch]
public static class LoadingWorldGameState_Patches
{
    [HarmonyPatch(typeof(LoadingWorldGameState), nameof(LoadingWorldGameState.LoadComplete))]
    [HarmonyPostfix]
    public static void LoadCompletePostfix(LoadingWorldGameState __instance)
    {
        Debug.Log("LoadCompletePostfix");
        // SimulatedPlayer p = LocalSimulatedPlayerManager.Instance.Create();
        // p.JoinRoom(RealtimeManager.Instance.CurrentRoom.Name); // Join the room we're in right now
        Debug.Log("Created simulated player and they are joining the game");
    }
}