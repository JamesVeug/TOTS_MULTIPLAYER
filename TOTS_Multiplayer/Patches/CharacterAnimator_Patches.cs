using System.Collections.Generic;
using HarmonyLib;
using TotS;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// BUG-54: a <see cref="CharacterAnimator"/> registers with the game's <see cref="ScriptsUpdater"/> in its <c>Awake</c>
/// and asks to be taken out in <c>OnDestroy</c>; the updater takes it out at the start of its next update. When a
/// client quits from the world, the game's quit runs inside a script update, the world unloads, and this mod destroys
/// the remote hobbits with <c>DestroyImmediate</c> (<c>NetworkPlayerSaveDataManager.RemoveAllRemotePlayers</c>, so that
/// <c>Player.OnDestroy</c> still finds the game's <c>PlayerManager</c>). The updater's loop then reaches the destroyed
/// animator in its copy of the list, and its <c>RunUpdate</c> check, outside the updater's try/catch, threw a
/// <c>NullReferenceException</c> that cut that frame's updates short (seen at every client quit, 2026-11-19). A
/// destroyed animator now answers "do not run" and is taken out, and the first one is logged with whether it was a
/// remote hobbit's (it was, each time).
/// </summary>
[HarmonyPatch]
public static class CharacterAnimator_Patches
{
    private static readonly HashSet<int> s_Reported = new HashSet<int>();

    /// <summary>Logs a remote hobbit's animator being destroyed, to tell a skipped OnDestroy from a lost unregister (BUG-54).</summary>
    [HarmonyPatch(typeof(CharacterAnimator), "OnDestroy")]
    [HarmonyPostfix]
    private static void OnDestroy_Postfix(CharacterAnimator __instance)
    {
        int id = __instance.GetInstanceID();
        if (RemoteHobbitAnimation.IsRemoteAnimator(id))
        {
            Debug.Log($"A remote hobbit's CharacterAnimator (instance {id}) is destroyed and takes itself out of the ScriptsUpdater " +
                      $"(updater {(ScriptsUpdater.s_instance != null ? ScriptsUpdater.s_instance.GetInstanceID().ToString() : "none")})");
        }
    }

    [HarmonyPatch(typeof(CharacterAnimator), nameof(CharacterAnimator.RunUpdate), MethodType.Getter)]
    [HarmonyPrefix]
    private static bool RunUpdate_Prefix(CharacterAnimator __instance, ref bool __result)
    {
        if (__instance != null) // Unity's test: false once the component is destroyed
        {
            return true;
        }

        __result = false;
        if (ReferenceEquals(__instance, null))
        {
            return false;
        }

        int id = __instance.GetInstanceID(); // kept by the managed object after destruction
        if (s_Reported.Add(id))
        {
            ScriptsUpdater.Instance.Unregister(__instance);
            Debug.LogWarning($"BUG-54: a destroyed CharacterAnimator (instance {id}, " +
                             (RemoteHobbitAnimation.IsRemoteAnimator(id) ? "a remote hobbit's" : "not a remote hobbit's") +
                             ") was still in the game's ScriptsUpdater (updater " + (ScriptsUpdater.s_instance != null ? ScriptsUpdater.s_instance.GetInstanceID().ToString() : "none") +
                             "); taken out" + (s_Reported.Count > 1 ? $" ({s_Reported.Count} so far)" : ""));
        }

        return false;
    }
}
