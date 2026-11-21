using System.Linq;
using System.Reflection;
using HarmonyLib;
using TotS;
using TotS.Cooking;
using TotS.Items;
using GameInventory = TotS.Inventory.Inventory;

namespace Multiplayer;

/// <summary>
/// Cooking in a shared world (backlog A-06, <see cref="CookingHandler"/>): the kitchen is one cook's at a time and the
/// pantry is the host's, so the host decides both; the meal and the cook's own backpack are the cook's game's.
/// </summary>
[HarmonyPatch]
public static class Cooking_Patches
{
    /// <summary>Cooking started on this game: the host holds the kitchen and tells everyone.</summary>
    [HarmonyPatch(typeof(CookingManager), nameof(CookingManager.StartCooking))]
    [HarmonyPostfix]
    public static void AfterStartCooking(CookingController controller)
    {
        CookingHandler.AfterStartCooking(controller);
    }

    /// <summary>Cooking ended (Close on the recipe screen): the kitchen is free again.</summary>
    [HarmonyPatch(typeof(CookingManager), nameof(CookingManager.EndCooking))]
    [HarmonyPrefix]
    public static void BeforeEndCooking(CookingManager __instance, out CookingController __state)
    {
        __state = __instance.m_CurrentCookingController;
    }

    [HarmonyPatch(typeof(CookingManager), nameof(CookingManager.EndCooking))]
    [HarmonyPostfix]
    public static void AfterEndCooking(CookingController __state)
    {
        CookingHandler.AfterEndCooking(__state);
    }

    /// <summary>A kitchen appears (its scene loaded): its Use prompt shows whether another player cooks there.</summary>
    [HarmonyPatch(typeof(CookingController), "OnEnable")]
    [HarmonyPostfix]
    public static void AfterControllerEnabled(CookingController __instance)
    {
        if (CookingSync.Shared)
        {
            CookingSync.RefreshPrompt(__instance);
        }
    }

    // ------------------------------------------------------------------ the ingredient screen

    [HarmonyPatch(typeof(IngredientSelectUIScreen), nameof(IngredientSelectUIScreen.Init))]
    [HarmonyPostfix]
    public static void AfterIngredientScreenInit(IngredientSelectUIScreen __instance)
    {
        CookingSync.IngredientScreen = __instance;
    }

    /// <summary>The confirmation: pantry ingredients are the host's to give (a client asks; the host's own is announced).</summary>
    [HarmonyPatch(typeof(IngredientSelectUIScreen), nameof(IngredientSelectUIScreen.ConfirmEndIngredientSelect))]
    [HarmonyPrefix]
    public static bool BeforeConfirmIngredients(IngredientSelectUIScreen __instance, out CookingHandler.OwnTake __state)
    {
        return CookingHandler.BeforeConfirmIngredients(__instance, out __state);
    }

    [HarmonyPatch(typeof(IngredientSelectUIScreen), nameof(IngredientSelectUIScreen.ConfirmEndIngredientSelect))]
    [HarmonyPostfix]
    public static void AfterConfirmIngredients(IngredientSelectUIScreen __instance, CookingHandler.OwnTake __state)
    {
        CookingHandler.AfterConfirmIngredients(__instance, __state);
    }

    /// <summary>While the host's answer to the confirmation is out, undo and cancel wait.</summary>
    [HarmonyPatch(typeof(IngredientSelectUIScreen), nameof(IngredientSelectUIScreen.OnUndoIngredient))]
    [HarmonyPrefix]
    public static bool BeforeUndo() => !CookingHandler.BlockScreenInput();

    [HarmonyPatch(typeof(IngredientSelectUIScreen), nameof(IngredientSelectUIScreen.OnCancelRecipe))]
    [HarmonyPrefix]
    public static bool BeforeCancelRecipe() => !CookingHandler.BlockScreenInput() || CookingHandler.Granting;

    /// <summary>A slot's item goes back into its inventory, unless another player took it meanwhile.</summary>
    [HarmonyPatch(typeof(IngredientSelectUIItem), nameof(IngredientSelectUIItem.ClearSlot))]
    [HarmonyPrefix]
    public static void BeforeClearSlot(IngredientSelectUIItem __instance)
    {
        CookingHandler.BeforePutBack(__instance.m_SelectedIngredient);
    }

    [HarmonyPatch(typeof(IngredientSelectUIItem), nameof(IngredientSelectUIItem.ClearSlot))]
    [HarmonyFinalizer]
    public static void AfterClearSlot()
    {
        CookingSync.DontPutBack = null;
    }

    /// <summary>A slot's item swapped for another goes back into its inventory, unless another player took it meanwhile.</summary>
    [HarmonyPatch(typeof(IngredientSelectUIItem), nameof(IngredientSelectUIItem.ConfirmIngredient))]
    [HarmonyPrefix]
    public static void BeforeConfirmIngredient(IngredientSelectUIItem __instance)
    {
        CookingHandler.BeforePutBack(__instance.m_SelectedIngredient);
    }

    [HarmonyPatch(typeof(IngredientSelectUIItem), nameof(IngredientSelectUIItem.ConfirmIngredient))]
    [HarmonyFinalizer]
    public static void AfterConfirmIngredient(IngredientSelectUIItem __instance)
    {
        CookingSync.DontPutBack = null;

        // The item just picked came out of an inventory: whatever another player did to it before is over
        if (__instance.m_SelectedIngredient != null)
        {
            CookingSync.ForgetTaken(new[] { (ulong)__instance.m_SelectedIngredient.ID });
        }
    }

    /// <summary>The game's put-back of a slot's item that another player took: skipped.</summary>
    [HarmonyPatch(typeof(GameInventory), nameof(GameInventory.Add), new[] { typeof(Item), typeof(bool) })]
    [HarmonyPrefix]
    public static bool BeforeInventoryAdd(Item item, ref bool __result)
    {
        if (CookingSync.DontPutBack == null || item != CookingSync.DontPutBack)
        {
            return true;
        }

        __result = false;
        return false;
    }

    // ------------------------------------------------------------------ seasonings

    [HarmonyPatch(typeof(PrepAndCookSeasoningUIGrid), nameof(PrepAndCookSeasoningUIGrid.ConfirmSeasoning))]
    [HarmonyPrefix]
    public static bool BeforeSeasoning(PrepAndCookSeasoningUIGrid __instance, Item seasoning, out CookingHandler.OwnTake __state)
    {
        return CookingHandler.BeforeSeasoning(__instance, seasoning, out __state);
    }

    [HarmonyPatch(typeof(PrepAndCookSeasoningUIGrid), nameof(PrepAndCookSeasoningUIGrid.ConfirmSeasoning))]
    [HarmonyPostfix]
    public static void AfterSeasoning(CookingHandler.OwnTake __state)
    {
        CookingHandler.AfterSeasoning(__state);
    }

    // ------------------------------------------------------------------ the meal

    [HarmonyPatch(typeof(CookingManager), nameof(CookingManager.AddResultToInventory))]
    [HarmonyPrefix]
    public static bool BeforeStoreMeal(CookingManager __instance, GameInventory targetInventory, out CookingHandler.OwnStore __state)
    {
        return CookingHandler.BeforeStoreMeal(__instance, targetInventory, out __state);
    }

    [HarmonyPatch(typeof(CookingManager), nameof(CookingManager.AddResultToInventory))]
    [HarmonyPostfix]
    public static void AfterStoreMeal(CookingHandler.OwnStore __state)
    {
        CookingHandler.AfterStoreMeal(__state);
    }
}

/// <summary>
/// The kitchen's Use (<c>CookingController</c>'s explicit <c>Interactable.IVerbQuickInteract.QuickInteractEnd</c>, Used):
/// refused while another player cooks there; a client asks the host first (A-06).
/// </summary>
[HarmonyPatch]
public static class CookingControllerUse_Patch
{
    public static MethodBase TargetMethod() =>
        AccessTools.GetDeclaredMethods(typeof(CookingController)).First(m => m.Name.EndsWith("QuickInteractEnd"));

    [HarmonyPrefix]
    public static bool Prefix(CookingController __instance, Interactable __0, Holdable.QuickUsingEndReason __1, Interactable.QuickInteractingArgs __2)
    {
        return __1 != Holdable.QuickUsingEndReason.Used || CookingHandler.BeforeUse(__instance, __0, __2);
    }
}

/// <summary>
/// The animator parameters the game's cooking sets on the local hobbit (A-06, <see cref="AnimatorParameterLog"/>), sent
/// in G-07's animation block so a remote hobbit shows the cook's poses.
/// </summary>
[HarmonyPatch]
public static class CookingAnimation_Patches
{
    [HarmonyPatch(typeof(CharacterAnimator), nameof(CharacterAnimator.SetInteger))]
    [HarmonyPostfix]
    public static void AfterSetInteger(CharacterAnimator __instance, int intHashID, int intInput)
    {
        AnimatorParameterLog.Record(__instance, AnimatorParameterLog.Kind.Int, intHashID, intInput);
    }

    [HarmonyPatch(typeof(CharacterAnimator), nameof(CharacterAnimator.SetBool))]
    [HarmonyPostfix]
    public static void AfterSetBool(CharacterAnimator __instance, int boolHashID, bool boolInput)
    {
        AnimatorParameterLog.Record(__instance, AnimatorParameterLog.Kind.Bool, boolHashID, boolInput ? 1 : 0);
    }

    [HarmonyPatch(typeof(CharacterAnimator), nameof(CharacterAnimator.SetTrigger))]
    [HarmonyPostfix]
    public static void AfterSetTrigger(CharacterAnimator __instance, int triggerHashID)
    {
        AnimatorParameterLog.Record(__instance, AnimatorParameterLog.Kind.Trigger, triggerHashID, 0);
    }
}
