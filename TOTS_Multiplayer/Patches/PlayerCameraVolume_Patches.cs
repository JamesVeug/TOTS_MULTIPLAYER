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

    private static bool Prefix(MonoBehaviour __instance, Collider other, MethodBase __originalMethod)
    {
        bool remote = RemotePlayer.IsPartOfRemoteHobbit(other);
        if (other != null && other.CompareTag("Player"))
        {
            // For the control tool test_triggers
            TriggerAudit.Record(__instance, "cameraVolume", __originalMethod.Name == "OnTriggerEnter" ? "enter" : "exit", other, remote);
        }

        return !remote;
    }
}

/// <summary>Counts the changes of this game's camera view, for checking that remote hobbits cause none (test_triggers).</summary>
[HarmonyPatch]
public static class PlayerCamera_SetTargetSettings_Patches
{
    [HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.SetTargetSettings))]
    [HarmonyPostfix]
    private static void Postfix() => TriggerAudit.CameraSettingsChanged();
}
