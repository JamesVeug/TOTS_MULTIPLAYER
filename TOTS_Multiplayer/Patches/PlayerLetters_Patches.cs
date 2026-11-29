using HarmonyLib;
using TotS;
using TotS.Mail;
using UnityEngine;
using WW;

namespace Multiplayer;

/// <summary>
/// Letters players write to each other (A-19, <see cref="PlayerLetters"/>, <see cref="LetterWritingPage"/>): the letter
/// desk's Write a letter button and its Back while the page is open; the letter screen and the mailbox list showing a
/// player's letter (the game shows a villager's name and portrait for its own); a letter's items claimed without the
/// game's quest link for rewards (its giver key is the letter's own, never a quest's).
/// </summary>
[HarmonyPatch]
public static class PlayerLetters_Patches
{
    // ------------------------------------------------------------------ the letter desk

    [HarmonyPatch(typeof(LetterDeskUIScreen), nameof(LetterDeskUIScreen.Init))]
    [HarmonyPostfix]
    private static void AfterDeskInit(LetterDeskUIScreen __instance)
    {
        LetterWritingPage.InstallOnDesk(__instance);
        LetterWritingPage.AfterButtonStates(__instance);
    }

    [HarmonyPatch(typeof(LetterDeskUIScreen), nameof(LetterDeskUIScreen.SetButtonStates))]
    [HarmonyPostfix]
    private static void AfterButtonStates(LetterDeskUIScreen __instance) => LetterWritingPage.AfterButtonStates(__instance);

    [HarmonyPatch(typeof(LetterDeskUIScreen), nameof(LetterDeskUIScreen.OnClose))]
    [HarmonyPrefix]
    private static bool BeforeDeskClose() => !LetterWritingPage.OnDeskBack();

    // ------------------------------------------------------------------ the letter screen

    private static string s_SenderKey;
    private static bool s_SenderKeyTaken;

    [HarmonyPatch(typeof(InspectingMailUI), nameof(InspectingMailUI.InitMailDisplay))]
    [HarmonyPostfix]
    private static void AfterInitMailDisplay(InspectingMailUI __instance, IMail mail)
    {
        MealAnswerPage.OnLetterShown(__instance, mail); // A-20: an invitation to the meal planned now asks for an answer
        LocalizedText sender = __instance.m_MailSenderText;
        if (sender == null || mail == null)
        {
            return;
        }

        if (!s_SenderKeyTaken)
        {
            s_SenderKeyTaken = true;
            s_SenderKey = sender.Key; // the prefab's, for letters with no villager's name
        }

        if (PlayerLetters.IsPlayerLetter(mail))
        {
            sender.Key = "[" + PlayerLetters.SenderVariable + "]";
            ArticyExtensions.VariableValue name = PlayerLetters.SenderOf(mail.MailParams);
            sender.SetVariable(PlayerLetters.SenderVariable, name?.Unresolved ?? "");
            return;
        }

        if (sender.Key == "[" + PlayerLetters.SenderVariable + "]" && Singleton<TotS.Character.NPCCharacter.NPCManager>.Instance.GetNPCID(mail.MailParams.m_MailSenderID) == null)
        {
            sender.Key = s_SenderKey; // the game's own letter with no villager's name after a player's: not that player's name
        }
    }

    [HarmonyPatch(typeof(MailListUIItem), nameof(MailListUIItem.UpdateSenderIcon))]
    [HarmonyPostfix]
    private static void AfterUpdateSenderIcon(MailListUIItem __instance)
    {
        UnityEngine.UI.Image icon = __instance.m_SenderIcon;
        if (icon == null)
        {
            return;
        }

        bool player = PlayerLetters.IsPlayerLetter(__instance.m_MailItem);
        if (player)
        {
            Sprite sprite = PlayerLetterIcon.Sprite;
            if (sprite != null)
            {
                icon.sprite = sprite;
            }

            icon.enabled = sprite != null;
        }
        else if (!icon.enabled)
        {
            icon.enabled = true; // a pooled row a player's letter used
        }
    }

    // ------------------------------------------------------------------ a letter's items

    [HarmonyPatch(typeof(RewardsManager), nameof(RewardsManager.ClearUnclaimedReward))]
    [HarmonyPrefix]
    private static bool BeforeClearUnclaimedReward(RewardsManager __instance, RewardsManager.UnclaimedReward unclaimedReward)
    {
        if (!PlayerLetters.IsLetterReward(unclaimedReward))
        {
            return true;
        }

        // A letter's reward borrows an entry's key: no quest waits for it (the game's quest link would match the entry)
        __instance.m_UnclaimedRewards?.Remove(unclaimedReward);
        PlayerLetters.NoteClaimed(unclaimedReward);
        return false;
    }
}

/// <summary>The sender's portrait in the mailbox list for a player's letter: the game's own sprite named in <see cref="Name"/>, if loaded.</summary>
internal static class PlayerLetterIcon
{
    /// <summary>The sprite's name (one of the game's loaded sprites): the icon of the game's hobbit portrait painting.</summary>
    public static string Name = "Painting_Large_Hobbit_Portrait01_AutoIcon";

    private static Sprite s_Sprite;
    private static string s_For;
    private static float s_LookedAt = -100f;

    public static Sprite Sprite
    {
        get
        {
            if (string.IsNullOrEmpty(Name))
            {
                return null;
            }

            if (s_For == Name && (s_Sprite != null || Time.realtimeSinceStartup - s_LookedAt < 5f))
            {
                return s_Sprite; // found, or looked for a moment ago (not loaded: the portrait is hidden)
            }

            s_For = Name;
            s_LookedAt = Time.realtimeSinceStartup;
            s_Sprite = null;
            foreach (Sprite sprite in Resources.FindObjectsOfTypeAll<Sprite>())
            {
                if (sprite != null && sprite.name == Name)
                {
                    s_Sprite = sprite;
                    break;
                }
            }

            return s_Sprite;
        }
    }
}
