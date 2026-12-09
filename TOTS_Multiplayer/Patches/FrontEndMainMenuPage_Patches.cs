using System;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using RealtimeService;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.Audio;
using TotS.SaveGame;
using TotS.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Multiplayer;

[HarmonyPatch]
public static class FrontEndMainMenuPagePatches
{
    [HarmonyPatch(typeof(FrontEndMainMenuPage), nameof(FrontEndMainMenuPage.Awake))]
    [HarmonyPrefix]
    public static bool AwakePrefix(FrontEndMainMenuPage __instance)
    {
        if (!Configs.Multiplayer_Active)
        {
            // Multiplayer is turned off in the config: no Multiplayer button
            return true;
        }

        MainMenuPage = __instance;

        // The game's own Continue, New Game and Load Game stay as the game has them (offline). Hosting is the pause menu's
        // Host Multiplayer, from inside the world (the user, 2026-12-10: the main menu's Host Game, 1.12, removed).
        AddMenuButton(__instance, "Multiplayer", 1, () => OnMultiplayerButtonPressed());
        return true;
    }

    // A copy of the main menu's Load Game button, placed after it, with its own label and action
    private static void AddMenuButton(FrontEndMainMenuPage page, string label, int after, UnityEngine.Events.UnityAction onClick)
    {
        Button template = page.m_LoadButton;
        Button button = GameObject.Instantiate(template, template.transform.parent);
        button.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + after);
        // button.interactable = Configs.Multiplayer_Active; The tween overrides this and don't need it atm
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(onClick);

        LocalizedText localizedText = button.GetComponentInChildren<LocalizedText>();
        localizedText.enabled = false;

        FrontEndMenuButton frontEndMenuButton = button.GetComponentInChildren<FrontEndMenuButton>();
        frontEndMenuButton.m_Page = (FrontEndPageContainer.Page)(-1); // Don't open Load save menu

        TMP_Text text = button.GetComponentInChildren<TMP_Text>();
        text.text = label;

        JoinIntro(page, template, button, after);
    }

    /// <summary>
    /// The game's buttons fade and grow in one after another when the game starts: the page's intro (<c>m_IntroTween</c>, a
    /// <see cref="UITweenerGroup"/> on the page listing each button's own <see cref="TotS.UI.IntroTween"/>, which does not play
    /// by itself) is played in the page's <c>Start</c>, after this <c>Awake</c>. A copy's tween is not in that list, so the
    /// copy showed at once, before the others: it joins the list after the template's. Each tween's delay comes from its
    /// button's place among its siblings, so the copies take their turn in the order shown.
    /// </summary>
    private static void JoinIntro(FrontEndMainMenuPage page, Button template, Button copy, int after)
    {
        if (page.m_IntroTween is not UITweenerGroup group || group.m_Tweeners == null)
        {
            Debug.LogWarning("Multiplayer: the main menu has no intro list; the new buttons show without it");
            return;
        }

        TotS.UI.IntroTween mine = copy.GetComponent<TotS.UI.IntroTween>();
        if (mine == null || group.m_Tweeners.Contains(mine))
        {
            return;
        }

        TotS.UI.IntroTween theirs = template.GetComponent<TotS.UI.IntroTween>();
        int at = theirs != null ? group.m_Tweeners.IndexOf(theirs) : -1;
        group.m_Tweeners.Insert(at >= 0 ? Math.Min(at + after, group.m_Tweeners.Count) : group.m_Tweeners.Count, mine);
    }

    // How long a joiner waits in the main menu for the host's world before giving up
    private const float WorldSyncWaitSeconds = 120f;

    private static bool joining = false;

    /// <summary>A join, or the wait for the host's world after it, is running.</summary>
    internal static bool IsJoining => joining;

    /// <summary>The main menu page the Multiplayer button was added to (the menu opens over it).</summary>
    internal static FrontEndMainMenuPage MainMenuPage { get; private set; }

    private static void OnMultiplayerButtonPressed()
    {
        // 5.9: the button opens the multiplayer menu (name, room name, password, Join, the open rooms). Rooms are joined
        // by name, never at random: the name is what players share to find each other
        Debug.Log("Multiplayer Button Pressed");
        MultiplayerMenu.Open();
    }

    /// <summary>
    /// Joins a room by name and, when that works, waits in the background for the host's world to start
    /// loading, leaving the room if it does not come. Returns the join's result (failures are logged too).
    /// The Multiplayer button and the multiplayer_join control tool both come here.
    /// </summary>
    internal static async UniTask<Result> JoinRoom(string roomName)
    {
        if (joining)
        {
            Debug.Log("Multiplayer: a join is already in progress");
            return Result.Failure(-1, "a join is already in progress");
        }

        joining = true;
        bool waitingForWorld = false;
        try
        {
            Debug.Log($"Multiplayer: joining room '{roomName}'");
            RealtimeManager.Instance.Connection.SetRoomToAutoJoin(roomName);
            Result result = await RealtimeManager.Instance.Connection.JoinRoom(allowRetrying: false, createIfNotExists: false);
            if (!result.Successful)
            {
                // Forget the name again, or a later reconnect would try to rejoin (and create) this room
                RealtimeManager.Instance.Connection.SetRoomToAutoJoin(null);
                Debug.LogError($"Multiplayer: couldn't join room '{roomName}': {result.ErrorCode}: {result.Message}. " +
                               "The host must be hosting (the pause menu's Host Multiplayer), and use the same Multiplayer / Transport as you" +
                               (Plugin.ActiveTransport == Configs.TransportType.Direct ? " (Direct: join with the host's address and port)."
                                   : Plugin.ActiveTransport == Configs.TransportType.Photon ? ", Photon / Room Name and region."
                                   : " and Photon / Room Name."));
                return result;
            }

            // The world sync (SaveGameManagerService) starts a load when the host's world arrives.
            // Wait for that, but not forever: the sync can fail or be refused.
            Debug.Log("Multiplayer joined room. Waiting for the host's world");
            waitingForWorld = true;
            WaitForHostWorld().Forget();
            return result;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            return Result.Failure(-1, e.Message);
        }
        finally
        {
            if (!waitingForWorld)
            {
                joining = false;
            }
        }
    }

    private static async UniTaskVoid WaitForHostWorld()
    {
        try
        {
            // BUG-69: the load of the host's world holds SaveGameManager.m_CurrentOperation for a frame or two only, so a poll
            // could miss it and leave the room 120 s later. The join handshake's phase says it for good: once every service
            // has its part of the snapshot the handshake waits for the world itself (SyncPacketService, its own time limit).
            SyncPacketService sync = RealtimeManager.Instance.GetComponent<SyncPacketService>();
            // (no SaveGameManager yet: a join made while the game is still starting)
            bool WorldComing() => SaveGameManager.Instance?.m_CurrentOperation != null ||
                                  (sync != null && sync.Phase is SyncPacketService.JoinPhase.LoadingWorld or SyncPacketService.JoinPhase.Synced);

            float deadline = Time.realtimeSinceStartup + WorldSyncWaitSeconds;
            while (!WorldComing() && Time.realtimeSinceStartup < deadline && RealtimeManager.Instance.HasJoinedRoom)
            {
                await UniTask.Delay(100, ignoreTimeScale: true);
            }

            if (WorldComing())
            {
                Debug.Log($"Multiplayer loading world (join {sync?.Phase})");
                return;
            }

            if (!RealtimeManager.Instance.HasJoinedRoom)
            {
                // The join handshake failed (it logs why and leaves the room), or the room went away
                Debug.LogWarning("Multiplayer: left the room before the host's world arrived. No world is loading.");
                return;
            }

            Debug.LogError($"Multiplayer: the host's world did not arrive within {WorldSyncWaitSeconds} seconds. Leaving the room.");
            if (RealtimeManager.Instance.HasJoinedRoom)
            {
                await RealtimeManager.Instance.Connection.LeaveRoom();
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
        finally
        {
            joining = false;
        }
    }
}
