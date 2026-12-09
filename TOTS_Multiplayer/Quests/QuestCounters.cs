using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RealtimeService;
using TotS;
using TotS.Quests;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A story step's counter is the household's (backlog A-01): "catch three fish", "pick three mushrooms", "acquire three
/// windfall wood", "cook four Bywater dishes"... count every player's actions, as the story's steps do (any player's step
/// counts). The game keeps each such count in a <c>StaticStreamingIntCounter</c> beside the step's quest behaviour (the
/// scene's streamed state), and each game's behaviour counts only what its own player does (its catches, its picks, its
/// inventories).
/// <list type="bullet">
/// <item><b>The host's counter is the total.</b> A change the host's game counts (its own player's action) is told to everyone
/// with the step's changes (<see cref="QuestSync.RecordCounter"/>); a change a client's game counts is told to the host as the
/// amount (<see cref="QuestSync.TellCounter"/>), which adds it and tells everyone the total. Every game sets its counter to
/// the host's total and updates the quest tracker's count.</item>
/// <item>A game that repeats another player's action (deciding their request, applying a result:
/// <see cref="WorldActionService.ApplyingOthers"/>) counts nothing then, so an action is counted once, on its player's game
/// (the host repeating a client's planting, a purchase into the storage on every game).</item>
/// <item>The step completes as the game's behaviour has it, on the game whose count reaches the cost (asked of the host as
/// any step is); when a told change brings the host's total there, the host completes it as that player.</item>
/// </list>
/// </summary>
public static class QuestCounters
{
    // This mod sets a counter itself (the host's total here, or a client's told change on the host): not told again
    private static int s_Direct;

    public static int Skipped { get; private set; }
    public static string Last { get; private set; } = "";

    // The quest behaviours that count to a story cost (one counter each): the host completes their step on a told change
    private static readonly HashSet<string> s_SingleCountBehaviours = new HashSet<string>
    {
        nameof(QuestBehaviourCatchSpecificFish), nameof(QuestBehaviourCookSpecificMeals), nameof(QuestBehaviourHarvestPlant),
        nameof(QuestBehaviourPickSpecificForageable), nameof(QuestBehaviourPlaceDecoration), nameof(QuestBehaviourWaterPlants),
        nameof(QuestBehaviourItemAddedToInventory),
    };

    /// <summary>The story step a counter counts for, and which of its game object's counters it is; false for any other counter.</summary>
    private static bool TryIdentify(StaticStreamingIntCounter counter, out QuestManager.Quest quest, out int index)
    {
        quest = null;
        index = -1;
        if (counter == null)
        {
            return false;
        }

        QuestBehaviour behaviour = counter.GetComponent<QuestBehaviour>() ?? counter.GetComponent<QuestCustomBehaviourBase>()?.Quest;
        if (behaviour == null || !(behaviour.Quest is QuestManager.Quest found))
        {
            return false;
        }

        index = Array.IndexOf(counter.GetComponents<StaticStreamingIntCounter>(), counter);
        quest = found;
        return index >= 0;
    }

    /// <summary>A quest's counter on this game, by the step and its index, or null (its scene is not loaded here).</summary>
    private static StaticStreamingIntCounter Find(QuestManager.Quest quest, int index)
    {
        if (quest?.m_Clients == null || index < 0)
        {
            return null;
        }

        foreach (QuestBehaviour behaviour in quest.m_Clients.OfType<QuestBehaviour>())
        {
            if (behaviour == null)
            {
                continue;
            }

            StaticStreamingIntCounter[] counters = behaviour.GetComponents<StaticStreamingIntCounter>();
            if (index < counters.Length)
            {
                return counters[index];
            }
        }

        return null;
    }

    // ------------------------------------------------------------------ the game's counters (prefix and postfix)

    /// <summary>
    /// Whether a change counted now is another player's: inside the host's quest changes, by the player who caused the change
    /// (this game's player's own, sent from here, counts here); otherwise while this game repeats another player's world action.
    /// </summary>
    private static bool OthersAction => QuestSync.InApply ? QuestSync.Applying : WorldActionService.ApplyingOthers;

    /// <summary>
    /// Prefix of <c>StaticStreamingIntCounter.AddCount</c> / <c>SetCount</c>. False (skipped) while this game repeats another
    /// player's action or applies the host's changes: that action is counted on its player's game.
    /// </summary>
    public static bool Before(StaticStreamingIntCounter counter, out int before)
    {
        before = counter != null ? counter.GetCount() : 0;
        if (s_Direct > 0 || !WorldActionService.InSharedWorld || !OthersAction)
        {
            return true;
        }

        if (!TryIdentify(counter, out QuestManager.Quest quest, out int index) || !quest.IsActive)
        {
            return true;
        }

        Skipped++;
        Last = $"{DateTime.Now:HH:mm:ss} counter {index} of {QuestSync.Name(quest)}: not counted here (another player's action, counted on their game)";
        return false;
    }

    /// <summary>Postfix: the change this game's own player made is the household's (the host records it, a client tells it).</summary>
    public static void After(StaticStreamingIntCounter counter, int before, bool set)
    {
        if (s_Direct > 0 || !WorldActionService.InSharedWorld || OthersAction)
        {
            return;
        }

        if (!TryIdentify(counter, out QuestManager.Quest quest, out int index) || !quest.IsActive)
        {
            return;
        }

        int after = counter.GetCount();
        if (after == before && !set)
        {
            return;
        }

        if (WorldActionService.LocalIsHost)
        {
            QuestSync.RecordCounter(quest, index, after);
            Last = $"{DateTime.Now:HH:mm:ss} counter {index} of {QuestSync.Name(quest)}: {before} -> {after} here, told everyone";
        }
        else
        {
            QuestSync.TellCounter(quest, index, set ? after : after - before, set);
            Last = $"{DateTime.Now:HH:mm:ss} counter {index} of {QuestSync.Name(quest)}: {before} -> {after} here, told the host";
        }
    }

    // ------------------------------------------------------------------ the host takes a client's change

    /// <summary>
    /// The host adds a client's told change to its counter (or sets it), records the total for everyone, and completes the step
    /// as that player when the total reaches the step's cost. Returns a line for the log.
    /// </summary>
    internal static string ApplyTold(QuestManager.Quest quest, int index, int amount, bool set)
    {
        StaticStreamingIntCounter counter = Find(quest, index);
        if (counter == null)
        {
            return "no such counter here (the step's scene is not loaded); not counted";
        }

        int value;
        s_Direct++;
        try
        {
            value = set ? counter.SetCount(amount) : counter.AddCount(amount);
            if (value < 0)
            {
                value = counter.SetCount(0);
            }
        }
        finally
        {
            s_Direct--;
        }

        QuestSync.RecordCounter(quest, index, value);
        RefreshTracking(counter, value);
        string line = $"total {value}";
        if (quest.IsActive && Needed(counter) is int needed && needed > 0 && value >= needed)
        {
            quest.CompleteQuest(0); // inside the request's scope: as the player whose change reached it
            line += $", the step's {needed} reached: completed";
        }

        return line;
    }

    /// <summary>What a single-counter step counts to (its quest cost's count), or null.</summary>
    private static int? Needed(StaticStreamingIntCounter counter)
    {
        if (counter.GetComponents<StaticStreamingIntCounter>().Length != 1 || !Singleton<QuestCostsManager>.TryGetInstance(out QuestCostsManager costs) || costs == null)
        {
            return null;
        }

        foreach (QuestCustomBehaviourBase behaviour in counter.GetComponents<QuestCustomBehaviourBase>())
        {
            if (behaviour == null || !s_SingleCountBehaviours.Contains(behaviour.GetType().Name))
            {
                continue;
            }

            foreach (FieldInfo field in behaviour.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (field.FieldType == typeof(string) && field.GetCustomAttributes(true).Any(a => a.GetType().Name == "QuestCostAttribute") &&
                    field.GetValue(behaviour) is string cost && !string.IsNullOrEmpty(cost))
                {
                    return costs.GetQuestCostItemCount(cost);
                }
            }
        }

        return null;
    }

    // ------------------------------------------------------------------ every game takes the host's total

    /// <summary>Sets this game's counter to the host's total and the quest tracker's count. False: no such counter here.</summary>
    internal static bool ApplyHosts(QuestManager.Quest quest, int index, int value)
    {
        StaticStreamingIntCounter counter = Find(quest, index);
        if (counter == null)
        {
            return false;
        }

        if (counter.GetCount() != value)
        {
            s_Direct++;
            try
            {
                counter.SetCount(value);
            }
            finally
            {
                s_Direct--;
            }
        }

        RefreshTracking(counter, value);
        Last = $"{DateTime.Now:HH:mm:ss} counter {index} of {QuestSync.Name(quest)}: the host's total {value}";
        return true;
    }

    /// <summary>The quest tracker's "3/5" for the step, as its behaviour shows it.</summary>
    private static void RefreshTracking(StaticStreamingIntCounter counter, int value)
    {
        try
        {
            foreach (QuestCustomBehaviourBase behaviour in counter.GetComponents<QuestCustomBehaviourBase>())
            {
                if (behaviour == null || !behaviour.m_TrackingAdded)
                {
                    continue;
                }

                if (behaviour is QuestBehaviourPlantSeeds planting)
                {
                    behaviour.UpdateTracking(planting.m_SuccessfullyPlantedCounter != null ? planting.m_SuccessfullyPlantedCounter.GetCount() : value);
                }
                else if (counter.GetComponents<StaticStreamingIntCounter>().Length == 1)
                {
                    behaviour.UpdateTracking(value);
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Quests] Could not update the quest tracker's count: " + e.Message);
        }
    }
}
