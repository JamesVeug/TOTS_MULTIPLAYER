using System;
using HarmonyLib;
using TotS.Items;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Item IDs per player (G-09, <see cref="ItemIdRanges"/>). After the game reads a world's items it has set its counter to
/// the highest ID in the save plus one, whoever's range that is in; this points it back into this game's own range.
/// The counter itself (<c>ItemManager.NextItemId</c>) is not patched: it is small enough for the runtime to inline.
/// </summary>
[HarmonyPatch]
public static class ItemManager_Patches
{
    [HarmonyPatch(typeof(ItemManager), "TotS.SaveGame.ISaveGameSystem.ReadSaveGame")]
    [HarmonyPostfix]
    public static void AfterReadSaveGame(ItemManager __instance)
    {
        Rebase(__instance, "read the world's items");
    }

    [HarmonyPatch(typeof(ItemManager), "TotS.SaveGame.ISaveGameSystem.ReadEmptySaveGame")]
    [HarmonyPostfix]
    public static void AfterReadEmptySaveGame(ItemManager __instance)
    {
        Rebase(__instance, "a world with no saved items (a new game)");
    }

    /// <summary>
    /// G-14: an item a client sold, ate or used up goes from its inventory; the host is told, so it destroys its copy of the
    /// item too (<see cref="RealtimeService.PlayerInventoryService.OnItemDestroyed"/>; a cheap set lookup).
    /// </summary>
    [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.DestroyItem))]
    [HarmonyPrefix]
    public static void BeforeDestroyItem(Item item)
    {
        if (item != null)
        {
            RealtimeService.PlayerInventoryService.OnItemDestroyed(item.ID);
        }
    }

    private static void Rebase(ItemManager items, string what)
    {
        // The game calls this from inside an empty catch: log here, or a failure would vanish
        try
        {
            ItemIdRanges.OnWorldRead(items, what);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Debug.LogError("[ItemIdRanges] Could not move the item counter into this game's range. New items may get IDs another player's game also makes.");
        }
    }
}
