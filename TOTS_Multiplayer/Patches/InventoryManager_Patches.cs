using System;
using HarmonyLib;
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