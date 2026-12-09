using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TotS;
using TotS.Fishing;
using TotS.Items;

namespace Multiplayer;

/// <summary>
/// One player's fishing "times not caught" counters (backlog A-07): <c>FishingManager.FishTimesNotCaught</c>, per fish how
/// many catches of other fish went by since it was last caught, the weights the game adds to a rare fish's chance (its
/// bad-luck protection). The game saves them in its <c>FishingController</c> block, which in a shared world is the host's
/// world, so they are kept per player like G-14's inventories: a client sends its own with its inventory message, the host
/// keeps them in that player's record (<see cref="NetworkPlayerData.Fishing"/>, save block version 3), and a joiner's game
/// takes its record's (or the new-game zeros).
/// <code>[count: int32]([fish SerialisedID: string][fish name: string][times not caught: int32])...</code>
/// </summary>
public sealed class FishingCounters
{
    public readonly struct Entry
    {
        public readonly string Id;
        public readonly string Name;
        public readonly int Count;

        public Entry(string id, string name, int count)
        {
            Id = id;
            Name = name;
            Count = count;
        }
    }

    public readonly List<Entry> Entries = new List<Entry>();

    public int Total => Entries.Sum(e => e.Count);

    public int NonZero => Entries.Count(e => e.Count != 0);

    /// <summary>This game's own, or null without a world.</summary>
    public static FishingCounters FromGame()
    {
        if (!Singleton<FishingManager>.TryGetInstance(out FishingManager manager) || manager == null || manager.m_LocationsDatabase == null)
        {
            return null;
        }

        FishingCounters counters = new FishingCounters();
        foreach (Tuple<SerialisedID, string, int> each in manager.FishTimesNotCaught)
        {
            if (each?.Item1 != null)
            {
                counters.Entries.Add(new Entry(each.Item1.ToString(), each.Item2 ?? "", each.Item3));
            }
        }

        return counters;
    }

    /// <summary>Puts these into this game's <c>FishingManager</c> (a joiner's own, from its record).</summary>
    public void ApplyToGame()
    {
        if (!Singleton<FishingManager>.TryGetInstance(out FishingManager manager) || manager == null)
        {
            return;
        }

        manager.FishTimesNotCaught = Entries.Select(e => new Tuple<SerialisedID, string, int>(SerialisedID.Create(e.Id), e.Name, e.Count)).ToList();
    }

    /// <summary>The game's new-game state: every counter 0 (the list is rebuilt from the game's database when next read).</summary>
    public static void ResetGame()
    {
        if (Singleton<FishingManager>.TryGetInstance(out FishingManager manager) && manager != null)
        {
            manager.m_FishTimesNotCaughtBacker = null;
        }
    }

    /// <summary>Changes when any counter does (for the inventory message's change test).</summary>
    public ulong Signature()
    {
        ulong hash = 14695981039346656037;
        foreach (Entry entry in Entries)
        {
            foreach (char c in entry.Id ?? "")
            {
                hash = (hash ^ c) * 1099511628211;
            }

            hash = (hash ^ (uint)entry.Count) * 1099511628211;
        }

        return hash;
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(Entries.Count);
        foreach (Entry entry in Entries)
        {
            writer.Write(entry.Id ?? "");
            writer.Write(entry.Name ?? "");
            writer.Write(entry.Count);
        }
    }

    public static FishingCounters Read(BinaryReader reader)
    {
        FishingCounters counters = new FishingCounters();
        int count = reader.ReadInt32();
        if (count < 0 || count > 10000)
        {
            throw new InvalidDataException($"{count} fishing counters");
        }

        for (int i = 0; i < count; i++)
        {
            counters.Entries.Add(new Entry(reader.ReadString(), reader.ReadString(), reader.ReadInt32()));
        }

        return counters;
    }

    public override string ToString() => $"{Entries.Count} fish, {NonZero} not caught lately (total {Total})";
}
