using HarmonyLib;
using TotS.UI;
using GameInventory = TotS.Inventory.Inventory;

namespace Multiplayer;

/// <summary>
/// The household's quest items (A-01, <see cref="QuestItems"/>): every change of the game's Quest inventory is told; a
/// hand-in screen's picks are held until the gift is confirmed or the screen closes.
/// </summary>
[HarmonyPatch]
public static class QuestItems_Patches
{
    /// <summary>An inventory's change event (once per batch of changes): the Quest inventory's is told.</summary>
    [HarmonyPatch(typeof(GameInventory), nameof(GameInventory.DoChanged))]
    [HarmonyPostfix]
    public static void Inventory_DoChanged_Postfix(GameInventory __instance) => QuestItems.OnChanged(__instance);

    /// <summary>A hand-in (or trade) screen opens: what it picks out of the Quest inventory may be put back yet.</summary>
    [HarmonyPatch(typeof(CostSelectionUI), nameof(CostSelectionUI.InitialiseCostSelection))]
    [HarmonyPrefix]
    public static void CostSelectionUI_InitialiseCostSelection_Prefix(CostSelectionUI __instance) => QuestItems.BeginHandIn(__instance);

    /// <summary>The gift is confirmed: the picked quest items are handed over, before the dialogue goes on.</summary>
    [HarmonyPatch(typeof(GiftUIScreen), nameof(GiftUIScreen.ConfirmGift))]
    [HarmonyPrefix]
    public static void GiftUIScreen_ConfirmGift_Prefix(GiftUIScreen __instance) => QuestItems.EndHandIn(__instance.m_CostSelectionUI, "a hand-in confirmed");

    /// <summary>The screen closes (a cancel put the picks back already).</summary>
    [HarmonyPatch(typeof(CostSelectionUI), "OnDisable")]
    [HarmonyPostfix]
    public static void CostSelectionUI_OnDisable_Postfix(CostSelectionUI __instance) => QuestItems.EndHandIn(__instance, "the hand-in screen closed");
}
