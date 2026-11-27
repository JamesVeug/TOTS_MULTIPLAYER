using HarmonyLib;
using TotS;

namespace Multiplayer;

/// <summary>
/// Relationships and fellowship (backlog A-03, A-21): what each player knows of the villagers and the rewards waiting for
/// them in dialogue are their own (<see cref="PlayerRelationships"/>, kept in a client's record with its progress, A-11); the
/// village points (<see cref="VillageSync"/>) and the friendship (<see cref="FriendshipSync"/>, A-21) are the household's.
/// </summary>
[HarmonyPatch]
public static class Relationship_Patches
{
    // ---- village points: the household's

    [HarmonyPatch(typeof(RelationshipManager), nameof(RelationshipManager.AddVillagePoints))]
    [HarmonyPrefix]
    private static void AddVillagePoints_Prefix(int points, string activity, out VillageSync.Before __state)
    {
        __state = VillageSync.OnChange(VillageSync.Op.Add, points, activity);
    }

    [HarmonyPatch(typeof(RelationshipManager), nameof(RelationshipManager.AddVillagePoints))]
    [HarmonyFinalizer]
    private static void AddVillagePoints_Finalizer(VillageSync.Before __state) => VillageSync.AfterChange(__state);

    [HarmonyPatch(typeof(RelationshipManager), nameof(RelationshipManager.SetVillagePoints))]
    [HarmonyPrefix]
    private static void SetVillagePoints_Prefix(int points, string activity, out VillageSync.Before __state)
    {
        __state = VillageSync.OnChange(VillageSync.Op.Set, points, activity);
    }

    [HarmonyPatch(typeof(RelationshipManager), nameof(RelationshipManager.SetVillagePoints))]
    [HarmonyFinalizer]
    private static void SetVillagePoints_Finalizer(VillageSync.Before __state) => VillageSync.AfterChange(__state);

    // ---- friendship: the household's (A-21)

    /// <summary>A level's reward: the raising player's with its points; another player's level, or a joiner's catch-up, without.</summary>
    [HarmonyPatch(typeof(RelationshipManager), "QueueLevelRewards")]
    [HarmonyPrefix]
    private static bool QueueLevelRewards_Prefix(RelationshipManager __instance, string relationshipTargetKey, int relationshipLevel) =>
        FriendshipSync.BeforeQueueLevelRewards(__instance, relationshipTargetKey, relationshipLevel);

    [HarmonyPatch(typeof(RelationshipManager), "QueueLevelRewards")]
    [HarmonyFinalizer]
    private static void QueueLevelRewards_Finalizer() => FriendshipSync.AfterQueueLevelRewards();

    /// <summary>The game's read of the world's save: its friendship is the world's, nothing to tell.</summary>
    [HarmonyPatch(typeof(RelationshipManager), "TotS.SaveGame.ISaveGameSystem.ReadSaveGame")]
    [HarmonyPrefix]
    private static void ReadSaveGame_Prefix() => FriendshipSync.Reading = true;

    [HarmonyPatch(typeof(RelationshipManager), "TotS.SaveGame.ISaveGameSystem.ReadSaveGame")]
    [HarmonyFinalizer]
    private static void ReadSaveGame_Finalizer() => FriendshipSync.Reading = false;

    // ---- the game reports a change (the inventory message also compares the blocks every few seconds)

    /// <summary>A villager's XP changed here: this game's player's change is told (A-21).</summary>
    [HarmonyPatch(typeof(RelationshipManager), "RelationshipXPChanged")]
    [HarmonyPostfix]
    private static void RelationshipXPChanged_Postfix(string relationshipTargetKey, int oldXP, int newXP)
    {
        PlayerProgress.NoteChanged();
        FriendshipSync.OnXpChanged(relationshipTargetKey, oldXP, newXP);
    }

    [HarmonyPatch(typeof(RelationshipManager), "DoRelationshipTargetMeetChangeValue")]
    [HarmonyPostfix]
    private static void MeetChanged_Postfix() => PlayerProgress.NoteChanged();

    [HarmonyPatch(typeof(NPCKnownInfoLookup), nameof(NPCKnownInfoLookup.AddNPCLovedFlavourDiscovered))]
    [HarmonyPatch(typeof(NPCKnownInfoLookup), nameof(NPCKnownInfoLookup.AddNPCDislikedFlavourDiscovered))]
    [HarmonyPatch(typeof(NPCKnownInfoLookup), nameof(NPCKnownInfoLookup.AddNPCLovedMealDiscovered))]
    [HarmonyPatch(typeof(NPCKnownInfoLookup), nameof(NPCKnownInfoLookup.AddNPCDislikedMealDiscovered))]
    [HarmonyPostfix]
    private static void KnownInfo_Postfix() => PlayerProgress.NoteChanged();

    [HarmonyPatch(typeof(RewardsManager), nameof(RewardsManager.QueueReward),
        new[] { typeof(string), typeof(string), typeof(bool), typeof(bool), typeof(RewardsManager.UnclaimedReward) },
        new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out })]
    [HarmonyPostfix]
    private static void QueueReward_Postfix(ref RewardsManager.UnclaimedReward newUnclaimedReward)
    {
        PlayerProgress.NoteChanged();
        FriendshipSync.AfterQueueReward(newUnclaimedReward);
    }

    [HarmonyPatch(typeof(RewardsManager), nameof(RewardsManager.ClearUnclaimedReward))]
    [HarmonyPostfix]
    private static void ClearUnclaimedReward_Postfix() => PlayerProgress.NoteChanged();

    // ---- the game systems have read the world's save (at its read, or when they register later)

    [HarmonyPatch(typeof(RelationshipManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void RelationshipManager_PostRead_Postfix() => Progress_Patches.Read(PlayerRelationships.RelationshipsKey);

    [HarmonyPatch(typeof(NPCKnownInfoLookup), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void NPCKnownInfoLookup_PostRead_Postfix() => Progress_Patches.Read(PlayerRelationships.KnownInfoKey);

    [HarmonyPatch(typeof(RewardsManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void RewardsManager_PostRead_Postfix() => Progress_Patches.Read(PlayerRelationships.DialogueRewardsKey);
}
