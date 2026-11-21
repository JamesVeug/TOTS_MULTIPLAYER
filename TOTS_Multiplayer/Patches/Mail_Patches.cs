using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TotS;
using TotS.Data;
using TotS.Items;
using TotS.Mail;

namespace Multiplayer;

/// <summary>
/// Mail (backlog A-05, <see cref="PlayerMail"/>): each game's <c>MailManager</c> is its own player's mailbox, kept by the
/// game's own code; a client sends its mail to the host with its inventory message whenever the game reports a change.
/// </summary>
[HarmonyPatch]
public static class Mail_Patches
{
    /// <summary>The game runs this after every change to the mail (queued, delivered, read, claimed, archived, trashed, loaded).</summary>
    [HarmonyPatch(typeof(MailManager), nameof(MailManager.DoMailChanged))]
    [HarmonyPostfix]
    private static void DoMailChanged_Postfix() => PlayerMail.NoteChanged();

    /// <summary>
    /// The game's mail has read the save (at the world's read, or when it registers later and reads its block then): on a
    /// client its own mail goes in place of the host's once the rewards have read too.
    /// </summary>
    [HarmonyPatch(typeof(MailManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void MailManager_PostRead_Postfix()
    {
        PlayerMail.MailRead = true;
        NetworkPlayerSaveDataManager.Instance?.OnMailSystemRead("mail");
    }

    /// <summary>The game's unclaimed rewards have read the save (a client's own mailed rewards go in with its mail).</summary>
    [HarmonyPatch(typeof(RewardsManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void RewardsManager_PostRead_Postfix()
    {
        PlayerMail.RewardsRead = true;
        NetworkPlayerSaveDataManager.Instance?.OnMailSystemRead("rewards");
    }
}

/// <summary>
/// A reward giving its items (A-05; a letter's attachment, a giver's reward, a quest's): the items it puts into a household
/// inventory are the household's, the host's (<see cref="StorageMoveHandler.BeforeReward"/>). Every way the game gives a
/// reward's items goes through one of these (<c>AwardItems(bool)</c> runs the reward's items and loot tables,
/// <c>AwardVariations</c> a mailed reward's rolled items, <c>AwardItems(List)</c> chosen items).
/// </summary>
[HarmonyPatch]
public static class RewardAward_Patches
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(RewardsDatabase.RewardsLevel), nameof(RewardsDatabase.RewardsLevel.AwardItems), new[] { typeof(bool) });
        yield return AccessTools.Method(typeof(RewardsDatabase.RewardsLevel), nameof(RewardsDatabase.RewardsLevel.AwardItems), new[] { typeof(List<Item>), typeof(bool) });
        yield return AccessTools.Method(typeof(RewardsDatabase.RewardsLevel), nameof(RewardsDatabase.RewardsLevel.AwardVariations),
            new[] { typeof(Dictionary<Variation, int>), typeof(bool) });
    }

    private static void Prefix(out StorageMoveHandler.RewardSnapshot __state) => __state = StorageMoveHandler.BeforeReward();

    private static void Finalizer(StorageMoveHandler.RewardSnapshot __state) => StorageMoveHandler.AfterReward(__state);
}
