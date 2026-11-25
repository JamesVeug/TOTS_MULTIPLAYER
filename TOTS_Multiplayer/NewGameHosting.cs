using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using TotS.Quests;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// BACKLOG 1.12: <b>New Game hosts its world</b>, as Continue and Load Game do, but only once the game's opening is over. A new
/// game starts with the game's own opening (the intro cutscene, making the hobbit, a second cutscene: the quest
/// <c>IntroCutscene</c> and its steps, about four minutes), which is one player's; a world joined in the middle of it would
/// carry the opening's half-done state to the joiner. So the room is created when that quest is complete and the player has
/// been free in the world for a moment (at "A Warm Welcome", the first tale), as if the pause menu's Host Multiplayer (5.8)
/// were pressed then: the configured room, every service as the host's, and the player told the room's name, or why it could
/// not be made, on screen (<see cref="LorebookHostButton.HostHere"/>). Until then the new world is offline and a player trying
/// to join finds no room.
/// <para>
/// Armed by any new game from the front end (the main menu's New Game, the multiplayer menu's Host: New Game, the game's own
/// "_TEST_" deep link) with multiplayer on and no room; given up when the player leaves the world before the opening is over,
/// or is in a room by then (Host Multiplayer pressed during the opening, a control tool's host).
/// </para>
/// </summary>
public sealed class NewGameHosting : MonoBehaviour
{
    public enum Phase
    {
        /// <summary>No new game waiting to be hosted.</summary>
        Idle,

        /// <summary>A new game started: waiting for its opening to be over.</summary>
        Waiting,

        /// <summary>The room is being created.</summary>
        Hosting,

        Hosted,
        Failed,
        Cancelled,
    }

    // The game's opening: the quest IntroCutscene (FFr_1544FD17), complete once the second cutscene after making the hobbit ends
    private const ulong IntroQuestId = 0x01000004000043A8UL;
    private const string IntroQuestName = "IntroCutscene";

    // Free in the world this long once the opening is over; without the opening's quest (another game build), longer
    private const float FreeSeconds = 1f;
    private const float FreeSecondsWithoutIntroQuest = 5f;

    // A new game that never reaches a world (its load refused) is given up after this
    private const float NoWorldSeconds = 60f;

    private static Phase s_Phase = Phase.Idle;
    private static string s_ArmedBy;
    private static float s_ArmedAt;
    private static bool s_SawWorld;
    private static float s_FreeSince = -1f;
    private static float s_OpeningOverAt = -1f;
    private static string s_Outcome;
    private static string s_CannotHostWhy;
    private static int s_Hosted;
    private static readonly Queue<string> s_Log = new Queue<string>();

    private float m_NextCheck;

    public static Phase Current => s_Phase;

    /// <summary>A new game from the front end: host its world once the opening is over.</summary>
    internal static void Arm(string by)
    {
        RealtimeManager manager = RealtimeManager.Instance;
        if (!Configs.Multiplayer_Active)
        {
            Event($"new game ({by}): multiplayer is off, playing offline");
            s_Phase = Phase.Idle;
            return;
        }

        if (manager == null || manager.Connection == null)
        {
            Event($"new game ({by}): no network, playing offline");
            s_Phase = Phase.Idle;
            return;
        }

        if (manager.HasJoinedRoom)
        {
            Event($"new game ({by}) while in room '{manager.CurrentRoom?.Name}': not hosting it");
            s_Phase = Phase.Idle;
            return;
        }

        s_Phase = Phase.Waiting;
        s_ArmedBy = by;
        s_ArmedAt = Time.realtimeSinceStartup;
        s_SawWorld = false;
        s_FreeSince = -1f;
        s_OpeningOverAt = -1f;
        s_CannotHostWhy = null;
        s_Outcome = null;
        Event($"new game ({by}): its world will be hosted as room '{Configs.Photon_RoomName}' once the game's opening is over");
    }

    private void Update()
    {
        if (s_Phase != Phase.Waiting || Time.unscaledTime < m_NextCheck)
        {
            return;
        }

        m_NextCheck = Time.unscaledTime + 0.25f;
        try
        {
            Check();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Cancel("it threw: " + e.Message);
        }
    }

    private static void Check()
    {
        float now = Time.realtimeSinceStartup;
        TotsSystemGameStates.RunningState running = Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates states) && states != null
            ? states.Current
            : TotsSystemGameStates.RunningState.Undefined;
        if (running == TotsSystemGameStates.RunningState.Loading || running == TotsSystemGameStates.RunningState.InWorld)
        {
            s_SawWorld = true;
        }
        else if (s_SawWorld)
        {
            Cancel($"left the world before its opening was over ({running})");
            return;
        }
        else if (now - s_ArmedAt > NoWorldSeconds)
        {
            Cancel($"no world loaded within {NoWorldSeconds} s ({running})");
            return;
        }

        RealtimeManager manager = RealtimeManager.Instance;
        if (!Configs.Multiplayer_Active)
        {
            Cancel("multiplayer was switched off");
            return;
        }

        if (manager != null && manager.HasJoinedRoom)
        {
            Cancel($"already in room '{manager.CurrentRoom?.Name}' (hosted another way)");
            return;
        }

        if (running != TotsSystemGameStates.RunningState.InWorld)
        {
            s_FreeSince = -1f;
            return;
        }

        // The opening: its quest complete (without it, only the wait while free)
        IQuest intro = IntroQuest();
        if (intro != null && !intro.IsComplete)
        {
            s_FreeSince = -1f;
            return;
        }

        if (s_OpeningOverAt < 0f)
        {
            s_OpeningOverAt = now;
            Event(intro != null
                ? $"the opening is over ({IntroQuestName} complete, {now - s_ArmedAt:0.0} s after the new game)"
                : $"no {IntroQuestName} quest in this game build: waiting for the player to be free {FreeSecondsWithoutIntroQuest} s");
        }

        if (!SessionNotice.PlayerIsFree())
        {
            s_FreeSince = -1f;
            return;
        }

        if (s_FreeSince < 0f)
        {
            s_FreeSince = now;
        }

        if (now - s_FreeSince < (intro != null ? FreeSeconds : FreeSecondsWithoutIntroQuest))
        {
            return;
        }

        if (!LorebookHostButton.CanHost(out string why))
        {
            if (why != s_CannotHostWhy)
            {
                s_CannotHostWhy = why;
                Event("cannot host yet: " + why);
            }

            return;
        }

        s_Phase = Phase.Hosting;
        Event($"hosting the new world, {now - s_ArmedAt:0.0} s after the new game");
        Host().Forget();
    }

    private static async UniTaskVoid Host()
    {
        Result result;
        try
        {
            result = await LorebookHostButton.HostHere("a new game, its opening over", "Your new world is now hosted.");
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            result = Result.Failure(-1, e.Message);
        }

        if (result.Successful)
        {
            s_Hosted++;
            s_Phase = Phase.Hosted;
            s_Outcome = $"hosting '{RealtimeManager.Instance?.CurrentRoom?.Name}'";
        }
        else
        {
            s_Phase = Phase.Failed;
            s_Outcome = $"failed: {result.ErrorCode} {result.Message}";
        }

        Event(s_Outcome);
    }

    private static void Cancel(string why)
    {
        s_Phase = Phase.Cancelled;
        s_Outcome = "given up: " + why;
        Event(s_Outcome);
    }

    private static IQuest IntroQuest()
    {
        return Singleton<QuestManager>.TryGetInstance(out QuestManager quests) && quests != null ? quests.GetQuest(IntroQuestId) : null;
    }

    private static void Event(string text)
    {
        Debug.Log("[NewGameHosting] " + text);
        s_Log.Enqueue($"{DateTime.UtcNow:HH:mm:ss.f} {text}");
        while (s_Log.Count > 12)
        {
            s_Log.Dequeue();
        }
    }

    /// <summary>For <c>multiplayer_status</c>.</summary>
    public static object Report()
    {
        IQuest intro = IntroQuest();
        float now = Time.realtimeSinceStartup;
        return new
        {
            phase = s_Phase.ToString(),
            armedBy = s_ArmedBy,
            secondsSinceNewGame = s_Phase == Phase.Idle ? (double?)null : Math.Round(now - s_ArmedAt, 1),
            introQuest = intro == null ? null : new { name = IntroQuestName, complete = intro.IsComplete },
            openingOverSecondsAgo = s_OpeningOverAt < 0f ? (double?)null : Math.Round(now - s_OpeningOverAt, 1),
            playerFree = SessionNotice.PlayerIsFree(),
            freeForSeconds = s_FreeSince < 0f ? (double?)null : Math.Round(now - s_FreeSince, 1),
            cannotHostWhy = s_CannotHostWhy,
            outcome = s_Outcome,
            hosted = s_Hosted,
            log = s_Log.ToList(),
        };
    }
}

/// <summary>1.12: every new game started from the front end arms <see cref="NewGameHosting"/>.</summary>
[HarmonyPatch]
public static class SaveGameManager_NewGame_Patches
{
    [HarmonyPatch(typeof(SaveGameManager), nameof(SaveGameManager.NewGame))]
    [HarmonyPrefix]
    private static void NewGame_Prefix(SaveGameManager __instance, bool reloadWorld)
    {
        try
        {
            // The game ignores a new game while it is saving or loading; reloadWorld false is not a world of its own
            if (reloadWorld && __instance.m_CurrentOperation == null)
            {
                NewGameHosting.Arm(MultiplayerMenu.Current != null ? "the multiplayer menu's Host: New Game" : "the main menu's New Game");
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }
}
