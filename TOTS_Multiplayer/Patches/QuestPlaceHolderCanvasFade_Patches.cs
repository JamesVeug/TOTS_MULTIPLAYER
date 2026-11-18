using HarmonyLib;
using TotS.Quests;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A quest placeholder sign fades in while "the real player" (a collider with a Player and a streaming agent) is near.
/// On the host a remote hobbit keeps its streaming agent (G-06); these keep it from counting, on entry and exit alike,
/// so the count stays balanced. See <see cref="BarkTrigger_Patches"/>.
/// </summary>
[HarmonyPatch]
public static class QuestPlaceHolderCanvasFade_Patches
{
    [HarmonyPatch(typeof(QuestPlaceHolderCanvasFade), nameof(QuestPlaceHolderCanvasFade.OnTriggerEnter))]
    [HarmonyPrefix]
    private static bool OnTriggerEnter_Prefix(Collider other) => !RemotePlayer.IsRemoteHobbit(other);

    [HarmonyPatch(typeof(QuestPlaceHolderCanvasFade), nameof(QuestPlaceHolderCanvasFade.OnTriggerExit))]
    [HarmonyPrefix]
    private static bool OnTriggerExit_Prefix(Collider other) => !RemotePlayer.IsRemoteHobbit(other);
}
