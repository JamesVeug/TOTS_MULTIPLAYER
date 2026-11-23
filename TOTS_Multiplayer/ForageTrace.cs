using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.DateTime;
using TotS.Foraging;
using TotS.Items;
using TotS.Streaming;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Multiplayer;

/// <summary>
/// BUG-70: what this game's forage spawners did, newest last (<c>multiplayer_forage {events: true}</c>; also the log with
/// <c>Debug</c> / <c>Trace Logging</c> on): every switch of a spawner on or off (the game's conditional actions, the button
/// hunt) with what called it and a replica's decisions (<see cref="ForageSwitches"/>); with <see cref="Detailed"/> also every
/// refresh decision (<c>TryRefresh</c>, at a scene's load or a date change), every state change, hide (<c>RemoveAll</c>) and
/// refresh, every read and disable and every refresh taken from the authority; each with the game's day and season, the
/// spawner's area, whether this game decides it, its items and its location's state.
/// </summary>
public static class ForageTrace
{
    private const int Max = 6000;
    private static readonly Queue<string> s_Events = new Queue<string>();

    public static int Total { get; private set; }

    private static bool s_Detailed;

    /// <summary>
    /// Also the high-volume events (every load's reads and refresh decisions, state changes with their callers, refreshes
    /// taken, skips): with <c>Debug</c> / <c>Trace Logging</c> on, or while <c>multiplayer_forage {trace: true}</c> asked.
    /// Spawner switches and a replica's decisions are always recorded.
    /// </summary>
    public static bool Detailed
    {
        get => s_Detailed || Configs.Debug_TraceLogging;
        set => s_Detailed = value;
    }

    /// <summary>A high-volume event: made and recorded only when <see cref="Detailed"/>.</summary>
    public static void Detail(ItemSpawnerLocation location, Func<string> what)
    {
        if (Detailed)
        {
            Note(location, what());
        }
    }

    /// <summary>A high-volume event: made and recorded only when <see cref="Detailed"/>.</summary>
    public static void Detail(ItemSpawner spawner, Func<string> what)
    {
        if (Detailed)
        {
            Note(spawner, what());
        }
    }

    public static void Note(ItemSpawnerLocation location, string what)
    {
        ItemSpawner spawner = location != null ? location.GetComponentInChildren<ItemSpawner>(true) : null;
        Add(location != null ? location.gameObject : null, location != null ? location.StreamedItem : null, spawner, location, what);
    }

    public static void Note(ItemSpawner spawner, string what)
    {
        Add(spawner != null ? spawner.gameObject : null, spawner != null ? spawner.StreamedItem : null, spawner, spawner != null ? spawner.m_Location : null, what);
    }

    private static void Add(GameObject at, StreamedItem streamed, ItemSpawner spawner, ItemSpawnerLocation location, string what)
    {
        try
        {
            string area = "?";
            string decides = "offline";
            string key = null;
            string name = null;
            bool found = at != null && (WorldActionService.TryGetArea(at, out key, out name) ||
                                        (location != null && ForageSwitches.TryGetArea(location, out key)));
            if (found)
            {
                area = name ?? System.IO.Path.GetFileNameWithoutExtension(key) + " (before its read)";
                if (WorldActionService.InSharedWorld)
                {
                    decides = WorldActionService.IsAuthorityFor(key) ? "authority" : "replica";
                }
            }

            int staticId = streamed is StaticStreamedItem item ? item.StaticID : -1;
            string type = location?.DatabaseEntry?.CollectedItemType != null ? location.DatabaseEntry.CollectedItemType.name : at != null ? at.name : "?";
            string state = location != null ? $" <loc {location.GetInstanceID()} {location.m_CurrentState}{(location.m_SpawnedItemsEnabled ? "" : " off")}>" : "";
            string line = $"{DateTime.UtcNow:HH:mm:ss.fff} {Clock()} {area}#{staticId} {type} [{decides}] {what}{Counts(spawner)}{state}";
            Total++;
            s_Events.Enqueue(line);
            while (s_Events.Count > Max)
            {
                s_Events.Dequeue();
            }

            if (Configs.Debug_TraceLogging)
            {
                Debug.Log("[ForageTrace] " + line);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[ForageTrace] {e.Message}");
        }
    }

    /// <summary>The newest events (at most max), those naming filter when given (area, type or static ID, any case).</summary>
    public static List<string> Recent(string filter, int max)
    {
        IEnumerable<string> lines = s_Events;
        if (!string.IsNullOrEmpty(filter))
        {
            lines = lines.Where(l => l.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        List<string> list = lines.ToList();
        return list.Skip(Math.Max(0, list.Count - max)).ToList();
    }

    /// <summary>The game's day (total days) and season.</summary>
    public static string Clock()
    {
        if (!Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager clock) || clock == null)
        {
            return "day ?";
        }

        return $"day {clock.CurrentDateTime.Date.GetTotalDays()} {clock.m_CurrentSeason}";
    }

    private static string Counts(ItemSpawner spawner)
    {
        if (spawner?.m_CurrentItems == null)
        {
            return "";
        }

        int shown = spawner.m_CurrentItems.Count(i => i != null && i.CurrentContext != CommonContexts.Null);
        string ids = string.Join(",", spawner.m_CurrentItems.Where(i => i != null).Take(4).Select(i => (ulong)i.ID));
        return $" (items {spawner.m_CurrentItems.Count} [{ids}], shown {shown}, initial {spawner.m_RefreshInitialHarvestableCount})";
    }

    /// <summary>
    /// The game's conditional actions that switch this spawner on and off (<c>EnableForageableSpawnerAction</c>): whether
    /// their conditions are met here and each condition with its fields. Null for a spawner no such action drives.
    /// </summary>
    public static string Conditions(ItemSpawnerLocation location)
    {
        if (location == null)
        {
            return null;
        }

        List<string> parts = new List<string>();
        foreach (TotS.ConditionalActions.ConditionalActions actions in location.GetComponentsInParent<TotS.ConditionalActions.ConditionalActions>(true)
                     .Concat(location.GetComponentsInChildren<TotS.ConditionalActions.ConditionalActions>(true)).Distinct())
        {
            bool drives = actions.Actions?.Actions != null &&
                          actions.Actions.Actions.OfType<EnableForageableSpawnerAction>().Any(a => a.m_ItemSpawner == location);
            if (!drives)
            {
                continue;
            }

            TotS.ConditionalActions.ConditionsWrapper wrapper = actions.Conditions;
            string conditions = wrapper?.Conditions == null ? "not initialised"
                : string.Join("; ", wrapper.Conditions.Select(Describe));
            parts.Add($"{actions.name}: {(actions.Actions.IsActive ? "active" : "idle")}, met {wrapper?.m_PreviousIsMetValue}, " +
                      $"{wrapper?.m_ConditionalType}, state {actions.State}: {conditions}");
        }

        return parts.Count > 0 ? string.Join(" | ", parts) : null;
    }

    private static string Describe(object condition)
    {
        if (condition == null)
        {
            return "null";
        }

        StringBuilder text = new StringBuilder(condition.GetType().Name);
        text.Append('(');
        bool first = true;
        foreach (System.Reflection.FieldInfo field in condition.GetType().GetFields(System.Reflection.BindingFlags.Instance |
                     System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
        {
            object value;
            try
            {
                value = field.GetValue(condition);
            }
            catch
            {
                continue;
            }

            string shown = value switch
            {
                null => "null",
                UnityEngine.Object unity => unity != null ? unity.name : "destroyed",
                string str => str,
                System.Collections.IEnumerable list => $"[{string.Join(",", list.Cast<object>().Take(4).Select(o => o is UnityEngine.Object u && u != null ? u.name : o?.ToString()))}]",
                _ => value.ToString(),
            };
            if (shown.Length > 60)
            {
                shown = shown.Substring(0, 60) + "…";
            }

            text.Append(first ? "" : ", ").Append(field.Name).Append('=').Append(shown);
            first = false;
        }

        return text.Append(')').ToString();
    }

    /// <summary>What called the game's method (its nearest game frames, outermost last).</summary>
    public static string Caller()
    {
        StringBuilder text = new StringBuilder();
        StackFrame[] frames = new StackTrace(2, false).GetFrames() ?? Array.Empty<StackFrame>();
        int taken = 0;
        foreach (StackFrame frame in frames)
        {
            Type type = frame.GetMethod()?.DeclaringType;
            if (type == null || type.Namespace == null || !type.Namespace.StartsWith("TotS", StringComparison.Ordinal) ||
                type == typeof(ItemSpawnerLocation) || type == typeof(ItemSpawner))
            {
                continue;
            }

            if (text.Length > 0)
            {
                text.Append(" < ");
            }

            text.Append(type.Name).Append('.').Append(frame.GetMethod().Name);
            if (++taken == 4)
            {
                break;
            }
        }

        return text.Length > 0 ? text.ToString() : "?";
    }
}
