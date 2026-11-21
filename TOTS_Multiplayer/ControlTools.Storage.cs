using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS.Items;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>The household's inventories (G-15): the status's <c>worldActions.storage</c>, and a test aid that moves items at a set moment.</summary>
internal static partial class ControlTools
{
    private sealed class TestStorageMove
    {
        public string Item;
        public string From;
        public string To;
        public int Count;
        public long FiresAtMs;
        public long FiredAtMs;
        public List<ulong> Ids = new List<ulong>();
        public string Outcome = "scheduled";
    }

    private static readonly List<TestStorageMove> s_TestStorageMoves = new List<TestStorageMove>();

    private static void RegisterStorage(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_storage_move",
            "TEST AID (G-15): move items between the backpack and a household inventory (Pantry, Storage, ChickenTrough...) with the game's own " +
            "InventoryManager.Transfer (what the storage screen runs), now or at a set wall-clock moment, so two games can take the same item at " +
            "once. The items are chosen when it fires: the first count items of that name in the inventory they come from. In a shared world the " +
            "host decides the household: on the host the move happens and is announced; a client asks the host and moves nothing until the " +
            "answer (multiplayer_status worldActions.storage shows the outcome). Answers at once.",
            (Func<string, string>)TestStorageMoveTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"item\": {\"type\": \"string\", \"description\": \"Name to match (e.g. Carrot; case and spaces ignored).\"}, " +
            "\"inventory\": {\"type\": \"string\", \"description\": \"The household inventory (default Pantry).\"}, " +
            "\"to\": {\"type\": \"string\", \"description\": \"backpack (take out, the default) or storage (put in).\"}, " +
            "\"count\": {\"type\": \"number\", \"description\": \"How many (default 1).\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when at is not given).\"}}, \"required\": [\"item\"]}");
    }

    /// <summary>The household's inventories (G-15), for multiplayer_status worldActions.</summary>
    private static object StorageReport()
    {
        GameInventoryManager.TryGetInstance(out GameInventoryManager manager);
        return new
        {
            requested = StorageMoveHandler.Requested,
            granted = StorageMoveHandler.GrantedHere,
            refused = StorageMoveHandler.RefusedHere,
            announcedAsHost = StorageMoveHandler.AnnouncedHere,
            decidedForOthers = StorageMoveHandler.DecidedForOthers,
            appliedFromOthers = StorageMoveHandler.AppliedFromOthers,
            // The host: items a client's inventory message listed although the household holds them (left out of its record)
            mirrorItemsLeftOut = StorageMoveHandler.MirrorItemsLeftOut,
            // A-05: a reward's items this game put into a household inventory, announced (the host) or told to the host (a client)
            rewardItemsAnnounced = StorageMoveHandler.RewardItemsAnnounced,
            rewardItemsAsked = StorageMoveHandler.RewardItemsAsked,
            // The Recipes inventory, by count (left out of household below: many)
            recipes = manager?.m_Inventories.Values.FirstOrDefault(i => i.ID == GameInventoryManager.kRecipesInventoryID)?.Items.Count,
            lastMove = StorageMoveHandler.LastMove,
            lastRefusal = StorageMoveHandler.LastRefusal,
            // This game's copy of the household's inventories that hold anything: item type and count
            household = manager == null
                ? null
                : manager.m_Inventories.Values
                    .Where(i => StorageMoveHandler.IsHousehold(manager, i) && i.Items.Count > 0 && i.ID != GameInventoryManager.kRecipesInventoryID)
                    .ToDictionary(i => i.ID, i => i.Items.Where(x => x?.ItemType != null).GroupBy(x => x.ItemType.name).ToDictionary(g => g.Key, g => g.Count())),
            tests = s_TestStorageMoves.Select(t => new
            {
                item = t.Item, from = t.From, to = t.To, count = t.Count, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, ids = t.Ids, outcome = t.Outcome,
            }).ToList(),
        };
    }

    private static string TestStorageMoveTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string item = Str(args, "item") ?? throw new ArgumentException("give item: the name of the items to move");
        if (!GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager == null)
        {
            throw new InvalidOperationException("no world loaded");
        }

        string inventoryId = Str(args, "inventory") ?? GameInventoryManager.kPantryInventoryID;
        GameInventory household = StorageMoveHandler.Find(manager, inventoryId) ?? throw new ArgumentException($"no inventory {inventoryId}");
        string to = (Str(args, "to") ?? "backpack").ToLowerInvariant();
        if (to != "backpack" && to != "storage")
        {
            throw new ArgumentException("to is backpack or storage");
        }

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestStorageMove test = new TestStorageMove
        {
            Item = item,
            From = to == "backpack" ? household.ID : manager.Backpack.ID,
            To = to == "backpack" ? manager.Backpack.ID : household.ID,
            Count = args["count"] != null ? Math.Max(1, (int)args["count"]) : 1,
            FiresAtMs = firesAt,
        };

        s_TestStorageMoves.Add(test);
        if (s_TestStorageMoves.Count > 10)
        {
            s_TestStorageMoves.RemoveAt(0);
        }

        RunTestStorageMove(test).Forget();
        return Json(new { scheduled = new { test.Item, test.From, test.To, test.Count }, firesAtMs = firesAt, inMs = firesAt - nowMs });
    }

    private static async UniTaskVoid RunTestStorageMove(TestStorageMove test)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= test.FiresAtMs);
        test.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            if (!GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager == null)
            {
                test.Outcome = "no world loaded";
                return;
            }

            GameInventory from = StorageMoveHandler.Find(manager, test.From);
            GameInventory to = StorageMoveHandler.Find(manager, test.To);
            string match = Simplify(test.Item);
            List<Item> items = from.Items.Where(i => i?.ItemType != null && Simplify(i.ItemType.name).Contains(match)).Take(test.Count).ToList();
            if (items.Count == 0)
            {
                test.Outcome = $"no {test.Item} in the {from.ID} when it fired";
                return;
            }

            test.Ids = items.Select(i => (ulong)i.ID).ToList();
            manager.Transfer(items, to);
            int arrived = items.Count(i => to.Items.Contains(i));
            test.Outcome = arrived > 0
                ? $"moved {arrived} here (this game decides the household)"
                : WorldActionService.HasPending(WorldActionKind.StorageMove, test.Ids[0])
                    ? "asked the host (see worldActions.storage)"
                    : "nothing moved";
        }
        catch (Exception e)
        {
            test.Outcome = "failed: " + e.Message;
        }
    }
}
