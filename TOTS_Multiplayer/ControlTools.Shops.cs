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
            "quality (count, price). In a shared world the stock is the host's: only the host restocks, every other game takes the host's. " +
            "shop: only that shop (its ID, or part of it). ids: also list every item ID. Read only.",
            (Func<string, string>)ShopsTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"shop\": {\"type\": \"string\", \"description\": \"Only this shop (its ID or part of it).\"}, " +
            "\"ids\": {\"type\": \"boolean\", \"description\": \"List every stock item's ID.\"}}}",
            readOnly: true);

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
