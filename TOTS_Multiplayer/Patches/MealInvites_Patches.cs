using HarmonyLib;
using TotS.Mail;
using TotS.SharedMeals;

namespace Multiplayer;

/// <summary>
/// Inviting other players to a shared meal (A-20, <see cref="MealInvites"/>): the planner's confirmation page's Invite players
/// button and its Back while the players page is open, the players chosen handed to the desk's own queue, and the reminder as
/// the meal's day begins. The letter screen's answer panel is opened from <see cref="PlayerLetters_Patches"/>.
/// </summary>
[HarmonyPatch]
public static class MealInvites_Patches
{
    [HarmonyPatch(typeof(LetterDeskConfirmSharedMealUI), nameof(LetterDeskConfirmSharedMealUI.InitConfirmationUI))]
    [HarmonyPostfix]
    private static void AfterConfirmationInit(LetterDeskConfirmSharedMealUI __instance) => MealGuestsPage.InstallOnConfirm(__instance);

    [HarmonyPatch(typeof(LetterDeskSharedMealInviteUI), nameof(LetterDeskSharedMealInviteUI.OnClose))]
    [HarmonyPrefix]
    private static bool BeforePlannerBack() => !MealGuestsPage.OnBack();

    [HarmonyPatch(typeof(LetterDeskSharedMealInviteUI), "OnCancel")]
    [HarmonyPrefix]
    private static bool BeforePlannerCancel() => !MealGuestsPage.OnBack();

    [HarmonyPatch(typeof(LetterDeskSharedMealInviteUI), nameof(LetterDeskSharedMealInviteUI.ConfirmSharedMeal))]
    [HarmonyPrefix]
    private static void BeforeConfirmMeal() => MealInvites.BeginDeskConfirm();

    [HarmonyPatch(typeof(LetterDeskSharedMealInviteUI), nameof(LetterDeskSharedMealInviteUI.ConfirmSharedMeal))]
    [HarmonyFinalizer]
    private static void AfterConfirmMeal() => MealInvites.EndDeskConfirm();

    [HarmonyPatch(typeof(SharedMealManager), "ItsTheDayOfTheMealInitiateSharedMeal")]
    [HarmonyPostfix]
    private static void AfterMealDay(SharedMealManager __instance) => MealInvites.OnMealDay(__instance);
}
