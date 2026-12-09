using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ProtoBuf;
using TotS;
using TotS.Customisation;
using TotS.DateTime;
using TotS.SaveGame;
using TotS.UI;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The rest of what the game keeps for "the player" in blocks of the world save (BUG-84), eight more of the blocks
/// <see cref="PlayerProgress"/> keeps in a client's record, so a joiner gets its own and not the host's:
/// <list type="bullet">
/// <item><c>Emotes</c>: the emote wheel (the game's <c>EmoteManager</c> block).</item>
/// <item><c>CharacterCustomisationManager</c>: the saved outfits.</item>
/// <item><c>PinnedTask</c>: the quest pinned in the task tracker (this mod's block: its Articy ID). The rest of the game's
/// <c>TaskTrackerManager</c> block, the steps completed, follows the shared story (A-01) and stays the host's.</item>
/// <item><c>PlayerDailyActivityTracker</c>: the day-start baselines and the day's discoveries the night's day summary compares
/// with (clubs, friendship, village points). From an earlier day, or for a player new to the world, they are taken again
/// from the player's own clubs and friendship as they go in, so the summary counts from the join.</item>
/// <item><c>NewBadgeHandler</c>: the UI's "new" badges.</item>
/// <item><c>MiscReferenceDataLookup</c>: the emotes played and photos taken (Steam achievements read them), written with the
/// play time left out (it changes every frame; a client's is never saved).</item>
/// <item><c>SharedMealReferenceDataLookup</c>: the shared meals this player's game saw end (achievements read them).</item>
/// <item><c>PassOuts</c>: how often the player has passed out at midnight, which picks the next letter the game sends about
/// it (this mod's block: the count; in the game it is in the shared clock's <c>DateTime</c> block).</item>
/// <item><c>PlayerHands</c>: the tool wheel and the tool in hand (the game's <c>PlayerHandManager</c> block, which names
/// tool items: each player's own since A-18b, <see cref="OwnToolsAndRecipes"/>). New to the world: an empty wheel, which
/// the tools made at the join fill as the game's own upgrades do.</item>
/// </list>
/// Left as each game's: the camera's angle and zoom (<c>CameraManager</c>, presentation), the Storage's received counts (<c>LookUpManager</c>, the
/// household's loot odds), <c>ProgressionManager</c> (nothing uses it). <c>docs/systems/09-world-sync-and-save-data.md</c>
/// section 4 has the whole list.
/// <code>[PinnedTask, version 1: Articy ID: uint64][PassOuts, version 1: count: int32]</code>
/// </summary>
public static class PlayerPersonal
{
    public const string EmotesKey = "Emotes";
    public const string OutfitsKey = "CharacterCustomisationManager";
    public const string PinnedTaskKey = "PinnedTask";
    public const string DayActivityKey = "PlayerDailyActivityTracker";
    public const string BadgesKey = "NewBadgeHandler";
    public const string MiscKey = "MiscReferenceDataLookup";
    public const string MealsKey = "SharedMealReferenceDataLookup";
    public const string PassOutsKey = "PassOuts";
    public const string PlayerHandsKey = "PlayerHands";

    /// <summary>The game system whose read a <see cref="PinnedTaskKey"/> / <see cref="PassOutsKey"/> block waits for.</summary>
    public const string TaskTrackerSystemKey = "TaskTrackerManager";
    public const string ClockSystemKey = "DateTime";

    private const int OwnBlockVersion = 1;

    /// <summary>In the order they go in; the day's baselines after the clubs and friendship (<see cref="CanApply"/>).</summary>
    public static readonly string[] Keys =
    {
        EmotesKey, OutfitsKey, PinnedTaskKey, BadgesKey, MiscKey, MealsKey, PassOutsKey, DayActivityKey, PlayerHandsKey,
    };

    public static bool IsKey(string key) => Array.IndexOf(Keys, key) >= 0;

    /// <summary>The day's baselines are taken from the player's own clubs and friendship: those go in first.</summary>
    public static bool CanApply(string key) =>
        key != DayActivityKey || (PlayerProgress.IsApplied(PlayerProgress.ClubsKey) && PlayerProgress.IsApplied(PlayerRelationships.RelationshipsKey));

    private static SaveGameContext Context() => new SaveGameContext(reloadWorld: false, newGame: false);

    // ------------------------------------------------------------------ the game's systems

    /// <summary>The game's save system registered under that key in the loaded world, or null.</summary>
    public static ISaveGameSystem Registered(string systemKey)
    {
        if (SaveGameManager.Exists && SaveGameManager.Instance.m_Systems != null)
        {
            foreach (SaveGameManager.SystemInfo info in SaveGameManager.Instance.m_Systems)
            {
                if (info != null && info.Key == systemKey && info.m_System != null && !(info.m_System is UnityEngine.Object o && o == null))
                {
                    return info.m_System;
                }
            }
        }

        return null;
    }

    public static ISaveGameSystem SystemFor(string key) => key switch
    {
        PinnedTaskKey => Registered(TaskTrackerSystemKey),
        PassOutsKey => Registered(ClockSystemKey),
        _ => Registered(key),
    };

    // ------------------------------------------------------------------ the emote wheel the game starts a new world with

    private static List<string> s_DefaultEmotes;

    /// <summary>From <c>EmoteManager.OnEnable</c>, before any read: the wheel as the game's prefab has it.</summary>
    public static void NoteDefaultEmotes(EmoteManager emotes)
    {
        if (s_DefaultEmotes == null && emotes != null && emotes.m_EmoteLoadout != null)
        {
            s_DefaultEmotes = emotes.m_EmoteLoadout.Select(e => e != null ? e.EmoteNameKey : "Empty").ToList();
        }
    }

    // ------------------------------------------------------------------ the blocks from this game

    /// <summary>One of the blocks as this game holds it, or null without that system.</summary>
    public static PlayerProgress.Block BlockFromGame(string key)
    {
        ISaveGameSystem system = SystemFor(key);
        switch (system)
        {
            case null:
                return null;
            case TaskTrackerManager tracker when key == PinnedTaskKey:
                return Own(key, writer => writer.Write(PinnedQuest(tracker)));
            case DateTimeManager clock when key == PassOutsKey:
                return Own(key, writer => writer.Write(clock.m_PlayerSleepController?.NumberOfTimesPlayerHasFallenAsleep ?? 0));
            case MiscReferenceDataLookup misc:
            {
                float playTime = misc.m_TotalSessionPlayTime;
                misc.m_TotalSessionPlayTime = 0f; // changes every frame; never saved by a client
                try
                {
                    return Write(key, misc);
                }
                finally
                {
                    misc.m_TotalSessionPlayTime = playTime;
                }
            }
            default:
                return Write(key, system);
        }
    }

    /// <summary>The pinned quest: the resolved tracker's, else the one a read left to be resolved, else none.</summary>
    private static ulong PinnedQuest(TaskTrackerManager tracker) =>
        tracker.m_PinnedQuestTracker.Tracker != null ? tracker.m_PinnedQuestTracker.Tracker.ArticyID : tracker.m_PinnedQuestTracker.ArticyID;

    private static PlayerProgress.Block Write(string key, ISaveGameSystem system)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            system.WriteSaveGame(Context(), writer);
        }

        return new PlayerProgress.Block { Key = key, Version = system.GetSystemVersion, Data = stream.ToArray() };
    }

    private static PlayerProgress.Block Own(string key, Action<BinaryWriter> write)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            write(writer);
        }

        return new PlayerProgress.Block { Key = key, Version = OwnBlockVersion, Data = stream.ToArray() };
    }

    private static void Read(ISaveGameSystem system, PlayerProgress.Block block)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(block.Data));
        system.ReadSaveGame(Context(), reader, block.Version);
    }

    // ------------------------------------------------------------------ a joiner's own in place of the host's

    /// <summary>
    /// Puts one of this player's blocks into this game in place of the host's from the save, with the game's own reader where
    /// the game has one; <paramref name="block"/> null: a player new to this world (the game's new-game state). Returns a line
    /// for the log.
    /// </summary>
    public static string Apply(string key, PlayerProgress.Block block)
    {
        ISaveGameSystem system = SystemFor(key) ?? throw new InvalidOperationException("no " + key);
        string before = Summary(key);
        string what;
        switch (system)
        {
            case EmoteManager emotes:
                if (block == null)
                {
                    what = NewEmotes(emotes);
                    break;
                }

                Read(emotes, block);
                what = "the record's";
                break;

            case CharacterCustomisationManager outfits:
                if (block == null)
                {
                    outfits.m_SavedOutfits = new List<string>();
                    what = "new to this world: no saved outfit";
                    break;
                }

                Read(outfits, block); // replaces the list
                what = "the record's";
                break;

            case TaskTrackerManager tracker:
                ulong pinned = block != null && block.Data.Length >= 8 ? BitConverter.ToUInt64(block.Data, 0) : 0;
                tracker.ResetPinnedQuest(); // as the game's own read does
                if (pinned != 0)
                {
                    // Resolved by the game when its trackers are built, as after its own read
                    tracker.m_PinnedQuestTracker = new TaskTrackerManager.PinnedTrackerInfo { ArticyID = pinned, Tracker = null };
                }

                what = block == null ? "new to this world: nothing pinned (the game pins the main tale)" : "the record's";
                break;

            case NewBadgeHandler badges:
                badges.m_NewBadges.Clear(); // its reader adds
                if (block != null)
                {
                    Read(badges, block);
                }

                what = block == null ? "new to this world: no badge" : "the record's";
                break;

            case MiscReferenceDataLookup misc:
            {
                float playTime = misc.m_TotalSessionPlayTime;
                misc.m_PlayedEmotes.Clear(); // its reader adds
                misc.m_PhotosTaken = 0;
                if (block != null)
                {
                    Read(misc, block);
                }

                misc.m_TotalSessionPlayTime = playTime;
                what = block == null ? "new to this world: no emote played, no photo" : "the record's";
                break;
            }

            case SharedMealReferenceDataLookup meals:
                meals.m_SharedMealDataTable.Clear(); // its reader adds
                meals.m_NPCHighestCravingsSatisfiedMealQuality.Clear();
                meals.m_SharedMealLocations.Clear();
                if (block != null)
                {
                    Read(meals, block);
                }

                what = block == null ? "new to this world: no shared meal" : "the record's";
                break;

            case DateTimeManager clock when key == PassOutsKey:
                int count = block != null && block.Data.Length >= 4 ? BitConverter.ToInt32(block.Data, 0) : 0;
                if (clock.m_PlayerSleepController != null)
                {
                    clock.m_PlayerSleepController.m_NumberOfTimesPlayerHasFallenAsleep = Math.Max(0, count);
                }

                what = block == null ? "new to this world: never passed out" : "the record's";
                break;

            case PlayerDailyActivityTracker day:
                what = ApplyDayActivity(day, block);
                break;

            case PlayerHandManager hands:
                what = ApplyHands(hands, block);
                break;

            default:
                throw new ArgumentException("not one of the player's own blocks: " + key);
        }

        return $"{what}: {Summary(key)} (the save's, the host's, was {before})";
    }

    /// <summary>
    /// The tool wheel and the tool in hand: the record's (its items are this player's own tools, in the world by now), or an
    /// empty wheel for a player new to the world or to their own tools. A tool the save's (the host's) put in this hobbit's
    /// hand is put away first.
    /// </summary>
    private static string ApplyHands(PlayerHandManager hands, PlayerProgress.Block block)
    {
        try
        {
            if (hands.CurrentToolItem != null && !hands.Stashed && TotS.PlayerManager.TryGetActivePlayer(out TotS.Player player) &&
                player != null && player.PlayerHub?.Art?.RigRoot != null)
            {
                hands.UnEquipTool();
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Personal] Putting away the host's tool in hand failed: " + e.Message);
        }

        if (block != null)
        {
            Read(hands, block);
            return "the record's";
        }

        hands.m_CurrentToolItem = null;
        hands.m_Stashed = false;
        ((ISaveGameSystem)hands).ReadEmptySaveGame(Context()); // the game's own empty wheel
        hands.UpdateUI();
        return "new to this world or its own tools: an empty wheel";
    }

    private static string NewEmotes(EmoteManager emotes)
    {
        if (s_DefaultEmotes == null)
        {
            return "new to this world: the host's wheel kept (the game's own was not seen)";
        }

        using MemoryStream stream = new MemoryStream();
        Serializer.SerializeWithLengthPrefix(stream, new EmoteManager.PersistentData { EmoteLoadout = s_DefaultEmotes.ToList() }, PrefixStyle.Fixed32);
        Read(emotes, new PlayerProgress.Block { Key = EmotesKey, Version = 1, Data = stream.ToArray() });
        return "new to this world: the game's own wheel";
    }

    /// <summary>
    /// The record's baselines if they are today's (a player back on the day they left); else the game's own day-start step
    /// taken now, from this player's own clubs and friendship, which are in by now (<see cref="CanApply"/>).
    /// </summary>
    private static string ApplyDayActivity(PlayerDailyActivityTracker day, PlayerProgress.Block block)
    {
        day.m_DailyActivityDataClubs?.Clear(); // its reader adds
        day.m_DailyActivityDataNPCs?.Clear();
        day.m_DailyActivityDataDiscoveries?.Clear();
        if (block != null)
        {
            Read(day, block);
        }

        string today = Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager clock) && clock != null
            ? clock.CurrentDateTime.Date.ToStringShort()
            : null;
        if (block != null && today != null && day.m_LastDataRefreshDate == today)
        {
            return "the record's, from today";
        }

        string was = day.m_LastDataRefreshDate;
        day.SetClubData();
        day.SetVillagePointData();
        day.SetNPCData();
        day.m_DailyActivityDataDiscoveries?.Clear();
        if (today != null)
        {
            day.m_LastDataRefreshDate = today;
        }

        return block == null ? "new to this world: the day starts now" : $"the record's were from {was}: the day starts now";
    }

    // ------------------------------------------------------------------ what this game holds, in a few words

    public static string Summary(string key)
    {
        try
        {
            switch (SystemFor(key))
            {
                case EmoteManager emotes:
                    return "wheel " + string.Join("/", (emotes.m_EmoteLoadout ?? Array.Empty<EmoteItemType>()).Select(e => e != null ? e.name : "-"));
                case CharacterCustomisationManager outfits:
                    return $"{outfits.m_SavedOutfits?.Count ?? 0} saved outfit(s)";
                case TaskTrackerManager tracker when key == PinnedTaskKey:
                    ulong pinned = PinnedQuest(tracker);
                    return pinned == 0 ? "nothing pinned" : $"pinned {pinned:x}";
                case NewBadgeHandler badges:
                    return $"{badges.m_NewBadges.Count} badge(s)";
                case MiscReferenceDataLookup misc:
                    return $"{misc.m_PlayedEmotes.Count} emote(s) played, {misc.m_PhotosTaken} photo(s)";
                case SharedMealReferenceDataLookup meals:
                    return $"{meals.m_SharedMealDataTable.Count} shared meal(s) at {meals.m_SharedMealLocations.Count} place(s)";
                case DateTimeManager clock when key == PassOutsKey:
                    return $"passed out {clock.m_PlayerSleepController?.NumberOfTimesPlayerHasFallenAsleep ?? 0} time(s)";
                case PlayerHandManager hands:
                    return $"wheel {string.Join("/", (hands.ToolsUnlocked ?? new List<TotS.Items.Item>()).Select(i => i?.ItemType != null ? i.ItemType.name : "-"))}" +
                           (hands.CurrentToolItem?.ItemType != null ? $", {(hands.Stashed ? "put away" : "holding")} {hands.CurrentToolItem.ItemType.name}" : "");
                case PlayerDailyActivityTracker day:
                    return $"day from {day.m_LastDataRefreshDate}, {day.m_DailyActivityDataClubs?.Count ?? 0} club and {day.m_DailyActivityDataNPCs?.Count ?? 0} villager baseline(s), {day.m_DailyActivityDataDiscoveries?.Count ?? 0} discovery(ies)";
                default:
                    return "none";
            }
        }
        catch (Exception e)
        {
            return "? " + e.Message;
        }
    }

    /// <summary>What a record's block says, in a few words (for the control tools).</summary>
    public static object Describe(PlayerProgress progress)
    {
        return Keys.ToDictionary(k => k, k =>
        {
            PlayerProgress.Block block = progress.Get(k);
            if (block == null)
            {
                return (object)null;
            }

            string detail = k switch
            {
                PinnedTaskKey when block.Data.Length >= 8 => $"pinned {BitConverter.ToUInt64(block.Data, 0):x}",
                PassOutsKey when block.Data.Length >= 4 => $"passed out {BitConverter.ToInt32(block.Data, 0)} time(s)",
                EmotesKey => EmotesIn(block),
                _ => null,
            };
            return new { fingerprint = progress.Fingerprint(k), bytes = block.Data.Length, detail };
        });
    }

    private static string EmotesIn(PlayerProgress.Block block)
    {
        try
        {
            using MemoryStream stream = new MemoryStream(block.Data);
            EmoteManager.PersistentData data = Serializer.DeserializeWithLengthPrefix<EmoteManager.PersistentData>(stream, PrefixStyle.Fixed32);
            return "wheel " + string.Join("/", data?.EmoteLoadout ?? new List<string>());
        }
        catch (Exception e)
        {
            return "? " + e.Message;
        }
    }
}
