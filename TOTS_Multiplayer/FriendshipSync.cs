using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Speech;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Friendship is the household's (backlog A-21, the user's decision, 2026-11-27): one friendship with each villager for every
/// player, as the village points (<see cref="VillageSync"/>). Every change of a villager's XP goes through the game's
/// <c>LevelingHandler</c>, whose change reaches <c>RelationshipManager.RelationshipXPChanged</c> (a dialogue script, a shared
/// meal, a reward's friendship points, the debug panel). In a shared world the game whose player gained it has added it with
/// the game's own call (its toast, its level's reward) and tells everyone (<see cref="WorldActionKind.Friendship"/>, a global
/// action told, not asked); the host adds a client's change and announces the villager's XP, and every game takes the host's
/// XP quietly with the game's <c>SetXp</c> (its level changes, relationship unlocks and events).
/// <list type="bullet">
/// <item>A level's reward is each player's (decision 7, recipes each player's own): every game queues it for its own player
/// as the household's level rises there (the game's <c>QueueLevelRewards</c>); only the copy on the game whose player raised
/// the level gives the reward's points (its village point, once for the household): the others are queued with their points
/// given (<c>UnclaimedReward.PointsAwarded</c>, as the game marks a reward whose points it has given).</item>
/// <item>A joiner keeps the save's (the host's) friendship. The friendship block in its record (<see cref="PlayerRelationships"/>)
/// is the friendship its game last had, so the levels it has had the rewards of; the levels the household reached since (all
/// of them for a player new to the world) get their rewards waiting, without points (<see cref="CatchUp"/>).</item>
/// </list>
/// <code>[format: byte = 1][villager key: string][XP change: int32][XP after: int32][level after: int32]</code>
/// </summary>
public static class FriendshipSync
{
    private const byte Format = 1;

    public sealed class Change
    {
        public string Npc = "";
        public int Delta;

        /// <summary>The villager's XP after the change: on a client's request its own, on the host's result the host's.</summary>
        public int Total;

        public int Level;

        public byte[] Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Format);
                writer.Write(Npc ?? "");
                writer.Write(Delta);
                writer.Write(Total);
                writer.Write(Level);
            }

            return stream.ToArray();
        }

        public static Change Deserialize(byte[] data)
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(data));
            byte format = reader.ReadByte();
            if (format != Format)
            {
                throw new InvalidDataException($"friendship format {format}, this version reads {Format}");
            }

            return new Change { Npc = reader.ReadString(), Delta = reader.ReadInt32(), Total = reader.ReadInt32(), Level = reader.ReadInt32() };
        }

        public override string ToString() => $"{Npc} {(Delta >= 0 ? "+" : "")}{Delta} XP, {Total} XP (level {Level})";
    }

    /// <summary>
    /// True while this game takes the household's friendship (a client taking the host's XP, the host adding a client's
    /// change): the change is not told again, and a level's reward it queues is queued without its points.
    /// </summary>
    public static bool Taking { get; private set; }

    /// <summary>True while the game reads the world's save (its friendship is the world's, nothing to tell).</summary>
    public static bool Reading { get; set; }

    /// <summary>True while this game queues the rewards of levels another player's action reached (or a joiner's catch-up).</summary>
    private static bool s_CatchingUp;

    // Inside the game's QueueLevelRewards for a level this game's player did not raise: its reward queued without points
    private static bool s_LevelRewardWithoutPoints;

    // A client's changes the host has not answered yet, per villager: the host's XP for that villager is taken only once
    // they are all answered (the last answer's XP has them all in), so a level never drops and rises again here.
    private static readonly Dictionary<string, int> s_Pending = new Dictionary<string, int>();
    private static float s_PendingSince;
    private const float PendingTimeout = 15f;

    private static ulong s_NextTarget;

    // ---- counts for the status
    public static int GainedHere { get; private set; }
    public static int Told { get; private set; }
    public static int TakenFromOthers { get; private set; }
    public static int Corrected { get; private set; }
    public static int WaitedForAnswers { get; private set; }
    public static int NotToldRepeating { get; private set; }
    public static int RewardsWithoutPoints { get; private set; }
    public static int DuplicateRewardsSkipped { get; private set; }
    public static int CaughtUp { get; private set; }
    public static string LastCatchUp { get; private set; } = "";

    private static readonly List<string> s_Log = new List<string>();

    public static IReadOnlyList<string> Log => s_Log;

    public static int PendingCount => s_Pending.Values.Sum();

    private static RelationshipManager Manager => PlayerRelationships.Relationships;

    // ------------------------------------------------------------------ this game's change

    /// <summary>Postfix of the game's <c>RelationshipManager.RelationshipXPChanged</c>: tells a change this game's player made.</summary>
    public static void OnXpChanged(string npc, int oldXp, int newXp)
    {
        if (Taking || Reading || PlayerRelationships.Applying || oldXp == newXp || string.IsNullOrEmpty(npc) || !WorldActionService.InSharedWorld)
        {
            return;
        }

        RelationshipManager.RelationshipData data = Manager?.GetRelationshipData(npc);
        Change change = new Change { Npc = npc, Delta = newXp - oldXp, Total = newXp, Level = data?.CurrentRelationshipLevel ?? 0 };
        if (WorldActionService.ApplyingOthers)
        {
            // The game repeating another player's action changed it: that player's game has it, and tells it
            NotToldRepeating++;
            Note($"Friendship here while repeating another player's action: {change}; not told (the acting game tells it).");
            return;
        }

        GainedHere++;
        byte[] payload = change.Serialize();
        if (WorldActionService.LocalIsHost)
        {
            FriendshipHandler.AnnouncedHere++;
            WorldActionService.Announce(WorldActionKind.Friendship, "", "friendship", ++s_NextTarget, payload);
            Note($"Friendship here: {change}; told everyone.");
            return;
        }

        ExpirePending();
        if (WorldActionService.Request(WorldActionKind.Friendship, "", "friendship", ++s_NextTarget, payload, change))
        {
            Told++;
            if (PendingCount == 0)
            {
                s_PendingSince = Time.realtimeSinceStartup;
            }

            s_Pending[npc] = (s_Pending.TryGetValue(npc, out int pending) ? pending : 0) + 1;
            Note($"Friendship here: {change}; told the host.");
        }
        else
        {
            Note($"Friendship here: {change}; could not tell the host.");
        }
    }

    private static void ExpirePending()
    {
        if (PendingCount > 0 && Time.realtimeSinceStartup - s_PendingSince > PendingTimeout)
        {
            Note($"{PendingCount} friendship change(s) told the host were not answered in {PendingTimeout:0} s: the host's XP is taken again.");
            s_Pending.Clear();
        }
    }

    /// <summary>The host's answer to (or refusal of) one of this game's changes for that villager came.</summary>
    internal static void Answered(string npc)
    {
        if (npc != null && s_Pending.TryGetValue(npc, out int pending))
        {
            if (pending <= 1)
            {
                s_Pending.Remove(npc);
            }
            else
            {
                s_Pending[npc] = pending - 1;
            }
        }
    }

    // ------------------------------------------------------------------ the household's

    /// <summary>The host adds a client's change with the game's call (quietly). Returns the change with the host's XP and level.</summary>
    public static Change AddAtHost(Change change)
    {
        RelationshipManager.RelationshipData data = Manager?.GetRelationshipData(change.Npc);
        if (data == null)
        {
            return change; // no such villager here: the client's XP stands
        }

        Taking = true;
        try
        {
            data.AddXp(change.Delta, showPrompt: false);
        }
        finally
        {
            Taking = false;
        }

        return new Change { Npc = change.Npc, Delta = change.Delta, Total = data.CurrentXP, Level = data.CurrentRelationshipLevel };
    }

    /// <summary>Every game but the host takes the host's XP for the villager. Returns a line for the log.</summary>
    public static string TakeTotal(Change change, string who, bool own)
    {
        ExpirePending();
        if (s_Pending.TryGetValue(change.Npc, out int pending) && pending > 0)
        {
            WaitedForAnswers++;
            return $"{who}'s friendship {change}: {pending} change(s) of this game's for {change.Npc} not answered yet; taken with the last answer.";
        }

        RelationshipManager.RelationshipData data = Manager?.GetRelationshipData(change.Npc);
        if (data == null)
        {
            return $"{who}'s friendship {change}: no such villager here.";
        }

        int here = data.CurrentXP;
        int level = data.CurrentRelationshipLevel;
        if (here == change.Total)
        {
            return $"{who}'s friendship {change}: {here} XP here already.";
        }

        Taking = true;
        try
        {
            data.SetXp(change.Total, showPrompt: false);
        }
        finally
        {
            Taking = false;
        }

        if (own)
        {
            Corrected++;
        }
        else
        {
            TakenFromOthers++;
        }

        return $"{who}'s friendship {change}: {here} XP (level {level}) → {data.CurrentXP} XP (level {data.CurrentRelationshipLevel}) here.";
    }

    // ------------------------------------------------------------------ the levels' rewards

    /// <summary>
    /// Prefix of the game's <c>RelationshipManager.QueueLevelRewards</c>: false to skip it. A level another player's action
    /// reached here (or a joiner's catch-up) queues its reward for this game's player, without its points, unless that reward
    /// from that villager already waits for them.
    /// </summary>
    public static bool BeforeQueueLevelRewards(RelationshipManager manager, string npc, int level)
    {
        if (PlayerRelationships.Applying)
        {
            return false;
        }

        if (!Taking && !s_CatchingUp)
        {
            return true; // this game's player raised it: the game's own reward, with its points
        }

        string rewardKey = manager.GetRewardKeyForRelationshipTargetRelationshipLevel(npc, level);
        if (string.IsNullOrEmpty(rewardKey))
        {
            return false;
        }

        if (Waiting(rewardKey, npc))
        {
            DuplicateRewardsSkipped++;
            return false;
        }

        s_LevelRewardWithoutPoints = true;
        return true;
    }

    /// <summary>Finalizer of the game's <c>QueueLevelRewards</c>.</summary>
    public static void AfterQueueLevelRewards() => s_LevelRewardWithoutPoints = false;

    /// <summary>Postfix of the game's <c>RewardsManager.QueueReward</c>: a level's reward queued for another player's level goes without points.</summary>
    public static void AfterQueueReward(RewardsManager.UnclaimedReward reward)
    {
        if (s_LevelRewardWithoutPoints && reward != null)
        {
            reward.PointsAwarded = true;
            RewardsWithoutPoints++;
            if (!s_CatchingUp)
            {
                Note($"The household's {reward.RewardGiverRelationshipKey} level reached here: {reward.RewardKey} waits for this player (its points are the raising player's).");
            }
        }
    }

    private static bool Waiting(string rewardKey, string npc)
    {
        RewardsManager rewards = PlayerRelationships.Rewards;
        return rewards?.m_UnclaimedRewards != null &&
               rewards.m_UnclaimedRewards.Any(r => r != null && r.RewardKey == rewardKey && r.RewardGiverRelationshipKey == npc);
    }

    /// <summary>
    /// A joiner's rewards for the levels the household reached since its record's friendship (<paramref name="recordLevels"/>:
    /// each villager's level there; a villager left out is at its start level, every one for a player new to the world),
    /// queued waiting with each villager without their points, with the game's own <c>QueueLevelRewards</c>. Returns a line.
    /// </summary>
    public static string CatchUp(IReadOnlyDictionary<string, int> recordLevels)
    {
        RelationshipManager manager = Manager;
        if (manager?.m_RelationshipData == null || recordLevels == null)
        {
            return "no catch-up";
        }

        int before = RewardsWithoutPoints;
        int levels = 0;
        List<string> villagers = new List<string>();
        s_CatchingUp = true;
        try
        {
            foreach (RelationshipManager.RelationshipData data in manager.m_RelationshipData.Values.ToList())
            {
                if (data == null)
                {
                    continue;
                }

                int from = recordLevels.TryGetValue(data.Key, out int had) ? Math.Max(had, data.StartLevel) : data.StartLevel;
                int to = data.CurrentRelationshipLevel;
                if (to <= from)
                {
                    continue;
                }

                for (int level = from + 1; level <= to; level++)
                {
                    levels++;
                    try
                    {
                        manager.QueueLevelRewards(data.Key, level);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Friendship] {data.Key}'s level {level} reward could not be queued: {e.Message}");
                    }
                }

                villagers.Add($"{data.Key} {from}→{to}");
            }
        }
        finally
        {
            s_CatchingUp = false;
        }

        int queued = RewardsWithoutPoints - before;
        CaughtUp += queued;
        LastCatchUp = levels == 0
            ? "no level reached since this player's record"
            : $"{queued} reward(s) of {levels} level(s) the household reached since this player's record: {string.Join(", ", villagers.Take(8))}{(villagers.Count > 8 ? ", ..." : "")}";
        Note("Catch-up: " + LastCatchUp + ".");
        return LastCatchUp;
    }

    internal static void Note(string line)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        if (s_Log.Count > 40)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[Friendship] " + line);
    }
}

/// <summary>The friendship world action (A-21): the host adds a client's change and announces the villager's XP; every game takes it.</summary>
public sealed class FriendshipHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.Friendship;

    public static int AnnouncedHere { get; internal set; }
    public static int AddedForOthers { get; private set; }
    public static int Answered { get; private set; }
    public static int RefusedHere { get; private set; }

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = null;
        return null; // never refused: the gaining game has added it
    }

    public byte[] Apply(WorldAction request)
    {
        FriendshipSync.Change change = FriendshipSync.Change.Deserialize(request.Data);
        FriendshipSync.Change after = FriendshipSync.AddAtHost(change);
        AddedForOthers++;
        FriendshipSync.Note($"{request.RequesterName}'s friendship {change}: {after.Total} XP (level {after.Level}) here; told everyone.");
        return after.Serialize();
    }

    public void ApplyResult(WorldAction result)
    {
        int local = WorldActionService.LocalActorNumber;
        if (result.DoneByActor == local)
        {
            return; // the host: added it already (its own, or the client's in Apply)
        }

        FriendshipSync.Change change = FriendshipSync.Change.Deserialize(result.Data);
        bool own = !result.IsAuthorityOwn && result.RequesterActor == local;
        if (own)
        {
            FriendshipSync.Answered(change.Npc);
        }

        FriendshipSync.Note(FriendshipSync.TakeTotal(change, result.IsAuthorityOwn ? result.DoneByName : result.RequesterName, own));
    }

    public void Grant(WorldAction result, object requestContext)
    {
        Answered++;
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        RefusedHere++;
        FriendshipSync.Answered((requestContext as FriendshipSync.Change)?.Npc);
        FriendshipSync.Note($"The host did not take this game's friendship {(requestContext as FriendshipSync.Change)?.ToString() ?? "?"}: {refusal.ReasonCode} ({refusal.Reason}). " +
                            "It holds here only until this game next takes the host's XP for that villager.");
    }
}
