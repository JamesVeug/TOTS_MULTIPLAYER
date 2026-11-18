using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TotS;
using TotS.Barks;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The game decides "the real player walked in here" by a collider that has a Player and a streaming agent
/// (<c>BarkTrigger.IsActualPlayer</c>; <c>QuestPlaceHolderCanvasFade</c> inlines the same test). On the host a remote
/// hobbit keeps its streaming agent (G-06), so without this it would register an area's barks on the host as it
/// walked in, and could keep them registered. Only the local player counts.
/// <para>
/// What the triggers did is recorded for the control tool <c>test_triggers</c> (<see cref="TriggerAudit"/>).
/// </para>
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

    [HarmonyPatch(typeof(BarkTrigger), "OnTriggerEnter")]
    [HarmonyPostfix]
    private static void OnTriggerEnter_Postfix(BarkTrigger __instance, Collider other) => Record(__instance, other, "enter");

    [HarmonyPatch(typeof(BarkTrigger), "OnTriggerExit")]
    [HarmonyPostfix]
    private static void OnTriggerExit_Postfix(BarkTrigger __instance, Collider other) => Record(__instance, other, "exit");

    private static void Record(BarkTrigger trigger, Collider other, string action)
    {
        if (IsPlayerWithAgent(other))
        {
            TriggerAudit.Record(trigger, "barkTrigger", action, other, RemotePlayer.IsRemoteHobbit(other),
                $"count {trigger.m_Count}, barks {(trigger.m_BarksHandle != null ? "registered" : "not registered")}");
        }
    }

    /// <summary>The game's own test, before this mod's: a collider with a Player and a streaming agent.</summary>
    internal static bool IsPlayerWithAgent(Collider other)
    {
        GameCollider collider = other != null ? other.GetComponent<GameCollider>() : null;
        return collider != null && collider.Player != null && collider.StreamingAgent != null;
    }
}

/// <summary>
/// The player prefab carries a <c>BarkerProximityTrigger</c>: the barkers (NPCs) it touches become this game's
/// "player proximity barkers", the ones the location barks pick from. A remote hobbit is the same prefab, so the
/// NPCs near another player's hobbit would bark in this game as if this game's player stood there (and use up
/// barks this player never saw). A remote hobbit's trigger is skipped, entering and leaving alike, and so is a
/// remote hobbit's barker touching any such trigger.
/// </summary>
[HarmonyPatch]
public static class BarkerProximityTrigger_Patches
{
    [HarmonyPatch(typeof(BarkerProximityTrigger), "OnTriggerEnter")]
    [HarmonyPrefix]
    private static bool OnTriggerEnter_Prefix(BarkerProximityTrigger __instance, Collider other) => Allow(__instance, other, "enter");

    [HarmonyPatch(typeof(BarkerProximityTrigger), "OnTriggerExit")]
    [HarmonyPrefix]
    private static bool OnTriggerExit_Prefix(BarkerProximityTrigger __instance, Collider other) => Allow(__instance, other, "exit");

    private static bool Allow(BarkerProximityTrigger trigger, Collider other, string action)
    {
        GameCollider collider = other != null ? other.GetComponent<GameCollider>() : null;
        Barker barker = collider != null ? collider.Barker : null;
        if (barker == null)
        {
            return true;
        }

        // The trigger is a remote hobbit's, or the barker is (a remote hobbit's PlayerBarker has the local player's
        // speaker ID, which is all the bark manager checks)
        bool remote = trigger.GetComponentInParent<RemotePlayer>() != null || barker.GetComponentInParent<RemotePlayer>() != null;
        TriggerAudit.Add("proximityBarker", TriggerAudit.Owner(trigger), (remote ? "skipped " : "counted ") + action, TriggerAudit.Owner(barker));
        return !remote;
    }
}

/// <summary>Records every bark that starts on a barker (an NPC, or a player's hobbit), for <c>test_triggers</c>.</summary>
[HarmonyPatch]
public static class Barker_StartBark_Patches
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        return typeof(Barker).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Barker)) && !t.IsAbstract)
            .Select(t => AccessTools.DeclaredMethod(t, nameof(Barker.StartBark)))
            .Where(m => m != null)
            .Cast<MethodBase>();
    }

    private static void Postfix(Barker __instance)
    {
        TotS.PlayerManager.TryGetActivePlayer(out Player local);
        string distance = local != null ? $"{Vector3.Distance(local.transform.position, __instance.transform.position):0.0} m from this game's hobbit" : null;
        TriggerAudit.Add("barkStarted", __instance.GetType().Name, "bark", TriggerAudit.Owner(__instance), distance);
    }
}
