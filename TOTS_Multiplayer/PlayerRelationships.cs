using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ProtoBuf;
using TotS;
using TotS.Data;
using TotS.SaveGame;
using TotS.Scripts.Leveling;
using TotS.Speech;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// One player's own relationships (backlog A-03), three more of the blocks <see cref="PlayerProgress"/> keeps in a client's
/// record: their friendship with each villager (the game's <c>RelationshipManager</c> block, written with the village points
/// left out: those are the household's, <see cref="VillageSync"/>), what they know about each villager (the game's
/// <c>NPCKnownInfoLookup</c> block) and the rewards waiting for them in a giver's dialogue (the game's <c>RewardsManager</c>
/// rewards that are not mailed, in the game's own form; mailed ones are their letters', A-05).
/// <code>[DialogueRewards, version 1: RewardsManager.PersistentDataVersion1, protobuf with a fixed 32-bit length prefix]</code>
/// </summary>
public static class PlayerRelationships
{
    public const string RelationshipsKey = "RelationshipManager";
    public const string KnownInfoKey = "NPCKnownInfoLookup";
    public const string DialogueRewardsKey = "DialogueRewards";

    private const int DialogueRewardsVersion = 1;

    /// <summary>
    /// True while a joiner's own friendship is read in place of the host's: the read raises the game's level changes, which
    /// must not queue the levels' rewards again (they are in the player's own waiting rewards, or were claimed) nor share
    /// village points.
    /// </summary>
    public static bool Applying { get; private set; }

    private static SaveGameContext Context() => new SaveGameContext(reloadWorld: false, newGame: false);

    // ------------------------------------------------------------------ the game's systems

    public static RelationshipManager Relationships =>
        Singleton<RelationshipManager>.TryGetInstance(out RelationshipManager manager) && manager != null ? manager : null;

    public static RewardsManager Rewards =>
        Singleton<RewardsManager>.TryGetInstance(out RewardsManager manager) && manager != null ? manager : null;

    /// <summary>The game's <c>NPCKnownInfoLookup</c> (registered with the save system as it is enabled, a lookup table from its Start).</summary>
    public static NPCKnownInfoLookup KnownInfo()
    {
        if (SaveGameManager.Exists && SaveGameManager.Instance.m_Systems != null)
        {
            foreach (SaveGameManager.SystemInfo info in SaveGameManager.Instance.m_Systems)
            {
                if (info != null && info.Key == KnownInfoKey && info.m_System is NPCKnownInfoLookup lookup && lookup != null)
                {
                    return lookup;
                }
            }
        }

        return Singleton<LookUpManager>.TryGetInstance(out LookUpManager lookups) && lookups != null &&
               lookups.TryGetLookUpTableOfType(out NPCKnownInfoLookup table) && table != null
            ? table
            : null;
    }

    public static ISaveGameSystem SystemFor(string key)
    {
        switch (key)
        {
            case RelationshipsKey:
                return Relationships;
            case KnownInfoKey:
                return KnownInfo();
            case DialogueRewardsKey:
                return Rewards;
            default:
                return null;
        }
    }

    // ------------------------------------------------------------------ the blocks from this game

    /// <summary>One of the three blocks as this game holds it, or null without that system.</summary>
    public static PlayerProgress.Block BlockFromGame(string key)
    {
        switch (key)
        {
            case RelationshipsKey:
            {
                RelationshipManager manager = Relationships;
                if (manager == null)
                {
                    return null;
                }

                int points = manager.m_VillagePoints;
                manager.m_VillagePoints = 0; // the household's (VillageSync), not the player's
                try
                {
                    return Write(key, manager);
                }
                finally
                {
                    manager.m_VillagePoints = points;
                }
            }
            case KnownInfoKey:
            {
                NPCKnownInfoLookup lookup = KnownInfo();
                return lookup != null ? Write(key, lookup) : null;
            }
            case DialogueRewardsKey:
            {
                RewardsManager rewards = Rewards;
                if (rewards == null)
                {
                    return null;
                }

                RewardsManager.PersistentDataVersion1 data = new RewardsManager.PersistentDataVersion1
                {
                    unclaimedRewardRepresentations = (rewards.m_UnclaimedRewards ?? new List<RewardsManager.UnclaimedReward>())
                        .Where(r => r != null && !r.RewardMailed)
                        .Select(PlayerMail.Represent)
                        .ToArray(),
                };
                using MemoryStream stream = new MemoryStream();
                Serializer.SerializeWithLengthPrefix(stream, data, PrefixStyle.Fixed32);
                return new PlayerProgress.Block { Key = key, Version = DialogueRewardsVersion, Data = stream.ToArray() };
            }
            default:
                return null;
        }
    }

    private static PlayerProgress.Block Write(string key, ISaveGameSystem system)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            system.WriteSaveGame(Context(), writer);
        }

        return new PlayerProgress.Block { Key = key, Version = system.GetSystemVersion, Data = stream.ToArray() };
    }

    // ------------------------------------------------------------------ a joiner's own in place of the host's

    /// <summary>
    /// Puts one of this player's blocks into this game in place of what it holds (a joiner's: the host's, from the save);
    /// <paramref name="block"/> null: a player new to this world. Returns a line for the log.
    /// </summary>
    public static string Apply(string key, PlayerProgress.Block block)
    {
        switch (key)
        {
            case RelationshipsKey:
                return ApplyRelationships(block);
            case KnownInfoKey:
                return ApplyKnownInfo(block);
            case DialogueRewardsKey:
                return ApplyDialogueRewards(block);
            default:
                throw new ArgumentException("not a relationship block: " + key);
        }
    }

    /// <summary>
    /// The player's friendship with the game's own reader; the household's village points kept, the levels' rewards not
    /// queued by the read. New to this world: every villager at the start level, no relationship unlock string; met and
    /// inspected stay the world's (met is the story's, A-01).
    /// </summary>
    private static string ApplyRelationships(PlayerProgress.Block block)
    {
        RelationshipManager manager = Relationships ?? throw new InvalidOperationException("no RelationshipManager");
        string before = Summary(RelationshipsKey);
        int household = manager.m_VillagePoints;
        Applying = true;
        try
        {
            if (block == null)
            {
                foreach (RelationshipManager.RelationshipData data in manager.m_RelationshipData.Values.ToList())
                {
                    data?.SetXp(0, showPrompt: false); // the game clamps it to the start level's XP
                }

                manager.m_UnlockStrings = new List<string>();
            }
            else
            {
                using BinaryReader reader = new BinaryReader(new MemoryStream(block.Data));
                ((ISaveGameSystem)manager).ReadSaveGame(Context(), reader, block.Version);
            }
        }
        finally
        {
            Applying = false;
            manager.m_UnlockStrings ??= new List<string>(); // an empty list reads as null
            manager.m_VillagePoints = household;
        }

        return (block == null ? "new to this world: every villager at the start level" : Summary(RelationshipsKey)) +
               $" (the save's, the host's, was {before}); the household's {household} village points kept";
    }

    private static string ApplyKnownInfo(PlayerProgress.Block block)
    {
        NPCKnownInfoLookup lookup = KnownInfo() ?? throw new InvalidOperationException("no NPCKnownInfoLookup");
        string before = Summary(KnownInfoKey);
        if (block == null)
        {
            ((ISaveGameSystem)lookup).ReadEmptySaveGame(Context());
            return $"new to this world: knows nothing of the villagers (the save's, the host's, was {before})";
        }

        using (BinaryReader reader = new BinaryReader(new MemoryStream(block.Data)))
        {
            ((ISaveGameSystem)lookup).ReadSaveGame(Context(), reader, block.Version);
        }

        return $"{Summary(KnownInfoKey)} (the save's, the host's, was {before})";
    }

    /// <summary>
    /// The rewards waiting in a giver's dialogue: the save's (the host's) out, the player's own in; mailed ones are left to
    /// the mail (A-05). The givers' dialogues are told, so their reward offers and indicators follow.
    /// </summary>
    private static string ApplyDialogueRewards(PlayerProgress.Block block)
    {
        RewardsManager rewards = Rewards ?? throw new InvalidOperationException("no RewardsManager");
        List<RewardsManager.UnclaimedReward> list = rewards.m_UnclaimedRewards ??= new List<RewardsManager.UnclaimedReward>();
        HashSet<string> givers = new HashSet<string>(list.Where(r => r != null && !r.RewardMailed).Select(r => r.RewardGiverRelationshipKey));
        string hosts = Describe(list.Where(r => r != null && !r.RewardMailed));
        int removed = list.RemoveAll(r => r != null && !r.RewardMailed);
        List<string> lost = new List<string>();
        int added = 0;
        foreach (RewardsManager.UnclaimedRewardRepresentation saved in RewardsIn(block))
        {
            if (saved == null || saved.rewardMailed)
            {
                continue;
            }

            try
            {
                RewardsManager.UnclaimedReward reward = new RewardsManager.UnclaimedReward(saved);
                list.RemoveAll(r => r != null && r.RewardKey == reward.RewardKey && r.RewardGiverRelationshipKey == reward.RewardGiverRelationshipKey &&
                                    r.RewardInstanceIndex == reward.RewardInstanceIndex);
                list.Add(reward);
                givers.Add(reward.RewardGiverRelationshipKey);
                added++;
            }
            catch (Exception e)
            {
                lost.Add($"{saved.rewardKey} from {saved.relationshipTargetKey} ({e.Message})");
            }
        }

        if (Singleton<DialogueManager>.TryGetInstance(out DialogueManager dialogues) && dialogues != null)
        {
            foreach (string giver in givers.Where(g => !string.IsNullOrEmpty(g)))
            {
                try
                {
                    dialogues.NewRewardsAvailableInDialogue(giver);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Relationships] {giver}'s dialogue did not take the change of its waiting rewards: {e.Message}");
                }
            }
        }

        if (lost.Count > 0)
        {
            Debug.LogWarning("[Relationships] Rewards of this player's record the game could not make: " + string.Join("; ", lost));
        }

        return (block == null ? "new to this world: no reward waiting" : $"{added} waiting: {Summary(DialogueRewardsKey)}") +
               $" (the save's, the host's, {removed} taken out: {hosts})" + (lost.Count > 0 ? $"; {lost.Count} lost" : "");
    }

    /// <summary>The rewards in a DialogueRewards block (none for null or empty).</summary>
    public static RewardsManager.UnclaimedRewardRepresentation[] RewardsIn(PlayerProgress.Block block)
    {
        if (block == null || block.Data == null || block.Data.Length < 4 || block.Version != DialogueRewardsVersion)
        {
            return Array.Empty<RewardsManager.UnclaimedRewardRepresentation>();
        }

        try
        {
            using MemoryStream stream = new MemoryStream(block.Data);
            RewardsManager.PersistentDataVersion1 data = Serializer.DeserializeWithLengthPrefix<RewardsManager.PersistentDataVersion1>(stream, PrefixStyle.Fixed32);
            return data?.unclaimedRewardRepresentations ?? Array.Empty<RewardsManager.UnclaimedRewardRepresentation>();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Relationships] Could not read a DialogueRewards block: " + e.Message);
            return Array.Empty<RewardsManager.UnclaimedRewardRepresentation>();
        }
    }

    // ------------------------------------------------------------------ what this game and a block hold

    /// <summary>The villagers above their start level in this game (key, level, XP), highest first.</summary>
    public static List<(string Key, int Level, int Xp, bool Met)> FriendsHere()
    {
        RelationshipManager manager = Relationships;
        if (manager?.m_RelationshipData == null)
        {
            return new List<(string, int, int, bool)>();
        }

        return manager.m_RelationshipData.Values
            .Where(d => d != null && (d.CurrentRelationshipLevel > d.StartLevel || d.CurrentXP > StartXp(d.LevelXPThresholds, d.StartLevel)))
            .OrderByDescending(d => d.CurrentXP)
            .Select(d => (d.Key, d.CurrentRelationshipLevel, d.CurrentXP, d.HasMetPlayer))
            .ToList();
    }

    private static int StartXp(int[] thresholds, int startLevel) =>
        thresholds != null && startLevel >= 1 && startLevel <= thresholds.Length ? thresholds[startLevel - 1] : 0;

    /// <summary>The villagers above their start level in a RelationshipManager block (version 2): key, level, XP.</summary>
    public static List<(string Key, int Level, int Xp, bool Met)> FriendsIn(PlayerProgress.Block block)
    {
        List<(string, int, int, bool)> friends = new List<(string, int, int, bool)>();
        if (block == null || block.Version != 2)
        {
            return friends;
        }

        try
        {
            using MemoryStream stream = new MemoryStream(block.Data);
            RelationshipManager.PersistentDataVersion2 data = Serializer.DeserializeWithLengthPrefix<RelationshipManager.PersistentDataVersion2>(stream, PrefixStyle.Fixed32);
            foreach (RelationshipManager.RelationshipDataRepresentation saved in data?.relationshipDataRepresentations ?? Array.Empty<RelationshipManager.RelationshipDataRepresentation>())
            {
                if (saved?.levelXPThresholds == null || saved.startLevel < 1 || saved.startLevel > saved.levelXPThresholds.Length)
                {
                    continue;
                }

                // The game's own leveling, so the level is the one the game shows for that XP
                LevelingHandler leveling = new LevelingHandler(saved.startLevel, saved.maxLevel, saved.levelXPThresholds);
                leveling.SetXp(saved.currentXP, showPrompt: false);
                if (leveling.CurrentLevel > saved.startLevel || saved.currentXP > StartXp(saved.levelXPThresholds, saved.startLevel))
                {
                    friends.Add((saved.key, leveling.CurrentLevel, saved.currentXP, saved.hasMetPlayer));
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Relationships] Could not read a RelationshipManager block: " + e.Message);
        }

        return friends.OrderByDescending(f => f.Item3).ToList();
    }

    /// <summary>The villagers someone knows a preference of, and how many preferences, in an NPCKnownInfoLookup block (version 1).</summary>
    public static (int Villagers, int Preferences) KnownIn(PlayerProgress.Block block)
    {
        if (block == null || block.Version != 1 || block.Data.Length < 4)
        {
            return (0, 0);
        }

        try
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(block.Data));
            int count = reader.ReadInt32();
            int preferences = 0;
            for (int i = 0; i < count; i++)
            {
                reader.ReadString();
                NPCKnownInfo info = new NPCKnownInfo();
                info.ReadSaveGame(reader);
                preferences += info.GetTotalDiscoveredPreferences() + (info.DiscoveredLovedFlavour != TotS.Cooking.FlavourProfile.FlavourType.None ? 1 : 0) +
                               (info.DiscoveredDislikedFlavour != TotS.Cooking.FlavourProfile.FlavourType.None ? 1 : 0);
            }

            return (count, preferences);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Relationships] Could not read an NPCKnownInfoLookup block: " + e.Message);
            return (0, 0);
        }
    }

    private static string Describe(IEnumerable<RewardsManager.UnclaimedReward> rewards)
    {
        List<string> parts = rewards.Select(r => $"{r.RewardKey} from {r.RewardGiverRelationshipKey}").ToList();
        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }

    /// <summary>This game's system of that key, in a few words.</summary>
    public static string Summary(string key)
    {
        switch (key)
        {
            case RelationshipsKey:
            {
                List<(string Key, int Level, int Xp, bool Met)> friends = FriendsHere();
                return friends.Count == 0
                    ? "every villager at the start level"
                    : $"{friends.Count} villager(s) above the start level: " + string.Join(", ", friends.Take(6).Select(f => $"{f.Key} {f.Level} ({f.Xp} XP)")) +
                      (friends.Count > 6 ? ", ..." : "");
            }
            case KnownInfoKey:
            {
                PlayerProgress.Block block = BlockFromGame(KnownInfoKey);
                (int villagers, int preferences) = KnownIn(block);
                return $"{preferences} preference(s) of {villagers} villager(s) known";
            }
            case DialogueRewardsKey:
                return Describe((Rewards?.m_UnclaimedRewards ?? new List<RewardsManager.UnclaimedReward>()).Where(r => r != null && !r.RewardMailed));
            default:
                return "none";
        }
    }

    /// <summary>For the control tools: the three blocks of a player's progress (a record's, or this game's own).</summary>
    public static object Describe(PlayerProgress progress)
    {
        PlayerProgress.Block relationships = progress.Get(RelationshipsKey);
        PlayerProgress.Block known = progress.Get(KnownInfoKey);
        PlayerProgress.Block rewards = progress.Get(DialogueRewardsKey);
        (int villagers, int preferences) = KnownIn(known);
        return new
        {
            friendship = relationships == null
                ? null
                : FriendsIn(relationships).Select(f => new { npc = f.Key, level = f.Level, xp = f.Xp, met = f.Met }).ToList(),
            friendshipFingerprint = relationships != null ? progress.Fingerprint(RelationshipsKey) : null,
            knownInfo = known == null ? null : new { villagers, preferences, fingerprint = progress.Fingerprint(KnownInfoKey) },
            dialogueRewards = rewards == null
                ? null
                : RewardsIn(rewards).Select(r => new
                {
                    giver = r.relationshipTargetKey,
                    reward = r.rewardKey,
                    copy = r.rewardCopyIndex,
                    items = r.variations?.Sum(v => v?.count ?? 0) ?? 0,
                    pointsGiven = r.pointsAwarded,
                }).ToList(),
            dialogueRewardsFingerprint = rewards != null ? progress.Fingerprint(DialogueRewardsKey) : null,
        };
    }
}
