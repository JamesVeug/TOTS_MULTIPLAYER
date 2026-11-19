using System;
using System.Collections.Generic;
using HarmonyLib;
using RealtimeService;
using TotS.Items;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

[HarmonyPatch]
public static class InventoryManager_Patches
{
    // [HarmonyPatch(typeof(TotS.Inventory.InventoryManager), nameof(TotS.Inventory.InventoryManager.Awake))]
    // [HarmonyPostfix]
    // public static void InventoryManager_Awake_Prefix(TotS.Inventory.InventoryManager __instance)
    // {
    //     NetworkPlayerSaveDataManager.Instance.OnInventoriesInitialized();
    // }
    
    /// <summary>
    /// A new game's coins: the world's InventoryManager as the scene has it, before any save is read into it (a new game
    /// keeps it, plus what the forced initial inventories add). A player new to a world starts with this (G-14).
    /// </summary>
    public static int NewGameCurrency { get; private set; }

    [HarmonyPatch(typeof(TotS.Inventory.InventoryManager), nameof(TotS.Inventory.InventoryManager.OnEnable))]
    [HarmonyPrefix]
    public static void InventoryManager_OnEnable_Prefix(TotS.Inventory.InventoryManager __instance)
    {
        if (!__instance.HasLoadedSaveGame)
        {
            NewGameCurrency = __instance.m_PlayerCurrency;
        }
    }

    [HarmonyPatch(typeof(TotS.Inventory.InventoryManager), nameof(TotS.Inventory.InventoryManager.OnEnable))]
    [HarmonyPostfix]
    public static void InventoryManager_OnEnable_Postfix()
    {
        // InventoryManager belongs to the world: a new one is enabled on every world load,
        // and it has just registered itself with the SaveGameManager.
        Debug.Log("InventoryManager OnEnable. Registering NetworkPlayerSaveDataManager");
        NetworkPlayerSaveDataManager.Register();
    }

    [HarmonyPatch(typeof(TotS.Inventory.InventoryManager), nameof(TotS.Inventory.InventoryManager.OnDisable))]
    [HarmonyPostfix]
    public static void InventoryManager_OnDisable_Postfix()
    {
        // The world is going away. Step out of the SaveGameManager like the game's own world systems do,
        // so the next load does not read this system before the new world's managers exist.
        NetworkPlayerSaveDataManager.Unregister();
    }
    
    /// <summary>
    /// The household's inventories in a shared world (G-15, <see cref="StorageMoveHandler"/>). <c>Transfer</c> is what the
    /// storage screen runs to move items between the backpack and the pantry, chicken trough or storage. A move that touches
    /// a household inventory runs on the host (which decides the household) and is announced; a client asks the host and
    /// moves nothing until the answer, which runs this method again for it (<see cref="StorageMoveHandler.Granting"/>).
    /// </summary>
    [HarmonyPatch(typeof(TotS.Inventory.InventoryManager), nameof(TotS.Inventory.InventoryManager.Transfer))]
    [HarmonyPrefix]
    public static bool Transfer_Prefix(TotS.Inventory.InventoryManager __instance, ref IEnumerable<Item> items, TotS.Inventory.Inventory toInventory,
        out StorageMoveHandler.OwnMoves __state)
    {
        __state = null;
        if (StorageMoveHandler.Granting || !WorldActionService.InSharedWorld || items == null || toInventory == null)
        {
            return true;
        }

        return StorageMoveHandler.BeforeTransfer(__instance, ref items, toInventory, out __state);
    }

    [HarmonyPatch(typeof(TotS.Inventory.InventoryManager), nameof(TotS.Inventory.InventoryManager.Transfer))]
    [HarmonyPostfix]
    public static void Transfer_Postfix(StorageMoveHandler.OwnMoves __state)
    {
        if (__state != null)
        {
            StorageMoveHandler.AfterOwnTransfer(__state);
        }
    }

    [HarmonyPatch(typeof(TotS.Inventory.InventoryManager), "TotS.SaveGame.ISaveGameSystem.ReadEmptySaveGame", new Type[]{typeof(SaveGameContext)})]
    [HarmonyPrefix]
    public static bool InventoryManager_Prefix(SaveGameContext context)
    {
        // if (__instance.GetComponent<RemotePlayer>())
        // {
        //     Debug.Log("PlayerPrefix blocked");
        //     return false;
        // }
        //
        // Debug.Log("PlayerPrefix continuing");
        return true;
    }
}