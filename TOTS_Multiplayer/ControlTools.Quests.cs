using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Articy.Tots;
using Articy.Unity;
using Articy.Unity.Interfaces;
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
            "\"cutscenes\": {\"type\": \"boolean\", \"description\": \"Also list the story's quest cutscenes in the loaded scenes (QuestCutscene with a timeline: its quest's technical name and state, the timeline, its length, whether it warps the player and can be skipped).\"}, " +
            "\"scripts\": {\"type\": \"boolean\", \"description\": \"Also list every Articy script (condition and instruction nodes, quest elements' pins) that reads or changes the local player's own state (items, coins, tool in hand, clubs, friendship, waiting rewards, mail), whether it is inside a dialogue (run by the talker's game) or in the quest flow (run by the host's QuestManager), and whether this game's QuestManager has evaluated it.\"}, " +
            "\"steps\": {\"type\": \"boolean\", \"description\": \"Also list the story steps that count (each StaticStreamingIntCounter beside a known quest's behaviour: quest, state, index, count, behaviours, scene), the story barks that complete their step when heard to the end, and the steps the clock does (QuestWaitNextDay: the day it started, the days to wait, who started it).\"}, " +
            "\"questItems\": {\"type\": \"boolean\", \"description\": \"Also list the household's quest items (the game's Quest inventory, by item ID and type) and every item cost of the story (QuestCostsDatabase: id, kind, item or trait, count, and whether it is taken from the Quest inventory or the backpack).\"}, " +
            "\"letters\": {\"type\": \"boolean\", \"description\": \"Also list the story's letter steps (A-18a: every QuestBehaviourSendMail in the loaded scenes: quest, state, the letter's id, title key, instant or next morning, reward, how often the household has sent it, activities, scene). The tale letter round (copies, records, the host's ledger, log) is always in round.taleLetters.\"}}}",
            readOnly: true);

        Add(addTool, "test_tale_letter",
            "TEST AID (A-18a): send this game's player a letter as a story step does (MailManager.QueueGenericMail inside the step's " +
            "sending; a reward letter queues its reward), then share it as a tale letter: a client tells the host; the host gives every " +
            "other player a copy (in their mailbox or their record), without the gift's points or household items. mail: a letter id " +
            "from debug_mail_list, e.g. Mail_HHI_Intro_Hobs_1, or Mail_Relationship_Reward_Delph for one with a gift. Changes the save.",
            (Func<string, string>)TestTaleLetterTool,
            "{\"type\": \"object\", \"properties\": {\"mail\": {\"type\": \"string\", \"description\": \"The letter's id.\"}}, \"required\": [\"mail\"]}");

        Add(addTool, "test_story_reward",
            "TEST AID (A-18b): give this game's player a reward as a story script does (ArticyScriptManager.InternalAwardReward, " +
            "outside any quest change), so the recipes it gives are shared as the story's: every other player who lacks one gets it. " +
            "reward: a reward key (debug_rewards), e.g. Reward_MTV_Completion_Fishing; giver: an NPC id for its friendship points. " +
            "Changes the save. Answers worldActions.toolsAndRecipes.",
            (Func<string, string>)TestStoryRewardTool,
            "{\"type\": \"object\", \"properties\": {\"reward\": {\"type\": \"string\"}, \"giver\": {\"type\": \"string\"}}, \"required\": [\"reward\"]}");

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

        Add(addTool, "test_quest_cost",
            "TEST AID (A-01): one of the story's item costs on this game, as the story's scripts run it (ArticyScriptManager): check " +
            "(CheckCostRequirementInInventory), take (TryRemoveCostRequirementFromInventory: a dialogue's hand-in script, the items " +
            "destroyed) or swap (TryReplaceCostWithRewardInInventory: the story's swap of a quest item for a reward). cost: the cost's " +
            "id (multiplayer_quests {questItems: true} lists them); reward: for swap. Answers the call's result and this game's Quest " +
            "inventory before and after; a change of the Quest inventory is told to the room (multiplayer_quests' round.questItems).",
            (Func<string, string>)TestQuestCostTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"op\": {\"type\": \"string\", \"enum\": [\"check\", \"take\", \"swap\"]}, " +
            "\"cost\": {\"type\": \"string\", \"description\": \"The cost's id, e.g. Cost_LOP1_PackageForRollo.\"}, " +
            "\"reward\": {\"type\": \"string\", \"description\": \"For swap: the reward's key, e.g. Reward_HHI_Completion_Fork.\"}}, \"required\": [\"op\", \"cost\"]}");
    }

    private static string TestQuestCostTool(string argsJson)
    {
        JObject args = Args(argsJson);
        WW.ArticyScriptManager scripts = WW.ArticyScriptManager.Instance ?? throw new InvalidOperationException("no ArticyScriptManager (no world loaded)");
        if (!TotS.Inventory.InventoryManager.TryGetInstance(out TotS.Inventory.InventoryManager inventories) || inventories?.Quest == null)
        {
            throw new InvalidOperationException("no world loaded (no InventoryManager)");
        }

        string cost = Str(args, "cost") ?? throw new ArgumentException("cost is required");
        List<string> Quest() => inventories.Quest.Items.Where(i => i != null).Select(i => $"{(ulong)i.ID} {i.ItemType?.name}").ToList();
        List<string> before = Quest();
        bool forecast = scripts.IsCalledInForecast;
        scripts.IsCalledInForecast = false;
        bool result;
        string op = (Str(args, "op") ?? "").ToLowerInvariant();
        try
        {
            switch (op)
            {
                case "check":
                    result = scripts.CheckCostRequirementInInventory(cost);
                    break;
                case "take":
                    result = scripts.TryRemoveCostRequirementFromInventory(cost);
                    break;
                case "swap":
                    result = scripts.TryReplaceCostWithRewardInInventory(cost, Str(args, "reward") ?? throw new ArgumentException("reward is required for swap"));
                    break;
                default:
                    throw new ArgumentException("op must be check, take or swap");
            }
        }
        finally
        {
            scripts.IsCalledInForecast = forecast;
        }

        return Json(new { op, cost, result, questBefore = before, questAfter = Quest(), questItems = Multiplayer.QuestItems.Report() });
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
            scripts = Bool(args, "scripts") ? PlayerScripts(quests) : null,
            questItems = Bool(args, "questItems") ? QuestItemsReport() : null,
            steps = Bool(args, "steps") ? StepsReport(quests) : null,
            letters = Bool(args, "letters") ? TaleLetters.StoryLetters() : null,
            round = QuestSync.Report(),
            taleLetters = TaleLettersReport(),
        });
    }

    /// <summary>The tale letter round (A-18a), for multiplayer_quests and multiplayer_status worldActions.</summary>
    private static object TaleLettersReport() => new
    {
        sentHere = TaleLetters.SentHere,
        toldTheHost = TaleLetters.ToldHost,
        answered = TaleLetterHandler.Answered,
        refused = TaleLetterHandler.RefusedHere,
        sharedAsHost = TaleLetters.SharedAsHost,
        copiesPutInHere = TaleLetters.CopiesHere,
        alreadyHere = TaleLetters.AlreadyHere,
        held = TaleLetters.HeldCount,
        addedToRecords = TaleLetters.AddedToRecords,
        overlaidOnMessages = TaleLetters.Overlaid,
        deliveredToAwayPlayers = TaleLetters.DeliveredAway,
        ledger = TaleLetters.LedgerReport().ToList(),
        last = TaleLetters.LastLetter,
        log = TaleLetters.Log.ToList(),
    };

    /// <summary>Each player's own tools and recipes (A-18b), for multiplayer_status worldActions.</summary>
    private static object ToolsAndRecipesReport() => new
    {
        toolsMadeAtJoins = OwnToolsAndRecipes.ToolsMade,
        recipesCopiedAtJoins = OwnToolsAndRecipes.RecipesCopied,
        lastCatchUp = OwnToolsAndRecipes.LastCatchUp,
        storyRecipesShared = OwnToolsAndRecipes.StoryRecipesShared,
        storyRecipesTaken = OwnToolsAndRecipes.StoryRecipesTaken,
        storyRecipesKnownAlready = OwnToolsAndRecipes.StoryRecipesAlreadyKnown,
        announcedAsHost = StoryRecipeHandler.AnnouncedHere,
        answered = StoryRecipeHandler.Answered,
        refused = StoryRecipeHandler.RefusedHere,
        storyRecipeTypes = OwnToolsAndRecipes.StoryRecipeTypes().Select(t => t.name).OrderBy(n => n).ToList(),
        log = OwnToolsAndRecipes.Log.ToList(),
    };

    private static string TestStoryRewardTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string reward = Str(args, "reward") ?? throw new ArgumentException("reward is required");
        WW.ArticyScriptManager scripts = WW.ArticyScriptManager.Instance ?? throw new InvalidOperationException("no ArticyScriptManager (no world loaded)");
        if (TotS.RewardsManager.Instance.GetReward(reward) == null)
        {
            throw new ArgumentException($"no reward {reward} (debug_rewards)");
        }

        scripts.InternalAwardReward(reward, Str(args, "giver") ?? "", Str(args, "giver") ?? "", true);
        return Json(new { reward, toolsAndRecipes = ToolsAndRecipesReport() });
    }

    private static string TestTaleLetterTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string mail = Str(args, "mail") ?? throw new ArgumentException("mail is required");
        TotS.Mail.MailManager manager = TotS.Mail.MailManager.Instance ?? throw new InvalidOperationException("no world loaded (no MailManager)");
        if (manager.m_MailDatabase?.GetEntry(mail) == null)
        {
            throw new ArgumentException($"no letter {mail} in the mail database (debug_mail_list)");
        }

        TaleLetters.Before before = TaleLetters.BeforeSend(null) ?? throw new InvalidOperationException("the mailbox is not ready");
        before.Step = "test_tale_letter";
        manager.QueueGenericMail(mail);
        TaleLetters.AfterSend(before);
        return Json(new { mail, mailbox = PlayerMail.FromGame()?.Describe(), taleLetters = TaleLettersReport() });
    }

    private static readonly System.Text.RegularExpressions.Regex s_PlayerReads = new System.Text.RegularExpressions.Regex(
        @"\b(HasCurrency|IsPlayerHolding\w*|TryFindItem|IsAny\w+InBackpack|PlayerHasUnreadMail|SharedMeal\w*Waiting|SleepMailWaiting|Get\w*ClubLevel|" +
        @"Check\w*Cost\w*|Check\w*Requirement\w*|TryRemove\w*|TryReplaceCost\w*|CurrentRelationship\w*|IsRelationshipLevel\w*|UnclaimedRewards\w*|" +
        @"CanAwardReward\w*|CheckAnyReward\w*|IsPlayerTracking\w*|NumberOfInventories\w*|RewardContains\w*|RewardItemsContain\w*|CheckChosenRewardItem|" +
        @"GetCost\w*|GetQuestCost\w*|SetRelationship\w*|IncreaseRelationship\w*)\s*\(");

    /// <summary>The active steps this game counts, the story barks that complete a step, and the steps the clock does (A-01).</summary>
    private static object StepsReport(QuestManager quests)
    {
        List<object> counters = new List<object>();
        List<object> barks = new List<object>();
        List<object> waits = new List<object>();
        foreach (QuestManager.Quest quest in quests.m_Quests.Values.Where(q => q != null).OrderBy(q => q.ID))
        {
            if (quest.ArticyObject is IObjectWithFeatureQuestBarks withBarks)
            {
                var feature = withBarks.GetFeatureQuestBarks();
                if (feature != null && !feature.AllowImmediateReuse)
                {
                    barks.Add(new { quest = QuestSync.Name(quest), id = quest.ID.ToString("X"), state = quest.State.ToString(), barksToPlay = feature.NumberOfBarksToPlay });
                }
            }

            foreach (QuestBehaviour behaviour in quest.m_Clients?.OfType<QuestBehaviour>() ?? Enumerable.Empty<QuestBehaviour>())
            {
                if (behaviour == null)
                {
                    continue;
                }

                StaticStreamingIntCounter[] found = behaviour.GetComponents<StaticStreamingIntCounter>();
                for (int i = 0; i < found.Length; i++)
                {
                    counters.Add(new
                    {
                        quest = QuestSync.Name(quest),
                        name = quest.Name,
                        id = quest.ID.ToString("X"),
                        state = quest.State.ToString(),
                        index = i,
                        count = found[i].GetCount(),
                        behaviours = behaviour.GetComponents<QuestCustomBehaviourBase>().Select(b => b.GetType().Name).ToList(),
                        scene = behaviour.gameObject.scene.name,
                    });
                }

                foreach (QuestWaitNextDay wait in behaviour.GetComponents<QuestWaitNextDay>())
                {
                    waits.Add(new
                    {
                        quest = QuestSync.Name(quest),
                        name = quest.Name,
                        id = quest.ID.ToString("X"),
                        state = quest.State.ToString(),
                        activatedDay = wait.m_Data?.ActivatedDay,
                        waitDays = wait.m_WaitDays,
                        startedBy = QuestSync.ActorOf(quest.ID),
                        sharedMealDay = wait.GetComponent<QuestBehaviourWaitForSharedMealDay>() != null,
                        scene = behaviour.gameObject.scene.name,
                    });
                }
            }
        }

        // Every story bark in the database that completes its step when heard to the end (reached or not)
        List<string> barksInStory = ArticyDatabase.GetAllOfType<ArticyObject>()
            .Where(o => o is IObjectWithFeatureQuestBarks q && q.GetFeatureQuestBarks() is var f && f != null && !f.AllowImmediateReuse)
            .Select(o => $"{o.TechnicalName} ({((IObjectWithFeatureQuestBarks)o).GetFeatureQuestBarks().NumberOfBarksToPlay} barks)")
            .ToList();
        return new { counters, barks = barks.Take(80).ToList(), barksKnown = barks.Count, barksInStory, waits };
    }

    /// <summary>The household's quest items (the game's Quest inventory) and the story's item costs, and where each cost is taken from.</summary>
    private static object QuestItemsReport()
    {
        TotS.Inventory.InventoryManager inventories = TotS.Inventory.InventoryManager.TryGetInstance(out TotS.Inventory.InventoryManager m) ? m : null;
        List<object> costs = new List<object>();
        int fromQuest = 0;
        if (Singleton<QuestCostsManager>.TryGetInstance(out QuestCostsManager costManager) && costManager?.m_Database != null)
        {
            foreach (TotS.Data.QuestCostsDatabase.QuestCostsDatabaseEntry entry in costManager.m_Database.Entries)
            {
                if (entry == null || entry.UniversalItem == null && entry.ItemTrait == null)
                {
                    continue;
                }

                TotS.Items.StorageAspect storage = entry.UniversalItem?.GetAspect<TotS.Items.StorageAspect>();
                bool quest = storage != null && storage.ValidInventories.Contains("Quest");
                fromQuest += quest ? 1 : 0;
                costs.Add(new
                {
                    id = entry.QuestBehaviourID,
                    type = entry.BehaviorType.ToString(),
                    item = entry.UniversalItem?.name,
                    trait = entry.ItemTrait?.name,
                    count = entry.ItemCount,
                    from = quest ? "Quest" : "Backpack",
                    defaultInventory = storage?.DefaultInventory,
                });
            }
        }

        return new
        {
            questInventory = inventories?.Quest?.Items.Where(i => i != null).Select(i => new { id = ((ulong)i.ID).ToString(), type = i.ItemType?.name }).ToList<object>(),
            costsFromQuestInventory = fromQuest,
            costs,
        };
    }

    /// <summary>The Articy scripts that read or change the local player's own state, and where each runs (A-01).</summary>
    private static object PlayerScripts(QuestManager quests)
    {
        List<object> inFlow = new List<object>();
        Dictionary<string, int> byMethodFlow = new Dictionary<string, int>();
        Dictionary<string, int> byMethodDialogue = new Dictionary<string, int>();
        int scanned = 0;
        int matched = 0;

        bool InDialogue(ArticyObject obj, out ArticyObject container)
        {
            container = obj?.Parent;
            for (ArticyObject p = obj?.Parent; p != null; p = p.Parent)
            {
                if (p is Articy.Tots.Dialogue)
                {
                    container = p;
                    return true;
                }
            }

            return false;
        }

        void Consider(ArticyObject owner, string kind, string script, ulong id, bool evaluated)
        {
            scanned++;
            if (string.IsNullOrEmpty(script))
            {
                return;
            }

            List<string> methods = s_PlayerReads.Matches(script).Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
            if (methods.Count == 0)
            {
                return;
            }

            matched++;

            // A node or a pin inside a dialogue is the dialogue player's (the talker's game); one in a quest flow (a dialogue node's
            // own pins included) is the QuestManager's pump
            bool dialogue = InDialogue(owner, out ArticyObject container);
            if (kind == "inputPin" || kind == "outputPin")
            {
                container = owner;
            }

            foreach (string m in methods)
            {
                Dictionary<string, int> table = dialogue ? byMethodDialogue : byMethodFlow;
                table[m] = table.TryGetValue(m, out int n) ? n + 1 : 1;
            }

            if (dialogue)
            {
                return; // counted; only the quest flow's are listed
            }

            inFlow.Add(new
            {
                id = id.ToString("X"),
                kind,
                inDialogue = dialogue,
                container = container?.TechnicalName,
                containerType = container?.GetType().Name,
                containerIsQuest = container is IObjectWithFeatureQuestElement,
                evaluatedHere = evaluated,
                script = script.Length > 300 ? script.Substring(0, 300) + "..." : script,
            });
        }

        foreach (Articy.Tots.Condition condition in ArticyDatabase.GetAllOfType<Articy.Tots.Condition>())
        {
            Consider(condition, "condition", condition.Expression?.RawScript, condition.Id, quests.m_Conditions.ContainsKey(condition.Id));
        }

        foreach (Articy.Tots.Instruction instruction in ArticyDatabase.GetAllOfType<Articy.Tots.Instruction>())
        {
            Consider(instruction, "instruction", instruction.Expression?.RawScript, instruction.Id, quests.m_Instructions.ContainsKey(instruction.Id));
        }

        foreach (ArticyObject element in ArticyDatabase.GetAllOfType<ArticyObject>())
        {
            if (element is Articy.Tots.DialogueFragment)
            {
                continue; // a fragment's pins are the dialogue player's
            }

            if (element is IInputPinsOwner inputs && inputs.GetInputPins() is List<IInputPin> ins)
            {
                foreach (Articy.Tots.InputPin pin in ins.OfType<Articy.Tots.InputPin>())
                {
                    Consider(element, "inputPin", pin.Text?.RawScript, pin.Id, false);
                }
            }

            if (element is IOutputPinsOwner outputs && outputs.GetOutputPins() is List<IOutputPin> outs)
            {
                foreach (Articy.Tots.OutputPin pin in outs.OfType<Articy.Tots.OutputPin>())
                {
                    Consider(element, "outputPin", pin.Text?.RawScript, pin.Id, false);
                }
            }
        }

        return new
        {
            scanned,
            matched,
            inQuestFlow = byMethodFlow.OrderByDescending(p => p.Value).ToDictionary(p => p.Key, p => p.Value),
            inDialogues = byMethodDialogue.OrderByDescending(p => p.Value).ToDictionary(p => p.Key, p => p.Value),
            questFlowScripts = inFlow,
        };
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
