using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using RealtimeService.Scripts;
using TotS.Items;
using UnityEngine;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>Gifts between players (G-16): <c>multiplayer_give</c> and the status's <c>worldActions.gifts</c>.</summary>
internal static partial class ControlTools
{
    private static void RegisterGifts(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "give",
            "Give items from this game's backpack to another player in the room (G-16), as the backpack screen's give does: the first count " +
            "items of that name in the backpack. The host decides every gift: the giver must hold the items (the host's mirror of a client's " +
            "backpack) and the receiver must have room; the items keep their IDs. On the host it is given at once; a client holds the items " +
            "out of its backpack and asks the host, then waits up to wait seconds for the answer (multiplayer_status worldActions.gifts has " +
            "every attempt's outcome). Fewer than count in the backpack is refused here, unless unchecked: then the missing ones are sent as " +
            "item IDs this game does not hold, so the host's own check refuses the gift. at / delay: give at that wall-clock moment (test " +
            "aid, with multiplayer_test_send_inventory on the receiver). staleMessage: a client sends its inventory again right after asking, " +
            "a message that cannot show the host's answer (test aid: the host must still keep the given items out of its record).",
            (Func<string, Task<string>>)GiveTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"item\": {\"type\": \"string\", \"description\": \"Name to match (e.g. Carrot; case and spaces ignored).\"}, " +
            "\"count\": {\"type\": \"number\", \"description\": \"How many (default 1).\"}, " +
            "\"to\": {\"type\": \"string\", \"description\": \"The receiver: room name, user ID or actor number. Default: the only other player, else the nearest.\"}, " +
            "\"unchecked\": {\"type\": \"boolean\", \"description\": \"Test aid: send the gift even when the backpack holds fewer than count.\"}, " +
            "\"staleMessage\": {\"type\": \"boolean\", \"description\": \"Test aid (a client): send this player's inventory again right after asking.\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When to give: Unix time in milliseconds (UTC), at most 15 s ahead. Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now to give (when at is not given).\"}, " +
            "\"wait\": {\"type\": \"number\", \"description\": \"Seconds to wait for the host's answer (default 3, at most 20).\"}}, \"required\": [\"item\"]}");

        Add(addTool, "test_send_inventory",
            "TEST AID (G-16): a client sends its inventory to the host (G-14's message) at a set wall-clock moment, whatever its own poll " +
            "would wait for. With multiplayer_give at the same moment on the giver, the receiver's message leaves before the gift reaches it " +
            "and arrives after the host decided it: the host must still keep the gift in the receiver's record (worldActions.gifts.overlaidItems). " +
            "Answers at once; the outcome is in worldActions.gifts.testSends.",
            (Func<string, string>)TestSendInventoryTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"at\": {\"type\": \"number\", \"description\": \"When: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when at is not given).\"}}}");
    }

    private sealed class TestSend
    {
        public long FiresAtMs;
        public long FiredAtMs;
        public string Outcome = "scheduled";
    }

    private static readonly List<TestSend> s_TestSends = new List<TestSend>();

    private static long FiresAt(JObject args, double maxAheadSeconds)
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long at = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        if (at - nowMs > maxAheadSeconds * 1000.0)
        {
            throw new ArgumentException($"at most {maxAheadSeconds:0} s ahead");
        }

        return at;
    }

    private static string TestSendInventoryTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (WorldActionService.LocalIsHost || !WorldActionService.InSharedWorld)
        {
            throw new InvalidOperationException("only a client in a shared world sends its inventory to the host");
        }

        TestSend test = new TestSend { FiresAtMs = FiresAt(args, 60) };
        s_TestSends.Add(test);
        if (s_TestSends.Count > 10)
        {
            s_TestSends.RemoveAt(0);
        }

        RunTestSend(test).Forget();
        return Json(new { firesAtMs = test.FiresAtMs, inMs = test.FiresAtMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
    }

    private static async UniTaskVoid RunTestSend(TestSend test)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= test.FiresAtMs);
        test.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int before = PlayerInventoryService.Local?.Counter ?? 0;
        PlayerInventoryService.SendNow();
        int after = PlayerInventoryService.Local?.Counter ?? 0;
        test.Outcome = after > before ? $"sent #{after} (gifts seen {GiftHandler.GiftsSeen})" : "not sent (not a synced client)";
    }

    /// <summary>Gifts (G-16), for multiplayer_status worldActions.</summary>
    private static object GiftReport()
    {
        (IPlayer player, float distance)? near = GiftHandler.NearestPlayer(GiftHandler.GiveRange);
        return new
        {
            asked = GiftHandler.Asked,
            given = GiftHandler.GivenHere,
            received = GiftHandler.ReceivedHere,
            refused = GiftHandler.RefusedHere,
            decidedOnHost = GiftHandler.DecidedOnHost,
            // The host: item IDs put right in a client's record because its message was sent before it applied a gift
            overlaidItems = GiftHandler.OverlaidItems,
            // Items put into a backpack over its capacity so they were not lost (should stay 0)
            forcedIn = GiftHandler.ForcedIn,
            giftsSeen = GiftHandler.GiftsSeen,
            lastGift = GiftHandler.LastGift,
            lastRefusal = GiftHandler.LastRefusal,
            // A client: items held out of its backpack for gifts the host has not answered yet
            heldForGifts = GiftHandler.EscrowIds.ToList(),
            // The host: gifts some client's inventory messages do not show yet
            ledger = GiftHandler.LedgerReport().ToList(),
            // Whom the backpack screen would give to now
            nearest = near == null ? null : new { player = near.Value.player.Name, distance = R(near.Value.distance), range = GiftHandler.GiveRange },
            backpackScreen = BackpackInventoryScreen_Patches.LastScreenGive,
            testSends = s_TestSends.Select(t => new { firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, outcome = t.Outcome }).ToList(),
            attempts = GiftHandler.Attempts.Select(a => new
            {
                via = a.Via, item = a.Item, count = a.Count, to = a.To, ids = a.Ids, number = a.Number, outcome = a.Outcome,
                answeredAfter = a.AnsweredAt < 0 ? (float?)null : R(a.AnsweredAt - a.AskedAt),
            }).ToList(),
        };
    }

    private static IPlayer FindReceiver(string to)
    {
        List<IPlayer> others = ServerHost.Players(WorldActionService.PlayersInRoom()).Where(p => !p.IsLocal).ToList(); // 6.9: not the server
        if (string.IsNullOrEmpty(to))
        {
            if (others.Count == 1)
            {
                return others[0];
            }

            return GiftHandler.NearestPlayer(float.MaxValue)?.player ?? throw new ArgumentException($"{others.Count} other players in the room: say which (to)");
        }

        IPlayer match = others.FirstOrDefault(p => string.Equals(p.UserID, to, StringComparison.OrdinalIgnoreCase)) ??
                        others.FirstOrDefault(p => int.TryParse(to, out int actor) && p.ActorID == actor) ??
                        others.FirstOrDefault(p => string.Equals(p.Name, to, StringComparison.OrdinalIgnoreCase)) ??
                        others.FirstOrDefault(p => Simplify(p.Name).Contains(Simplify(to)));
        return match ?? throw new ArgumentException($"no other player '{to}' in the room (there are: {string.Join(", ", others.Select(p => $"{p.Name} #{p.ActorID}"))})");
    }

    private static async Task<string> GiveTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string name = Str(args, "item") ?? throw new ArgumentException("give item: the name of the items to give");
        int count = args["count"] != null ? Math.Max(1, (int)args["count"]) : 1;
        bool unchecked_ = args["unchecked"] != null && (bool)args["unchecked"];
        float wait = Mathf.Clamp(args["wait"] != null ? (float)args["wait"] : 3f, 0f, 20f);
        bool staleMessage = args["staleMessage"] != null && (bool)args["staleMessage"];
        long firesAt = FiresAt(args, 15);
        if (firesAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
        {
            await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= firesAt);
        }

        long firedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!WorldActionService.InSharedWorld)
        {
            throw new InvalidOperationException("not in a shared world (no other player in the room, or not synced yet)");
        }

        if (!GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager == null)
        {
            throw new InvalidOperationException("no world loaded");
        }

        IPlayer receiver = FindReceiver(Str(args, "to"));
        string match = Simplify(name);
        List<Item> items = manager.Backpack.Items.Where(i => i?.ItemType != null && (Simplify(i.ItemType.name).Contains(match) || Simplify(GiftHandler.NameOf(i)).Contains(match)))
            .Take(count).ToList();
        if (items.Count < count && !unchecked_)
        {
            throw new InvalidOperationException($"the backpack holds {items.Count} {name}, fewer than {count}: refused here (unchecked: true sends it to the host anyway)");
        }

        // Test aid: the missing ones as item IDs nobody holds, so the host's check refuses it
        List<ulong> notMine = Enumerable.Range(0, count - items.Count).Select(k => 0xFFFF_FFFF_0000_0000UL + (ulong)k).ToList();
        if (items.Count == 0 && notMine.Count == 0)
        {
            throw new InvalidOperationException($"no {name} in the backpack");
        }

        string refusal = GiftHandler.Give(items, receiver, "multiplayer_give", out GiftHandler.Attempt attempt, notMine, staleMessage);
        float until = Time.realtimeSinceStartup + wait;
        while (refusal == null && attempt.AnsweredAt < 0f && Time.realtimeSinceStartup < until)
        {
            await UniTask.Yield();
        }

        return Json(new
        {
            to = new { name = receiver.Name, actor = receiver.ActorID, userId = receiver.UserID },
            firedAtMs = firedAt,
            item = attempt.Item,
            count = attempt.Count,
            ids = attempt.Ids,
            refusedHere = refusal,
            answered = attempt.AnsweredAt >= 0f,
            answeredAfter = attempt.AnsweredAt < 0f ? (float?)null : R(attempt.AnsweredAt - attempt.AskedAt),
            number = attempt.Number,
            outcome = attempt.Outcome,
            backpack = manager.Backpack.Items.Where(i => i?.ItemType != null).GroupBy(i => i.ItemType.name).ToDictionary(g => g.Key, g => g.Count()),
        });
    }
}
