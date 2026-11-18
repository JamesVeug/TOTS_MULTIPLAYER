using System.Collections.Generic;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// What the game's "is the player here" triggers did with hobbits, for checking in game that a remote hobbit does not
/// set off what only the local player should (G-06, G-07): bark triggers, quest placeholder signs, the hobbit's own
/// proximity trigger for barkers, camera volumes, and barks starting on a barker. The patches that keep remote hobbits
/// out of them report here; the control tool <c>test_triggers</c> reads it. Kept in memory only, and cheap: these
/// triggers fire a few times a minute.
/// </summary>
internal static class TriggerAudit
{
    public sealed class Counts
    {
        /// <summary>Times a remote hobbit set this trigger off and was kept out (enters and exits).</summary>
        public int RemoteSkipped;

        /// <summary>Times the local hobbit set it off and counted (enters and exits).</summary>
        public int LocalCounted;
    }

    public readonly struct Event
    {
        public readonly float Time;
        public readonly string Kind;
        public readonly string Trigger;
        public readonly string Action;
        public readonly string By;
        public readonly string State;

        public Event(float time, string kind, string trigger, string action, string by, string state)
        {
            Time = time;
            Kind = kind;
            Trigger = trigger;
            Action = action;
            By = by;
            State = state;
        }
    }

    private const int MaxEvents = 200;

    private static readonly Dictionary<int, Counts> s_Counts = new();
    private static readonly Queue<Event> s_Events = new();

    /// <summary>Events recorded since the game started (the list keeps the last <see cref="MaxEvents"/>).</summary>
    public static int EventsRecorded { get; private set; }

    /// <summary>Calls of <c>PlayerCamera.SetTargetSettings</c>: anything that changed this game's camera view.</summary>
    public static int CameraSettingsChanges { get; private set; }

    public static float LastCameraSettingsChangeAt { get; private set; } = -1f;

    public static IEnumerable<Event> Events => s_Events;

    public static Counts Get(Object trigger)
    {
        return trigger != null && s_Counts.TryGetValue(trigger.GetInstanceID(), out Counts counts) ? counts : null;
    }

    /// <summary>Records one hobbit setting a trigger off. <paramref name="remote"/>: it was a remote hobbit, kept out.</summary>
    public static void Record(Object trigger, string kind, string action, Collider other, bool remote, string state = null)
    {
        if (trigger == null)
        {
            return;
        }

        int id = trigger.GetInstanceID();
        if (!s_Counts.TryGetValue(id, out Counts counts))
        {
            counts = new Counts();
            s_Counts[id] = counts;
        }

        if (remote)
        {
            counts.RemoteSkipped++;
        }
        else
        {
            counts.LocalCounted++;
        }

        Add(kind, trigger.name, (remote ? "skipped " : "counted ") + action, Owner(other), state);
    }

    /// <summary>Records something that is not a hobbit entering a trigger (a bark starting, the camera changing).</summary>
    public static void Add(string kind, string trigger, string action, string by, string state = null)
    {
        EventsRecorded++;
        s_Events.Enqueue(new Event(UnityEngine.Time.realtimeSinceStartup, kind, trigger, action, by, state));
        while (s_Events.Count > MaxEvents)
        {
            s_Events.Dequeue();
        }
    }

    public static void CameraSettingsChanged()
    {
        CameraSettingsChanges++;
        LastCameraSettingsChangeAt = UnityEngine.Time.realtimeSinceStartup;
    }

    /// <summary>Whose a component is: <c>local</c> (this game's hobbit), <c>remote:&lt;hobbit&gt;</c>, an NPC's name, or its object's name.</summary>
    public static string Owner(Component component)
    {
        if (component == null)
        {
            return null;
        }

        RemotePlayer remote = component.GetComponentInParent<RemotePlayer>();
        if (remote != null)
        {
            return "remote:" + remote.name;
        }

        if (component.GetComponentInParent<TotS.Player>() != null)
        {
            return "local";
        }

        TotS.Character.NPCCharacter.NPCHub npc = component.GetComponentInParent<TotS.Character.NPCCharacter.NPCHub>();
        return npc != null ? "npc:" + npc.name : component.gameObject.name;
    }
}
