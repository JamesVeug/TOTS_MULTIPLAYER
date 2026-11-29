using System;
using HarmonyLib;
using TotS;
using TotS.Character.NPCCharacter;
using TotS.Items;
using TotS.Scenarios;
using TotS.SharedMeals;
using TotS.UI;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;

namespace Multiplayer;

/// <summary>
/// Shared meals in a shared world (backlog A-08, <see cref="SharedMealSync"/>, <see cref="SharedMealHandler"/>): the invitation,
/// the bell, the guests' meal scenario, the table, Start Meal, the friendship and the end. Outside a shared world every patch
/// lets the game run as it is.
/// </summary>
[HarmonyPatch]
public static class SharedMeal_Patches
{
    // ------------------------------------------------------------------ the invitation

    [HarmonyPatch(typeof(SharedMealManager), nameof(SharedMealManager.QueueSharedMeal))]
    [HarmonyPrefix]
    public static bool BeforeQueue(SharedMealManager __instance, NPCConfig[] attendees, SharedMealLocationConfig location, TotS.DateTime.ShireDate date, Guid uuid,
        out string __state)
    {
        __state = null;
        try
        {
            return SharedMealHandler.BeforeQueue(__instance, attendees, location, date, uuid, out __state);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Queuing a meal: " + e);
            return true;
        }
    }

    [HarmonyPatch(typeof(SharedMealManager), nameof(SharedMealManager.QueueSharedMeal))]
    [HarmonyPostfix]
    public static void AfterQueue(SharedMealManager __instance, string __state)
    {
        try
        {
            SharedMealSync.NoteGuestsKnowledge(__instance); // BUG-88: a meal queued without the desk must still load from a save
            SharedMealHandler.AfterQueue(__instance, __state);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Telling a queued meal: " + e);
        }
    }

    /// <summary>The game's read queues the saved meal: that is nobody's invitation.</summary>
    [HarmonyPatch(typeof(SharedMealManager), nameof(SharedMealManager.ReadSaveGame))]
    [HarmonyPrefix]
    public static void BeforeRead()
    {
        SharedMealSync.Reading = true;
    }

    [HarmonyPatch(typeof(SharedMealManager), nameof(SharedMealManager.ReadSaveGame))]
    [HarmonyFinalizer]
    public static Exception AfterRead(Exception __exception)
    {
        SharedMealSync.Reading = false;
        return __exception;
    }

    // ------------------------------------------------------------------ the bell and the start prompt

    [HarmonyPatch(typeof(SharedMealLocation), nameof(SharedMealLocation.QuickInteractEnd))]
    [HarmonyPrefix]
    public static bool BeforeBell(SharedMealLocation __instance, Holdable.QuickUsingEndReason reason)
    {
        try
        {
            return reason != Holdable.QuickUsingEndReason.Used || SharedMealHandler.BeforeBell(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] The bell: " + e);
            return true;
        }
    }

    [HarmonyPatch(typeof(SharedMealLocation), nameof(SharedMealLocation.PromptConfirm))]
    [HarmonyPrefix]
    public static bool BeforeConfirm(SharedMealLocation __instance, GenericConfirmPromptUI confirmPromptUI)
    {
        try
        {
            return SharedMealHandler.BeforeConfirm(__instance, confirmPromptUI);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] The start prompt's confirm: " + e);
            return true;
        }
    }

    [HarmonyPatch(typeof(SharedMealLocation), nameof(SharedMealLocation.PromptConfirm))]
    [HarmonyPostfix]
    public static void AfterConfirm(SharedMealLocation __instance)
    {
        try
        {
            SharedMealHandler.AfterConfirm(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Telling the meal's start: " + e);
        }
    }

    [HarmonyPatch(typeof(SharedMealLocation), nameof(SharedMealLocation.SetLocationActive))]
    [HarmonyPostfix]
    public static void AfterLocationActive(SharedMealLocation __instance)
    {
        try
        {
            SharedMealSync.AfterLocationActive(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] A venue's bell: " + e);
        }
    }

    // ------------------------------------------------------------------ the guests

    [HarmonyPatch(typeof(NPCManager), nameof(NPCManager.TryRegisterScenario), typeof(NPCConfig), typeof(IScenario))]
    [HarmonyPostfix]
    public static void AfterRegisterScenario(NPCConfig npc, IScenario scenario, bool __result)
    {
        if (__result && npc != null && scenario is SharedMealController.SharedMealsScenario)
        {
            NpcSync.OnLocalMealScenario(npc.ID, registered: true);
        }
    }

    [HarmonyPatch(typeof(NPCManager), nameof(NPCManager.TryDeregisterScenario), typeof(NPCConfig), typeof(IScenario))]
    [HarmonyPostfix]
    public static void AfterDeregisterScenario(NPCConfig npc, IScenario scenario)
    {
        if (npc != null && scenario is SharedMealController.SharedMealsScenario)
        {
            NpcSync.OnLocalMealScenario(npc.ID, registered: false);
        }
    }

    // ------------------------------------------------------------------ the table and Start Meal

    [HarmonyPatch(typeof(SharedMealController), nameof(SharedMealController.OnMealsChanged))]
    [HarmonyPostfix]
    public static void AfterMealsChanged()
    {
        SharedMealSync.TableChanged();
    }

    /// <summary>Decorate mode's take during this game's meal: where each dish came from (G-14 keeps backpack dishes the player's).</summary>
    [HarmonyPatch(typeof(DecorationUtils), nameof(DecorationUtils.UnstashAndDecorate))]
    [HarmonyPostfix]
    public static void AfterUnstash(Item item, GameInventory inventory, bool __result)
    {
        try
        {
            SharedMealSync.AfterUnstash(item, inventory, __result);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Noting a dish's inventory: " + e);
        }
    }

    [HarmonyPatch(typeof(SharedMealController), nameof(SharedMealController.EnterCutsceneState))]
    [HarmonyPrefix]
    public static bool BeforeEat(SharedMealController __instance, out bool __state)
    {
        __state = true;
        try
        {
            __state = SharedMealHandler.BeforeEat(__instance);
            return __state;
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Start Meal: " + e);
            return true;
        }
    }

    [HarmonyPatch(typeof(SharedMealController), nameof(SharedMealController.EnterCutsceneState))]
    [HarmonyPostfix]
    public static void AfterEat(SharedMealController __instance, bool __state)
    {
        if (!__state)
        {
            return;
        }

        try
        {
            SharedMealHandler.AfterEat(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Telling Start Meal: " + e);
        }
    }

    // ------------------------------------------------------------------ friendship and the end

    [HarmonyPatch(typeof(SharedMealController), nameof(SharedMealController.AddXPToSharedMealGuestRelationship))]
    [HarmonyPostfix]
    public static void AfterXp(SharedMealController __instance, string id)
    {
        try
        {
            SharedMealSync.AfterXp(__instance, id);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Noting a guest's friendship: " + e);
        }
    }

    [HarmonyPatch(typeof(SharedMealController), nameof(SharedMealController.ReleaseNPCs))]
    [HarmonyPostfix]
    public static void AfterRelease(SharedMealController __instance)
    {
        try
        {
            SharedMealHandler.AfterRelease(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Telling the meal's end: " + e);
        }
    }

    [HarmonyPatch(typeof(SharedMealManager), nameof(SharedMealManager.ClearSharedMealState))]
    [HarmonyPrefix]
    public static void BeforeClear(SharedMealManager __instance, MealEndReason reason)
    {
        try
        {
            SharedMealHandler.BeforeClear(__instance, reason);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] A meal's end: " + e);
        }
    }

    // ------------------------------------------------------------------ the copies stay out of saves

    [HarmonyPatch(typeof(ItemManager), "TotS.SaveGame.ISaveGameSystem.WriteSaveGame")]
    [HarmonyPrefix]
    public static void BeforeWriteItems(ItemManager __instance)
    {
        try
        {
            SharedMealSync.BeforeWriteItems(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Keeping the table's copies out of the save: " + e);
        }
    }

    [HarmonyPatch(typeof(ItemManager), "TotS.SaveGame.ISaveGameSystem.WriteSaveGame")]
    [HarmonyFinalizer]
    public static Exception AfterWriteItems(ItemManager __instance, Exception __exception)
    {
        try
        {
            SharedMealSync.AfterWriteItems(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[SharedMeal] Putting the table's copies back after the save: " + e);
        }

        return __exception;
    }
}
