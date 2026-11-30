using System.IO;
using HarmonyLib;
using TotS.Lorebook;
using TotS.SaveGame;
using GameInventory = TotS.Inventory.Inventory;

namespace Multiplayer;

/// <summary>
/// Saving in a room (G-20, <see cref="HostSaves"/>): a client never writes a world save, and the host's saves carry the
/// items in other players' hands. Out of a room every patch here leaves the game alone.
/// </summary>
[HarmonyPatch]
public static class HostSaves_Patches
{
    /// <summary>Every save the game writes to a file starts here: the menu's, every autosave, the harness's <c>/saves/save</c>.</summary>
    [HarmonyPatch(typeof(SaveGameManager), nameof(SaveGameManager.SaveGame))]
    [HarmonyPrefix]
    public static bool BeforeSaveGame(string displayName, SaveGameManager.SaveType saveType, ref SaveGameManager.ISaveFile __result)
    {
        if (HostSaves.RefuseSave(displayName, saveType) || HostSaves.HoldDuringJoinSnapshot(displayName, saveType))
        {
            __result = null;
            return false;
        }

        return true;
    }

    [HarmonyPatch(typeof(SaveGameManager), nameof(SaveGameManager.SaveGame))]
    [HarmonyPostfix]
    public static void AfterSaveGame(SaveGameManager.ISaveFile __result, SaveGameManager.SaveType saveType)
    {
        HostSaves.AfterSaveGame(__result, saveType);
    }

    [HarmonyPatch(typeof(SaveGameManager), nameof(SaveGameManager.CanManualSave))]
    [HarmonyPostfix]
    public static void AfterCanManualSave(ref bool __result)
    {
        __result = HostSaves.CanManualSave(__result);
    }

    /// <summary>
    /// The host's save writes items in other players' hands into the inventory they came from (BUG-62); while this game shows
    /// another player's home, a store writes the game's own home's items (A-18b).
    /// </summary>
    [HarmonyPatch(typeof(GameInventory), nameof(GameInventory.WriteSaveGame))]
    [HarmonyPrefix]
    public static bool BeforeInventoryWrite(GameInventory __instance, BinaryWriter writer)
    {
        return !(HomeLayer.WriteBaseStore(__instance, writer) || HostSaves.WriteInventory(__instance, writer));
    }

    /// <summary>The Lorebook's Save option: on a client its warning says that the host saves.</summary>
    [HarmonyPatch(typeof(LorebookOptionsButton), "OnEnable")]
    [HarmonyPostfix]
    public static void AfterOptionsButtonEnabled(LorebookOptionsButton __instance)
    {
        if (__instance.m_OptionType == OptionType.Save)
        {
            HostSaves.SetSaveWarning(__instance.m_SaveWarning);
        }
    }
}
