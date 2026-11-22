using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Articy.Unity;
using Newtonsoft.Json.Linq;
using TotS;
using TotS.Quests;

namespace Multiplayer;

/// <summary>Quests and the story (A-01): multiplayer_quests and multiplayer_test_quest, and the status's <c>worldActions.quests</c>.</summary>
internal static partial class ControlTools
{
    private static void RegisterQuests(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "quests",
            "Quests and the story (A-01): the host's story is everyone's. This game's story: a fingerprint (every quest not idle with its " +
            "output pins, and every shared Articy global; equal on two games = the same story), how many quests are active, complete and " +
            "cancelled, the active quests if asked (active: true; id, technical name, display name, type), the shared globals that are set, and the quest round's counts and log (a client's " +
            "requests, the host's change lists, rewards passed on, fingerprint mismatches and whole-story transfers). filter: also list " +
            "every quest not idle whose technical or display name contains this text. Read only.",
            (Func<string, string>)QuestsTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"filter\": {\"type\": \"string\", \"description\": \"List every quest not idle whose technical or display name contains this text.\"}, " +
            "\"active\": {\"type\": \"boolean\", \"description\": \"Also list every active quest (default false: about 90 in a mid-game save).\"}, " +
            "\"cutscenes\": {\"type\": \"boolean\", \"description\": \"Also list the story's quest cutscenes in the loaded scenes (QuestCutscene with a timeline: its quest's technical name and state, the timeline, its length, whether it warps the player and can be skipped).\"}}}",
            readOnly: true);

        Add(addTool, "test_quest",
            "TEST AID (A-01): start, complete, reset or cancel a quest on this game as the game's own code would (IQuest.StartQuest, " +
            "CompleteQuest(pin), ResetQuest, Cancel). On a client in a shared world the game's call asks the host, which does it and tells " +
            "everyone; on the host (or outside a shared world) it is done here. quest: technical name or id (hex, as multiplayer_quests " +
            "lists it). Answers the quest's state here right after the call.",
            (Func<string, string>)TestQuestTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"op\": {\"type\": \"string\", \"enum\": [\"start\", \"complete\", \"reset\", \"cancel\"]}, " +
            "\"quest\": {\"type\": \"string\", \"description\": \"Technical name or hex id.\"}, " +
            "\"pin\": {\"type\": \"number\", \"description\": \"For complete: the output pin's index (default 0).\"}}, \"required\": [\"op\", \"quest\"]}");
    }

    private static string QuestsTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (!Singleton<QuestManager>.TryGetInstance(out QuestManager quests) || quests == null)
        {
            throw new InvalidOperationException("no world loaded (no QuestManager)");
        }

        string filter = Str(args, "filter");
        List<QuestManager.Quest> all = quests.m_Quests.Values.Where(q => q != null).ToList();
        object Describe(QuestManager.Quest q) => new
        {
            id = q.ID.ToString("X"),
            technicalName = q.ArticyObject?.TechnicalName,
            name = q.Name,
            state = q.State.ToString(),
            type = q.ArticyObject?.GetType().Name,
            pins = q.IsComplete && q.CompletePins != null ? q.CompletePins.Select(p => p.ToString("X")).ToList() : null,
        };

        BaseGlobalVariables globals = ArticyDatabase.DefaultGlobalVariables;
        return Json(new
        {
            fingerprint = QuestSync.Fingerprint(quests).ToString("X16"),
            ftueComplete = quests.IsFTUEComplete,
            counts = new
            {
                known = all.Count,
                active = all.Count(q => q.IsActive),
                complete = all.Count(q => q.IsComplete),
                cancelled = all.Count(q => q.IsCancelled),
            },
            active = Bool(args, "active") ? all.Where(q => q.IsActive).OrderBy(q => q.ID).Select(Describe).ToList() : null,
            matching = string.IsNullOrEmpty(filter)
                ? null
                : all.Where(q => !q.IsIdle && ((q.ArticyObject?.TechnicalName ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                               (q.Name ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                    .OrderBy(q => q.ID).Select(Describe).Take(200).ToList(),
            globals = globals?.Variables.Where(v => QuestSync.IsShared(v.Key) && v.Value is bool b ? b : v.Value is int n ? n != 0 : QuestSync.IsShared(v.Key) && v.Value is string s && s.Length > 0)
                .OrderBy(v => v.Key, StringComparer.Ordinal).ToDictionary(v => v.Key, v => v.Value),
            cutscenes = Bool(args, "cutscenes")
                ? UnityEngine.Object.FindObjectsOfType<QuestCutscene>(true).Where(c => c != null && c.m_Director != null && !(c is QuestCutsceneTimelineListener))
                    .Select(c => new
                    {
                        quest = c.m_Quest?.ArticyObject?.TechnicalName,
                        questName = c.m_Quest?.Quest?.Name,
                        state = c.m_Quest?.Quest?.State.ToString(),
                        timeline = c.m_Director.name,
                        seconds = Math.Round(c.m_Director.duration, 1),
                        warps = c.m_TeleportPlayerBeforeStartingCutscene && c.m_TeleportDestination != null,
                        skippable = c.m_AllowCutsceneToBeSkipped,
                        enabled = c.isActiveAndEnabled,
                    }).OrderBy(c => c.quest).ToList<object>()
                : null,
            round = QuestSync.Report(),
        });
    }

    private static string TestQuestTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (!Singleton<QuestManager>.TryGetInstance(out QuestManager quests) || quests == null)
        {
            throw new InvalidOperationException("no world loaded (no QuestManager)");
        }

        string key = Str(args, "quest") ?? throw new ArgumentException("quest is required");
        ArticyObject articy = ArticyDatabase.GetObject(key);
        if (articy == null && ulong.TryParse(key.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? key.Substring(2) : key, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out ulong id))
        {
            articy = ArticyDatabase.GetObject(id);
        }

        if (articy == null)
        {
            throw new ArgumentException($"no Articy object '{key}'");
        }

        IQuest quest = quests.GetQuest(articy.Id) ?? throw new ArgumentException($"'{key}' is not a quest");
        string before = quest.State.ToString();
        string op = (Str(args, "op") ?? "").ToLowerInvariant();
        switch (op)
        {
            case "start":
                quest.StartQuest();
                break;
            case "complete":
                quest.CompleteQuest(Int(args, "pin") ?? 0);
                break;
            case "reset":
                quest.ResetQuest();
                break;
            case "cancel":
                ((QuestManager.Quest)quest).Cancel();
                break;
            default:
                throw new ArgumentException("op must be start, complete, reset or cancel");
        }

        return Json(new
        {
            quest = articy.TechnicalName,
            id = articy.Id.ToString("X"),
            before,
            after = quest.State.ToString(),
            following = QuestSync.Following,
            note = QuestSync.Following ? "a client: asked the host; the change arrives with its answer" : "done here",
        });
    }
}
