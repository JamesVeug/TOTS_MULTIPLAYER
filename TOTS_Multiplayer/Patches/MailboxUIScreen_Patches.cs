using HarmonyLib;
using TotS.Mail;

namespace Multiplayer;

/// <summary>
/// A-18's spike (<see cref="MailboxPeopleTab"/>): the letterbox screen's third tab, People. RB from the archive shows it, LB
/// goes back; while it shows, the screen's mail inputs (archive, trash) do nothing.
/// </summary>
[HarmonyPatch(typeof(MailboxUIScreen))]
public static class MailboxUIScreen_Patches
{
    [HarmonyPatch(nameof(MailboxUIScreen.Init))]
    [HarmonyPostfix]
    public static void AfterInit(MailboxUIScreen __instance)
    {
        MailboxPeopleTab.Install(__instance);
    }

    [HarmonyPatch(nameof(MailboxUIScreen.OnCycleCategoryRight))]
    [HarmonyPrefix]
    public static bool BeforeCycleRight(MailboxUIScreen __instance)
    {
        if (MailboxPeopleTab.Showing)
        {
            return false;
        }

        if (MailboxPeopleTab.Enabled && __instance.m_CurrentDisplayState == MailboxUIScreen.DisplayState.ArchivedMail)
        {
            MailboxPeopleTab.Show(__instance);
            return false;
        }

        return true;
    }

    [HarmonyPatch(nameof(MailboxUIScreen.OnCycleCategoryLeft))]
    [HarmonyPrefix]
    public static bool BeforeCycleLeft(MailboxUIScreen __instance)
    {
        if (MailboxPeopleTab.Showing)
        {
            MailboxPeopleTab.Hide(__instance);
            return false;
        }

        return true;
    }

    [HarmonyPatch(nameof(MailboxUIScreen.OnArchive))]
    [HarmonyPrefix]
    public static bool BeforeArchive() => !MailboxPeopleTab.Showing;
}
