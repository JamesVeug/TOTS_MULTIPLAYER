using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TotS;
using TotS.Barks;
using TotS.Quests;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The rest of A-01's story steps (<see cref="QuestSync"/>, <see cref="QuestCounters"/>): a step's counter is the household's,
/// a story bark heard to the end on a client is completed for that player, and a step the clock does acts as the player who
/// started it.
/// </summary>
[HarmonyPatch]
public static class QuestSteps_Patches
{
    // ---- a story step's counter (StaticStreamingIntCounter: AddCount(), AddCount(int), SetCount(int))

    [HarmonyPatch]
    private static class Counters
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(StaticStreamingIntCounter), nameof(StaticStreamingIntCounter.AddCount), new System.Type[0]);
            yield return AccessTools.Method(typeof(StaticStreamingIntCounter), nameof(StaticStreamingIntCounter.AddCount), new[] { typeof(int) });
            yield return AccessTools.Method(typeof(StaticStreamingIntCounter), nameof(StaticStreamingIntCounter.SetCount), new[] { typeof(int) });
        }

        private static bool Prefix(StaticStreamingIntCounter __instance, ref int __result, out int __state)
        {
            if (QuestCounters.Before(__instance, out __state))
            {
                return true;
            }

            __result = __state; // another player's action: this game's count stays the host's
            return false;
        }

        private static void Postfix(StaticStreamingIntCounter __instance, int __state, MethodBase __originalMethod) =>
            QuestCounters.After(__instance, __state, __originalMethod.Name == nameof(StaticStreamingIntCounter.SetCount));
    }

    // ---- a story bark heard to the end (QuestBarkManager.QuestBarks.BarksExpired: completeQuestWhenBarksFinish)

    [HarmonyPatch]
    private static class BarksExpired
    {
        private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.Inner(typeof(QuestBarkManager), "QuestBarks"), "BarksExpired");

        private static void Prefix() => QuestSync.BeginBarksHeard();

        private static void Finalizer() => QuestSync.EndBarksHeard();
    }

    // ---- a step the clock does (a day's wait; a shared meal's day)

    [HarmonyPatch]
    private static class DayWait
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(QuestWaitNextDay), "OnDateChanged");
            yield return AccessTools.Method(typeof(QuestWaitNextDay), "CheckDateOnPersistentDataLoaded");
        }

        private static void Prefix(QuestWaitNextDay __instance, out int __state) => __state = QuestSync.BeginTimeDriven(__instance.m_QuestBehaviour?.Quest);

        private static void Finalizer(int __state) => QuestSync.EndTimeDriven(__state);
    }

    [HarmonyPatch(typeof(QuestBehaviourWaitForSharedMealDay), "OnDateChanged")]
    [HarmonyPrefix]
    private static void SharedMealDay_Prefix(QuestBehaviourWaitForSharedMealDay __instance, out int __state) =>
        __state = QuestSync.BeginTimeDriven(__instance.m_QuestBehaviour?.Quest);

    [HarmonyPatch(typeof(QuestBehaviourWaitForSharedMealDay), "OnDateChanged")]
    [HarmonyFinalizer]
    private static void SharedMealDay_Finalizer(int __state) => QuestSync.EndTimeDriven(__state);

    // ---- the cookbook and fish journal (ItemReferenceDataLookup): each player's, read with the progress blocks

    [HarmonyPatch(typeof(ItemReferenceDataLookup), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void Journal_PostRead_Postfix() => Progress_Patches.Read(PlayerProgress.JournalKey);
}
