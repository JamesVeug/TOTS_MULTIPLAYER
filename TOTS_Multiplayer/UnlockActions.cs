using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Items;
using TotS.Unlock;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Unlocks (backlog A-11): the household's. Every unlock goes through the game's <c>UnlockManager.NotifyUnlockRequest</c>
/// (rooms, garden areas, tools, the backpack's size, chickens, cooking stations, map places, the clubs, shop stock and loot
/// table entries, shared-meal places...). In a shared world the game that unlocks does it with the game's own call and tells
/// everyone (<see cref="WorldActionKind.Unlock"/>, a global action told, not asked: an unlock is never undone, so there is
/// nothing to be first to); every other game makes the same call, unless it has the key already. Items an unlock makes get
/// the unlocking game's IDs on every game, except those in a player's own inventories (a tool upgrade's new tool, each
/// player's since A-18b: every game makes its own player's in its own range). Not shared: a game's own DLC and the world's initial
/// unlocks, which every game repeats itself at each load.
/// <code>[format: byte = 1][key: string][show prompt: bool][first item ID made: uint64][items made: int32]</code>
/// </summary>
public static class UnlockSync
{
    private const byte Format = 1;

    public sealed class Change
    {
        public string Key = "";
        public bool ShowPrompt;

        /// <summary>The first item the unlocking game's call made (its item counter before the call); 0 for none.</summary>
        public ulong FirstItemId;

        /// <summary>How many items the call made there (IDs from <see cref="FirstItemId"/> on).</summary>
        public int ItemsMade;

        public byte[] Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Format);
                writer.Write(Key ?? "");
                writer.Write(ShowPrompt);
                writer.Write(FirstItemId);
                writer.Write(ItemsMade);
            }

            return stream.ToArray();
        }

        public static Change Deserialize(byte[] data)
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(data));
            byte format = reader.ReadByte();
            if (format != Format)
            {
                throw new InvalidDataException($"unlock format {format}, this version reads {Format}");
            }

            return new Change { Key = reader.ReadString(), ShowPrompt = reader.ReadBoolean(), FirstItemId = reader.ReadUInt64(), ItemsMade = reader.ReadInt32() };
        }

        public override string ToString() => $"\"{Key}\"" + (ItemsMade > 0 ? $" ({ItemsMade} item(s) from {FirstItemId})" : "");
    }

    /// <summary>What the prefix saw before the game's call (null: not shared).</summary>
    public sealed class Before
    {
        public string Key;
        public bool ShowPrompt;
        public ulong Counter;
    }

    // NotifyUnlockRequest's nesting (a listener may unlock more: only the outermost call is shared, the others repeat it)
    private static int s_Depth;

    // Repeating another game's unlock here
    private static bool s_Repeating;

    // Inside a call whose unlocks stay this game's (its DLC, the world's initial unlocks)
    private static int s_NotShared;

    private static ulong s_NextTarget;

    // ---- counts for the status
    public static int UnlockedHere { get; private set; }
    public static int AlreadyUnlockedHere { get; private set; }
    public static int Told { get; private set; }
    public static int RepeatedFromOthers { get; private set; }
    public static int AlreadyHadFromOthers { get; private set; }
    public static int ItemsAligned { get; private set; }
    public static int ItemsMisaligned { get; private set; }
    public static int NotShared { get; private set; }

    private static readonly List<string> s_Log = new List<string>();

    public static IReadOnlyList<string> Log => s_Log;

    public static void EnterNotShared() => s_NotShared++;

    public static void LeaveNotShared() => s_NotShared = Math.Max(0, s_NotShared - 1);

    /// <summary>Whether this game has the key unlocked: recorded by the game's <c>UnlockManager</c>, or its handler says so.</summary>
    public static bool IsUnlockedHere(string key)
    {
        if (string.IsNullOrEmpty(key) || !Singleton<UnlockManager>.TryGetInstance(out UnlockManager unlocks) || unlocks == null)
        {
            return false;
        }

        if (unlocks.ContainsUnlockString(key))
        {
            return true;
        }

        try
        {
            return unlocks.Dangerous_DO_NOT_USE_IsUnlocked(key).IsUnlocked;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>The prefix of the game's <c>NotifyUnlockRequest</c>: what to tell the others once the game's call is done.</summary>
    public static Before OnNotify(string key, bool showPrompt)
    {
        s_Depth++;
        if (s_Depth > 1 || s_Repeating || string.IsNullOrEmpty(key) || !WorldActionService.InSharedWorld)
        {
            return null;
        }

        if (s_NotShared > 0)
        {
            NotShared++;
            return null;
        }

        if (IsUnlockedHere(key))
        {
            AlreadyUnlockedHere++; // the world's own repeats (InitialUnlocks) and a key unlocked already: nothing new to tell
            return null;
        }

        return new Before { Key = key, ShowPrompt = showPrompt, Counter = Singleton<ItemManager>.Instance.m_NextItemId };
    }

    /// <summary>The finalizer of the game's <c>NotifyUnlockRequest</c>: tells everyone (the host announces, a client tells the host).</summary>
    public static void AfterNotify(Before before)
    {
        s_Depth = Math.Max(0, s_Depth - 1);
        if (before == null || !WorldActionService.InSharedWorld)
        {
            return;
        }

        ulong after = Singleton<ItemManager>.Instance.m_NextItemId;
        int made = after > before.Counter && after - before.Counter < 1000 ? (int)(after - before.Counter) : 0;
        if (made > 0 && AllPersonal(before.Counter, made))
        {
            made = 0; // A-18b: a tool upgrade's tool is each player's: every game makes its own player's, in its own range
        }

        Change change = new Change { Key = before.Key, ShowPrompt = before.ShowPrompt, FirstItemId = made > 0 ? before.Counter : 0, ItemsMade = made };
        UnlockedHere++;
        byte[] data = change.Serialize();
        if (WorldActionService.LocalIsHost)
        {
            UnlockHandler.AnnouncedHere++;
            WorldActionService.Announce(WorldActionKind.Unlock, "", "unlock", ++s_NextTarget, data);
            Note($"Unlocked here: {change}; told everyone.");
        }
        else if (WorldActionService.Request(WorldActionKind.Unlock, "", "unlock", ++s_NextTarget, data, change))
        {
            Told++;
            Note($"Unlocked here: {change}; told the host.");
        }
        else
        {
            Note($"Unlocked here: {change}; could not tell the host.");
        }
    }

    /// <summary>
    /// Whether every item the call made that still exists is in one of this player's own inventories (G-14; a tool, since
    /// A-18b): those are each player's, so the others make their own instead of the same items.
    /// </summary>
    private static bool AllPersonal(ulong first, int count)
    {
        if (!TotS.Inventory.InventoryManager.TryGetInstance(out TotS.Inventory.InventoryManager inventories) || inventories == null)
        {
            return false;
        }

        ItemManager items = Singleton<ItemManager>.Instance;
        for (ulong id = first; id < first + (ulong)count; id++)
        {
            Item item = items.GetItem(ItemID.Create(id));
            if (item != null && !PlayerInventory.Keys.Any(k => inventories.GetInventory(k)?.Items.Contains(item) == true))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Another game unlocked <paramref name="change"/>: the game's own call here, unless this game has it already. Items the
    /// call makes get the unlocking game's IDs (the item counter set to its first for the call). Returns a line for the log.
    /// </summary>
    public static string Repeat(Change change, string who)
    {
        if (IsUnlockedHere(change.Key))
        {
            AlreadyHadFromOthers++;
            return $"{who} unlocked {change}: already unlocked here.";
        }

        if (!Singleton<UnlockManager>.TryGetInstance(out UnlockManager unlocks) || unlocks == null)
        {
            return $"{who} unlocked {change}: no world here.";
        }

        ItemManager items = Singleton<ItemManager>.Instance;
        ulong counter = items.m_NextItemId;
        bool setCounter = change.ItemsMade > 0 && change.FirstItemId != 0;
        string made = "";
        s_Repeating = true;
        try
        {
            if (setCounter)
            {
                items.m_NextItemId = change.FirstItemId;
            }

            unlocks.NotifyUnlockRequest(change.Key, change.ShowPrompt);
            if (setCounter)
            {
                int here = items.m_NextItemId > change.FirstItemId ? (int)Math.Min(int.MaxValue, items.m_NextItemId - change.FirstItemId) : 0;
                if (here == change.ItemsMade)
                {
                    ItemsAligned += here;
                    made = $"; its {here} item(s) made here under the same IDs";
                }
                else
                {
                    ItemsMisaligned++;
                    made = $"; {here} item(s) made here from {change.FirstItemId}, the unlocking game made {change.ItemsMade}";
                    Debug.LogWarning($"[Unlocks] {change.Key}: made {here} item(s) here, the unlocking game {change.ItemsMade}.");
                }
            }
        }
        finally
        {
            s_Repeating = false;
            if (setCounter)
            {
                items.m_NextItemId = counter;
            }
        }

        RepeatedFromOthers++;
        return $"{who} unlocked {change}: unlocked here" + (IsUnlockedHere(change.Key) ? "" : " (waiting for a listener: kept as the game's unprocessed request)") + made + ".";
    }

    internal static void Note(string line)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        if (s_Log.Count > 30)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[Unlocks] " + line);
    }
}

/// <summary>The unlock world action (A-11): the host repeats a client's and announces it; every game repeats it.</summary>
public sealed class UnlockHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.Unlock;

    public static int AnnouncedHere { get; internal set; }
    public static int DecidedForOthers { get; private set; }
    public static int Answered { get; private set; }
    public static int RefusedHere { get; private set; }

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = null;
        return null; // an unlock is never refused: it has been done on the game that told it
    }

    public byte[] Apply(WorldAction request)
    {
        UnlockSync.Change change = UnlockSync.Change.Deserialize(request.Data);
        DecidedForOthers++;
        UnlockSync.Note(UnlockSync.Repeat(change, request.RequesterName));
        return request.Data;
    }

    public void ApplyResult(WorldAction result)
    {
        int local = WorldActionService.LocalActorNumber;
        if (result.RequesterActor == local || result.DoneByActor == local)
        {
            return; // this game unlocked it, or repeated it as the host before telling everyone
        }

        UnlockSync.Change change = UnlockSync.Change.Deserialize(result.Data);
        UnlockSync.Note(UnlockSync.Repeat(change, result.IsAuthorityOwn ? result.DoneByName : result.RequesterName));
    }

    public void Grant(WorldAction result, object requestContext)
    {
        Answered++;
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        RefusedHere++;
        UnlockSync.Note($"The host did not take this game's unlock {(requestContext as UnlockSync.Change)?.ToString() ?? "?"}: {refusal.ReasonCode} ({refusal.Reason}). " +
                        "It holds here only until this game next loads the host's world.");
    }
}
