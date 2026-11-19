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
using TotS.Scripts.DateTime;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// The shared night (backlog G-19; the rule is in <c>docs/systems/15-clock-and-weather.md</c>, The night).
    /// <list type="bullet">
    /// <item>A player who confirms the bed waits in it ("waiting for the others"): the bed's page says so and the night does
    /// not start. A client tells the host (<see cref="NightReadyNetworkEvent"/>). The page's cancel gets the player up.</item>
    /// <item>The host starts the night for everyone (<see cref="NightStartNetworkEvent"/>, a <see cref="NightPlan"/>) when
    /// every player waits in bed, when its clock reaches the pass-out time (midnight), or when its game starts a night of its
    /// own (the debug "next day", a festival's end). The plan names one date and time to wake at.</item>
    /// <item>Each game plays its own night: the bed's for a player waiting in bed, else the host's sequence (passing out for
    /// the bed's), and ends it on the plan's date and time. A player busy elsewhere (a menu, a dialogue) passes out as soon as
    /// it is back in the world.</item>
    /// <item>A client's clock waits during its own night and its night sets its date; the host's date change is not repeated
    /// there. A client in a room writes no autosave (the night's, the wardrobe's, a quest's): the host saves.</item>
    /// </list>
    /// </summary>
    public partial class ClockService
    {
        /// <summary>A client repeats that it waits in bed this often, in case the host missed it.</summary>
        private const float ReadyRepeatSeconds = 5f;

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
                    service.PassOut(clock, s_Night);
                }

                return false;
            }

            if (bed)
            {
                return true; // the "sleep until morning?" question; the wait starts when it is confirmed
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
        /// Prefix on <c>DayTransitionController.AdvanceDayTransitionSequence</c>: the bed's question confirmed. In a room the
        /// player waits for the others instead (returns false), until the host starts the night.
        /// </summary>
        public static bool BeforeAdvanceSequence(DayTransitionController controller)
        {
            ClockService service = s_Local;
            if (service == null || s_StartingNight || controller == null || !InConfirmation(controller))
            {
                return true;
            }

            if (service.CurrentRole() == ClockRole.Own)
            {
                return true;
            }

            if (s_Night != null)
            {
                // The night was decided a moment ago: go on with it
                service.ContinueBed(controller, s_Night, "bed");
                return false;
            }

            if (!s_Waiting)
            {
                s_Waiting = true;
                s_WaitingSince = Time.realtimeSinceStartup;
                service.NightEvent("This player confirmed the bed: waiting for the others.");
                service.SendReadyIfChanged(force: true);
            }

            return false;
        }

        /// <summary>Prefix on <c>DayTransitionController.CancelDayTransitionSequence</c>: the player got up again.</summary>
        public static void BeforeCancelSequence()
        {
            ClockService service = s_Local;
            if (service == null || !s_Waiting)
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
            if (service == null || s_Night == null)
            {
                return;
            }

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
                // This player was busy when the night started: in as soon as it is back in the world (or at the bed)
                if (controller != null)
                {
                    if (InConfirmation(controller))
                    {
                        ContinueBed(controller, s_Night, "bed (after the night started)");
                    }
                }
                else if (StateRunsClock())
                {
                    PassOut(clock, s_Night);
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
            else if (s_Waiting && m_Votes.Keys.All(actor => m_Ready.TryGetValue(actor, out bool ready) && ready))
            {
                StartSharedNight(clock, DayTransitionGameState.sDayTransitionTriggerSequenceIdentifier, WakeTarget(clock, 1, passedOut: false), "everyone is in bed");
            }
        }

        private string WaitText()
        {
            if (Role != ClockRole.Host)
            {
                return "Waiting for the others to go to bed...";
            }

            int inBed = 1 + m_Votes.Keys.Count(actor => m_Ready.TryGetValue(actor, out bool ready) && ready);
            return $"Waiting for the others to go to bed ({inBed} of {1 + m_Votes.Count} in bed)...";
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

        private void StartSharedNight(DateTimeManager clock, string sequence, ShireDateTime wake, string reason)
        {
            m_NightNumber++;
            NightsStarted++;
            NightPlan plan = NightPlan.For(m_NightNumber, wake, sequence, reason, s_OverrideCount);
            string ready = string.Join(", ", m_Votes.Select(v => $"{v.Value.Name}: {(m_Ready.TryGetValue(v.Key, out bool r) && r ? "in bed" : "up")}"));
            NightEvent($"Starting the night for everyone at {Text(clock.CurrentDateTime)}: {plan}" + (ready.Length > 0 ? $" ({ready})" : "") + ".");
            m_RealtimeLayer.BroadcastPacket(PacketCodes.NightStart, plan.Serialize(), false, 0);
            plan.ReceivedAt = Time.realtimeSinceStartup;
            BeginNightHere(clock, plan);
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
            DayTransitionController controller = clock.m_ActiveDayTransitionController;
            if (controller != null)
            {
                if (InConfirmation(controller))
                {
                    ContinueBed(controller, plan, s_Waiting ? "bed" : "bed (not yet confirmed)");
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
                PassOut(clock, plan);
                return;
            }

            plan.HowHere = "busy: in as soon as back in the world";
            NightEvent($"This player is busy ({ActiveStateName()}): their night starts when they are back in the world.");
        }

        private void ContinueBed(DayTransitionController controller, NightPlan plan, string how)
        {
            StopWaiting();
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

        private void ResetNightForRoom()
        {
            m_Ready.Clear();
            m_ReadySent = null;
            m_ReadySentAt = -1f;
            m_NightCountFloor = 0;
        }
    }
}
