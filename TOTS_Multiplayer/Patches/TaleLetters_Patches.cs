using HarmonyLib;
using TotS.Mail;
using TotS.Quests;

namespace Multiplayer;

/// <summary>
/// The tales' letters in every player's letterbox (A-18a, <see cref="TaleLetters"/>): a story step's letter, sent with the
/// game's own code on the acting player's game (A-01; <c>Quest_Patches</c> keeps the sending there), is seen here and
/// shared; and at a date change every away player's queued letters are delivered into their record's mailbox.
/// </summary>
[HarmonyPatch]
public static class TaleLetters_Patches
{
    [HarmonyPatch(typeof(QuestBehaviourSendMail), "QuestActivated")]
    [HarmonyPrefix]
    private static void Activated_Prefix(QuestBehaviour sender, out TaleLetters.Before __state) => __state = TaleLetters.BeforeSend(sender);

    [HarmonyPatch(typeof(QuestBehaviourSendMail), "QuestActivated")]
    [HarmonyPostfix]
    private static void Activated_Postfix(TaleLetters.Before __state) => TaleLetters.AfterSend(__state);

    [HarmonyPatch(typeof(QuestBehaviourSendMail), "QuestUpdated")]
    [HarmonyPrefix]
    private static void Updated_Prefix(QuestBehaviour sender, out TaleLetters.Before __state) => __state = TaleLetters.BeforeSend(sender);

    [HarmonyPatch(typeof(QuestBehaviourSendMail), "QuestUpdated")]
    [HarmonyPostfix]
    private static void Updated_Postfix(TaleLetters.Before __state) => TaleLetters.AfterSend(__state);

    /// <summary>The game delivered its own player's mail for the new date: the away players' records get theirs.</summary>
    [HarmonyPatch(typeof(MailManager), "OnDateChanged")]
    [HarmonyPostfix]
    private static void OnDateChanged_Postfix(MailManager __instance) => TaleLetters.DeliverToAwayPlayers(__instance.m_LastDeliveryDate);
}
