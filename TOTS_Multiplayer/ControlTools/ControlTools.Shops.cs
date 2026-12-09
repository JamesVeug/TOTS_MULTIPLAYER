using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS.Items;
using ShopStock = TotS.BuySell.ShopStockHandler.ShopStock;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>The shops (A-04): every shop's stock with a fingerprint to compare between games, the status's <c>worldActions.shops</c>, and a timed purchase.</summary>
internal static partial class ControlTools
{
    private sealed class TestBuy
    {
        public string Shop;
        public string Item;
        public int Count;
        public long FiresAtMs;
        public long FiredAtMs;
        public List<ulong> Ids = new List<ulong>();
        public int Each;
        public string Outcome = "scheduled";
    }

    private static readonly List<TestBuy> s_TestBuys = new List<TestBuy>();

    private static void RegisterShops(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "shops",
            "The shops' stock (A-04, BUG-63): every shop of this game's ShopStockHandler with its refresh date, days since its restock, " +
            "item count, prices and a fingerprint of its items and prices (equal on two games = the same stock), and its goods by type and " +
            "quality (count, price; hiddenHere: offered only while not owned and owned by this game's player, so left out of this game's " +
            "shop page, BUG-85). In a shared world the stock is the host's: only the host restocks, every other game takes the host's. " +
            "shop: only that shop (its ID, or part of it). ids: also list every item ID. database: instead, the game's shop stock database " +
            "(what each shop may stock: its owner, the item and its kind, the unlock it needs, whether it is offered only while not owned, " +
            "the shopkeeper's friendship range, the season chances), filtered by kind (recipe, tool) or item. Read only.",
            (Func<string, string>)ShopsTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"shop\": {\"type\": \"string\", \"description\": \"Only this shop (its ID or part of it); with database, its owner's ID or part of it.\"}, " +
            "\"ids\": {\"type\": \"boolean\", \"description\": \"List every stock item's ID.\"}, " +
            "\"database\": {\"type\": \"boolean\", \"description\": \"List the shop stock database instead of the stock.\"}, " +
            "\"kind\": {\"type\": \"string\", \"enum\": [\"recipe\", \"tool\", \"other\"], \"description\": \"With database: only items of this kind.\"}, " +
            "\"item\": {\"type\": \"string\", \"description\": \"With database: only items whose name or ID contains this.\"}}}",
            readOnly: true);

        Add(addTool, "acquisition",
            "How the game gives recipes and tools (A-18's check of what a player new to a world can still come by): every reward of the " +
            "rewards database that gives an item of the kind (matched by item type, not by name: a recipe and its meal share a name), or " +
            "unlocks a tool upgrade's key, with its items, unlocks and loot tables; the tool upgrades (unlock key, old and new tool, starting " +
            "tool); and the shop stock entries of the kind. kind: recipe or tool. Read only.",
            (Func<string, string>)AcquisitionTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"kind\": {\"type\": \"string\", \"enum\": [\"recipe\", \"tool\"], \"description\": \"Recipes (default) or tools.\"}}}",
            readOnly: true);

        Add(addTool, "test_restock",
            "TEST AID (BUG-85, A-04): restock every shop now with the game's debug restock (ShopStockHandler.ResetAllShopStockDebug), " +
            "as a date change would at each shop's refresh: on the host of a shared world it is announced to every game; a client in a " +
            "shared world skips it (the stock is the host's). Answers with each shop's item count and fingerprint and the owned-goods " +
            "counts (multiplayer_status worldActions.shops.ownedGoods).",
            (Func<string, string>)TestRestockTool,
            "{\"type\": \"object\", \"properties\": {}}");

        Add(addTool, "test_buy",
            "TEST AID (A-04): buy stock items from a shop without its screen, as the buy page's confirm would (the first count items of one " +
            "kind and quality in the shop's stock, at the shop's price), now or at a set wall-clock moment, so two games can buy the same " +
            "item at once. In a shared world the host decides every purchase: on the host it happens and is announced; a client asks the host " +
            "and changes nothing until the answer (its coins for it held back meanwhile; multiplayer_status worldActions.shops shows the " +
            "outcome). Answers at once.",
            (Func<string, string>)TestBuyTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"item\": {\"type\": \"string\", \"description\": \"Name to match (e.g. Lettuce Seeds; case and spaces ignored).\"}, " +
            "\"shop\": {\"type\": \"string\", \"description\": \"The shop's ID or part of it (default: the first shop that has the item).\"}, " +
            "\"quality\": {\"type\": \"number\", \"description\": \"Only items of this quality (1-3).\"}, " +
            "\"count\": {\"type\": \"number\", \"description\": \"How many (default 1).\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when at is not given).\"}}, \"required\": [\"item\"]}");
    }

    private static string TestRestockTool(string argsJson)
    {
        TotS.BuySell.ShopStockHandler handler = ShopSync.Handler;
        if (handler == null)
        {
            throw new InvalidOperationException("no world loaded (no shops)");
        }

        int before = ShopRestockHandler.RestocksHere;
        int skipped = ShopRestockHandler.SkippedHere;
        handler.ResetAllShopStockDebug();
        return Json(new
        {
            restocked = ShopRestockHandler.RestocksHere - before,
            skippedHere = ShopRestockHandler.SkippedHere > skipped,
            ownedGoods = new { ShopOwned.StockedForOthers, ShopOwned.LastStockedFor },
            shops = ShopSync.Stocks.ToDictionary(st => st.ShopsDatabaseEntry.ShopID, st => $"{st.ShopInventory.Count} {ShopSync.Fingerprint(st)}"),
        });
    }

    private static int QualityOf(Item item) => item != null && item.TryGetAspect(out QualityAspect.Instance quality) ? quality.Quality : 0;

    private static IEnumerable<ShopStock> MatchShops(string shop) =>
        string.IsNullOrWhiteSpace(shop)
            ? ShopSync.Stocks
            : ShopSync.Stocks.Where(s => Simplify(s.ShopsDatabaseEntry.ShopID).Contains(Simplify(shop)));

    /// <summary>The shops (A-04), for multiplayer_status worldActions.</summary>
    private static object ShopReport() => new
    {
        purchases = new
        {
            requested = ShopBuyHandler.Requested,
            granted = ShopBuyHandler.GrantedHere,
            grantedLate = ShopBuyHandler.GrantedLate,
            grantedWithoutScreen = ShopBuyHandler.GrantedOutsideScreen,
            refused = ShopBuyHandler.RefusedHere,
            // The host: its own purchases of items another player had bought a moment before
            refusedOwn = ShopBuyHandler.RefusedOwn,
            announcedAsHost = ShopBuyHandler.AnnouncedHere,
            decidedForOthers = ShopBuyHandler.DecidedForOthers,
            appliedFromOthers = ShopBuyHandler.AppliedFromOthers,
            // A client: purchases asked for and not answered yet, and the coins held back for them
            pending = ShopBuyHandler.PendingCount,
            coinsHeld = ShopBuyHandler.Held,
            lastPurchase = ShopBuyHandler.LastPurchase,
            lastRefusal = ShopBuyHandler.LastRefusal,
        },
        stock = new
        {
            // The host: shops it restocked, announcements of the stock it sent
            restockedHere = ShopRestockHandler.RestocksHere,
            announcedAsHost = ShopRestockHandler.AnnouncedHere,
            lastAnnounced = ShopRestockHandler.LastAnnounced,
            // A client: its own restocks skipped, the host's stock taken
            skippedHere = ShopRestockHandler.SkippedHere,
            lastSkipped = ShopRestockHandler.LastSkipped,
            applied = ShopRestockHandler.AppliedHere,
            restocksApplied = ShopRestockHandler.RestocksApplied,
            itemsMade = ShopRestockHandler.ItemsMade,
            itemsMissing = ShopRestockHandler.ItemsMissing,
            lastApplied = ShopRestockHandler.LastApplied,
            // Items of replaced stock that nothing held, destroyed (the game never does)
            oldItemsDestroyed = ShopRestockHandler.OldItemsDestroyed,
        },
        // Goods offered only while not owned (BUG-85): entries this game stocked because another player lacks them, and the
        // times its shop page left out an item its own player owns (once per item each time the page's list is rebuilt)
        ownedGoods = new
        {
            multiplayerWorld = ShopOwned.MultiplayerWorld,
            stockedForOthers = ShopOwned.StockedForOthers,
            lastStockedFor = ShopOwned.LastStockedFor,
            hiddenOnPage = ShopOwned.HiddenOnPage,
            lastHidden = ShopOwned.LastHidden,
        },
        // Each shop's item count and fingerprint (multiplayer_shops has the goods)
        shops = ShopSync.Stocks.ToDictionary(s => s.ShopsDatabaseEntry.ShopID, s => $"{s.ShopInventory.Count} {ShopSync.Fingerprint(s)}"),
        tests = s_TestBuys.Select(t => new
        {
            shop = t.Shop, item = t.Item, count = t.Count, each = t.Each, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, ids = t.Ids, outcome = t.Outcome,
        }).ToList(),
    };

    private static string ShopsTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (ShopSync.Handler == null)
        {
            throw new InvalidOperationException("no world loaded (no shops)");
        }

        if (Bool(args, "database"))
        {
            return ShopDatabaseReport(Str(args, "shop"), Str(args, "kind"), Str(args, "item"));
        }

        bool ids = Bool(args, "ids");
        GameInventoryManager.TryGetInstance(out GameInventoryManager manager);
        List<object> shops = MatchShops(Str(args, "shop")).Select(s => (object)new
        {
            shop = s.ShopsDatabaseEntry.ShopID,
            owner = s.ShopsDatabaseEntry.ShopOwnerID,
            lastRefresh = s.m_LastRefreshDate,
            daysActive = s.CurrentStockDaysActive,
            refreshEvery = s.ShopsDatabaseEntry.StockRefreshRate,
            count = s.ShopInventory.Count,
            fingerprint = ShopSync.Fingerprint(s),
            goods = s.ShopInventory.Where(i => i?.ItemType != null)
                .GroupBy(i => (name: ShopSync.NameOf(i), quality: QualityOf(i)))
                .Select(g => new
                {
                    item = g.Key.name,
                    quality = g.Key.quality > 0 ? g.Key.quality : (int?)null,
                    count = g.Count(),
                    price = ShopSync.Handler.GetStockCost(s.ShopsDatabaseEntry.ShopID, g.First()),
                    into = ShopSync.DefaultInventoryOf(g.First()),
                    // Owned by this game's player and offered only while not owned: left out of its shop page (BUG-85)
                    hiddenHere = ShopOwned.HiddenHere(s, g.First()) ? true : (bool?)null,
                    ids = ids ? g.Select(i => (ulong)i.ID).ToList() : null,
                }).ToList(),
        }).ToList();

        return Json(new
        {
            shared = WorldActionService.InSharedWorld,
            decidesShops = WorldActionService.IsAuthorityFor(""),
            coins = manager?.PlayerCurrency,
            coinsHeld = ShopBuyHandler.Held,
            shops,
        });
    }

    /// <summary>The game's shop stock database: what each shop may stock and on what conditions (read by A-18's check of how tools and recipes are come by).</summary>
    private static string ShopDatabaseReport(string owner, string kind, string item)
    {
        static string NameOfType(ItemType type)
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

        static string KindOf(ItemType type)
        {
            if (type.HasAspect<TotS.RecipeAspect>())
            {
                return "recipe";
            }

            return type.TryGetAspect(out StorageAspect storage) && storage.ValidInventories != null && storage.ValidInventories.Contains("Tools") ? "tool" : "other";
        }

        var entries = ShopSync.Handler.m_ShopStockDatabase.Entries
            .Where(e => e?.ItemType != null)
            .Where(e => string.IsNullOrWhiteSpace(owner) || Simplify(e.OwnerID).Contains(Simplify(owner)))
            .Where(e => string.IsNullOrWhiteSpace(kind) || KindOf(e.ItemType) == kind.Trim().ToLowerInvariant())
            .Where(e => string.IsNullOrWhiteSpace(item) || Simplify(NameOfType(e.ItemType) + e.ItemType.name).Contains(Simplify(item)))
            .Select(e =>
            {
                TotS.Data.ShopStockEntryData data = e.ShopStockEntryData;
                return new
                {
                    owner = e.OwnerID,
                    item = NameOfType(e.ItemType),
                    id = e.ItemType.name,
                    kind = KindOf(e.ItemType),
                    unlock = string.IsNullOrEmpty(data.UnlockID) ? null : data.UnlockID,
                    onlyIfNotOwned = data.ConditionOnlyIfNotOwned,
                    friendship = $"{data.m_MinRelationshipLevel}-{data.m_MaxRelationshipLevel}",
                    seasons = data.m_SeasonalChances?.Select(c => $"{c.Season} {c.Chance:0.##}").ToList(),
                };
            }).ToList();

        return Json(new
        {
            total = entries.Count,
            onlyIfNotOwned = entries.Count(e => e.onlyIfNotOwned),
            byKind = entries.GroupBy(e => e.kind).ToDictionary(g => g.Key, g => g.Count()),
            entries,
        });
    }

    private static string ItemTypeName(ItemType type)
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

    private static string ItemKind(ItemType type)
    {
        if (type.HasAspect<TotS.RecipeAspect>())
        {
            return "recipe";
        }

        return type.TryGetAspect(out StorageAspect storage) && storage.ValidInventories != null && storage.ValidInventories.Contains("Tools") ? "tool" : "other";
    }

    private static string AcquisitionTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string kind = (Str(args, "kind") ?? "recipe").Trim().ToLowerInvariant();
        if (kind != "recipe" && kind != "tool")
        {
            throw new ArgumentException("kind: recipe or tool");
        }

        if (!Singleton<TotS.RewardsManager>.Exists || !GameInventoryManager.TryGetInstance(out GameInventoryManager inventories))
        {
            throw new InvalidOperationException("no world loaded");
        }

        TotS.Inventory.ToolUpgrade[] upgrades = inventories.ToolUpgrades != null ? inventories.ToolUpgrades.Upgrades : new TotS.Inventory.ToolUpgrade[0];
        HashSet<string> toolKeys = new HashSet<string>(upgrades.Where(u => u != null && !string.IsNullOrEmpty(u.UnlockKey)).Select(u => u.UnlockKey));
        var rewards = Singleton<TotS.RewardsManager>.Instance.m_Database.Entries
            .Where(r => r != null)
            .Where(r => (r.RewardItems ?? new TotS.Data.RewardsDatabase.ItemReward[0]).Any(i => i?.ItemType != null && ItemKind(i.ItemType) == kind) ||
                        (kind == "tool" && (r.UnlockIDs ?? new string[0]).Any(toolKeys.Contains)))
            .Select(r => new
            {
                reward = r.m_RewardID,
                items = (r.RewardItems ?? new TotS.Data.RewardsDatabase.ItemReward[0]).Where(i => i?.ItemType != null)
                    .Select(i => new { id = i.ItemType.name, name = ItemTypeName(i.ItemType), kind = ItemKind(i.ItemType) }).ToList(),
                unlocks = r.UnlockIDs,
                lootTables = r.m_LootTableIDs != null && r.m_LootTableIDs.Length > 0 ? r.m_LootTableIDs : null,
            }).ToList();

        return Json(new
        {
            kind,
            rewards,
            toolUpgrades = kind == "tool"
                ? upgrades.Where(u => u != null).Select(u => new
                {
                    key = u.UnlockKey,
                    from = u.OldToolItem != null ? u.OldToolItem.name : null,
                    to = u.NewToolItem != null ? u.NewToolItem.name : null,
                    starting = u.StartingTool,
                }).ToList()
                : null,
            shopEntries = ShopSync.Handler?.m_ShopStockDatabase.Entries.Where(e => e?.ItemType != null && ItemKind(e.ItemType) == kind)
                .Select(e => new { owner = e.OwnerID, id = e.ItemType.name, onlyIfNotOwned = e.ShopStockEntryData.ConditionOnlyIfNotOwned }).ToList(),
        });
    }

    private static string TestBuyTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string item = Str(args, "item") ?? throw new ArgumentException("give item: the name of the goods to buy");
        if (ShopSync.Handler == null)
        {
            throw new InvalidOperationException("no world loaded (no shops)");
        }

        string shop = Str(args, "shop");
        if (!string.IsNullOrWhiteSpace(shop) && !MatchShops(shop).Any())
        {
            throw new ArgumentException($"no shop {shop}: " + string.Join(", ", ShopSync.Stocks.Select(s => s.ShopsDatabaseEntry.ShopID)));
        }

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestBuy test = new TestBuy
        {
            Shop = shop ?? "",
            Item = item,
            Count = args["count"] != null ? Math.Max(1, (int)args["count"]) : 1,
            FiresAtMs = firesAt,
        };

        s_TestBuys.Add(test);
        if (s_TestBuys.Count > 10)
        {
            s_TestBuys.RemoveAt(0);
        }

        RunTestBuy(test, Int(args, "quality")).Forget();
        return Json(new { scheduled = new { test.Shop, test.Item, test.Count }, firesAtMs = firesAt, inMs = firesAt - nowMs });
    }

    private static async UniTaskVoid RunTestBuy(TestBuy test, int? quality)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= test.FiresAtMs);
        test.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            string match = Simplify(test.Item);
            foreach (ShopStock stock in MatchShops(test.Shop))
            {
                // The first item of that name in the stock, and the items of its kind and quality after it (one stack of the buy page)
                Item first = stock.ShopInventory.FirstOrDefault(i => i?.ItemType != null && Simplify(ShopSync.NameOf(i) + i.ItemType.name).Contains(match) &&
                                                                     (quality == null || QualityOf(i) == quality));
                if (first == null)
                {
                    continue;
                }

                List<Item> items = stock.ShopInventory.Where(i => i?.ItemType == first.ItemType && QualityOf(i) == QualityOf(first)).Take(test.Count).ToList();
                test.Shop = stock.ShopsDatabaseEntry.ShopID;
                test.Ids = items.Select(i => (ulong)i.ID).ToList();
                test.Each = ShopSync.Handler.GetStockCost(test.Shop, first);
                test.Outcome = ShopBuyHandler.BuyNow(test.Shop, items, test.Each);
                return;
            }

            test.Outcome = $"no {test.Item} in {(string.IsNullOrEmpty(test.Shop) ? "any shop's" : test.Shop + "'s")} stock when it fired";
        }
        catch (Exception e)
        {
            test.Outcome = "failed: " + e.Message;
        }
    }
}
