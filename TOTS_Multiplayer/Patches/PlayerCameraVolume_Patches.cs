using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TotS;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The game's camera volumes react to any collider tagged <c>Player</c> and then move this game's camera
/// (<c>PlayerCamera.Instance.SetTargetSettings</c>): <c>PlayerCameraTransitionVolume</c> (closer views indoors and in
/// tight spots), <c>PlayerCameraLookAt</c>, <c>PlayerCameraTwoSidedTransitionVolume</c>, and the debug
/// <c>DebugForceCredits</c>. A remote hobbit is the player prefab and carries the tag, so another player walking into
/// a house would change the view of the player watching (G-07 audit). Their trigger handlers skip remote hobbits.
/// </summary>
[HarmonyPatch]
public static class PlayerCameraVolume_Patches
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (System.Type type in new[] { typeof(PlayerCameraTransitionVolume), typeof(PlayerCameraLookAt), typeof(PlayerCameraTwoSidedTransitionVolume), typeof(DebugForceCredits) })
        {
            foreach (string name in new[] { "OnTriggerEnter", "OnTriggerExit" })
            {
                MethodInfo method = AccessTools.Method(type, name, new[] { typeof(Collider) });
                if (method != null)
                {
                    yield return method;
                }
            }
        }
    }

    private static bool Prefix(Collider other)
    {
        return !RemotePlayer.IsPartOfRemoteHobbit(other);
    }
}
