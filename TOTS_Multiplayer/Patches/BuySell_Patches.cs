using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TotS.BuySell;
using TotS.BuySell.UI;
using TotS.Events;
using TotS.Scripts.DateTime;
using TotS.Inventory;
using TotS.Items;
using UnityEngine;
using ShopStock = TotS.BuySell.ShopStockHandler.ShopStock;

namespace Multiplayer;

/// <summary>
/// The shops in a shared world (backlog A-04, BUG-63; <see cref="ShopBuyHandler"/>, <see cref="ShopRestockHandler"/>): the
/// stock is the host's, so the host decides every purchase and only the host restocks; the coins are each player's.
/// </summary>
[HarmonyPatch]
public static class BuySell_Patches
{
    // Inside the host's own ShopStockHandler.OnNewDay / debug restock (the shops are announced together at its end)
    [ThreadStatic] private static bool s_InBatch;

    /// <summary>The game's purchase (the buy page's confirm): the host's runs and is announced; a client's is asked of the host.</summary>
    [HarmonyPatch(typeof(BuyUIPanel), nameof(BuyUIPanel.CompletePurchase))]
    [HarmonyPrefix]
    public static bool BeforeCompletePurchase(BuyUIPanel __instance, int selectedAmount, IndexItem item, int itemValue, out ShopBuyHandler.OwnPurchase __state)
    {
        return ShopBuyHandler.BeforeGamePurchase(__instance, selectedAmount, item, itemValue, out __state);
    }

    [HarmonyPatch(typeof(BuyUIPanel), nameof(BuyUIPanel.CompletePurchase))]
    [HarmonyPostfix]
    public static void AfterCompletePurchase(ShopBuyHandler.OwnPurchase __state)
    {
        ShopBuyHandler.AfterOwnPurchase(__state);
    }

    /// <summary>The date changed: a client in a shared world skips the game's restock (the host's comes); the host announces.</summary>
    [HarmonyPatch(typeof(ShopStockHandler), nameof(ShopStockHandler.OnNewDay))]
    [HarmonyPrefix]
    public static bool BeforeNewDay(DateChangedEvent obj)
    {
        if (ShopRestockHandler.SkipHere($"date change to {obj.NewDateTime.Date.ToStringShort()}"))
        {
            return false;
        }

        s_InBatch = true;
        ShopRestockHandler.BeginBatch();
        return true;
    }

    [HarmonyPatch(typeof(ShopStockHandler), nameof(ShopStockHandler.OnNewDay))]
    [HarmonyFinalizer]
    public static void AfterNewDay()
    {
        if (s_InBatch)
        {
            s_InBatch = false;
            ShopRestockHandler.EndBatch("date change");
        }
    }

    /// <summary>The game's debug "restock every shop": as a date change.</summary>
    [HarmonyPatch(typeof(ShopStockHandler), nameof(ShopStockHandler.ResetAllShopStockDebug))]
    [HarmonyPrefix]
    public static bool BeforeDebugRestock()
    {
        if (ShopRestockHandler.SkipHere("debug restock"))
        {
            return false;
        }

        s_InBatch = true;
        ShopRestockHandler.BeginBatch();
        return true;
    }

    [HarmonyPatch(typeof(ShopStockHandler), nameof(ShopStockHandler.ResetAllShopStockDebug))]
    [HarmonyFinalizer]
    public static void AfterDebugRestock()
    {
        if (s_InBatch)
        {
            s_InBatch = false;
            ShopRestockHandler.EndBatch("debug restock");
        }
    }

    /// <summary>A shop rolls a new stock: on the host in a shared world, the old stock's unheld items go, and it is announced.</summary>
    [HarmonyPatch(typeof(ShopStock), nameof(ShopStock.RefreshStock))]
    [HarmonyPrefix]
    public static void BeforeRefreshStock(ShopStock __instance, out List<Item> __state)
    {
        __state = ShopRestockHandler.BeforeRefresh(__instance);
    }

    [HarmonyPatch(typeof(ShopStock), nameof(ShopStock.RefreshStock))]
    [HarmonyPostfix]
    public static void AfterRefreshStock(ShopStock __instance, List<Item> __state)
    {
        ShopRestockHandler.AfterRefresh(__instance, __state);
    }

    /// <summary>
    /// A restock's test of one stock entry: an entry offered only while not owned is stocked while any player of the world
    /// lacks it, not only this game's player (BUG-85, <see cref="ShopOwned"/>).
    /// </summary>
    [HarmonyPatch(typeof(ShopStock), nameof(ShopStock.CheckShopStockEntryValid))]
    [HarmonyPrefix]
    public static bool BeforeEntryValid(TotS.Data.ShopStockDatabase.ShopStockDatabaseEntry stockEntry, ref bool __result)
    {
        bool? valid = ShopOwned.EntryValid(stockEntry);
        if (valid == null)
        {
            return true;
        }

        __result = valid.Value;
        return false;
    }

    /// <summary>The shop screen's stock: in a multiplayer world, without the goods this game's player owns (BUG-85).</summary>
    [HarmonyPatch(typeof(ShopStockHandler), nameof(ShopStockHandler.GetShopStock))]
    [HarmonyPostfix]
    public static void AfterGetShopStock(ShopStockHandler __instance, string shopID, ref ItemIndex __result)
    {
        __result = ShopOwned.OwnPage(__instance, shopID, __result);
    }

    /// <summary>
    /// The game removes bought items from the stock (at once, or after the sold-out animation). One the stock no longer
    /// holds (taken out meanwhile by another player's purchase or the host's restock) would throw in the game's
    /// <c>ItemStore.Remove</c>: skipped.
    /// </summary>
    [HarmonyPatch(typeof(ShopStockHandler), nameof(ShopStockHandler.RemoveShopStock))]
    [HarmonyPrefix]
    public static bool BeforeRemoveShopStock(ShopStockHandler __instance, string shopID, Item item)
    {
        if (__instance.m_ShopStocks.Any(s => s?.ShopsDatabaseEntry != null && s.ShopsDatabaseEntry.ShopID == shopID && ShopSync.InStock(s, item)))
        {
            return true;
        }

        if (Configs.Debug_TraceLogging)
        {
            Debug.Log($"[Shop] {ShopSync.NameOf(item)} {(item != null ? item.ID.ToString() : "?")} is no longer in {shopID}'s stock; the game's removal skipped.");
        }

        return false;
    }
}
