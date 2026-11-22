using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Fishing;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Fishing (A-07): <c>multiplayer_fishing</c> (every loaded location's shadows with a fingerprint, to compare two games), the
/// status's <c>worldActions.fishing</c>, and a test aid that claims or releases a shadow at a set moment.
/// </summary>
internal static partial class ControlTools
{
    private sealed class TestFish
    {
        public string Op;
        public string Key;
        public long FiresAtMs;
        public long FiredAtMs;
        public string Outcome = "scheduled";
    }

    private static readonly List<TestFish> s_TestFish = new List<TestFish>();

    private static void RegisterFishing(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "fishing",
            "The fishing spots (A-07): every fishing location this game has loaded, with its area, whether this game decides it, its " +
            "catch count this day period and caps, and its fish shadows (key, fish, quality, weight, behaviour, who holds it, place and " +
            "the point it swims to), with a fingerprint of the count and the shadows' fish (equal on two games = the same spots; places " +
            "are not in it). In a shared world the area's authority runs a location's shadows and every other game mirrors them. Also " +
            "this game's fishing counters and the rod's state. location: only that location (its ID, or part of it). shadows: false to " +
            "leave the shadow lists out. Read only.",
            (Func<string, string>)FishingTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"location\": {\"type\": \"string\", \"description\": \"Only this location (e.g. Pond_Home; part of the ID is enough).\"}, " +
            "\"shadows\": {\"type\": \"boolean\", \"description\": \"List each location's shadows (default true).\"}}}",
            readOnly: true);

        Add(addTool, "test_fish",
            "TEST AID (A-07): claim or release a fish shadow at a set wall-clock moment, so two games can claim the same one at once, as a " +
            "shadow noticing a lure would (without the lure: the shadow does not swim to anyone). In a shared world the area's authority " +
            "decides (the first claim wins): on the authority it is decided at once, any other game asks it (multiplayer_status " +
            "worldActions.fishing and multiplayer_fishing show the outcome and the holder on every game). key: the shadow's key from " +
            "multiplayer_fishing; else the nearest shadow to this game's hobbit. op release: let go of a shadow this player holds. " +
            "Answers at once.",
            (Func<string, string>)TestFishTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"op\": {\"type\": \"string\", \"enum\": [\"claim\", \"release\"], \"description\": \"claim (default) or release.\"}, " +
            "\"key\": {\"type\": \"string\", \"description\": \"The shadow's key (8 hex digits, from multiplayer_fishing). Default: the nearest shadow.\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when at is not given).\"}}}");
    }

    private static string FishingTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string filter = Str(args, "location");
        bool shadows = args["shadows"] == null || Bool(args, "shadows");
        Vector3? at = TotS.PlayerManager.TryGetActivePlayer(out TotS.Player player) ? player.transform.position : null;
        List<FishingLocation> locations = FishingSync.Locations
            .Where(l => string.IsNullOrEmpty(filter) || l.FishingLocationID.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(l => at.HasValue ? Vector3.Distance(at.Value, l.transform.position) : 0f)
            .ToList();
        FishingController controller = Singleton<FishingController>.TryGetInstance(out FishingController c) ? c : null;
        FishingCounters counters = FishingCounters.FromGame();
        return Json(new
        {
            shared = WorldActionService.InSharedWorld,
            localActor = WorldActionService.LocalActorNumber,
            count = locations.Count,
            locations = locations.Select(l => FishingSync.Describe(l, at, shadows)).ToList(),
            rod = controller == null ? null : new
            {
                state = controller.m_FishingState.ToString(),
                target = FishingSync.KeyOf(controller.m_CurrentFishingTarget != null ? controller.m_CurrentFishingTarget.LinkedMysteryFishable : null).ToString("x8"),
            },
            counters = counters == null ? null : new
            {
                summary = counters.ToString(),
                total = counters.Total,
                notCaught = counters.Entries.Where(e => e.Count != 0).Select(e => new { fish = e.Name, count = e.Count }).ToList(),
            },
            animation = new { callsRouted = FishingAnimation.CallsReplaced, recorded = FishingAnimation.Recorded },
        });
    }

    /// <summary>Fishing (A-07), for multiplayer_status worldActions.</summary>
    private static object FishingReport() => new
    {
        holders = FishingSync.Holders.Select(h => new { key = h.Key.ToString("x8"), actor = h.Value }).ToList(),
        claimsRequested = FishingSync.ClaimsRequested,
        claimsGranted = FishingSync.ClaimsGranted,
        claimsRefused = FishingSync.ClaimsRefused,
        claimsRefusedAfterHook = FishingSync.ClaimsRefusedAfterHook,
        claimsDecidedHere = FishingSync.ClaimsOwn,
        releasesSent = FishingSync.ReleasesSent,
        retiresSent = FishingSync.RetiresSent,
        catchesSent = FishingSync.CatchesSent,
        decidedForOthers = FishingSync.DecidedForOthers,
        catchesCountedForOthers = FishingSync.CatchesCounted,
        statesAnnounced = FishingSync.StatesAnnounced,
        statesApplied = FishingSync.StatesApplied,
        statesAsked = FishingSync.StatesAsked,
        mirrorsMade = FishingSync.MirrorsMade,
        mirrorsRemoved = FishingSync.MirrorsRemoved,
        mirrorsSnapped = FishingSync.MirrorsSnapped,
        fishChanged = FishingSync.FishChanged,
        spawnsSkipped = FishingSync.SpawnsSkipped,
        approachesBlocked = FishingSync.ApproachesBlocked,
        // BUG-74: locations this game had loaded but off, switched on for a request; the last request it could not place
        switchedOnForRequests = FishingSync.SwitchedOnForRequests,
        lastNotLoaded = FishingSync.LastNotLoaded,
        lastAction = FishingSync.LastAction,
        lastRefusal = FishingSync.LastRefusal,
        tests = s_TestFish.Select(t => new { op = t.Op, key = t.Key, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, outcome = t.Outcome }).ToList(),
    };

    private static string TestFishTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string op = (Str(args, "op") ?? "claim").ToLowerInvariant();
        if (op != "claim" && op != "release")
        {
            throw new ArgumentException("op is claim or release");
        }

        if (!Singleton<FishingManager>.Exists)
        {
            throw new InvalidOperationException("no world loaded");
        }

        string key = Str(args, "key");
        if (!string.IsNullOrEmpty(key) && !uint.TryParse(key, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            throw new ArgumentException("key is 8 hex digits (from multiplayer_fishing)");
        }

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestFish test = new TestFish { Op = op, Key = key, FiresAtMs = firesAt };
        s_TestFish.Add(test);
        if (s_TestFish.Count > 10)
        {
            s_TestFish.RemoveAt(0);
        }

        RunTestFish(test).Forget();
        return Json(new { scheduled = op, key, firesAtMs = firesAt, inMs = firesAt - nowMs });
    }

    private static async UniTaskVoid RunTestFish(TestFish test)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= test.FiresAtMs);
        test.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            MysteryFishable fish;
            if (!string.IsNullOrEmpty(test.Key))
            {
                fish = FishingSync.ShadowByKey(uint.Parse(test.Key, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            }
            else
            {
                Vector3 at = TotS.PlayerManager.TryGetActivePlayer(out TotS.Player player) ? player.transform.position : Vector3.zero;
                fish = FishingSync.Locations.SelectMany(l => l.m_ActiveMysteryFishables).Where(f => f != null)
                    .OrderBy(f => Vector3.Distance(f.transform.position, at)).FirstOrDefault();
            }

            if (fish == null)
            {
                test.Outcome = "no such shadow here";
                return;
            }

            uint key = FishingSync.KeyOf(fish);
            test.Key = key.ToString("x8");
            if (!WorldActionService.InSharedWorld)
            {
                test.Outcome = "not in a shared world";
                return;
            }

            test.Outcome = test.Op == "release"
                ? FishingSync.Release(fish)
                : FishingSync.Claim(fish.Fishable.FishingLocation, fish, key, "test aid");
        }
        catch (Exception e)
        {
            test.Outcome = "failed: " + e.Message;
        }
    }
}
