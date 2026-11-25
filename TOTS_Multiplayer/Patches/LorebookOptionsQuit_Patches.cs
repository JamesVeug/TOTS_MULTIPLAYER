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
    /// <summary>
    /// Set while this mod quits to the main menu itself, to load the host's world from there (BUG-80): the room is kept.
    /// </summary>
    internal static bool KeepRoom;

    [HarmonyPatch(typeof(TotsGameStates), nameof(TotsGameStates.ExitGame))]
    [HarmonyPatch(typeof(TotsGameStates), nameof(TotsGameStates.RestartGame))]
    [HarmonyPrefix]
    public static bool TotsGameStates_Quit_Prefix()
    {
        if (KeepRoom)
        {
            Debug.Log("Quitting to the main menu to load the host's world there: staying in the room");
        }
        else if (RealtimeManager.Instance.HasJoinedRoom)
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
