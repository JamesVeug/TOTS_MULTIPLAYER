using System.Linq;
using RealtimeService;
using TotS;
using TotS.DateTime;
using UnityEngine;

namespace Multiplayer;

internal static partial class ControlTools
{
    /// <summary>The shared clock (G-10): this game's clock, its role, and what the host decided or the client followed.</summary>
    private static object ClockReport()
    {
        ClockService service = ClockService.Local;
        DateTimeManager clock = Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager c) ? c : null;
        GameStateManager states = Singleton<GameStateManager>.TryGetInstance(out GameStateManager s) ? s : null;
        float now = Time.realtimeSinceStartup;
        ClockService.ClockRole role = service != null ? service.Role : ClockService.ClockRole.Own;

        return new
        {
            // Own: not in a room with another player. Host: this clock is everyone's. Client: following the host's.
            role = role.ToString(),
            date = clock == null ? null : Safe(() => clock.CurrentDateTime.Date.ToStringShort()),
            time = clock == null ? null : $"{clock.CurrentDateTime.Time.TimeSpan.Hours:00}:{clock.CurrentDateTime.Time.TimeSpan.Minutes:00}",
            secondsIntoMinute = clock == null ? (float?)null : clock.m_ElapsedSeconds,
            running = clock == null ? (bool?)null : clock.TimeIsRunning,
            // This game's own stops: its state and quest overrides (a client's only count as its vote)
            ownStop = clock == null ? (bool?)null : clock.TimeRunningOverrideActive,
            realSecondsPerGameHour = clock == null ? (float?)null : clock.GameHourDurationInRealTimeSeconds,
            weather = clock?.CurrentWeatherCondition.ToString(),
            weatherOverridden = clock == null ? (bool?)null : clock.IsWeatherConditionOverriden,
            season = clock?.CurrentSeason.ToString(),
            seasonOverridden = clock == null ? (bool?)null : clock.IsSeasonOverriden,
            activeState = states?.CurrentState?.DebugName,
            stateTime = states?.StateCapabilityTimeState.ToString(),
            timeScale = Time.timeScale,
            // A pause menu or modal open and kept from pausing this game (in a room with another player)
            keptRunningWhilePaused = ClockService.KeptRunning,
            // This game's festival (A-10; multiplayer_festival has more)
            festival = clock != null && ClockService.FestivalHere(clock),
            host = service == null || role != ClockService.ClockRole.Host ? null : new
            {
                sharedRunning = service.SharedRunning,
                why = service.Why,
                votes = service.Votes.Select(p => new
                {
                    actorId = p.Key,
                    name = p.Value.Name,
                    runs = p.Value.Runs,
                    state = p.Value.State,
                    secondsAgo = now - p.Value.At,
                }).ToList(),
                sent = service.Sent,
                lastSent = service.LastSent?.ToString(),
                lastSentSecondsAgo = service.LastSentAt >= 0f ? now - service.LastSentAt : (float?)null,
            },
            client = service == null || role == ClockService.ClockRole.Host ? null : new
            {
                received = service.Received,
                hostClock = service.HostState?.ToString(),
                hostFestival = service.HostState?.Festival,
                lastReceivedSecondsAgo = service.LastReceivedAt >= 0f ? now - service.LastReceivedAt : (float?)null,
                // Game minutes this clock was behind (+) or ahead (-) of the host's at the last packet, before any correction
                offsetMinutes = service.LastOffsetMinutes,
                corrections = service.Corrections,
                jumps = service.Jumps,
                lastCorrection = service.LastCorrection,
                lastCorrectionSecondsAgo = service.LastCorrectionAt >= 0f ? now - service.LastCorrectionAt : (float?)null,
                refused = service.Refused,
                lastRefused = service.LastRefused,
                votesSent = service.VotesSent,
                lastVote = service.LastVote,
            },
        };
    }
}
