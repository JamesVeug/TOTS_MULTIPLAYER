using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Items;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>World actions (G-13): the status's <c>worldActions</c>, and a test aid that picks a forageable at a set moment.</summary>
internal static partial class ControlTools
{
    private sealed class TestPick
    {
        public ulong Id;
        public string Name;
        public long FiresAtMs;
        public long FiredAtMs;
        public string Outcome = "scheduled";
    }

    private static readonly List<TestPick> s_TestPicks = new List<TestPick>();

    private static void RegisterWorldActions(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_pick",
            "TEST AID (G-13): pick one forageable with the game's own pick (ForageableItem.Interact, what Use runs once the game allows the " +
            "pick), now or at a set wall-clock moment, so two games can pick the same plant at once. In a shared world the game that " +
            "decides the plant's area picks it and tells everyone; any other game asks that authority and gets the item only if its " +
            "request is the first (multiplayer_status worldActions shows the round and the outcome). The forageable: itemId, or the " +
            "nearest harvestable one whose name matches item within radius of the point (default: this game's hobbit). list: only list " +
            "the harvestable forageables near the point, with their item IDs and areas (picks nothing). Answers at once.",
            (Func<string, string>)TestPickTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"itemId\": {\"type\": \"number\", \"description\": \"The forageable's item ID (from list).\"}, " +
            "\"item\": {\"type\": \"string\", \"description\": \"Name to match (e.g. Hedge Mustard; case and spaces ignored).\"}, " +
            "\"x\": {\"type\": \"number\"}, \"z\": {\"type\": \"number\"}, " +
            "\"radius\": {\"type\": \"number\", \"description\": \"Metres around the point (default 15).\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When to pick: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now to pick (when at is not given).\"}, " +
            "\"list\": {\"type\": \"boolean\", \"description\": \"List the harvestable forageables near the point instead of picking.\"}}}");

        RegisterStorage(addTool);
        RegisterGifts(addTool);
        RegisterDecor(addTool);
        RegisterShops(addTool);
        RegisterStyling(addTool);
        RegisterCooking(addTool);
        RegisterFishing(addTool);
        RegisterProgress(addTool);
        RegisterNpcs(addTool);
        RegisterSharedMeals(addTool);
        RegisterQuests(addTool);
        RegisterFestivals(addTool);
    }

    /// <summary>World actions (G-13), for multiplayer_status.</summary>
    private static object WorldActionReport()
    {
        WorldActionService service = WorldActionService.Local;
        if (service == null)
        {
            return null;
        }

        float now = Time.realtimeSinceStartup;
        int count = service.EventLog.Count;
        return new
        {
            shared = WorldActionService.InSharedWorld,
            requestTimeoutSeconds = WorldActionService.RequestTimeoutSeconds,
            routeWaitSeconds = WorldActionService.RouteWaitSeconds,
            // The delay test aid (multiplayer_test_delay)
            testDelay = PacketDelay.Report(),
            // Requests this game sent and has no answer for yet
            pending = service.PendingRequests.Values.Select(p => new { request = p.Action.ToString(), seconds = R(now - p.SentAt) }).ToList(),
            // The host: requests held until an authority can decide them
            heldOnHost = service.WaitingCount,
            // An owner: areas frozen because the host is taking them over (their actions go through the host)
            frozen = service.FrozenAreas.Keys.ToList(),
            counts = new
            {
                requestsSent = service.RequestsSent,
                granted = service.Granted,
                refusalsReceived = service.RefusalsReceived,
                timedOut = service.TimedOut,
                // BUG-89: answers that came after the timeout; given late by the handlers that can; refusals that came late; given-up requests still remembered
                lateResults = service.LateResults,
                grantedLate = service.GrantedLate,
                lateRefusals = service.LateRefusals,
                gaveUpWaiting = service.GaveUpCount,
                grantedLateByKind = new { storage = StorageMoveHandler.GrantedLate, foraging = ForagePickHandler.GrantedLate, harvest = GardenHarvestHandler.GrantedLate, decorTake = DecorTakeHandler.GrantedLate, npcTalk = NpcTalkHandler.GrantedLate },
                announced = service.Announced,
                requestsReceived = service.RequestsReceived,
                decided = service.Decided,
                refusedHere = service.RefusedHere,
                passedToOwner = service.Forwarded,
                heldForAuthority = service.HeldForAuthority,
                bouncedByOwner = service.Bounced,
                resultsApplied = service.ResultsApplied,
                freezes = service.Freezes,
                longestAnswerSeconds = R(service.LongestAnswerSeconds),
            },
            foraging = new
            {
                requested = ForagePickHandler.Requested,
                granted = ForagePickHandler.GrantedHere,
                refused = ForagePickHandler.RefusedHere,
                announcedAsAuthority = ForagePickHandler.AnnouncedHere,
                lastRefusal = ForagePickHandler.LastRefusal,
            },
            storage = StorageReport(),
            gifts = GiftReport(),
            garden = GardenReport(),
            decor = DecorReport(),
            shops = ShopReport(),
            styling = StylingReport(),
            cooking = CookingReport(),
            fishing = FishingReport(),
            unlocks = UnlocksRoundReport(),
            villagePoints = VillagePointsRoundReport(),
            friendship = FriendshipRoundReport(),
            npcTalk = NpcTalkReport(),
            sharedMeal = SharedMealRoundReport(),
            quests = Safe(QuestSync.Report),
            taleLetters = TaleLettersReport(),
            toolsAndRecipes = ToolsAndRecipesReport(),
            testPicks = s_TestPicks.Select(t => new { itemId = t.Id, name = t.Name, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, outcome = t.Outcome }).ToList(),
            // The last lines of the round's log, oldest first, with their age in seconds
            log = service.EventLog.Skip(Math.Max(0, count - 30)).Select(d => $"-{now - d.At:0.0}s {d.Text}").ToList(),
        };
    }

    /// <summary>Gardening (G-17), for multiplayer_status worldActions.</summary>
    private static object GardenReport() => new
    {
        planting = new
        {
            requested = GardenPlantHandler.Requested,
            granted = GardenPlantHandler.GrantedHere,
            refused = GardenPlantHandler.RefusedHere,
            announcedAsAuthority = GardenPlantHandler.AnnouncedHere,
            decidedForOthers = GardenPlantHandler.DecidedForOthers,
            shownFromOthers = GardenPlantHandler.ShownFromOthers,
            lastRefusal = GardenPlantHandler.LastRefusal,
        },
        watering = new
        {
            requested = GardenWaterHandler.Requested,
            amountRequested = R(GardenWaterHandler.AmountRequested),
            unsent = R(GardenWaterHandler.Unsent),
            granted = GardenWaterHandler.GrantedHere,
            refused = GardenWaterHandler.RefusedHere,
            announcedAsAuthority = GardenWaterHandler.AnnouncedHere,
            decidedForOthers = GardenWaterHandler.DecidedForOthers,
            appliedFromOthers = GardenWaterHandler.AppliedFromOthers,
            lastRefusal = GardenWaterHandler.LastRefusal,
        },
        harvesting = new
        {
            requested = GardenHarvestHandler.Requested,
            granted = GardenHarvestHandler.GrantedHere,
            refused = GardenHarvestHandler.RefusedHere,
            announcedAsAuthority = GardenHarvestHandler.AnnouncedHere,
            decidedForOthers = GardenHarvestHandler.DecidedForOthers,
            lastRefusal = GardenHarvestHandler.LastRefusal,
        },
        days = new
        {
            announcedAsAuthority = GardenDayHandler.AnnouncedHere,
            appliedFromOthers = GardenDayHandler.AppliedFromOthers,
            // Beds shown here whose day this game skipped: another game decides their area
            skippedHere = GardenDayHandler.SkippedHere,
            lastApplied = GardenDayHandler.LastApplied,
        },
    };

    private static float R(float value) => (float)Math.Round(value, 2);

    private static string Simplify(string text) => new string((text ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static string TestPickTool(string argsJson)
    {
        JObject args = Args(argsJson);
        Vector3 point;
        if (args["x"] != null && args["z"] != null)
        {
            point = new Vector3((float)args["x"], 0f, (float)args["z"]);
        }
        else if (TotS.PlayerManager.TryGetActivePlayer(out TotS.Player hobbit) && hobbit != null)
        {
            point = hobbit.transform.position;
        }
        else
        {
            throw new InvalidOperationException("no hobbit in the world: give x and z");
        }

        float radius = args["radius"] != null ? (float)args["radius"] : 15f;
        string match = Simplify(Str(args, "item"));
        List<(ForageableItem forageable, Item item, float distance)> candidates = new List<(ForageableItem, Item, float)>();
        foreach (ForageableItem forageable in Object.FindObjectsOfType<ForageableItem>())
        {
            Item item = forageable.ItemComponent != null ? forageable.ItemComponent.Item : null;
            ForageableAspect.Instance aspect = item?.GetAspect<ForageableAspect.Instance>();
            if (aspect == null || !aspect.IsHarvestable())
            {
                continue;
            }

            Vector3 at = forageable.transform.position;
            float distance = new Vector2(at.x - point.x, at.z - point.z).magnitude;
            if (distance > radius)
            {
                continue;
            }

            string name = ForagePickHandler.NameOf(item);
            if (match.Length > 0 && !Simplify(name).Contains(match) && !Simplify(item.ItemType != null ? item.ItemType.name : "").Contains(match))
            {
                continue;
            }

            candidates.Add((forageable, item, distance));
        }

        candidates.Sort((a, b) => a.distance.CompareTo(b.distance));
        if (Bool(args, "list"))
        {
            return Json(new
            {
                point = new { x = R(point.x), z = R(point.z) },
                radius,
                forageables = candidates.Select(c => Describe(c.forageable, c.item, c.distance)).ToList(),
            });
        }

        (ForageableItem forageable, Item item, float distance) chosen;
        if (args["itemId"] != null)
        {
            ulong id = (ulong)args["itemId"];
            Item item = ForagePickHandler.FindItem(id) ?? throw new ArgumentException($"no item {id} in this game");
            ForageableItem forageable = item.ContextGameObject != null ? item.ContextGameObject.GetComponentInChildren<ForageableItem>() : null;
            if (forageable == null)
            {
                throw new InvalidOperationException($"item {id} ({ForagePickHandler.NameOf(item)}) is not a forageable shown in the world here");
            }

            chosen = (forageable, item, 0f);
        }
        else if (candidates.Count > 0)
        {
            chosen = candidates[0];
        }
        else
        {
            throw new InvalidOperationException($"no harvestable forageable{(match.Length > 0 ? " matching " + Str(args, "item") : "")} within {radius:0} m");
        }

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestPick pick = new TestPick { Id = chosen.item.ID, Name = ForagePickHandler.NameOf(chosen.item), FiresAtMs = firesAt };
        s_TestPicks.Add(pick);
        if (s_TestPicks.Count > 10)
        {
            s_TestPicks.RemoveAt(0);
        }

        RunTestPick(chosen.forageable, pick).Forget();
        return Json(new
        {
            scheduled = Describe(chosen.forageable, chosen.item, chosen.distance),
            firesAtMs = firesAt,
            inMs = firesAt - nowMs,
        });
    }

    private static async UniTaskVoid RunTestPick(ForageableItem forageable, TestPick pick)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= pick.FiresAtMs);
        pick.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Item item = ForagePickHandler.FindItem(pick.Id);
        if (forageable == null || item == null)
        {
            pick.Outcome = "gone before it fired";
            return;
        }

        try
        {
            forageable.Interact(null);
            Item after = ForagePickHandler.FindItem(pick.Id);
            bool harvestable = after?.GetAspect<ForageableAspect.Instance>()?.IsHarvestable() ?? false;
            pick.Outcome = after == null || !harvestable
                ? "picked here (this game decides the area)"
                : WorldActionService.HasPending(WorldActionKind.ForagePick, pick.Id)
                    ? "asked the area's authority (see worldActions)"
                    : "nothing happened (no room?)";
        }
        catch (Exception e)
        {
            pick.Outcome = "failed: " + e.Message;
        }
    }

    private static object Describe(ForageableItem forageable, Item item, float distance)
    {
        WorldActionService.TryGetArea(forageable.gameObject, out string key, out string area);
        Vector3 at = forageable.transform.position;
        return new
        {
            itemId = (ulong)item.ID,
            name = ForagePickHandler.NameOf(item),
            position = new { x = R(at.x), y = R(at.y), z = R(at.z) },
            distance = R(distance),
            area,
            decidedHere = key != null && WorldActionService.IsAuthorityFor(key),
            destroyOnHarvest = item.GetAspect<ForageableAspect.Instance>()?.DestroyOnHarvest(),
        };
    }
}
