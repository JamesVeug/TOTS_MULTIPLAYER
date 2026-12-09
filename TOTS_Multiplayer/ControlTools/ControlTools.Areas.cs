using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using TotS.Streaming;
using UnityEngine;

namespace Multiplayer;

internal static partial class ControlTools
{
    private static void RegisterAreas(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_area_race",
            "TEST AID, on the host (G-11): have two or more test bots claim one area (a streamed scene, e.g. World_0_2) in the same " +
            "frame, as two players entering it at once would, and report who the host granted it to and in what order the claims " +
            "arrived. Pick an area the host has not loaded (the host refuses claims of its own areas). Each bot sends its claim " +
            "through its own connection; the host grants the first to arrive once its wait for its own load is over (1 s). " +
            "release: the bots release it again. Spawn bots first (multiplayer_bot_spawn).",
            (Func<string, Task<string>>)TestAreaRace,
            "{\"type\": \"object\", \"properties\": {" +
            "\"scene\": {\"type\": \"string\", \"description\": \"The area: a scene name (World_0_2, HouseInterior) or its key (the lower-cased path).\"}, " +
            "\"bots\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}, \"description\": \"The bots, in the order they send (default: every bot, in spawn order). At least two.\"}, " +
            "\"release\": {\"type\": \"boolean\", \"description\": \"Release the area for these bots instead of claiming it.\"}}, " +
            "\"required\": [\"scene\"]}");
    }

    /// <summary>The area table (G-11): who decides each area this game or the host knows of, and the decision log.</summary>
    private static object AreaReport()
    {
        AreaClaimService service = AreaClaimService.Local;
        if (service == null)
        {
            return null;
        }

        float now = Time.realtimeSinceStartup;
        HashSet<string> loadedHere = new HashSet<string>(StringComparer.Ordinal);
        List<string> loadedNames = new List<string>();
        Dictionary<string, int> counts = new Dictionary<string, int>();
        if (Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) && streaming != null && streaming.m_Scenes != null)
        {
            foreach ((string key, string name) in AreaClaimService.LoadedAreas(streaming))
            {
                loadedHere.Add(key);
                loadedNames.Add(name);
            }

            counts = AreaClaimService.LoadCounts(streaming);
        }

        AreaTable table = service.CurrentTable;
        bool host = service.Role == AreaClaimService.AreaRole.Host;
        int count = service.DecisionLog.Count;
        AreaStateService stateService = AreaStateService.Local;
        return new
        {
            // Host: this game decides; Client: the host's table; None: not in a room, or not synced yet
            role = service.Role.ToString(),
            claimGraceSeconds = AreaClaimService.ClaimGraceSeconds,
            hostLeftGraceSeconds = AreaClaimService.HostLeftGraceSeconds,
            version = table?.Version,
            hostName = table?.HostName,
            // Every area the host or a client has loaded: who decides it (the host while it has it loaded or queued, else
            // the owner it granted it to), and the clients holding it with their role
            table = table?.Entries.Select(e => new
            {
                scene = e.Name,
                key = e.Key,
                authority = e.HostHas ? $"{table.HostName} (host)" : e.OwnerActor != 0 ? e.OwnerName : "none yet (the host waits before it grants it)",
                authorityIsHost = e.HostHas,
                owner = e.OwnerActor != 0 ? e.OwnerName : null,
                hostLoadCount = host && counts.TryGetValue(e.Key, out int live) ? live : e.HostLoadCount,
                holders = e.Holders.Select(h => new { name = h.Name, actorId = h.Actor, role = h.Role, claim = h.ClaimNumber }).ToList(),
                replicas = e.Holders.Where(h => h.Role == AreaTable.Replica).Select(h => h.Name).ToList(),
                loadedHere = loadedHere.Contains(e.Key),
                // G-12: the host's copy of its state (version, counted up each time a copy differs from the last), or on
                // a client the version of the host's copy it last received for it
                version = host ? stateService?.CopyOf(e.Key)?.Version : ReceivedVersion(stateService, e.Key),
            }).ToList(),
            // The areas this game has loaded (scenes holding world state)
            loadedHere = loadedNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList(),
            host = !host ? null : new
            {
                claims = service.ClaimsReceived,
                granted = service.Granted,
                refusedHostHasIt = service.Refused,
                refusedOwnedByOther = service.OwnedByOther,
                releases = service.ReleasesReceived,
                hostTookOver = service.HostTookOver,
                handedOn = service.HandedOn,
                tablesSent = service.TablesSent,
            },
            client = host ? null : new
            {
                claimsSent = service.ClaimsSent,
                releasesSent = service.ReleasesSent,
                tablesReceived = service.TablesReceived,
                claimed = service.Claimed.Values.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList(),
            },
            // The last decisions and claims, oldest first
            log = service.DecisionLog.Skip(Math.Max(0, count - 30)).Select(d => new { secondsAgo = Math.Round(now - d.At, 2), text = d.Text }).ToList(),
            // G-12: the areas' state as it moves between games
            state = AreaStateReport(stateService, host, now),
        };
    }

    private static int? ReceivedVersion(AreaStateService service, string key)
    {
        return service != null && service.ReceivedCopies.TryGetValue(key, out AreaStateService.Received received) ? received.Version : null;
    }

    /// <summary>
    /// G-12: on the host, its copy of every area it has recorded one for (version, hash of the buffer's content, size,
    /// where it came from, how old); on a client, the last copy received per area and whether a load used it. Counters
    /// and the event log for both.
    /// </summary>
    private static object AreaStateReport(AreaStateService service, bool host, float now)
    {
        if (service == null)
        {
            return null;
        }

        int count = service.EventLog.Count;
        return new
        {
            clientHoldSeconds = AreaStateService.ClientHoldSeconds,
            hostHoldSeconds = AreaStateService.HostHoldSeconds,
            periodicSeconds = AreaStateService.PeriodicSeconds,
            copies = !host ? null : service.Copies.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(c => new
            {
                scene = c.Name,
                key = c.Key,
                version = c.Version,
                hash = c.Hash,
                bytes = c.Bytes,
                itemRecords = c.ItemRecords,
                from = c.Source,
                secondsAgo = Math.Round(now - c.At, 1),
            }).ToList(),
            received = host ? null : service.ReceivedCopies.Values.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(r => new
            {
                scene = r.Name,
                key = r.Key,
                version = r.Version,
                hash = r.Hash,
                bytes = r.Bytes,
                kind = r.Kind,
                from = r.From,
                items = r.Items,
                waitedSeconds = r.WaitedSeconds < 0 ? (double?)null : Math.Round(r.WaitedSeconds, 2),
                usedByLoad = r.UsedByLoad,
                secondsAgo = Math.Round(now - r.At, 1),
            }).ToList(),
            host = !host ? null : new
            {
                requests = service.RequestsReceived,
                answeredLive = service.AnsweredLive,
                answeredStored = service.AnsweredStored,
                answeredStateless = service.AnsweredStateless,
                ownerRequestsSent = service.OwnerRequestsSent,
                ownerSnapshotsTaken = service.OwnerSnapshotsTaken,
                ownerSnapshotsRefused = service.OwnerSnapshotsRefused,
                loadsHeld = service.HostHolds,
                loadsHeldTimedOut = service.HostHoldTimeouts,
                awaitingOwners = service.AwaitingOwners,
            },
            client = host ? null : new
            {
                requestsSent = service.RequestsSent,
                answersReceived = service.AnswersReceived,
                loadsHeld = service.ClientHolds,
                loadsHeldTimedOut = service.ClientHoldTimeouts,
                answersTooLate = service.AnswersTooLate,
                longestHoldSeconds = Math.Round(service.LongestHoldSeconds, 2),
                pendingLoads = service.PendingLoads,
                periodicSent = service.PeriodicSent,
                finalsSent = service.FinalsSent,
                ownerAnswersSent = service.OwnerAnswersSent,
            },
            log = service.EventLog.Skip(Math.Max(0, count - 30)).Select(d => new { secondsAgo = Math.Round(now - d.At, 2), text = d.Text }).ToList(),
        };
    }

    private static async Task<string> TestAreaRace(string argsJson)
    {
        JObject args = Args(argsJson);
        RealtimeManager manager = Network();
        if (!manager.HasJoinedRoom || manager.Layer == null || !manager.Layer.LocalPlayerIsHost)
        {
            throw new InvalidOperationException("only the host decides areas: host a room first");
        }

        AreaClaimService hostService = AreaClaimService.Local;
        if (hostService == null || hostService.Role != AreaClaimService.AreaRole.Host)
        {
            throw new InvalidOperationException("this game's area service is not hosting yet");
        }

        string scene = Str(args, "scene")?.Trim();
        if (string.IsNullOrEmpty(scene))
        {
            throw new ArgumentException("scene is required (e.g. World_0_2)");
        }

        if (!Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) || streaming == null || streaming.m_Scenes == null)
        {
            throw new InvalidOperationException("no world is loaded");
        }

        string key = null;
        string name = null;
        foreach (KeyValuePair<string, StreamingScene> pair in streaming.m_Scenes)
        {
            string sceneName = AreaClaimService.SceneName(pair.Value, pair.Key);
            if (pair.Key == scene.ToLowerInvariant() || string.Equals(sceneName, scene, StringComparison.OrdinalIgnoreCase))
            {
                key = pair.Key;
                name = sceneName;
                break;
            }
        }

        if (key == null)
        {
            throw new ArgumentException($"no streamed scene named '{scene}'");
        }

        List<SimulatedPlayer> all = LocalSimulatedPlayerManager.Instance != null ? LocalSimulatedPlayerManager.Instance.SimulatedPlayers.Where(b => b != null).ToList() : new List<SimulatedPlayer>();
        List<SimulatedPlayer> bots;
        JToken names = args["bots"];
        if (names != null && names.Type == JTokenType.Array)
        {
            bots = new List<SimulatedPlayer>();
            foreach (JToken token in names)
            {
                string botName = token.Type == JTokenType.String ? (string)token : throw new ArgumentException("bots must be a list of bot names");
                SimulatedPlayer bot = all.FirstOrDefault(b => string.Equals(b.PlayerName, botName, StringComparison.OrdinalIgnoreCase));
                bots.Add(bot != null ? bot : throw new InvalidOperationException($"no bot named '{botName}' (bots: {string.Join(", ", all.Select(b => b.PlayerName))})"));
            }
        }
        else
        {
            bots = all;
        }

        bool release = Bool(args, "release");
        if (bots.Count < (release ? 1 : 2))
        {
            throw new InvalidOperationException($"needs {(release ? "a bot" : "two bots or more")} in the room ({all.Count} now; multiplayer_bot_spawn adds one)");
        }

        List<AreaClaimService> services = new List<AreaClaimService>();
        foreach (SimulatedPlayer bot in bots)
        {
            AreaClaimService botService = bot.GetComponent<SimulatedAreaClaimService>();
            if (botService == null || !bot.RealtimeLayer.HasJoinedRoom || !botService.IsSynced)
            {
                throw new InvalidOperationException($"{bot.PlayerName} is not in the room yet (or has not taken the join snapshot)");
            }

            services.Add(botService);
        }

        float sentAt = Time.realtimeSinceStartup;
        int loadCountAtSend = AreaClaimService.LoadCounts(streaming).TryGetValue(key, out int c) ? c : 0;
        foreach (AreaClaimService botService in services)
        {
            if (release)
            {
                botService.SendRelease(key, name);
            }
            else
            {
                botService.SendClaim(key, name);
            }
        }

        HashSet<int> actors = new HashSet<int>(bots.Select(b => b.RealtimeLayer.LocalPlayerActorID));
        float deadline = sentAt + 6f;
        AreaTable.Entry entry = null;
        while (Time.realtimeSinceStartup < deadline)
        {
            await UniTask.Delay(TimeSpan.FromSeconds(0.1), ignoreTimeScale: true);
            entry = hostService.CurrentTable?.Find(key);
            List<AreaTable.Holder> mine = entry?.Holders.Where(h => actors.Contains(h.Actor)).ToList() ?? new List<AreaTable.Holder>();
            bool settled = release ? mine.Count == 0 : mine.Count == bots.Count && mine.All(h => h.Role != AreaTable.Pending);
            if (settled)
            {
                break;
            }
        }

        return Json(new
        {
            scene = name,
            key,
            released = release,
            sentInOrder = bots.Select(b => b.PlayerName).ToList(),
            hostLoadCountAtSend = loadCountAtSend,
            waitedSeconds = Math.Round(Time.realtimeSinceStartup - sentAt, 2),
            area = entry == null ? null : new
            {
                authority = entry.HostHas ? "host" : entry.OwnerActor != 0 ? entry.OwnerName : "none",
                owner = entry.OwnerActor != 0 ? entry.OwnerName : null,
                // In the order the claims reached the host
                holders = entry.Holders.Select(h => new { name = h.Name, role = h.Role, claim = h.ClaimNumber }).ToList(),
            },
            log = hostService.DecisionLog.Where(d => d.At >= sentAt - 0.01f && d.Text.StartsWith(name + ":", StringComparison.Ordinal))
                .Select(d => new { afterSeconds = Math.Round(d.At - sentAt, 3), text = d.Text }).ToList(),
        });
    }
}
