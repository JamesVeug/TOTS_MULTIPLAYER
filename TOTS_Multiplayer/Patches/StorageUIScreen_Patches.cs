using System;
using HarmonyLib;
using TotS.UI;

namespace Multiplayer;

/// <summary>
/// The storage screen's trash (G-15, <see cref="StorageMoveHandler"/>): <c>ConfirmStorageTrash</c> throws items away from
/// the pantry, chicken trough or storage with <c>Inventory.Remove(items, destroyItem: true)</c>. This marks the call, so
/// <see cref="Inventory_Patches"/> knows that Remove is the screen's trash and not one of the game's many other removals.
/// </summary>
[HarmonyPatch(typeof(StorageUIScreen), nameof(StorageUIScreen.ConfirmStorageTrash))]
public static class StorageUIScreen_Patches
{
    [HarmonyPrefix]
    public static void Prefix()
    {
        StorageMoveHandler.InScreenTrash = true;
    }

    [HarmonyFinalizer]
    public static Exception Finalizer(Exception __exception)
    {
        StorageMoveHandler.InScreenTrash = false;
        return __exception;
    }
}
