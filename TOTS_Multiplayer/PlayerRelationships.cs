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
/// record: the friendship their game last had (the game's <c>RelationshipManager</c> block, written with the village points
/// left out: those are the household's, <see cref="VillageSync"/>; since A-21 the friendship is the household's too,
/// <see cref="FriendshipSync"/>, so the block says which levels they have had the rewards of), what they know about each
/// villager (the game's <c>NPCKnownInfoLookup</c> block) and the rewards waiting for them in a giver's dialogue (the game's
/// <c>RewardsManager</c> rewards that are not mailed, in the game's own form; mailed ones are their letters', A-05).
/// <code>[DialogueRewards, version 1: RewardsManager.PersistentDataVersion1, protobuf with a fixed 32-bit length prefix]</code>
/// </summary>
public static class PlayerRelationships
{
    public const string RelationshipsKey = "RelationshipManager";
    public const string KnownInfoKey = "NPCKnownInfoLookup";
    public const string DialogueRewardsKey = "DialogueRewards";

    private const int DialogueRewardsVersion = 1;

    /// <summary>
    /// True while a joiner's own block is read in place of the host's (none of the friendship since A-21): nothing it changes
    /// is told, and no level's reward is queued by it.
    /// </summary>
    public static bool Applying { get; private set; }

    /// <summary>
    /// Each villager's level in the joiner's record's friendship block (empty: new to the world), noted as the block goes in
    /// for the catch-up that follows its waiting rewards (<see cref="FriendshipSync.CatchUp"/>); null until then.
    /// </summary>
    private static Dictionary<string, int> s_RecordLevels;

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
    /// The friendship is the household's (A-21): the save's (the host's) stays. The record's block says which levels this
    /// player has had the rewards of (new to this world: none above the start levels); the levels reached since get their
    /// rewards once the player's own waiting rewards are in (<see cref="ApplyDialogueRewards"/>).
    /// </summary>
    private static string ApplyRelationships(PlayerProgress.Block block)
    {
        if (Relationships == null)
        {
            throw new InvalidOperationException("no RelationshipManager");
        }

        s_RecordLevels = LevelsIn(block);
        return $"the household's friendship kept ({Summary(RelationshipsKey)}); this player's record " +
               (block == null ? "is new to this world" : $"had {FriendsIn(block).Count} villager(s) above the start level") +
               ": the rewards of the levels reached since follow its waiting rewards";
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

        string line = (block == null ? "new to this world: no reward waiting" : $"{added} waiting") +
                      $" (the save's, the host's, {removed} taken out: {hosts})" + (lost.Count > 0 ? $"; {lost.Count} lost" : "");

        // The household's friendship (A-21): the rewards of the levels reached since the record's friendship
        if (s_RecordLevels != null)
        {
            line += "; " + FriendshipSync.CatchUp(s_RecordLevels);
        }

        return line + $"; now {Summary(DialogueRewardsKey)}";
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

    /// <summary>Each villager's level in a RelationshipManager block (version 2); empty for none.</summary>
    public static Dictionary<string, int> LevelsIn(PlayerProgress.Block block) =>
        AllIn(block).Where(f => !string.IsNullOrEmpty(f.Key)).GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().Level);

    /// <summary>The villagers above their start level in a RelationshipManager block (version 2): key, level, XP.</summary>
    public static List<(string Key, int Level, int Xp, bool Met)> FriendsIn(PlayerProgress.Block block) =>
        AllIn(block).Where(f => f.Above).Select(f => (f.Key, f.Level, f.Xp, f.Met)).OrderByDescending(f => f.Xp).ToList();

    private static List<(string Key, int Level, int Xp, bool Met, bool Above)> AllIn(PlayerProgress.Block block)
    {
        List<(string, int, int, bool, bool)> friends = new List<(string, int, int, bool, bool)>();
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
                bool above = leveling.CurrentLevel > saved.startLevel || saved.currentXP > StartXp(saved.levelXPThresholds, saved.startLevel);
                friends.Add((saved.key, leveling.CurrentLevel, saved.currentXP, saved.hasMetPlayer, above));
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Relationships] Could not read a RelationshipManager block: " + e.Message);
        }

        return friends;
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
