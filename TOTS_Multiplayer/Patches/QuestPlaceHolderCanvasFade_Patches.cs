using HarmonyLib;
using TotS.Quests;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A quest placeholder sign fades in while "the real player" (a collider with a Player and a streaming agent) is near.
/// On the host a remote hobbit keeps its streaming agent (G-06); these keep it from counting, on entry and exit alike,
/// so the count stays balanced. See <see cref="BarkTrigger_Patches"/>. What the signs counted is recorded for the
/// control tool <c>test_triggers</c>.
/// </summary>
[HarmonyPatch]
public static class QuestPlaceHolderCanvasFade_Patches
{
    [HarmonyPatch(typeof(QuestPlaceHolderCanvasFade), nameof(QuestPlaceHolderCanvasFade.OnTriggerEnter))]
    [HarmonyPrefix]
    private static bool OnTriggerEnter_Prefix(QuestPlaceHolderCanvasFade __instance, Collider other) => Allow(__instance, other, "enter");

    [HarmonyPatch(typeof(QuestPlaceHolderCanvasFade), nameof(QuestPlaceHolderCanvasFade.OnTriggerExit))]
    [HarmonyPrefix]
    private static bool OnTriggerExit_Prefix(QuestPlaceHolderCanvasFade __instance, Collider other) => Allow(__instance, other, "exit");

    private static bool Allow(QuestPlaceHolderCanvasFade sign, Collider other, string action)
    {
        bool remote = RemotePlayer.IsRemoteHobbit(other);
        if (BarkTrigger_Patches.IsPlayerWithAgent(other))
        {
            // The count before the game's handler runs (the local hobbit's enter or exit then changes it by one)
            TriggerAudit.Record(sign, "questSign", action, other, remote, $"count before {sign.m_Count}");
        }

        return !remote;
    }
}
