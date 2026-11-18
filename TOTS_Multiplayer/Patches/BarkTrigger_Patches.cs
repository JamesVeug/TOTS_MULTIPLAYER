using HarmonyLib;
using TotS.Barks;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The game decides "the real player walked in here" by a collider that has a Player and a streaming agent
/// (<c>BarkTrigger.IsActualPlayer</c>; <c>QuestPlaceHolderCanvasFade</c> inlines the same test). On the host a remote
/// hobbit keeps its streaming agent (G-06), so without this it would register an area's barks on the host as it
/// walked in, and could keep them registered. Only the local player counts.
/// </summary>
[HarmonyPatch]
public static class BarkTrigger_Patches
{
    [HarmonyPatch(typeof(BarkTrigger), "IsActualPlayer")]
    [HarmonyPostfix]
    private static void IsActualPlayer_Postfix(Collider other, ref bool __result)
    {
        if (__result && RemotePlayer.IsRemoteHobbit(other))
        {
            __result = false;
        }
    }
}
