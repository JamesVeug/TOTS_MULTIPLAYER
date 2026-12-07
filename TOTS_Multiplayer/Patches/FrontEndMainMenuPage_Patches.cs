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

        // The main menu is made again whenever it is shown (the front end's pages are made and destroyed as they switch):
        // a hosting request not used by then (the Load Game page left with Back) is over
        s_HostNextContinue = null;
        s_HostLoadPageRequested = null;
        s_HostingLoadPage = null;

        if (!Configs.Multiplayer_Active)
        {
            // Multiplayer is turned off in the config: no Host Game or Multiplayer button
            return true;
        }

        MainMenuPage = __instance;

        // 1.12 (the user, 2026-11-25): the game's own Continue, New Game and Load Game stay as the game has them (offline);
        // Host Game opens the menu that hosts a new game or a save. The Multiplayer button (joining) is a placeholder.
        AddMenuButton(__instance, "Host Game", 1, () => OnHostGameButtonPressed(__instance));
        AddMenuButton(__instance, "Multiplayer", 2, () => OnMultiplayerButtonPressed(__instance));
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

    /// <summary>The main menu page the buttons were added to (for the Host Game menu's New Game, Continue and Load Game).</summary>
    internal static FrontEndMainMenuPage MainMenuPage { get; private set; }

    private static void OnMultiplayerButtonPressed(FrontEndMainMenuPage page)
    {
        // 5.9: the button opens the multiplayer menu (name, room name, password, Join, the open rooms). Rooms are joined
        // by name, never at random: the name is what players share to find each other
        Debug.Log("Multiplayer Button Pressed");
        MultiplayerMenu.Open(page, MultiplayerMenu.Mode.Join);
    }

    private static void OnHostGameButtonPressed(FrontEndMainMenuPage page)
    {
        // 1.12: the Host Game menu: the room's settings, then a new game, Continue or a save from the Load Game page, hosted
        Debug.Log("Host Game Button Pressed");
        MultiplayerMenu.Open(page, MultiplayerMenu.Mode.Host);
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
                               "The host must be hosting (the main menu's Host Game), and use the same Multiplayer / Transport as you" +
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

    // ------------------------------------------------------------------ hosting a save (the Host Game menu, 1.12)

    private static string s_HostNextContinue;       // the Host Game menu's Continue: the next Continue hosts
    private static string s_HostLoadPageRequested;  // the Host Game menu's Load Game: the Load Game page about to open hosts
    private static FrontEndLoadGamePage s_HostingLoadPage;

    /// <summary>The Load Game page open now was opened by the Host Game menu: the save picked on it is hosted.</summary>
    internal static bool HostingLoadPageOpen => s_HostingLoadPage != null;

    /// <summary>The Host Game menu's Continue: the game's Continue that follows hosts the save it loads.</summary>
    internal static void HostNextContinue(string why) => s_HostNextContinue = why;

    /// <summary>The Host Game menu's Load Game: the Load Game page it opens hosts the save picked on it.</summary>
    internal static void HostNextLoadPage(string why) => s_HostLoadPageRequested = why;

    [HarmonyPatch(typeof(FrontEndLoadGamePage), "OnEnable")]
    [HarmonyPostfix]
    private static void LoadGamePageOnEnable(FrontEndLoadGamePage __instance)
    {
        if (s_HostLoadPageRequested == null)
        {
            return;
        }

        s_HostLoadPageRequested = null;
        s_HostingLoadPage = __instance;
        HostLoadPageHint.Show(__instance);
        Debug.Log($"Multiplayer: the Load Game page hosts the save picked on it, as room '{Configs.Photon_RoomName}'");
    }

    [HarmonyPatch(typeof(FrontEndMainMenuPage), nameof(FrontEndMainMenuPage.OnContinue))]
    [HarmonyPrefix]
    public static bool LoadContinueButton(FrontEndMainMenuPage __instance)
    {
        // The game's own Continue (and ModdingTools' Auto Continue) loads offline, as unmodded; only the Host Game menu's hosts
        if (loading || !Configs.Multiplayer_Active || s_HostNextContinue == null)
        {
            return true;
        }

        string why = s_HostNextContinue;
        s_HostNextContinue = null;
        loading = true;
        HostThenLoad(why, () => __instance.OnContinue()).Forget(); // the original, let through by the loading flag
        return false;
    }

    private static bool loading = false;

    [HarmonyPatch(typeof(LoadGameButton), nameof(LoadGameButton.OnButtonClicked))]
    [HarmonyPrefix]
    public static bool LoadContinueButton(LoadGameButton __instance)
    {
        // A save picked on the game's own Load Game page loads offline; on the page the Host Game menu opened it is hosted
        if (loading || !Configs.Multiplayer_Active || s_HostingLoadPage == null || __instance.m_LoadPage != s_HostingLoadPage)
        {
            return true; // the original plays the sound itself
        }

        SFXController.Instance.PlayGlobalUISound(AudioManager.Instance.AudioLibrary.MainMenuUISfxCollection.LoadGame);
        loading = true;
        s_HostingLoadPage = null;
        SaveGameManager.ISaveFile file = __instance.m_File;
        HostThenLoad("the Host Game menu's Load Game", () =>
        {
            // The original's load
            SaveGameManager.Instance.LoadGame(file, reloadWorld: true);
            Singleton<TotsSystemGameStates>.Instance.LoadWorld();
        }).Forget();
        return false;
    }

    // How long loading a save may be held up by creating a room
    private const float HostRoomWaitSeconds = 10f;

    // How long after the load the outcome may still be told (a room that is merely slow)
    private const float TellOutcomeWithinSeconds = 120f;

    /// <summary>
    /// Creates the room for the save about to load, then loads it, and tells the player how hosting went once the world is
    /// loading (a notice queued in the main menu would be dropped). Loading a save never depends on the network: it waits at
    /// most <see cref="HostRoomWaitSeconds"/>; if the room is not there by then the save loads anyway and the attempt carries
    /// on (the player becomes host whenever it succeeds, and is told then).
    /// </summary>
    private static async UniTaskVoid HostThenLoad(string why, Action load)
    {
        bool finished = false;
        Result result = Result.Failure(-1, "no answer");

        async UniTaskVoid CreateRoom()
        {
            try
            {
                // The room is named after the config entry (the Host Game menu's Room name), so the people this player gave
                // the name to can join. One try only: if the name is taken, asking again will not help.
                result = await RealtimeManager.Instance.Connection.CreateRoom(Configs.Photon_RoomName, allowRetrying: false);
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
                result = Result.Failure(-1, e.Message);
            }
            finally
            {
                finished = true;
            }
        }

        try
        {
            Debug.Log($"Multiplayer: hosting room '{Configs.Photon_RoomName}' for the save about to load ({why})");
            CreateRoom().Forget();

            float deadline = Time.realtimeSinceStartup + HostRoomWaitSeconds;
            while (!finished && Time.realtimeSinceStartup < deadline)
            {
                await UniTask.Delay(100, ignoreTimeScale: true);
            }

            if (!finished)
            {
                Debug.LogWarning($"No multiplayer room after {HostRoomWaitSeconds} seconds. Loading the save now; still trying to create the room in the background.");
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }

        load();

        // The outcome, told once the world is loading and the creation has ended
        float tellBy = Time.realtimeSinceStartup + TellOutcomeWithinSeconds;
        while (Time.realtimeSinceStartup < tellBy)
        {
            TotsSystemGameStates.RunningState running = Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates states) && states != null
                ? states.Current
                : TotsSystemGameStates.RunningState.Undefined;
            if (finished && (running == TotsSystemGameStates.RunningState.Loading || running == TotsSystemGameStates.RunningState.InWorld))
            {
                LorebookHostButton.TellOutcome(result, why);
                return;
            }

            await UniTask.Delay(250, ignoreTimeScale: true);
        }

        Debug.LogWarning($"Multiplayer: hosting's outcome not told ({why}): {(finished ? "no world loaded" : "the room's creation did not end")} within {TellOutcomeWithinSeconds} s");
    }
}
