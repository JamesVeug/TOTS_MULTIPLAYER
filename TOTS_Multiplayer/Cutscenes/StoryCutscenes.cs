using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Articy.Unity.Interfaces;
using Cysharp.Threading.Tasks;
using RealtimeService;
using TotS;
using TotS.Quests;
using TotS.UI;
using UnityEngine;
using UnityEngine.AI;

namespace Multiplayer;

/// <summary>
/// The story's quest cutscenes watched together (backlog A-01, A-09's open question; <c>docs/systems/19-quests.md</c>).
/// <list type="bullet">
/// <item><b>Every game plays it at once:</b> a quest cutscene (<c>QuestCutscene</c> with a timeline) starts on every game in the
/// room as its quest starts there, the acting player's game as the game has it; on the others the player is warped beside the
/// cutscene's spot when it warps the player (1.2 m apart, on the NavMesh), and a player busy in a dialogue, a menu or another
/// cutscene starts it once free in the world (the quest still active).</item>
/// <item><b>The story waits for everyone:</b> the host completes the cutscene's quest only when every player in the room has
/// finished watching it (their game's completion of it: the timeline's end or its skip), a player who leaves no longer
/// counted, and at most 60 s after the first one finished (a player still watching then has it cut short, as the game does
/// when a cutscene's quest ends).</item>
/// </list>
/// Cutscene manager scenes (<c>QuestTriggerCutscene</c>: the intro only in this build) and quest timelines stay the acting
/// player's (<see cref="Quest_Patches"/>).
/// </summary>
public static class StoryCutscenes
{
    private const float HoldSeconds = 60f;
    private const float Spacing = 1.2f;

    private sealed class Held
    {
        public ulong QuestId;
        public string Name;
        public List<ulong> PinIds = new List<ulong>();
        public readonly HashSet<int> Finished = new HashSet<int>();
        public float FirstFinishedAt;
    }

    // Quests whose QuestCutscene (with a timeline) started on this game
    private static readonly Dictionary<ulong, string> s_Known = new Dictionary<ulong, string>();

    // On the host: a cutscene quest some players have finished, waiting for the others
    private static readonly Dictionary<ulong, Held> s_Held = new Dictionary<ulong, Held>();

    // A busy player's cutscenes, started once free
    private static readonly List<(QuestCutscene Cutscene, QuestBehaviour Quest)> s_Deferred = new List<(QuestCutscene, QuestBehaviour)>();

    private static bool s_Releasing;
    private static bool s_RunningDeferred;

    // ---- counts for the status
    public static int StartedHere { get; private set; }
    public static int StartedForOthers { get; private set; }
    public static int WarpedBeside { get; private set; }
    public static int Deferred { get; private set; }
    public static int DeferredStarted { get; private set; }
    public static int Holds { get; private set; }
    public static int ReleasedAll { get; private set; }
    public static int ReleasedTimeout { get; private set; }
    public static string LastRelease { get; private set; }

    public static bool IsStoryCutscene(ulong questId) => s_Known.ContainsKey(questId);

    // ------------------------------------------------------------------ every game: starting it

    /// <summary>
    /// The game's <c>QuestCutscene.DoActivated</c>: false (deferred) when another player acted and this game's player is busy;
    /// it starts once they are free in the world.
    /// </summary>
    public static bool OnActivated(QuestCutscene cutscene, QuestBehaviour sender)
    {
        IQuest quest = sender?.Quest;
        if (cutscene == null || quest == null || cutscene.m_Director == null)
        {
            return true; // no timeline: the game completes its quest at once
        }

        s_Known[quest.ID] = cutscene.m_Director.name;
        if (!WorldActionService.InSharedWorld)
        {
            return true;
        }

        bool acting = QuestSync.ActsHere(quest.ID);
        if (!acting && !s_RunningDeferred && !SessionNotice.PlayerIsFree())
        {
            s_Deferred.RemoveAll(d => d.Cutscene == cutscene);
            s_Deferred.Add((cutscene, sender));
            Deferred++;
            QuestSync.Note($"Story cutscene {cutscene.m_Director.name} ({QuestSync.Name(quest as QuestManager.Quest)}): this player is busy; it starts once they are free.");
            return false;
        }

        if (acting)
        {
            StartedHere++;
        }
        else
        {
            StartedForOthers++;
        }

        QuestSync.Note($"Story cutscene {cutscene.m_Director.name} ({QuestSync.Name(quest as QuestManager.Quest)}) starts here{(acting ? "" : ", with the player who did the step")}.");
        return true;
    }

    /// <summary>
    /// The game's <c>QuestCutscene.TeleportPlayer</c> on a game whose player did not do the step: the same warp, to a spot
    /// beside the cutscene's (so the hobbits do not stand in each other). Null: the game's own warp goes ahead.
    /// </summary>
    public static UniTask? WarpBeside(QuestCutscene cutscene)
    {
        IQuest quest = cutscene?.m_Quest?.Quest;
        if (quest == null || cutscene.m_TeleportDestination == null || !WorldActionService.InSharedWorld || QuestSync.ActsHere(quest.ID))
        {
            return null;
        }

        return Warp(cutscene, SpotBeside(cutscene.m_TeleportDestination, QuestSync.ActorOf(quest.ID)));
    }

    private static async UniTask Warp(QuestCutscene cutscene, Location destination)
    {
        // As the game's own TeleportPlayer, to another spot
        cutscene.m_WarpingCancellationTokenSource = new CancellationTokenSource();
        Singleton<LongLoadUI>.Instance.StartingLoad();
        try
        {
            WarpedBeside++;
            CharacterMovement.MovementRequestArgs args = new CharacterMovement.MovementRequestArgs(destination);
            await TotS.Player.Instance.Movement.WarpToDestination(args, cutscene.m_WarpingCancellationTokenSource.Token);
        }
        finally
        {
            Singleton<LongLoadUI>.Instance.FinishedLoad();
            cutscene.CleanupCancellationTokenSource();
        }
    }

    /// <summary>Beside the cutscene's spot: the n-th player who did not act, alternately right and left, 1.2 m apart.</summary>
    private static Location SpotBeside(Transform spot, int actingActor)
    {
        List<int> others = ServerHost.Players(WorldActionService.PlayersInRoom()).Select(p => p.ActorID).Where(a => a != actingActor).OrderBy(a => a).ToList();
        int index = Math.Max(0, others.IndexOf(WorldActionService.LocalActorNumber));
        float side = index % 2 == 0 ? 1f : -1f;
        float distance = Spacing * (1 + index / 2);
        Vector3 wanted = spot.position + spot.right * side * distance;
        Vector3 position = NavMesh.SamplePosition(wanted, out NavMeshHit hit, 1.5f, NavMesh.AllAreas) ? hit.position : spot.position;
        return new Location(position, spot.rotation);
    }

    // ------------------------------------------------------------------ the host: the story waits for everyone

    /// <summary>
    /// On the host, the game's <c>CompleteQuestInternal</c> for a story cutscene's quest (its own game's end of it, or a
    /// client's request): the finisher is counted; false (held) while another player in the room has not finished it.
    /// </summary>
    public static bool AllowComplete(QuestManager.Quest quest, List<IOutputPin> pins)
    {
        if (s_Releasing || quest == null || !quest.IsActive || !WorldActionService.InSharedWorld || !WorldActionService.LocalIsHost ||
            !IsStoryCutscene(quest.ID))
        {
            return true;
        }

        int finisher = QuestSync.ScopeActor > 0 ? QuestSync.ScopeActor : WorldActionService.LocalActorNumber;
        if (!s_Held.TryGetValue(quest.ID, out Held held))
        {
            held = new Held { QuestId = quest.ID, Name = s_Known[quest.ID], FirstFinishedAt = Time.realtimeSinceStartup };
            s_Held[quest.ID] = held;
            Holds++;
        }

        held.Finished.Add(finisher);
        if (pins != null && pins.Count > 0)
        {
            held.PinIds = pins.Where(p => p != null).Select(p => p.Id).ToList();
        }

        List<int> waiting = Waiting(held);
        if (waiting.Count == 0)
        {
            s_Held.Remove(quest.ID);
            ReleasedAll++;
            LastRelease = $"{held.Name}: everyone finished";
            QuestSync.Note($"Story cutscene {held.Name}: everyone has finished watching; the story goes on.");

            // The story goes on as the player who did the step, not as the last one to finish watching
            int acting = QuestSync.ActorOf(quest.ID);
            if (acting != finisher)
            {
                CompleteAs(quest, pins, acting);
                return false;
            }

            return true;
        }

        QuestSync.Note($"Story cutscene {held.Name}: actor {finisher} finished; waiting for actor(s) {string.Join(", ", waiting)} (at most {HoldSeconds:0} s).");
        return false;
    }

    private static List<int> Waiting(Held held) =>
        ServerHost.Players(WorldActionService.PlayersInRoom()).Select(p => p.ActorID).Where(a => !held.Finished.Contains(a)).ToList(); // 6.9: not the server

    /// <summary>Every frame (from <see cref="QuestSync.Tick"/>): a busy player's cutscenes once free; the host's holds.</summary>
    public static void Tick()
    {
        if (!WorldActionService.InSharedWorld)
        {
            s_Held.Clear();
            RunDeferred(all: true);
            return;
        }

        if (s_Deferred.Count > 0 && SessionNotice.PlayerIsFree())
        {
            RunDeferred(all: false);
        }

        if (!WorldActionService.LocalIsHost || s_Held.Count == 0)
        {
            return;
        }

        float now = Time.realtimeSinceStartup;
        foreach (Held held in s_Held.Values.ToList())
        {
            bool timeout = now - held.FirstFinishedAt > HoldSeconds;
            if (Waiting(held).Count > 0 && !timeout)
            {
                continue;
            }

            s_Held.Remove(held.QuestId);
            Release(held, timeout ? "60 s after the first finished" : "the players still waiting have left");
        }
    }

    private static void Release(Held held, string why)
    {
        if (!Singleton<QuestManager>.TryGetInstance(out QuestManager quests) || quests == null)
        {
            return;
        }

        QuestManager.Quest quest = quests.GetQuestInternal(held.QuestId);
        if (quest == null || !quest.IsActive)
        {
            return;
        }

        ReleasedTimeout++;
        LastRelease = $"{held.Name}: {why}";
        QuestSync.Note($"Story cutscene {held.Name}: {why}; the story goes on.");
        List<IOutputPin> pins = quest.ArticyObject is IOutputPinsOwner owner && owner.GetOutputPins() is List<IOutputPin> all
            ? all.Where(p => p != null && held.PinIds.Contains(p.Id)).ToList()
            : new List<IOutputPin>();
        if (pins.Count == 0 && quest.ArticyObject is IOutputPinsOwner first && first.GetOutputPins() is List<IOutputPin> list && list.Count > 0)
        {
            pins.Add(list[0]);
        }

        CompleteAs(quest, pins, QuestSync.ActorOf(quest.ID));
    }

    private static void CompleteAs(QuestManager.Quest quest, List<IOutputPin> pins, int actor)
    {
        if (!Singleton<QuestManager>.TryGetInstance(out QuestManager quests) || quests == null)
        {
            return;
        }

        s_Releasing = true;
        try
        {
            QuestSync.RunAs(actor, () => quests.CompleteQuestInternal(quest, pins));
        }
        finally
        {
            s_Releasing = false;
        }
    }

    private static void RunDeferred(bool all)
    {
        if (s_Deferred.Count == 0)
        {
            return;
        }

        List<(QuestCutscene Cutscene, QuestBehaviour Quest)> due = s_Deferred.ToList();
        s_Deferred.Clear();
        s_RunningDeferred = true;
        try
        {
            foreach ((QuestCutscene cutscene, QuestBehaviour quest) in due)
            {
                if (cutscene == null || quest == null || !quest.IsActive)
                {
                    continue; // the quest ended meanwhile: the others finished it
                }

                DeferredStarted++;
                cutscene.DoActivated(quest);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Quests] Starting a deferred story cutscene failed: " + e);
        }
        finally
        {
            s_RunningDeferred = false;
        }
    }

    public static object Report() => new
    {
        known = s_Known.Count,
        startedHere = StartedHere,
        startedForOthers = StartedForOthers,
        warpedBeside = WarpedBeside,
        deferred = Deferred,
        deferredStarted = DeferredStarted,
        deferredNow = s_Deferred.Select(d => d.Cutscene != null ? d.Cutscene.name : "?").ToList(),
        holds = Holds,
        releasedAll = ReleasedAll,
        releasedOther = ReleasedTimeout,
        lastRelease = LastRelease,
        held = s_Held.Values.Select(h => new
        {
            cutscene = h.Name,
            finished = h.Finished.ToList(),
            waitingFor = Waiting(h),
            seconds = Math.Round(Time.realtimeSinceStartup - h.FirstFinishedAt, 1),
        }).ToList(),
    };
}
