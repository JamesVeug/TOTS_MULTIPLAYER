using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.DateTime;
using TotS.DateTime.Weather;
using TotS.Quests;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>Festivals (A-10): multiplayer_festival and multiplayer_test_festival.</summary>
internal static partial class ControlTools
{
    private sealed class TestFestival
    {
        public string Op;
        public long FiresAtMs;
        public long FiredAtMs;
        public string Outcome = "scheduled";
    }

    private static readonly List<TestFestival> s_TestFestivals = new List<TestFestival>();

    private static void RegisterFestivals(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "festival",
            "Festivals (A-10): the host's festival is everyone's. This game's festival (on or not, what started it, its music, sleep " +
            "allowed, the weather and its override, the day period, the time stop), the host's festival as this game last heard it (a " +
            "client), the counts (festival calls a client followed, festivals started and ended here, a client's started or ended for " +
            "the host's, day periods played), the last events, the festival quest components in the loaded scenes (QuestStartFestival, " +
            "QuestChangeFestivalDayPeriod, QuestEndFestival: scene, quest, state, settings) and every quest whose technical name " +
            "contains 'filter' (default FBF, the Bywater festival's tale), idle ones included. Read only.",
            (Func<string, string>)FestivalTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"filter\": {\"type\": \"string\", \"description\": \"Quests whose technical name contains this (default FBF; empty: none).\"}}}",
            readOnly: true);

        Add(addTool, "test_festival",
            "TEST AID (A-10): what a festival's quest component does, on this game, now or at a set moment (at: Unix ms, or delay: " +
            "seconds). start: QuestStartFestival's (ApplyFestivalChanges(period, weather) and the festival music; period None = a " +
            "festival already under way). period: QuestChangeFestivalDayPeriod's day period (fade out, the time set (host) or waited " +
            "for (client), fade in; no quest completed). end: QuestEndFestival's (RemoveFestivalTimeAndWeather, the music stopped, " +
            "the festival's end night). Run it on every game at one moment to act as a component that runs everywhere, or on the " +
            "host alone as one whose scene a client has not loaded. Answers at once; multiplayer_festival shows what happened.",
            (Func<string, string>)TestFestivalTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"op\": {\"type\": \"string\", \"enum\": [\"start\", \"period\", \"end\"]}, " +
            "\"period\": {\"type\": \"string\", \"description\": \"A day period (Dawn, Morning, Afternoon, Evening, Night...; default None for start, Evening for period).\"}, " +
            "\"weather\": {\"type\": \"string\", \"description\": \"For start: Dry, Rainy or Snowy (default Dry).\"}, " +
            "\"fade\": {\"type\": \"number\", \"description\": \"For period: fade seconds (default 1, the component's default).\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"Unix time in ms to do it at.\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when no at).\"}}, \"required\": [\"op\"]}");
    }

    /// <summary>This game's festival, for multiplayer_status's clock section and multiplayer_festival.</summary>
    private static object FestivalState()
    {
        DateTimeManager clock = Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager c) ? c : null;
        ClockService service = ClockService.Local;
        return new
        {
            on = clock != null && ClockService.FestivalHere(clock),
            startedBy = ClockService.FestivalHow,
            music = clock != null && clock.festivalMusic != null,
            sleepAllowed = clock?.EnablePlayerSleep,
            weather = clock?.CurrentWeatherCondition.ToString(),
            weatherOverridden = clock?.IsWeatherConditionOverriden,
            dayPeriod = clock?.CurrentDayPeriod.ToString(),
            time = clock == null ? null : ClockService.Text(clock.CurrentDateTime),
            ownStop = clock?.TimeRunningOverrideActive,
            hostFestival = service != null && service.Role == ClockService.ClockRole.Client ? service.HostState?.Festival : null,
            callsFollowed = ClockService.FestivalCallsFollowed,
            lastCallFollowed = ClockService.LastFestivalCall,
            started = ClockService.FestivalsStarted,
            ended = ClockService.FestivalsEnded,
            startedForHost = ClockService.FestivalsFollowed,
            endedForHost = ClockService.FestivalEndsFollowed,
            periodChanges = ClockService.FestivalPeriodChanges,
            lastPeriodChange = ClockService.LastFestivalPeriodChange,
            lastEvent = ClockService.LastFestivalEvent,
        };
    }

    private static string FestivalTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string filter = args["filter"] != null ? Str(args, "filter") ?? "" : "FBF";

        object Component(QuestCustomBehaviourBase component, object settings) => new
        {
            type = component.GetType().Name,
            scene = component.gameObject.scene.name,
            name = component.gameObject.name,
            enabled = component.isActiveAndEnabled,
            quest = component.m_Quest?.ArticyObject?.TechnicalName,
            state = component.m_Quest?.Quest?.State.ToString(),
            settings,
        };

        List<object> components = new List<object>();
        components.AddRange(Object.FindObjectsOfType<QuestStartFestival>(true).Where(f => f != null)
            .Select(f => Component(f, new { period = f.m_FestivalDayPeriod.ToString(), weather = f.m_FestivalWeatherCondition.ToString(), onCompletion = f.m_StartFestivalOnQuestCompletion, end = f.m_EndFestival?.m_Quest?.ArticyObject?.TechnicalName })));
        components.AddRange(Object.FindObjectsOfType<QuestChangeFestivalDayPeriod>(true).Where(f => f != null)
            .Select(f => Component(f, new { period = f.m_FestivalDayPeriod.ToString(), onCompletion = f.m_ChangeDayPeriodOnQuestCompletion, fade = f.m_FadeDuration })));
        components.AddRange(Object.FindObjectsOfType<QuestEndFestival>(true).Where(f => f != null)
            .Select(f => Component(f, new { option = f.m_EndFestivalOptions.ToString() })));

        List<object> quests = null;
        if (filter.Length > 0 && Singleton<QuestManager>.TryGetInstance(out QuestManager manager) && manager != null)
        {
            quests = manager.m_Quests.Values.Where(q => q != null && (q.ArticyObject?.TechnicalName ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(q => q.ArticyObject?.TechnicalName, StringComparer.Ordinal)
                .Select(q => (object)new { id = q.ID.ToString("X"), technicalName = q.ArticyObject?.TechnicalName, name = q.Name, state = q.State.ToString() })
                .Take(200).ToList();
        }

        return Json(new
        {
            festival = FestivalState(),
            components,
            quests,
            tests = s_TestFestivals.Select(t => new { op = t.Op, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, outcome = t.Outcome }).ToList(),
        });
    }

    private static string TestFestivalTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string op = (Str(args, "op") ?? "").ToLowerInvariant();
        if (op != "start" && op != "period" && op != "end")
        {
            throw new ArgumentException("op is start, period or end");
        }

        if (!Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager clock) || clock == null)
        {
            throw new InvalidOperationException("no world loaded");
        }

        ShireDateTimeConstants.DayPeriod period = op == "period" ? ShireDateTimeConstants.DayPeriod.Evening : ShireDateTimeConstants.DayPeriod.None;
        if (Str(args, "period") is string periodText && !Enum.TryParse(periodText, true, out period))
        {
            throw new ArgumentException("period: one of " + string.Join(", ", Enum.GetNames(typeof(ShireDateTimeConstants.DayPeriod))));
        }

        WeatherCondition weather = WeatherCondition.Dry;
        if (Str(args, "weather") is string weatherText && !Enum.TryParse(weatherText, true, out weather))
        {
            throw new ArgumentException("weather: Dry, Rainy or Snowy");
        }

        float fade = args["fade"] != null ? (float)args["fade"] : 1f;
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestFestival test = new TestFestival { Op = $"{op} {period}" + (op == "start" ? $" {weather}" : ""), FiresAtMs = firesAt };
        s_TestFestivals.Add(test);
        if (s_TestFestivals.Count > 10)
        {
            s_TestFestivals.RemoveAt(0);
        }

        RunTestFestival(test, op, period, weather, fade).Forget();
        return Json(new { scheduled = test.Op, firesAtMs = firesAt, inMs = firesAt - nowMs });
    }

    private static async UniTaskVoid RunTestFestival(TestFestival test, string op, ShireDateTimeConstants.DayPeriod period, WeatherCondition weather, float fade)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= test.FiresAtMs);
        test.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            if (!Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager clock) || clock == null)
            {
                test.Outcome = "no world loaded";
                return;
            }

            switch (op)
            {
                case "start":
                    // QuestStartFestival.ApplyFestivalChanges
                    clock.ApplyFestivalChanges(period, weather);
                    clock.StartFestivalMusic();
                    test.Outcome = $"started at {ClockService.Text(clock.CurrentDateTime)}, {clock.CurrentWeatherCondition}";
                    break;
                case "period":
                    // QuestChangeFestivalDayPeriod.RunChangeSequence, with no step to complete
                    if (clock.TimeIsRunning)
                    {
                        test.Outcome = "the clock runs: the component plays its day period only while it is stopped (a festival)";
                        return;
                    }

                    if (WorldActionService.InSharedWorld)
                    {
                        ClockService.RunFestivalPeriodChange(period, fade, null).Forget();
                        test.Outcome = "playing (shared): see lastPeriodChange";
                    }
                    else
                    {
                        await TotS.UI.ScreenFader.FadeOut(fade);
                        clock.SetFestivalDayPeriod(period);
                        await TotS.UI.ScreenFader.FadeIn(fade);
                        test.Outcome = $"played (the game's own): {ClockService.Text(clock.CurrentDateTime)}";
                    }

                    break;
                case "end":
                    // QuestEndFestival (EndFestivalOnActivation)
                    clock.RemoveFestivalTimeAndWeather();
                    clock.StopFestivalMusic();
                    clock.DoDayTransition(DayTransitionGameState.sFestivalEndTriggerIdentifier, 1);
                    test.Outcome = $"ended at {ClockService.Text(clock.CurrentDateTime)}; night controller: {clock.m_ActiveDayTransitionController != null}";
                    break;
            }
        }
        catch (Exception e)
        {
            test.Outcome = "failed: " + e.Message;
        }
    }
}
