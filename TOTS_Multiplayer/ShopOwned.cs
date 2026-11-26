using System;
using System.Collections.Generic;
using System.Linq;
using RealtimeService;
using TotS.BuySell;
using TotS.Data;
using TotS.Inventory;
using TotS.Items;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;
using ShopStock = TotS.BuySell.ShopStockHandler.ShopStock;
using StockEntry = TotS.Data.ShopStockDatabase.ShopStockDatabaseEntry;

namespace Multiplayer;

/// <summary>
/// Goods a shop offers only while not owned (BUG-85): the tailor's garments, 85 of the game's 497 shop stock entries. At a
/// restock the game stocks such an entry only while the restocking game's player owns no item of its type in the type's
/// own inventories (<c>ShopStock.CheckIfOwnedCondition</c>). A multiplayer world's stock is the host's (A-04) while each
/// player's wardrobe is their own (G-14), so the game's check alone would stock nothing the host owns, for anyone. Instead:
/// <list type="bullet">
/// <item>the host stocks such an entry while any player of the world lacks it: the host itself, or a player with a record
/// in its world (in the room or away), by the record's mirror of their inventories (an item in a household inventory is
/// everyone's);</item>
/// <item>every game's buy page hides a stocked item its own player owns (the game's own check, on that game), as the game
/// never offers one.</item>
/// </list>
/// A world with no other player's record and no other player in the room is left to the game.
/// </summary>
public static class ShopOwned
{
    // ---- counts for the status
    public static int StockedForOthers { get; private set; }
    public static int HiddenOnPage { get; private set; }
    public static string LastStockedFor { get; private set; } = "";
    public static string LastHidden { get; private set; } = "";

    /// <summary>The records of the world's other players whose inventories the host mirrors (G-14).</summary>
    private static IEnumerable<NetworkPlayerData> OtherRecords()
    {
        NetworkPlayerSaveDataManager records = NetworkPlayerSaveDataManager.Instance;
        return records == null
            ? Enumerable.Empty<NetworkPlayerData>()
            : records.AllPlayerData.Where(r => r != null && r.HasInventory && !NetworkPlayerSaveDataManager.IsLocalUser(r.UserID));
    }

    /// <summary>The world has other players: in the room now, or with a record in it.</summary>
    public static bool MultiplayerWorld => WorldActionService.InSharedWorld || OtherRecords().Any();

    /// <summary>
    /// Prefix of the game's <c>ShopStock.CheckShopStockEntryValid</c> (a restock's test of one entry): null to let the game's
    /// own test run; else the result, for an only-if-not-owned entry this game's player owns while another player of the
    /// world lacks it (the game's other tests as the game makes them, in its order).
    /// </summary>
    public static bool? EntryValid(StockEntry entry)
    {
        ShopStockEntryData data = entry?.ShopStockEntryData;
        if (data == null || !data.ConditionOnlyIfNotOwned || entry.ItemType == null || ShopStock.CheckIfOwnedCondition(entry))
        {
            return null; // not such an entry, or this game's player lacks it: the game's own test
        }

        string lacking = PlayerLacking(entry);
        if (lacking == null)
        {
            return null; // every player owns it: not stocked, as the game decides
        }

        bool valid = ShopStock.CheckRelationshipRange(entry.OwnerID, data) && ShopStock.RollSeasonalChance(data) && ShopStock.CheckEntryIsUnlocked(data);
        if (valid)
        {
            StockedForOthers++;
            LastStockedFor = $"{NameOf(entry.ItemType)} ({entry.OwnerID}): this player owns it, {lacking} does not";
            if (Configs.Debug_TraceLogging)
            {
                Debug.Log($"[Shop] Stocked {LastStockedFor}.");
            }
        }

        return valid;
    }

    /// <summary>
    /// Another player of the world who owns no item of the entry's type, by their record's mirror (G-14), or null. An item in
    /// one of this game's household inventories the type may go into is everyone's.
    /// </summary>
    private static string PlayerLacking(StockEntry entry)
    {
        string[] valid = entry.ItemType.GetAspect<StorageAspect>()?.ValidInventories;
        if (valid == null || valid.Length == 0 || !GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager == null)
        {
            return null;
        }

        foreach (string name in valid.Where(n => !PlayerInventory.IsPersonal(n)))
        {
            GameInventory household = manager.GetInventory(name);
            if (household != null && household.Items.Any(i => i != null && i.ItemType == entry.ItemType))
            {
                return null;
            }
        }

        foreach (NetworkPlayerData record in OtherRecords())
        {
            bool owns = valid.Where(PlayerInventory.IsPersonal).Any(name =>
                record.Inventory.Ids.TryGetValue(name, out List<ulong> ids) &&
                ids.Any(id => ShopSync.FindItem(id)?.ItemType == entry.ItemType));
            if (!owns)
            {
                return "player " + record.UserID;
            }
        }

        return null;
    }

    /// <summary>
    /// Postfix of the game's <c>ShopStockHandler.GetShopStock</c> (the shop screen's stock): in a multiplayer world, the same
    /// stock with the items this game's player owns left out, when the shop has only-if-not-owned goods.
    /// </summary>
    public static ItemIndex OwnPage(ShopStockHandler handler, string shopId, ItemIndex index)
    {
        if (index == null || handler == null || !MultiplayerWorld)
        {
            return index;
        }

        ShopStock stock = handler.m_ShopStocks.FirstOrDefault(s => s?.ShopsDatabaseEntry != null && s.ShopsDatabaseEntry.ShopID == shopId);
        if (stock == null)
        {
            return index;
        }

        List<StockEntry> entries = handler.GetShopStockEntries(stock.ShopsDatabaseEntry.ShopOwnerID);
        if (!entries.Any(e => e.ShopStockEntryData != null && e.ShopStockEntryData.ConditionOnlyIfNotOwned))
        {
            return index;
        }

        Dictionary<ItemType, List<StockEntry>> byType = entries.Where(e => e.ItemType != null).GroupBy(e => e.ItemType).ToDictionary(g => g.Key, g => g.ToList());
        return new ItemIndex(stock.ShopInventory, ItemIndex.Collate.SingleStackPerVariation, item => Shown(item, byType), null, shopId);
    }

    /// <summary>A stocked item is shown unless every entry of its type in the shop is offered only while not owned and this game's player owns one.</summary>
    private static bool Shown(Item item, Dictionary<ItemType, List<StockEntry>> byType)
    {
        if (item?.ItemType == null || !byType.TryGetValue(item.ItemType, out List<StockEntry> entries))
        {
            return true;
        }

        if (entries.Any(ShopStock.CheckIfOwnedCondition))
        {
            return true;
        }

        HiddenOnPage++;
        LastHidden = NameOf(item.ItemType);
        return false;
    }

    /// <summary>Whether this game's shop page leaves the stocked item out (for the control tools; counts nothing).</summary>
    public static bool HiddenHere(ShopStock stock, Item item)
    {
        ShopStockHandler handler = ShopSync.Handler;
        if (handler == null || stock?.ShopsDatabaseEntry == null || item?.ItemType == null || !MultiplayerWorld)
        {
            return false;
        }

        List<StockEntry> entries = handler.GetShopStockEntries(stock.ShopsDatabaseEntry.ShopOwnerID).Where(e => e.ItemType == item.ItemType).ToList();
        return entries.Count > 0 && !entries.Any(ShopStock.CheckIfOwnedCondition);
    }

    private static string NameOf(ItemType type)
    {
        try
        {
            string name = type.DisplayName();
            return string.IsNullOrEmpty(name) ? type.name : name;
        }
        catch (Exception)
        {
            return type.name;
        }
    }
}
