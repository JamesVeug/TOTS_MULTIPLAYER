using System.Collections.Generic;
using HarmonyLib;
using RealtimeService;
using TotS.Items;
using GameInventory = TotS.Inventory.Inventory;

namespace Multiplayer;

/// <summary>
/// The storage screen's trash in a shared world (G-15, <see cref="StorageMoveHandler"/>): only while
/// <see cref="StorageUIScreen_Patches"/> marks the call, and only for a household inventory. The host throws the items away
/// and announces it; a client asks the host and throws nothing away until the answer.
/// </summary>
[HarmonyPatch(typeof(GameInventory), nameof(GameInventory.Remove), new[] { typeof(IEnumerable<Item>), typeof(bool) })]
public static class Inventory_Patches
{
    [HarmonyPrefix]
    public static bool Prefix(GameInventory __instance, IEnumerable<Item> itemsToRemove, bool destroyItem, ref int __result,
        out StorageMoveHandler.OwnMoves __state)
    {
        __state = null;
        if (!StorageMoveHandler.InScreenTrash || !destroyItem || StorageMoveHandler.Granting || !WorldActionService.InSharedWorld || itemsToRemove == null)
        {
            return true;
        }

        if (StorageMoveHandler.BeforeScreenTrash(__instance, itemsToRemove, out __state))
        {
            return true;
        }

        __result = 0;
        return false;
    }

    [HarmonyPostfix]
    public static void Postfix(GameInventory __instance, StorageMoveHandler.OwnMoves __state)
    {
        if (__state != null)
        {
            StorageMoveHandler.AfterOwnTrash(__instance, __state);
        }
    }
}
