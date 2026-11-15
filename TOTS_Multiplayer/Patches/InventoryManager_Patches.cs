using System;
using HarmonyLib;
using TOTS_ModdingTools;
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
        Debug.Log("InventoryManager OnEnable. Adding NetworkPlayerSaveDataManager");
        NetworkPlayerSaveDataManager playerSaveDataManager = Plugin.Instance.gameObject.AddComponent<NetworkPlayerSaveDataManager>();
        ModdedSaveManager.AddCustomSaveSystem(playerSaveDataManager);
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