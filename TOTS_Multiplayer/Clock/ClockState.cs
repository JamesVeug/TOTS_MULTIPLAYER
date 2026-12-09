using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TotS.DateTime;
using TotS.DateTime.Weather;

namespace Multiplayer;

/// <summary>
/// The shared clock as the host has it (backlog G-10): the host's <see cref="DateTimeManager"/> date and time, how far
/// into the current game minute it is, its speed, whether the shared clock runs (and why not), and the weather and
/// season with their overrides. The host sends it in every <c>Clock</c> packet and in the join snapshot
/// (<c>RealtimeService.ClockService</c>); a client sets its own clock to it.
/// <code>
/// [layout version: byte = 2][version: int32][override count: int32]
/// [year: int64][month: int32][day: int32][hour 0-23: byte][minute: byte][seconds into the minute: float]
/// [real seconds per game hour: float][running: bool][why: string]
/// [weather: byte][weather overridden: bool][weather override: byte][season: byte][season overridden: bool]
/// [festival: bool]  (layout 2, A-10)
/// [everyone to bed: bool][players: byte][in bed: byte] × [actor: int32]  (layout 3, A-13)
/// </code>
/// </summary>
public sealed class ClockState
{
    public const byte LayoutVersion = 3;

    /// <summary>The host's packet counter: a client applies only a newer one than it has.</summary>
    public int Version;

    /// <summary>
    /// How many times the host's game has set its clock outright (<c>OverrideTimeWithoutSleepSequence</c>: the debug
    /// panel, a cutscene's time, the end of a night). When it changes, a client sets its clock the same way, so the same
    /// game events fire there.
    /// </summary>
    public int OverrideCount;

    public long Year;
    public int Month;
    public int Day;
    public int Hour;
    public int Minute;

    /// <summary>Real seconds the host's clock has run into the current game minute (<c>DateTimeManager.m_ElapsedSeconds</c>).</summary>
    public float SecondsIntoMinute;

    /// <summary>The host's speed: real seconds per game hour (<c>GameHourDurationInRealTimeSeconds</c>).</summary>
    public float SecondsPerGameHour;

    /// <summary>Whether the shared clock runs.</summary>
    public bool Running;

    /// <summary>Why it runs or why it is stopped, for logs and the status tool.</summary>
    public string Why = "";

    public WeatherCondition Weather;
    public bool WeatherOverridden;
    public WeatherCondition WeatherOverride;
    public ShireDateTimeConstants.Season Season;
    public bool SeasonOverridden;

    /// <summary>
    /// Whether the host's festival is on (A-10: from the game's <c>ApplyFestivalChanges</c> to its
    /// <c>RemoveFestivalTimeAndWeather</c>). A client whose own quest component has not started (or ended) it does so too.
    /// </summary>
    public bool Festival;

    /// <summary>
    /// The room's rule for ending the day (A-13, the host's <c>Photon</c> / <c>Everyone Goes To Bed</c>): true, the night
    /// starts when every player waits in bed (G-19); false, the host's bed ends the day for everyone (G-23).
    /// </summary>
    public bool EveryoneToBed;

    /// <summary>A-13: the players the host counts for "everyone in bed" (itself and every client in the world).</summary>
    public int Players;

    /// <summary>A-13: the actors waiting in bed for the others, the host's own included (empty under G-23's rule).</summary>
    public List<int> InBed = new List<int>();

    public ShireDateTime DateTime => new ShireDateTime(new ShireDate(Year, Month, Day), new ShireTime(Hour, Minute));

    /// <summary>The host's clock read now. <paramref name="running"/> and <paramref name="why"/> are the shared rule's answer.</summary>
    public static ClockState Read(DateTimeManager clock, bool running, string why, int overrideCount, bool festival)
    {
        ShireDateTime now = clock.CurrentDateTime;
        return new ClockState
        {
            OverrideCount = overrideCount,
            Year = now.Date.Year,
            Month = now.Date.Month,
            Day = now.Date.Day,
            Hour = now.Time.TimeSpan.Hours,
            Minute = now.Time.TimeSpan.Minutes,
            SecondsIntoMinute = clock.m_ElapsedSeconds,
            SecondsPerGameHour = clock.GameHourDurationInRealTimeSeconds,
            Running = running,
            Why = why ?? "",
            Weather = clock.CurrentWeatherCondition,
            WeatherOverridden = clock.IsWeatherConditionOverriden,
            WeatherOverride = clock.WeatherConditionOverride,
            Season = clock.CurrentSeason,
            SeasonOverridden = clock.IsSeasonOverriden,
            Festival = festival,
        };
    }

    /// <summary>
    /// A point in game time as minutes since the calendar's start, the part of the current minute included. Used to
    /// compare two clocks.
    /// </summary>
    public static double Minutes(ShireDateTime dateTime, float secondsIntoMinute, float secondsPerGameHour)
    {
        double secondsPerMinute = secondsPerGameHour > 0f ? secondsPerGameHour / 60.0 : 1.0;
        double fraction = Math.Max(0.0, Math.Min(1.0, secondsIntoMinute / secondsPerMinute));
        return dateTime.Date.GetTotalDays() * 1440.0 + dateTime.Time.TimeSpan.TotalMinutes + fraction;
    }

    public double Minutes() => Minutes(DateTime, SecondsIntoMinute, SecondsPerGameHour);

    /// <summary>Whether everything but the passing time is the same: a change of any of it is sent at once.</summary>
    public bool SameSettings(ClockState other)
    {
        return other != null &&
               OverrideCount == other.OverrideCount &&
               Year == other.Year && Month == other.Month && Day == other.Day &&
               Math.Abs(SecondsPerGameHour - other.SecondsPerGameHour) < 0.001f &&
               Running == other.Running &&
               Weather == other.Weather && WeatherOverridden == other.WeatherOverridden && WeatherOverride == other.WeatherOverride &&
               Season == other.Season && SeasonOverridden == other.SeasonOverridden &&
               Festival == other.Festival &&
               EveryoneToBed == other.EveryoneToBed && Players == other.Players && InBed.SequenceEqual(other.InBed);
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(LayoutVersion);
        writer.Write(Version);
        writer.Write(OverrideCount);
        writer.Write(Year);
        writer.Write(Month);
        writer.Write(Day);
        writer.Write((byte)Hour);
        writer.Write((byte)Minute);
        writer.Write(SecondsIntoMinute);
        writer.Write(SecondsPerGameHour);
        writer.Write(Running);
        writer.Write(Why ?? "");
        writer.Write((byte)Weather);
        writer.Write(WeatherOverridden);
        writer.Write((byte)WeatherOverride);
        writer.Write((byte)Season);
        writer.Write(SeasonOverridden);
        writer.Write(Festival);
        writer.Write(EveryoneToBed);
        writer.Write((byte)Math.Min(Players, 255));
        writer.Write((byte)Math.Min(InBed.Count, 255));
        foreach (int actor in InBed.Take(255))
        {
            writer.Write(actor);
        }
    }

    public static ClockState ReadFrom(BinaryReader reader)
    {
        byte layout = reader.ReadByte();
        if (layout != LayoutVersion)
        {
            throw new InvalidDataException($"clock layout {layout}, this version reads {LayoutVersion}");
        }

        ClockState state = new ClockState
        {
            Version = reader.ReadInt32(),
            OverrideCount = reader.ReadInt32(),
            Year = reader.ReadInt64(),
            Month = reader.ReadInt32(),
            Day = reader.ReadInt32(),
            Hour = reader.ReadByte(),
            Minute = reader.ReadByte(),
            SecondsIntoMinute = reader.ReadSingle(),
            SecondsPerGameHour = reader.ReadSingle(),
            Running = reader.ReadBoolean(),
            Why = reader.ReadString(),
            Weather = (WeatherCondition)reader.ReadByte(),
            WeatherOverridden = reader.ReadBoolean(),
            WeatherOverride = (WeatherCondition)reader.ReadByte(),
            Season = (ShireDateTimeConstants.Season)reader.ReadByte(),
            SeasonOverridden = reader.ReadBoolean(),
            Festival = reader.ReadBoolean(),
            EveryoneToBed = reader.ReadBoolean(),
            Players = reader.ReadByte(),
        };

        int inBed = reader.ReadByte();
        for (int i = 0; i < inBed; i++)
        {
            state.InBed.Add(reader.ReadInt32());
        }

        return state;
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream))
        {
            Write(writer);
        }

        return stream.ToArray();
    }

    public static ClockState Deserialize(byte[] data)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(data ?? Array.Empty<byte>()));
        return ReadFrom(reader);
    }

    /// <summary>The time as the game shows it, for logs.</summary>
    public string TimeText => $"{DateTime.Date.ToStringShort()} {Hour:00}:{Minute:00}";

    public override string ToString()
    {
        string weather = WeatherOverridden ? $"{Weather} (overridden)" : Weather.ToString();
        string season = SeasonOverridden ? $"{Season} (overridden)" : Season.ToString();
        return $"#{Version} {TimeText} +{SecondsIntoMinute:0.00}s, {(Running ? "running" : "stopped")} ({Why}), " +
               $"{SecondsPerGameHour:0.#} s a game hour, {weather}, {season}" + (Festival ? ", festival" : "") +
               (EveryoneToBed ? $", everyone to bed ({InBed.Count} of {Players} in bed)" : "");
    }
}
