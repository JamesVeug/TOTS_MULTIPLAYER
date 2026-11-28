using HarmonyLib;
using TotS;
using TotS.Mail;

namespace UnofficialPatch.Patches;

/// <summary>
/// A letter with a reward gave its points twice: its village points, friendship, club XP and coins once when it was
/// opened and again when its items were claimed. The game gives them as the letter is read
/// (<see cref="MailManager.MailItem.Read"/>, through <see cref="RewardsManager.UnclaimedReward.AwardPoints"/>) but never
/// marks them given, and the claim (<see cref="RewardsManager.UnclaimedReward.AwardEverything()"/>) gives them unless
/// they are marked (<c>PointsAwarded</c>, the flag the game's dialogue rewards do set and its save keeps).
/// Here they are marked as the read gives them. A letter read before this mod was installed has the flag unset in the
/// save, so its claim marks them first: a reward letter is only ever made unread or queued, so one that has been read
/// has had its points.
/// </summary>
[HarmonyPatch]
public static class Mail_Patches
{
    private static bool s_LoggedOlderLetter;

    [HarmonyPatch(typeof(RewardsManager.UnclaimedReward), nameof(RewardsManager.UnclaimedReward.AwardPoints))]
    [HarmonyPostfix]
    private static void AwardPoints_Postfix(RewardsManager.UnclaimedReward __instance) => __instance.PointsAwarded = true;

    [HarmonyPatch(typeof(MailManager.MailItem), nameof(MailManager.MailItem.Claim))]
    [HarmonyPrefix]
    private static void Claim_Prefix(MailManager.MailItem __instance)
    {
        var reward = __instance.m_Reward;
        if (reward == null || reward.PointsAwarded)
        {
            return;
        }
        if (__instance.MailState is MailState.ActiveRead or MailState.Archived)
        {
            reward.PointsAwarded = true;
            if (!s_LoggedOlderLetter)
            {
                s_LoggedOlderLetter = true;
                Plugin.Log.LogInfo($"A letter read before this mod ({__instance.MailParams.m_MailID}): its points, given as it was read, are not given again at its claim");
            }
        }
    }
}
