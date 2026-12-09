using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Character;
using TotS.Character.NPCCharacter;
using UnityEngine;
using WW;

namespace Multiplayer;

/// <summary>The background villagers and animals (A-14): every instance of the tertiary pool on this game, who runs it, and the packets.</summary>
internal static partial class ControlTools
{
    private static void RegisterBackground(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "background",
            "The background villagers and animals on this game (A-14): the game's tertiary NPC pool (background hobbits, ducks, swans, " +
            "sheep, pigs, chickens) and who runs them: this game's own spawners (alone, or the host of a shared world, which places " +
            "them around every player) or the host (a client in a shared world shows the host's on the same pool instances). Gives " +
            "the pool's fingerprint (count and hash of the instance keys, equal on two games of the same build), the counts in use, " +
            "the spawners, the packets sent and received, and per instance in use (or with 'all', every one): its key, prefab, " +
            "whether it is an animal, where it is, its distance from this game's hobbit and the nearest remote one, and for a puppet " +
            "its playback (packets, how far what it shows is from the host's newest place). 'name' filters by part of the prefab name.",
            (Func<string, string>)BackgroundTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"name\": {\"type\": \"string\", \"description\": \"Only instances whose prefab name contains this (case-insensitive).\"}, " +
            "\"all\": {\"type\": \"boolean\", \"description\": \"List the instances in the pool too (default: only those in use).\"}, " +
            "\"limit\": {\"type\": \"integer\", \"description\": \"At most this many instances (default 60).\"}}}",
            readOnly: true);
    }

    private static string BackgroundTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string filter = Str(args, "name");
        bool all = Bool(args, "all");
        int limit = Int(args, "limit") ?? 60;

        BackgroundSync.Fingerprint(out int poolCount, out uint poolHash);
        Vector3? local = TotS.Player.Instance != null ? TotS.Player.Instance.transform.position : (Vector3?)null;
        List<Vector3> remotes = RemotePlayer.All.Where(r => r != null && r.isActiveAndEnabled).Select(r => r.transform.position).ToList();

        List<BackgroundSync.Background> instances = BackgroundSync.Instances.Values.ToList();
        int inUse = instances.Count(b => b.Info != null && b.Info.InUse);
        int puppets = instances.Count(b => b.PuppetOut);
        int animalsInUse = instances.Count(b => b.Info != null && b.Info.InUse && b.IsAnimal);

        var listed = instances
            .Where(b => all || (b.Info != null && b.Info.InUse))
            .Where(b => string.IsNullOrEmpty(filter) || (b.Name ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
            .Select(b =>
            {
                GameObject instance = b.Info?.m_Instance;
                Vector3? at = instance != null && b.Info.InUse ? instance.transform.position : (Vector3?)null;
                NpcPuppet villagerPuppet = instance != null ? instance.GetComponent<NpcPuppet>() : null;
                AnimalPuppet animalPuppet = instance != null ? instance.GetComponent<AnimalPuppet>() : null;
                object puppet = null;
                if (animalPuppet != null && animalPuppet.Active)
                {
                    puppet = new
                    {
                        kind = "animal",
                        packets = animalPuppet.Packets,
                        late = animalPuppet.Late,
                        warps = animalPuppet.Warps,
                        blendsStarted = animalPuppet.BlendsStarted,
                        startlesPlayed = animalPuppet.StartlesPlayed,
                        buffered = Math.Round(animalPuppet.Buffered, 3),
                        behindHost = at.HasValue ? Math.Round(Vector3.Distance(at.Value, animalPuppet.LatestPosition), 2) : (double?)null,
                        blend = animalPuppet.Shown.Blend,
                        startles = animalPuppet.Shown.Startles,
                        stateMachineActive = instance.GetComponent<TotS.Animals.AnimalHub>()?.StateMachine?.IsActive,
                    };
                }
                else if (villagerPuppet != null && villagerPuppet.Active)
                {
                    puppet = new
                    {
                        kind = "villager",
                        packets = villagerPuppet.Packets,
                        late = villagerPuppet.Late,
                        warps = villagerPuppet.Warps,
                        genericsStarted = villagerPuppet.GenericsStarted,
                        buffered = Math.Round(villagerPuppet.Buffered, 3),
                        behindHost = at.HasValue ? Math.Round(Vector3.Distance(at.Value, villagerPuppet.LatestPosition), 2) : (double?)null,
                        shown = villagerPuppet.Shown.ToString(),
                    };
                }

                return new
                {
                    key = b.Key.ToString("x8"),
                    name = b.Name,
                    race = b.Race,
                    index = b.Index,
                    animal = b.IsAnimal,
                    loaded = instance != null,
                    inUse = b.Info != null && b.Info.InUse,
                    position = at.HasValue ? new[] { Math.Round(at.Value.x, 2), Math.Round(at.Value.y, 2), Math.Round(at.Value.z, 2) } : null,
                    yaw = instance != null && b.Info.InUse ? Math.Round(instance.transform.eulerAngles.y, 1) : (double?)null,
                    distance = at.HasValue && local.HasValue ? Math.Round(Vector3.Distance(at.Value, local.Value), 1) : (double?)null,
                    nearestRemote = at.HasValue && remotes.Count > 0 ? Math.Round(remotes.Min(r => Vector3.Distance(at.Value, r)), 1) : (double?)null,
                    shownFromHost = b.PuppetOut,
                    puppet,
                    hostSent = b.HasSent ? new { warpCount = b.Sent.WarpCount, timesOut = b.TimesOut, startles = b.Startles } : null,
                    clientSpawns = b.Spawns,
                    clientReleases = b.Releases,
                };
            })
            .OrderBy(b => b.distance ?? double.MaxValue)
            .Take(Math.Max(0, limit))
            .ToList();

        List<TertiaryNPCSpawner> spawners = Singleton<NPCManager>.Exists && Singleton<NPCManager>.Instance.m_AllSpawners != null
            ? Singleton<NPCManager>.Instance.m_AllSpawners.Where(s => s != null).ToList()
            : new List<TertiaryNPCSpawner>();

        BackgroundService service = BackgroundService.Local;
        return Json(new
        {
            runs = BackgroundSync.HostRuns ? "host: this game's spawners, around every player"
                : BackgroundSync.ClientMirrors ? "client: the host's, shown on this game's pool instances"
                : "this game's own spawners",
            pool = new { count = poolCount, hash = poolHash.ToString("x8"), hostCount = BackgroundService.HostPoolCount, hostHash = BackgroundService.HostPoolHash.ToString("x8"), matches = BackgroundService.PoolMatches },
            inUse,
            animalsInUse,
            villagersInUse = inUse - animalsInUse,
            shownFromHost = puppets,
            spawners = new
            {
                registered = spawners.Count,
                active = spawners.Count(s => s.m_IsActive),
                withOwnOut = spawners.Count(s => s.m_ActiveNPCs != null && s.m_ActiveNPCs.Count > 0),
                ownOut = spawners.Sum(s => s.m_ActiveNPCs?.Count ?? 0),
            },
            runners = new
            {
                held = BackgroundSync.HeldRunners,
                // Every villager's activity runner with activities on this game, background or named (a debug scan)
                running = UnityEngine.Object.FindObjectsOfType<TotS.Activities.NPCActivityRunner>(true)
                    .Where(r => r != null && r.m_Runner != null)
                    .Select(r => r.name + (r.gameObject.GetComponent<NpcPuppet>()?.Active == true ? " (puppet)" : "") +
                                 (r.isActiveAndEnabled ? "" : " (off)") + ": " + (r.m_Runner.m_CurrentActivity?.GetType().Name ?? "none"))
                    .ToList(),
                withActivities = instances.Count(b =>
                {
                    GameObject go = b.Info?.m_Instance;
                    TotS.Activities.NPCActivityRunner runner = go != null ? go.GetComponentInChildren<TotS.Activities.NPCActivityRunner>(true) : null;
                    return runner != null && runner.m_Runner != null;
                }),
            },
            counters = new
            {
                ownPutBack = BackgroundSync.OwnDespawned,
                spawnsSkipped = BackgroundSync.SpawnsSkipped,
                packetsWithoutInstance = BackgroundSync.PacketsWithoutInstance,
                timeouts = BackgroundSync.Timeouts,
                priorityRaisedForRemote = BackgroundSync.PriorityRaised,
                relocationsKeptForRemote = BackgroundSync.RelocationsKept,
                despawnsHeldForRemote = BackgroundSync.DespawnsHeld,
                chickenScaredByRemote = BackgroundSync.ScaredByRemote,
            },
            packets = service == null ? null : new
            {
                sent = service.PacketsSent,
                entriesSent = service.EntriesSent,
                bytesSent = service.BytesSent,
                received = service.PacketsReceived,
                entriesReceived = service.EntriesReceived,
                bytesReceived = service.BytesReceived,
                unreadable = service.Unreadable,
                lastUnreadable = service.LastUnreadable,
            },
            frameMs = Math.Round(BackgroundService.FrameMs, 3),
            frameMsMax = Math.Round(BackgroundService.FrameMsMax, 3),
            lastEvent = BackgroundSync.LastEvent,
            instances = listed,
        });
    }
}
