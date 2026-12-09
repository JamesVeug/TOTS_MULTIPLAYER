using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RealtimeService;
using TotS;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Village points, the fellowship meter ("Become a Local", backlog A-03): the household's, one meter for everyone, since they
/// gate the acts of the one shared story. Every change goes through the game's <c>RelationshipManager.AddVillagePoints</c>
/// (a reward's points, Articy's <c>SetVillagePoints</c>, which adds, the debug panel) or <c>SetVillagePoints</c> (the debug
/// panel). In a shared world the game that earns them adds them with the game's own call (its toast) and tells everyone
/// (<see cref="WorldActionKind.VillagePoints"/>, a global action told, not asked: points are only added, there is nothing to
/// be first to); the host adds a client's and announces its total, and every game takes the host's total, quietly (the
/// game's change event raised, the Lorebook's points log noting who).
/// <code>[format: byte = 1][op: byte, 1 add, 2 set][points: int32][activity: string][total: int32]</code>
/// </summary>
public static class VillageSync
{
    private const byte Format = 1;

    public enum Op : byte
    {
        Add = 1,
        Set = 2,
    }

    public sealed class Change
    {
        public Op Op = Op.Add;
        public int Points;
        public string Activity = "";

        /// <summary>The points after the change: on the earning game's request its own, on the host's result the host's.</summary>
        public int Total;

        public byte[] Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Format);
                writer.Write((byte)Op);
                writer.Write(Points);
                writer.Write(Activity ?? "");
                writer.Write(Total);
            }

            return stream.ToArray();
        }

        public static Change Deserialize(byte[] data)
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(data));
            byte format = reader.ReadByte();
            if (format != Format)
            {
                throw new InvalidDataException($"village points format {format}, this version reads {Format}");
            }

            return new Change { Op = (Op)reader.ReadByte(), Points = reader.ReadInt32(), Activity = reader.ReadString(), Total = reader.ReadInt32() };
        }

        public override string ToString() =>
            (Op == Op.Set ? $"set to {Points}" : $"+{Points}") + (string.IsNullOrEmpty(Activity) ? "" : $" ({Activity})") + $", total {Total}";
    }

    /// <summary>What the prefix saw before the game's call (null: not shared).</summary>
    public sealed class Before
    {
        public Op Op;
        public int Points;
        public string Activity;
    }

    private static int s_Depth;
    private static ulong s_NextTarget;

    // ---- counts for the status
    public static int EarnedHere { get; private set; }
    public static int Told { get; private set; }
    public static int TakenFromOthers { get; private set; }
    public static int Corrected { get; private set; }

    private static readonly List<string> s_Log = new List<string>();

    public static IReadOnlyList<string> Log => s_Log;

    public static int PointsHere => PlayerRelationships.Relationships?.m_VillagePoints ?? -1;

    /// <summary>The prefix of the game's <c>AddVillagePoints</c> / <c>SetVillagePoints</c>.</summary>
    public static Before OnChange(Op op, int points, string activity)
    {
        s_Depth++;
        if (s_Depth > 1 || PlayerRelationships.Applying || !WorldActionService.InSharedWorld)
        {
            return null;
        }

        return new Before { Op = op, Points = points, Activity = activity ?? "" };
    }

    /// <summary>The finalizer of the game's call: tells everyone (the host announces its total, a client tells the host).</summary>
    public static void AfterChange(Before before)
    {
        s_Depth = Math.Max(0, s_Depth - 1);
        if (before == null || !WorldActionService.InSharedWorld || (before.Op == Op.Add && before.Points == 0))
        {
            return;
        }

        RelationshipManager manager = PlayerRelationships.Relationships;
        if (manager == null)
        {
            return;
        }

        Change change = new Change { Op = before.Op, Points = before.Points, Activity = before.Activity, Total = manager.m_VillagePoints };
        EarnedHere++;
        byte[] data = change.Serialize();
        if (WorldActionService.LocalIsHost)
        {
            VillagePointsHandler.AnnouncedHere++;
            WorldActionService.Announce(WorldActionKind.VillagePoints, "", "village", ++s_NextTarget, data);
            Note($"Village points here: {change}; told everyone.");
        }
        else if (WorldActionService.Request(WorldActionKind.VillagePoints, "", "village", ++s_NextTarget, data, change))
        {
            Told++;
            Note($"Village points here: {change}; told the host.");
        }
        else
        {
            Note($"Village points here: {change}; could not tell the host.");
        }
    }

    /// <summary>The host adds (or sets) a client's points: quietly, with the client's activity in the log. Returns the host's total.</summary>
    public static int AddAtHost(Change change, string who)
    {
        RelationshipManager manager = PlayerRelationships.Relationships ?? throw new InvalidOperationException("no RelationshipManager");
        int total = change.Op == Op.Set ? change.Points : manager.m_VillagePoints + change.Points;
        SetQuietly(manager, total, change, who, log: true);
        return total;
    }

    /// <summary>Every game but the host takes the host's total; <paramref name="own"/>: this game earned them (logged already).</summary>
    public static string TakeTotal(Change change, string who, bool own)
    {
        RelationshipManager manager = PlayerRelationships.Relationships;
        if (manager == null)
        {
            return $"{who}'s village points {change}: no world here.";
        }

        int here = manager.m_VillagePoints;
        if (here == change.Total)
        {
            return $"{who}'s village points {change}: {here} here already.";
        }

        SetQuietly(manager, change.Total, change, who, log: !own);
        if (own)
        {
            Corrected++;
        }
        else
        {
            TakenFromOthers++;
        }

        return $"{who}'s village points {change}: {here} → {change.Total} here.";
    }

    private static FieldInfo s_ChangedEvent;

    private static void SetQuietly(RelationshipManager manager, int total, Change change, string who, bool log)
    {
        manager.m_VillagePoints = total;
        if (log)
        {
            manager.m_AwardedPointsLog ??= new List<RelationshipManager.VillagePointsLogData>();
            manager.m_AwardedPointsLog.Add(new RelationshipManager.VillagePointsLogData(change.Op == Op.Set ? total : change.Points,
                string.IsNullOrEmpty(change.Activity) ? who : $"{who}: {change.Activity}"));
        }

        // The game's change event (the points widget, quests waiting for points), as its own calls raise it
        s_ChangedEvent ??= AccessTools.Field(typeof(RelationshipManager), "VillagePointsChanged");
        try
        {
            (s_ChangedEvent?.GetValue(manager) as RelationshipManager.VillagePointsChangedHandler)?.Invoke(total);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[VillagePoints] A listener of the game's VillagePointsChanged threw: " + e);
        }
    }

    internal static void Note(string line)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        if (s_Log.Count > 30)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[VillagePoints] " + line);
    }
}

/// <summary>The village points world action (A-03): the host adds a client's and announces its total; every game takes it.</summary>
public sealed class VillagePointsHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.VillagePoints;

    public static int AnnouncedHere { get; internal set; }
    public static int AddedForOthers { get; private set; }
    public static int Answered { get; private set; }
    public static int RefusedHere { get; private set; }

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = null;
        return null; // never refused: the earning game has added them
    }

    public byte[] Apply(WorldAction request)
    {
        VillageSync.Change change = VillageSync.Change.Deserialize(request.Data);
        int before = VillageSync.PointsHere;
        change.Total = VillageSync.AddAtHost(change, request.RequesterName);
        AddedForOthers++;
        VillageSync.Note($"{request.RequesterName}'s village points {change}: {before} → {change.Total} here; told everyone.");
        return change.Serialize();
    }

    public void ApplyResult(WorldAction result)
    {
        int local = WorldActionService.LocalActorNumber;
        if (result.DoneByActor == local)
        {
            return; // the host: added them already (its own, or the client's in Apply)
        }

        VillageSync.Change change = VillageSync.Change.Deserialize(result.Data);
        bool own = result.RequesterActor == local;
        VillageSync.Note(VillageSync.TakeTotal(change, result.IsAuthorityOwn ? result.DoneByName : result.RequesterName, own));
    }

    public void Grant(WorldAction result, object requestContext)
    {
        Answered++;
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        RefusedHere++;
        VillageSync.Note($"The host did not take this game's village points {(requestContext as VillageSync.Change)?.ToString() ?? "?"}: {refusal.ReasonCode} ({refusal.Reason}). " +
                         "They hold here only until this game next takes the host's total.");
    }
}
