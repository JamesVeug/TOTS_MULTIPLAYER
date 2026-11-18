using System.Collections.Generic;
using System.Linq;
using RealtimeService.Scripts;
using TotS.Items;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Item IDs per player (backlog G-09). The game numbers every item it makes from one counter,
/// <c>ItemManager.m_NextItemId</c>, which a save does not store: reading a save sets it to the highest item ID in the
/// save plus one. After a join every game would go on from the same number, so the first item each made would get
/// the same ID.
/// <para>
/// So each game makes its IDs in a range of its own: <c>ID = slot × 2^32 + number</c>. The host is slot 0, which
/// is also where every ID of a game played without this mod lies; a game playing offline uses slot 0 too. The host
/// gives every other player a slot when it takes their join snapshot (<see cref="RealtimeService.ItemIdService"/>),
/// one per user ID for as long as it hosts the room, never two players the same. The joiner sets it before its world
/// loads, and from the save's items picks the counter up above the highest ID already in its range
/// (<see cref="Rebase"/>), so no ID in the host's world is made twice, whoever had the slot before.
/// </para>
/// <para>
/// Every item a game makes comes from its own range: items a player gets (a pick, a catch, a purchase, a meal,
/// <c>debug_give</c>) and the initial items of a scene the game loads for the first time
/// (<c>StreamingScene.ProcessInitialItem</c> → <c>CreateItemAndAttach</c>), whoever's game that is.
/// </para>
/// </summary>
public static class ItemIdRanges
{
    /// <summary>The number part of an ID: 2^32 items per slot.</summary>
    public const int SlotShift = 32;

    public const ulong RangeSize = 1UL << SlotShift;

    /// <summary>The highest slot. Every ID stays below 2^53, so a JSON reader that keeps numbers as doubles reads it exactly.</summary>
    public const int MaxSlot = (1 << 21) - 1;

    /// <summary>The slot this game makes new item IDs in: 0 when hosting or offline, the host's choice in someone else's room.</summary>
    public static int LocalSlot { get; private set; }

    /// <summary>The slot the host gave this game in the room it is in; -1 when none (hosting, offline, not given one yet).</summary>
    public static int AssignedSlot { get; private set; } = -1;

    /// <summary>Why the counter was last set, with what it was set to: for the log and the control tools.</summary>
    public static string LastRebase { get; private set; }

    public static ulong Start(int slot) => (ulong)slot << SlotShift;

    /// <summary>The last ID of a slot's range.</summary>
    public static ulong Last(int slot) => Start(slot) + (RangeSize - 1);

    public static int SlotOf(ulong id) => (int)(id >> SlotShift);

    /// <summary>An ID's number within its slot's range.</summary>
    public static ulong NumberOf(ulong id) => id & (RangeSize - 1);

    public static string Describe(ulong id) => $"{id} (slot {SlotOf(id)} #{NumberOf(id)})";

    /// <summary>This game hosts a room: it makes IDs in slot 0.</summary>
    public static void OnHosting()
    {
        AssignedSlot = -1;
        Use(0, "hosting a room");
    }

    /// <summary>This game joined someone else's room: its slot comes with the host's snapshot.</summary>
    public static void OnJoining()
    {
        AssignedSlot = -1;
    }

    /// <summary>The host's snapshot gave this game a slot. It applies to the world loaded from that snapshot.</summary>
    public static void OnAssignedByHost(int slot)
    {
        AssignedSlot = slot;
        Use(slot, $"the host gave this game slot {slot}");
    }

    /// <summary>
    /// After the game read a world's items (a save, the host's snapshot, or a new game): a client in a room continues
    /// in the slot the host gave it, anyone else in slot 0.
    /// </summary>
    internal static void OnWorldRead(ItemManager items, string what)
    {
        bool clientInRoom = RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom &&
                            RealtimeManager.Instance.Layer != null && !RealtimeManager.Instance.Layer.LocalPlayerIsHost;
        int slot = clientInRoom && AssignedSlot >= 0 ? AssignedSlot : 0;
        string why = clientInRoom && AssignedSlot >= 0 ? $"{what}, in the host's room (slot {slot} from the host)"
            : clientInRoom ? $"{what}, in someone else's room but given no slot yet (slot 0)"
            : $"{what} (slot 0: hosting or offline)";
        LocalSlot = slot;
        Rebase(items, why);
    }

    /// <summary>Makes new IDs in this slot from now on, in the world that is loaded (if one is).</summary>
    public static void Use(int slot, string why)
    {
        LocalSlot = slot;
        if (ItemManager.TryGetInstance(out ItemManager items) && items != null && items.m_ItemInstances != null)
        {
            Rebase(items, why);
        }
        else
        {
            LastRebase = $"slot {slot}: {why}; no world loaded yet";
            Debug.Log($"[ItemIdRanges] New item IDs will be made in slot {slot} ({Start(slot)} to {Last(slot)}): {why}. No world is loaded yet.");
        }
    }

    /// <summary>
    /// Points the game's counter at <see cref="LocalSlot"/>'s range: one past the highest ID of that range among the
    /// world's items, and never back from where the counter already is in that range (an item made and destroyed since
    /// the read keeps its number used).
    /// </summary>
    internal static void Rebase(ItemManager items, string why)
    {
        int slot = LocalSlot;
        ulong start = Start(slot);
        ulong last = Last(slot);
        ulong next = start;
        foreach (ItemID key in items.m_ItemInstances.Keys)
        {
            ulong id = key;
            if (id >= start && id <= last && id + 1 > next)
            {
                next = id + 1;
            }
        }

        ulong current = items.m_NextItemId;
        if (current >= start && current <= last && current > next)
        {
            next = current;
        }

        if (next > last)
        {
            Debug.LogError($"[ItemIdRanges] Slot {slot}'s range is full ({RangeSize} items). Item IDs go on past it and may clash with slot {slot + 1}'s.");
        }

        items.m_NextItemId = next;
        LastRebase = $"slot {slot}: {why}; next ID {Describe(next)}";
        Debug.Log($"[ItemIdRanges] New item IDs are made in slot {slot} ({start} to {last}), the next is {Describe(next)} (was {current}): {why}. " +
                  $"The world has {items.m_ItemInstances.Count} items: {DescribeBySlot(items.m_ItemInstances.Keys.Select(k => (ulong)k))}.");
    }

    /// <summary>"slot 0: 5120 (#0 to #6012), slot 1: 3 (#0 to #2)".</summary>
    public static string DescribeBySlot(IEnumerable<ulong> ids)
    {
        List<string> parts = BySlot(ids)
            .Select(s => $"slot {s.Slot}: {s.Count} (#{s.Lowest} to #{s.Highest})")
            .ToList();
        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }

    public readonly struct SlotSummary
    {
        public readonly int Slot;
        public readonly int Count;
        public readonly ulong Lowest;
        public readonly ulong Highest;

        public SlotSummary(int slot, int count, ulong lowest, ulong highest)
        {
            Slot = slot;
            Count = count;
            Lowest = lowest;
            Highest = highest;
        }
    }

    /// <summary>How many IDs fall in each slot, with the lowest and highest number there.</summary>
    public static List<SlotSummary> BySlot(IEnumerable<ulong> ids)
    {
        return ids.GroupBy(SlotOf)
            .OrderBy(g => g.Key)
            .Select(g => new SlotSummary(g.Key, g.Count(), g.Min(NumberOf), g.Max(NumberOf)))
            .ToList();
    }
}
