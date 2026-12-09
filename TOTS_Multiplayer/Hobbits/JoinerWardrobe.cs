using System;
using System.Collections.Generic;
using System.Linq;
using RealtimeService.Scripts;
using TotS;
using TotS.Customisation;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// BACKLOG 1.12, the user's word of 2026-11-26: "Joiners dont see the intro cutscene but are still giving the option to
/// customize their hobbit". A player who joins a world they have never been in (no record of them in the host's world: the
/// same test that gives them the new-game inventories, G-14) gets the game's own wardrobe once they are free in the world:
/// its landing screen (Clothing, Appearance, Name; Close keeps the look as it is). The hobbit starts in the look the join
/// gave it (one of this player's own saves, <c>Multiplayer / Appearance Save</c>, G-08). Closing it sends the look and name to
/// the others as any wardrobe visit does (<c>CharacterCustomisationManager_Patches</c>, A-17), and the host keeps them in the
/// player's record, so a player coming back to that world is not asked again. The opening's own customisation (the new-game
/// mode, which starts from a blank hobbit and has no Close) is the host's opening's, not used here.
/// </summary>
public sealed class JoinerWardrobe : MonoBehaviour
{
    public enum Phase
    {
        /// <summary>Not waiting to open the wardrobe.</summary>
        Idle,

        /// <summary>Joined a world new to this player: waiting for them to be free in it.</summary>
        Waiting,

        /// <summary>The wardrobe is open.</summary>
        Open,

        /// <summary>The player closed it.</summary>
        Done,

        Cancelled,
    }

    // Free in the world this long before the wardrobe opens (the join's notices and the hobbit's build first)
    private const float FreeSeconds = 1.5f;

    // A joiner who is never free this long after the join (a long cutscene, the night) is not asked
    private const float GiveUpSeconds = 300f;

    private static Phase s_Phase = Phase.Idle;
    private static string s_ArmedBy;
    private static float s_ArmedAt;
    private static float s_FreeSince = -1f;
    private static float s_OpenedAt = -1f;
    private static string s_Outcome;
    private static string s_RoomAtArm;
    private static int s_Opened;
    private static readonly Queue<string> s_Log = new Queue<string>();

    private float m_NextCheck;

    public static Phase Current => s_Phase;

    /// <summary>This game joined a world it has no record in: offer the wardrobe once the player is free.</summary>
    internal static void Arm(string by)
    {
        s_Phase = Phase.Waiting;
        s_ArmedBy = by;
        s_ArmedAt = Time.realtimeSinceStartup;
        s_FreeSince = -1f;
        s_OpenedAt = -1f;
        s_Outcome = null;
        s_RoomAtArm = RealtimeManager.Instance?.CurrentRoom?.Name;
        Event($"{by}: the wardrobe opens once the player is free in the world");
    }

    private void Update()
    {
        if ((s_Phase != Phase.Waiting && s_Phase != Phase.Open) || Time.unscaledTime < m_NextCheck)
        {
            return;
        }

        m_NextCheck = Time.unscaledTime + 0.25f;
        try
        {
            if (s_Phase == Phase.Waiting)
            {
                CheckWaiting();
            }
            else
            {
                CheckOpen();
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Cancel("it threw: " + e.Message);
        }
    }

    private static void CheckWaiting()
    {
        float now = Time.realtimeSinceStartup;
        RealtimeManager manager = RealtimeManager.Instance;
        if (manager == null || !manager.HasJoinedRoom || manager.Layer == null || manager.Layer.LocalPlayerIsHost ||
            manager.CurrentRoom?.Name != s_RoomAtArm)
        {
            Cancel("no longer a client in the room it joined");
            return;
        }

        if (now - s_ArmedAt > GiveUpSeconds)
        {
            Cancel($"the player was not free in the world within {GiveUpSeconds} s of the join");
            return;
        }

        TotsSystemGameStates.RunningState running = Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates states) && states != null
            ? states.Current
            : TotsSystemGameStates.RunningState.Undefined;
        if (running != TotsSystemGameStates.RunningState.InWorld || !SessionNotice.PlayerIsFree() || ChatWindow.IsOpen ||
            !PlayerManager.TryGetActivePlayer(out _))
        {
            s_FreeSince = -1f;
            return;
        }

        if (s_FreeSince < 0f)
        {
            s_FreeSince = now;
        }

        if (now - s_FreeSince < FreeSeconds)
        {
            return;
        }

        if (!Singleton<CharacterCustomisationManager>.TryGetInstance(out CharacterCustomisationManager customisation) || customisation == null)
        {
            Cancel("the world has no CharacterCustomisationManager");
            return;
        }

        if (customisation.CurrentWardrobe == null)
        {
            Cancel("the game has no wardrobe station to open (CharacterCustomisationManager.CurrentWardrobe is null)");
            return;
        }

        if (customisation.IsCustomisingCharacter)
        {
            Done("the player opened a wardrobe themselves");
            return;
        }

        // The game's own Use of a wardrobe (WardrobeStation.QuickInteractEnd); OpenWardrobe_Prefix fills its slots (BUG-60)
        s_Phase = Phase.Open;
        s_OpenedAt = now;
        s_Opened++;
        Event($"opening the wardrobe, {now - s_ArmedAt:0.0} s after the join");
        customisation.OpenWardrobe();
    }

    private static void CheckOpen()
    {
        if (!Singleton<CharacterCustomisationManager>.TryGetInstance(out CharacterCustomisationManager customisation) || customisation == null)
        {
            Cancel("the world went while the wardrobe was open");
            return;
        }

        // Its game state wakes a frame after OpenWardrobe and sleeps again at CloseWardrobe
        if (!customisation.IsCustomisingCharacter && Time.realtimeSinceStartup - s_OpenedAt > 2f)
        {
            Done($"closed after {Time.realtimeSinceStartup - s_OpenedAt:0.0} s");
        }
    }

    private static void Done(string why)
    {
        s_Phase = Phase.Done;
        s_Outcome = why;
        Event(why);
    }

    private static void Cancel(string why)
    {
        s_Phase = Phase.Cancelled;
        s_Outcome = "not opened: " + why;
        Event(s_Outcome);
    }

    private static void Event(string text)
    {
        Debug.Log("[JoinerWardrobe] " + text);
        s_Log.Enqueue($"{DateTime.UtcNow:HH:mm:ss.f} {text}");
        while (s_Log.Count > 12)
        {
            s_Log.Dequeue();
        }
    }

    /// <summary>For <c>multiplayer_status</c>.</summary>
    public static object Report()
    {
        float now = Time.realtimeSinceStartup;
        bool customising = Singleton<CharacterCustomisationManager>.TryGetInstance(out CharacterCustomisationManager customisation) &&
                           customisation != null && customisation.IsCustomisingCharacter;
        return new
        {
            phase = s_Phase.ToString(),
            armedBy = s_ArmedBy,
            secondsSinceJoin = s_Phase == Phase.Idle ? (double?)null : Math.Round(now - s_ArmedAt, 1),
            playerFree = SessionNotice.PlayerIsFree(),
            freeForSeconds = s_FreeSince < 0f ? (double?)null : Math.Round(now - s_FreeSince, 1),
            customising,
            wardrobeStation = customisation != null && customisation.CurrentWardrobe != null ? customisation.CurrentWardrobe.name : null,
            outcome = s_Outcome,
            opened = s_Opened,
            log = s_Log.ToList(),
        };
    }
}
