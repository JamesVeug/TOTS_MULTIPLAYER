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
    }
}