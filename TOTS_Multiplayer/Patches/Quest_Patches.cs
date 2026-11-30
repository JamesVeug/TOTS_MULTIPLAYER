using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Articy.Tots;
using Articy.Unity;
using Articy.Unity.Interfaces;
using HarmonyLib;
using TotS.Quests;
using TotS.Speech;
using UnityEngine;
using WW;

namespace Multiplayer;

/// <summary>
/// Quests and the story (backlog A-01, <see cref="QuestSync"/>): the host records its quests' changes and the story's globals;
/// a client asks the host instead of moving a quest itself; what a quest does "to the player" is done on the acting player's
/// game only.
/// </summary>
[HarmonyPatch]
public static class Quest_Patches
{
    // ---- the host records every quest change (the game's own state changes, wherever they come from)

    [HarmonyPatch(typeof(QuestManager.Quest), nameof(QuestManager.Quest.StartInternal))]
    [HarmonyPrefix]
    private static void StartInternal_Prefix(QuestManager.Quest __instance, out QuestState __state)
    {
        __state = __instance.State;
        if (__state == QuestState.Idle)
        {
            QuestSync.BeforeStart(__instance);
        }
    }

    [HarmonyPatch(typeof(QuestManager.Quest), nameof(QuestManager.Quest.StartInternal))]
    [HarmonyPostfix]
    private static void StartInternal_Postfix(QuestManager.Quest __instance, QuestState __state) => QuestSync.OnQuestChanged(__instance, __state);

    [HarmonyPatch(typeof(QuestManager.Quest), nameof(QuestManager.Quest.CompleteInternal))]
    [HarmonyPrefix]
    private static void CompleteInternal_Prefix(QuestManager.Quest __instance, out (QuestState State, int Pins) __state)
    {
        __state = (__instance.State, __instance.CompletePins?.Count ?? -1);
    }

    [HarmonyPatch(typeof(QuestManager.Quest), nameof(QuestManager.Quest.CompleteInternal))]
    [HarmonyPostfix]
    private static void CompleteInternal_Postfix(QuestManager.Quest __instance, (QuestState State, int Pins) __state)
    {
        // A quest already complete that takes more output pins (the game's accumulating pins) is told again with them all
        if (__state.State != QuestState.Complete || (__instance.CompletePins?.Count ?? -1) != __state.Pins)
        {
            QuestSync.OnQuestChanged(__instance, __state.State == QuestState.Complete ? QuestState.Active : __state.State);
        }
    }

    [HarmonyPatch(typeof(QuestManager.Quest), nameof(QuestManager.Quest.CancelInternal))]
    [HarmonyPrefix]
    private static void CancelInternal_Prefix(QuestManager.Quest __instance, out QuestState __state) => __state = __instance.State;

    [HarmonyPatch(typeof(QuestManager.Quest), nameof(QuestManager.Quest.CancelInternal))]
    [HarmonyPostfix]
    private static void CancelInternal_Postfix(QuestManager.Quest __instance, QuestState __state) => QuestSync.OnQuestChanged(__instance, __state);

    [HarmonyPatch(typeof(QuestManager.Quest), nameof(QuestManager.Quest.ResetInternal))]
    [HarmonyPrefix]
    private static void ResetInternal_Prefix(QuestManager.Quest __instance, out QuestState __state) => __state = __instance.State;

    [HarmonyPatch(typeof(QuestManager.Quest), nameof(QuestManager.Quest.ResetInternal))]
    [HarmonyPostfix]
    private static void ResetInternal_Postfix(QuestManager.Quest __instance, QuestState __state) => QuestSync.OnQuestChanged(__instance, __state);

    // ---- a client asks the host instead (every way the game moves a quest from outside its own flow ends in one of these)

    [HarmonyPatch(typeof(QuestManager), nameof(QuestManager.StartQuest), typeof(QuestManager.Quest))]
    [HarmonyPrefix]
    private static bool StartQuest_Prefix(QuestManager.Quest quest) => QuestSync.AllowLocal(QuestSync.Op.Start, quest, null);

    /// <summary>After the dialogue's ending transition, if it has one (that plays on the talker's game).</summary>
    [HarmonyPatch(typeof(QuestManager), nameof(QuestManager.CompleteQuestInternal))]
    [HarmonyPrefix]
    private static bool CompleteQuestInternal_Prefix(QuestManager.Quest quest, List<IOutputPin> outputPins) =>
        QuestSync.AllowLocal(QuestSync.Op.Complete, quest, outputPins) && StoryCutscenes.AllowComplete(quest, outputPins);

    // ---- the story's quest cutscenes, watched together (StoryCutscenes)

    [HarmonyPatch(typeof(QuestCutscene), nameof(QuestCutscene.DoActivated))]
    [HarmonyPrefix]
    private static bool QuestCutsceneDoActivated_Prefix(QuestCutscene __instance, QuestBehaviour sender) => StoryCutscenes.OnActivated(__instance, sender);

    [HarmonyPatch(typeof(QuestCutscene), nameof(QuestCutscene.TeleportPlayer))]
    [HarmonyPrefix]
    private static bool QuestCutsceneTeleportPlayer_Prefix(QuestCutscene __instance, ref Cysharp.Threading.Tasks.UniTask __result)
    {
        Cysharp.Threading.Tasks.UniTask? beside = StoryCutscenes.WarpBeside(__instance);
        if (beside == null)
        {
            return true;
        }

        __result = beside.Value;
        return false;
    }

    [HarmonyPatch(typeof(QuestManager), nameof(QuestManager.ResetQuest), typeof(QuestManager.Quest))]
    [HarmonyPrefix]
    private static bool ResetQuest_Prefix(QuestManager.Quest quest) => QuestSync.AllowLocal(QuestSync.Op.Reset, quest, null);

    [HarmonyPatch(typeof(QuestManager), nameof(QuestManager.CancelQuest), typeof(QuestManager.Quest))]
    [HarmonyPrefix]
    private static bool CancelQuest_Prefix(QuestManager.Quest quest) => QuestSync.AllowLocal(QuestSync.Op.Cancel, quest, null);

    // ---- the game's own read of the story (a load, a join's snapshot): its own, nothing asked or told

    [HarmonyPatch(typeof(QuestManager), "TotS.SaveGame.ISaveGameSystem.ReadSaveGame")]
    [HarmonyPrefix]
    private static void ReadSaveGame_Prefix() => QuestSync.EnterLoading();

    [HarmonyPatch(typeof(QuestManager), "TotS.SaveGame.ISaveGameSystem.ReadSaveGame")]
    [HarmonyFinalizer]
    private static void ReadSaveGame_Finalizer() => QuestSync.LeaveLoading();

    [HarmonyPatch(typeof(QuestManager), "TotS.SaveGame.ISaveGameSystem.ReadEmptySaveGame")]
    [HarmonyPrefix]
    private static void ReadEmptySaveGame_Prefix() => QuestSync.EnterLoading();

    [HarmonyPatch(typeof(QuestManager), "TotS.SaveGame.ISaveGameSystem.ReadEmptySaveGame")]
    [HarmonyFinalizer]
    private static void ReadEmptySaveGame_Finalizer() => QuestSync.LeaveLoading();

    [HarmonyPatch(typeof(QuestManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPrefix]
    private static void PostReadSaveGame_Prefix() => QuestSync.EnterLoading();

    [HarmonyPatch(typeof(QuestManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyFinalizer]
    private static void PostReadSaveGame_Finalizer() => QuestSync.LeaveLoading();

    [HarmonyPatch(typeof(QuestManager), nameof(QuestManager.OnEnable))]
    [HarmonyPrefix]
    private static void OnEnable_Prefix() => QuestSync.EnterLoading();

    [HarmonyPatch(typeof(QuestManager), nameof(QuestManager.OnEnable))]
    [HarmonyFinalizer]
    private static void OnEnable_Finalizer() => QuestSync.LeaveLoading();

    // ---- the story's globals (the game's own notification of every set outside a dialogue's forecast)

    [HarmonyPatch(typeof(ArticyNotificationManager), nameof(ArticyNotificationManager.NotifyPropertyChanged))]
    [HarmonyPrefix]
    private static void NotifyPropertyChanged_Prefix(ArticyNotificationManager __instance, string aVariable, object aValue)
    {
        try
        {
            BaseGlobalVariables storage = __instance.mStorage;
            if (storage == null || storage.IsInShadowState || !ReferenceEquals(storage, ArticyDatabase.DefaultGlobalVariables))
            {
                return;
            }

            QuestSync.OnGlobalChanged(aVariable, aValue);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Quests] Telling the global {aVariable} failed: {e.Message}");
        }
    }

    // ---- a story script's reward on the host for another player's step: that player's game gives it

    [HarmonyPatch(typeof(ArticyScriptManager), nameof(ArticyScriptManager.InternalAwardReward))]
    [HarmonyPrefix]
    private static bool InternalAwardReward_Prefix(string rewardKey, string relationshipTargetKey, string targetTechnicalName, bool showPrompt) =>
        !QuestSync.PassOnReward(QuestSync.RewardCall.Award, rewardKey, relationshipTargetKey, targetTechnicalName, showPrompt, false);

    [HarmonyPatch(typeof(ArticyScriptManager), nameof(ArticyScriptManager.InternalAwardPointsReward))]
    [HarmonyPrefix]
    private static bool InternalAwardPointsReward_Prefix(string rewardKey, string relationshipTargetKey, bool showPrompt, bool showMassPrompt) =>
        !QuestSync.PassOnReward(QuestSync.RewardCall.AwardPoints, rewardKey, relationshipTargetKey, null, showPrompt, showMassPrompt);

    [HarmonyPatch(typeof(ArticyScriptManager), nameof(ArticyScriptManager.MailReward))]
    [HarmonyPrefix]
    private static bool MailReward_Prefix(ArticyScriptManager __instance, string rewardKey, string relationshipTargetTechnicalName) =>
        __instance.IsCalledInForecast || !QuestSync.PassOnReward(QuestSync.RewardCall.Mail, rewardKey, null, relationshipTargetTechnicalName, false, false);

    // ---- what a quest does to "the player": the acting player's game only

    /// <summary>
    /// A forced dialogue (it starts by itself) and a reward placeholder (it gives the reward, or starts its dialogue) are the
    /// acting player's; a dialogue offered at a villager (prompt, or on interaction) is offered on every game.
    /// </summary>
    [HarmonyPatch(typeof(QuestDialogueManager), nameof(QuestDialogueManager.QuestActivated))]
    [HarmonyPrefix]
    private static bool QuestDialogueManagerActivated_Prefix(QuestDialogueManager __instance, IQuest quest, ArticyObject articyObject, bool startSilently)
    {
        bool playerOnly = articyObject is Dialogue
            ? !(articyObject is IObjectWithFeatureForcedDialogueOnInteraction) && !(articyObject is IObjectWithFeatureQuestDialoguePrompt) &&
              articyObject is IObjectWithFeatureQuestDialogueForced
            : articyObject is IObjectWithFeatureQuestRewardPlaceholder;
        if (!playerOnly || QuestSync.ActsHere(quest))
        {
            return true;
        }

        string what = $"{articyObject?.TechnicalName}: {(articyObject is Dialogue ? "forced dialogue" : "reward")}";
        QuestSync.Note($"{what} left to the player who did the step.");
        QuestSync.NoteLeftPart(__instance, quest, articyObject, startSilently, what); // BUG-93: the host takes it over if they leave
        return false;
    }

    // The quest components that act on the local player as their quest starts (each one's handler of its QuestBehaviour's Activated)
    private static readonly (Type Type, string Method)[] PlayerOnly =
    {
        (typeof(QuestTeleportPlayer), "QuestActivated"),
        (typeof(QuestAnimatePlayer), "QuestActivated"),
        (typeof(QuestTakeQuestCostsItemsOnActivate), "QuestActivated"),
        (typeof(QuestTriggerCutscene), "QuestActivated"),
        (typeof(QuestTimeline), "DoActivated"),
        (typeof(QuestTriggerCharacterCustomisation), "QuestActivated"),
        (typeof(QuestCheckPlayerWithinArea), "QuestActivated"),
        (typeof(TotS.Scripts.Articy.Quests.QuestBehaviours.QuestShowPlayerCharacter), "QuestActivated"),
        (typeof(QuestPrepareReward), "QuestActivated"),
        (typeof(QuestBehaviourSendMail), "QuestActivated"),
        (typeof(QuestBehaviourSendSharedMealInvite), "QuestActivated"),
        (typeof(QuestImmediateSharedMeal), "QuestActivated"),
    };

    [HarmonyPatch]
    private static class PlayerOnlyActivations
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach ((Type type, string method) in PlayerOnly)
            {
                MethodInfo info = AccessTools.Method(type, method, new[] { typeof(QuestBehaviour) });
                if (info == null || info.IsAbstract)
                {
                    Debug.LogWarning($"[Quests] No {type.Name}.{method}(QuestBehaviour) to keep to the acting player.");
                    continue;
                }

                yield return info;
            }

            // The quest cameras: a generic base (QuestActivateVirtualCamera<T>), patched through each closed type the game uses
            HashSet<MethodInfo> cameras = new HashSet<MethodInfo>();
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(QuestManager).Assembly))
            {
                Type baseType = type.BaseType;
                if (baseType != null && baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(QuestActivateVirtualCamera<>) &&
                    AccessTools.Method(baseType, "ActivateVirtualCamera", new[] { typeof(QuestBehaviour) }) is MethodInfo camera && cameras.Add(camera))
                {
                    yield return camera;
                }
            }
        }

        private static bool Prefix(object __instance, QuestBehaviour sender)
        {
            if (sender == null || QuestSync.ActsHere(sender.Quest))
            {
                return true;
            }

            QuestSync.Note($"{__instance.GetType().Name} of {sender.ArticyObject?.TechnicalName}: left to the player who did the step.");
            return false;
        }
    }

    /// <summary>
    /// A quest's letter is also sent from the step's update (<c>QuestBehaviourSendMail.QuestUpdated</c>: a letter not sent yet
    /// while the step is active), so a game that left the activation to another player would send it to its own player
    /// there: the acting player's game only, as its activation (not logged: the update can come often).
    /// </summary>
    [HarmonyPatch(typeof(QuestBehaviourSendMail), "QuestUpdated")]
    [HarmonyPrefix]
    private static bool SendMailUpdated_Prefix(QuestBehaviour sender) => sender == null || QuestSync.ActsHere(sender.Quest);
}
