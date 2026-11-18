using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RealtimeService;
using TotS;
using TotS.Customisation;
using UMA;
using UMA.CharacterSystem;
using UnityEngine;

namespace Multiplayer;

[HarmonyPatch]
public static class CharacterCustomisationManager_Patches
{
    /// <summary>
    /// The player closed a wardrobe, where they may have changed clothes, colours or personality (G-08): their look goes
    /// out to the others again (<see cref="PlayerLookService"/>). Discarded changes are put back before this runs, so what
    /// is sent is what the hobbit wears.
    /// </summary>
    [HarmonyPatch(typeof(CharacterCustomisationManager), nameof(CharacterCustomisationManager.CloseWardrobe))]
    [HarmonyPostfix]
    public static void CloseWardrobe_Postfix()
    {
        PlayerLookService.OnLocalLookChanged();
    }

    /// <summary>
    /// BUG-60. The wardrobe edits the slots of the game's <c>CharacterCustomisationRebuilder</c>, not the hobbit: opening
    /// it marks every slot changed (<c>GetCurrentOutfit</c> clears the previews), and the rebuild that follows puts each
    /// slot's recipe on the hobbit, or takes the slot off it when the slot holds none. The game fills the slots from what
    /// the hobbit wears once, at the end of <c>PlayerManager.UpdatePlayerFromSave</c>, and only if the hobbit exists then.
    /// With this mod it never does, on the host or on a joiner: this mod makes the hobbit after that read (seen
    /// 2026-11-19: the slots empty on both), so the first wardrobe visit stripped the hobbit to its underwear and took its
    /// hair (seen on a joiner). Cutscenes fill them on first use
    /// (<c>ApplyCurrentPlayerRecipes</c>); the wardrobe does not. This fills them from the hobbit before it opens.
    /// </summary>
    [HarmonyPatch(typeof(CharacterCustomisationManager), nameof(CharacterCustomisationManager.OpenWardrobe))]
    [HarmonyPrefix]
    public static void OpenWardrobe_Prefix(CharacterCustomisationManager __instance)
    {
        CharacterCustomisationRebuilder rebuilder = __instance.m_CharacterRebuilder;
        if (rebuilder != null && !rebuilder.m_RecipesInitialised)
        {
            Debug.Log("[CharacterCustomisationManager_Patches] The wardrobe's slots were never filled from the hobbit (this mod made it after the game's save read): filling them before it opens (BUG-60).");
            __instance.InitialiseSavedRecipes();
        }
    }

    /// <summary>
    /// This game's hobbit was just dressed in another look than the game's record gave it (a joiner's own, G-08): the
    /// wardrobe's slots, if the game filled them, hold the old look. They are emptied and marked unfilled, so the next use
    /// (the wardrobe, above; a cutscene) fills them from what the hobbit wears then.
    /// </summary>
    public static void ForgetWardrobeSlots(string why)
    {
        if (!Singleton<CharacterCustomisationManager>.TryGetInstance(out CharacterCustomisationManager customisation) || customisation.m_CharacterRebuilder == null)
        {
            return;
        }

        CharacterCustomisationRebuilder rebuilder = customisation.m_CharacterRebuilder;
        bool wasFilled = rebuilder.m_RecipesInitialised;
        foreach (CharacterCustomisationRebuilder.CustomisableSlot slot in rebuilder.m_CustomisableSlots)
        {
            slot.EquipItem(null);
            slot.ResolveRebuild(); // not a change to put on the hobbit: only forgotten
        }

        rebuilder.m_RecipesInitialised = false;
        Debug.Log($"[CharacterCustomisationManager_Patches] Wardrobe slots forgotten ({why}); they were {(wasFilled ? "filled from the old look" : "not filled yet")}. Filled from the hobbit at the next use (BUG-60).");
    }

    /// <summary>For the status: whether the wardrobe's slots are filled, and each slot against what the hobbit wears.</summary>
    internal static object SlotsReport()
    {
        if (!Singleton<CharacterCustomisationManager>.TryGetInstance(out CharacterCustomisationManager customisation) || customisation.m_CharacterRebuilder == null)
        {
            return null;
        }

        CharacterCustomisationRebuilder rebuilder = customisation.m_CharacterRebuilder;
        DynamicCharacterAvatar avatar = TotS.PlayerManager.TryGetActivePlayer(out TotS.Player hobbit) ? hobbit.PlayerHub.DynamicCharacterAvatar : null;
        Dictionary<string, UMATextRecipe> worn = avatar != null ? avatar.WardrobeRecipes : null;
        var slots = rebuilder.m_CustomisableSlots.Select(slot =>
        {
            string equipped = slot.EquippedRecipe != null ? slot.EquippedRecipe.name : null;
            string wearing = worn != null && worn.TryGetValue(slot.SlotName, out UMATextRecipe recipe) && recipe != null ? recipe.name : null;
            return new { slot = slot.SlotName, equipped, wearing, same = equipped == wearing };
        }).ToList();
        return new
        {
            filled = rebuilder.m_RecipesInitialised,
            // Slots whose recipe differs from what the hobbit wears: opening the wardrobe would change them on the hobbit
            differ = slots.Where(s => !s.same).Select(s => $"{s.slot}: slot {s.equipped ?? "empty"}, hobbit {s.wearing ?? "nothing"}").ToList(),
            slots = slots.Where(s => s.equipped != null || s.wearing != null).Select(s => $"{s.slot}={s.wearing ?? "-"}").ToList(),
        };
    }
}
