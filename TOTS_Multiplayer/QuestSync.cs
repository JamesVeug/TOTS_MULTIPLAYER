using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Articy.Tots;
using Articy.Unity;
using Articy.Unity.Interfaces;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using TotS.Quests;
using TotS.Speech;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Quests and the story (backlog A-01): one story for the household, run by the host.
/// <list type="bullet">
/// <item><b>The host's <c>QuestManager</c> is the story</b> (every quest's state and output pins, the Articy globals): it runs as
/// the game runs it, and every change it makes to a quest's state, and every change to a shared global, is recorded in order and
/// told to everyone (<see cref="WorldActionKind.Quest"/>, Host-sequenced, so a joiner parks what follows its snapshot).</item>
/// <item><b>A client's <c>QuestManager</c> follows the host's</b>: it never moves the story on its own. Whatever on a client would
/// start, complete, reset or cancel a quest (its player's dialogue ending, a quest behaviour seeing its player pick, catch or
/// plant something, a script) is asked of the host instead (the game's entry methods skipped there) and the host does it with
/// the game's own code; then the client takes the host's changes as the game takes a loaded quest's state, its quest clients
/// told (the villager's prompt, the quest tracker, the "new tale" banner). Steps done by any player count.</item>
/// <item><b>The player who acted</b>: every change carries the player whose action caused it (the host's own, or the client whose
/// request the host was doing). What a quest does to "the player" is done only on that player's game (<see cref="ActsHere"/>):
/// a forced dialogue, a reward placeholder, rewards given by the story's scripts (the host passes them on), teleports, the
/// player's animations, cutscenes and timelines, costs taken on activation, the customisation screen, the story's letters and
/// shared-meal invites. Dialogues offered at a villager are offered on every game (A-02: one talker per villager).</item>
/// <item><b>Globals</b>: every Articy global but the <c>Player</c> namespace (each player's hobbit's name, their quest lockdown)
/// is the story's. A client's change (its dialogue's script) holds there at once and is told to the host, which sets it and tells
/// everyone; the last one the host took wins.</item>
/// <item><b>Staying in step</b>: each change list ends with the host's fingerprint of its story; a client whose own differs after
/// applying it (or after the host's fingerprint every 10 s) asks for the host's whole story and makes its own match.</item>
/// </list>
/// </summary>
public static class QuestSync
{
    private const byte Format = 1;

    /// <summary>What a request asks (a client to the host), or what a result is (the host to everyone).</summary>
    public enum Op : byte
    {
        Start = 1,
        Complete = 2,
        Reset = 3,
        Cancel = 4,
        SetGlobal = 5,
        State = 6,

        /// <summary>A quest's counter changed on a client (a catch, a pick, an item...): told, the host's total is everyone's.</summary>
        Count = 7,

        /// <summary>
        /// BUG-94: a client gave a story reward the host passed on to it (its number): told, the host stops keeping it as owed.
        /// </summary>
        RewardGiven = 8,

        /// <summary>A result: the host's changes, in order, with its fingerprint.</summary>
        Changes = 10,

        /// <summary>A result: the host's whole story (an answer to <see cref="State"/>, or the 10 s fingerprint with no entries).</summary>
        WholeState = 11,

        /// <summary>A result: only the host's fingerprint (every 10 s).</summary>
        Fingerprint = 12,
    }

    private enum Entry : byte
    {
        Quest = 1,
        Global = 2,
        Reward = 3,

        /// <summary>A quest's counter, the host's total (<see cref="QuestCounters"/>).</summary>
        Counter = 4,

        /// <summary>
        /// 6.9: on a server's world, a forced dialogue or reward placeholder whose player left, handed to another client (its actor
        /// plays it: <c>QuestDialogueManager.QuestActivated</c> for the quest and the Articy object).
        /// </summary>
        Part = 5,
    }

    /// <summary>Why a client's game moves a quest (a request's last byte): the host picks the acting player by it.</summary>
    [Flags]
    private enum Why : byte
    {
        None = 0,

        /// <summary>A step done by the clock (a day's wait, a shared meal's day): the player who started the step acts.</summary>
        TimeDriven = 1,

        /// <summary>A story bark's barks were heard to the end (<c>completeQuestWhenBarksFinish</c>): the hearer completes it.</summary>
        BarksHeard = 2,
    }

    /// <summary>Which of the game's reward calls a story script made on the host for another player (<see cref="Reward"/>).</summary>
    public enum RewardCall : byte
    {
        Award = 1,
        AwardPoints = 2,
        Mail = 3,
    }

    private sealed class Change
    {
        public Entry Kind;
        public ulong QuestId;
        public QuestState State;
        public int Actor;
        public List<ulong> Pins;
        public string Name;
        public object Value;
        public RewardCall Call;
        public string RewardKey;
        public string TargetKey;
        public string TechnicalName;
        public bool ShowPrompt;
        public bool ShowMassPrompt;
        public int CounterIndex;
        public int CounterValue;

        /// <summary>A reward passed on (BUG-94): its number, the same each time the host sends it, until its game says it gave it.</summary>
        public int RewardNumber;

        /// <summary>A part handed to another client (6.9): its Articy object and whether it starts silently.</summary>
        public ulong PartObject;
        public bool PartSilently;
    }

    /// <summary>
    /// BUG-93 (E-11.1), the host: a forced dialogue or a reward placeholder it left to the client who did the step. If that
    /// player leaves before the quest moves on, the host takes it over.
    /// </summary>
    private sealed class LeftPart
    {
        public QuestDialogueManager Manager;
        public IQuest Quest;
        public ArticyObject Object;
        public bool Silently;
        public int Actor;
        public string UserId;
        public string What;
    }

    /// <summary>
    /// BUG-94 (E-11.2), the host: a story reward passed on to a client, kept until that player's game says it gave it, and sent
    /// again while they are in the room without having said so (a player who left or dropped first gets it when back). In
    /// memory only: not in the save.
    /// </summary>
    private sealed class Owed
    {
        public Change Reward;
        public string UserId;
        public string Name;
        public float SentAt;
        public QuestManager Quests;
    }

    private static readonly List<LeftPart> s_LeftParts = new List<LeftPart>();
    private static readonly Dictionary<int, Owed> s_Owed = new Dictionary<int, Owed>();

    // A client: the passed-on rewards it has given (their numbers), so one sent again is not given twice
    private static readonly HashSet<int> s_GivenRewards = new HashSet<int>();

    /// <summary>A passed-on reward not said to be given is sent again after this long while its player is in the room.</summary>
    private const float OwedResendSeconds = 20f;

    public static int PartsTakenOver { get; private set; }
    public static int RewardsResent { get; private set; }
    public static int RewardsAcknowledged { get; private set; }
    public static int RewardsGivenTwiceSkipped { get; private set; }

    // ---- this game's state
    private static int s_Loading;
    private static int s_Applying;
    private static bool s_ApplyingGlobal;

    /// <summary>The player whose action the host is doing, or whose change a client is applying (0: none; -1: nobody here).</summary>
    private static int s_ScopeActor;

    /// <summary>Who caused each quest's latest start (for a quest client that joins an active quest later).</summary>
    private static readonly Dictionary<ulong, int> s_ActingByQuest = new Dictionary<ulong, int>();

    // The host's changes since it last told them
    private static readonly List<Change> s_Pending = new List<Change>();

    // Collecting the changes of one client's request (the host's Apply): they go out as that request's result
    private static List<Change> s_Collecting;

    private static ulong s_NextTarget;
    private static readonly Dictionary<ulong, float> s_LastAsked = new Dictionary<ulong, float>();
    private static int s_HostActor;
    private static float s_NextHeartbeat;
    private static float s_LastStateAsked = -100f;
    private static ulong s_LastHostFingerprint;

    // This game's requests not answered yet: its own changes are on their way to the host, so its story may differ meanwhile
    private static int s_Outstanding;

    // Inside a step the clock does (a day's wait) or a story bark's end, on this game
    private static int s_TimeDriven;
    private static int s_BarksHeard;

    private static Why CurrentWhy => (s_TimeDriven > 0 ? Why.TimeDriven : Why.None) | (s_BarksHeard > 0 ? Why.BarksHeard : Why.None);

    public static int TimeDrivenSteps { get; private set; }
    public static int BarkSteps { get; private set; }
    public static int CountersRecorded { get; private set; }
    public static int CountersTold { get; private set; }
    public static int CountersApplied { get; private set; }
    public static int CountersDoneForOthers { get; private set; }

    // ---- counts for the status
    public static int ChangesRecorded { get; private set; }
    public static int ChangeListsSent { get; private set; }
    public static int ChangeListsApplied { get; private set; }
    public static int QuestChangesApplied { get; private set; }
    public static int GlobalsApplied { get; private set; }
    public static int RewardsPassedOn { get; private set; }
    public static int RewardsGivenHere { get; private set; }
    public static int Asked { get; private set; }
    public static int AskedSkipped { get; private set; }
    public static int DoneForOthers { get; private set; }
    public static int RefusedForOthers { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int GlobalsTold { get; private set; }
    public static int Mismatches { get; private set; }
    public static int WholeStatesAsked { get; private set; }
    public static int WholeStatesApplied { get; private set; }
    public static int SkippedNotActing { get; private set; }
    public static string LastMismatch { get; private set; }
    public static int ChecksDeferred { get; private set; }

    /// <summary>The host answered one of this game's requests (granted or refused).</summary>
    internal static void Answered() => s_Outstanding = Math.Max(0, s_Outstanding - 1);

    private static readonly List<string> s_Log = new List<string>();

    public static IReadOnlyList<string> Log => s_Log;

    /// <summary>The world is shared and this game is a client: its quests follow the host's.</summary>
    public static bool Following => WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost;

    private static bool Recording => WorldActionService.InSharedWorld && WorldActionService.LocalIsHost && s_Loading == 0;

    /// <summary>The host's actor number as this game knows it (its own on the host).</summary>
    public static int HostActor => WorldActionService.LocalIsHost ? WorldActionService.LocalActorNumber : s_HostActor;

    // ------------------------------------------------------------------ loading

    /// <summary>The game's own read of the quest block (a load, a join): every change in it is the game's own, nothing is asked or told.</summary>
    public static void EnterLoading() => s_Loading++;

    public static void LeaveLoading()
    {
        s_Loading = Math.Max(0, s_Loading - 1);
        if (s_Loading == 0)
        {
            s_ActingByQuest.Clear();
        }
    }

    // ------------------------------------------------------------------ who acts

    /// <summary>
    /// Whether this game's player is the one a quest's "do it to the player" part is for: true outside a shared world; else the
    /// player whose action caused the quest's latest start (the host for its own changes and for anything it did not get from a
    /// client).
    /// </summary>
    public static bool ActsHere(ulong questId)
    {
        if (!WorldActionService.InSharedWorld)
        {
            return true;
        }

        int local = WorldActionService.LocalActorNumber;
        int actor = EffectiveScope != 0 ? EffectiveScope : s_ActingByQuest.TryGetValue(questId, out int known) ? known : UnknownActor(questId);
        bool here = actor == local;
        if (!here)
        {
            SkippedNotActing++;
        }

        return here;
    }

    public static bool ActsHere(IQuest quest) => quest == null || ActsHere(quest.ID);

    /// <summary>The player whose action the host is doing now, or whose change a client is applying (0: none).</summary>
    internal static int ScopeActor => s_ScopeActor;

    /// <summary>Who caused a quest's latest start (the host when nobody is known).</summary>
    internal static int ActorOf(ulong questId) => s_ActingByQuest.TryGetValue(questId, out int actor) ? actor : UnknownActor(questId);

    /// <summary>
    /// The actor for a quest whose starter this session does not know: the starter the save remembers, if in the room (6.9); on a
    /// server's world the client <see cref="ServerHost.DefaultActor"/> names (-1: none, so nobody acts); else the host.
    /// </summary>
    private static int UnknownActor(ulong questId)
    {
        if (s_StarterUsers.TryGetValue(questId, out string user))
        {
            IPlayer starter = WorldActionService.PlayerByUserId(user);
            if (starter != null && !ServerHost.IsServerActor(starter.ActorID))
            {
                return starter.ActorID;
            }
        }

        return ServerHost.HostIsServer ? ServerHost.DefaultActor : HostActor;
    }

    // 6.9: who started each quest, by user ID, from the save (actor numbers change from session to session)
    private static Dictionary<ulong, string> s_StarterUsers = new Dictionary<ulong, string>();

    /// <summary>The save's quest starters (6.9; null: none). Read with the mod's block.</summary>
    internal static void RestoreStarters(Dictionary<ulong, string> starters) => s_StarterUsers = starters ?? new Dictionary<ulong, string>();

    /// <summary>Who started each quest, by user ID, for the save: this session's acting players, then the save's for the rest (6.9).</summary>
    internal static Dictionary<ulong, string> StartersForSave()
    {
        Dictionary<ulong, string> starters = new Dictionary<ulong, string>(s_StarterUsers);
        foreach (KeyValuePair<ulong, int> acting in s_ActingByQuest)
        {
            string user = acting.Value == WorldActionService.LocalActorNumber ? NetworkPlayerSaveDataManager.LocalUserID : WorldActionService.UserIdOf(acting.Value);
            if (user != null && !ServerHost.IsServerUser(user))
            {
                starters[acting.Key] = user;
            }
        }

        return starters;
    }

    /// <summary>This session's acting players into the saved starters, before they are forgotten (the room emptied).</summary>
    private static void RememberStarters()
    {
        foreach (KeyValuePair<ulong, string> starter in StartersForSave())
        {
            s_StarterUsers[starter.Key] = starter.Value;
        }
    }

    /// <summary>Runs <paramref name="action"/> as caused by <paramref name="actor"/> (the host's changes in it are told as theirs).</summary>
    internal static void RunAs(int actor, Action action)
    {
        int previous = s_ScopeActor;
        s_ScopeActor = actor == WorldActionService.LocalActorNumber ? 0 : actor;
        try
        {
            action();
        }
        finally
        {
            s_ScopeActor = previous;
        }
    }

    /// <summary>
    /// The player whose action the host is doing: this mod's scope, else the player whose world action the host is deciding
    /// (a meal invited, a purchase: what the story does then is theirs).
    /// </summary>
    private static int EffectiveScope => s_ScopeActor != 0 ? s_ScopeActor : WorldActionService.ApplyingFor;

    /// <summary>The player a change happening now is caused by.</summary>
    private static int CurrentActor => EffectiveScope > 0 ? EffectiveScope : WorldActionService.LocalIsHost ? HostsOwnActor : s_HostActor;

    /// <summary>The actor for the host's own changes: the host, or on a server a client (6.9; the server itself when none).</summary>
    private static int HostsOwnActor => ServerHost.HostIsServer && ServerHost.DefaultActor > 0 ? ServerHost.DefaultActor : WorldActionService.LocalActorNumber;

    private static bool InRoom(int actor) => actor > 0 && (actor == WorldActionService.LocalActorNumber || WorldActionService.UserIdOf(actor) != null);

    /// <summary>
    /// The player a step the clock does is for (A-01): the player who started it (whose action began the wait), if still in
    /// the room; else the host.
    /// </summary>
    private static int TimeActorOf(ulong questId)
    {
        int starter = s_ActingByQuest.TryGetValue(questId, out int actor) ? actor : UnknownActor(questId);
        if (InRoom(starter) && !ServerHost.IsServerActor(starter))
        {
            return starter;
        }

        // 6.9: on a server's world a client in the room acts (-1: none, so nobody does)
        return ServerHost.HostIsServer ? ServerHost.DefaultActor : WorldActionService.LocalActorNumber;
    }

    /// <summary>
    /// A step the clock does is about to run (a day's wait, a shared meal's day: the game's date-change handlers). On the host
    /// it acts as the player who started the step; a client that asks says so. Returns the scope to restore.
    /// </summary>
    public static int BeginTimeDriven(IQuest quest)
    {
        s_TimeDriven++;
        int previous = s_ScopeActor;
        if (quest != null && WorldActionService.InSharedWorld && WorldActionService.LocalIsHost && s_Loading == 0)
        {
            int actor = TimeActorOf(quest.ID);
            s_ScopeActor = actor == WorldActionService.LocalActorNumber ? 0 : actor;
        }

        return previous;
    }

    public static void EndTimeDriven(int previous)
    {
        s_TimeDriven = Math.Max(0, s_TimeDriven - 1);
        s_ScopeActor = previous;
    }

    /// <summary>A story bark's barks have all played here (<c>QuestBarks.BarksExpired</c>): a client asks the host to complete it.</summary>
    public static void BeginBarksHeard() => s_BarksHeard++;

    public static void EndBarksHeard() => s_BarksHeard = Math.Max(0, s_BarksHeard - 1);

    // ------------------------------------------------------------------ the host records

    /// <summary>A quest is about to start (the game's <c>StartInternal</c>): remember who caused it before its clients are told.</summary>
    public static void BeforeStart(QuestManager.Quest quest)
    {
        if (quest != null && WorldActionService.InSharedWorld && s_Loading == 0 && WorldActionService.LocalIsHost)
        {
            s_ActingByQuest[quest.ID] = CurrentActor;
        }
    }

    /// <summary>A quest's state changed on the host (the game's own code): recorded for everyone.</summary>
    public static void OnQuestChanged(QuestManager.Quest quest, QuestState before)
    {
        if (quest == null || !Recording || quest.State == before && quest.State != QuestState.Complete)
        {
            return;
        }

        List<ulong> pins = quest.State == QuestState.Complete && quest.CompletePins != null ? quest.CompletePins.ToList() : null;
        Add(new Change { Kind = Entry.Quest, QuestId = quest.ID, State = quest.State, Actor = CurrentActor, Pins = pins });
    }

    private static void Add(Change change)
    {
        ChangesRecorded++;
        (s_Collecting ?? s_Pending).Add(change);
    }

    /// <summary>
    /// An Articy global was set (outside the dialogue's forecasts): the host records it for everyone; a client tells the host.
    /// The <c>Player</c> namespace stays each game's.
    /// </summary>
    public static void OnGlobalChanged(string name, object value)
    {
        if (string.IsNullOrEmpty(name) || s_Loading > 0 || s_ApplyingGlobal || !WorldActionService.InSharedWorld || !IsShared(name))
        {
            return;
        }

        if (WorldActionService.LocalIsHost)
        {
            Add(new Change { Kind = Entry.Global, Name = name, Value = value, Actor = CurrentActor });
            return;
        }

        byte[] data = Request(Op.SetGlobal, w => WriteValue(w, name, value));
        if (WorldActionService.Request(WorldActionKind.Quest, "", "quests", NextTarget(Op.SetGlobal), data, $"{name} = {value}"))
        {
            s_Outstanding++;
            GlobalsTold++;
        }
    }

    public static bool IsShared(string globalName) => !globalName.StartsWith("Player.", StringComparison.Ordinal);

    /// <summary>
    /// A story script on the host gives a reward while the host does another player's action: that player's game gives it
    /// (the host's player gets nothing). False: not passed on, the game's own call goes ahead.
    /// </summary>
    public static bool PassOnReward(RewardCall call, string rewardKey, string targetKey, string technicalName, bool showPrompt, bool showMassPrompt)
    {
        int scope = EffectiveScope;
        if (!Recording || scope <= 0 || scope == WorldActionService.LocalActorNumber)
        {
            return false;
        }

        RewardsPassedOn++;
        Change reward = new Change
        {
            Kind = Entry.Reward, Actor = scope, Call = call, RewardKey = rewardKey ?? "", TargetKey = targetKey ?? "", TechnicalName = technicalName ?? "",
            ShowPrompt = showPrompt, ShowMassPrompt = showMassPrompt, RewardNumber = NewRewardNumber(),
        };
        Add(reward);
        string userId = WorldActionService.UserIdOf(scope);
        if (userId != null && Singleton<QuestManager>.TryGetInstance(out QuestManager owedIn))
        {
            // BUG-94: kept until their game says it gave it
            s_Owed[reward.RewardNumber] = new Owed { Reward = reward, UserId = userId, Name = NameOfActor(scope), SentAt = Time.realtimeSinceStartup, Quests = owedIn };
        }

        Note($"Reward {call} \"{rewardKey}\" ({targetKey}{technicalName}) given by the story for actor {scope}: passed on to their game.");
        return true;
    }

    /// <summary>A quest's counter changed on the host (any player's action it counted, or a client's told change): everyone takes the total.</summary>
    internal static void RecordCounter(QuestManager.Quest quest, int index, int value)
    {
        if (quest == null || !WorldActionService.InSharedWorld || !WorldActionService.LocalIsHost || s_Loading > 0)
        {
            return;
        }

        CountersRecorded++;
        Add(new Change { Kind = Entry.Counter, QuestId = quest.ID, CounterIndex = index, CounterValue = value, Actor = CurrentActor });
    }

    /// <summary>A quest's counter changed on a client by its own player's action: told to the host (an amount, or a value set).</summary>
    internal static void TellCounter(QuestManager.Quest quest, int index, int amount, bool set)
    {
        if (quest == null || !Following)
        {
            return;
        }

        byte[] data = Request(Op.Count, w =>
        {
            w.Write(quest.ID);
            w.Write(index);
            w.Write(amount);
            w.Write(set);
        });
        if (WorldActionService.Request(WorldActionKind.Quest, "", "quests", NextTarget(Op.Count), data, $"counter of {Name(quest)}"))
        {
            s_Outstanding++;
            CountersTold++;
            Note($"Counter {index} of {Name(quest)} {(set ? "set to" : "+")}{amount}: told the host.");
        }
    }

    /// <summary>
    /// This game is applying a change of the host's that another player caused (what the game counts then is theirs); a change
    /// this game's player caused is applied with this player acting (its letter sent here, counted here).
    /// </summary>
    internal static bool Applying => s_Applying > 0 && s_ScopeActor != WorldActionService.LocalActorNumber;

    /// <summary>This game is applying the host's quest changes (whoever caused them: <see cref="Applying"/> says).</summary>
    internal static bool InApply => s_Applying > 0;

    /// <summary>Every frame: the host tells its changes, and its fingerprint every 10 s; outside a shared world nothing is kept.</summary>
    public static void Tick()
    {
        StoryCutscenes.Tick();
        if (!WorldActionService.InSharedWorld)
        {
            s_Pending.Clear();
            if (s_ActingByQuest.Count > 0 && s_Loading == 0 && s_Applying == 0)
            {
                RememberStarters(); // 6.9: kept by user ID, saved with the story
                s_ActingByQuest.Clear();
            }

            // BUG-93: the last other player left: the parts left to them are this game's now (it is the story's only game)
            TakeOverLeftParts();
            return;
        }

        if (!WorldActionService.LocalIsHost)
        {
            return;
        }

        if (s_Pending.Count > 0)
        {
            FlushPending();
        }

        TakeOverLeftParts();
        ResendOwedRewards();

        float now = Time.realtimeSinceStartup;
        if (now >= s_NextHeartbeat)
        {
            s_NextHeartbeat = now + 10f;
            if (Singleton<QuestManager>.TryGetInstance(out QuestManager quests) && quests != null)
            {
                WorldActionService.Announce(WorldActionKind.Quest, "", "quests", NextTarget(Op.Fingerprint),
                    Result(Op.Fingerprint, w => { w.Write(Fingerprint(quests)); w.Write(WorldActionService.LocalActorNumber); }), quiet: true);
            }
        }
    }

    private static void FlushPending()
    {
        if (s_Pending.Count == 0 || !Singleton<QuestManager>.TryGetInstance(out QuestManager quests) || quests == null)
        {
            s_Pending.Clear();
            return;
        }

        List<Change> changes = s_Pending.ToList();
        s_Pending.Clear();
        ChangeListsSent++;
        WorldActionService.Announce(WorldActionKind.Quest, "", "quests", NextTarget(Op.Changes), ChangesResult(changes, quests));
        Note($"Told everyone {Describe(changes)}.");
    }

    // ------------------------------------------------------------------ a client asks

    /// <summary>
    /// A client's game would start, complete, reset or cancel a quest (the game's entry methods): false (skipped here) in a
    /// shared world, the host asked instead when this game's player is the one acting; true (the game goes ahead) otherwise.
    /// </summary>
    public static bool AllowLocal(Op op, QuestManager.Quest quest, List<IOutputPin> pins)
    {
        if (s_Loading > 0 || !Following || quest == null)
        {
            return true;
        }

        Why why = CurrentWhy;
        if (!WantsAsking(op, quest, why))
        {
            AskedSkipped++;
            return false;
        }

        // While a change from the host is applied here, only the acting player's game asks for what its quest clients do then
        if (s_Applying > 0 && s_ScopeActor != WorldActionService.LocalActorNumber)
        {
            AskedSkipped++;
            return false;
        }

        // A quest behaviour that polls (every frame) asks once, and again only after 3 s (its ask was refused, or lost)
        ulong target = Target(op, quest.ID);
        float now = Time.realtimeSinceStartup;
        if (s_LastAsked.TryGetValue(target, out float askedAt) && now - askedAt < 3f)
        {
            AskedSkipped++;
            return false;
        }

        s_LastAsked[target] = now;
        List<ulong> pinIds = pins?.Where(p => p != null).Select(p => p.Id).ToList() ?? new List<ulong>();
        byte[] data = Request(op, w =>
        {
            w.Write(quest.ID);
            w.Write(pinIds.Count);
            foreach (ulong pin in pinIds)
            {
                w.Write(pin);
            }

            w.Write((byte)why);
        });

        if (WorldActionService.Request(WorldActionKind.Quest, "", "quests", target, data, $"{op} {Name(quest)}"))
        {
            s_Outstanding++;
            Asked++;
            Note($"{op} {Name(quest)}{(pinIds.Count > 0 ? $" (pin {string.Join(",", pinIds.Select(p => p.ToString("X")))})" : "")}" +
                 $"{(why != Why.None ? $" ({why})" : "")}: asked the host.");
        }
        else
        {
            AskedSkipped++;
        }

        return false;
    }

    private static bool WantsAsking(Op op, QuestManager.Quest quest, Why why)
    {
        // Ambient barks reset and restart themselves on every game: the host's own do it for the story. A story bark whose
        // barks a player heard to the end is completed for that player (whoever's game heard them first).
        if (quest.ArticyObject is IObjectWithFeatureQuestBarks || quest.ArticyObject is BarkFragment)
        {
            return op == Op.Complete && (why & Why.BarksHeard) != 0 && quest.IsActive;
        }

        switch (op)
        {
            case Op.Start:
                return quest.IsIdle;
            case Op.Complete:
                return !quest.IsCancelled && !(quest.IsComplete && !quest.m_AccumulatingOutputPins);
            case Op.Reset:
                return !quest.IsIdle;
            case Op.Cancel:
                return !quest.IsComplete && !quest.IsCancelled;
            default:
                return false;
        }
    }

    /// <summary>A client asks for the host's whole story (its own differs).</summary>
    private static void AskWholeState(string why)
    {
        float now = Time.realtimeSinceStartup;
        if (now - s_LastStateAsked < 5f)
        {
            return;
        }

        s_LastStateAsked = now;
        if (WorldActionService.Request(WorldActionKind.Quest, "", "quests", NextTarget(Op.State), Request(Op.State, null), "state"))
        {
            s_Outstanding++;
            WholeStatesAsked++;
            Note($"Asked the host for its whole story ({why}).");
        }
    }

    // ------------------------------------------------------------------ the host decides

    internal static string Validate(WorldAction request, out string reasonCode)
    {
        reasonCode = null;
        ReadRequest(request.Data, out Op op, out ulong questId, out _, out _, out _, out Why why, out _);
        if (op == Op.SetGlobal || op == Op.State || op == Op.Count || op == Op.RewardGiven)
        {
            return null; // told: a counter the host no longer shows is left (QuestCounters.ApplyTold logs it)
        }

        if (!Singleton<QuestManager>.TryGetInstance(out QuestManager quests) || quests == null)
        {
            reasonCode = WorldAction.Reasons.NotReady;
            return "no world here";
        }

        QuestManager.Quest quest = quests.GetQuestInternal(questId);
        if (quest == null)
        {
            reasonCode = WorldAction.Reasons.Unknown;
            return $"no quest {questId:X}";
        }

        if (!WantsAsking(op, quest, why))
        {
            reasonCode = WorldAction.Reasons.Gone;
            return $"{Name(quest)} is {quest.State} here";
        }

        return null;
    }

    /// <summary>The host does a client's request with the game's own code; its changes are the result everyone applies.</summary>
    internal static byte[] Apply(WorldAction request)
    {
        ReadRequest(request.Data, out Op op, out ulong questId, out List<ulong> pinIds, out string name, out object value, out Why why,
            out (int Index, int Amount, bool Set) count);
        Singleton<QuestManager>.TryGetInstance(out QuestManager quests);
        if (op == Op.State)
        {
            WholeStatesAsked++;
            Note($"{request.RequesterName} asked for the whole story: sent.");
            return quests != null ? WholeStateResult(quests) : Result(Op.WholeState, null);
        }

        if (op == Op.RewardGiven)
        {
            // BUG-94: no longer owed
            int number = count.Index;
            if (s_Owed.TryGetValue(number, out Owed owed))
            {
                s_Owed.Remove(number);
                RewardsAcknowledged++;
                Note($"{request.RequesterName} gave the story's reward \"{owed.Reward.RewardKey}\" (#{number}): no longer owed.");
            }

            return Result(Op.Changes, w => w.Write(0));
        }

        // Changes the host made itself before this request go out first, in order
        FlushPending();
        List<Change> changes = new List<Change>();
        int previousScope = s_ScopeActor;
        List<Change> previousCollecting = s_Collecting;
        s_Collecting = changes;
        s_ScopeActor = request.RequesterActor;
        if ((why & Why.TimeDriven) != 0 && quests != null)
        {
            // A step the clock did, asked by a client whose day changed first: it is for the player who started it
            int actor = TimeActorOf(questId);
            s_ScopeActor = actor == WorldActionService.LocalActorNumber ? 0 : actor;
            TimeDrivenSteps++;
        }

        try
        {
            if (op == Op.Count)
            {
                QuestManager.Quest counted = quests?.GetQuestInternal(questId);
                string done = QuestCounters.ApplyTold(counted, count.Index, count.Amount, count.Set);
                CountersDoneForOthers++;
                Note($"Counter {count.Index} of {Name(counted)} {(count.Set ? "set to" : "+")}{count.Amount} from {request.RequesterName}: {done}.");
            }
            else if (op == Op.SetGlobal)
            {
                SetGlobalHere(name, value, record: false);
                changes.Add(new Change { Kind = Entry.Global, Name = name, Value = value, Actor = request.RequesterActor });
            }
            else if (quests != null)
            {
                QuestManager.Quest quest = quests.GetQuestInternal(questId);
                switch (op)
                {
                    case Op.Start:
                        quests.StartQuest(quest);
                        break;
                    case Op.Complete:
                        quests.CompleteQuestInternal(quest, PinsOf(quest, pinIds));
                        break;
                    case Op.Reset:
                        quests.ResetQuest(quest);
                        break;
                    case Op.Cancel:
                        quests.CancelQuest(quest);
                        break;
                }

                DoneForOthers++;
                BarkSteps += (why & Why.BarksHeard) != 0 ? 1 : 0;
                Note($"{op} {Name(quest)} for {request.RequesterName}{(why != Why.None ? $" ({why})" : "")}: done here, {changes.Count} change(s).");
            }
        }
        finally
        {
            s_ScopeActor = previousScope;
            s_Collecting = previousCollecting;
        }

        ChangeListsSent++;
        return quests != null ? ChangesResult(changes, quests) : Result(Op.Changes, w => w.Write(0));
    }

    internal static void OnRefusedForOthers() => RefusedForOthers++;

    private static List<IOutputPin> PinsOf(QuestManager.Quest quest, List<ulong> pinIds)
    {
        List<IOutputPin> pins = new List<IOutputPin>();
        if (quest?.ArticyObject is IOutputPinsOwner owner && owner.GetOutputPins() is List<IOutputPin> all)
        {
            foreach (ulong id in pinIds)
            {
                IOutputPin pin = all.FirstOrDefault(p => p != null && p.Id == id);
                if (pin != null)
                {
                    pins.Add(pin);
                }
            }

            if (pins.Count == 0 && all.Count > 0 && pinIds.Count == 0)
            {
                pins.Add(all[0]);
            }
        }

        return pins;
    }

    // ------------------------------------------------------------------ every game applies

    internal static void ApplyResult(WorldAction result)
    {
        if (WorldActionService.LocalIsHost)
        {
            return; // the host's own changes
        }

        s_HostActor = result.DoneByActor != 0 ? result.DoneByActor : s_HostActor;
        if (!Singleton<QuestManager>.TryGetInstance(out QuestManager quests) || quests == null)
        {
            return;
        }

        bool ownRequest = result.RequesterActor == WorldActionService.LocalActorNumber;
        using BinaryReader reader = OpenResult(result.Data, out Op op);
        switch (op)
        {
            case Op.Changes:
                ApplyChanges(quests, ReadChanges(reader), ownRequest);
                ulong fingerprint = reader.ReadUInt64();
                CheckFingerprint(quests, fingerprint, "after a change");
                break;
            case Op.Fingerprint:
                CheckFingerprint(quests, reader.ReadUInt64(), "the host's 10 s fingerprint");
                break;
            case Op.WholeState:
                if (reader.BaseStream.Position < reader.BaseStream.Length)
                {
                    ApplyWholeState(quests, reader);
                }

                break;
        }
    }

    private static void ApplyChanges(QuestManager quests, List<Change> changes, bool ownRequest)
    {
        if (changes.Count == 0)
        {
            return;
        }

        ChangeListsApplied++;
        int local = WorldActionService.LocalActorNumber;
        s_Applying++;
        try
        {
            foreach (Change change in changes)
            {
                switch (change.Kind)
                {
                    case Entry.Quest:
                        s_ScopeActor = change.Actor > 0 ? change.Actor : -1;
                        ApplyQuest(quests, quests.GetQuestInternal(change.QuestId), change.State, change.Pins, silently: false, actor: change.Actor);
                        break;
                    case Entry.Global:
                        if (!(ownRequest && change.Actor == local))
                        {
                            SetGlobalHere(change.Name, change.Value, record: true);
                        }

                        break;
                    case Entry.Reward:
                        if (change.Actor == local)
                        {
                            GiveReward(change);
                        }

                        break;
                    case Entry.Counter:
                        if (QuestCounters.ApplyHosts(quests.GetQuestInternal(change.QuestId), change.CounterIndex, change.CounterValue))
                        {
                            CountersApplied++;
                        }

                        break;
                    case Entry.Part:
                        if (change.Actor == local)
                        {
                            PlayHandedPart(quests.GetQuestInternal(change.QuestId), change);
                        }

                        break;
                }
            }
        }
        finally
        {
            s_Applying--;
            s_ScopeActor = 0;
            RaiseChanged(quests);
        }
    }

    /// <summary>
    /// Takes a quest state from the host the way the game takes a loaded one (no flow of its own here): its clients told it
    /// started or ended, the started and completed events and the success prompt as the game shows them.
    /// </summary>
    private static void ApplyQuest(QuestManager quests, QuestManager.Quest quest, QuestState state, List<ulong> pins, bool silently, int actor)
    {
        if (quest == null)
        {
            return;
        }

        QuestState before = quest.State;
        if (state == before && state != QuestState.Complete)
        {
            return;
        }

        QuestChangesApplied++;
        switch (state)
        {
            case QuestState.Active:
                if (before != QuestState.Idle)
                {
                    quest.SetIdleFromLoad();
                }

                s_ActingByQuest[quest.ID] = actor > 0 ? actor : HostActor;
                if (!silently)
                {
                    quests.DoQuestStarted(quest);
                }

                quest.SetActiveFromLoad();
                quest.DoActivated(silently);
                break;
            case QuestState.Complete:
                HashSet<ulong> pinSet = pins != null ? new HashSet<ulong>(pins) : new HashSet<ulong>();
                if (before == QuestState.Complete)
                {
                    if (quest.m_CompletePins == null || !quest.m_CompletePins.SetEquals(pinSet))
                    {
                        quest.m_CompletePins = pinSet;
                    }

                    return;
                }

                quest.SetCompleteFromLoad(pinSet);
                quest.m_AccumulatingOutputPins = false;
                if (!silently)
                {
                    if (quest.ArticyObject is IObjectWithFeatureQuestSuccessPrompt success)
                    {
                        quest.AddQuestSuccessPrompt(success);
                    }

                    quests.DoQuestCompleted(quest);
                }

                break;
            case QuestState.Cancelled:
                quest.SetCanceledFromLoad();
                break;
            case QuestState.Idle:
                quest.SetIdleFromLoad();
                break;
        }

        quests.QuestChangedInternal(quest);
    }

    private static void RaiseChanged(QuestManager quests)
    {
        if (!quests.m_QuestsChanged)
        {
            return;
        }

        quests.m_QuestsChanged = false;
        try
        {
            quests.DoQuestsChanged();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Quests] A listener of the quests' change failed: " + e.Message);
        }
    }

    private static void SetGlobalHere(string name, object value, bool record)
    {
        BaseGlobalVariables globals = ArticyDatabase.DefaultGlobalVariables;
        if (globals == null || string.IsNullOrEmpty(name))
        {
            return;
        }

        try
        {
            object current = globals.Variables.TryGetValue(name, out object c) ? c : null;
            if (Equals(current, value))
            {
                return;
            }

            s_ApplyingGlobal = !WorldActionService.LocalIsHost || !record;
            globals.SetVariableByString(name, value);
            GlobalsApplied++;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Quests] Could not set {name} = {value}: {e.Message}");
        }
        finally
        {
            s_ApplyingGlobal = false;
        }
    }

    private static void GiveReward(Change change)
    {
        WW.ArticyScriptManager scripts = WW.ArticyScriptManager.Instance;
        if (scripts == null)
        {
            return;
        }

        if (change.RewardNumber != 0 && !s_GivenRewards.Add(change.RewardNumber))
        {
            // BUG-94: sent again before the host heard this game gave it: not given twice, said again
            RewardsGivenTwiceSkipped++;
            Note($"Reward {change.Call} \"{change.RewardKey}\" (#{change.RewardNumber}) given here already; telling the host again.");
            TellRewardGiven(change.RewardNumber);
            return;
        }

        TellRewardGiven(change.RewardNumber);
        RewardsGivenHere++;
        try
        {
            switch (change.Call)
            {
                case RewardCall.Award:
                    scripts.InternalAwardReward(change.RewardKey, change.TargetKey, change.TechnicalName, change.ShowPrompt);
                    break;
                case RewardCall.AwardPoints:
                    scripts.InternalAwardPointsReward(change.RewardKey, change.TargetKey, change.ShowPrompt, change.ShowMassPrompt);
                    break;
                case RewardCall.Mail:
                    scripts.MailReward(change.RewardKey, change.TechnicalName);
                    break;
            }

            Note($"Reward {change.Call} \"{change.RewardKey}\" from the story given here (this player did the step).");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Quests] Giving the story's reward {change.RewardKey} failed: {e}");
        }
    }

    // ------------------------------------------------------------------ fingerprint and whole state

    /// <summary>A fingerprint of a game's story: every quest not idle (state and output pins) and every shared global.</summary>
    public static ulong Fingerprint(QuestManager quests)
    {
        ulong hash = 14695981039346656037UL;

        void Mix(ulong v)
        {
            for (int i = 0; i < 8; i++)
            {
                hash ^= (v >> (i * 8)) & 0xFF;
                hash *= 1099511628211UL;
            }
        }

        foreach (QuestManager.Quest quest in quests.m_Quests.Values.Where(q => q != null && !q.IsIdle).OrderBy(q => q.ID))
        {
            Mix(quest.ID);
            Mix((ulong)(int)quest.State);
            if (quest.IsComplete && quest.CompletePins != null)
            {
                foreach (ulong pin in quest.CompletePins.OrderBy(p => p))
                {
                    Mix(pin);
                }
            }
        }

        foreach (KeyValuePair<string, object> global in SharedGlobals())
        {
            foreach (char ch in global.Key)
            {
                Mix(ch);
            }

            Mix((ulong)(global.Value?.ToString() ?? "").GetHashCode());
        }

        return hash;
    }

    private static IEnumerable<KeyValuePair<string, object>> SharedGlobals()
    {
        BaseGlobalVariables globals = ArticyDatabase.DefaultGlobalVariables;
        return globals == null
            ? Enumerable.Empty<KeyValuePair<string, object>>()
            : globals.Variables.Where(v => IsShared(v.Key)).OrderBy(v => v.Key, StringComparer.Ordinal);
    }

    private static void CheckFingerprint(QuestManager quests, ulong hostFingerprint, string when)
    {
        s_LastHostFingerprint = hostFingerprint;
        if (s_Outstanding > 0)
        {
            ChecksDeferred++;
            return; // this game's own changes are still on their way: the answer's fingerprint, or the next one, checks again
        }

        ulong mine = Fingerprint(quests);
        if (mine == hostFingerprint)
        {
            return;
        }

        Mismatches++;
        LastMismatch = $"{DateTime.Now:HH:mm:ss} {when}: here {mine:X16}, host {hostFingerprint:X16}";
        AskWholeState(when + ": the story differs here");
    }

    private static byte[] WholeStateResult(QuestManager quests)
    {
        List<QuestManager.Quest> notIdle = quests.m_Quests.Values.Where(q => q != null && !q.IsIdle).ToList();
        List<KeyValuePair<string, object>> globals = SharedGlobals().ToList();
        using MemoryStream raw = new MemoryStream();
        using (BinaryWriter w = new BinaryWriter(raw, Encoding.UTF8, true))
        {
            w.Write(notIdle.Count);
            foreach (QuestManager.Quest quest in notIdle)
            {
                w.Write(quest.ID);
                w.Write((sbyte)quest.State);
                w.Write(s_ActingByQuest.TryGetValue(quest.ID, out int actor) ? actor : 0);
                List<ulong> pins = quest.IsComplete && quest.CompletePins != null ? quest.CompletePins.ToList() : new List<ulong>();
                w.Write(pins.Count);
                foreach (ulong pin in pins)
                {
                    w.Write(pin);
                }
            }

            w.Write(globals.Count);
            foreach (KeyValuePair<string, object> global in globals)
            {
                WriteValue(w, global.Key, global.Value);
            }

            w.Write(Fingerprint(quests));
        }

        byte[] packed;
        using (MemoryStream output = new MemoryStream())
        {
            using (DeflateStream deflate = new DeflateStream(output, System.IO.Compression.CompressionLevel.Optimal, true))
            {
                deflate.Write(raw.ToArray(), 0, (int)raw.Length);
            }

            packed = output.ToArray();
        }

        Note($"Whole story: {notIdle.Count} quest(s) not idle, {globals.Count} global(s), {raw.Length} bytes ({packed.Length} packed).");
        return Result(Op.WholeState, w =>
        {
            w.Write((int)raw.Length);
            w.Write(packed.Length);
            w.Write(packed);
        });
    }

    private static void ApplyWholeState(QuestManager quests, BinaryReader reader)
    {
        int rawLength = reader.ReadInt32();
        byte[] packed = reader.ReadBytes(reader.ReadInt32());
        byte[] raw = new byte[rawLength];
        using (DeflateStream deflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
        {
            int read = 0;
            while (read < rawLength)
            {
                int n = deflate.Read(raw, read, rawLength - read);
                if (n <= 0)
                {
                    break;
                }

                read += n;
            }
        }

        using BinaryReader r = new BinaryReader(new MemoryStream(raw), Encoding.UTF8);
        Dictionary<ulong, (QuestState State, int Actor, List<ulong> Pins)> host = new Dictionary<ulong, (QuestState, int, List<ulong>)>();
        int count = r.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            ulong id = r.ReadUInt64();
            QuestState state = (QuestState)r.ReadSByte();
            int actor = r.ReadInt32();
            int pinCount = r.ReadInt32();
            List<ulong> pins = new List<ulong>(pinCount);
            for (int p = 0; p < pinCount; p++)
            {
                pins.Add(r.ReadUInt64());
            }

            host[id] = (state, actor, pins);
        }

        List<(string Name, object Value)> globals = new List<(string, object)>();
        int globalCount = r.ReadInt32();
        for (int i = 0; i < globalCount; i++)
        {
            globals.Add(ReadValue(r));
        }

        ulong hostFingerprint = r.ReadUInt64();
        int changed = 0;
        s_Applying++;
        s_ScopeActor = -1; // nobody acts: as a load, nothing is done "to the player" here
        try
        {
            // Quests the host has idle first, then the host's in parent-first order (as the game's own read activates them)
            foreach (QuestManager.Quest quest in quests.m_Quests.Values.Where(q => q != null && !q.IsIdle && !host.ContainsKey(q.ID)).ToList())
            {
                ApplyQuest(quests, quest, QuestState.Idle, null, silently: true, actor: 0);
                changed++;
            }

            HashSet<ulong> done = new HashSet<ulong>();
            foreach (ulong id in host.Keys.ToList())
            {
                ApplyParentFirst(quests, quests.GetQuestInternal(id), host, done, ref changed);
            }

            foreach ((string name, object value) in globals)
            {
                SetGlobalHere(name, value, record: true);
            }
        }
        finally
        {
            s_Applying--;
            s_ScopeActor = 0;
            RaiseChanged(quests);
        }

        WholeStatesApplied++;
        ulong mine = Fingerprint(quests);
        Note($"Took the host's whole story: {changed} quest(s) changed here; fingerprint {(mine == hostFingerprint ? "now the host's" : $"still differs ({mine:X16}, host {hostFingerprint:X16})")}.");
    }

    private static void ApplyParentFirst(QuestManager quests, QuestManager.Quest quest, Dictionary<ulong, (QuestState State, int Actor, List<ulong> Pins)> host,
        HashSet<ulong> done, ref int changed)
    {
        if (quest == null || !done.Add(quest.ID))
        {
            return;
        }

        QuestManager.Quest parent = quest.GetParent();
        if (parent != null && host.ContainsKey(parent.ID))
        {
            ApplyParentFirst(quests, parent, host, done, ref changed);
        }

        if (!host.TryGetValue(quest.ID, out var target))
        {
            return;
        }

        bool differs = quest.State != target.State ||
                       target.State == QuestState.Complete && (quest.CompletePins == null || !quest.CompletePins.SetEquals(target.Pins));
        if (differs)
        {
            ApplyQuest(quests, quest, target.State, target.Pins, silently: true, actor: target.Actor);
            changed++;
        }
        else if (target.Actor > 0)
        {
            s_ActingByQuest[quest.ID] = target.Actor;
        }
    }

    // ------------------------------------------------------------------ formats

    private static ulong NextTarget(Op op) => ((ulong)op << 56) | (++s_NextTarget & 0x00FFFFFFFFFFFFFFUL);

    private static ulong Target(Op op, ulong questId) => ((ulong)op << 56) | (questId & 0x00FFFFFFFFFFFFFFUL);

    private static byte[] Request(Op op, Action<BinaryWriter> body)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter w = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            w.Write(Format);
            w.Write((byte)op);
            body?.Invoke(w);
        }

        return stream.ToArray();
    }

    private static byte[] Result(Op op, Action<BinaryWriter> body) => Request(op, body);

    private static void ReadRequest(byte[] data, out Op op, out ulong questId, out List<ulong> pins, out string name, out object value)
        => ReadRequest(data, out op, out questId, out pins, out name, out value, out _, out _);

    private static void ReadRequest(byte[] data, out Op op, out ulong questId, out List<ulong> pins, out string name, out object value, out Why why,
        out (int Index, int Amount, bool Set) count)
    {
        questId = 0;
        pins = new List<ulong>();
        name = null;
        value = null;
        why = Why.None;
        count = (0, 0, false);
        using BinaryReader r = new BinaryReader(new MemoryStream(data ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = r.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"quest format {format}, this version reads {Format}");
        }

        op = (Op)r.ReadByte();
        switch (op)
        {
            case Op.Start:
            case Op.Complete:
            case Op.Reset:
            case Op.Cancel:
                questId = r.ReadUInt64();
                int pinCount = r.ReadInt32();
                for (int i = 0; i < pinCount && i < 64; i++)
                {
                    pins.Add(r.ReadUInt64());
                }

                why = r.BaseStream.Position < r.BaseStream.Length ? (Why)r.ReadByte() : Why.None;
                break;
            case Op.Count:
                questId = r.ReadUInt64();
                count = (r.ReadInt32(), r.ReadInt32(), r.ReadBoolean());
                break;
            case Op.RewardGiven:
                count = (r.ReadInt32(), 0, false);
                break;
            case Op.SetGlobal:
                (name, value) = ReadValue(r);
                break;
        }
    }

    private static BinaryReader OpenResult(byte[] data, out Op op)
    {
        BinaryReader r = new BinaryReader(new MemoryStream(data ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = r.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"quest format {format}, this version reads {Format}");
        }

        op = (Op)r.ReadByte();
        return r;
    }

    private static byte[] ChangesResult(List<Change> changes, QuestManager quests)
    {
        return Result(Op.Changes, w =>
        {
            w.Write(changes.Count);
            foreach (Change change in changes)
            {
                w.Write((byte)change.Kind);
                switch (change.Kind)
                {
                    case Entry.Quest:
                        w.Write(change.QuestId);
                        w.Write((sbyte)change.State);
                        w.Write(change.Actor);
                        w.Write(change.Pins?.Count ?? 0);
                        foreach (ulong pin in change.Pins ?? new List<ulong>())
                        {
                            w.Write(pin);
                        }

                        break;
                    case Entry.Global:
                        w.Write(change.Actor);
                        WriteValue(w, change.Name, change.Value);
                        break;
                    case Entry.Reward:
                        w.Write(change.Actor);
                        w.Write((byte)change.Call);
                        w.Write(change.RewardKey ?? "");
                        w.Write(change.TargetKey ?? "");
                        w.Write(change.TechnicalName ?? "");
                        w.Write(change.ShowPrompt);
                        w.Write(change.ShowMassPrompt);
                        w.Write(change.RewardNumber);
                        break;
                    case Entry.Counter:
                        w.Write(change.QuestId);
                        w.Write(change.CounterIndex);
                        w.Write(change.CounterValue);
                        break;
                    case Entry.Part:
                        w.Write(change.QuestId);
                        w.Write(change.Actor);
                        w.Write(change.PartObject);
                        w.Write(change.PartSilently);
                        break;
                }
            }

            w.Write(Fingerprint(quests));
        });
    }

    private static List<Change> ReadChanges(BinaryReader r)
    {
        int count = r.ReadInt32();
        List<Change> changes = new List<Change>(count);
        for (int i = 0; i < count; i++)
        {
            Change change = new Change { Kind = (Entry)r.ReadByte() };
            switch (change.Kind)
            {
                case Entry.Quest:
                    change.QuestId = r.ReadUInt64();
                    change.State = (QuestState)r.ReadSByte();
                    change.Actor = r.ReadInt32();
                    int pins = r.ReadInt32();
                    change.Pins = new List<ulong>(pins);
                    for (int p = 0; p < pins; p++)
                    {
                        change.Pins.Add(r.ReadUInt64());
                    }

                    break;
                case Entry.Global:
                    change.Actor = r.ReadInt32();
                    (change.Name, change.Value) = ReadValue(r);
                    break;
                case Entry.Reward:
                    change.Actor = r.ReadInt32();
                    change.Call = (RewardCall)r.ReadByte();
                    change.RewardKey = r.ReadString();
                    change.TargetKey = r.ReadString();
                    change.TechnicalName = r.ReadString();
                    change.ShowPrompt = r.ReadBoolean();
                    change.ShowMassPrompt = r.ReadBoolean();
                    change.RewardNumber = r.ReadInt32();
                    break;
                case Entry.Counter:
                    change.QuestId = r.ReadUInt64();
                    change.CounterIndex = r.ReadInt32();
                    change.CounterValue = r.ReadInt32();
                    break;
                case Entry.Part:
                    change.QuestId = r.ReadUInt64();
                    change.Actor = r.ReadInt32();
                    change.PartObject = r.ReadUInt64();
                    change.PartSilently = r.ReadBoolean();
                    break;
                default:
                    throw new InvalidDataException($"quest change kind {(byte)change.Kind}");
            }

            changes.Add(change);
        }

        return changes;
    }

    private static void WriteValue(BinaryWriter w, string name, object value)
    {
        w.Write(name ?? "");
        switch (value)
        {
            case bool b:
                w.Write((byte)0);
                w.Write(b);
                break;
            case int n:
                w.Write((byte)1);
                w.Write(n);
                break;
            default:
                w.Write((byte)2);
                w.Write(value?.ToString() ?? "");
                break;
        }
    }

    private static (string Name, object Value) ReadValue(BinaryReader r)
    {
        string name = r.ReadString();
        byte type = r.ReadByte();
        object value = type switch
        {
            0 => r.ReadBoolean(),
            1 => r.ReadInt32(),
            _ => r.ReadString(),
        };
        return (name, value);
    }

    // ------------------------------------------------------------------ logs

    public static string Name(QuestManager.Quest quest)
    {
        if (quest == null)
        {
            return "?";
        }

        string technical = quest.ArticyObject?.TechnicalName;
        return string.IsNullOrEmpty(technical) ? quest.ID.ToString("X") : technical;
    }

    private static string Describe(List<Change> changes)
    {
        int quests = changes.Count(c => c.Kind == Entry.Quest);
        int globals = changes.Count(c => c.Kind == Entry.Global);
        int rewards = changes.Count(c => c.Kind == Entry.Reward);
        int counters = changes.Count(c => c.Kind == Entry.Counter);
        string first = "";
        if (Singleton<QuestManager>.TryGetInstance(out QuestManager qm) && qm != null)
        {
            first = string.Join(", ", changes.Where(c => c.Kind == Entry.Quest).Take(4).Select(c => $"{Name(qm.GetQuestInternal(c.QuestId))} {c.State}"));
        }

        return $"{quests} quest change(s){(first.Length > 0 ? $" ({first}{(quests > 4 ? ", ..." : "")})" : "")}, {globals} global(s), {rewards} reward(s)" +
               (counters > 0 ? $", {counters} counter(s)" : "");
    }

    internal static void Note(string line)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        if (s_Log.Count > 40)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[Quests] " + line);
    }

    /// <summary>For multiplayer_quests and the status.</summary>
    // ------------------------------------------------------------------ BUG-93, BUG-94: a player who leaves before the story reaches them

    /// <summary>
    /// The host, from <c>QuestDialogueManager.QuestActivated</c>'s patch: a forced dialogue or a reward placeholder left to the
    /// client who did the step (<see cref="ActsHere"/> false here). Kept until the quest moves on, or the host takes it over.
    /// </summary>
    internal static void NoteLeftPart(QuestDialogueManager manager, IQuest quest, ArticyObject articyObject, bool startSilently, string what)
    {
        if (!WorldActionService.InSharedWorld || !WorldActionService.LocalIsHost || manager == null || quest == null || s_Loading > 0)
        {
            return;
        }

        int actor = ActorOf(quest.ID);
        string userId = WorldActionService.UserIdOf(actor);
        if (userId == null || actor == WorldActionService.LocalActorNumber)
        {
            return;
        }

        s_LeftParts.RemoveAll(p => p.Quest == quest && p.Object == articyObject);
        s_LeftParts.Add(new LeftPart { Manager = manager, Quest = quest, Object = articyObject, Silently = startSilently, Actor = actor, UserId = userId, What = what });
    }

    /// <summary>
    /// BUG-93 (E-11.1), every frame on the host: a part left to a client that has left the room while its quest is still active is
    /// the host's now (the player who did the step stayed its actor, so every game skipped it until a load), played once the
    /// host's player is free.
    /// </summary>
    private static void TakeOverLeftParts()
    {
        if (s_LeftParts.Count == 0)
        {
            return;
        }

        for (int i = s_LeftParts.Count - 1; i >= 0; i--)
        {
            LeftPart part = s_LeftParts[i];
            if (part.Manager == null || part.Quest == null || part.Quest.State != QuestState.Active)
            {
                s_LeftParts.RemoveAt(i); // the quest moved on (the player did it), or its world is gone
                continue;
            }

            bool server = ServerHost.HostIsServer;
            if (WorldActionService.UserIdOf(part.Actor) != null || (!server && !HostPlayerFree()))
            {
                continue; // still theirs, or the host is busy: later
            }

            if (server)
            {
                // 6.9: a server is nobody: another client in the room takes the part; with none, it waits for one
                int target = ServerHost.DefaultActor;
                string targetUser = target > 0 ? WorldActionService.UserIdOf(target) : null;
                if (targetUser == null || part.Object == null)
                {
                    continue;
                }

                s_ActingByQuest[part.Quest.ID] = target;
                part.Actor = target;
                part.UserId = targetUser;
                PartsTakenOver++;
                Note(part.What + ": the player who did the step left before it; handed to actor " + target + " (the server is nobody's).");
                Add(new Change { Kind = Entry.Part, QuestId = part.Quest.ID, Actor = target, PartObject = part.Object.Id, PartSilently = part.Silently });
                continue; // kept, in case they leave too
            }

            s_LeftParts.RemoveAt(i);
            int local = WorldActionService.LocalActorNumber;
            s_ActingByQuest[part.Quest.ID] = local;
            PartsTakenOver++;
            Note($"{part.What}: the player who did the step (actor {part.Actor}) left before it; the host takes it over.");
            try
            {
                RunAs(local, () => part.Manager.QuestActivated(part.Quest, part.Object, part.Silently));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Quests] Taking over {part.What} failed: {e}");
            }
        }
    }

    /// <summary>
    /// 6.9, a client: a server handed this player a story part whose player left (<see cref="Entry.Part"/>): it plays here, as if
    /// this player had done the step.
    /// </summary>
    private static void PlayHandedPart(QuestManager.Quest quest, Change change)
    {
        if (quest == null || !Singleton<QuestDialogueManager>.TryGetInstance(out QuestDialogueManager manager) || manager == null)
        {
            Debug.LogWarning("[Quests] A part handed to this player could not be played (quest " + change.QuestId + "): no quest or no dialogue manager.");
            return;
        }

        ArticyObject articyObject = Articy.Unity.ArticyDatabase.GetObject(change.PartObject);
        s_ActingByQuest[quest.ID] = WorldActionService.LocalActorNumber;
        PartsTakenOver++;
        Note(Name(quest) + ": the server handed this player a part whose player left; playing it here.");
        try
        {
            manager.QuestActivated(quest, articyObject, change.PartSilently);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Quests] Playing a handed part failed: " + e);
        }
    }

    /// <summary>The host's player is out and about (not in a dialogue, a menu, a cutscene or a night).</summary>
    private static bool HostPlayerFree()
    {
        return Singleton<GameStateManager>.TryGetInstance(out GameStateManager states) && states != null &&
               states.StateCapabilityTimeState == GameStateManager.IStateCapabilityTimeScale.TimeState.DateTimeRunning;
    }

    private static int NewRewardNumber()
    {
        int number;
        do
        {
            number = UnityEngine.Random.Range(1, int.MaxValue);
        }
        while (s_Owed.ContainsKey(number));

        return number;
    }

    private static string NameOfActor(int actor)
    {
        string userId = WorldActionService.UserIdOf(actor);
        IPlayer player = WorldActionService.PlayerByUserId(userId);
        return player?.Name ?? $"actor {actor}";
    }

    /// <summary>
    /// BUG-94 (E-11.2), every frame on the host: a passed-on reward its player's game has not said it gave is sent again, as a
    /// change for that player's actor now, while they are in the room (after a leave or a drop, once they are back). A reward
    /// of another world (the host loaded a save since) is dropped.
    /// </summary>
    private static void ResendOwedRewards()
    {
        if (s_Owed.Count == 0)
        {
            return;
        }

        float now = Time.realtimeSinceStartup;
        Singleton<QuestManager>.TryGetInstance(out QuestManager quests);
        foreach (KeyValuePair<int, Owed> pair in s_Owed.ToList())
        {
            Owed owed = pair.Value;
            if (owed.Quests == null || owed.Quests != quests)
            {
                s_Owed.Remove(pair.Key);
                continue;
            }

            if (now - owed.SentAt < OwedResendSeconds)
            {
                continue;
            }

            IPlayer player = WorldActionService.PlayerByUserId(owed.UserId);
            if (player == null)
            {
                continue; // away: when back
            }

            owed.SentAt = now;
            RewardsResent++;
            Change again = new Change
            {
                Kind = Entry.Reward, Actor = player.ActorID, Call = owed.Reward.Call, RewardKey = owed.Reward.RewardKey, TargetKey = owed.Reward.TargetKey,
                TechnicalName = owed.Reward.TechnicalName, ShowPrompt = owed.Reward.ShowPrompt, ShowMassPrompt = owed.Reward.ShowMassPrompt,
                RewardNumber = owed.Reward.RewardNumber,
            };
            Add(again);
            Note($"The story's reward \"{owed.Reward.RewardKey}\" (#{owed.Reward.RewardNumber}) for {player.Name}: their game has not said it gave it; sent again.");
        }
    }

    /// <summary>A client: tells the host it gave a passed-on reward (BUG-94).</summary>
    private static void TellRewardGiven(int number)
    {
        if (number == 0 || !Following)
        {
            return;
        }

        byte[] data = Request(Op.RewardGiven, w => w.Write(number));
        WorldActionService.Request(WorldActionKind.Quest, "", "quests", NextTarget(Op.RewardGiven), data, "reward given");
    }

    public static object Report() => new
    {
        following = Following,
        hostActor = HostActor,
        changesRecorded = ChangesRecorded,
        changeListsSent = ChangeListsSent,
        changeListsApplied = ChangeListsApplied,
        questChangesApplied = QuestChangesApplied,
        globalsApplied = GlobalsApplied,
        globalsTold = GlobalsTold,
        asked = Asked,
        askedSkipped = AskedSkipped,
        doneForOthers = DoneForOthers,
        refusedForOthers = RefusedForOthers,
        refusedHere = RefusedHere,
        rewardsPassedOn = RewardsPassedOn,
        rewardsGivenHere = RewardsGivenHere,
        // BUG-94: the host's passed-on rewards not said to be given yet, sent again, said given; a client's sent-again ones skipped
        rewardsOwed = s_Owed.Values.Select(o => $"#{o.Reward.RewardNumber} {o.Reward.RewardKey} for {o.Name} ({o.UserId}), sent {Time.realtimeSinceStartup - o.SentAt:0} s ago").ToList(),
        rewardsResent = RewardsResent,
        rewardsAcknowledged = RewardsAcknowledged,
        rewardsGivenTwiceSkipped = RewardsGivenTwiceSkipped,
        // BUG-93: forced dialogues and reward placeholders left to a client, and those the host took over when that player left
        partsLeftToOthers = s_LeftParts.Select(p => $"{p.What} for actor {p.Actor}").ToList(),
        partsTakenOver = PartsTakenOver,
        skippedNotActing = SkippedNotActing,
        mismatches = Mismatches,
        checksDeferred = ChecksDeferred,
        outstanding = s_Outstanding,
        lastMismatch = LastMismatch,
        lastHostFingerprint = s_LastHostFingerprint == 0 ? null : s_LastHostFingerprint.ToString("X16"),
        wholeStatesAsked = WholeStatesAsked,
        wholeStatesApplied = WholeStatesApplied,
        timeDrivenStepsForOthers = TimeDrivenSteps,
        barkStepsForOthers = BarkSteps,
        counters = new
        {
            recorded = CountersRecorded,
            told = CountersTold,
            doneForOthers = CountersDoneForOthers,
            applied = CountersApplied,
            skippedHere = QuestCounters.Skipped,
            last = QuestCounters.Last,
        },
        storyCutscenes = StoryCutscenes.Report(),
        questItems = QuestItems.Report(),
        log = s_Log.Skip(Math.Max(0, s_Log.Count - 25)).ToList(),
    };

    internal static void OnRefusedHere(WorldAction refusal, object context)
    {
        Answered();
        RefusedHere++;
        Note($"The host did not do this game's {context ?? "request"}: {refusal.ReasonCode} ({refusal.Reason}).");
    }
}

/// <summary>The quest world action (A-01): the host does a client's quest request and tells everyone its changes.</summary>
public sealed class QuestHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.Quest;

    public string Validate(WorldAction action, out string reasonCode)
    {
        string refusal = QuestSync.Validate(action, out reasonCode);
        if (refusal != null)
        {
            QuestSync.OnRefusedForOthers();
        }

        return refusal;
    }

    public byte[] Apply(WorldAction request) => QuestSync.Apply(request);

    public void ApplyResult(WorldAction result) => QuestSync.ApplyResult(result);

    public void Grant(WorldAction result, object requestContext) => QuestSync.Answered();

    public void OnRefused(WorldAction refusal, object requestContext) => QuestSync.OnRefusedHere(refusal, requestContext);
}
