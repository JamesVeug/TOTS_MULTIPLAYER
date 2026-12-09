using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Items;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>Decorating (G-18): the status's <c>worldActions.decor</c>, and a test aid that takes an item into the hand at a set moment.</summary>
internal static partial class ControlTools
{
    private sealed class TestDecorTake
    {
        public string Item;
        public string Inventory;
        public long FiresAtMs;
        public long FiredAtMs;
        public ulong Id;
        public string Outcome = "scheduled";
    }

    private static readonly List<TestDecorTake> s_TestDecorTakes = new List<TestDecorTake>();

    private static void RegisterDecor(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_decor_take",
            "TEST AID (G-18): in decorate mode, take the first item of that name out of a household inventory into the hand with the game's own " +
            "DecorationUtils.UnstashAndDecorate (what the storage page's pick runs), now or at a set wall-clock moment, so two games can take the " +
            "same item at once. In a shared world the host decides: on the host it comes into the hand and is announced; a client asks the host " +
            "and takes nothing until the answer (multiplayer_status worldActions.decor shows the outcome). Answers at once.",
            (Func<string, string>)TestDecorTakeTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"item\": {\"type\": \"string\", \"description\": \"Name to match (e.g. Chair; case and spaces ignored).\"}, " +
            "\"inventory\": {\"type\": \"string\", \"description\": \"The household inventory (default Storage).\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when at is not given).\"}}, \"required\": [\"item\"]}");
    }

    /// <summary>Decorating (G-18), for multiplayer_status worldActions.</summary>
    private static object DecorReport() => new
    {
        take = new
        {
            requested = DecorTakeHandler.Requested,
            granted = DecorTakeHandler.GrantedHere,
            givenBack = DecorTakeHandler.GivenBack,
            refused = DecorTakeHandler.RefusedHere,
            announcedAsHost = DecorTakeHandler.AnnouncedHere,
            decidedForOthers = DecorTakeHandler.DecidedForOthers,
            appliedFromOthers = DecorTakeHandler.AppliedFromOthers,
        },
        place = new
        {
            requested = DecorPlaceHandler.Requested,
            granted = DecorPlaceHandler.GrantedHere,
            refused = DecorPlaceHandler.RefusedHere,
            announcedAsAuthority = DecorPlaceHandler.AnnouncedHere,
            decidedForOthers = DecorPlaceHandler.DecidedForOthers,
            shownFromOthers = DecorPlaceHandler.ShownFromOthers,
            // Another player's placement of an item this player was moving: left in the hand
            keptInHand = DecorPlaceHandler.KeptInHand,
        },
        stash = new
        {
            requested = DecorStashHandler.Requested,
            granted = DecorStashHandler.GrantedHere,
            refused = DecorStashHandler.RefusedHere,
            announcedAsHost = DecorStashHandler.AnnouncedHere,
            decidedForOthers = DecorStashHandler.DecidedForOthers,
            appliedFromOthers = DecorStashHandler.AppliedFromOthers,
        },
        chainsSkipped = DecorSync.ChainsSkipped,
        movesEnded = DecorSync.MovesEnded,
        returnedForLeavers = DecorSync.ReturnedForLeavers,
        lastAction = DecorSync.LastAction,
        lastRefusal = DecorSync.LastRefusal,
        // Items in a player's hand (taken out of a household inventory, not placed yet), by the take results
        hands = DecorSync.Hands.Select(p => new { id = p.Key, name = DecorSync.NameOf(DecorSync.FindItem(p.Key)), actor = p.Value.Actor, from = p.Value.Inventory }).ToList(),
        // This game's moving placeable, if any
        moving = DecorSync.LocalMoving() is Placeable moving && moving.Item != null ? new { id = (ulong)moving.Item.ID, name = DecorSync.NameOf(moving.Item) } : null,
        // Where this game has every item a decorating result named, against the last decided place
        items = DecorItemsReport(DecorSync.KnownIds),
        tests = s_TestDecorTakes.Select(t => new { item = t.Item, inventory = t.Inventory, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, id = t.Id, outcome = t.Outcome }).ToList(),
    };

    /// <summary>
    /// Where this game has every item a decorating result named: shown at a place (position, yaw, parent), in an inventory,
    /// or nowhere; with the last decided place, to compare games.
    /// </summary>
    private static object DecorItemsReport(IEnumerable<ulong> ids)
    {
        return ids.Distinct().Select(id =>
        {
            Item item = DecorSync.FindItem(id);
            Placeable placeable = DecorSync.PlaceableOf(item);
            GameInventory inventory = DecorSync.InventoryOf(item);
            DecorWhere now = placeable != null ? DecorSync.WhereNow(placeable) : null;
            DecorWhere decided = DecorSync.LastKnown(id);
            return new
            {
                id,
                name = item != null ? DecorSync.NameOf(item) : null,
                here = item == null ? "no such item" : now != null ? "world" : inventory != null ? inventory.ID : "nowhere",
                position = now != null ? new[] { R(now.Position.x), R(now.Position.y), R(now.Position.z) } : null,
                yaw = now != null ? R(now.Rotation.eulerAngles.y) : (float?)null,
                parent = now?.ParentId,
                display = now?.Display,
                decided = decided?.ToString(),
                matchesDecided = decided == null ? (bool?)null : decided.Kind switch
                {
                    DecorWhere.Place.World => placeable != null && DecorSync.IsAt(placeable, decided),
                    DecorWhere.Place.Stored => inventory != null && inventory.ID == decided.Inventory,
                    _ => placeable == null && inventory == null || decided.Actor == DecorSync.LocalActor,
                },
            };
        }).ToList();
    }

    private static string TestDecorTakeTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string item = Str(args, "item") ?? throw new ArgumentException("give item: the name of the item to take");
        if (!GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager == null)
        {
            throw new InvalidOperationException("no world loaded");
        }

        string inventoryId = Str(args, "inventory") ?? GameInventoryManager.kStorageInventoryID;
        GameInventory inventory = StorageMoveHandler.Find(manager, inventoryId) ?? throw new ArgumentException($"no inventory {inventoryId}");
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestDecorTake test = new TestDecorTake { Item = item, Inventory = inventory.ID, FiresAtMs = firesAt };
        s_TestDecorTakes.Add(test);
        if (s_TestDecorTakes.Count > 10)
        {
            s_TestDecorTakes.RemoveAt(0);
        }

        RunTestDecorTake(test).Forget();
        return Json(new { scheduled = new { test.Item, test.Inventory }, firesAtMs = firesAt, inMs = firesAt - nowMs });
    }

    private static async UniTaskVoid RunTestDecorTake(TestDecorTake test)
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

            GameInventory inventory = StorageMoveHandler.Find(manager, test.Inventory);
            string match = Simplify(test.Item);
            Item item = inventory?.Items.FirstOrDefault(i => i?.ItemType != null && Simplify(i.ItemType.name + " " + DecorSync.NameOf(i)).Contains(match));
            if (item == null)
            {
                test.Outcome = $"no {test.Item} in the {test.Inventory} when it fired";
                return;
            }

            test.Id = item.ID;
            bool inHand = DecorationUtils.UnstashAndDecorate(item, inventory, out _);
            test.Outcome = inHand
                ? "taken into the hand here (this game decides the household)"
                : WorldActionService.HasPending(WorldActionKind.DecorTake, item.ID)
                    ? "asked the host (see worldActions.decor)"
                    : "nothing taken (not in decorate mode?)";
        }
        catch (Exception e)
        {
            test.Outcome = "failed: " + e.Message;
        }
    }
}
