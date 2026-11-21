using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS.Inventory;
using TotS.Items;
using TotS.Streaming;
using Object = UnityEngine.Object;
using GameInventoryManager = TotS.Inventory.InventoryManager;
using SaveGameManagerFile = TotS.SaveGame.SaveGameManager.SaveFileSystemWin32.SaveFileWin32;

namespace Multiplayer;

/// <summary>Item IDs per player (G-09): which range this game makes IDs in, and a check that no ID is used twice.</summary>
internal static partial class ControlTools
{
    private const int MaxListed = 20;

    private static void RegisterItems(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "item_ids",
            "Item IDs per player (G-09). Every game makes item IDs in a range of its own: ID = slot × 2^32 + number; the host and an " +
            "offline game use slot 0, the host gives each joiner a slot at its join. Shows this game's slot, range and next ID, the slot " +
            "table, and a check of the loaded world: the items in ItemManager by slot, and every place that holds an item (each inventory, " +
            "each player record's inventories, items in the loaded world scenes), listing any ID held in two places or held but not in " +
            "ItemManager. type: also list the items of one type with their IDs and places. save: also check a save file's ItemManager block " +
            "(every ID once). Read only.",
            (Func<string, string>)ItemIds,
            "{\"type\": \"object\", \"properties\": {" +
            "\"type\": {\"type\": \"string\", \"description\": \"List the items of this type, by its name (e.g. Carrot) or asset name.\"}, " +
            "\"newest\": {\"type\": \"integer\", \"description\": \"List the newest items of each slot (highest numbers first), this many per slot (1-50).\"}, " +
            "\"save\": {\"type\": \"string\", \"description\": \"Also check this save file (its name in list_saves, without .tots); empty = the " +
            "save Continue would load (the newest).\"}}}",
            readOnly: true);
    }

    /// <summary>This game's item ID range, for multiplayer_status.</summary>
    private static object ItemIdReport()
    {
        int slot = ItemIdRanges.LocalSlot;
        ulong? next = ItemManager.TryGetInstance(out ItemManager items) && items != null ? (ulong?)items.m_NextItemId : null;
        ItemIdService service = ItemIdService.Local;
        return new
        {
            slot,
            rangeStart = ItemIdRanges.Start(slot),
            rangeEnd = ItemIdRanges.Last(slot),
            nextId = next,
            nextInRange = next.HasValue ? ItemIdRanges.SlotOf(next.Value) == slot : (bool?)null,
            assignedByHost = ItemIdRanges.AssignedSlot >= 0 ? ItemIdRanges.AssignedSlot : (int?)null,
            lastSet = ItemIdRanges.LastRebase,
            // The host: every player given a slot while it hosts this room; a joiner: the table from its join snapshot
            slots = service == null
                ? null
                : service.Slots.OrderBy(p => p.Value).Select(p => new
                {
                    userId = p.Key,
                    name = service.NameOf(p.Key),
                    slot = p.Value,
                    rangeStart = ItemIdRanges.Start(p.Value),
                }).ToList(),
        };
    }

    private static string ItemIds(string argsJson)
    {
        JObject args = Args(argsJson);
        string type = Str(args, "type");
        int newest = Int(args, "newest") ?? 0;
        if (newest < 0 || newest > 50)
        {
            throw new ArgumentException("newest must be 1-50");
        }

        bool checkSave = args["save"] != null && args["save"].Type != JTokenType.Null;
        string save = checkSave ? Str(args, "save") ?? "" : null;

        object world = null;
        object ofType = null;
        object newestItems = null;
        if (ItemManager.TryGetInstance(out ItemManager items) && items != null && items.m_ItemInstances != null)
        {
            Dictionary<ulong, List<string>> places = ItemPlaces();
            HashSet<ulong> known = new HashSet<ulong>(items.m_ItemInstances.Keys.Select(k => (ulong)k));
            List<KeyValuePair<ulong, List<string>>> shared = places.Where(p => p.Value.Count > 1).OrderBy(p => p.Key).ToList();
            List<ulong> missing = places.Keys.Where(id => !known.Contains(id)).OrderBy(id => id).ToList();
            world = new
            {
                items = known.Count,
                bySlot = BySlotReport(known),
                // Every place that holds an item: inventories, player records' inventories, loaded scenes
                placed = places.Count,
                notPlaced = known.Count(id => !places.ContainsKey(id)),
                sharedCount = shared.Count,
                shared = shared.Take(MaxListed).Select(p => new { id = p.Key, slot = ItemIdRanges.SlotOf(p.Key), places = p.Value }).ToList(),
                missingCount = missing.Count,
                missing = missing.Take(MaxListed).Select(id => new { id, places = places[id] }).ToList(),
                ok = shared.Count == 0 && missing.Count == 0,
            };

            if (!string.IsNullOrWhiteSpace(type))
            {
                ofType = ItemsOfType(items, type, places);
            }

            if (newest > 0)
            {
                newestItems = items.m_ItemInstances.Values.Where(i => i != null)
                    .GroupBy(i => ItemIdRanges.SlotOf(i.ID))
                    .OrderBy(g => g.Key)
                    .SelectMany(g => g.OrderByDescending(i => (ulong)i.ID).Take(newest))
                    .Select(i => DescribeItem(i, places))
                    .ToList();
            }
        }
        else if (!string.IsNullOrWhiteSpace(type))
        {
            throw new InvalidOperationException("no world is loaded, so there are no items to list");
        }

        return Json(new
        {
            itemIds = ItemIdReport(),
            world,
            ofType,
            newest = newestItems,
            save =checkSave ? SaveItemCheck(save) : null,
        });
    }

    private static object BySlotReport(IEnumerable<ulong> ids)
    {
        return ItemIdRanges.BySlot(ids).Select(s => new
        {
            slot = s.Slot,
            count = s.Count,
            lowest = ItemIdRanges.Start(s.Slot) + s.Lowest,
            highest = ItemIdRanges.Start(s.Slot) + s.Highest,
        }).ToList();
    }

    /// <summary>Every item ID held somewhere, with where: this game's inventories, each player record's, the loaded scenes.</summary>
    private static Dictionary<ulong, List<string>> ItemPlaces()
    {
        Dictionary<ulong, List<string>> places = new Dictionary<ulong, List<string>>();
        void Add(ulong id, string place)
        {
            if (!places.TryGetValue(id, out List<string> list))
            {
                places[id] = list = new List<string>();
            }

            list.Add(place);
        }

        if (GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) && inventories != null)
        {
            foreach (Inventory inventory in inventories.m_Inventories.Values.Where(i => i != null))
            {
                foreach (Item item in inventory.Items.Where(i => i != null))
                {
                    Add(item.ID, inventory.ID);
                }
            }
        }

        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        if (players != null)
        {
            // A record's inventory (G-14): on the host, each client's mirror; a record's own player keeps it in the game's inventories,
            // so a client's copy of its own record (from the join snapshot) is not a second place
            foreach (NetworkPlayerData data in players.AllPlayerData.Where(d => d != null && d.HasInventory && !NetworkPlayerSaveDataManager.IsLocalUser(d.UserID)))
            {
                foreach (KeyValuePair<string, List<ulong>> inventory in data.Inventory.Ids)
                {
                    foreach (ulong id in inventory.Value)
                    {
                        Add(id, $"record {data.UserID} {inventory.Key}");
                    }
                }
            }
        }

        // A shop's stock (A-04): the stock items are the host's, and every game's copy of its stock
        foreach (TotS.BuySell.ShopStockHandler.ShopStock stock in ShopSync.Stocks)
        {
            foreach (Item item in stock.ShopInventory.Where(i => i != null))
            {
                Add(item.ID, "shop " + stock.ShopsDatabaseEntry.ShopID);
            }
        }

        foreach (DynamicStreamedItem streamed in Object.FindObjectsOfType<DynamicStreamedItem>())
        {
            if (streamed != null && streamed.IsAttachedToItem)
            {
                Add(streamed.ItemInstanceId, "world " + streamed.gameObject.scene.name);
            }
        }

        return places;
    }

    private static object ItemsOfType(ItemManager items, string name, Dictionary<ulong, List<string>> places)
    {
        List<Item> all = items.m_ItemInstances.Values.Where(i => i?.ItemType != null).Cast<Item>().ToList();
        List<Item> matches = all.Where(i => string.Equals(TypeName(i.ItemType), name, StringComparison.OrdinalIgnoreCase) ||
                                            string.Equals(i.ItemType.name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            matches = all.Where(i => (TypeName(i.ItemType) ?? "").IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     i.ItemType.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        return matches.OrderBy(i => (ulong)i.ID).Take(200).Select(i => DescribeItem(i, places)).ToList();
    }

    private static object DescribeItem(Item item, Dictionary<ulong, List<string>> places)
    {
        return new
        {
            id = (ulong)item.ID,
            slot = ItemIdRanges.SlotOf(item.ID),
            number = ItemIdRanges.NumberOf(item.ID),
            name = item.ItemType != null ? TypeName(item.ItemType) : null,
            type = item.ItemType != null ? item.ItemType.name : null,
            places = places.TryGetValue(item.ID, out List<string> where) ? where : null,
        };
    }

    private static string TypeName(ItemType type)
    {
        try
        {
            // A key with no translation comes back as the key itself (forageables' world items do)
            string name = type.DisplayName();
            return string.IsNullOrEmpty(name) || name == type.DisplayNameKey() ? type.name : name;
        }
        catch (Exception)
        {
            return type.name;
        }
    }

    /// <summary>A save file's ItemManager block: every item's ID (the first field of each item's record), counted.</summary>
    private static object SaveItemCheck(string saveName)
    {
        SaveGameManagerFile file = FindSave(saveName);
        byte[] block = SaveFileReader.ReadSystemBlock(file, "ItemManager");
        if (block == null)
        {
            return new { save = file.DisplayName, error = "the save has no ItemManager block" };
        }

        List<ulong> ids = new List<ulong>();
        using (BinaryReader reader = new BinaryReader(new MemoryStream(block), Encoding.UTF8))
        {
            int version = reader.ReadInt32();
            if (version != 1)
            {
                return new { save = file.DisplayName, error = $"its ItemManager block is version {version}; this check reads version 1" };
            }

            // [count: int32][(item type: SerialisedID, record: int32 length + (ID: uint64, aspects...))...]
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                SerialisedID.Read(reader);
                using (SizedStreamData.StartRead(reader))
                {
                    ids.Add(reader.ReadUInt64());
                }
            }
        }

        List<IGrouping<ulong, ulong>> duplicates = ids.GroupBy(id => id).Where(g => g.Count() > 1).OrderBy(g => g.Key).ToList();
        return new
        {
            save = file.DisplayName,
            written = File.GetLastWriteTime(file.m_FilePath).ToString("yyyy-MM-dd HH:mm:ss"),
            items = ids.Count,
            distinctIds = ids.Distinct().Count(),
            bySlot = BySlotReport(ids),
            duplicateCount = duplicates.Count,
            duplicates = duplicates.Take(MaxListed).Select(g => new { id = g.Key, times = g.Count() }).ToList(),
            ok = duplicates.Count == 0,
        };
    }

    private static SaveGameManagerFile FindSave(string saveName)
    {
        SaveGameManagerFile file = SaveFileReader.Find(saveName, out string error);
        return file ?? throw new ArgumentException(error);
    }
}
