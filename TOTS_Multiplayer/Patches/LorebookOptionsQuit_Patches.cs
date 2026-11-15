using Cysharp.Threading.Tasks;
using HarmonyLib;
using RealtimeService.Scripts;
using TotS;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

[HarmonyPatch]
public static class TotsGameStates_Patches
{
    [HarmonyPatch(typeof(TotsGameStates), nameof(TotsGameStates.ExitGame))]
    [HarmonyPatch(typeof(TotsGameStates), nameof(TotsGameStates.RestartGame))]
    [HarmonyPrefix]
    public static bool SaveGameManager_LoadStartedInternal_Prefix(SaveGameManager __instance)
    {
        if (RealtimeManager.Instance.HasJoinedRoom)
        {
            Debug.Log("I'm quitting the game so leave the room");
            RealtimeManager.Instance.Connection.LeaveRoom().Forget();
        }
        else
        {
            Debug.Log("I'm quitting the game but not in a room so not leaving the room");
        }
        return true;
    }
}
