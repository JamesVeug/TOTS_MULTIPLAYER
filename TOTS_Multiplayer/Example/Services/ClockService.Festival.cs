using System;
using Cysharp.Threading.Tasks;
using Multiplayer;
using TotS;
using TotS.DateTime;
using TotS.DateTime.Weather;
using TotS.Quests;
using TotS.UI;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// Festivals (backlog A-10; the rule is in <c>docs/systems/15-clock-and-weather.md</c>, Festivals). A festival is a
    /// story step's: its quest components (<c>QuestStartFestival</c>, <c>QuestChangeFestivalDayPeriod</c>,
    /// <c>QuestEndFestival</c>) run on every game as the host's story moves (A-01).
    /// <list type="bullet">
    /// <item><b>The host's festival is everyone's.</b> Its weather and time of day are the host's clock's (G-10), which
    /// carries the festival too (<see cref="ClockState.Festival"/>). On a client the festival's own clock calls (the weather
    /// override and its removal, the festival's day period, the festival's end night) are followed, not refused: the host's
    /// festival makes the same change and its clock brings it.</item>
    /// <item>Each game plays the festival's own parts (its music, no falling asleep, its time stop as its vote). A client
    /// whose quest component has not started the festival 3 s after the host's did (its scene not loaded there, a story
    /// taken whole, a test) starts it as the game starts a festival already under way; one the host has ended, ends it. A
    /// festival started that way is not its own story's: out of the room, the client ends it.</item>
    /// <item><b>A festival's day period</b> (<c>QuestChangeFestivalDayPeriod</c>): every game fades out and in; the host
    /// sets the time in the dark, a client waits in the dark (at most 4 s) until the host's time has reached it, and only
    /// the host completes the step, as the player who caused it.</item>
    /// <item><b>The festival's end</b> is a night of the host's: everyone's (G-19), the festival's own sequence, every
    /// game waking at the home.</item>
    /// </list>
    /// </summary>
    public partial class ClockService
    {
        /// <summary>A client starts or ends the host's festival itself once they have differed this long.</summary>
        private const float FestivalGraceSeconds = 3f;

        /// <summary>What started a festival a client started for the host's.</summary>
        private const string FollowedHow = "the host's festival";

        /// <summary>A client waits in the dark at most this long for the host's festival day period.</summary>
        private const float FestivalPeriodWaitSeconds = 4f;

        // Inside a festival's own call on this game (ApplyFestivalChanges, SetFestivalDayPeriod, RemoveFestivalTimeAndWeather)
        private static int s_FestivalCall;

        // The clock this game's festival is on (null: none). A world load makes a new clock, so an old festival is gone
        private static DateTimeManager s_FestivalClock;

        // What started this game's festival (for logs and the status)
        private static string s_FestivalHow;
        private static string s_StartingHow;

        // Client: since when the host's festival and this game's differ (-1: they agree)
        private float m_FestivalDifferSince = -1f;

        /// <summary>Client: festival calls of this game followed (the host's festival does them).</summary>
        public static int FestivalCallsFollowed { get; private set; }
        public static string LastFestivalCall { get; private set; }

        /// <summary>Festivals started and ended on this game; a client's started or ended for the host's.</summary>
        public static int FestivalsStarted { get; private set; }
        public static int FestivalsEnded { get; private set; }
        public static int FestivalsFollowed { get; private set; }
        public static int FestivalEndsFollowed { get; private set; }

        /// <summary>Festival day periods played here, and the last one.</summary>
        public static int FestivalPeriodChanges { get; private set; }
        public static string LastFestivalPeriodChange { get; private set; }

        public static string LastFestivalEvent { get; private set; } = "";

        /// <summary>Whether this game's festival is on (on its clock <paramref name="clock"/>).</summary>
        public static bool FestivalHere(DateTimeManager clock) => clock != null && s_FestivalClock == clock;

        /// <summary>What started this game's festival, while it is on.</summary>
        public static string FestivalHow => TryGetClock(out DateTimeManager clock) && FestivalHere(clock) ? s_FestivalHow : null;

        private static void FestivalEvent(string what)
        {
            LastFestivalEvent = what;
            s_Local?.Log("[Festival] " + what);
        }

        // ------------------------------------------------------------------ called by the patches

        /// <summary>Prefix on the game's festival calls: the clock calls inside are the festival's own.</summary>
        public static void EnterFestivalCall() => s_FestivalCall++;

        /// <summary>Finalizer of the same.</summary>
        public static void LeaveFestivalCall() => s_FestivalCall = Math.Max(0, s_FestivalCall - 1);

        /// <summary>Postfix on <c>DateTimeManager.ApplyFestivalChanges</c>: this game's festival is on.</summary>
        public static void AfterFestivalStarts(DateTimeManager clock, ShireDateTimeConstants.DayPeriod period, WeatherCondition weather)
        {
            if (clock == null)
            {
                return;
            }

            bool was = FestivalHere(clock);
            s_FestivalClock = clock;
            if (!was)
            {
                s_FestivalHow = s_StartingHow ?? "its quest";
                FestivalsStarted++;
            }

            string periodText = period == ShireDateTimeConstants.DayPeriod.None ? "already under way" : $"day period {period}";
            FestivalEvent($"{(was ? "The festival goes on" : "The festival starts")} on this game ({s_StartingHow ?? "its quest"}): {weather}, {periodText}, " +
                          $"at {Text(clock.CurrentDateTime)}{RoleText()}.");
        }

        /// <summary>Postfix on <c>DateTimeManager.RemoveFestivalTimeAndWeather</c>: this game's festival is over.</summary>
        public static void AfterFestivalEnds(DateTimeManager clock)
        {
            if (clock == null || !FestivalHere(clock))
            {
                return;
            }

            s_FestivalClock = null;
            FestivalsEnded++;
            FestivalEvent($"The festival ends on this game ({s_StartingHow ?? "its quest"}) at {Text(clock.CurrentDateTime)}{RoleText()}.");
        }

        private static string RoleText()
        {
            ClockRole role = LocalRole;
            return role == ClockRole.Host ? "; the host: everyone's" : role == ClockRole.Client ? "; a client: the host's festival is everyone's" : "";
        }

        /// <summary>A festival's own clock call on a client: not done here, the host's festival does it (A-10).</summary>
        private void FollowedFestivalCall(string what)
        {
            FestivalCallsFollowed++;
            LastFestivalCall = what;
            FestivalEvent($"Not {what} on this game: the host's festival does it, and its clock brings it here.");
        }

        // ------------------------------------------------------------------ a client follows the host's festival

        /// <summary>
        /// Client, every frame: when the host's festival and this game's have differed for <see cref="FestivalGraceSeconds"/>
        /// (this game's quest component usually does it as the host's does), start or end it here as the game does.
        /// </summary>
        private void FollowFestival(DateTimeManager clock)
        {
            if (m_HostState == null || !m_HostStateApplied)
            {
                return;
            }

            bool host = m_HostState.Festival;
            if (host == FestivalHere(clock))
            {
                m_FestivalDifferSince = -1f;
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (m_FestivalDifferSince < 0f)
            {
                m_FestivalDifferSince = now;
                return;
            }

            if (now - m_FestivalDifferSince < FestivalGraceSeconds)
            {
                return;
            }

            m_FestivalDifferSince = -1f;
            s_StartingHow = FollowedHow;
            try
            {
                if (host)
                {
                    // As the game starts a festival already under way (QuestStartFestival.Start): no day period of its own
                    FestivalEvent($"The host's festival is on and this game's quest has not started it ({FestivalGraceSeconds:0} s): starting it here.");
                    WeatherCondition weather = m_HostState.WeatherOverridden ? m_HostState.WeatherOverride : clock.CurrentWeatherCondition;
                    clock.ApplyFestivalChanges(ShireDateTimeConstants.DayPeriod.None, weather);
                    clock.StartFestivalMusic();
                    FestivalsFollowed++;
                }
                else
                {
                    // As the game ends one (QuestEndFestival); the night is the host's
                    FestivalEvent($"The host's festival is over and this game's quest has not ended it ({FestivalGraceSeconds:0} s): ending it here.");
                    clock.RemoveFestivalTimeAndWeather();
                    clock.StopFestivalMusic();
                    FestivalEndsFollowed++;
                }
            }
            catch (Exception e)
            {
                LogError("[Festival] Could not follow the host's festival: " + e);
            }
            finally
            {
                s_StartingHow = null;
            }
        }

        /// <summary>
        /// Not a client in a room (left, the room ended, the world no longer shared), every frame: a festival this game
        /// started for the host's is not its own story's, so it ends here as the game ends one (its music, sleep and time
        /// stop; the weather the date's own again). One its own quest started goes on with its own story.
        /// </summary>
        private void EndFollowedFestivalAlone(DateTimeManager clock)
        {
            if (!FestivalHere(clock) || s_FestivalHow != FollowedHow)
            {
                return;
            }

            m_FestivalDifferSince = -1f;
            s_StartingHow = FollowedHow;
            try
            {
                FestivalEvent("No longer in the host's room: the host's festival is not this game's own story's: ending it here.");
                clock.RemoveFestivalTimeAndWeather();
                clock.StopFestivalMusic();
                FestivalEndsFollowed++;
            }
            catch (Exception e)
            {
                LogError("[Festival] Could not end the host's festival here: " + e);
            }
            finally
            {
                s_StartingHow = null;
            }
        }

        // ------------------------------------------------------------------ a festival's day period

        /// <summary>
        /// Prefix on <c>QuestChangeFestivalDayPeriod.RunChangeSequence</c>: in a shared world this mod plays it (returns
        /// false); outside one, the game's own.
        /// </summary>
        public static bool BeforeFestivalPeriodChange(QuestChangeFestivalDayPeriod component)
        {
            if (component == null || !WorldActionService.InSharedWorld)
            {
                return true;
            }

            RunFestivalPeriodChange(component.m_FestivalDayPeriod, component.m_FadeDuration, component.m_Quest).Forget();
            return false;
        }

        /// <summary>
        /// A festival's day period as the game plays it (fade out, the time set, fade in, the step completed), shared: the
        /// host sets the time; a client waits in the dark until the host's time (its clock) is in that day period, at most
        /// <see cref="FestivalPeriodWaitSeconds"/>; only the host completes the step (<paramref name="quest"/>, none for the
        /// test aid), as the player who caused the step. Outside a shared world, the game's own sequence.
        /// </summary>
        public static async UniTaskVoid RunFestivalPeriodChange(ShireDateTimeConstants.DayPeriod period, float fade, QuestBehaviour quest)
        {
            bool following = QuestSync.Following;
            float started = Time.realtimeSinceStartup;
            string how = "";
            try
            {
                await ScreenFader.FadeOut(fade);
                if (!TryGetClock(out DateTimeManager clock))
                {
                    how = "no clock";
                    return;
                }

                string before = Text(clock.CurrentDateTime);
                if (!following)
                {
                    clock.SetFestivalDayPeriod(period);
                    how = $"set {before} -> {Text(clock.CurrentDateTime)}";
                }
                else
                {
                    float waitFrom = Time.realtimeSinceStartup;
                    await UniTask.WaitUntil(() => !TryGetClock(out DateTimeManager c) || c.CurrentDayPeriod == period ||
                                                  Time.realtimeSinceStartup - waitFrom > FestivalPeriodWaitSeconds);
                    float waited = Time.realtimeSinceStartup - waitFrom;
                    if (TryGetClock(out clock))
                    {
                        if (Singleton<UniStormHub>.TryGetInstance(out UniStormHub sky) && sky != null)
                        {
                            sky.UpdateTimeAndWeatherForFestival(); // as the game's own sequence ends
                        }

                        how = clock.CurrentDayPeriod == period
                            ? $"the host's: {before} -> {Text(clock.CurrentDateTime)}, waited {waited * 1000f:0} ms in the dark"
                            : $"the host's time had not reached {period} after {waited:0.0} s ({Text(clock.CurrentDateTime)}, {clock.CurrentDayPeriod}): fading in anyway";
                    }
                }
            }
            catch (Exception e)
            {
                how = "failed: " + e.Message;
                s_Local?.LogError("[Festival] The festival's day period failed: " + e);
            }
            finally
            {
                await ScreenFader.FadeIn(fade);
                FestivalPeriodChanges++;
                LastFestivalPeriodChange = $"{period}: {how} ({(Time.realtimeSinceStartup - started):0.0} s with the fades)";
                FestivalEvent($"The festival's day period {period} ({(following ? "a client" : "this game")}): {how}.");
                CompletePeriodStep(quest);
            }
        }

        private static void CompletePeriodStep(QuestBehaviour quest)
        {
            if (quest == null)
            {
                return;
            }

            if (QuestSync.Following)
            {
                // The host's own component completes it (a client's would only ask the host, and could beat the host's)
                FestivalEvent("The step is the host's to complete.");
                return;
            }

            try
            {
                IQuest step = quest.Quest;
                if (step != null && WorldActionService.InSharedWorld)
                {
                    // As the player who caused the step, as a story cutscene's completion is (A-01)
                    QuestSync.RunAs(QuestSync.ActorOf(step.ID), () => quest.CompleteQuest(0));
                }
                else
                {
                    quest.CompleteQuest(0);
                }
            }
            catch (Exception e)
            {
                s_Local?.LogError("[Festival] Could not complete the festival's day period step: " + e);
            }
        }
    }
}
