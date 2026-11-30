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
    [HarmonyPrefix]
    public static bool TotsGameStates_Exit_Prefix() => Quit(exit: true);

    [HarmonyPatch(typeof(TotsGameStates), nameof(TotsGameStates.RestartGame))]
    [HarmonyPrefix]
    public static bool TotsGameStates_Quit_Prefix() => Quit(exit: false);

    private static bool Quit(bool exit)
    {
        if (!KeepRoom && RealtimeManager.Instance.HasJoinedRoom && !CleanLeave.QuitGoesAhead(exit))
        {
            // BUG-95: a client sends the host its last changes first; it quits by itself once they are out
            Debug.Log("I'm quitting the game: sending the host my last changes first");
            return false;
        }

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
