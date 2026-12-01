using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using TotS;
using TotS.DateTime;
using TotS.DateTime.Weather;
using TotS.Events;
using TotS.Scripts.DateTime;
using TotS.UI;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// One clock, calendar and weather for everyone in a room (backlog G-10; the rule is in
    /// <c>docs/systems/15-clock-and-weather.md</c>).
    /// <list type="bullet">
    /// <item>The host's <see cref="DateTimeManager"/> is the clock. While another player is in the room it runs while
    /// at least one player's own game would run it (roaming), and stops for the host's story-wide stops
    /// (<c>OverrideEnableTiming(false)</c>: quests, festivals, falling asleep, the debug pause) and the host's night. Each
    /// client tells the host whether its game would run it (<see cref="ClockVoteNetworkEvent"/>).</item>
    /// <item>The host sends its clock (<see cref="ClockNetworkEvent"/>, a <see cref="ClockState"/>) at every change and
    /// every 2 s, and in the join snapshot. A client runs its own clock at the host's speed while the host's runs, sets
    /// it to the host's when it is half a game minute off, and sets it the way the host's game did when the host's was
    /// set outright. Weather and season overrides follow the host's.</item>
    /// <item>A client never changes the clock itself: in a room its own attempts (the debug panel, cutscene times, a
    /// quest's "wait for tomorrow") are refused and logged, and it neither passes out nor starts a night by itself. The day
    /// changes only through the shared night the host starts (G-19, <c>ClockService.Night.cs</c>). A festival's own calls
    /// (its quest components run on every game) are followed instead: the host's festival is everyone's
    /// (A-10, <c>ClockService.Festival.cs</c>).</item>
    /// <item>In a room with another player, no player's pause menu or pausing modal (tutorials, the shared-meal prompt)
    /// pauses their game (<c>Time.timeScale</c> stays 1): the world goes on, it only counts as "busy" for the clock.
    /// Saving, quitting and the debug state still pause.</item>
    /// </list>
    /// </summary>
    public partial class ClockService : ANetworkService
    {
        /// <summary>The host sends its clock at least this often (a field so that BUG-73's test aid, the control tool
        /// <c>test_clock_heartbeat</c>, can change it for a session).</summary>
        internal static float HeartbeatSeconds = DefaultHeartbeatSeconds;

        internal const float DefaultHeartbeatSeconds = 2f;

        /// <summary>A client repeats its vote this often, in case the host missed a change.</summary>
        private const float VoteRepeatSeconds = 10f;

        /// <summary>
        /// A client sets its clock to the host's when the two are this many game minutes apart, or this many real seconds
        /// (<see cref="CorrectAtRealSeconds"/>) if that is more: the network delay alone keeps a client that far behind.
        /// </summary>
        private const double CorrectAtMinutes = 0.5;

        private const double CorrectAtRealSeconds = 0.5;

        /// <summary>
        /// Further apart than this (or on another date), a client sets its clock the way the game does for a jump
        /// (<c>OverrideTimeWithoutSleepSequence</c>: day period, date and weather events), not as a quiet correction.
        /// </summary>
        private const double JumpAtMinutes = 60;

        private static ClockService s_Local;

        // Counted on every game by the patch on OverrideTimeWithoutSleepSequence; the host's goes out in its clock
        private static int s_OverrideCount;

        // The client applying the host's clock: its own blocking patches let these calls through
        private static bool s_Applying;

        // This game's pause menu or modal was kept from pausing it (the session rule)
        private static bool s_KeptRunning;

        public override ServiceTypes ServiceType => ServiceTypes.ClockService;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static ClockService Local => s_Local;

        /// <summary>Whether this service drives this game's clock. A test bot's does not: it runs in the host's process.</summary>
        protected virtual bool IsGame => true;

        public enum ClockRole
        {
            /// <summary>Not in a room with another player: the game's own clock rules.</summary>
            Own,
            /// <summary>Hosting a room with another player: this game's clock is everyone's.</summary>
            Host,
            /// <summary>In someone else's room, synced: following the host's clock.</summary>
            Client,
        }

        /// <summary>A client's last word on whether its game would run the clock.</summary>
        public sealed class Vote
        {
            public string Name;
            public bool Runs;
            public string State;
            public float At;
        }

        // Host: each client's vote, by actor ID
        private readonly Dictionary<int, Vote> m_Votes = new Dictionary<int, Vote>();
        private ClockState m_LastSent;
        private float m_LastSentAt = -1f;
        private int m_Version;
        private string m_LastWhy;

        // Client: the host's latest clock, and what of it this game has applied
        private ClockState m_HostState;
        private bool m_HostStateApplied;
        private bool m_HaveBaseline;
        private int m_AppliedOverrideCount;
        private bool? m_VoteSent;
        private float m_VoteSentAt = -1f;

        // Whether the last frame drove the game's clock (host or client); when that ends the game's own rule comes back
        private bool m_Driving;

        public ClockRole Role { get; private set; } = ClockRole.Own;

        /// <summary>Host: whether the shared clock runs, and why (or why not).</summary>
        public bool SharedRunning { get; private set; }
        public string Why { get; private set; } = "";

        public IReadOnlyDictionary<int, Vote> Votes => m_Votes;

        public int Sent { get; private set; }
        public float LastSentAt => m_LastSentAt;
        public ClockState LastSent => m_LastSent;

        public int Received { get; private set; }
        public ClockState HostState => m_HostState;
        public float LastReceivedAt { get; private set; } = -1f;

        /// <summary>Client: times its clock was set to the host's quietly (drift) and as a jump.</summary>
        public int Corrections { get; private set; }
        public int Jumps { get; private set; }
        public string LastCorrection { get; private set; }
        public float LastCorrectionAt { get; private set; } = -1f;

        /// <summary>Client: how far its clock was from the host's (game minutes, + = behind) at the last packet.</summary>
        public double LastOffsetMinutes { get; private set; }

        /// <summary>Client: its own attempts to change the clock that were refused.</summary>
        public int Refused { get; private set; }
        public string LastRefused { get; private set; }

        /// <summary>Client: votes sent; the last one.</summary>
        public int VotesSent { get; private set; }
        public bool? LastVote => m_VoteSent;

        /// <summary>Whether this game's pause menu or modal is open and kept from pausing it (the session rule).</summary>
        public static bool KeptRunning => s_KeptRunning;

        protected override void Awake()
        {
            base.Awake();
            if (IsGame)
            {
                s_Local = this;
            }
        }

        private void OnDestroy()
        {
            if (s_Local == this)
            {
                s_Local = null;
            }
        }

        protected override void StartListeningForPackets()
        {
            // Both packets are sent by this service itself, straight to the layer. The pre-send callbacks exist because
            // the dispatcher drops a packet nobody pre-sends; a broadcast through it is refused.
            OnPreSendPacket<ClockNetworkEvent>(_ => false);
            OnPreSendPacket<ClockVoteNetworkEvent>(_ => false);
            OnReceivedPacket<ClockNetworkEvent>(OnClock);
            OnReceivedPacket<ClockVoteNetworkEvent>(OnClockVote);
            StartListeningForNightPackets();
        }

        // A clock that arrives during a join is older than the snapshot or covered by the next one
        // A night that starts during a join is the host's and the players' already in the room (G-19)
        protected override bool KeepUntilSynced(PacketCodes code) => code != PacketCodes.Clock && code != PacketCodes.NightStart;

        // ------------------------------------------------------------------ roles

        private bool InRoomWithOthers => m_RealtimeLayer != null && m_RealtimeLayer.HasJoinedRoom &&
                                         m_RealtimeLayer.ActivePlayers != null && m_RealtimeLayer.ActivePlayers.Count >= 2;

        private bool IsClientInRoom => m_RealtimeLayer != null && m_RealtimeLayer.HasJoinedRoom && !m_RealtimeLayer.LocalPlayerIsHost && IsSynced;

        private ClockRole CurrentRole()
        {
            if (!IsGame || m_RealtimeLayer == null || !m_RealtimeLayer.HasJoinedRoom || !IsSynced)
            {
                return ClockRole.Own;
            }

            if (!m_RealtimeLayer.LocalPlayerIsHost)
            {
                return m_HostState != null ? ClockRole.Client : ClockRole.Own;
            }

            // 6.9: a server keeps the room's clock even alone: with nobody in the room it stops (every player is busy)
            return InRoomWithOthers || Multiplayer.HeadlessServer.IsServer ? ClockRole.Host : ClockRole.Own;
        }

        private static bool TryGetClock(out DateTimeManager clock)
        {
            return Singleton<DateTimeManager>.TryGetInstance(out clock) && clock != null;
        }

        /// <summary>The game's own rule for its clock (<c>DateTimeManager.OnTimeStateChanged</c> / <c>OverrideEnableTiming</c>).</summary>
        private static bool GameWouldRun(DateTimeManager clock)
        {
            return !clock.m_TimeRunningOverrideActive && StateRunsClock();
        }

        /// <summary>Whether this game's active state runs the date (roaming, an encyclopedia page).</summary>
        private static bool StateRunsClock()
        {
            return Singleton<GameStateManager>.TryGetInstance(out GameStateManager states) && states != null &&
                   states.StateCapabilityTimeState == GameStateManager.IStateCapabilityTimeScale.TimeState.DateTimeRunning;
        }

        private static string ActiveStateName()
        {
            return Singleton<GameStateManager>.TryGetInstance(out GameStateManager states) && states != null && states.CurrentState != null
                ? states.CurrentState.DebugName
                : "?";
        }

        // ------------------------------------------------------------------ called by the patches

        /// <summary>
        /// <c>DateTimeManager.Update</c> prefix: whether the clock runs this frame, and (a client) at the host's speed.
        /// The game's own rule applies when not in a room with others.
        /// </summary>
        public static void BeforeClockUpdate(DateTimeManager clock)
        {
            ClockService service = s_Local;
            if (service == null || clock == null)
            {
                return;
            }

            try
            {
                service.DriveClock(clock);
            }
            catch (Exception e)
            {
                service.LogError("Driving the clock failed: " + e);
            }
        }

        private void DriveClock(DateTimeManager clock)
        {
            Role = CurrentRole();
            switch (Role)
            {
                case ClockRole.Host:
                    (bool run, string why) = SharedRule(clock);
                    clock.m_DateTimeIsRunning = run;
                    m_Driving = true;
                    return;

                case ClockRole.Client:
                    // During this game's own part of the shared night its clock waits; the night sets it (G-19)
                    clock.m_DateTimeIsRunning = m_HostState.Running && s_Night == null;
                    if (m_HostState.SecondsPerGameHour > 0f)
                    {
                        clock.m_GameHourDurationInRealTimeSeconds = m_HostState.SecondsPerGameHour;
                    }

                    m_Driving = true;
                    return;
            }

            if (m_Driving)
            {
                // The session is over: the game's own rule again, from this game's state and stops
                m_Driving = false;
                clock.m_DateTimeIsRunning = GameWouldRun(clock);
                Log($"Out of the shared clock: this game's own clock again ({(clock.m_DateTimeIsRunning ? "running" : "stopped")}, {ActiveStateName()}).");
            }
        }

        /// <summary>
        /// Host: the shared clock runs while at least one player's own game would run it, unless a story-wide stop or a
        /// night on the host stops it.
        /// </summary>
        private (bool run, string why) SharedRule(DateTimeManager clock)
        {
            if (s_Night != null)
            {
                return Decide(false, $"the shared night ({s_Night.Reason})");
            }

            // The bed's question (and G-19's wait in bed) is not the night yet: the host is only busy there
            if (clock.m_ActiveDayTransitionController != null && !s_Waiting && !InConfirmation(clock.m_ActiveDayTransitionController))
            {
                return Decide(false, "the host's night");
            }

            if (clock.m_TimeRunningOverrideActive)
            {
                return Decide(false, FestivalHere(clock) ? "the host's festival (A-10)" : "a story stop on the host (OverrideEnableTiming)");
            }

            // 6.9: a server is not a player: it never votes, so the clock runs only while a client roams
            bool server = Multiplayer.HeadlessServer.IsServer;
            if (!server && StateRunsClock())
            {
                return Decide(true, "the host is roaming");
            }

            if (!server && s_Waiting)
            {
                // BUG-92 (E-9.4): waiting in bed for the others is not being busy. With everyone else in a menu or a dialogue
                // the clock stopped and midnight (which starts the night for all) never came; those in bed could only get up
                return Decide(true, "the host waits in bed (the clock runs on to midnight)");
            }

            foreach (Vote vote in m_Votes.Values)
            {
                if (vote.Runs)
                {
                    return Decide(true, $"{vote.Name} is roaming");
                }
            }

            string busy = "host: " + ActiveStateName();
            foreach (Vote vote in m_Votes.Values)
            {
                busy += $", {vote.Name}: {vote.State}";
            }

            return Decide(false, "every player is busy (" + busy + ")");
        }

        private (bool, string) Decide(bool run, string why)
        {
            SharedRunning = run;
            Why = why;
            return (run, why);
        }

        /// <summary>Postfix on <c>DateTimeManager.OverrideTimeWithoutSleepSequence</c>: the clock was set outright.</summary>
        public static void OnClockOverridden()
        {
            s_OverrideCount++;
        }

        /// <summary>
        /// Prefix on the game's ways of setting the clock, weather and season: true (refuse) on a client in a room,
        /// unless it is this service applying the host's.
        /// </summary>
        public static bool RefuseOnClient(string what)
        {
            ClockService service = s_Local;
            if (service == null || s_Applying || s_NightDateChanging || !service.IsClientInRoom)
            {
                return false;
            }

            if (s_FestivalCall > 0)
            {
                // A festival's own call on this game (its quest component runs on every game): the host's festival does the
                // same, and its clock brings it here (A-10). Not a refusal.
                service.FollowedFestivalCall(what);
                return true;
            }

            service.Refused++;
            service.LastRefused = what;
            service.LogWarning($"Not {what}: the host owns the clock, calendar and weather in a room (G-10). This game follows the host's.");
            return true;
        }

        /// <summary>
        /// The session rule for pausing: in a room with another player, this game's pause menu and pausing modals do not
        /// pause it. Called after the game sets <c>Time.timeScale</c> and every frame.
        /// </summary>
        public static void KeepSessionRunning()
        {
            ClockService service = s_Local;
            if (!Singleton<GameStateManager>.TryGetInstance(out GameStateManager states) || states == null)
            {
                return;
            }

            // Not paused, or the pause ends this frame (the game sets the time scale at the end of the frame, after the
            // active state has changed): the game sets 1 itself
            if (!states.IsTimePaused || states.m_NextTimeState != GameStateManager.IStateCapabilityTimeScale.TimeState.Paused)
            {
                s_KeptRunning = false;
                return;
            }

            GameStateManager.GameState active = states.CurrentState;
            bool menu = active is PauseGameState || active is ModalUIGameState;
            bool keep = menu && service != null && service.InRoomWithOthers;
            if (keep)
            {
                if (Time.timeScale != 1f)
                {
                    Time.timeScale = 1f;
                }

                if (!s_KeptRunning)
                {
                    s_KeptRunning = true;
                    service.Log($"{active.DebugName} would pause this game; in a room with others it keeps running (G-10).");
                }
            }
            else if (s_KeptRunning)
            {
                // Still paused, but no longer in a room with others (or another paused state took over): pause as the game would
                s_KeptRunning = false;
                Time.timeScale = 0f;
                service?.Log($"{active?.DebugName ?? "?"} pauses this game again.");
            }
        }

        // ------------------------------------------------------------------ every frame

        // LateUpdate, not Update: an Update here would hide ANetworkService's (Unity calls the most derived one only)
        private void LateUpdate()
        {
            if (!IsGame)
            {
                return;
            }

            KeepSessionRunning();

            Role = CurrentRole();
            ForgetNightOfGoneWorld();
            if (!TryGetClock(out DateTimeManager clock))
            {
                return;
            }

            try
            {
                if (Role == ClockRole.Host)
                {
                    HostUpdate(clock);
                }
                else if (IsClientInRoom)
                {
                    ClientUpdate(clock);
                }
                else
                {
                    EndFollowedFestivalAlone(clock);
                }

                NightUpdate(clock);
            }
            catch (Exception e)
            {
                LogError("Clock update failed: " + e);
            }
        }

        private void HostUpdate(DateTimeManager clock)
        {
            // Votes of players who have left no longer count
            if (m_Votes.Count > 0)
            {
                List<int> gone = m_Votes.Keys.Where(actor => m_RealtimeLayer.GetPlayerByActorID(actor) == null).ToList();
                foreach (int actor in gone)
                {
                    Log($"{m_Votes[actor].Name} left: their vote no longer counts.");
                    m_Votes.Remove(actor);
                }
            }

            (bool run, string why) = SharedRule(clock);
            ClockState now = ClockState.Read(clock, run, why, s_OverrideCount, FestivalHere(clock));
            FillNightRule(now);
            bool changed = !now.SameSettings(m_LastSent);
            if (!changed && Time.realtimeSinceStartup - m_LastSentAt < HeartbeatSeconds)
            {
                return;
            }

            now.Version = ++m_Version;
            m_RealtimeLayer.BroadcastPacket(PacketCodes.Clock, now.Serialize(), false, 0);
            Sent++;
            if (changed || why != m_LastWhy || Configs.Debug_TraceLogging)
            {
                Log($"Sent the clock: {now}.");
            }

            m_LastSent = now;
            m_LastSentAt = Time.realtimeSinceStartup;
            m_LastWhy = why;
        }

        private void ClientUpdate(DateTimeManager clock)
        {
            if (m_HostState != null && !m_HostStateApplied)
            {
                m_HostStateApplied = true;
                Apply(clock, m_HostState);
            }

            FollowFestival(clock);

            // This game's vote: would it run the clock now? Waiting in bed for the others counts as running it (BUG-92)
            bool runs = GameWouldRun(clock) || (s_Waiting && !clock.m_TimeRunningOverrideActive);
            if (m_VoteSent == runs && Time.realtimeSinceStartup - m_VoteSentAt < VoteRepeatSeconds)
            {
                return;
            }

            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host == null || host.IsLocal)
            {
                return;
            }

            string state = ActiveStateName();
            if (m_VoteSent != runs)
            {
                Log($"This game {(runs ? "would run" : "would stop")} the clock now ({state}): telling the host.");
            }

            m_RealtimeLayer.SendCustomPacket(PacketCodes.ClockVote, new ClockVoteNetworkEvent(null, runs, state).Serialize(), host.ActorID);
            m_VoteSent = runs;
            m_VoteSentAt = Time.realtimeSinceStartup;
            VotesSent++;
        }


        // ------------------------------------------------------------------ packets

        private void OnClock(ClockNetworkEvent clockEvent)
        {
            Packet packet = clockEvent.Packet;
            IPlayer sender = packet?.Sender;
            if (sender == null || sender.IsLocal || !sender.IsHost)
            {
                return;
            }

            ClockState state;
            try
            {
                state = ClockState.Deserialize(clockEvent.State);
            }
            catch (Exception e)
            {
                LogError($"Could not read the host's clock ({clockEvent.State?.Length ?? 0} bytes): {e.Message}");
                return;
            }

            Received++;
            LastReceivedAt = Time.realtimeSinceStartup;
            if (m_HostState != null && state.Version <= m_HostState.Version)
            {
                return; // older than what we have
            }

            m_HostState = state;
            m_HostStateApplied = false;
            if (IsGame && IsClientInRoom && TryGetClock(out DateTimeManager clock))
            {
                m_HostStateApplied = true;
                Apply(clock, state);
            }
        }

        private void OnClockVote(ClockVoteNetworkEvent voteEvent)
        {
            IPlayer sender = voteEvent.Packet?.Sender;
            if (sender == null || sender.IsLocal || m_RealtimeLayer == null || !m_RealtimeLayer.LocalPlayerIsHost)
            {
                return;
            }

            bool had = m_Votes.TryGetValue(sender.ActorID, out Vote vote);
            if (!had)
            {
                vote = new Vote();
                m_Votes[sender.ActorID] = vote;
            }

            bool changed = !had || vote.Runs != voteEvent.Runs;
            vote.Name = string.IsNullOrEmpty(sender.Name) ? "actor " + sender.ActorID : sender.Name;
            vote.Runs = voteEvent.Runs;
            vote.State = voteEvent.State;
            vote.At = Time.realtimeSinceStartup;
            if (changed)
            {
                Log($"{vote.Name}'s game {(vote.Runs ? "would run" : "would stop")} the clock ({vote.State}).");
            }
        }

        // ------------------------------------------------------------------ a client follows the host

        private void Apply(DateTimeManager clock, ClockState host)
        {
            s_Applying = true;
            try
            {
                if (host.SecondsPerGameHour > 0f)
                {
                    clock.m_GameHourDurationInRealTimeSeconds = host.SecondsPerGameHour;
                }

                clock.m_DateTimeIsRunning = host.Running;

                // Overrides first: setting the time recomputes the weather, which honours the override
                if (host.WeatherOverridden)
                {
                    if (!clock.IsWeatherConditionOverriden || clock.WeatherConditionOverride != host.WeatherOverride)
                    {
                        Log($"The host overrides the weather: {host.WeatherOverride}.");
                        clock.SetWeatherConditionOverride(host.WeatherOverride);
                    }
                }
                else if (clock.IsWeatherConditionOverriden)
                {
                    Log("The host's weather is no longer overridden: the date's own weather again.");
                    clock.RemoveWeatherOverride();
                }

                if (host.SeasonOverridden)
                {
                    if (!clock.IsSeasonOverriden || clock.CurrentSeason != host.Season)
                    {
                        Log($"The host overrides the season: {host.Season}.");
                        clock.SetSeasonOverride(host.Season);
                    }
                }
                else if (clock.IsSeasonOverriden)
                {
                    Log("The host's season is no longer overridden: the date's own season again.");
                    clock.RemoveSeasonOverride();
                }

                ApplyTime(clock, host);

                // Whatever else made them differ, the host's weather and season are everyone's
                if (clock.CurrentWeatherCondition != host.Weather)
                {
                    Log($"Weather {clock.CurrentWeatherCondition} here, {host.Weather} on the host: taking the host's.");
                    clock.SetWeatherCondition(host.Weather);
                }

                if (clock.CurrentSeason != host.Season)
                {
                    Log($"Season {clock.CurrentSeason} here, {host.Season} on the host: taking the host's.");
                    clock.UpdateSeason(host.Season, forceChange: true);
                }
            }
            catch (Exception e)
            {
                LogError($"Could not follow the host's clock ({host}): {e}");
            }
            finally
            {
                s_Applying = false;
            }
        }

        private void ApplyTime(DateTimeManager clock, ClockState host)
        {
            if (s_Night != null && !s_Night.DateChangedHere)
            {
                // This game's own night sets its date (G-19): the host's date change is not repeated here
                return;
            }

            if (m_NightCountFloor > 0)
            {
                if (host.OverrideCount < m_NightCountFloor)
                {
                    // This game's night changed its date before the host's did: a clock from before the host's date
                    // change would take it back to midnight (and its date change would then fire here a second time)
                    return;
                }

                m_NightCountFloor = 0;
            }

            ShireDateTime target = host.DateTime;
            ShireDateTime mine = clock.CurrentDateTime;
            double offset = host.Minutes() - ClockState.Minutes(mine, clock.m_ElapsedSeconds, host.SecondsPerGameHour);
            LastOffsetMinutes = offset;

            bool hostSetIt = m_HaveBaseline && host.OverrideCount != m_AppliedOverrideCount;
            m_AppliedOverrideCount = host.OverrideCount;
            m_HaveBaseline = true;

            if (hostSetIt || Math.Abs(offset) >= JumpAtMinutes || !target.Date.Equals(mine.Date))
            {
                // The way the host's game was set (or a jump): the same day period, date and weather events fire here
                string why = hostSetIt ? "the host set its clock" : $"{offset:+0.0;-0.0} game minutes off";
                clock.OverrideTimeWithoutSleepSequence(target);
                clock.m_ElapsedSeconds = host.SecondsIntoMinute;
                Jumps++;
                Corrected($"{Text(mine)} -> {Text(target)} ({why})");
                return;
            }

            double secondsPerMinute = host.SecondsPerGameHour > 0f ? host.SecondsPerGameHour / 60.0 : 1.0;
            if (Math.Abs(offset) < Math.Max(CorrectAtMinutes, CorrectAtRealSeconds / secondsPerMinute))
            {
                return;
            }

            // A quiet correction, as the game's own minute tick moves the clock: no date event unless the date changes
            clock.SetCurrentDateTime(target, updateAll: false, updateWeather: false);
            clock.m_ElapsedSeconds = host.SecondsIntoMinute;
            clock.DoTick();
            GameEvents<DateOverridenEvent>.Raise(new DateOverridenEvent(target)); // only the sky (UniStormTime) listens
            Corrections++;
            Corrected($"{Text(mine)} -> {Text(target)} ({offset:+0.0;-0.0} game minutes)");
        }

        /// <summary>A date and time to the minute (the game's own <c>ShireTime.ToString</c> rounds down to the quarter hour).</summary>
        public static string Text(ShireDateTime dateTime)
        {
            return $"{dateTime.Date.ToStringShort()} {dateTime.Time.TimeSpan.Hours:00}:{dateTime.Time.TimeSpan.Minutes:00}";
        }

        private void Corrected(string what)
        {
            LastCorrection = what;
            LastCorrectionAt = Time.realtimeSinceStartup;
            Log("Following the host's clock: " + what + ".");
        }

        // ------------------------------------------------------------------ join snapshot

        /// <summary>The host's clock at the snapshot: [has clock: bool][<see cref="ClockState"/>].</summary>
        public override void GetSyncPacketData(BinaryWriter writer)
        {
            if (!IsGame || !TryGetClock(out DateTimeManager clock))
            {
                writer.Write(false);
                return;
            }

            (bool run, string why) = InRoomWithOthers ? SharedRule(clock) : (GameWouldRun(clock), "the host's own clock");
            ClockState state = ClockState.Read(clock, run, why, s_OverrideCount, FestivalHere(clock));
            FillNightRule(state);
            state.Version = m_Version;
            writer.Write(true);
            state.Write(writer);
            Log($"Join snapshot: the clock is {state}.");
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            m_HostState = null;
            m_HostStateApplied = false;
            m_HaveBaseline = false;
            if (!reader.ReadBoolean())
            {
                LogWarning("The host's join snapshot has no clock: following its packets only.");
                return true;
            }

            ClockState state = ClockState.ReadFrom(reader);
            if (!IsGame)
            {
                return true;
            }

            // Applied once the world has loaded (the world's own clock block is the same moment); the baseline makes the
            // host's later overrides recognisable
            m_HostState = state;
            m_AppliedOverrideCount = state.OverrideCount;
            m_HaveBaseline = true;
            Log($"Join snapshot: the host's clock is {state}.");
            return true;
        }

        public override void OnRoomStatusChanged(IRoom room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(room, roomChangeType);
            m_Votes.Clear();
            m_HostState = null;
            m_HostStateApplied = false;
            m_HaveBaseline = false;
            m_VoteSent = null;
            m_LastSent = null;
            m_LastWhy = null;
            m_FestivalDifferSince = -1f;
            ResetNightForRoom();
        }
    }
}
