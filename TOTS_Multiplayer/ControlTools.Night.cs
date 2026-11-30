using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.DateTime;
using TotS.Foraging;
using TotS.Items;
using TotS.Streaming;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The shared night (G-19): the status's <c>night</c>; and forage spawners (BUG-61): <c>multiplayer_forage</c>, a fingerprint
/// of every loaded area's spawners to compare between games.
/// </summary>
internal static partial class ControlTools
{
    private static void RegisterNight(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "forage",
            "Forage spawners per loaded area (G-19, BUG-61): for every streamed world scene loaded here, its spawners, their items, how " +
            "many are shown and harvestable, the refresh counts, and a fingerprint (hash of every spawner's static ID, its items' IDs, " +
            "shown, harvestable and place to the decimetre). Two games that agree on an area have the same fingerprint for it. Also the " +
            "refreshes this game announced as an area's authority, took from another game, or skipped as a replica, and this game's " +
            "items by ID slot. scene: also list that area's spawners one by one (with whether spawning is on, the location's state and " +
            "whether it is in season). events (BUG-70): also the newest spawner events (switches on and off with their caller, " +
            "refresh decisions, hides, refreshes, reads, disables, refreshes taken), filter: only those naming it (area, type or " +
            "static ID); trace: record the high-volume events too (true) or not (false; also on with Debug / Trace Logging). Reads only " +
            "(trace changes what is recorded).",
            (Func<string, string>)Forage,
            "{\"type\": \"object\", \"properties\": {" +
            "\"scene\": {\"type\": \"string\", \"description\": \"An area to list spawner by spawner, e.g. World_2_2.\"}, " +
            "\"events\": {\"type\": \"boolean\", \"description\": \"Also the newest spawner events (BUG-70).\"}, " +
            "\"filter\": {\"type\": \"string\", \"description\": \"Only the events naming this (area, type, #staticId).\"}, " +
            "\"max\": {\"type\": \"integer\", \"description\": \"How many events at most (default 80).\"}, " +
            "\"trace\": {\"type\": \"boolean\", \"description\": \"Record the high-volume spawner events too (BUG-70).\"}}}",
            readOnly: true);
    }

    /// <summary>The shared night (G-19), for multiplayer_status.</summary>
    private static object NightReport()
    {
        ClockService service = ClockService.Local;
        float now = Time.realtimeSinceStartup;
        DateTimeManager clock = Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager c) ? c : null;
        DayTransitionController controller = clock != null ? clock.m_ActiveDayTransitionController : null;
        NightPlan night = ClockService.Night ?? ClockService.LastNight;
        TotS.Player me = Singleton<TotS.PlayerManager>.TryGetInstance(out TotS.PlayerManager players) && players != null ? players.ActivePlayer : null;
        return new
        {
            // G-23: the host's bed ends the day for everyone; G-19 (A-13): the night starts when everyone waits in bed
            rule = ClockService.EveryoneToBed ? "everyone in bed (G-19)" : "the host's bed ends the day (G-23)",
            // A-13: this game's Photon / Everyone Goes To Bed (the room's rule when it hosts), and the host's from its clock
            ruleSetting = Configs.Photon_EveryoneToBed,
            hostRule = service?.HostState?.EveryoneToBed,
            // A-13: who waits in bed now (the host's count, or on a client the host's latest), of how many players
            inBed = service == null ? null : service.BedState().inBed.Select(a => new { actorId = a, name = PlayerName(a) }).ToList(),
            players = service?.BedState().players,
            // A-13: the game's toasts shown for the night (another player in bed, the host's rule changed)
            toasts = NightToast.Shown,
            lastToast = NightToast.Last,
            // A client's bed page says that the host ends the day (G-23); how often its player went to bed and was told
            bedPageRefusing = ClockService.BedPageRefusing,
            bedsRefused = ClockService.BedsRefused,
            playerAt = me != null ? Vec(me.transform.position) : null,
            nowUtc = Utc(DateTime.UtcNow),
            // This player confirmed the bed and waits for the others
            waiting = ClockService.Waiting,
            waitingSeconds = ClockService.Waiting && ClockService.WaitingSince >= 0f ? now - ClockService.WaitingSince : (float?)null,
            waitPage = NightWaitPage.Shown,
            sequence = controller != null ? controller.m_GameState?.m_ActiveSequence?.Identifier : null,
            subState = controller != null ? controller.m_GameState?.m_ActiveSequence?.ActiveSubState?.DebugName : null,
            sleepState = clock?.m_PlayerSleepController?.SleepState.ToString(),
            // The shared night this game is in now (null between nights), or the last one
            current = ClockService.Night != null,
            night = night == null ? null : new
            {
                number = night.Number,
                wake = ClockService.Text(night.Target),
                sequence = night.Sequence,
                reason = night.Reason,
                hostOverrideCount = night.HostOverrideCount,
                startedHere = night.StartedHere,
                how = night.HowHere,
                dateChangedHere = night.DateChangedHere,
                startedMsAfterPlan = night.StartedAt >= 0f ? (night.StartedAt - night.ReceivedAt) * 1000f : (float?)null,
                secondsSincePlan = now - night.ReceivedAt,
                // Wall-clock times (UTC) to compare between two games on one machine
                planAtUtc = Utc(night.ReceivedAtUtc),
                startedAtUtc = night.StartedHere ? Utc(night.StartedAtUtc) : null,
                // G-23: every other player's spot beside the host's bed; this game's warp to its own
                spots = night.Spots.Select(s => new { actorId = s.Actor, at = Vec(s.Position), yaw = Math.Round(s.Yaw, 1) }).ToList(),
                warpedHere = night.WarpedHere,
                warpedTo = night.WarpedHere ? Vec(night.WarpedTo) : null,
                warpedAtUtc = night.WarpedHere ? Utc(night.WarpedAtUtc) : null,
                // A-18e: this game shows another home than the host's: the bed of that home it sleeps beside, or that it
                // looks again as the night wakes the player, and where it woke them
                homeBed = night.HomeBed,
                homeBedLater = night.HomeBedLater,
                wokeAt = night.WokeAt.HasValue ? Vec(night.WokeAt.Value) : null,
                subStates = night.SubStates.Select(s => new { subState = s.Key, atUtc = Utc(s.Value) }).ToList(),
            },
            // The host: each client's last word on whether it waits in bed
            ready = service == null || service.Role != ClockService.ClockRole.Host
                ? null
                : service.ReadyPlayers.Select(p => new { actorId = p.Key, name = service.Votes.TryGetValue(p.Key, out ClockService.Vote v) ? v.Name : "?", waiting = p.Value }).ToList(),
            nightsStarted = ClockService.NightsStarted,
            nightsPlayed = ClockService.NightsPlayed,
            // BUG-90: nights, waits in bed or bed pages over because their world was unloaded (a resync, a rejoin, a quit)
            nightsDroppedWithWorld = ClockService.NightsDroppedWithWorld,
            autosavesRefused = ClockService.AutosavesRefused,
            // A-18e: the nights this player slept beside a bed of the home its game shows (not the host's)
            homeBeds = new { slept = HomeBeds.SleptHere, last = HomeBeds.Last, wanted = HomeBeds.Wanted },
            last = ClockService.LastNightEvent,
        };
    }

    private static object Vec(Vector3 v) => new { x = Math.Round(v.x, 2), y = Math.Round(v.y, 2), z = Math.Round(v.z, 2) };

    private static string Utc(DateTime at) => at == default ? null : at.ToString("HH:mm:ss.fff");

    private sealed class SpawnerRow
    {
        public int StaticId;
        public string Name;
        public int Items;
        public int Shown;
        public int Harvestable;
        public int Initial;
        public long LastRefresh;
        public int DaysToRefresh;
        public bool SpawningOn;
        public string State;
        public bool? InSeason;
        public string Conditions;
        public string Fingerprint;
        public List<object> ItemList;
    }

    private static string Forage(string argsJson)
    {
        JObject args = Args(argsJson);
        string only = Str(args, "scene");
        if (args["trace"]?.Type == JTokenType.Boolean)
        {
            ForageTrace.Detailed = (bool)args["trace"];
        }

        if (!Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) || streaming?.m_Scenes == null)
        {
            throw new InvalidOperationException("no world is loaded");
        }

        List<object> areas = new List<object>();
        object listed = null;
        foreach (KeyValuePair<string, StreamingScene> pair in streaming.m_Scenes.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            StreamingScene scene = pair.Value;
            if (scene?.StreamedScene == null || !WorldActionService.IsAreaLive(pair.Key))
            {
                continue;
            }

            string name = AreaClaimService.SceneName(scene, pair.Key);
            bool wanted = only != null && string.Equals(only, name, StringComparison.OrdinalIgnoreCase);
            List<SpawnerRow> rows = new List<SpawnerRow>();
            foreach (StaticStreamedItem item in scene.StreamedScene.GetStaticItems())
            {
                ItemSpawner spawner = item != null && item.m_Behaviours != null ? item.m_Behaviours.Values.OfType<ItemSpawner>().FirstOrDefault() : null;
                if (spawner == null)
                {
                    continue;
                }

                rows.Add(Row(item.StaticID, spawner, wanted));
            }

            if (rows.Count == 0)
            {
                continue;
            }

            rows.Sort((a, b) => a.StaticId.CompareTo(b.StaticId));
            string fingerprint = Hash(string.Join("|", rows.Select(r => r.StaticId + ":" + r.Fingerprint)));
            areas.Add(new
            {
                area = name,
                decidedHere = WorldActionService.IsAuthorityFor(pair.Key),
                spawners = rows.Count,
                items = rows.Sum(r => r.Items),
                shown = rows.Sum(r => r.Shown),
                harvestable = rows.Sum(r => r.Harvestable),
                fingerprint,
            });

            if (wanted)
            {
                listed = rows.Select(r => new
                {
                    staticId = r.StaticId,
                    name = r.Name,
                    items = r.Items,
                    shown = r.Shown,
                    harvestable = r.Harvestable,
                    initialCount = r.Initial,
                    lastRefreshDay = r.LastRefresh,
                    daysToRefresh = r.DaysToRefresh,
                    spawningOn = r.SpawningOn,
                    state = r.State,
                    inSeason = r.InSeason,
                    conditions = r.Conditions,
                    fingerprint = r.Fingerprint,
                    list = r.ItemList,
                }).ToList();
            }
        }

        Dictionary<int, int> bySlot = new Dictionary<int, int>();
        if (Singleton<ItemManager>.TryGetInstance(out ItemManager manager) && manager != null)
        {
            foreach (ItemID id in manager.m_ItemInstances.Keys)
            {
                int slot = ItemIdRanges.SlotOf(id);
                bySlot[slot] = bySlot.TryGetValue(slot, out int n) ? n + 1 : 1;
            }
        }

        return Json(new
        {
            areas,
            spawnersOf = listed,
            clock = ForageTrace.Clock(),
            events = Bool(args, "events") ? ForageTrace.Recent(Str(args, "filter"), args["max"]?.Type == JTokenType.Integer ? (int)args["max"] : 80) : null,
            eventsTotal = ForageTrace.Total,
            eventsDetailed = ForageTrace.Detailed,
            itemsBySlot = bySlot.OrderBy(p => p.Key).ToDictionary(p => p.Key.ToString(), p => p.Value),
            ownSlot = ItemIdRanges.LocalSlot,
            refreshes = new
            {
                announcedAsAuthority = ForageRefreshHandler.AnnouncedHere,
                takenFromAuthority = ForageRefreshHandler.AppliedHere,
                notLoadedHere = ForageRefreshHandler.NotLoadedHere,
                skippedAsReplica = ForageRefreshHandler.SkippedHere,
                itemsMade = ForageRefreshHandler.ItemsMade,
                itemsDestroyed = ForageRefreshHandler.ItemsDestroyed,
                lastTaken = ForageRefreshHandler.LastApplied,
                lastSkipped = ForageRefreshHandler.LastSkipped,
                switchesKeptAsFlag = ForageSwitches.SwitchesKeptAsFlag,
                loadRefreshesSkipped = ForageSwitches.LoadRefreshesSkipped,
                runOnceDeciding = ForageSwitches.RunOnceDeciding,
                waitingToDecide = ForageSwitches.Waiting,
            },
        });
    }

    private static SpawnerRow Row(int staticId, ItemSpawner spawner, bool list)
    {
        List<Item> items = (spawner.m_CurrentItems ?? new List<Item>()).Where(i => i != null).OrderBy(i => (ulong)i.ID).ToList();
        StringBuilder text = new StringBuilder();
        SpawnerRow row = new SpawnerRow
        {
            StaticId = staticId,
            Name = ForageRefreshHandler.NameOf(spawner),
            Items = items.Count,
            Initial = spawner.m_RefreshInitialHarvestableCount,
            LastRefresh = spawner.m_Location != null ? spawner.m_Location.m_LastRefreshDate : 0,
            DaysToRefresh = spawner.m_Location != null ? spawner.m_Location.m_DaysRemainingToRefresh : 0,
            SpawningOn = spawner.m_Location != null && spawner.m_Location.m_SpawnedItemsEnabled,
            State = spawner.m_Location != null ? spawner.m_Location.m_CurrentState.ToString() : null,
            InSeason = spawner.m_Location?.DatabaseEntry != null ? spawner.m_Location.IsInSeason() : null,
            Conditions = list ? ForageTrace.Conditions(spawner.m_Location) : null,
            ItemList = list ? new List<object>() : null,
        };

        foreach (Item item in items)
        {
            GameObject shown = item.CurrentContext != CommonContexts.Null ? item.ContextGameObject : null;
            bool harvestable = item.GetAspect<ForageableAspect.Instance>()?.IsHarvestable() ?? false;
            Vector3 at = shown != null ? shown.transform.position : Vector3.zero;
            if (shown != null)
            {
                row.Shown++;
            }

            if (shown != null && harvestable)
            {
                row.Harvestable++;
            }

            text.Append($"{(ulong)item.ID}:{(shown != null ? 1 : 0)}{(harvestable ? 1 : 0)}:{Mathf.RoundToInt(at.x * 10)},{Mathf.RoundToInt(at.z * 10)};");
            row.ItemList?.Add(new
            {
                id = (ulong)item.ID,
                slot = ItemIdRanges.SlotOf(item.ID),
                shown = shown != null,
                harvestable,
                x = shown != null ? Math.Round(at.x, 2) : (double?)null,
                z = shown != null ? Math.Round(at.z, 2) : (double?)null,
            });
        }

        row.Fingerprint = Hash(text.ToString());
        return row;
    }

    private static string Hash(string text)
    {
        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
        return BitConverter.ToString(hash, 0, 6).Replace("-", "").ToLowerInvariant();
    }
}
