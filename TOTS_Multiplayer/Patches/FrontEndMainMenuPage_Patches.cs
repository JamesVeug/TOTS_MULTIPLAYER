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
        loading = false;

        if (!Configs.Multiplayer_Active)
        {
            // Multiplayer is turned off in the config: no Multiplayer button
            return true;
        }

        MainMenuPage = __instance;
        Button template = __instance.m_LoadButton;

        Button button = GameObject.Instantiate(template, template.transform.parent);
        button.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
        // button.interactable = Configs.Multiplayer_Active; The tween overrides this and don't need it atm
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(() => OnMultiplayerButtonPressed(__instance));
        
        LocalizedText localizedText = button.GetComponentInChildren<LocalizedText>();
        localizedText.enabled = false;
        
        FrontEndMenuButton frontEndMenuButton = button.GetComponentInChildren<FrontEndMenuButton>();
        frontEndMenuButton.m_Page = (FrontEndPageContainer.Page)(-1); // Don't open Load save menu
        
        TMP_Text text = button.GetComponentInChildren<TMP_Text>();
        text.text = "Multiplayer";

        return true;
    }

    // How long a joiner waits in the main menu for the host's world before giving up
    private const float WorldSyncWaitSeconds = 120f;

    private static bool joining = false;

    /// <summary>A join, or the wait for the host's world after it, is running.</summary>
    internal static bool IsJoining => joining;

    /// <summary>The main menu page the Multiplayer button was added to (for the multiplayer menu's Continue and Load Game).</summary>
    internal static FrontEndMainMenuPage MainMenuPage { get; private set; }

    private static void OnMultiplayerButtonPressed(FrontEndMainMenuPage page)
    {
        // 5.9: the button opens the multiplayer menu (name, room name, Join, host with Continue or Load Game). Rooms are joined
        // by name, never at random: the name is what players share to find each other
        Debug.Log("Multiplayer Button Pressed");
        MultiplayerMenu.Open(page);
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
                               "The host must have a save loaded (a new game's room opens once the game's opening is over), " +
                               "and use the same Multiplayer / Transport and Photon / Room Name as you" +
                               (Plugin.ActiveTransport == Configs.TransportType.Photon ? ", and the same region." : "."));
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
            bool WorldComing() => SaveGameManager.Instance.m_CurrentOperation != null ||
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

    [HarmonyPatch(typeof(FrontEndMainMenuPage), nameof(FrontEndMainMenuPage.OnContinue))]
    [HarmonyPrefix]
    public static bool LoadContinueButton(FrontEndMainMenuPage __instance)
    {
        if (loading || !Configs.Multiplayer_Active)
        {
            return true;
        }

        loading = true;
        LoadContinueButtonAsync(__instance).Forget();
        return false;
    }

    private static bool loading = false;
    private static async UniTask LoadContinueButtonAsync(FrontEndMainMenuPage frontEndMainMenuPage)
    {
        await HostRoomOrContinueOffline();

        // Run original LoadContinueButton logic so it loads the save
        frontEndMainMenuPage.OnContinue();
    }

    // How long loading a save may be held up by creating a room
    private const float HostRoomWaitSeconds = 10f;

    /// <summary>
    /// Tries to create a room for the save that is about to load, so other players can join it.
    /// Loading a save must never depend on Photon: this never throws and returns after at most
    /// HostRoomWaitSeconds. If the room is not there by then the save loads anyway, and the attempt
    /// carries on in the background (the player becomes host whenever it succeeds).
    /// </summary>
    private static async UniTask HostRoomOrContinueOffline()
    {
        bool finished = false;

        async UniTaskVoid CreateRoom()
        {
            try
            {
                // The room is named after the config entry, so the people this player gave the name to can join.
                // One try only: if the name is taken, asking again will not help.
                Result result = await RealtimeManager.Instance.Connection.CreateRoom(Configs.Photon_RoomName, allowRetrying: false);
                if (result.Successful)
                {
                    Debug.Log($"Created and Joined room: {RealtimeManager.Instance.CurrentRoom?.Name}");
                }
                else
                {
                    Debug.LogWarning($"Couldn't create a multiplayer room ({result.ErrorCode}: {result.Message}). Playing offline: nobody can join this session.");
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Debug.LogWarning("Couldn't create a multiplayer room. Playing offline: nobody can join this session.");
            }
            finally
            {
                finished = true;
            }
        }

        CreateRoom().Forget();

        float deadline = Time.realtimeSinceStartup + HostRoomWaitSeconds;
        while (!finished && Time.realtimeSinceStartup < deadline)
        {
            await UniTask.Delay(100);
        }

        if (!finished)
        {
            Debug.LogWarning($"No multiplayer room after {HostRoomWaitSeconds} seconds. Loading the save now; still trying to create the room in the background.");
        }
    }

    [HarmonyPatch(typeof(LoadGameButton), nameof(LoadGameButton.OnButtonClicked))]
    [HarmonyPrefix]
    public static bool LoadContinueButton(LoadGameButton __instance)
    {
        if (loading || !Configs.Multiplayer_Active)
        {
            return true; // the original plays the sound itself
        }

        SFXController.Instance.PlayGlobalUISound(AudioManager.Instance.AudioLibrary.MainMenuUISfxCollection.LoadGame);
        loading = true;
        LoadButtonAsync(__instance).Forget();
        return false;
    }
    
    private static async UniTask LoadButtonAsync(LoadGameButton button)
    {
        await HostRoomOrContinueOffline();

        // Run original LoadContinueButton logic so it loads the save
        SaveGameManager.Instance.LoadGame(button.m_File, reloadWorld: true);
        Singleton<TotsSystemGameStates>.Instance.LoadWorld();
    }
}