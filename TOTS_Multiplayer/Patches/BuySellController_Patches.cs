using HarmonyLib;
using TotS.BuySell;

namespace Multiplayer;

/// <summary>
/// The shops and shop counters enabled on this game, kept as the game enables and disables them, for <see cref="NpcShops"/>:
/// it looks a shop up by its key for every villager packet that names one, and a <c>FindObjectsOfType</c> there, for a shop
/// whose scene is loaded on the driver's game but not here, cost about 52 ms once a second.
/// </summary>
[HarmonyPatch]
public static class BuySellController_Patches
{
    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuySellController), nameof(BuySellController.OnEnable))]
    private static void ShopEnabled(BuySellController __instance) => NpcShops.NoteShop(__instance, true);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuySellController), nameof(BuySellController.OnDisable))]
    private static void ShopDisabled(BuySellController __instance) => NpcShops.NoteShop(__instance, false);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuySellActivator), nameof(BuySellActivator.OnEnable))]
    private static void CounterEnabled(BuySellActivator __instance) => NpcShops.NoteCounter(__instance, true);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuySellActivator), nameof(BuySellActivator.OnDisable))]
    private static void CounterDisabled(BuySellActivator __instance) => NpcShops.NoteCounter(__instance, false);
}
