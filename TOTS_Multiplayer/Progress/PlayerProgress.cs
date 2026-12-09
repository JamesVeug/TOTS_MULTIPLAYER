using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ProtoBuf;
using TotS;
using TotS.Clubs;
using TotS.Clubs.Missions;
using TotS.Data;
using TotS.DateTime;
using TotS.Events;
using TotS.SaveGame;
using TotS.Tutorialisation;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// One player's own progress (backlog A-11): their clubs (XP and level), club missions (the board and the ones they claimed)
/// and tutorials (the steps they have seen, and whether they skip tutorials); since A-03 also their friendship with each
/// villager, what they know about the villagers and the rewards waiting for them in a giver's dialogue
/// (<see cref="PlayerRelationships"/>). Each game's <c>ClubManager</c>, <c>ClubMissionController</c>, <c>TutorialManager</c>,
/// <c>RelationshipManager</c> and <c>NPCKnownInfoLookup</c> are its own player's, kept by the game's own code; the game saves
/// them in its blocks of those keys, which in a shared world are the host's. So a client's are kept like its mail (A-05):
/// the client sends the game's own three blocks with its inventory message when they changed, the host keeps them in the
/// player's record (<see cref="NetworkPlayerData.Progress"/>, save block version 5), and a joiner's game reads its record's
/// blocks with the game's own readers in place of the host's after the world's read (or, new to the world, starts its clubs
/// afresh with no claimed mission and keeps the world's tutorials).
/// <code>
/// [format: byte = 1][block count: int32]([system key: string][version: int32][length: int32][the game's block])...
/// </code>
/// </summary>
public sealed class PlayerProgress
{
    private const byte Format = 1;

    public const string ClubsKey = "ClubManager";
    public const string MissionsKey = "ClubMissionController";
    public const string TutorialsKey = "TutorialManager";

    /// <summary>The cookbook, fish journal and the other encyclopedia counts (the game's <c>ItemReferenceDataLookup</c>, A-01).</summary>
    public const string JournalKey = "ItemReceivedLookup";

    /// <summary>
    /// The game's save systems that are each player's, in the order they are written; the last three are A-03's (the waiting
    /// rewards go in after the friendship, whose read may queue a level's reward). A record written before A-03 lacks them:
    /// the player is new to those (the block list names its blocks, so the format did not change).
    /// </summary>
    public static readonly string[] CoreKeys =
    {
        ClubsKey, MissionsKey, TutorialsKey,
        PlayerRelationships.RelationshipsKey, PlayerRelationships.KnownInfoKey, PlayerRelationships.DialogueRewardsKey,
        JournalKey,
    };

    /// <summary>
    /// Every block a record keeps: <see cref="CoreKeys"/>, then the rest of the player's own state (BUG-84,
    /// <see cref="PlayerPersonal"/>: the emote wheel, outfits, pinned quest, day's baselines, badges, emotes played and photos,
    /// shared meals, pass-outs). A record written before BUG-84 lacks the latter: the player is new to those.
    /// </summary>
    public static readonly string[] Keys = CoreKeys.Concat(PlayerPersonal.Keys).ToArray();

    public sealed class Block
    {
        public string Key;
        public int Version;
        public byte[] Data = Array.Empty<byte>();
    }

    public readonly List<Block> Blocks = new List<Block>();

    public Block Get(string key) => Blocks.FirstOrDefault(b => b.Key == key);

    // ------------------------------------------------------------------ change tracking (a client's)

    /// <summary>
    /// How often this game's progress has changed as the game reports it (club XP or level, a mission's progress, the
    /// missions claimed or handed in, a tutorial shown). The inventory message compares the blocks when it moved.
    /// </summary>
    public static int Changes { get; private set; }

    public static void NoteChanged() => Changes++;

    /// <summary>The tutorial steps the game has shown this player in this session, newest last (for the control tools).</summary>
    public static readonly List<string> TutorialsShown = new List<string>();

    public static int TutorialStepsShown { get; private set; }

    /// <summary>The game showed this player a tutorial step (<c>TutorialViewedEvent</c>): on this game only.</summary>
    public static void OnTutorialViewed(TutorialViewedEvent viewed)
    {
        NoteChanged();
        TutorialStepsShown++;
        string name = viewed?.m_TutorialName ?? "?";
        TutorialsShown.Add($"{DateTime.Now:HH:mm:ss.fff} {name}");
        if (TutorialsShown.Count > 20)
        {
            TutorialsShown.RemoveAt(0);
        }

        Debug.Log($"[Progress] The game showed this player a step of the tutorial \"{name}\" (this game only).");
    }

    // Which of the three game systems have read this world's save, and which a client has put its own into since
    private static readonly HashSet<string> s_Read = new HashSet<string>();
    private static readonly HashSet<string> s_Applied = new HashSet<string>();

    public static bool HasRead(string key) => s_Read.Contains(key);

    public static void MarkRead(string key)
    {
        s_Read.Add(key);
        s_Applied.Remove(key); // a read brings the save's (the host's) back
        if (key == PlayerRelationships.RelationshipsKey)
        {
            s_Applied.Remove(PlayerRelationships.DialogueRewardsKey); // its read may have queued the host's levels' rewards
        }

        if (key == PlayerRelationships.RelationshipsKey || key == ClubsKey)
        {
            s_Applied.Remove(PlayerPersonal.DayActivityKey); // the day's baselines are taken from these
        }
    }

    /// <summary>Whether this player's block of that key can go in now: the waiting rewards only after the friendship.</summary>
    public static bool CanApply(string key) =>
        (key != PlayerRelationships.DialogueRewardsKey || s_Applied.Contains(PlayerRelationships.RelationshipsKey)) && PlayerPersonal.CanApply(key);

    public static bool IsApplied(string key) => s_Applied.Contains(key);

    public static void MarkApplied(string key) => s_Applied.Add(key);

    /// <summary>
    /// A client has put its own in place of the host's for every one of <see cref="CoreKeys"/>: only then is its progress sent.
    /// A <see cref="PlayerPersonal"/> block goes with it once that one is in too (<see cref="FromGame"/>); until then the host
    /// keeps the record's (<see cref="MergedInto"/>).
    /// </summary>
    public static bool AllApplied => CoreKeys.All(s_Applied.Contains);

    public static IReadOnlyCollection<string> AppliedKeys => s_Applied;

    /// <summary>The world is going: the next one's systems read again.</summary>
    public static void ResetWorld()
    {
        s_Read.Clear();
        s_Applied.Clear();
    }

    // ------------------------------------------------------------------ the game

    private static SaveGameContext Context() => new SaveGameContext(reloadWorld: false, newGame: false);

    /// <summary>The game's save system of that key in the loaded world, or null.</summary>
    public static ISaveGameSystem SystemFor(string key)
    {
        switch (key)
        {
            case ClubsKey:
                return Singleton<ClubManager>.TryGetInstance(out ClubManager clubs) && clubs != null ? clubs : null;
            case MissionsKey:
                return Singleton<ClubManager>.TryGetInstance(out ClubManager owner) && owner != null && owner.ClubMissionController != null
                    ? owner.ClubMissionController
                    : null;
            case TutorialsKey:
                return Singleton<TutorialManager>.TryGetInstance(out TutorialManager tutorials) && tutorials != null ? tutorials : null;
            case JournalKey:
                return Journal();
            default:
                return PlayerPersonal.IsKey(key) ? PlayerPersonal.SystemFor(key) : PlayerRelationships.SystemFor(key);
        }
    }

    /// <summary>The game's <c>ItemReferenceDataLookup</c> (registered with the save system at its Start, a lookup table from its Awake).</summary>
    public static ItemReferenceDataLookup Journal()
    {
        if (SaveGameManager.Exists && SaveGameManager.Instance.m_Systems != null)
        {
            foreach (SaveGameManager.SystemInfo info in SaveGameManager.Instance.m_Systems)
            {
                if (info != null && info.Key == JournalKey && info.m_System is ItemReferenceDataLookup lookup && lookup != null)
                {
                    return lookup;
                }
            }
        }

        return Singleton<LookUpManager>.TryGetInstance(out LookUpManager lookups) && lookups != null &&
               lookups.TryGetLookUpTableOfType(out ItemReferenceDataLookup table) && table != null
            ? table
            : null;
    }

    /// <summary>The journal's reader adds to what is there: emptied first (the last tutorial seen is kept, the tutorials' own).</summary>
    private static void ClearJournal(ItemReferenceDataLookup journal)
    {
        journal.m_ItemReferenceDataTable.Clear();
        journal.m_DiscoveredFlavourCombos.Clear();
        journal.m_CaughtLocations.Clear();
    }

    private static bool IsRelationshipKey(string key) =>
        key == PlayerRelationships.RelationshipsKey || key == PlayerRelationships.KnownInfoKey || key == PlayerRelationships.DialogueRewardsKey;

    /// <summary>One of this game's blocks as the game writes it, or null without that system.</summary>
    public static Block BlockFromGame(string key)
    {
        if (IsRelationshipKey(key))
        {
            return PlayerRelationships.BlockFromGame(key);
        }

        if (PlayerPersonal.IsKey(key))
        {
            return PlayerPersonal.BlockFromGame(key);
        }

        ISaveGameSystem system = SystemFor(key);
        if (system == null)
        {
            return null;
        }

        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            system.WriteSaveGame(Context(), writer);
        }

        return new Block { Key = key, Version = system.GetSystemVersion, Data = stream.ToArray() };
    }

    /// <summary>
    /// This game's own progress, or null without a world. <paramref name="toSend"/>: a client's message, so a
    /// <see cref="PlayerPersonal"/> block only once this player's own is in (until then its system holds the host's).
    /// </summary>
    public static PlayerProgress FromGame(bool toSend = false)
    {
        PlayerProgress progress = new PlayerProgress();
        foreach (string key in CoreKeys)
        {
            Block block = BlockFromGame(key);
            if (block == null)
            {
                return null;
            }

            progress.Blocks.Add(block);
        }

        foreach (string key in PlayerPersonal.Keys)
        {
            if (toSend && !IsApplied(key))
            {
                continue;
            }

            Block block = BlockFromGame(key);
            if (block != null)
            {
                progress.Blocks.Add(block);
            }
        }

        return progress;
    }

    /// <summary>
    /// The host's record after a client's message: the message's blocks, and the record's own for any key the message left out
    /// (a block not sent yet because it is not in on that game, or a game without that system).
    /// </summary>
    public static PlayerProgress MergedInto(PlayerProgress record, PlayerProgress update)
    {
        if (record == null || update == null)
        {
            return update ?? record;
        }

        PlayerProgress merged = new PlayerProgress();
        merged.Blocks.AddRange(update.Blocks);
        merged.Blocks.AddRange(record.Blocks.Where(b => update.Get(b.Key) == null));
        return merged;
    }

    /// <summary>
    /// Puts one of this player's blocks into this game in place of what it holds (a joiner's: the host's, from the save), with
    /// the game's own reader; <paramref name="block"/> null: a player new to this world (<see cref="StartNew"/>). Returns a line
    /// for the log.
    /// </summary>
    public static string Apply(string key, Block block)
    {
        if (IsRelationshipKey(key))
        {
            return PlayerRelationships.Apply(key, block);
        }

        if (PlayerPersonal.IsKey(key))
        {
            return PlayerPersonal.Apply(key, block);
        }

        ISaveGameSystem system = SystemFor(key) ?? throw new InvalidOperationException("no " + key);
        if (block == null)
        {
            return StartNew(key, system);
        }

        string before = Summary(key);
        if (system is ClubMissionController missions)
        {
            ClearMissions(missions); // its reader adds to what is there
        }

        if (system is ItemReferenceDataLookup journal)
        {
            ClearJournal(journal); // so does the journal's
        }

        using (BinaryReader reader = new BinaryReader(new MemoryStream(block.Data)))
        {
            system.ReadSaveGame(Context(), reader, block.Version);
        }

        string line = $"{Summary(key)} (the save's, the host's, was {before})";
        if (system is ClubMissionController controller)
        {
            line += FreshBoardIfOld(controller);
            controller.OnMissionsChanged();
        }

        return line;
    }

    /// <summary>A player new to this world: clubs at their starting level, no claimed mission, the world's board and tutorials.</summary>
    private static string StartNew(string key, ISaveGameSystem system)
    {
        string before = Summary(key);
        switch (system)
        {
            case ClubManager clubs:
                clubs.m_SessionData.Clear();
                clubs.InitSessionData(); // the game's own new-game clubs
                return $"new to this world: {Summary(key)} (the save's, the host's, was {before})";
            case ClubMissionController missions:
                foreach (IClubMission claimed in missions.m_ClaimedMissions.ToList())
                {
                    claimed.DestroyMission();
                }

                missions.m_ClaimedMissions.Clear();
                missions.OnMissionsChanged();
                return $"new to this world: no claimed mission, the world's board (the save's had {before})";
            case ItemReferenceDataLookup journal:
                ClearJournal(journal); // the game's new-game journal
                return $"new to this world: an empty journal (the save's, the host's, had {before})";
            default:
                return $"new to this world: the world's tutorials kept ({before})";
        }
    }

    private static void ClearMissions(ClubMissionController missions)
    {
        foreach (IClubMission claimed in missions.m_ClaimedMissions.ToList())
        {
            claimed.DestroyMission();
        }

        missions.m_ClaimedMissions.Clear();
        foreach (ClubMissionHandler handler in missions.m_MissionHandlers)
        {
            handler.ClearMissions();
        }
    }

    /// <summary>
    /// The player's board is from the last day they played here: a board for today, as the game draws one at a date change
    /// (their claimed missions stay).
    /// </summary>
    private static string FreshBoardIfOld(ClubMissionController missions)
    {
        if (!Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager clock) || clock == null)
        {
            return "";
        }

        string today = clock.CurrentDateTime.Date.ToStringShort();
        if (missions.m_LastRefreshDate == today)
        {
            return "";
        }

        string was = missions.m_LastRefreshDate;
        missions.m_LastRefreshDate = today;
        missions.ClearAndGenerateNewClubMissions();
        return $"; a new board for {today} (the record's was {was})";
    }

    // ------------------------------------------------------------------ what the blocks say

    /// <summary>This game's system of that key, in a few words.</summary>
    public static string Summary(string key)
    {
        if (IsRelationshipKey(key))
        {
            return PlayerRelationships.Summary(key);
        }

        if (PlayerPersonal.IsKey(key))
        {
            return PlayerPersonal.Summary(key);
        }

        switch (SystemFor(key))
        {
            case ClubManager clubs:
                return string.Join(", ", clubs.m_SessionData.Values.Select(c => $"{ClubName(c.ClubID)} {c.CurrentLevel} ({c.CurrentXP} XP)"));
            case ClubMissionController missions:
                return $"{missions.m_ClaimedMissions.Count} claimed, {missions.m_MissionHandlers.Sum(h => h.AvailableMissions.Count)} on the board";
            case TutorialManager tutorials:
                return TutorialLine(tutorials);
            case ItemReferenceDataLookup journal:
                return $"{journal.m_ItemReferenceDataTable.Count} item(s) in the journal, {journal.m_CaughtLocations.Count} fishing place(s)";
            default:
                return "none";
        }
    }

    public static string ClubName(ClubManager.Club club) => club.ToString().Replace("_Club", "");

    private static string TutorialLine(TutorialManager manager)
    {
        IReadOnlyList<Tutorial> all = manager.Tutorials?.All;
        if (all == null)
        {
            return "no tutorials";
        }

        int done = all.Count(t => !t.IsActive);
        return $"{done} of {all.Count} tutorials done" + (manager.Tutorials.m_IsSkippingTutorials ? " (skipping)" : "");
    }

    /// <summary>The clubs in a ClubManager block (version 1): club, level, XP. Empty when it cannot be read.</summary>
    public static List<(string Club, int Level, int Xp)> ClubsIn(Block block)
    {
        List<(string, int, int)> clubs = new List<(string, int, int)>();
        if (block == null || block.Version != 1)
        {
            return clubs;
        }

        try
        {
            using MemoryStream stream = new MemoryStream(block.Data);
            ClubManager.PersistentDataVersion1 data = Serializer.DeserializeWithLengthPrefix<ClubManager.PersistentDataVersion1>(stream, PrefixStyle.Fixed32);
            for (int i = 0; data?.ClubIDs != null && i < data.ClubIDs.Length; i++)
            {
                clubs.Add((data.ClubIDs[i].Replace("_Club", ""), data.CurrentLevel[i], data.CurrentXP[i]));
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Progress] Could not read a ClubManager block: " + e.Message);
        }

        return clubs;
    }

    /// <summary>The claimed missions count and last board date in a ClubMissionController block (version 1 or 2).</summary>
    public static (string LastRefresh, int Claimed) MissionsIn(Block block)
    {
        if (block == null || block.Data.Length < 5)
        {
            return ("", -1);
        }

        using BinaryReader reader = new BinaryReader(new MemoryStream(block.Data));
        return (reader.ReadString(), reader.ReadInt32());
    }

    // ------------------------------------------------------------------ the wire and the save

    public void Write(BinaryWriter writer)
    {
        writer.Write(Format);
        writer.Write(Blocks.Count);
        foreach (Block block in Blocks)
        {
            writer.Write(block.Key ?? "");
            writer.Write(block.Version);
            writer.Write(block.Data.Length);
            writer.Write(block.Data);
        }
    }

    public static PlayerProgress Read(BinaryReader reader)
    {
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"progress format {format}, this version reads {Format}");
        }

        PlayerProgress progress = new PlayerProgress();
        int count = reader.ReadInt32();
        if (count < 0 || count > 64)
        {
            throw new InvalidDataException($"{count} progress blocks");
        }

        for (int i = 0; i < count; i++)
        {
            Block block = new Block { Key = reader.ReadString(), Version = reader.ReadInt32() };
            int length = reader.ReadInt32();
            if (length < 0 || length > 4 * 1024 * 1024)
            {
                throw new InvalidDataException($"a {block.Key} block of {length} bytes");
            }

            block.Data = reader.ReadBytes(length);
            progress.Blocks.Add(block);
        }

        return progress;
    }

    /// <summary>A short hash of one block (or of all of them: <paramref name="key"/> null), to compare a player's own with the host's record.</summary>
    public string Fingerprint(string key = null)
    {
        ulong hash = 14695981039346656037;
        foreach (Block block in Blocks.Where(b => key == null || b.Key == key))
        {
            foreach (char c in block.Key ?? "")
            {
                hash = (hash ^ c) * 1099511628211;
            }

            hash = (hash ^ (uint)block.Version) * 1099511628211;
            foreach (byte b in block.Data)
            {
                hash = (hash ^ b) * 1099511628211;
            }
        }

        return (hash & 0xffffffffffff).ToString("x12");
    }

    /// <summary>For the control tools: the clubs, the missions' count and each block's fingerprint.</summary>
    public object Describe()
    {
        (string lastRefresh, int claimed) = MissionsIn(Get(MissionsKey));
        return new
        {
            fingerprint = Fingerprint(),
            clubs = ClubsIn(Get(ClubsKey)).Select(c => new { club = c.Club, level = c.Level, xp = c.Xp }).ToList(),
            clubsFingerprint = Fingerprint(ClubsKey),
            missions = new { claimed, boardDate = lastRefresh, fingerprint = Fingerprint(MissionsKey) },
            tutorialsFingerprint = Fingerprint(TutorialsKey),
            relationships = PlayerRelationships.Describe(this),
            journal = Get(JournalKey) is Block journal ? new { items = JournalItems(journal), fingerprint = Fingerprint(JournalKey) } : null,
            personal = PlayerPersonal.Describe(this), // BUG-84
            bytes = Blocks.Sum(b => b.Data.Length),
        };
    }

    /// <summary>How many item types a journal block (the game's <c>ItemReferenceDataLookup</c>, version 1) knows: its first count.</summary>
    public static int JournalItems(Block block) => block?.Data != null && block.Data.Length >= 4 ? BitConverter.ToInt32(block.Data, 0) : 0;

    public override string ToString()
    {
        string clubs = string.Join(", ", ClubsIn(Get(ClubsKey)).Select(c => $"{c.Club} {c.Level} ({c.Xp} XP)"));
        (_, int claimed) = MissionsIn(Get(MissionsKey));
        int friends = PlayerRelationships.FriendsIn(Get(PlayerRelationships.RelationshipsKey)).Count;
        int waiting = PlayerRelationships.RewardsIn(Get(PlayerRelationships.DialogueRewardsKey)).Length;
        return $"clubs {clubs}; {claimed} mission(s) claimed; tutorials {Fingerprint(TutorialsKey)}; " +
               $"{friends} villager(s) above the start level (friendship {Fingerprint(PlayerRelationships.RelationshipsKey)}); {waiting} reward(s) waiting in dialogue" +
               (Get(JournalKey) is Block journal ? $"; journal {JournalItems(journal)} item(s) ({Fingerprint(JournalKey)})" : "") +
               $"; personal {string.Join(", ", PlayerPersonal.Keys.Where(k => Get(k) != null).Select(k => k + " " + Fingerprint(k).Substring(0, 6)))}";
    }
}
