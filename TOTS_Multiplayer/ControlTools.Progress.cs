using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Clubs;
using TotS.Clubs.Missions;
using TotS.Tutorialisation;
using TotS.Unlock;

namespace Multiplayer;

/// <summary>
/// Unlocks, clubs and tutorials (A-11), friendship, what a player knows of the villagers, the rewards waiting in dialogue and
/// the village points (A-03): multiplayer_progress, and the status's <c>worldActions.unlocks</c> and <c>villagePoints</c>.
/// </summary>
internal static partial class ControlTools
{
    private static void RegisterProgress(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "progress",
            "Unlocks, clubs and tutorials (A-11). This game's own: each club's level and XP, the club missions (the board's date and " +
            "count per club, every claimed mission with its progress), the tutorials (how many are done, steps seen, skipping, the " +
            "steps the game showed this player this session), with a fingerprint of each of the game's three blocks (ClubManager, " +
            "ClubMissionController, TutorialManager: each player's own; equal on two games = the same). Relationships (A-03, each " +
            "player's own): friendship with every villager above the start level (level, XP, met), what the player knows of the villagers, " +
            "the rewards waiting for them in a giver's dialogue (giver, reward, copy), each with a fingerprint (RelationshipManager without " +
            "the village points, NPCKnownInfoLookup, DialogueRewards). The village points (the household's: equal on every game) with the " +
            "act and the round's counts and log. The unlocks (the household's): " +
            "how many keys, the unprocessed requests, a fingerprint (equal on two games = the same unlocks) and the unlock round's " +
            "counts and log. On the host also every other player's record (their clubs, missions and tutorials as their game last " +
            "sent them, with the same fingerprints, relationships included). A client says whether its own have been put in place of the host's. " +
            "unlocks: also list the unlocked keys containing this text (\"*\" for all). tutorials: also list the tutorials not done. Read only.",
            (Func<string, string>)ProgressTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"unlocks\": {\"type\": \"string\", \"description\": \"List the unlocked keys containing this text (\\\"*\\\" for all).\"}, " +
            "\"tutorials\": {\"type\": \"boolean\", \"description\": \"Also list the tutorials not done, with their steps.\"}}}",
            readOnly: true);

        Add(addTool, "test_club_mission",
            "TEST AID (A-11): claim a club mission from this game's board, as the mission board's Claim does " +
            "(ClubMissionController.ClaimMission; the game's own limit of claimed missions applies). club: gardening, fishing, cooking " +
            "or foraging; index: which of the board's missions (default 0; multiplayer_progress lists the board's count). Each player's " +
            "missions are their own: in a shared world a client's reach its record on the host with its next inventory message.",
            (Func<string, string>)TestClubMissionTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"club\": {\"type\": \"string\", \"enum\": [\"gardening\", \"fishing\", \"cooking\", \"foraging\"]}, " +
            "\"index\": {\"type\": \"number\", \"description\": \"The board's mission (default 0).\"}}, \"required\": [\"club\"]}");
    }

    private static string TestClubMissionTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (!Singleton<ClubManager>.TryGetInstance(out ClubManager clubs) || clubs == null || clubs.ClubMissionController == null)
        {
            throw new InvalidOperationException("no world loaded (no ClubManager)");
        }

        string name = (Str(args, "club") ?? "").Trim().ToLowerInvariant();
        ClubManager.Club club = clubs.m_SessionData.Keys.FirstOrDefault(c => c.ToString().ToLowerInvariant().StartsWith(name));
        if (string.IsNullOrEmpty(name) || !clubs.m_SessionData.ContainsKey(club))
        {
            throw new ArgumentException("club: gardening, fishing, cooking or foraging");
        }

        int index = args["index"] != null ? (int)args["index"] : 0;
        IReadOnlyList<IClubMission> board = clubs.ClubMissionController.GetMissions(club);
        if (board == null || index < 0 || index >= board.Count)
        {
            throw new InvalidOperationException($"the {PlayerProgress.ClubName(club)} board has {board?.Count ?? 0} mission(s); no index {index}");
        }

        IClubMission mission = board[index];
        bool claimed = clubs.ClubMissionController.ClaimMission(mission, club);
        return Json(new
        {
            claimed,
            club = PlayerProgress.ClubName(club),
            type = mission.MissionTypeKey,
            id = mission.MissionID,
            status = mission.MissionStatus.ToString(),
            done = mission.CurrentCompleteRequirements,
            total = mission.TotalRequirements,
            note = claimed ? null : $"refused: {clubs.ClubMissionController.m_ClaimedMissions.Count} claimed already (at most {clubs.ClubMissionController.MaxClaimedMissions})",
        });
    }

    private static string ProgressTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (!Singleton<ClubManager>.TryGetInstance(out ClubManager clubs) || clubs == null)
        {
            throw new InvalidOperationException("no world loaded (no ClubManager)");
        }

        bool inRoom = WorldActionService.InSharedWorld;
        bool host = WorldActionService.LocalIsHost;
        PlayerProgress own = PlayerProgress.FromGame();
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;

        return Json(new
        {
            role = !inRoom ? "offline or alone" : host ? "host" : "client",
            ownInPlace = host || !inRoom ? null : (object)new
            {
                applied = PlayerProgress.AppliedKeys.ToList(),
                all = PlayerProgress.AllApplied,
                read = PlayerProgress.Keys.Where(PlayerProgress.HasRead).ToList(),
            },
            fingerprint = own?.Fingerprint(),
            clubsFingerprint = own?.Fingerprint(PlayerProgress.ClubsKey),
            missionsFingerprint = own?.Fingerprint(PlayerProgress.MissionsKey),
            tutorialsFingerprint = own?.Fingerprint(PlayerProgress.TutorialsKey),
            journal = own?.Get(PlayerProgress.JournalKey) is PlayerProgress.Block journal
                ? new { items = PlayerProgress.JournalItems(journal), fingerprint = own.Fingerprint(PlayerProgress.JournalKey), summary = PlayerProgress.Summary(PlayerProgress.JournalKey) }
                : null,
            changesNoted = PlayerProgress.Changes,
            clubsFeatureUnlocked = clubs.IsFeatureUnlocked,
            clubs = clubs.m_SessionData.Values.Select(c => new
            {
                club = PlayerProgress.ClubName(c.ClubID),
                level = c.CurrentLevel,
                xp = c.CurrentXP,
                maxLevel = c.LevelingHandler.MaxLevel,
            }).ToList(),
            missions = MissionsReport(clubs.ClubMissionController),
            tutorials = TutorialsReport(Bool(args, "tutorials")),
            relationships = own != null ? PlayerRelationships.Describe(own) : null,
            villagePoints = VillagePointsReport(),
            unlocks = UnlocksReport(Str(args, "unlocks")),
            records = host && players != null
                ? players.AllPlayerData.Where(d => d != null && !NetworkPlayerSaveDataManager.IsLocalUser(d.UserID)).Select(d => new
                {
                    userId = d.UserID,
                    name = WorldActionService.PlayerByUserId(d.UserID)?.Name,
                    here = d.Player != null,
                    hasProgress = d.HasProgress,
                    progress = d.HasProgress ? d.Progress.Describe() : null,
                }).ToList()
                : null,
        });
    }

    private static object MissionsReport(ClubMissionController missions)
    {
        if (missions == null)
        {
            return null;
        }

        return new
        {
            boardDate = missions.m_LastRefreshDate,
            board = missions.m_MissionHandlers.ToDictionary(h => PlayerProgress.ClubName(h.ClubID), h => h.AvailableMissions.Count),
            claimed = missions.m_ClaimedMissions.Select(m => new
            {
                club = PlayerProgress.ClubName(m.Club),
                type = m.MissionTypeKey,
                id = m.MissionID,
                status = m.MissionStatus.ToString(),
                done = m.CurrentCompleteRequirements,
                total = m.TotalRequirements,
            }).ToList(),
        };
    }

    private static object TutorialsReport(bool listOpen)
    {
        if (!Singleton<TutorialManager>.TryGetInstance(out TutorialManager manager) || manager == null || manager.Tutorials?.All == null)
        {
            return null;
        }

        IReadOnlyList<Tutorial> all = manager.Tutorials.All;
        int steps = all.Sum(t => t.Steps.Count);
        int active = all.Sum(t => t.ActiveSteps.Count);
        return new
        {
            total = all.Count,
            done = all.Count(t => !t.IsActive),
            steps,
            stepsNotSeen = active,
            skipping = manager.Tutorials.m_IsSkippingTutorials,
            stepsShownThisSession = PlayerProgress.TutorialStepsShown,
            shown = PlayerProgress.TutorialsShown.ToList(),
            notDone = listOpen
                ? all.Where(t => t.IsActive).Select(t => new { name = t.TutorialName ?? t.m_EditorName, category = t.TutorialCategory?.name, stepsNotSeen = t.ActiveSteps.Count, steps = t.Steps.Count }).ToList()
                : null,
        };
    }

    private static object UnlocksReport(string filter)
    {
        if (!Singleton<UnlockManager>.TryGetInstance(out UnlockManager unlocks) || unlocks == null)
        {
            return null;
        }

        List<string> keys = unlocks.m_UnlockedStrings.OrderBy(k => k, StringComparer.Ordinal).ToList();
        ulong hash = 14695981039346656037;
        foreach (string key in keys)
        {
            foreach (char c in key)
            {
                hash = (hash ^ c) * 1099511628211;
            }

            hash = (hash ^ '\n') * 1099511628211;
        }

        return new
        {
            count = keys.Count,
            fingerprint = (hash & 0xffffffffffff).ToString("x12"),
            unprocessed = unlocks.m_UnprocessedUnlockRequests.Select(u => u.UnlockString).ToList(),
            keys = string.IsNullOrEmpty(filter) ? null : keys.Where(k => filter == "*" || k.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList(),
            round = UnlocksRoundReport(),
        };
    }

    private static object VillagePointsReport()
    {
        RelationshipManager manager = PlayerRelationships.Relationships;
        if (manager == null)
        {
            return null;
        }

        RelationshipManager.VillagePointGate gate = manager.CurrentActGate;
        return new
        {
            points = manager.VillagePoints,
            act = gate.Act,
            actGate = gate.VillagePointsToCompleteAct,
            round = VillagePointsRoundReport(),
        };
    }

    /// <summary>The village points round (A-03), for multiplayer_progress and multiplayer_status worldActions.</summary>
    private static object VillagePointsRoundReport() => new
    {
        points = VillageSync.PointsHere,
        earnedHere = VillageSync.EarnedHere,
        toldTheHost = VillageSync.Told,
        answered = VillagePointsHandler.Answered,
        refused = VillagePointsHandler.RefusedHere,
        announcedAsHost = VillagePointsHandler.AnnouncedHere,
        addedForClients = VillagePointsHandler.AddedForOthers,
        takenFromOthers = VillageSync.TakenFromOthers,
        ownCorrectedToTheHosts = VillageSync.Corrected,
        log = VillageSync.Log.ToList(),
    };

    /// <summary>The unlock round (A-11), for multiplayer_progress and multiplayer_status worldActions.</summary>
    private static object UnlocksRoundReport() => new
    {
        unlockedHere = UnlockSync.UnlockedHere,
        alreadyUnlockedHere = UnlockSync.AlreadyUnlockedHere,
        notShared = UnlockSync.NotShared,
        toldTheHost = UnlockSync.Told,
        answered = UnlockHandler.Answered,
        refused = UnlockHandler.RefusedHere,
        announcedAsHost = UnlockHandler.AnnouncedHere,
        repeatedForClients = UnlockHandler.DecidedForOthers,
        repeatedFromOthers = UnlockSync.RepeatedFromOthers,
        alreadyHadFromOthers = UnlockSync.AlreadyHadFromOthers,
        itemsMadeUnderTheSameIds = UnlockSync.ItemsAligned,
        itemsMisaligned = UnlockSync.ItemsMisaligned,
        log = UnlockSync.Log.ToList(),
    };
}
