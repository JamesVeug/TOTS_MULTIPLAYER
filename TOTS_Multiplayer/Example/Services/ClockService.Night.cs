using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using TotS;
using TotS.DateTime;
using TotS.Decoration;
using TotS.Scripts.DateTime;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// The shared night (backlog G-19, G-23; the rule is in <c>docs/systems/15-clock-and-weather.md</c>, The night).
    /// <list type="bullet">
    /// <item><b>The room's rule (A-13):</b> the host's <c>Photon</c> / <c>Everyone Goes To Bed</c>, sent to every game in the
    /// host's clock (<see cref="ClockState.EveryoneToBed"/>), picks one of the two below (<see cref="EveryoneToBed"/>).</item>
    /// <item><b>The host's bed ends the day for everyone (G-23, the rule unless <see cref="EveryoneToBed"/>).</b> When the
    /// host confirms its bed the night starts for everyone at once (<see cref="NightStartNetworkEvent"/>, a
    /// <see cref="NightPlan"/> with a spot beside that bed for every other player): each client warps its hobbit to its
    /// spot and plays the bed's night there. A client's bed starts no night: its page says that the host ends the day, its
    /// Sleep button off, Cancel gets up.</item>
    /// <item><b>Everyone in bed (G-19, the room's rule when <see cref="EveryoneToBed"/>, A-13).</b> A player who confirms the
    /// bed waits in it ("waiting for the others, 1 of 2 in bed"), a client telling the host (<see cref="NightReadyNetworkEvent"/>);
    /// the host starts the night when every player waits, and each sleeps in their own bed. Who waits goes to every game in
    /// the host's clock: a player out of bed is told with a toast when another goes to bed.</item>
    /// <item>The host also starts the night for everyone when its clock reaches the pass-out time (midnight): every game
    /// passes out where its player stands, at once; and when its game starts a night of its own (the debug "next day", a
    /// festival's end). The plan names one date and time to wake at.</item>
    /// <item>Each game plays its own night and ends it on the plan's date and time. A player busy elsewhere (a menu, a
    /// dialogue) goes into it as soon as it is back in the world (to the host's bed, or passing out).</item>
    /// <item>A client's clock waits during its own night and its night sets its date; the host's date change is not repeated
    /// there. A client in a room writes no autosave (the night's, the wardrobe's, a quest's): the host saves.</item>
    /// </list>
    /// </summary>
    public partial class ClockService
    {
        /// <summary>A client repeats that it waits in bed this often, in case the host missed it.</summary>
        private const float ReadyRepeatSeconds = 5f;

        /// <summary>What a client's bed page says (G-23).</summary>
        public const string HostEndsTheDayText = "In multiplayer the host ends the day: you will sleep when the host goes to bed.";

        /// <summary>A player who goes to bed again within this many seconds is not toasted again (A-13).</summary>
        private const float BedToastRepeatSeconds = 30f;

        /// <summary>
        /// The room's rule (A-13): true, G-19's: the night starts when every player waits in bed. False, G-23's: the host's
        /// bed ends the day for everyone and a client's bed only says so. The host's <c>Photon</c> / <c>Everyone Goes To Bed</c>:
        /// on the host (and alone) this game's setting, on a client the host's, from its clock.
        /// </summary>
        public static bool EveryoneToBed
        {
            get
            {
                ClockService service = s_Local;
                if (service != null && service.CurrentRole() == ClockRole.Client)
                {
                    return service.m_HostState != null && service.m_HostState.EveryoneToBed;
                }

                // 6.9: a server has no bed of its own: the day ends when every client is in bed (or at midnight)
                return Configs.Photon_EveryoneToBed || Multiplayer.HeadlessServer.IsServer;
            }
        }

        // A client's bed page says that the host ends the day (G-23)
        private static bool s_BedPageRefusing;

        // The day transition's sub-state last seen, for the night's log
        private static string s_LastSubState;

        /// <summary>Client: times its player used the bed and was told that the host ends the day (G-23).</summary>
        public static int BedsRefused { get; private set; }

        /// <summary>Whether this game's bed page now says that the host ends the day.</summary>
        public static bool BedPageRefusing => s_BedPageRefusing;

        // This game's player confirmed the bed and waits for the others
        private static bool s_Waiting;
        private static float s_WaitingSince = -1f;

        // This service starts or continues a night: the patches let the game's calls through
        private static bool s_StartingNight;

        // Inside the shared night's DoDateChange: a client may set its clock
        private static bool s_NightDateChanging;

        // The shared night this game is in, from the host's start to the end of this game's own night
        private static NightPlan s_Night;
        private static NightPlan s_LastNight;

        // BUG-90 (E-9.2): the world (its clock) the night, the wait in bed or the bed page began in. A world loaded in its
        // place (a client's resync or rejoin, a quit to the menu) ends them: the old world's night never completes there
        private static DateTimeManager s_NightWorld;

        /// <summary>Nights, waits in bed or bed pages dropped because their world was unloaded (BUG-90).</summary>
        public static int NightsDroppedWithWorld { get; private set; }

        // A client's own pass-out attempts while it waits for the host's night: logged once per night
        private static int s_PassOutsRefused;

        // Host: whether each client (by actor) waits in bed
        private readonly Dictionary<int, bool> m_Ready = new Dictionary<int, bool>();
        private int m_NightNumber;

        // Client: after its own night changed its date, the host's clocks below this override count are from before the
        // host's night changed its date, and are not followed (0: no such wait)
        private int m_NightCountFloor;

        // Client: what it last told the host
        private bool? m_ReadySent;
        private float m_ReadySentAt = -1f;

        // A-13: who was in bed at the last frame, when each was last toasted, the rule last seen (a client: the host's)
        private readonly HashSet<int> m_SeenInBed = new HashSet<int>();
        private readonly Dictionary<int, float> m_BedToastAt = new Dictionary<int, float>();
        private bool? m_SeenRule;

        /// <summary>This game's player waits in bed for the others.</summary>
        public static bool Waiting => s_Waiting;
        public static float WaitingSince => s_WaitingSince;

        /// <summary>The shared night this game is in now, else null; the last one.</summary>
        public static NightPlan Night => s_Night;
        public static NightPlan LastNight => s_LastNight;

        /// <summary>Host: each client's last word on whether it waits in bed.</summary>
        public IReadOnlyDictionary<int, bool> ReadyPlayers => m_Ready;

        /// <summary>Host: nights started for everyone. Every game: shared nights played here; autosaves refused.</summary>
        public static int NightsStarted { get; private set; }
        public static int NightsPlayed { get; private set; }
        public static int AutosavesRefused { get; private set; }
        public static string LastNightEvent { get; private set; } = "";

        private void StartListeningForNightPackets()
        {
            OnPreSendPacket<NightReadyNetworkEvent>(_ => false);
            OnPreSendPacket<NightStartNetworkEvent>(_ => false);
            OnReceivedPacket<NightReadyNetworkEvent>(OnNightReady);
            OnReceivedPacket<NightStartNetworkEvent>(OnNightStart);
        }

        private static ClockRole LocalRole => s_Local != null ? s_Local.CurrentRole() : ClockRole.Own;

        private void NightEvent(string what)
        {
            LastNightEvent = what;
            Log("[Night] " + what);
        }

        // ------------------------------------------------------------------ called by the patches

        /// <summary>
        /// Prefix on both <c>DateTimeManager.DoDayTransition(..., Location)</c> overloads, where every night starts: the bed,
        /// passing out, the debug "next day", a festival's end. Returns whether the game's own call goes ahead.
        /// <paramref name="target"/> is the date-time overload's; <paramref name="days"/> the other's.
        /// </summary>
        public static bool BeforeDoDayTransition(DateTimeManager clock, string sequence, ShireDateTime? target, int days)
        {
            ClockService service = s_Local;
            if (service == null || clock == null || s_StartingNight)
            {
                return true;
            }

            ClockRole role = service.CurrentRole();
            if (role == ClockRole.Own)
            {
                return true;
            }

            bool bed = sequence == DayTransitionGameState.sDayTransitionTriggerSequenceIdentifier;
            if (s_Night != null)
            {
                if (!s_Night.StartedHere && clock.m_ActiveDayTransitionController == null && StateRunsClock())
                {
                    // The shared night is on and this player was busy: this is their way into it
                    service.EnterNight(clock, s_Night);
                }

                return false;
            }

            if (bed)
            {
                // The "sleep until morning?" question. The host's confirmation starts everyone's night (G-23; under G-19's
                // rule the wait in bed starts there); a client's page says that the host ends the day.
                return true;
            }

            if (role == ClockRole.Client)
            {
                if (sequence == DayTransitionGameState.sPassOutSequenceIdentifier)
                {
                    // Its own clock reached the pass-out time; the host's night (a moment away) starts it
                    if (s_PassOutsRefused++ == 0)
                    {
                        service.NightEvent("This game would pass out now: waiting for the host's night, which starts everyone's.");
                    }

                    return false;
                }

                if (sequence == DayTransitionGameState.sFestivalEndTriggerIdentifier)
                {
                    // This game's quest component ended the festival: the host's does too, and its night is everyone's (A-10)
                    service.FollowedFestivalCall("starting the festival's end night");
                    return false;
                }

                service.Refused++;
                service.LastRefused = $"starting a night ({sequence})";
                service.LogWarning($"Not starting a night ({sequence}): in a room the host starts the night for everyone (G-19).");
                return false;
            }

            // The host: its night is everyone's
            bool passedOut = clock.m_PlayerSleepController != null &&
                             clock.m_PlayerSleepController.SleepState == DateTimeManager.PlayerSleepController.PlayerSleepState.PassedOut;
            ShireDateTime wake = target ?? WakeTarget(clock, days, passedOut);
            string reason = sequence == DayTransitionGameState.sPassOutSequenceIdentifier ? "the host passed out (midnight)" : $"the host's {sequence} night";
            service.StartSharedNight(clock, sequence, wake, reason);
            return false;
        }

        /// <summary>
        /// Prefix on <c>DayTransitionController.AdvanceDayTransitionSequence</c>: the bed's question confirmed. In a room
        /// the host's confirmation starts everyone's night and a client's is refused (G-23); under G-19's rule the player
        /// waits for the others instead (returns false), until the host starts the night.
        /// </summary>
        public static bool BeforeAdvanceSequence(DayTransitionController controller)
        {
            ClockService service = s_Local;
            if (service == null || s_StartingNight || controller == null || !InConfirmation(controller))
            {
                return true;
            }

            ClockRole role = service.CurrentRole();
            if (role == ClockRole.Own)
            {
                return true;
            }

            if (s_Night != null)
            {
                // The night was decided a moment ago: go on with it
                service.ContinueBed(controller, s_Night, "bed");
                return false;
            }

            if (!EveryoneToBed)
            {
                if (role == ClockRole.Host)
                {
                    if (!TryGetClock(out DateTimeManager clock))
                    {
                        return true;
                    }

                    // G-23: the host's bed ends the day for everyone, now
                    service.StartSharedNight(clock, DayTransitionGameState.sDayTransitionTriggerSequenceIdentifier,
                        WakeTarget(clock, 1, passedOut: false), "the host went to bed", controller);
                    return false;
                }

                // G-23: a client's bed starts no night
                service.Refused++;
                service.LastRefused = "going to bed (the host ends the day)";
                service.RefuseBed();
                service.NightEvent("This player confirmed the bed: refused, in a room the host ends the day (G-23).");
                return false;
            }

            if (!s_Waiting)
            {
                s_Waiting = true;
                s_WaitingSince = Time.realtimeSinceStartup;
                NoteNightWorld();
                service.NightEvent("This player confirmed the bed: waiting for the others.");
                service.SendReadyIfChanged(force: true);
            }

            return false;
        }

        /// <summary>Prefix on <c>DayTransitionController.CancelDayTransitionSequence</c>: the player got up again.</summary>
        public static void BeforeCancelSequence()
        {
            ClockService service = s_Local;
            if (service == null)
            {
                return;
            }

            if (s_BedPageRefusing)
            {
                RestoreBedPage();
                service.NightEvent("This player got up again (the host ends the day).");
            }

            if (!s_Waiting)
            {
                return;
            }

            StopWaiting();
            service.NightEvent("This player got up again: no longer waiting in bed.");
            service.SendReadyIfChanged(force: true);
        }

        private static void StopWaiting()
        {
            s_Waiting = false;
            s_WaitingSince = -1f;
            NightWaitPage.Restore();
        }

        /// <summary>A client's bed page (G-23): says that the host ends the day, its Sleep button off.</summary>
        private void RefuseBed()
        {
            if (!s_BedPageRefusing)
            {
                s_BedPageRefusing = true;
                NoteNightWorld();
                BedsRefused++;
                NightEvent("This player is at the bed: in a room the host ends the day (G-23); the page says so and no night starts here.");
            }

            NightWaitPage.Show(HostEndsTheDayText);
        }

        private static void RestoreBedPage()
        {
            if (!s_BedPageRefusing)
            {
                return;
            }

            s_BedPageRefusing = false;
            NightWaitPage.Restore();
        }

        /// <summary>Prefix and postfix on <c>DayTransitionController.DoDateChange</c>: the night's date change.</summary>
        public static void BeforeDoDateChange(DayTransitionController controller)
        {
            ClockService service = s_Local;
            if (service == null || s_Night == null || controller == null)
            {
                return;
            }

            Retarget(controller, s_Night.Target);
            s_NightDateChanging = true;
        }

        public static void AfterDoDateChange()
        {
            ClockService service = s_Local;
            if (!s_NightDateChanging || service == null || s_Night == null)
            {
                s_NightDateChanging = false;
                return;
            }

            s_NightDateChanging = false;
            s_Night.DateChangedHere = true;
            if (TryGetClock(out DateTimeManager clock))
            {
                // The host's own date change counts once more in its clock: a client has made it already
                service.m_AppliedOverrideCount = s_Night.HostOverrideCount + 1;
                service.m_NightCountFloor = s_Night.HostOverrideCount + 1;
                service.m_HaveBaseline = true;
                service.NightEvent($"The date changed: {Text(clock.CurrentDateTime)} (night {s_Night.Number}, {s_Night.HowHere}).");
            }
        }

        /// <summary>Postfix on <c>DayTransitionController.DoDayTransitionSequenceCompleted</c>: this game's night is over.</summary>
        public static void AfterSequenceCompleted()
        {
            ClockService service = s_Local;
            StopWaiting();
            RestoreBedPage();
            if (service == null || s_Night == null)
            {
                return;
            }

            s_Night.SubStates.Add(new KeyValuePair<string, DateTime>("(over)", DateTime.UtcNow));
            s_LastSubState = null;

            float took = s_Night.StartedAt >= 0f ? Time.realtimeSinceStartup - s_Night.StartedAt : -1f;
            string now = TryGetClock(out DateTimeManager clock) ? Text(clock.CurrentDateTime) : "?";
            service.NightEvent($"Night {s_Night.Number} is over here ({took:0.0} s): {now}.");
            s_LastNight = s_Night;
            s_Night = null;
            s_PassOutsRefused = 0;
            service.m_Ready.Clear();
        }

        /// <summary>Prefix on <c>PlayerSleepController.UpdatePlayerSleepState</c>: false (skip) while waiting in bed or in the night.</summary>
        public static bool SleepStateRuns()
        {
            return s_Local == null || LocalRole == ClockRole.Own || (!s_Waiting && s_Night == null);
        }

        /// <summary>Prefix on <c>AutoSaveManager.StartAutoSave</c>: true (refuse) on a client in a room. The host saves.</summary>
        public static bool RefuseAutoSaveOnClient()
        {
            ClockService service = s_Local;
            if (service == null || !service.IsClientInRoom)
            {
                return false;
            }

            AutosavesRefused++;
            service.NightEvent("Not autosaving: in someone else's room only the host saves (G-19; every other save is refused at SaveGameManager.SaveGame, G-20).");
            return true;
        }

        // ------------------------------------------------------------------ every frame (LateUpdate)

        private void NightUpdate(DateTimeManager clock)
        {
            if (!IsGame)
            {
                return;
            }

            ClockRole role = Role;
            DayTransitionController controller = clock.m_ActiveDayTransitionController;
            TrackSubState(controller);
            bool everyone = EveryoneToBed;
            bool atBed = controller != null && InConfirmation(controller);

            // A-13: the room's rule became the host's bed while this player waited in bed
            if (s_Waiting && !everyone && role != ClockRole.Own && s_Night == null)
            {
                if (role == ClockRole.Host && atBed)
                {
                    StopWaiting();
                    NightEvent("The room's rule is now the host's bed (A-13) and the host waits in bed: its bed ends the day now.");
                    StartSharedNight(clock, DayTransitionGameState.sDayTransitionTriggerSequenceIdentifier, WakeTarget(clock, 1, passedOut: false),
                        "the host went to bed", controller);
                    return;
                }

                if (role == ClockRole.Client)
                {
                    StopWaiting();
                    NightEvent("The host's rule is now the host's bed (A-13): no longer waiting in bed.");
                    SendReadyIfChanged(force: true);
                }
            }

            BedNotices(role, everyone);

            // A client's bed (G-23): its page says that the host ends the day while it shows the question
            if (role == ClockRole.Client && !everyone && s_Night == null && atBed)
            {
                RefuseBed();
            }
            else if (s_BedPageRefusing && (!atBed || role != ClockRole.Client || s_Night != null || everyone))
            {
                // Gone, the night started, no longer in someone else's room (alone again: the bed is this game's own), or
                // the host's rule is now everyone in bed (A-13): the bed works again
                RestoreBedPage();
            }

            if (s_Waiting)
            {
                if (controller == null || !InConfirmation(controller))
                {
                    StopWaiting();
                    SendReadyIfChanged(force: true);
                }
                else if (role == ClockRole.Own)
                {
                    // Nobody else to wait for any more: the night goes on as in single player
                    StopWaiting();
                    NightEvent("No other player in the room any more: sleeping on alone.");
                    s_StartingNight = true;
                    try
                    {
                        controller.AdvanceDayTransitionSequence();
                    }
                    finally
                    {
                        s_StartingNight = false;
                    }

                    return;
                }
                else
                {
                    NightWaitPage.Show(WaitText());
                }
            }

            if (role == ClockRole.Client)
            {
                SendReadyIfChanged(force: false);
            }

            if (s_Night != null && !s_Night.StartedHere)
            {
                // This player was busy when the night started: in as soon as it is back in the world (or at the bed). A
                // client warped to the host's bed (G-23) is here too, until its bed's question shows and is skipped.
                if (controller != null)
                {
                    if (InConfirmation(controller))
                    {
                        ContinueBed(controller, s_Night, !s_Night.WarpedHere ? "bed (after the night started)"
                            : s_Night.HomeBed.Length > 0 ? "a bed of this game's home (warped beside it)" : "the host's bed (warped beside it)");
                    }
                }
                else if (StateRunsClock())
                {
                    EnterNight(clock, s_Night);
                }

                return;
            }

            if (role != ClockRole.Host || s_Night != null)
            {
                return;
            }

            // The host decides when the night starts
            foreach (int gone in m_Ready.Keys.Where(actor => m_RealtimeLayer.GetPlayerByActorID(actor) == null).ToList())
            {
                m_Ready.Remove(gone);
            }

            if (PassOutReached(clock))
            {
                StartSharedNight(clock, DayTransitionGameState.sPassOutSequenceIdentifier, WakeTarget(clock, 0, passedOut: true), "midnight");
            }
            else if (everyone && (s_Waiting || Multiplayer.HeadlessServer.IsServer) && m_Votes.Count > 0 &&
                     m_Votes.Keys.All(actor => m_Ready.TryGetValue(actor, out bool ready) && ready))
            {
                StartSharedNight(clock, DayTransitionGameState.sDayTransitionTriggerSequenceIdentifier, WakeTarget(clock, 1, passedOut: false), "everyone is in bed");
            }
        }

        /// <summary>Logs the night's sub-states as this game enters them, with the wall clock, into the plan.</summary>
        private void TrackSubState(DayTransitionController controller)
        {
            string sub = controller != null ? controller.m_GameState?.m_ActiveSequence?.ActiveSubState?.DebugName : null;
            if (sub == s_LastSubState)
            {
                return;
            }

            s_LastSubState = sub;
            if (sub == null)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;
            NightPlan night = s_Night;
            night?.SubStates.Add(new KeyValuePair<string, DateTime>(sub, now));
            string sequence = controller.m_GameState?.m_ActiveSequence?.Identifier;
            if (night != null || Role != ClockRole.Own || Configs.Debug_TraceLogging)
            {
                Log($"[Night] {sequence} -> {sub} at {now:HH:mm:ss.fff} UTC" + (night != null ? $" (night {night.Number})" : "") + ".");
            }
        }

        private string WaitText()
        {
            (int inBed, int players) = BedCount();
            return $"Waiting for the others to go to bed ({inBed} of {players} in bed)...";
        }

        // ------------------------------------------------------------------ who is in bed (A-13)

        private int LocalActor => m_RealtimeLayer?.GetLocalPlayer()?.ActorID ?? -1;

        /// <summary>
        /// Host: who waits in bed for the others under G-19's rule (A-13), the host first if it waits, then each client in the
        /// world (one that votes on the clock) that says it waits. Empty under G-23's rule.
        /// </summary>
        private List<int> HostInBed()
        {
            List<int> inBed = new List<int>();
            if (!Configs.Photon_EveryoneToBed)
            {
                return inBed;
            }

            int local = LocalActor;
            if (s_Waiting && local >= 0)
            {
                inBed.Add(local);
            }

            inBed.AddRange(m_Votes.Keys.Where(actor => m_Ready.TryGetValue(actor, out bool ready) && ready).OrderBy(actor => actor));
            return inBed;
        }

        /// <summary>
        /// Who waits in bed now (A-13): the host's own count, or on a client the host's latest (with this player, if it has
        /// gone to bed since).
        /// </summary>
        private List<int> InBedNow()
        {
            if (CurrentRole() == ClockRole.Host)
            {
                return HostInBed();
            }

            List<int> inBed = m_HostState != null && m_HostState.EveryoneToBed ? new List<int>(m_HostState.InBed) : new List<int>();
            int local = LocalActor;
            if (s_Waiting && local >= 0 && !inBed.Contains(local))
            {
                inBed.Add(local);
            }

            return inBed;
        }

        /// <summary>The host counts as one of the players the night waits for, but a server (6.9): it is nobody's.</summary>
        private static int HostCounted => Multiplayer.HeadlessServer.IsServer ? 0 : 1;

        /// <summary>How many players wait in bed, of how many the night waits for (A-13).</summary>
        private (int inBed, int players) BedCount()
        {
            int inBed = InBedNow().Count;
            int players = CurrentRole() == ClockRole.Host ? HostCounted + m_Votes.Count : m_HostState?.Players ?? 0;
            return (inBed, Math.Max(Math.Max(players, inBed), 1));
        }

        /// <summary>A-13, for the status: who waits in bed now, and how many players the night waits for.</summary>
        public (List<int> inBed, int players) BedState() => (InBedNow(), BedCount().players);

        /// <summary>Host: the room's rule and who is in bed, into the clock it sends (A-13).</summary>
        private void FillNightRule(ClockState state)
        {
            state.EveryoneToBed = EveryoneToBed;
            state.Players = HostCounted + m_Votes.Count;
            state.InBed = HostInBed();
        }

        /// <summary>The name the others see over this player's hobbit (A-17), for the toasts.</summary>
        private string HobbitNameOf(int actor)
        {
            IPlayer player = m_RealtimeLayer?.GetPlayerByActorID(actor);
            string name = RemotePlayer.Find(player?.UserID)?.TagName;
            if (string.IsNullOrEmpty(name))
            {
                name = player?.Name;
            }

            return string.IsNullOrEmpty(name) ? "Another player" : name;
        }

        /// <summary>
        /// A-13: tells this player, with the game's own toast, when another player goes to bed under G-19's rule (unless this
        /// player is in bed too), and a client when the host changes the room's rule.
        /// </summary>
        private void BedNotices(ClockRole role, bool everyone)
        {
            if (role == ClockRole.Own)
            {
                m_SeenInBed.Clear();
                m_BedToastAt.Clear();
                m_SeenRule = null;
                return;
            }

            if (role == ClockRole.Client && m_SeenRule != null && m_SeenRule != everyone)
            {
                NightEvent($"The host changed the room's rule: {(everyone ? "everyone in bed (G-19)" : "the host's bed (G-23)")}.");
                NightToast.Show("Ending the day", everyone
                    ? "The host changed it: the day now ends when everyone is in bed."
                    : "The host changed it: the day now ends when the host goes to bed.");
            }

            m_SeenRule = everyone;

            List<int> inBed = everyone && s_Night == null ? InBedNow() : new List<int>();
            int local = LocalActor;
            float now = Time.realtimeSinceStartup;
            foreach (int actor in inBed)
            {
                if (m_SeenInBed.Contains(actor) || actor == local)
                {
                    continue;
                }

                string name = HobbitNameOf(actor);
                (int count, int players) = BedCount();
                NightEvent($"{name} is in bed ({count} of {players}).");
                if (!s_Waiting && (!m_BedToastAt.TryGetValue(actor, out float at) || now - at >= BedToastRepeatSeconds))
                {
                    m_BedToastAt[actor] = now;
                    NightToast.Show("Bedtime", $"{name} is in bed. The day ends when everyone is in bed ({count} of {players}).");
                }
            }

            m_SeenInBed.Clear();
            m_SeenInBed.UnionWith(inBed);
        }

        private void SendReadyIfChanged(bool force)
        {
            if (!IsGame || !IsClientInRoom)
            {
                return;
            }

            bool waiting = s_Waiting;
            if (m_ReadySent == null && !waiting)
            {
                m_ReadySent = false; // nothing to tell yet
                return;
            }

            bool due = m_ReadySent != waiting || (waiting && Time.realtimeSinceStartup - m_ReadySentAt >= ReadyRepeatSeconds);
            if (!due && !force)
            {
                return;
            }

            if (m_ReadySent == waiting && !waiting)
            {
                return;
            }

            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host == null || host.IsLocal)
            {
                return;
            }

            m_RealtimeLayer.SendCustomPacket(PacketCodes.NightReady, new NightReadyNetworkEvent(null, waiting).Serialize(), host.ActorID);
            if (m_ReadySent != waiting)
            {
                Log($"[Night] Told the host: {(waiting ? "waiting in bed" : "not in bed")}.");
            }

            m_ReadySent = waiting;
            m_ReadySentAt = Time.realtimeSinceStartup;
        }

        /// <summary>Whether the host's clock has reached the pass-out time (the game's own test, <c>UpdatePlayerSleepState</c>).</summary>
        private static bool PassOutReached(DateTimeManager clock)
        {
            DateTimeManager.PlayerSleepController sleep = clock.m_PlayerSleepController;
            if (sleep == null || !clock.EnablePlayerSleep)
            {
                return false;
            }

            ShireDateTime now = clock.CurrentDateTime;
            return sleep.m_NextPassOutDate.CompareTo(now.Date) == 0 && now.Time >= sleep.m_TimeAtWhichPlayerPassesOut;
        }

        /// <summary>
        /// When a night started now ends, by the game's own rule (<c>DateTimeManager.GetWakeUpDateTime</c>): a bed's night
        /// (one day on) wakes at dawn, a pass-out sleeps its hours.
        /// </summary>
        private static ShireDateTime WakeTarget(DateTimeManager clock, int days, bool passedOut)
        {
            DateTimeManager.PlayerSleepController sleep = clock.m_PlayerSleepController;
            DateTimeManager.PlayerSleepController.PlayerSleepState saved = sleep.m_SleepState;
            sleep.m_SleepState = passedOut
                ? DateTimeManager.PlayerSleepController.PlayerSleepState.PassedOut
                : saved == DateTimeManager.PlayerSleepController.PlayerSleepState.PassedOut
                    ? DateTimeManager.PlayerSleepController.PlayerSleepState.Normal
                    : saved;
            try
            {
                return clock.GetWakeUpDateTime(days, clock.CurrentDateTime);
            }
            finally
            {
                sleep.m_SleepState = saved;
            }
        }

        // ------------------------------------------------------------------ the host starts the night

        /// <summary>
        /// Host: starts the night for everyone. <paramref name="bed"/> is the host's bed question when its bed ends the day
        /// (G-23): the plan then names a spot beside that bed for every other player.
        /// </summary>
        private void StartSharedNight(DateTimeManager clock, string sequence, ShireDateTime wake, string reason, DayTransitionController bed = null)
        {
            m_NightNumber++;
            NightsStarted++;
            NightPlan plan = NightPlan.For(m_NightNumber, wake, sequence, reason, s_OverrideCount);
            if (bed != null && !EveryoneToBed)
            {
                try
                {
                    plan.Spots = BedSpots(bed.m_TeleportLocation);
                }
                catch (Exception e)
                {
                    LogError("[Night] Could not find spots beside the host's bed: " + e);
                }
            }

            string ready = EveryoneToBed
                ? string.Join(", ", m_Votes.Select(v => $"{v.Value.Name}: {(m_Ready.TryGetValue(v.Key, out bool r) && r ? "in bed" : "up")}"))
                : "";
            NightEvent($"Starting the night for everyone at {Text(clock.CurrentDateTime)}: {plan}" + (ready.Length > 0 ? $" ({ready})" : "") + ".");
            m_RealtimeLayer.BroadcastPacket(PacketCodes.NightStart, plan.Serialize(), false, 0);
            plan.ReceivedAt = Time.realtimeSinceStartup;
            plan.ReceivedAtUtc = DateTime.UtcNow;
            BeginNightHere(clock, plan);
        }

        /// <summary>
        /// Host (G-23): a spot beside the bed nearest <paramref name="host"/> (where the host stands at it) for every other
        /// player in the room. The bed's own bedside spots (where the game wakes a sleeper), the one farthest from the host
        /// first; with more players than spots, a step further out. Each faces the bed.
        /// </summary>
        private List<NightPlan.BedSpot> BedSpots(Location host)
        {
            List<NightPlan.BedSpot> spots = new List<NightPlan.BedSpot>();
            List<IPlayer> others = (m_RealtimeLayer.ActivePlayers ?? new List<IPlayer>())
                .Where(p => p != null && !p.IsLocal)
                .OrderBy(p => p.ActorID)
                .ToList();
            if (others.Count == 0)
            {
                return spots;
            }

            Vector3 at = host.Position;
            DayTransitionTrigger bed = UnityEngine.Object.FindObjectsOfType<DayTransitionTrigger>()
                .Where(b => b != null && b.isActiveAndEnabled)
                .OrderBy(b => (b.transform.position - at).sqrMagnitude)
                .FirstOrDefault();

            List<NightPlan.BedSpot> beside = SpotsBeside(bed, at, others.Count, host);
            for (int i = 0; i < others.Count; i++)
            {
                beside[i].Actor = others[i].ActorID;
                spots.Add(beside[i]);
            }

            return spots;
        }

        /// <summary>
        /// <paramref name="count"/> spots beside <paramref name="bed"/>: its own bedside spots (where the game wakes a sleeper),
        /// the one farthest from <paramref name="farFrom"/> first; with more players than spots, a step further out each time
        /// round. Each faces the bed. With no bed, beside <paramref name="fallback"/>. Actors are left 0.
        /// </summary>
        public static List<NightPlan.BedSpot> SpotsBeside(DayTransitionTrigger bed, Vector3 farFrom, int count, Location fallback)
        {
            List<NightPlan.BedSpot> spots = new List<NightPlan.BedSpot>();
            Vector3 at = farFrom;
            Location host = fallback;
            List<Vector3> candidates = new List<Vector3>();
            Vector3 bedAt = bed != null ? bed.transform.position : at + host.Forward;
            BedSpawnPointProvider provider = bed != null ? bed.m_SpawnPointProvider : null;
            if (provider != null && provider.m_Colliders != null)
            {
                bool[] valid = provider.SpawnPointValidityState;
                for (int i = 0; i < provider.m_Colliders.Length; i++)
                {
                    PlaceableBedsideSpawnPointCollider side = provider.m_Colliders[i];
                    if (side != null && (valid == null || i >= valid.Length || valid[i]))
                    {
                        candidates.Add(side.transform.position);
                    }
                }
            }

            if (candidates.Count == 0 && bed != null)
            {
                candidates.Add(bed.GetPlayerSpawnLocation().Position);
            }

            if (candidates.Count == 0)
            {
                // No bed found: beside the host
                candidates.Add(at + host.Right * 0.8f);
            }

            candidates = candidates.OrderByDescending(c => (c - at).sqrMagnitude).ToList();
            for (int i = 0; i < count; i++)
            {
                Vector3 spot = candidates[i % candidates.Count];
                int round = i / candidates.Count;
                if (round > 0)
                {
                    // More players than bedside spots: a step further from the bed each time round
                    Vector3 away = spot - bedAt;
                    away.y = 0f;
                    spot += (away.sqrMagnitude > 0.01f ? away.normalized : Vector3.right) * (0.7f * round);
                }

                spot = NavMeshUtils.FindNearestNavMeshPosition(spot, 2f, -1);
                Vector3 look = bedAt - spot;
                look.y = 0f;
                float yaw = look.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(look, Vector3.up).eulerAngles.y : host.Rotation.eulerAngles.y;
                spots.Add(new NightPlan.BedSpot { Position = spot, Yaw = yaw });
            }

            return spots;
        }

        // ------------------------------------------------------------------ packets

        private void OnNightReady(NightReadyNetworkEvent readyEvent)
        {
            IPlayer sender = readyEvent.Packet?.Sender;
            if (!IsGame || sender == null || sender.IsLocal || m_RealtimeLayer == null || !m_RealtimeLayer.LocalPlayerIsHost)
            {
                return;
            }

            bool had = m_Ready.TryGetValue(sender.ActorID, out bool was);
            m_Ready[sender.ActorID] = readyEvent.Waiting;
            if (!had || was != readyEvent.Waiting)
            {
                string name = string.IsNullOrEmpty(sender.Name) ? "actor " + sender.ActorID : sender.Name;
                NightEvent($"{name} {(readyEvent.Waiting ? "is in bed, waiting for the others" : "got up again")}.");
            }
        }

        private void OnNightStart(NightStartNetworkEvent startEvent)
        {
            IPlayer sender = startEvent.Packet?.Sender;
            if (!IsGame || sender == null || sender.IsLocal || !sender.IsHost || !IsClientInRoom)
            {
                return;
            }

            NightPlan plan;
            try
            {
                plan = NightPlan.Deserialize(startEvent.Plan);
            }
            catch (Exception e)
            {
                LogError($"Could not read the host's night ({startEvent.Plan?.Length ?? 0} bytes): {e.Message}");
                return;
            }

            if (s_Night != null && s_Night.Number == plan.Number)
            {
                return;
            }

            plan.ReceivedAt = Time.realtimeSinceStartup;
            plan.ReceivedAtUtc = DateTime.UtcNow;
            if (!TryGetClock(out DateTimeManager clock))
            {
                LogWarning($"[Night] The host started {plan}, but this game has no clock.");
                return;
            }

            NightEvent($"The host started the night at its {Text(clock.CurrentDateTime)} (here): {plan}.");
            BeginNightHere(clock, plan);
        }

        // ------------------------------------------------------------------ every game plays its own night

        private void BeginNightHere(DateTimeManager clock, NightPlan plan)
        {
            s_Night = plan;
            s_NightWorld = clock;
            s_LastSubState = null;
            DayTransitionController controller = clock.m_ActiveDayTransitionController;
            if (controller != null)
            {
                if (InConfirmation(controller))
                {
                    string how = CurrentRole() == ClockRole.Host || s_Waiting ? "bed"
                        : s_BedPageRefusing ? "the host's bed (from its own bed's page)"
                        : "bed (not yet confirmed)";
                    ContinueBed(controller, plan, how);
                }
                else
                {
                    Retarget(controller, plan.Target);
                    Started(plan, "its night was running already");
                }

                return;
            }

            if (StateRunsClock())
            {
                EnterNight(clock, plan);
                return;
            }

            plan.HowHere = "busy: in as soon as back in the world";
            NightEvent($"This player is busy ({ActiveStateName()}): their night starts when they are back in the world.");
        }

        /// <summary>
        /// A player out of bed goes into the shared night: to the host's bed when the host's bed ended the day (G-23), else
        /// passing out where they stand.
        /// </summary>
        private void EnterNight(DateTimeManager clock, NightPlan plan)
        {
            if (plan.EveryoneToTheBed && CurrentRole() == ClockRole.Client && MySpot(plan) != null)
            {
                GoToBed(clock, plan);
                return;
            }

            PassOut(clock, plan);
        }

        /// <summary>
        /// This client's spot for a night the host's bed started (G-23): beside the host's bed, or (A-18e) when this game shows
        /// another home than the host's, beside a bed of that home (<see cref="HomeBeds"/>); if none is loaded yet, beside the
        /// host's bed for now and looked for again as the night wakes the player.
        /// </summary>
        private NightPlan.BedSpot MySpot(NightPlan plan)
        {
            IPlayer local = m_RealtimeLayer?.GetLocalPlayer();
            NightPlan.BedSpot hostSpot = local != null ? plan.SpotFor(local.ActorID) : null;
            if (hostSpot == null || !plan.EveryoneToTheBed || !HomeBeds.Wanted)
            {
                return hostSpot;
            }

            if (HomeBeds.TryFind(out NightPlan.BedSpot spot, out string how))
            {
                if (plan.HomeBed != how)
                {
                    plan.HomeBed = how;
                    plan.HomeBedLater = false;
                    HomeBeds.Noted(how);
                    NightEvent($"This game shows {HomeRules.HomeName(HomeRules.ShownKey)}, not the host's: sleeping {how} (A-18e).");
                }

                return spot;
            }

            if (!plan.HomeBedLater && plan.HomeBed.Length == 0)
            {
                plan.HomeBedLater = true;
                NightEvent($"This game shows {HomeRules.HomeName(HomeRules.ShownKey)}, not the host's, but no bed of it is loaded here: beside the host's bed " +
                           "for now, and beside this home's bed as the night wakes the player if one is there by then (A-18e).");
            }

            return hostSpot;
        }

        /// <summary>
        /// Prefix on <c>DayTransitionController.TeleportPlayer</c> (the day summary opening: where the night wakes the player).
        /// A-18e: a client that found no bed of its home as the night started looks again, now that its house has loaded.
        /// </summary>
        public static void BeforeTeleportPlayer(DayTransitionController controller)
        {
            ClockService service = s_Local;
            NightPlan plan = s_Night;
            if (service == null || plan == null || controller == null || !plan.HomeBedLater || !HomeBeds.Wanted)
            {
                return;
            }

            plan.HomeBedLater = false;
            if (!HomeBeds.TryFind(out NightPlan.BedSpot spot, out string how))
            {
                service.NightEvent("Still no bed of this game's home loaded as the night wakes the player: waking beside the host's bed (A-18e).");
                return;
            }

            plan.HomeBed = how + " (found as the night woke the player)";
            plan.WokeAt = spot.Position;
            controller.m_TeleportLocation = spot.Location;
            HomeBeds.Noted(plan.HomeBed);
            service.NightEvent($"Waking {plan.HomeBed} (A-18e).");
        }

        /// <summary>
        /// G-23: warps this game's hobbit to its spot beside the host's bed and starts the bed's night there; its question is
        /// skipped as it shows (<see cref="NightUpdate"/>), so the night goes on as if this player had confirmed the bed.
        /// </summary>
        private void GoToBed(DateTimeManager clock, NightPlan plan)
        {
            Location spot = MySpot(plan).Location;
            WarpToBed(plan, spot);
            s_StartingNight = true;
            try
            {
                clock.DoDayTransition(DayTransitionGameState.sDayTransitionTriggerSequenceIdentifier, plan.Target, spot);
            }
            finally
            {
                s_StartingNight = false;
            }

            if (clock.m_ActiveDayTransitionController != null)
            {
                plan.HowHere = "warped to the host's bed: its question is skipped as it shows";
                NightEvent($"This game's bed night is set up beside {(plan.HomeBed.Length > 0 ? "a bed of this game's home" : "the host's bed")}, {(Time.realtimeSinceStartup - plan.ReceivedAt) * 1000f:0} ms after the plan.");
            }
            else
            {
                LogWarning("[Night] Could not start this game's bed night beside the host's bed: the game made no day transition. Passing out instead.");
                PassOut(clock, plan);
            }
        }

        private void WarpToBed(NightPlan plan, Location spot)
        {
            if (plan.WarpedHere)
            {
                return;
            }

            if (!Singleton<TotS.PlayerManager>.TryGetInstance(out TotS.PlayerManager players) || players == null || players.ActivePlayer == null)
            {
                LogWarning("[Night] No player to warp to the host's bed.");
                return;
            }

            Vector3 from = players.ActivePlayer.transform.position;
            players.WarpActivePlayer(spot);
            plan.WarpedHere = true;
            plan.WarpedTo = spot.Position;
            plan.WarpedAtUtc = DateTime.UtcNow;
            NightEvent($"Warped to {(plan.HomeBed.Length > 0 ? "a bed of this game's home" : "the host's bed")}: {NightPlan.Fmt(from)} -> {NightPlan.Fmt(spot.Position)} ({Vector3.Distance(from, spot.Position):0.0} m), " +
                       $"{(Time.realtimeSinceStartup - plan.ReceivedAt) * 1000f:0} ms after the plan.");
        }

        private void ContinueBed(DayTransitionController controller, NightPlan plan, string how)
        {
            StopWaiting();
            RestoreBedPage();
            if (plan.EveryoneToTheBed && CurrentRole() == ClockRole.Client && MySpot(plan) != null)
            {
                // G-23: this client sleeps beside the host's bed, and wakes there
                Location spot = MySpot(plan).Location;
                controller.m_TeleportLocation = spot;
                WarpToBed(plan, spot);
            }

            Retarget(controller, plan.Target);
            Started(plan, how);
            s_StartingNight = true;
            try
            {
                controller.AdvanceDayTransitionSequence();
            }
            finally
            {
                s_StartingNight = false;
            }
        }

        private void PassOut(DateTimeManager clock, NightPlan plan)
        {
            string sequence = plan.SequenceOutOfBed;
            s_StartingNight = true;
            try
            {
                clock.DoDayTransition(sequence, plan.Target);
            }
            finally
            {
                s_StartingNight = false;
            }

            if (clock.m_ActiveDayTransitionController != null)
            {
                Started(plan, sequence == DayTransitionGameState.sPassOutSequenceIdentifier ? "passing out" : sequence);
            }
            else
            {
                LogWarning($"[Night] Could not start this game's night ({sequence}): the game made no day transition.");
            }
        }

        private void Started(NightPlan plan, string how)
        {
            plan.StartedHere = true;
            plan.StartedAt = Time.realtimeSinceStartup;
            plan.StartedAtUtc = DateTime.UtcNow;
            plan.HowHere = how;
            NightsPlayed++;
            NightEvent($"This game's night starts ({how}), {(plan.StartedAt - plan.ReceivedAt) * 1000f:0} ms after the plan; it ends at {Text(plan.Target)}.");
        }

        /// <summary>Makes the controller end its night on <paramref name="target"/> (as the game's date-time nights do).</summary>
        private static void Retarget(DayTransitionController controller, ShireDateTime target)
        {
            if (controller.m_DayModificationDayTransitionCompleteDelegate == null && controller.m_DateTimeModificationDayTransitionCompleteDelegate == null)
            {
                return; // its date has changed already
            }

            if (!TryGetClock(out DateTimeManager clock))
            {
                return;
            }

            controller.m_NewDateTime = target;
            controller.m_TargetDate = target.Date;
            controller.m_DayModificationDayTransitionCompleteDelegate = null;
            controller.m_DateTimeModificationDayTransitionCompleteDelegate = clock.PostDayTransitionToDateTime;
        }

        /// <summary>Whether the night shows the bed's "sleep until morning?" question.</summary>
        public static bool InConfirmation(DayTransitionController controller)
        {
            DayTransitionGameState.DayTransitionSubGameState sub = controller?.m_GameState?.m_ActiveSequence?.ActiveSubState;
            return sub != null && sub.m_ID == DayTransitionGameState.DayTransitionID.TransitionConfirmation;
        }

        private static void NoteNightWorld()
        {
            if (TryGetClock(out DateTimeManager clock))
            {
                s_NightWorld = clock;
            }
        }

        /// <summary>
        /// BUG-90 (E-9.2), every frame: a night, a wait in bed or a client's refusing bed page whose world is gone (no clock now,
        /// or another world's clock) is over here. Its controller went with the world, so <see cref="AfterSequenceCompleted"/>
        /// never ran: without this a client that reloaded the host's world during a night kept the old night, its clock never
        /// ran by itself again and the next night starts were swallowed; a game that hosted later could start no night.
        /// </summary>
        private void ForgetNightOfGoneWorld()
        {
            if (s_Night == null && !s_Waiting && !s_BedPageRefusing)
            {
                return;
            }

            bool hasClock = TryGetClock(out DateTimeManager clock);
            if (hasClock && clock == s_NightWorld)
            {
                return;
            }

            string what = s_Night != null ? $"night {s_Night.Number}" : s_Waiting ? "the wait in bed" : "the bed page";
            NightsDroppedWithWorld++;
            NightEvent($"The world {what} began in is gone ({(hasClock ? "another world is loaded" : "no world loaded")}): {what} is over here.");
            if (s_Night != null)
            {
                s_Night.SubStates.Add(new KeyValuePair<string, DateTime>("(world unloaded)", DateTime.UtcNow));
                s_LastNight = s_Night;
                s_Night = null;
            }

            s_LastSubState = null;
            s_PassOutsRefused = 0;
            s_Waiting = false;
            s_WaitingSince = -1f;
            s_BedPageRefusing = false;
            s_NightWorld = null;
            m_Ready.Clear();
            m_ReadySent = null;
            m_NightCountFloor = 0;
        }

        private void ResetNightForRoom()
        {
            m_SeenInBed.Clear();
            m_BedToastAt.Clear();
            m_SeenRule = null;
            m_Ready.Clear();
            m_ReadySent = null;
            m_ReadySentAt = -1f;
            m_NightCountFloor = 0;
        }
    }
}
