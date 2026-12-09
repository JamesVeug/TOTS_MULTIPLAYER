using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Audio;
using TotS.BuySell;
using TotS.BuySell.UI;
using TotS.Data;

using TotS.Inventory;
using TotS.Items;
using TotS.UI;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;
using ShopStock = TotS.BuySell.ShopStockHandler.ShopStock;
using ShopStockValue = TotS.BuySell.ShopStockHandler.ShopStockValue;

namespace Multiplayer;

/// <summary>
/// What a purchase asks or did (backlog A-04, the data of a <see cref="WorldActionKind.ShopBuy"/>): stock items of one shop,
/// at one price each, into the inventory the game puts them in (their <c>StorageAspect.DefaultInventory</c>).
/// <code>
/// [format: byte = 2][shop: string][to: string][name: string][each: int32][count: int32]([item ID: uint64])...
/// [record count: int32]([item ID: uint64][item type: string][length: int32][Item.WriteSaveGame bytes])...[has home: bool]([home: string])
/// </code>
/// A result carries the items the host sold and their records.
/// </summary>
public sealed class ShopBuy
{
    private const byte Format = 2;

    /// <summary>
    /// A-18b: the home whose store the items go into when they go into one (the buyer's own home: "" the host's; null when
    /// they go into the buyer's own inventories).
    /// </summary>
    public string Home;

    public string Shop = "";

    /// <summary>The game's inventory the items go into (the backpack, wardrobe, seed bag, storage...).</summary>
    public string To = "";

    /// <summary>The items' type, for logs ("Carrot").</summary>
    public string Name = "";

    /// <summary>The price of one, as the shop's stock says.</summary>
    public int Each;

    public readonly List<ulong> Ids = new List<ulong>();
    public readonly List<AreaState.ItemRecord> Records = new List<AreaState.ItemRecord>();

    public int Total => Each * Ids.Count;

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(Shop ?? "");
            writer.Write(To ?? "");
            writer.Write(Name ?? "");
            writer.Write(Each);
            writer.Write(Ids.Count);
            foreach (ulong id in Ids)
            {
                writer.Write(id);
            }

            ShopSync.WriteRecords(writer, Records);
            writer.Write(Home != null);
            if (Home != null)
            {
                writer.Write(Home);
            }
        }

        return stream.ToArray();
    }

    public static ShopBuy Deserialize(byte[] bytes)
    {
        bytes ??= Array.Empty<byte>();
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"purchase format {format}, this version reads {Format}");
        }

        ShopBuy buy = new ShopBuy
        {
            Shop = reader.ReadString(),
            To = reader.ReadString(),
            Name = reader.ReadString(),
            Each = reader.ReadInt32(),
        };

        int count = reader.ReadInt32();
        if (count < 0 || count > bytes.Length)
        {
            throw new InvalidDataException($"{count} items in {bytes.Length} bytes");
        }

        for (int i = 0; i < count; i++)
        {
            buy.Ids.Add(reader.ReadUInt64());
        }

        ShopSync.ReadRecords(reader, bytes.Length, buy.Records);
        buy.Home = reader.ReadBoolean() ? reader.ReadString() : null;
        return buy;
    }

    /// <summary>A copy for the result: the same purchase with the items actually sold, into the inventory they went to.</summary>
    public ShopBuy Done(IEnumerable<ulong> ids, string to)
    {
        ShopBuy done = new ShopBuy { Shop = Shop, To = to ?? To, Name = Name, Each = Each, Home = Home };
        done.Ids.AddRange(ids);
        foreach (ulong id in done.Ids)
        {
            if (AreaState.TryMakeItemRecord(id, out AreaState.ItemRecord record))
            {
                done.Records.Add(record);
            }
        }

        return done;
    }

    public override string ToString() => $"{Ids.Count} {Name} from {Shop} at {Each} each ({Total}), into the {To}";
}

/// <summary>
/// One shop's stock as the host has it (backlog A-04, BUG-63, the data of a <see cref="WorldActionKind.ShopStock"/>): its
/// refresh date and days, its items in the game's order with their records, and the prices.
/// <code>
/// [format: byte = 1][shop: string][last refresh date: string][days active: int32][restocked: bool]
/// [stock count: int32]([item ID: uint64])...[price count: int32]([item ID: uint64][value: int32])...
/// [record count: int32]([item ID: uint64][item type: string][length: int32][Item.WriteSaveGame bytes])...
/// </code>
/// </summary>
public sealed class ShopStockState
{
    private const byte Format = 1;

    public string Shop = "";
    public string LastRefreshDate = "";
    public int DaysActive;

    /// <summary>The host rolled a new stock for this shop with this change (a restock), not just counted a day.</summary>
    public bool Restocked;

    public readonly List<ulong> Stock = new List<ulong>();
    public readonly List<(ulong id, int value)> Prices = new List<(ulong, int)>();
    public readonly List<AreaState.ItemRecord> Records = new List<AreaState.ItemRecord>();

    public static ShopStockState From(ShopStock stock, bool restocked)
    {
        ShopStockState state = new ShopStockState
        {
            Shop = stock.ShopsDatabaseEntry.ShopID,
            LastRefreshDate = stock.m_LastRefreshDate ?? "",
            DaysActive = stock.CurrentStockDaysActive,
            Restocked = restocked,
        };

        foreach (Item item in stock.ShopInventory)
        {
            if (item == null)
            {
                continue;
            }

            state.Stock.Add(item.ID);
            if (AreaState.TryMakeItemRecord(item.ID, out AreaState.ItemRecord record))
            {
                state.Records.Add(record);
            }
        }

        foreach (ShopStockValue value in stock.StockStockValues)
        {
            state.Prices.Add(((ulong)value.ItemID, value.Value));
        }

        return state;
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(Shop ?? "");
            writer.Write(LastRefreshDate ?? "");
            writer.Write(DaysActive);
            writer.Write(Restocked);
            writer.Write(Stock.Count);
            foreach (ulong id in Stock)
            {
                writer.Write(id);
            }

            writer.Write(Prices.Count);
            foreach ((ulong id, int value) in Prices)
            {
                writer.Write(id);
                writer.Write(value);
            }

            ShopSync.WriteRecords(writer, Records);
        }

        return stream.ToArray();
    }

    public static ShopStockState Deserialize(byte[] bytes)
    {
        bytes ??= Array.Empty<byte>();
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"shop stock format {format}, this version reads {Format}");
        }

        ShopStockState state = new ShopStockState
        {
            Shop = reader.ReadString(),
            LastRefreshDate = reader.ReadString(),
            DaysActive = reader.ReadInt32(),
            Restocked = reader.ReadBoolean(),
        };

        int count = reader.ReadInt32();
        if (count < 0 || count > bytes.Length)
        {
            throw new InvalidDataException($"{count} stock items in {bytes.Length} bytes");
        }

        for (int i = 0; i < count; i++)
        {
            state.Stock.Add(reader.ReadUInt64());
        }

        int prices = reader.ReadInt32();
        if (prices < 0 || prices > bytes.Length)
        {
            throw new InvalidDataException($"{prices} prices in {bytes.Length} bytes");
        }

        for (int i = 0; i < prices; i++)
        {
            state.Prices.Add((reader.ReadUInt64(), reader.ReadInt32()));
        }

        ShopSync.ReadRecords(reader, bytes.Length, state.Records);
        return state;
    }

    public override string ToString() =>
        $"{Shop}: {Stock.Count} item(s), day {DaysActive} since its restock on {LastRefreshDate}{(Restocked ? " (restocked)" : "")}";
}

/// <summary>The game's shops as this mod reads them (backlog A-04): their stock, what holds an item, and the item records.</summary>
public static class ShopSync
{
    public const string AreaName = "the shops";

    public static ShopStockHandler Handler
    {
        get
        {
            BuySellManager manager = BuySellManager.Instance;
            return manager != null ? manager.m_StockHandler : null;
        }
    }

    public static IEnumerable<ShopStock> Stocks => Handler?.m_ShopStocks?.Where(s => s?.ShopsDatabaseEntry != null) ?? Enumerable.Empty<ShopStock>();

    public static ShopStock FindStock(string shopId) =>
        Stocks.FirstOrDefault(s => string.Equals(s.ShopsDatabaseEntry.ShopID, shopId, StringComparison.OrdinalIgnoreCase));

    public static bool InStock(ShopStock stock, Item item) => stock != null && item != null && stock.ShopInventory.Contains(i => i == item);

    /// <summary>The shop whose stock holds the item, or null.</summary>
    public static ShopStock StockHolding(Item item) => item == null ? null : Stocks.FirstOrDefault(s => InStock(s, item));

    public static Item FindItem(ulong id) => ForagePickHandler.FindItem(id);

    public static string NameOf(Item item)
    {
        if (item?.ItemType == null)
        {
            return "?";
        }

        try
        {
            string name = item.ItemType.DisplayName();
            return string.IsNullOrEmpty(name) ? item.ItemType.name : name;
        }
        catch (Exception)
        {
            return item.ItemType.name;
        }
    }

    /// <summary>Where the game's purchase puts the item: its <c>StorageAspect.DefaultInventory</c>.</summary>
    public static string DefaultInventoryOf(Item item) => item?.GetAspect<StorageAspect>()?.DefaultInventory;

    /// <summary>A number for a shop, for the world action's target (logs only).</summary>
    public static ulong TargetOf(string shopId)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in shopId ?? "")
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    /// <summary>
    /// Something here holds the item besides a shop's stock: one of the game's inventories, a player's record (G-14), an
    /// object shown in the world, or (with <paramref name="shops"/>) a shop's stock. The shop screen's preview of the
    /// selected stack's first item (its preview context) holds it only with <paramref name="previews"/>: it does not stop a
    /// sale to another player (the screen follows the stock), but the item must not be destroyed under it.
    /// </summary>
    public static bool HeldElsewhere(Item item, bool shops, bool previews = false)
    {
        if (item == null)
        {
            return false;
        }

        if (GameInventoryManager.TryGetInstance(out GameInventoryManager manager) && manager != null && manager.TryGetInventory(item, out _))
        {
            return true;
        }

        if (item.ContextGameObject != null && (previews || item.CurrentContext != PreviewAspect.ContextId))
        {
            return true;
        }

        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        ulong id = item.ID;
        if (players != null && players.AllPlayerData.Any(p => p != null && p.HasInventory && p.Inventory.AllIds.Contains(id)))
        {
            return true;
        }

        return shops && StockHolding(item) != null;
    }

    /// <summary>
    /// Destroys the items nothing holds any more (the old stock of a shop that was restocked: the game clears them from the
    /// shop but never destroys them). Returns how many.
    /// </summary>
    public static int DestroyUnheld(IEnumerable<Item> items)
    {
        if (!Singleton<ItemManager>.TryGetInstance(out ItemManager manager) || manager == null)
        {
            return 0;
        }

        int destroyed = 0;
        foreach (Item item in items.Where(i => i != null).ToList())
        {
            if (manager.GetItem(item.ID) == null || HeldElsewhere(item, shops: true, previews: true))
            {
                continue;
            }

            manager.DestroyItem(item);
            destroyed++;
        }

        return destroyed;
    }

    /// <summary>A fingerprint of a shop's stock (its items and prices), to compare between games.</summary>
    public static string Fingerprint(ShopStock stock)
    {
        ulong hash = 14695981039346656037UL;
        void Mix(ulong value)
        {
            for (int i = 0; i < 8; i++)
            {
                hash ^= (value >> (i * 8)) & 0xFF;
                hash *= 1099511628211UL;
            }
        }

        foreach (ulong id in stock.ShopInventory.Where(i => i != null).Select(i => (ulong)i.ID).OrderBy(id => id))
        {
            Mix(id);
        }

        foreach (ShopStockValue value in stock.StockStockValues.OrderBy(v => (ulong)v.ItemID))
        {
            Mix((ulong)value.ItemID);
            Mix((ulong)(uint)value.Value);
        }

        Mix((ulong)(uint)stock.CurrentStockDaysActive);
        return hash.ToString("x16");
    }

    // ------------------------------------------------------------------ item records on the wire

    public static void WriteRecords(BinaryWriter writer, List<AreaState.ItemRecord> records)
    {
        writer.Write(records.Count);
        foreach (AreaState.ItemRecord record in records)
        {
            writer.Write(record.ID);
            writer.Write(record.Type ?? "");
            writer.Write(record.Data.Length);
            writer.Write(record.Data);
        }
    }

    public static void ReadRecords(BinaryReader reader, int total, List<AreaState.ItemRecord> records)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > total)
        {
            throw new InvalidDataException($"{count} item records in {total} bytes");
        }

        for (int i = 0; i < count; i++)
        {
            ulong id = reader.ReadUInt64();
            string type = reader.ReadString();
            int length = reader.ReadInt32();
            if (length < 0 || length > total)
            {
                throw new InvalidDataException($"item record {id} of {length} bytes");
            }

            records.Add(new AreaState.ItemRecord(id, type, reader.ReadBytes(length)));
        }
    }

    /// <summary>The storage screen's own sound for something that cannot happen (the shops have none of their own).</summary>
    public static void PlayFailedSound()
    {
        try
        {
            Clip clip = Singleton<AudioManager>.Instance?.AudioLibrary?.PantryTroughSfxCollection?.FailedToTransfer;
            if (clip != null && SFXController.Instance != null)
            {
                SFXController.Instance.PlayGlobalUISound(clip);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Shop] Could not play the failed sound: " + e.Message);
        }
    }

    /// <summary>The buy page of the open shop screen showing that shop, or null.</summary>
    public static BuyUIPanel OpenBuyPanel(string shopId)
    {
        return UnityEngine.Object.FindObjectsOfType<BuyUIPanel>()
            .FirstOrDefault(p => p != null && p.isActiveAndEnabled && string.Equals(p.m_ShopID, shopId, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Purchases in a shared world (backlog A-04), a <see cref="IWorldActionHandler"/> of a global action: the shops' stock is
/// the host's, so the host decides every purchase; the coins are each player's (G-14).
/// <list type="bullet">
/// <item><b>On the host</b> the game's own <c>BuyUIPanel.CompletePurchase</c> runs as always for the items still in its
/// stock and held by nobody (a client bought them a moment ago: left out), and is announced.</item>
/// <item><b>On a client</b> it asks instead (<see cref="RequestPurchase"/>) and changes nothing; the price stays held back
/// from its coins until the answer. The host takes the items out of its stock and puts them where the game would: into a
/// household inventory (the storage, for furniture) of its own, or into the buyer's mirror (G-14) with the price off its
/// coins there. The buyer's <see cref="Grant"/> runs the game's purchase (the coins, the items with the "item gained"
/// prompt, the game's records); every game takes the items out of its copy of the stock and repeats the household's half
/// (<see cref="ApplyResult"/>).</item>
/// <item>A refusal costs nothing and plays the storage screen's failed sound.</item>
/// </list>
/// </summary>
public sealed class ShopBuyHandler : IWorldActionHandler
{
    /// <summary>What the requester's game remembers about its purchase until the answer.</summary>
    private sealed class BuyContext
    {
        public ShopBuy Buy;
        public int Held;
        public BuyUIPanel Panel;
        public float At;
    }

    /// <summary>The host's own purchase, as the game's code is about to run it.</summary>
    public sealed class OwnPurchase
    {
        public string Shop;
        public int Each;
        public string Name;
        public List<ulong> Ids;

        /// <summary>A-18b: alone, showing another home: only the Storage items moved into this player's own home, nothing told.</summary>
        public bool LocalOnly;
    }

    private static readonly List<BuyContext> s_Pending = new List<BuyContext>();
    private static readonly Dictionary<int, BuyContext> s_TimedOut = new Dictionary<int, BuyContext>();

    // While this mod runs the game's own purchase for a granted one (or the host's part of a stack)
    private static bool s_Granting;

    public WorldActionKind Kind => WorldActionKind.ShopBuy;

    /// <summary>True while this mod runs the game's own purchase to carry out a granted one here.</summary>
    public static bool Granting => s_Granting;

    /// <summary>A client: the coins held back for purchases the host has not answered yet.</summary>
    public static int Held => s_Pending.Sum(c => c.Held);

    public static int PendingCount => s_Pending.Count;

    // ---- counts for the status
    public static int Requested { get; private set; }
    public static int GrantedHere { get; private set; }
    public static int GrantedLate { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int RefusedOwn { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int AppliedFromOthers { get; private set; }
    public static int GrantedOutsideScreen { get; private set; }
    public static string LastPurchase { get; private set; } = "";
    public static string LastRefusal { get; private set; } = "";

    private static int LocalActor => WorldActionService.LocalActorNumber;

    private static bool TryGetManager(out GameInventoryManager manager) => GameInventoryManager.TryGetInstance(out manager) && manager != null;

    private static bool IsHousehold(GameInventoryManager manager, GameInventory inventory) => StorageMoveHandler.IsHousehold(manager, inventory);

    /// <summary>This game left or joined a room: purchases asked for in the last one are forgotten (and their coins free again).</summary>
    public static void OnRoomChanged()
    {
        s_Pending.Clear();
        s_TimedOut.Clear();
    }

    // ------------------------------------------------------------------ the game's side

    /// <summary>
    /// Prefix of <c>BuyUIPanel.CompletePurchase</c> in a shared world. The host buys with the game's code the items of the
    /// stack still in its stock and held by nobody (<paramref name="own"/>, announced by the postfix); a client asks the host
    /// instead. Returns whether the game's own purchase should run.
    /// </summary>
    public static bool BeforeGamePurchase(BuyUIPanel panel, int amount, IndexItem index, int each, out OwnPurchase own)
    {
        own = null;
        if (!s_Granting && panel != null && index != null && !WorldActionService.InSharedWorld && HomeLayer.ShowsOther)
        {
            // A-18b: alone, showing another home: what the game buys into the Storage goes into this player's own home
            own = new OwnPurchase { Shop = panel.m_ShopID, Each = each, Name = "", Ids = index.Items.Take(amount).Where(i => i != null).Select(i => (ulong)i.ID).ToList(), LocalOnly = true };
            return true;
        }

        if (s_Granting || panel == null || index == null || !WorldActionService.InSharedWorld)
        {
            return true;
        }

        List<Item> chosen = index.Items.Take(amount).Where(i => i != null).ToList();
        if (chosen.Count == 0)
        {
            return true;
        }

        string shop = panel.m_ShopID;
        if (WorldActionService.IsAuthorityFor(""))
        {
            ShopStock stock = ShopSync.FindStock(shop);
            List<Item> available = chosen.Where(i => ShopSync.InStock(stock, i) && !ShopSync.HeldElsewhere(i, shops: false)).ToList();
            if (available.Count == chosen.Count && chosen.Count == amount)
            {
                own = new OwnPurchase { Shop = shop, Each = each, Name = ShopSync.NameOf(chosen[0]), Ids = chosen.Select(i => (ulong)i.ID).ToList() };
                return true;
            }

            if (available.Count == 0)
            {
                RefusedOwn++;
                LastRefusal = $"{chosen.Count} {ShopSync.NameOf(chosen[0])} from {shop}: another player bought {(chosen.Count == 1 ? "it" : "them")} first";
                Debug.Log($"[Shop] {LastRefusal}; nothing bought.");
                ShopSync.PlayFailedSound();
                return false;
            }

            // A part of the stack is left: the game's purchase for that part
            OwnPurchase part = new OwnPurchase { Shop = shop, Each = each, Name = ShopSync.NameOf(available[0]), Ids = available.Select(i => (ulong)i.ID).ToList() };
            Debug.Log($"[Shop] {chosen.Count - available.Count} of {chosen.Count} {part.Name} were bought by another player first; buying the {available.Count} left.");
            s_Granting = true;
            try
            {
                panel.CompletePurchase(available.Count, new IndexItem(available), each);
            }
            finally
            {
                s_Granting = false;
            }

            AfterOwnPurchase(part);
            return false;
        }

        RequestPurchase(panel, shop, chosen, each, out _);
        return false;
    }

    /// <summary>The host's own purchase ran (postfix of CompletePurchase): tells everyone what was bought and where it went.</summary>
    public static void AfterOwnPurchase(OwnPurchase own)
    {
        if (own == null || !TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        List<Item> bought = own.Ids.Select(ShopSync.FindItem).Where(i => i != null && manager.TryGetInventory(i, out _)).ToList();
        if (bought.Count == 0)
        {
            return; // the game bought nothing (not enough coins)
        }

        manager.TryGetInventory(bought[0], out GameInventory to);
        if (own.LocalOnly)
        {
            if (to != null && HomeLayer.IsHomeStore(to.ID))
            {
                HomeLayer.MoveIntoOwnHome(to, bought, "");
            }

            return;
        }

        string home = null;
        if (to != null && HomeLayer.IsHomeStore(to.ID))
        {
            // A-18b: the host's furniture goes into its own home, the game's (it may show another)
            home = HomeLayer.MoveIntoOwnHome(to, bought, "");
        }

        ShopBuy done = new ShopBuy { Shop = own.Shop, Name = own.Name, Each = own.Each, Home = home }.Done(bought.Select(i => (ulong)i.ID), to?.ID);
        AnnouncedHere++;
        LastPurchase = $"bought here (the host decides the shops): {done}";
        Debug.Log($"[Shop] Bought here: {done}.");
        WorldActionService.Announce(WorldActionKind.ShopBuy, "", ShopSync.AreaName, done.Ids[0], done.Serialize());
    }

    /// <summary>
    /// A client asks the host for a purchase of these stock items (the game's purchase, or a test aid). Items already asked
    /// for are left out; the price is held back from this player's coins until the answer. Returns whether it asked.
    /// </summary>
    public static bool RequestPurchase(BuyUIPanel panel, string shop, List<Item> chosen, int each, out string outcome)
    {
        HashSet<ulong> asked = new HashSet<ulong>(s_Pending.SelectMany(c => c.Buy.Ids));
        List<Item> items = chosen.Where(i => i != null && !asked.Contains(i.ID)).ToList();
        if (items.Count == 0)
        {
            outcome = "already asked the host for these";
            ShopSync.PlayFailedSound();
            return false;
        }

        int cost = each * items.Count;
        int coins = TryGetManager(out GameInventoryManager manager) ? manager.PlayerCurrency : 0;
        if (coins - Held < cost)
        {
            outcome = $"cannot afford {cost}: {coins} coins, {Held} held for purchases not answered yet";
            LastRefusal = $"{items.Count} {ShopSync.NameOf(items[0])} from {shop}: {outcome}";
            panel?.m_CantAffordWarningAlert?.ShowWarning();
            return false;
        }

        ShopBuy buy = new ShopBuy { Shop = shop, To = ShopSync.DefaultInventoryOf(items[0]) ?? "", Name = ShopSync.NameOf(items[0]), Each = each };
        buy.Home = HomeLayer.IsHomeStore(buy.To) ? HomeRules.OwnHomeOf(NetworkPlayerSaveDataManager.LocalUserID) : null;
        buy.Ids.AddRange(items.Select(i => (ulong)i.ID));
        BuyContext context = new BuyContext { Buy = buy, Held = cost, Panel = panel, At = Time.realtimeSinceStartup };
        if (!WorldActionService.Request(WorldActionKind.ShopBuy, "", ShopSync.AreaName, buy.Ids[0], buy.Serialize(), context))
        {
            outcome = "not asked (not in a shared world, or the same purchase is already out)";
            return false;
        }

        s_Pending.Add(context);
        Requested++;
        LastPurchase = $"asked the host: {buy}";
        outcome = LastPurchase;
        Debug.Log($"[Shop] Asked the host: {buy}; {cost} coins held until the answer.");
        return true;
    }

    /// <summary>
    /// A purchase without the shop screen (the test aid <c>multiplayer_test_buy</c>): the stock items as the game's confirm
    /// would buy them. The host (or a game outside a shared world) buys the ones still in the stock and held by nobody with
    /// the game's calls and announces it; a client asks the host. Returns what happened.
    /// </summary>
    public static string BuyNow(string shop, List<Item> items, int each)
    {
        if (items.Count == 0)
        {
            return "nothing to buy";
        }

        if (!WorldActionService.InSharedWorld || WorldActionService.IsAuthorityFor(""))
        {
            ShopStock stock = ShopSync.FindStock(shop);
            List<Item> available = items.Where(i => ShopSync.InStock(stock, i) && !ShopSync.HeldElsewhere(i, shops: false)).ToList();
            if (available.Count == 0)
            {
                RefusedOwn++;
                LastRefusal = $"{items.Count} {ShopSync.NameOf(items[0])} from {shop}: another player bought them first";
                return "gone: " + LastRefusal;
            }

            int cost = each * available.Count;
            if (!TryGetManager(out GameInventoryManager manager) || manager.PlayerCurrency < cost)
            {
                return $"cannot afford {cost}";
            }

            ShopBuy buy = new ShopBuy { Shop = shop, To = ShopSync.DefaultInventoryOf(available[0]) ?? "", Name = ShopSync.NameOf(available[0]), Each = each };
            buy.Ids.AddRange(available.Select(i => (ulong)i.ID));
            DoGrant(buy, ShopSync.OpenBuyPanel(shop));
            if (WorldActionService.InSharedWorld)
            {
                AfterOwnPurchase(new OwnPurchase { Shop = shop, Each = each, Name = buy.Name, Ids = buy.Ids.ToList() });
            }

            return $"bought {available.Count} here (this game decides the shops)" + (available.Count < items.Count ? $"; {items.Count - available.Count} were gone" : "");
        }

        return RequestPurchase(ShopSync.OpenBuyPanel(shop), shop, items, each, out string outcome) ? "asked the host (see worldActions.shops)" : outcome;
    }

    // ------------------------------------------------------------------ the host

    /// <summary>
    /// The items of a request the host can sell now, against its live stock, or a refusal: each must still be in that
    /// shop's stock and held by nobody (the first request wins; a part still there is sold), at the price asked, and fit a
    /// household inventory they go into.
    /// </summary>
    private static List<Item> Resolve(ShopBuy buy, out GameInventory to, out string refusal, out string code)
    {
        refusal = null;
        code = null;
        to = null;
        List<Item> items = new List<Item>();
        if (!TryGetManager(out GameInventoryManager manager) || ShopSync.Handler == null)
        {
            refusal = "no world loaded on the host";
            code = WorldAction.Reasons.NoAuthority;
            return items;
        }

        ShopStock stock = ShopSync.FindStock(buy.Shop);
        if (stock == null)
        {
            refusal = $"no shop {buy.Shop} here";
            code = WorldAction.Reasons.Unknown;
            return items;
        }

        items.AddRange(buy.Ids.Select(ShopSync.FindItem).Where(i => ShopSync.InStock(stock, i) && !ShopSync.HeldElsewhere(i, shops: false)));
        if (items.Count == 0)
        {
            refusal = $"{(buy.Ids.Count == 1 ? "it is" : "they are")} no longer in the shop (someone bought {(buy.Ids.Count == 1 ? "it" : "them")} first, or it restocked)";
            code = WorldAction.Reasons.Gone;
            return items;
        }

        Item wrongPrice = items.FirstOrDefault(i => ShopSync.Handler.GetStockCost(buy.Shop, i) != buy.Each);
        if (wrongPrice != null)
        {
            refusal = $"the price here is {ShopSync.Handler.GetStockCost(buy.Shop, wrongPrice)}, not {buy.Each}";
            code = WorldAction.Reasons.NotAllowed;
            return items;
        }

        string toId = ShopSync.DefaultInventoryOf(items[0]);
        to = StorageMoveHandler.Find(manager, toId);
        if (to == null)
        {
            refusal = $"no inventory {toId} here for a {ShopSync.NameOf(items[0])}";
            code = WorldAction.Reasons.Unknown;
            return items;
        }

        if (IsHousehold(manager, to) && (buy.Home == null || HomeRules.ShowsHere(buy.Home)) && !to.CanAdd(items))
        {
            refusal = $"the {to.ID} is full";
            code = WorldAction.Reasons.NoRoom;
        }

        return items;
    }

    public string Validate(WorldAction action, out string reasonCode)
    {
        Resolve(ShopBuy.Deserialize(action.Data), out _, out string refusal, out reasonCode);
        return refusal;
    }

    public byte[] Apply(WorldAction request)
    {
        ShopBuy buy = ShopBuy.Deserialize(request.Data);
        List<Item> items = Resolve(buy, out GameInventory to, out _, out _);
        TryGetManager(out GameInventoryManager manager);
        foreach (Item item in items)
        {
            ShopSync.Handler.RemoveShopStock(buy.Shop, item);
        }

        List<ulong> ids = items.Select(i => (ulong)i.ID).ToList();
        if (IsHousehold(manager, to) && buy.Home != null && !HomeRules.ShowsHere(buy.Home) && HomeLayer.AddToHiddenStore(buy.Home, to.ID, ids))
        {
            // A-18b: into the buyer's own home, which the host does not show now
        }
        else if (IsHousehold(manager, to))
        {
            foreach (Item item in items)
            {
                PutIn(manager, to, item, prompt: false);
            }
        }
        else
        {
            // The buyer's own inventory: its mirror (G-14) follows at once; its next inventory message says the same
            NetworkPlayerData record = NetworkPlayerSaveDataManager.Instance?.FindRecord(WorldActionService.UserIdOf(request.RequesterActor));
            if (record != null && record.HasInventory)
            {
                if (record.Inventory.Ids.TryGetValue(to.ID, out List<ulong> held))
                {
                    held.AddRange(ids.Where(id => !held.Contains(id)));
                }

                record.Inventory.Currency -= buy.Each * ids.Count;
            }
        }

        ShopBuy done = buy.Done(ids, to.ID);
        DecidedForOthers++;
        LastPurchase = $"sold here to {request.RequesterName}: {done}";
        Debug.Log($"[Shop] Sold to {request.RequesterName}: {done}.");
        return done.Serialize();
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        ShopBuy buy = ShopBuy.Deserialize(result.Data);
        bool mine = result.RequesterActor != 0 && result.RequesterActor == LocalActor;
        if (mine && s_TimedOut.TryGetValue(result.RequestID, out BuyContext late))
        {
            // The answer came after this game gave up on it: the host's decision stands
            s_TimedOut.Remove(result.RequestID);
            GrantedLate++;
            Debug.LogWarning($"[Shop] {buy}: the host's answer came after this game had given up on it; buying now.");
            DoGrant(buy, late.Panel);
        }

        if (result.DoneByActor == LocalActor || !TryGetManager(out GameInventoryManager manager))
        {
            return; // this game did it: the game's code (or Apply) took care of its stock and inventories
        }

        AreaState.ApplyItemRecords(buy.Records.Where(r => ShopSync.FindItem(r.ID) == null));
        List<Item> items = buy.Ids.Select(ShopSync.FindItem).Where(i => i != null).ToList();
        ShopStock stock = ShopSync.FindStock(buy.Shop);
        int fromStock = 0;
        foreach (Item item in items.Where(i => ShopSync.InStock(stock, i)))
        {
            stock.ShopInventory.Remove(item);
            fromStock++;
        }

        int intoHousehold = 0;
        GameInventory to = StorageMoveHandler.Find(manager, buy.To);
        if (IsHousehold(manager, to) && buy.Home != null && !HomeRules.ShowsHere(buy.Home))
        {
            // A-18b: a home this game does not show (its copy comes from the host when it shows it)
            HomeLayer.AddToHiddenStore(buy.Home, to.ID, items.Select(i => (ulong)i.ID));
        }
        else if (IsHousehold(manager, to))
        {
            foreach (Item item in items.Where(i => !to.Items.Contains(i)))
            {
                if (manager.TryGetInventory(item, out GameInventory other))
                {
                    if (!IsHousehold(manager, other))
                    {
                        Debug.LogWarning($"[Shop] {buy}: item {item.ID} is in this player's {other.ID} here; not put into the {to.ID} as well.");
                        continue;
                    }

                    other.Remove(item);
                }

                PutIn(manager, to, item, prompt: false);
                intoHousehold++;
            }
        }

        if (!mine)
        {
            AppliedFromOthers++;
            LastPurchase = $"applied ({(result.IsAuthorityOwn ? result.DoneByName : result.RequesterName)} bought): {buy}";
            Debug.Log($"[Shop] Applied here: {buy} ({(result.IsAuthorityOwn ? "by " + result.DoneByName : "bought by " + result.RequesterName)}); " +
                      $"{fromStock} out of this game's stock{(intoHousehold > 0 ? $", {intoHousehold} into the {to.ID}" : "")}.");
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        BuyContext context = requestContext as BuyContext;
        s_Pending.Remove(context);
        ShopBuy buy = ShopBuy.Deserialize(result.Data);
        DoGrant(buy, context?.Panel);
    }

    /// <summary>
    /// The buyer's half: the game's own purchase for the items the host sold (the coins, the items into their inventory with
    /// the "item gained" prompt, the game's records, the stock), through the open shop screen when it shows that shop; else
    /// the same with the game's calls.
    /// </summary>
    private static void DoGrant(ShopBuy buy, BuyUIPanel panel)
    {
        if (!TryGetManager(out GameInventoryManager manager))
        {
            return;
        }

        AreaState.ApplyItemRecords(buy.Records.Where(r => ShopSync.FindItem(r.ID) == null));
        List<Item> items = buy.Ids.Select(ShopSync.FindItem).Where(i => i != null && !manager.TryGetInventory(i, out _)).ToList();
        if (items.Count == 0)
        {
            Debug.LogWarning($"[Shop] {buy}: granted, but the items are not here or already in an inventory.");
            return;
        }

        GameInventory to = StorageMoveHandler.Find(manager, buy.To) ?? StorageMoveHandler.Find(manager, ShopSync.DefaultInventoryOf(items[0]));
        if (to == null)
        {
            Debug.LogWarning($"[Shop] {buy}: granted, but this game has no inventory {buy.To}.");
            return;
        }

        int cost = buy.Each * items.Count;
        int before = manager.PlayerCurrency;
        if (panel == null || !panel.isActiveAndEnabled || !string.Equals(panel.m_ShopID, buy.Shop, StringComparison.OrdinalIgnoreCase))
        {
            panel = ShopSync.OpenBuyPanel(buy.Shop);
        }

        if (panel != null && before >= cost && to.CanAdd(items))
        {
            s_Granting = true;
            try
            {
                panel.CompletePurchase(items.Count, new IndexItem(items), buy.Each);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Shop] {buy}: the game's purchase failed: {e}");
            }
            finally
            {
                s_Granting = false;
            }
        }

        // What the game's purchase did not do (no screen, not enough coins left, no room): with the game's calls
        List<Item> missing = items.Where(i => !to.Items.Contains(i)).ToList();
        bool paid = manager.PlayerCurrency <= before - cost;
        if (!paid)
        {
            int take = Math.Min(cost, Math.Max(0, manager.PlayerCurrency));
            if (take < cost)
            {
                Debug.LogWarning($"[Shop] {buy}: this player has {manager.PlayerCurrency} coins left for a price of {cost}; took {take}.");
            }

            manager.SubtractCurrency(take);
        }

        if (missing.Count > 0)
        {
            GrantedOutsideScreen++;
            ShopStock stock = ShopSync.FindStock(buy.Shop);
            foreach (Item item in missing)
            {
                if (ShopSync.InStock(stock, item))
                {
                    stock.ShopInventory.Remove(item);
                }

                PutIn(manager, to, item, prompt: true);
            }

            try
            {
                Singleton<LookUpManager>.Instance?.RecordItemsReceived(to, missing[0], missing.Count);
                if (Singleton<LookUpManager>.Instance != null &&
                    Singleton<LookUpManager>.Instance.TryGetLookUpTableOfType<ItemReferenceDataLookup>(out ItemReferenceDataLookup lookup))
                {
                    lookup.OnBuyableBought(missing[0].ItemType, buy.Shop);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Shop] {buy}: could not record the purchase in the game's lookups: {e.Message}");
            }
        }

        string ownHome = buy.Home ?? (!WorldActionService.InSharedWorld && HomeLayer.ShowsOther ? "" : null);
        if (ownHome != null && IsHousehold(manager, to))
        {
            // A-18b: into the buyer's own home (alone, showing another home: the host's own)
            HomeLayer.MoveIntoOwnHome(to, items.Where(i => to.Items.Contains(i)).ToList(), ownHome);
        }

        GrantedHere++;
        LastPurchase = $"bought after the host sold it: {buy}" + (missing.Count > 0 ? $" ({missing.Count} without the shop screen)" : "");
        Debug.Log($"[Shop] {LastPurchase}; coins {before} -> {manager.PlayerCurrency}.");
    }

    /// <summary>
    /// Into an inventory with the game's code: as a purchase (the "item gained" prompt and the item-added event), or quietly
    /// (another player's purchase into the household). An item that no longer fits goes in anyway, so nothing is lost.
    /// </summary>
    private static void PutIn(GameInventoryManager manager, GameInventory to, Item item, bool prompt)
    {
        if (prompt ? to.Add(item, showGainedItemPrompt: true) : to.AddFromTransfer(item))
        {
            return;
        }

        to.SetInventory(item);
        to.m_Items.Add(item);
        manager.InventoryChanged(to);
        Debug.LogWarning($"[Shop] {ShopSync.NameOf(item)} {item.ID} did not fit the {to.ID} any more; put in over its capacity so it is not lost.");
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        BuyContext context = requestContext as BuyContext;
        s_Pending.Remove(context);
        if (refusal.ReasonCode == WorldAction.Reasons.NoAnswer && context != null)
        {
            s_TimedOut[refusal.RequestID] = context; // a late answer still counts (ApplyResult)
        }

        RefusedHere++;
        LastRefusal = $"{(context != null ? context.Buy.ToString() : $"item {refusal.Target}")}: {refusal.ReasonCode} ({refusal.Reason}" +
                      (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        Debug.Log($"[Shop] This player's purchase was refused: {LastRefusal}.");
        ShopSync.PlayFailedSound();
        if (refusal.ReasonCode == WorldAction.Reasons.NoRoom)
        {
            BuyUIPanel panel = context?.Panel != null && context.Panel.isActiveAndEnabled ? context.Panel : null;
            panel?.m_FullBackpackWarningAlert?.ShowWarning();
        }
    }
}

/// <summary>
/// The shops' stock in a shared world (backlog A-04, BUG-63), a global action only the host announces: at a date change
/// every game's <c>ShopStockHandler</c> would roll its own stock with its own random draws and make its own items. Now only
/// the host does (a client skips the game's <c>OnNewDay</c> and its debug restock), and announces every shop's stock after
/// it (<see cref="ShopStockState"/>); every other game makes its stock match: the host's items under the host's IDs (made
/// from their records when missing), its prices, refresh date and days. The items of a replaced stock that nothing holds
/// are destroyed, on the host and on every copy (the game never destroys them). A joiner's stock is the host's save's.
/// </summary>
public sealed class ShopRestockHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.ShopStock;

    // Inside the host's OnNewDay or debug restock: the shops it restocked, announced together at the end
    private static bool s_Batch;
    private static readonly HashSet<string> s_Restocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> s_LastSent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    // ---- counts for the status
    public static int AnnouncedHere { get; private set; }
    public static int RestocksHere { get; private set; }
    public static int SkippedHere { get; private set; }
    public static int AppliedHere { get; private set; }
    public static int RestocksApplied { get; private set; }
    public static int ItemsMade { get; private set; }
    public static int ItemsMissing { get; private set; }
    public static int OldItemsDestroyed { get; private set; }
    public static string LastSkipped { get; private set; } = "";
    public static string LastApplied { get; private set; } = "";
    public static string LastAnnounced { get; private set; } = "";

    /// <summary>A client in a shared world: the stock is the host's, so the game's own date change (or debug restock) is skipped.</summary>
    public static bool SkipHere(string what)
    {
        if (!WorldActionService.InSharedWorld || WorldActionService.IsAuthorityFor(""))
        {
            return false;
        }

        SkippedHere++;
        LastSkipped = what;
        Debug.Log($"[Shop] Skipped this game's own {what}: the shops' stock is the host's.");
        return true;
    }

    public static void BeginBatch()
    {
        s_Batch = true;
        s_Restocked.Clear();
    }

    /// <summary>The host's date change or debug restock is over: every shop's stock to everyone.</summary>
    public static void EndBatch(string why)
    {
        if (!s_Batch)
        {
            return;
        }

        s_Batch = false;
        try
        {
            if (WorldActionService.InSharedWorld && WorldActionService.IsAuthorityFor(""))
            {
                // A night can raise the date change more than once: a shop already told as it is now is left out
                int shops = 0;
                int unchanged = 0;
                foreach (ShopStock stock in ShopSync.Stocks)
                {
                    string id = stock.ShopsDatabaseEntry.ShopID;
                    bool restocked = s_Restocked.Contains(id);
                    if (!restocked && s_LastSent.TryGetValue(id, out string last) && last == KeyOf(stock))
                    {
                        unchanged++;
                        continue;
                    }

                    Announce(stock, restocked);
                    shops++;
                }

                LastAnnounced = $"{why}: {shops} shop(s), {s_Restocked.Count} restocked" + (unchanged > 0 ? $", {unchanged} unchanged since last told" : "");
                Debug.Log($"[Shop] Told everyone the stock after the {LastAnnounced}.");
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[Shop] Could not announce the shops' stock after the {why}: {e}");
        }
        finally
        {
            s_Restocked.Clear();
        }
    }

    /// <summary>What the host last told everyone of a shop: its fingerprint and refresh date.</summary>
    private static string KeyOf(ShopStock stock) => ShopSync.Fingerprint(stock) + "|" + stock.m_LastRefreshDate;

    private static void Announce(ShopStock stock, bool restocked)
    {
        ShopStockState state = ShopStockState.From(stock, restocked);
        s_LastSent[state.Shop] = KeyOf(stock);
        AnnouncedHere++;
        WorldActionService.Announce(WorldActionKind.ShopStock, "", ShopSync.AreaName, ShopSync.TargetOf(state.Shop), state.Serialize());
    }

    /// <summary>Prefix of <c>ShopStock.RefreshStock</c>: on the host in a shared world, the stock it is about to replace.</summary>
    public static List<Item> BeforeRefresh(ShopStock stock)
    {
        return stock?.ShopInventory != null && WorldActionService.InSharedWorld && WorldActionService.IsAuthorityFor("")
            ? stock.ShopInventory.Where(i => i != null).ToList()
            : null;
    }

    /// <summary>
    /// Postfix of <c>ShopStock.RefreshStock</c> on the host in a shared world: the old stock's items nothing holds are
    /// destroyed, and the shop is announced (with the others at the end of a date change).
    /// </summary>
    public static void AfterRefresh(ShopStock stock, List<Item> old)
    {
        if (old == null || stock?.ShopsDatabaseEntry == null)
        {
            return;
        }

        try
        {
            RestocksHere++;
            HashSet<Item> now = new HashSet<Item>(stock.ShopInventory);
            int destroyed = ShopSync.DestroyUnheld(old.Where(i => !now.Contains(i)));
            OldItemsDestroyed += destroyed;
            if (s_Batch)
            {
                s_Restocked.Add(stock.ShopsDatabaseEntry.ShopID);
            }
            else
            {
                Announce(stock, restocked: true);
            }

            if (Configs.Debug_TraceLogging)
            {
                Debug.Log($"[Shop] Restocked {stock.ShopsDatabaseEntry.ShopID}: {stock.ShopInventory.Count} item(s); {destroyed} of the old stock's destroyed.");
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[Shop] After the restock of {stock.ShopsDatabaseEntry.ShopID}: {e}");
        }
    }

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = WorldAction.Reasons.NotAllowed;
        return "a shop's stock is announced by the host, never asked for";
    }

    public byte[] Apply(WorldAction request) => Array.Empty<byte>();

    public void ApplyResult(WorldAction result)
    {
        if (WorldActionService.IsAuthorityFor(""))
        {
            return; // the host's own (or no longer a shared world)
        }

        ShopStockHandler handler = ShopSync.Handler;
        if (handler == null)
        {
            return;
        }

        ShopStockState state;
        try
        {
            state = ShopStockState.Deserialize(result.Data);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Shop] Could not read the host's stock: {e.Message}");
            return;
        }

        ShopStock stock = ShopSync.FindStock(state.Shop);
        if (stock == null)
        {
            ShopsDatabase.ShopsDatabaseEntry entry = handler.GetDatabaseEntry(state.Shop);
            if (entry == null)
            {
                Debug.LogWarning($"[Shop] The host's stock names a shop this game does not know: {state.Shop}.");
                return;
            }

            stock = new ShopStock(entry, handler.GetShopStockEntries(entry.ShopOwnerID), new List<ShopStockValue>(), new ItemStore(), 0, "unset");
            handler.m_ShopStocks.Add(stock);
        }

        AreaState.ApplyResult made = AreaState.ApplyItemRecords(state.Records.Where(r => !string.IsNullOrEmpty(r.Type) && ShopSync.FindItem(r.ID) == null));
        ItemsMade += made.Created;

        List<Item> items = state.Stock.Select(ShopSync.FindItem).Where(i => i != null).ToList();
        int missing = state.Stock.Count - items.Count;
        ItemsMissing += missing;
        List<Item> old = stock.ShopInventory.Where(i => i != null).ToList();
        bool same = old.Select(i => (ulong)i.ID).SequenceEqual(items.Select(i => (ulong)i.ID));
        if (!same)
        {
            stock.ShopInventory.Clear();
            stock.ShopInventory.AddRange(items);
        }

        stock.StockStockValues.Clear();
        stock.StockStockValues.AddRange(state.Prices.Select(p => new ShopStockValue(ItemID.Create(p.id), p.value)));
        stock.CurrentStockDaysActive = state.DaysActive;
        stock.m_LastRefreshDate = state.LastRefreshDate;

        HashSet<Item> now = new HashSet<Item>(items);
        int destroyed = same ? 0 : ShopSync.DestroyUnheld(old.Where(i => !now.Contains(i)));
        OldItemsDestroyed += destroyed;
        if (state.Restocked && !same)
        {
            RestocksApplied++;
            try
            {
                stock.UpdateBadges(); // the game's "new" badges for goods this player has not discovered
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Shop] {state.Shop}: could not set the new-goods badges: {e.Message}");
            }
        }

        AppliedHere++;
        LastApplied = $"{state} from {result.DoneByName}" + (made.Created > 0 ? $", {made.Created} item(s) made" : "") +
                      (destroyed > 0 ? $", {destroyed} of the old stock destroyed" : "") + (missing > 0 ? $", {missing} missing" : "") +
                      (same ? ", items unchanged" : "");
        if (Configs.Debug_TraceLogging || state.Restocked)
        {
            Debug.Log($"[Shop] Took the host's stock: {LastApplied}.");
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
    }
}
