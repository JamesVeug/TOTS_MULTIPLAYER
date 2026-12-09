using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using TotS;
using TotS.Character.NPCCharacter;
using TotS.Character.NPCCharacter.Scheduling;
using UnityEngine;
using WW;

namespace Multiplayer;

/// <summary>
/// The named villagers (A-02): every villager's driver, place and puppet state on this game (<c>npcs</c>, with the shops' service
/// bells and shopkeepers since BUG-72), a talk or a ring of a bell started at a set moment (<c>test_talk</c>, <c>test_bell</c>),
/// the status's <c>worldActions.npcTalk</c>, and the bytes per packet code for <c>perf</c>.
/// </summary>
internal static partial class ControlTools
{
    private sealed class TestTalk
    {
        public string Npc;
        public long FiresAtMs;
        public long FiredAtMs;
        public string Outcome = "scheduled";
        public bool NoShopkeeper;
    }

    private static readonly List<TestTalk> s_TestTalks = new List<TestTalk>();
    private static readonly List<TestTalk> s_TestBells = new List<TestTalk>();

    private static void RegisterNpcs(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "npcs",
            "The named villagers on this game (A-02): for each, whether it is out of the pool here, where it is and which way it faces, " +
            "its scenario, who drives it (this game, the host, or the player talking to it) and, for a puppet, its playback (packets, " +
            "how far what it shows is from the driver's newest place, the animation shown); who talks to which villager; the villager " +
            "packets sent and received; the villagers the host animates for remote hobbits. 'name' filters by part of the id or name.",
            (Func<string, string>)NpcsTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"name\": {\"type\": \"string\", \"description\": \"Only villagers whose id or name contains this (case-insensitive).\"}}}",
            readOnly: true);

        Add(addTool, "test_talk",
            "TEST AID (A-02): talk to a villager at a set wall-clock moment, so two games can try at once: the villager's own Use " +
            "(NPCDialogue's QuickInteractEnd, what Use on a villager runs), wherever this game's hobbit is (the dialogue warps the " +
            "hobbit to it). In a shared world the host decides who talks (one talker per villager): on the host it happens; a " +
            "client asks the host and talks only when granted (multiplayer_status worldActions.npcTalk shows the outcome). Answers at once.",
            (Func<string, string>)TestTalkTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"npc\": {\"type\": \"string\", \"description\": \"Part of the villager's id or name (e.g. Farmer_Cotton, Lily).\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when at is not given).\"}}, \"required\": [\"npc\"]}");

        Add(addTool, "test_bell",
            "TEST AID (BUG-72): ring a villager's shop service bell at a set wall-clock moment, as the bell's Use does (ServiceBell's " +
            "QuickInteractEnd, Used; the prompt's own check is skipped), wherever this game's hobbit is. In a shared world a ring is a " +
            "talk the host decides: on the host it rings; a client asks the host and rings only when granted, then drives the " +
            "villager to the counter and into the dialogue (multiplayer_npcs bells and ringing show it). With noShopkeeper the villager " +
            "never takes the counter on this game, so the bell's fade-in and dialogue never come and the ring is given up after " +
            NpcBells.NoDialogueSeconds + " s (screen shown, bell reset, villager back to the host). Answers at once.",
            (Func<string, string>)TestBellTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"npc\": {\"type\": \"string\", \"description\": \"Part of the bell's villager's id or name (e.g. Young_Tom_Cotton).\"}, " +
            "\"noShopkeeper\": {\"type\": \"boolean\", \"description\": \"Fault: the villager never takes the counter for this ring (default false).\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when at is not given).\"}}, \"required\": [\"npc\"]}");
    }

    private static string NpcsTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string filter = Str(args, "name");
        if (!Singleton<NPCManager>.Exists)
        {
            throw new InvalidOperationException("no world loaded");
        }

        double now = Time.realtimeSinceStartupAsDouble;
        float nowF = Time.realtimeSinceStartup;
        List<object> villagers = new List<object>();
        foreach (NPCManager.NPCLookup lookup in Singleton<NPCManager>.Instance.m_NPCLookup)
        {
            string id = lookup?.ID?.ID;
            if (id == null || !NpcSync.TryGetVillager(id, out NpcSync.Villager villager))
            {
                continue;
            }

            NPCHub hub = NpcSync.HubOf(villager);
            string name = NpcSync.NameOf(villager);
            if (!string.IsNullOrEmpty(filter) && id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            NpcPuppet puppet = hub != null ? hub.GetComponent<NpcPuppet>() : null;
            NpcSync.Talker talker = NpcSync.TalkerOf(id);
            int driver = NpcSync.DriverActor(id);
            string scenario = null;
            try
            {
                scenario = lookup.Data.m_ScenarioEvaluator?.ActiveScenario?.ToString();
            }
            catch (Exception)
            {
                // a scenario's name is only for reading
            }

            CharacterAnimator animator = hub != null ? hub.Animator : null;
            CharacterAnimator.GenericAnimationHandle generic = animator != null && animator.m_GenericAnimations.Count > 0 ? animator.m_GenericAnimations[0] : null;
            villagers.Add(new
            {
                id,
                name,
                @out = hub != null,
                position = hub != null ? Vector(hub.transform.position) : null,
                yaw = hub != null ? Math.Round(hub.transform.eulerAngles.y, 1) : (double?)null,
                version = lookup.GetActiveVersionIndex(),
                scenario,
                drivenHere = driver == 0,
                driver = driver == 0 ? "this game" : PlayerName(driver),
                frozen = villager.Frozen,
                talker = talker == null ? null : new { talker.Name, talker.Actor, seconds = R(nowF - talker.Since) },
                inDialogueHere = NpcSync.LocalDialogue.Contains(id),
                agentOn = hub != null && hub.NPCMovement != null && hub.NPCMovement.m_NavMeshAgent != null && hub.NPCMovement.m_NavMeshAgent.enabled,
                animating = hub != null && hub.Character != null && hub.Character.IsAnimating,
                generic = generic == null ? null : new { start = generic.StartStateID, layer = generic.LayerIndex, state = generic.State.ToString() },
                animator = hub == null || hub.Art == null || hub.Art.Animator == null ? null : new
                {
                    enabled = hub.Art.Animator.enabled,
                    culling = hub.Art.Animator.cullingMode.ToString(),
                    visible = hub.Art.Renderers != null && hub.Art.Renderers.IsVisible,
                },
                sent = villager.HasSent ? new { agoSeconds = R((float)(now - villager.LastSentAt)), warpCount = villager.WarpCount } : null,
                puppet = puppet == null || !puppet.Active ? null : new
                {
                    puppet.Packets,
                    puppet.Late,
                    puppet.Warps,
                    puppet.GenericsStarted,
                    lastPacketAgoSeconds = puppet.LastPacketAt > 0 ? R((float)(now - puppet.LastPacketAt)) : (double?)null,
                    bufferedSeconds = R((float)puppet.Buffered),
                    extrapolating = puppet.Extrapolating,
                    latest = Vector(puppet.LatestPosition),
                    shownToLatestMeters = hub != null ? Math.Round(Vector3.Distance(hub.transform.position, puppet.LatestPosition), 3) : (double?)null,
                    shown = puppet.Shown.ToString(),
                },
                spawnsForDriver = villager.Spawns,
                releasesForDriver = villager.Releases,
                // The shop it keeps on this game, and whether that is its driver's, registered here (BUG-72)
                shop = hub != null && hub.Dialogue != null && hub.Dialogue.ShopController != null ? hub.Dialogue.ShopController.name : null,
                shopFromDriver = villager.MirroredShop != null ? villager.MirroredShop.name : null,
            });
        }

        NpcService service = NpcService.Local;
        return Json(new
        {
            shared = NpcSync.Shared,
            host = WorldActionService.LocalIsHost,
            villagers,
            talkers = NpcSync.Talkers.Select(t => new { npc = t.Key, t.Value.NpcName, t.Value.Name, t.Value.Actor, seconds = R(nowF - t.Value.Since) }).ToList(),
            localDialogue = NpcSync.LocalDialogue.ToList(),
            // Guests at a shared meal (A-08): whose meal holds them, and those this game's meal drives
            mealGuests = NpcSync.MealGuests.Select(t => new { npc = t.Key, t.Value.NpcName, mealOf = t.Value.Name, t.Value.Actor, seconds = R(nowF - t.Value.Since) }).ToList(),
            localMeal = NpcSync.LocalMeal.ToList(),
            animatedForRemoteHobbits = NpcSync.AnimatedForRemote,
            reachAnimatorUpdates = NpcSync.ReachUpdates,
            // The NPC code's own time per frame: the service's update and every puppet's playback (ms; average, max over the last 10 s)
            frameMs = Math.Round(NpcService.FrameMs, 3),
            frameMsMax = Math.Round(NpcService.FrameMsMax, 3),
            freezes = NpcSync.Freezes,
            orphansReturned = NpcSync.OrphansReturned,
            unfreezes = NpcSync.Unfreezes,
            packetsForUnknownVillager = NpcSync.PacketsWithoutVillager,
            fromWrongDriver = NpcSync.FromWrongDriver,
            propsNotFound = NpcProps.Missing,
            lastEvent = NpcSync.LastEvent,
            packets = service == null ? null : new
            {
                service.PacketsSent,
                service.EntriesSent,
                service.BytesSent,
                lastSentAgoSeconds = service.LastSentAt > 0 ? R((float)(now - service.LastSentAt)) : (double?)null,
                service.PacketsReceived,
                service.EntriesReceived,
                service.BytesReceived,
                lastReceivedAgoSeconds = service.LastReceivedAt > 0 ? R((float)(now - service.LastReceivedAt)) : (double?)null,
                service.Relayed,
                service.Unreadable,
            },
            talk = NpcTalkReport(),
            bells = BellsReport(filter),
            ringing = NpcBells.Holds.Select(h => new { npc = h.Key, h.Value.NpcName, seconds = R(nowF - h.Value.Since), h.Value.DialogueStarted }).ToList(),
            shopkeepersFromDrivers = new { registered = NpcShops.Registered, deregistered = NpcShops.Deregistered, liveShops = NpcShops.LiveShops, liveCounters = NpcShops.LiveCounters },
        });
    }

    /// <summary>Every loaded shop service bell (BUG-72): its villager, whether it calls the villager or is the villager's Talk, its ring and fade.</summary>
    private static List<object> BellsReport(string filter)
    {
        List<object> bells = new List<object>();
        foreach (ServiceBell bell in UnityEngine.Object.FindObjectsOfType<ServiceBell>())
        {
            string npc = bell.m_NPCConfig != null ? bell.m_NPCConfig.ID : null;
            if (!string.IsNullOrEmpty(filter) && (npc == null || npc.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0))
            {
                continue;
            }

            ServiceBellShopKeeperSequence sequence = bell.GetComponent<ServiceBellShopKeeperSequence>();
            bool? canRing = null;
            try
            {
                canRing = bell.CanInteractWithServiceBell();
            }
            catch (Exception)
            {
                // the game's own check threw (before BUG-72's fix, a puppet's missing scenario)
            }

            bells.Add(new
            {
                npc,
                position = Vector(bell.transform.position),
                mode = bell.m_InteractionMode.ToString(),
                shopkeeperRegistered = bell.m_IsNPCRegistered,
                rung = bell.m_ServiceBellRung,
                activityIndex = bell.m_CurrentActivityIndex,
                canRing,
                promptShown = bell.m_InteractionTips != null && bell.m_InteractionTips.Active,
                promptEnabled = bell.m_InteractionTip != null && bell.m_InteractionTip.Enabled,
                sequence = sequence == null ? null : new
                {
                    fadeOutAtActivity = sequence.m_FadeInAtActivityIndex,
                    fadeOutSeconds = sequence.m_FadeInDuration,
                    minBlackoutSeconds = sequence.m_MinBlackoutDuration,
                    fadeInAtActivity = sequence.m_FadeOutAtActivityIndex,
                    fadeInSeconds = sequence.m_FadeOutDuration,
                },
            });
        }

        return bells;
    }

    private static string PlayerName(int actor)
    {
        return WorldActionService.PlayersInRoom().FirstOrDefault(p => p.ActorID == actor)?.Name ?? ("actor " + actor);
    }

    /// <summary>Talking to villagers (A-02), for multiplayer_status worldActions.</summary>
    private static object NpcTalkReport() => new
    {
        talkers = NpcSync.Talkers.Select(t => new { npc = t.Key, t.Value.NpcName, talker = t.Value.Name, actor = t.Value.Actor }).ToList(),
        localDialogue = NpcSync.LocalDialogue.ToList(),
        requested = NpcTalkHandler.Requested,
        granted = NpcTalkHandler.Granted,
        refused = NpcTalkHandler.Refused,
        refusedOwn = NpcTalkHandler.RefusedOwn,
        announcedAsHost = NpcTalkHandler.AnnouncedHere,
        decidedForOthers = NpcTalkHandler.DecidedForOthers,
        appliedFromOthers = NpcTalkHandler.AppliedFromOthers,
        lastAction = NpcTalkHandler.LastAction,
        lastRefusal = NpcTalkHandler.LastRefusal,
        tests = s_TestTalks.Select(t => new { npc = t.Npc, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, outcome = t.Outcome }).ToList(),
        // Rings of shop service bells (BUG-72)
        bells = new
        {
            rung = NpcBells.Rung,
            requested = NpcBells.Requested,
            granted = NpcBells.Granted,
            refused = NpcBells.Refused,
            refusedOwn = NpcBells.RefusedOwn,
            givenUp = NpcBells.GivenUp,
            lateDialoguesSkipped = NpcBells.DialoguesSkipped,
            ringing = NpcBells.Holds.Keys.ToList(),
            lastEvent = NpcBells.LastEvent,
            screen = NpcBells.ScreenState(),
            tests = s_TestBells.Select(t => new { npc = t.Npc, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, outcome = t.Outcome }).ToList(),
        },
    };

    private static string TestBellTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string npc = Str(args, "npc") ?? throw new ArgumentException("give 'npc': part of the bell's villager's id or name");
        if (!Singleton<NPCManager>.Exists)
        {
            throw new InvalidOperationException("no world loaded");
        }

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestTalk test = new TestTalk { Npc = npc, FiresAtMs = firesAt, NoShopkeeper = args["noShopkeeper"] != null && (bool)args["noShopkeeper"] };
        s_TestBells.Add(test);
        if (s_TestBells.Count > 10)
        {
            s_TestBells.RemoveAt(0);
        }

        RunTestBell(test).Forget();
        return Json(new { scheduled = npc, firesAtMs = firesAt, inMs = firesAt - nowMs });
    }

    private static async UniTaskVoid RunTestBell(TestTalk test)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= test.FiresAtMs);
        test.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            ServiceBell bell = UnityEngine.Object.FindObjectsOfType<ServiceBell>().FirstOrDefault(b =>
                b.m_NPCConfig != null && (b.m_NPCConfig.ID.IndexOf(test.Npc, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                          b.m_NPCConfig.name.IndexOf(test.Npc, StringComparison.OrdinalIgnoreCase) >= 0));
            if (bell == null)
            {
                test.Outcome = "no loaded bell for that villager";
                return;
            }

            if (test.NoShopkeeper)
            {
                NpcBells.TestNoShopkeeper = bell.m_NPCConfig.ID;
            }

            int refusedBefore = NpcBells.RefusedOwn;
            int rungBefore = NpcBells.Rung;
            ((Interactable.IVerbQuickInteract)bell).QuickInteractEnd(bell.m_Interactable, Holdable.QuickUsingEndReason.Used, null);
            test.Outcome = NpcBells.RefusedOwn > refusedBefore
                ? $"refused here: {NpcBells.LastEvent}"
                : NpcBells.Rung > rungBefore
                    ? $"rang {bell.m_NPCConfig.ID}'s bell (this game's ring)"
                    : WorldActionService.HasPending(WorldActionKind.NpcTalk, NpcSync.TargetOf(bell.m_NPCConfig.ID, NpcTalkAction.Op.Start))
                        ? $"asked the host to ring {bell.m_NPCConfig.ID}'s bell (see worldActions.npcTalk.bells)"
                        : $"the game's ring ran for {bell.m_NPCConfig.ID}";
        }
        catch (Exception e)
        {
            test.Outcome = "threw: " + e.Message;
        }
    }

    private static string TestTalkTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string npc = Str(args, "npc") ?? throw new ArgumentException("give 'npc': part of the villager's id or name");
        if (!Singleton<NPCManager>.Exists)
        {
            throw new InvalidOperationException("no world loaded");
        }

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestTalk test = new TestTalk { Npc = npc, FiresAtMs = firesAt };
        s_TestTalks.Add(test);
        if (s_TestTalks.Count > 10)
        {
            s_TestTalks.RemoveAt(0);
        }

        RunTestTalk(test).Forget();
        return Json(new { scheduled = npc, firesAtMs = firesAt, inMs = firesAt - nowMs });
    }

    private static async UniTaskVoid RunTestTalk(TestTalk test)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= test.FiresAtMs);
        test.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            NpcSync.Villager villager = NpcSync.Villagers.Values.FirstOrDefault(v =>
                v.Id.IndexOf(test.Npc, StringComparison.OrdinalIgnoreCase) >= 0 || NpcSync.NameOf(v).IndexOf(test.Npc, StringComparison.OrdinalIgnoreCase) >= 0);
            NPCHub hub = NpcSync.HubOf(villager);
            if (villager == null || hub == null || hub.Dialogue == null)
            {
                test.Outcome = villager == null ? "no such villager" : "the villager is not out here";
                return;
            }

            int refusedBefore = NpcTalkHandler.RefusedOwn;
            ((Interactable.IVerbQuickInteract)hub.Dialogue).QuickInteractEnd(hub.Interactable, Holdable.QuickUsingEndReason.Used, null);
            test.Outcome = NpcTalkHandler.RefusedOwn > refusedBefore
                ? $"refused here: {NpcTalkHandler.LastRefusal}"
                : WorldActionService.HasPending(WorldActionKind.NpcTalk, NpcSync.TargetOf(villager.Id, NpcTalkAction.Op.Start))
                    ? $"asked the host to talk to {NpcSync.NameOf(villager)} (see worldActions.npcTalk)"
                    : $"the game's Use ran for {NpcSync.NameOf(villager)}";
        }
        catch (Exception e)
        {
            test.Outcome = "threw: " + e.Message;
        }
    }

    /// <summary>Bytes and packets per packet code between two snapshots of the transports' counters, per second.</summary>
    private static object TrafficReport(Dictionary<PacketCodes, TrafficCounter.Totals> before, Dictionary<PacketCodes, TrafficCounter.Totals> after, double seconds)
    {
        if (seconds <= 0)
        {
            seconds = 1;
        }

        List<object> codes = new List<object>();
        long sentBytes = 0, receivedBytes = 0, sentPackets = 0, receivedPackets = 0;
        foreach (KeyValuePair<PacketCodes, TrafficCounter.Totals> pair in after.OrderBy(p => p.Key.ToString()))
        {
            before.TryGetValue(pair.Key, out TrafficCounter.Totals start);
            long sb = pair.Value.SentBytes - start.SentBytes;
            long sp = pair.Value.SentPackets - start.SentPackets;
            long rb = pair.Value.ReceivedBytes - start.ReceivedBytes;
            long rp = pair.Value.ReceivedPackets - start.ReceivedPackets;
            if (sp == 0 && rp == 0)
            {
                continue;
            }

            sentBytes += sb;
            receivedBytes += rb;
            sentPackets += sp;
            receivedPackets += rp;
            codes.Add(new
            {
                code = pair.Key.ToString(),
                sentBytesPerSecond = Math.Round(sb / seconds, 1),
                sentPacketsPerSecond = Math.Round(sp / seconds, 2),
                receivedBytesPerSecond = Math.Round(rb / seconds, 1),
                receivedPacketsPerSecond = Math.Round(rp / seconds, 2),
                averageSentBytes = sp > 0 ? Math.Round((double)sb / sp, 1) : (double?)null,
                averageReceivedBytes = rp > 0 ? Math.Round((double)rb / rp, 1) : (double?)null,
            });
        }

        return new
        {
            seconds = Math.Round(seconds, 2),
            note = "the game packets this game handed to the transport and received (wire format with the 9-byte header; not the transport's own framing, acks or relayed copies)",
            sentBytesPerSecond = Math.Round(sentBytes / seconds, 1),
            sentPacketsPerSecond = Math.Round(sentPackets / seconds, 2),
            receivedBytesPerSecond = Math.Round(receivedBytes / seconds, 1),
            receivedPacketsPerSecond = Math.Round(receivedPackets / seconds, 2),
            codes,
        };
    }
}
