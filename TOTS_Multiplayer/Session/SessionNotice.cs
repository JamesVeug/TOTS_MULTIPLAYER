using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.SaveGame;
using TotS.Scripts.DLC;
using TotS.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>
/// What the player is told on screen when the session changes under them (BACKLOG 4.3a, 4.4). Before this, nothing told
/// either player that the host had left or that the connection had dropped.
/// <list type="bullet">
/// <item><b>A client out of the room</b> (the user, 2026-11-29: the prompt always comes up, three choices that each save
/// first): the host left (4.3a, 4.4 case 5; <see cref="RealtimeConnectionController.RoomEndedByHost"/>, transport-agnostic:
/// the room left while this game was a client in it, not by its own leave; or a client's recovery refused because the room
/// has gone), a recovery that gave up, a reload of the host's world that failed, a removal by the host (5.5). It says why,
/// with <b>Save and play offline</b>, <b>Save and quit to menu</b> and <b>Save and exit game</b>: the game's own manual save (a
/// new save: the game never writes over one of the same name), then this world played on offline, the main menu as the
/// Lorebook's quit goes there, or the game closed. There is no host migration (BUG-65, the user, 2026-11-29); the world
/// runs on, out of the room, until the answer.</item>
/// <item><b>The host cut off</b> (its recovery gave up, <see cref="Kind.HostGaveUp"/>): "Could not reconnect. The other
/// players can no longer reach your world." with <b>Save</b>: the game's manual save, then this world played on offline (it
/// can be hosted again from the pause menu, 5.8).</item>
/// <item><b>A drop</b> (4.4; <see cref="RealtimeConnectionController.RecoveryStarted"/> / <c>RecoveryEnded</c>): "Connection
/// lost. Reconnecting…" as a banner (this mod's own overlay, no button, not a modal: it stays up across the world reload
/// that follows a client's rejoin) while the recovery runs; a client back in the room keeps it, saying it loads the host's
/// world, until its join handshake is synced. A recovery that gives up: "Could not reconnect to the host. You are now
/// playing offline in a copy of their world." (the host's: "Could not reconnect. You are now playing offline."). A host
/// back in its room: "Reconnected. Your room is open again; the others need to join again."</item>
/// <item><b>Hosting from inside a world</b> (5.8, the pause menu's Host Multiplayer, <see cref="LorebookHostButton"/>): that this
/// world is open to others and the room name they join with, or why it could not be opened (<see cref="Tell"/>).</item>
/// <item><b>Removed by the host</b> (5.5, the Lorebook's Players tab, <see cref="LorebookPlayersPage"/>): "The host has removed you from
/// the room." with the three choices above (<see cref="TellRemoved"/>).</item>
/// </list>
/// A message (with an OK button, or the host-left prompt's two) waits until the player is free in the world (the game's <c>InGameState</c> is the current
/// state: no dialogue, menu, cutscene or night) and shows in the game's own modal (<c>ModalUI</c>, with a copy of the game's
/// DLC popup: the message and one OK button; this mod's own panel if the popup is not found). One waits at a time (the
/// latest). It is only queued when this game is in a world (or loading one); a join or host of a new room, or the main menu,
/// drops one not yet shown.
/// </summary>
public class SessionNotice : MonoBehaviour
{
    public enum Kind
    {
        HostLeft,
        GaveUp,
        HostGaveUp,
        RoomOpenAgain,
        ResyncFailed,

        /// <summary>5.8: this world is now hosted (the text says the room's name: <see cref="Tell"/>).</summary>
        Hosting,

        /// <summary>5.8: hosting from inside the world failed (the text says why).</summary>
        HostFailed,

        /// <summary>5.5: the host removed this player from the room (the Players panel's Remove).</summary>
        Removed,

        /// <summary>F-57: a friend's invite (or Join Game) while playing alone or hosting: Save and join, or Not now.</summary>
        FriendInvite,

        /// <summary>F-57: a friend's invite while a client of another room: Leave and join, or Not now.</summary>
        FriendInviteInRoom,

        /// <summary>F-57: a friend's request that could not be followed (the text says why).</summary>
        FriendInviteFailed,

        /// <summary>BUG-97: some or all of this world's other players could not be read from its save and are kept as they were (the text says which).</summary>
        RecordsKept,
    }

    public static string TextOf(Kind kind) => kind switch
    {
        Kind.HostLeft => "The host has left.\nYour copy of the world is saved as one of your own saves first.",
        Kind.GaveUp => "Could not reconnect to the host.\nYour copy of the world is saved as one of your own saves first.",
        Kind.HostGaveUp => "Could not reconnect.\nThe other players can no longer reach your world.",
        Kind.RoomOpenAgain => "Reconnected. Your room is open again.",
        Kind.ResyncFailed => "Could not reload the host's world.\nYour copy of the world is saved as one of your own saves first.",
        Kind.Hosting => "You are hosting this world.\nOther players can join it with its room name.",
        Kind.HostFailed => "Could not open this world to other players.",
        Kind.Removed => "The host has removed you from the room.\nYour copy of the world is saved as one of your own saves first.",
        Kind.FriendInvite => "A friend invited you to their world.\nSave this world and join them?",
        Kind.FriendInviteInRoom => "A friend invited you to their world.\nLeave this world and join them?",
        Kind.FriendInviteFailed => "Could not join your friend's world.",
        Kind.RecordsKept => "This world's other players could not be read from the save.\nThey are kept in the save as they are.",
        _ => "",
    };

    public const string ReconnectingText = "Connection lost. Reconnecting…";
    public const string LoadingHostWorldText = "Reconnected. Loading the host's world…";
    public const string ResyncText = "Out of step with the host. Reloading the host's world…";

    // How long the banner waits for a rejoined client's handshake before going anyway
    private const float BannerSyncWaitSeconds = 150f;

    private static SessionNotice s_Instance;

    private RealtimeConnectionController m_Connection;
    private bool m_Pending;
    private Kind m_PendingKind;
    private string m_PendingText; // a message of its own instead of TextOf(kind), or null
    private string m_PendingWhy;
    private float m_PendingSince;
    private bool m_PendingInRoom; // in a room when it was queued (the host back in its room, a test): a room then is not news
    private ModalUIInstance m_Modal;
    private GameObject m_Content;
    private Kind m_ShowingKind;
    private string m_ShowingText;
    private bool m_ShowingPrompt;

    /// <summary>A prompt's answers (every one saves first).</summary>
    public enum Choice
    {
        PlayOffline,
        QuitToMenu,
        ExitGame,

        /// <summary>The host's: save, and play on.</summary>
        Save,

        /// <summary>F-57: the game's manual save, out of the room, the main menu, then the friend's room joined.</summary>
        SaveAndJoin,

        /// <summary>F-57, a client of another room: out of it (no save: the host keeps its record), the main menu, then the friend's room.</summary>
        LeaveAndJoin,

        /// <summary>F-57: the invite turned down; nothing changes.</summary>
        NotNow,
    }

    public static string LabelOf(Choice choice) => choice switch
    {
        Choice.PlayOffline => "Save and play offline",
        Choice.QuitToMenu => "Save and quit to menu",
        Choice.ExitGame => "Save and exit game",
        Choice.Save => "Save",
        Choice.SaveAndJoin => "Save and join",
        Choice.LeaveAndJoin => "Leave and join",
        Choice.NotNow => "Not now",
        _ => "",
    };

    /// <summary>The answers a message offers: a client out of the room three, the host cut off one; null: a message with OK.</summary>
    public static Choice[] ChoicesOf(Kind kind) => kind switch
    {
        Kind.HostLeft or Kind.GaveUp or Kind.ResyncFailed or Kind.Removed => new[] { Choice.PlayOffline, Choice.QuitToMenu, Choice.ExitGame },
        Kind.HostGaveUp => new[] { Choice.Save },
        Kind.FriendInvite => new[] { Choice.SaveAndJoin, Choice.NotNow },
        Kind.FriendInviteInRoom => new[] { Choice.LeaveAndJoin, Choice.NotNow },
        _ => null,
    };

    // A prompt's answer: saving, then playing on, the main menu or closing the game
    private static bool s_Leaving;
    private static string s_LastAnswer;
    private static string s_LastSave;

    private GameObject m_Banner;
    private TextMeshProUGUI m_BannerText;
    private bool m_BannerUntilSynced;
    private float m_BannerSince;

    // For the control tools (multiplayer_status notices)
    private static int s_RoomsEnded;
    private static int s_Shown;
    private static int s_Dropped;
    private static int s_BannersShown;
    private static string s_LastEvent;
    private static string s_LastStyle;
    private static readonly List<string> s_Log = new List<string>();

    /// <summary>The notices' state, for <c>multiplayer_status</c>.</summary>
    public static object Report()
    {
        SessionNotice notice = s_Instance;
        return new
        {
            pending = notice != null && notice.m_Pending ? notice.m_PendingKind.ToString() : null,
            pendingWhy = notice != null && notice.m_Pending ? notice.m_PendingWhy : null,
            pendingSeconds = notice != null && notice.m_Pending ? Math.Round(Time.realtimeSinceStartup - notice.m_PendingSince, 1) : 0,
            showing = notice != null && notice.m_Modal != null ? notice.m_ShowingKind.ToString() : null,
            showingText = notice != null && notice.m_Modal != null ? notice.m_ShowingText : null,
            banner = notice != null && notice.m_Banner != null && notice.m_Banner.activeSelf ? notice.m_BannerText.text : null,
            bannerUntilSynced = notice != null && notice.m_BannerUntilSynced,
            roomsEnded = s_RoomsEnded,
            shown = s_Shown,
            dropped = s_Dropped,
            bannersShown = s_BannersShown,
            lastEvent = s_LastEvent,
            // "game" = the game's DLC popup with the message; "own" = this mod's own panel (the popup was not found)
            lastStyle = s_LastStyle,
            prompt = notice != null && notice.m_Modal != null && notice.m_ShowingPrompt ? ChoicesOf(notice.m_ShowingKind).Select(LabelOf).ToList() : null,
            leaving = s_Leaving,
            lastAnswer = s_LastAnswer,
            lastSave = s_LastSave,
            log = s_Log.ToList(),
        };
    }

    /// <summary>Test aid: queue a message as if it had happened (it shows once the player is free in the world).</summary>
    public static bool TestQueue(Kind kind)
    {
        if (s_Instance == null)
        {
            return false;
        }

        s_Instance.Queue(kind, "test aid");
        return true;
    }

    /// <summary>Test aid: show or hide the reconnecting banner.</summary>
    public static bool TestBanner(bool show)
    {
        if (s_Instance == null)
        {
            return false;
        }

        if (show)
        {
            s_Instance.ShowBanner(ReconnectingText, untilSynced: false);
        }
        else
        {
            s_Instance.HideBanner("test aid");
        }

        return true;
    }

    /// <summary>Closes the message showing, as its OK button does (not the host-left prompt: <see cref="Answer"/>). Whether one was showing.</summary>
    public static bool Dismiss()
    {
        if (s_Instance == null || s_Instance.m_Modal == null || s_Instance.m_ShowingPrompt)
        {
            return false;
        }

        s_Instance.Close("dismissed by a tool");
        return true;
    }

    /// <summary>Test aid: presses one of the prompt's answers. Whether the prompt showing offers it.</summary>
    public static bool Answer(Choice choice)
    {
        if (s_Instance == null || s_Instance.m_Modal == null || !s_Instance.m_ShowingPrompt ||
            ChoicesOf(s_Instance.m_ShowingKind)?.Contains(choice) != true)
        {
            return false;
        }

        s_Instance.Answered(choice, "pressed by a tool");
        return true;
    }

    private void Start()
    {
        s_Instance = this;
        if (RealtimeManager.Instance != null)
        {
            m_Connection = RealtimeManager.Instance.Connection;
        }

        if (m_Connection == null)
        {
            Debug.LogWarning("[SessionNotice] No connection controller: the host leaving and drops will not be shown.");
            return;
        }

        m_Connection.RoomEndedByHost += OnRoomEndedByHost;
        m_Connection.RecoveryStarted += OnRecoveryStarted;
        m_Connection.RecoveryEnded += OnRecoveryEnded;
    }

    private void OnDestroy()
    {
        if (m_Connection != null)
        {
            m_Connection.RoomEndedByHost -= OnRoomEndedByHost;
            m_Connection.RecoveryStarted -= OnRecoveryStarted;
            m_Connection.RecoveryEnded -= OnRecoveryEnded;
        }

        if (s_Instance == this)
        {
            s_Instance = null;
        }
    }

    // ------------------------------------------------------------------ what happened

    /// <summary>4.2: a client reloads the host's world after a gap in the host's packets (<see cref="HostResync"/>).</summary>
    internal static void OnResyncStarted()
    {
        if (s_Instance != null && InWorldOrLoading(out _))
        {
            s_Instance.ShowBanner(ResyncText, untilSynced: false);
        }
    }

    /// <summary>4.2: back in the room; the banner stays until the join handshake has loaded the host's world.</summary>
    internal static void OnResyncJoined()
    {
        if (s_Instance != null && s_Instance.m_Banner != null && s_Instance.m_Banner.activeSelf)
        {
            s_Instance.ShowBanner(ResyncText, untilSynced: true);
        }
    }

    /// <summary>
    /// BUG-96 (E-1.16): a rejoin (after a drop, a resync) asked for the host's world and it never started to arrive: the join
    /// gave up and left the room. A player in a world is told and chooses as when the recovery gives up.
    /// </summary>
    internal static void OnWorldNeverCame(string why)
    {
        if (s_Instance != null && InWorldOrLoading(out _))
        {
            s_Instance.HideBanner("the host's world never came");
            s_Instance.QueueInWorld(Kind.GaveUp, why);
        }
    }

    /// <summary>4.2: the reload could not get back into the room.</summary>
    internal static void OnResyncFailed(string why)
    {
        if (s_Instance != null)
        {
            s_Instance.HideBanner("the resync failed");
            s_Instance.QueueInWorld(Kind.ResyncFailed, why);
        }
    }

    private void OnRoomEndedByHost(string roomName)
    {
        s_RoomsEnded++;
        QueueInWorld(Kind.HostLeft, $"the host of '{roomName}' left");
    }

    private void OnRecoveryStarted(bool inRoom, bool hosted)
    {
        if (!inRoom)
        {
            Event("the connection dropped out of a room: reconnecting quietly");
            return;
        }

        if (!InWorldOrLoading(out TotsSystemGameStates.RunningState running))
        {
            Event($"the connection dropped in {running}: no banner");
            return;
        }

        ShowBanner(ReconnectingText, untilSynced: false);
    }

    private void OnRecoveryEnded(RealtimeConnectionController.RecoveryOutcome outcome, bool inRoom, bool hosted)
    {
        switch (outcome)
        {
            case RealtimeConnectionController.RecoveryOutcome.Rejoined when !hosted:
                // The host's world comes next and loads in place of this one: the banner says so until the handshake is done
                if (m_Banner != null && m_Banner.activeSelf)
                {
                    ShowBanner(LoadingHostWorldText, untilSynced: true);
                }

                break;

            case RealtimeConnectionController.RecoveryOutcome.Rejoined:
                HideBanner("the host is back in its room");
                QueueInWorld(Kind.RoomOpenAgain, "the host's room is open again");
                break;

            case RealtimeConnectionController.RecoveryOutcome.RoomGone:
                HideBanner("the room has gone");
                s_RoomsEnded++;
                QueueInWorld(Kind.HostLeft, "the room had gone when this client got back");
                break;

            case RealtimeConnectionController.RecoveryOutcome.GaveUp:
                HideBanner("the recovery gave up");
                if (inRoom)
                {
                    QueueInWorld(hosted ? Kind.HostGaveUp : Kind.GaveUp, "the recovery gave up");
                }

                break;

            default:
                HideBanner("the recovery ended: " + outcome);
                break;
        }
    }

    /// <summary>
    /// Shows a message of this kind with its own text once the player is free in the world (5.8: hosting from the pause menu).
    /// Queued after the room was created, so a room this game is in now does not drop it.
    /// </summary>
    internal static void Tell(Kind kind, string text, string why)
    {
        if (s_Instance == null)
        {
            Debug.LogWarning($"[SessionNotice] {kind} not shown (no notice component): {text}");
            return;
        }

        s_Instance.QueueInWorld(kind, why, text);
    }

    /// <summary>
    /// F-57: asks the player a question of this kind (its answers, <see cref="ChoicesOf"/>) with its own text, once they are free
    /// in the world. Unlike the others it is not dropped when this game is in a room (a friend's invite comes in one too).
    /// </summary>
    internal static void Ask(Kind kind, string text, string why)
    {
        if (s_Instance == null)
        {
            Debug.LogWarning($"[SessionNotice] {kind} not asked (no notice component): {text}");
            FriendInvites.Answered(false);
            return;
        }

        s_Instance.QueueInWorld(kind, why, text);
        s_Instance.m_PendingInRoom = true;
    }

    /// <summary>5.5: this game has left the room the host removed it from (<see cref="RealtimeService.HostPacketService"/>).</summary>
    internal static void TellRemoved(string room)
    {
        if (s_Instance == null)
        {
            Debug.LogWarning("[SessionNotice] Removed not shown (no notice component)");
            return;
        }

        s_Instance.QueueInWorld(Kind.Removed, $"the host removed this player from '{room}'");
    }

    /// <summary>6.9: notices a server wrote to its log instead of showing (nobody could press their button).</summary>
    public static int LoggedOnServer { get; private set; }

    private void QueueInWorld(Kind kind, string why, string text = null)
    {
        if (HeadlessServer.IsServer)
        {
            // 6.9: a server never shows a modal: nobody is there to close it, and the night and the clock would wait behind it
            LoggedOnServer++;
            Event($"{kind} ({why}): logged, not shown (server)");
            Debug.Log($"[SessionNotice] Server: {kind}: {(text ?? TextOf(kind)).Replace("\n", " ")} ({why})");
            return;
        }

        if (!InWorldOrLoading(out TotsSystemGameStates.RunningState running))
        {
            // Still in the main menu (a join's wait for the host's world ends and logs it): no world to carry on in
            Event($"{kind} ({why}) while this game was in {running}: nothing to show");
            return;
        }

        Queue(kind, why, text);
    }

    private void Queue(Kind kind, string why, string text = null)
    {
        if (m_Pending)
        {
            s_Dropped++;
            Event($"{m_PendingKind} replaced by {kind} before it showed");
        }

        m_Pending = true;
        m_PendingKind = kind;
        m_PendingText = text;
        m_PendingWhy = why;
        m_PendingSince = Time.realtimeSinceStartup;
        m_PendingInRoom = RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom;
        Event($"{kind} queued ({why}): it shows once the player is free in the world");
    }

    private void Update()
    {
        try
        {
            UpdateBanner();
            UpdatePending();
        }
        catch (Exception e)
        {
            m_Pending = false;
            Debug.LogError("[SessionNotice] " + e);
        }
    }

    private void UpdatePending()
    {
        if (!m_Pending)
        {
            return;
        }

        bool inRoom = RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom;
        if (inRoom && !m_PendingInRoom)
        {
            // In a room again since it was queued (joined or hosting): old news
            Drop("this game is in a room again");
            return;
        }

        TotsSystemGameStates.RunningState running = RunningState();
        if (running == TotsSystemGameStates.RunningState.FrontEnd)
        {
            Drop("back in the main menu");
            return;
        }

        if (running != TotsSystemGameStates.RunningState.InWorld || !PlayerIsFree() || m_Modal != null)
        {
            return;
        }

        m_Pending = false;
        Show(m_PendingKind, m_PendingText);
    }

    private void Drop(string why)
    {
        if (m_PendingKind is Kind.FriendInvite or Kind.FriendInviteInRoom)
        {
            FriendInvites.Answered(false);
        }

        m_Pending = false;
        s_Dropped++;
        Event($"{m_PendingKind} not shown: {why}");
    }

    private static bool InWorldOrLoading(out TotsSystemGameStates.RunningState running)
    {
        running = RunningState();
        return running == TotsSystemGameStates.RunningState.InWorld || running == TotsSystemGameStates.RunningState.Loading;
    }

    private static TotsSystemGameStates.RunningState RunningState()
    {
        return Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates system) && system != null
            ? system.Current
            : TotsSystemGameStates.RunningState.Undefined;
    }

    /// <summary>
    /// The player walks the world with nothing on top: the current state is the game's <c>InGame</c> or, as when walking about,
    /// its <c>Interaction</c> state's <c>Default</c> (not the backpack, map, tool wheel, a dialogue, a cutscene or the night).
    /// </summary>
    internal static bool PlayerIsFree()
    {
        return Singleton<GameStateManager>.TryGetInstance(out GameStateManager states) && states != null &&
               Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates game) && game != null &&
               states.CurrentState != null &&
               (states.CurrentState == game.InGameState || states.CurrentState == game.InteractionGameState.DefaultState);
    }

    // ------------------------------------------------------------------ the banner (a drop)

    private void ShowBanner(string text, bool untilSynced)
    {
        if (m_Banner == null)
        {
            m_Banner = MakeBanner(out m_BannerText);
        }

        bool wasUp = m_Banner.activeSelf;
        m_BannerText.text = text;
        m_BannerUntilSynced = untilSynced;
        m_BannerSince = Time.realtimeSinceStartup;
        m_Banner.SetActive(true);
        if (!wasUp)
        {
            s_BannersShown++;
        }

        Event($"banner: \"{text}\"");
    }

    private void HideBanner(string why)
    {
        m_BannerUntilSynced = false;
        if (m_Banner == null || !m_Banner.activeSelf)
        {
            return;
        }

        m_Banner.SetActive(false);
        Event("banner hidden: " + why);
    }

    private void UpdateBanner()
    {
        if (!m_BannerUntilSynced || m_Banner == null || !m_Banner.activeSelf)
        {
            return;
        }

        SyncPacketService sync = RealtimeManager.Instance != null ? RealtimeManager.Instance.GetComponent<SyncPacketService>() : null;
        SyncPacketService.JoinPhase phase = sync != null ? sync.Phase : SyncPacketService.JoinPhase.None;
        if (phase == SyncPacketService.JoinPhase.Synced)
        {
            HideBanner("the host's world has loaded");
        }
        else if (phase == SyncPacketService.JoinPhase.Failed || phase == SyncPacketService.JoinPhase.None)
        {
            HideBanner($"the join handshake ended ({phase})");
        }
        else if (Time.realtimeSinceStartup - m_BannerSince > BannerSyncWaitSeconds)
        {
            HideBanner($"no sync after {BannerSyncWaitSeconds:0} s ({phase})");
        }
    }

    /// <summary>A strip across the top of the screen, over everything (the loading screen too), that takes no input.</summary>
    private GameObject MakeBanner(out TextMeshProUGUI text)
    {
        GameObject root = new GameObject("Multiplayer_SessionBanner", typeof(RectTransform));
        root.transform.SetParent(transform, false);
        root.SetActive(false);
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32001;
        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        Image strip = NewChild<Image>(root.transform, "Strip");
        strip.color = new Color(0.12f, 0.1f, 0.08f, 0.8f);
        strip.raycastTarget = false;
        Stretch(strip.rectTransform, new Vector2(0.3f, 0.88f), new Vector2(0.7f, 0.95f));

        text = NewChild<TextMeshProUGUI>(strip.transform, "Text");
        text.color = new Color(0.97f, 0.93f, 0.82f, 1f);
        text.fontSize = 34;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        Stretch(text.rectTransform, Vector2.zero, Vector2.one);
        return root;
    }

    // ------------------------------------------------------------------ the modal (a message with OK)

    private void Show(Kind kind, string text = null)
    {
        if (m_Modal != null)
        {
            return; // one is already up
        }

        string message = text ?? TextOf(kind);
        m_ShowingText = message;
        Choice[] choices = ChoicesOf(kind);
        m_ShowingPrompt = choices != null;
        GameStateManager.GameState parent = Singleton<GameStateManager>.Instance.CurrentState;
        m_Content = MakeFromGamePopup(message, choices, out Button ok);
        s_LastStyle = m_Content != null ? "game" : "own";
        if (m_Content == null)
        {
            m_Content = MakeOwnPanel(message, choices, out ok);
        }

        Button okButton = ok;
        m_ShowingKind = kind;
        m_Modal = ModalUI.Show(parent, m_Content, ModalUIContents.CreationMode.UseGameObject, _ =>
        {
            // Selected, so a gamepad's confirm presses it
            if (okButton != null && EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(okButton.gameObject);
                okButton.Select();
            }
        });
        s_Shown++;
        Event($"{kind} shown ({s_LastStyle} style): \"{message.Replace("\n", " ")}\"");
    }

    private void Close(string how)
    {
        if (m_Modal != null)
        {
            try
            {
                m_Modal.Close();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SessionNotice] Closing the modal: " + e.Message);
            }

            m_Modal = null;
        }

        if (m_Content != null)
        {
            Destroy(m_Content);
            m_Content = null;
        }

        Event($"{m_ShowingKind} closed: {how}");
    }

    /// <summary>
    /// A copy of the game's DLC popup (<c>DLCManager.m_DLCPurchasedModalTemplate</c>: a message and Resume / Quit buttons,
    /// shown the way <c>DLCManager.ShowPurchasedDLCPopup</c> shows it), with this message, its Resume button saying OK and
    /// its Quit button hidden. Null when the template is not there or not as expected.
    /// </summary>
    private GameObject MakeFromGamePopup(string message, Choice[] choices, out Button ok)
    {
        ok = null;
        if (!Singleton<DLCManager>.TryGetInstance(out DLCManager dlc) || dlc == null || dlc.m_DLCPurchasedModalTemplate == null)
        {
            Event("the game's popup template is not there: using this mod's own panel");
            return null;
        }

        DLCPurchasedModal popup = Instantiate(dlc.m_DLCPurchasedModalTemplate, dlc.transform);
        GameObject root = popup.gameObject;
        root.name = "Multiplayer_SessionNotice";
        root.SetActive(false); // ModalUI shows it
        try
        {
            // A message's OK is the popup's Resume (its callback); a prompt's buttons answer through listeners of their own
            popup.Init(_ => Close("OK"));

            // The message: the texts outside the buttons. The one shown (on under the popup's root) with the largest box says it,
            // the others are emptied (the popup's heading text is off: the first text found said nothing, seen 2026-11-22)
            List<TMP_Text> texts = root.GetComponentsInChildren<TMP_Text>(true)
                .Where(t => t.GetComponentInParent<Button>(true) == null && !string.IsNullOrWhiteSpace(t.text))
                .ToList();
            TMP_Text body = texts.Where(t => OnUnder(t.transform, root.transform))
                .OrderByDescending(t => t.rectTransform.rect.width * t.rectTransform.rect.height)
                .FirstOrDefault();
            if (body == null)
            {
                Event($"the game's popup has no message text shown (texts: {string.Join(", ", texts.Select(t => t.name))}): using this mod's own panel");
                Destroy(root);
                return null;
            }

            foreach (TMP_Text text in texts)
            {
                SetText(text, text == body ? message : "");
            }

            // The buttons: Resume (its onClick runs DLCPurchasedModal.Resume) becomes OK, Quit is hidden. A prompt: Resume
            // gives its first answer, Quit its second, copies of Resume the others, each answering through a listener of its
            // own (the popup's own calls switched off), in the answers' order
            Button[] buttons = root.GetComponentsInChildren<Button>(true);
            Button quit = null;
            foreach (Button button in buttons)
            {
                string method = PersistentMethods(button).FirstOrDefault(m => m == nameof(DLCPurchasedModal.Resume) || m == nameof(DLCPurchasedModal.Quit));
                if (method == nameof(DLCPurchasedModal.Resume) && ok == null)
                {
                    ok = button;
                }
                else if (method == nameof(DLCPurchasedModal.Quit) && quit == null)
                {
                    quit = button;
                    button.gameObject.SetActive(false);
                }
                else
                {
                    button.gameObject.SetActive(false);
                }
            }

            if (ok == null || (choices != null && choices.Length > 1 && quit == null))
            {
                Event($"the game's popup has no {(ok == null ? "Resume" : "Quit")} button (buttons: {string.Join(", ", buttons.Select(b => b.name))}): using this mod's own panel");
                Destroy(root);
                return null;
            }

            if (choices == null)
            {
                foreach (TMP_Text label in ok.GetComponentsInChildren<TMP_Text>(true))
                {
                    SetText(label, "OK");
                }
            }
            else
            {
                Button template = ok;
                List<Button> made = new List<Button>();
                for (int i = 0; i < choices.Length; i++)
                {
                    Button button = i == 0 ? ok : i == 1 ? quit : Instantiate(template, template.transform.parent);
                    if (i > 1)
                    {
                        // A copy is not one of the popup's intro animations: shown as the others end up
                        foreach (MonoBehaviour tween in button.GetComponents<MonoBehaviour>().Where(m => m != null && m.GetType().Name == "IntroTween"))
                        {
                            DestroyImmediate(tween);
                        }

                        button.transform.localScale = Vector3.one;
                        CanvasGroup group = button.GetComponent<CanvasGroup>();
                        if (group != null)
                        {
                            group.alpha = 1f;
                        }
                    }

                    made.Add(button);
                    button.gameObject.SetActive(true);
                    button.name = "Multiplayer_" + choices[i];
                    for (int j = 0; j < button.onClick.GetPersistentEventCount(); j++)
                    {
                        button.onClick.SetPersistentListenerState(j, UnityEngine.Events.UnityEventCallState.Off);
                    }

                    Choice choice = choices[i];
                    button.onClick.AddListener(() => Answered(choice, LabelOf(choice)));
                    foreach (TMP_Text label in button.GetComponentsInChildren<TMP_Text>(true))
                    {
                        SetText(label, LabelOf(choice));
                    }

                    button.transform.SetSiblingIndex(template.transform.parent.childCount - 1); // laid out in the answers' order
                }

                // A gamepad's left and right go along the row
                for (int i = 0; i < made.Count; i++)
                {
                    Navigation navigation = made[i].navigation;
                    navigation.mode = Navigation.Mode.Explicit;
                    navigation.selectOnLeft = i > 0 ? made[i - 1] : null;
                    navigation.selectOnRight = i < made.Count - 1 ? made[i + 1] : null;
                    navigation.selectOnUp = null;
                    navigation.selectOnDown = null;
                    made[i].navigation = navigation;
                }
            }

            Event($"the game's popup: message in '{body.name}' ({body.rectTransform.rect.width:0}x{body.rectTransform.rect.height:0}), {texts.Count - 1} other text(s) emptied ({string.Join(", ", texts.Where(t => t != body).Select(t => t.name + (OnUnder(t.transform, root.transform) ? "" : " (off)")))}), " +
                  (choices != null ? $"{choices.Length} answer(s): {string.Join(", ", choices.Select(LabelOf))}" : $"OK is '{ok.name}', {buttons.Length - 1} button(s) hidden"));
            return root;
        }
        catch (Exception e)
        {
            Event("the game's popup could not be changed (" + e.Message + "): using this mod's own panel");
            Destroy(root);
            return null;
        }
    }

    /// <summary>Whether the object and its parents up to (not including) the root are on: shown once the root is.</summary>
    private static bool OnUnder(Transform transform, Transform root)
    {
        for (Transform t = transform; t != null && t != root; t = t.parent)
        {
            if (!t.gameObject.activeSelf)
            {
                return false;
            }
        }

        return true;
    }

    private static IEnumerable<string> PersistentMethods(Button button)
    {
        for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
        {
            yield return button.onClick.GetPersistentMethodName(i);
        }
    }

    private static void SetText(TMP_Text text, string value)
    {
        LocalizedText localized = text.GetComponent<LocalizedText>();
        if (localized != null)
        {
            localized.enabled = false; // or it puts its own words back
        }

        text.text = value;
    }

    /// <summary>This mod's own panel, used when the game's popup is not found: a dimmed screen, the message and OK (the prompt's two buttons).</summary>
    private GameObject MakeOwnPanel(string message, Choice[] choices, out Button ok)
    {
        GameObject root = new GameObject("Multiplayer_SessionNotice", typeof(RectTransform));
        root.SetActive(false);
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        root.AddComponent<GraphicRaycaster>();

        Image dim = NewChild<Image>(root.transform, "Dim");
        dim.color = new Color(0f, 0f, 0f, 0.5f);
        Stretch(dim.rectTransform, Vector2.zero, Vector2.one);

        Image panel = NewChild<Image>(root.transform, "Panel");
        panel.color = new Color(0.93f, 0.88f, 0.76f, 1f);
        Stretch(panel.rectTransform, new Vector2(0.3f, 0.35f), new Vector2(0.7f, 0.65f));

        TextMeshProUGUI text = NewChild<TextMeshProUGUI>(panel.transform, "Message");
        text.text = message;
        text.color = new Color(0.2f, 0.15f, 0.1f, 1f);
        text.fontSize = 36;
        text.alignment = TextAlignmentOptions.Center;
        Stretch(text.rectTransform, new Vector2(0.05f, 0.35f), new Vector2(0.95f, 0.95f));

        Button MakeButton(string name, string text, Vector2 min, Vector2 max, UnityEngine.Events.UnityAction onClick)
        {
            Image buttonImage = NewChild<Image>(panel.transform, name);
            buttonImage.color = new Color(0.36f, 0.45f, 0.25f, 1f);
            Stretch(buttonImage.rectTransform, min, max);
            Button button = buttonImage.gameObject.AddComponent<Button>();
            button.targetGraphic = buttonImage;
            button.onClick.AddListener(onClick);

            TextMeshProUGUI label = NewChild<TextMeshProUGUI>(buttonImage.transform, "Label");
            label.text = text;
            label.color = Color.white;
            label.fontSize = 32;
            label.alignment = TextAlignmentOptions.Center;
            Stretch(label.rectTransform, Vector2.zero, Vector2.one);
            return button;
        }

        if (choices != null)
        {
            ok = null;
            float width = 0.9f / choices.Length;
            for (int i = 0; i < choices.Length; i++)
            {
                Choice choice = choices[i];
                Button button = MakeButton(choice.ToString(), LabelOf(choice), new Vector2(0.05f + i * width + 0.01f, 0.08f),
                    new Vector2(0.05f + (i + 1) * width - 0.01f, 0.28f), () => Answered(choice, LabelOf(choice)));
                ok ??= button;
            }
        }
        else
        {
            ok = MakeButton("OK", "OK", new Vector2(0.4f, 0.08f), new Vector2(0.6f, 0.28f), () => Close("OK"));
        }

        return root;
    }

    // ------------------------------------------------------------------ the host-left prompt's answer (4.4 case 5)

    private void Answered(Choice choice, string how)
    {
        Close(how);
        s_LastAnswer = LabelOf(choice);
        if (choice is Choice.SaveAndJoin or Choice.LeaveAndJoin or Choice.NotNow)
        {
            FriendInvites.Answered(choice != Choice.NotNow);
            if (choice == Choice.NotNow)
            {
                return;
            }
        }

        LeaveWorld(choice).Forget();
    }

    /// <summary>
    /// The player answered a prompt: the game's own manual save first (the pause menu's: its save screen, a new save named
    /// after the hobbit and the date, never written over another), then this world played on (offline), the main menu as the
    /// Lorebook's quit goes there, or the game closed as the main menu's Quit does.
    /// </summary>
    private static async UniTaskVoid LeaveWorld(Choice choice)
    {
        if (s_Leaving)
        {
            return;
        }

        s_Leaving = true;
        try
        {
            // A client of a room cannot save (only the host writes, G-20): the host keeps its record
            s_LastSave = choice == Choice.LeaveAndJoin ? "not saved: the host keeps this player's things" : await SaveCopy();
            Event($"{LabelOf(choice)}: {s_LastSave}");

            bool inWorld = Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates system) && system != null &&
                           system.Current == TotsSystemGameStates.RunningState.InWorld;
            if (!inWorld || !Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates game) || game == null)
            {
                return;
            }

            switch (choice)
            {
                case Choice.QuitToMenu:
                    Event("back to the main menu");
                    game.RestartGame();
                    break;
                case Choice.ExitGame:
                    Event("closing the game");
                    game.ExitGame();
                    break;
                case Choice.SaveAndJoin:
                case Choice.LeaveAndJoin:
                    // Out of the room first (a host's leave ends it for the others, as its quit would), then the main
                    // menu, where FriendInvites joins the friend's room
                    if (RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom)
                    {
                        Event("leaving the room for a friend's");
                        await RealtimeManager.Instance.Connection.LeaveRoom();
                    }

                    Event("back to the main menu, to join a friend's room");
                    game.RestartGame();
                    break;
                default:
                    Event("playing on offline");
                    break;
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[SessionNotice] Saving, then {choice}: " + e);
        }
        finally
        {
            s_Leaving = false;
        }
    }

    /// <summary>The game's manual save, waited for (at most a minute). Says what was written.</summary>
    private static async UniTask<string> SaveCopy()
    {
        SaveGameManager saves = SaveGameManager.Instance;
        if (saves == null)
        {
            return "not saved: the game's save manager is not there";
        }

        // A save already under way (an autosave) finishes first
        float start = Time.realtimeSinceStartup;
        while (!saves.IsIdle && Time.realtimeSinceStartup - start < 30f)
        {
            await UniTask.Yield();
        }

        string name = TotsSaveUtils.GetSaveName();
        bool manual = saves.CanManualSave() && Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates game) && game != null;
        if (manual)
        {
            Singleton<TotsGameStates>.Instance.SaveGame(); // the pause menu's save, with its save screen
        }
        else if (string.IsNullOrEmpty(name) || saves.SaveGame(name, SaveGameManager.SaveType.Manual) == null)
        {
            return "not saved: the game would not save now";
        }

        // Started (the save state enters a frame later), then done
        float wait = Time.realtimeSinceStartup;
        while (saves.IsIdle && Time.realtimeSinceStartup - wait < 3f)
        {
            await UniTask.Yield();
        }

        if (saves.IsIdle)
        {
            return "not saved: the save did not start";
        }

        wait = Time.realtimeSinceStartup;
        while (!saves.IsIdle && Time.realtimeSinceStartup - wait < 60f)
        {
            await UniTask.Yield();
        }

        // The save screen closes itself once the save is done
        await UniTask.DelayFrame(5);
        string written = saves.m_FileSystem?.GetMostRecentSaveFile()?.DisplayName ?? name;
        return saves.IsIdle ? $"saved as \"{written}\"" + (manual ? "" : " (directly: the game's save screen was not available)") : "the save had not finished after a minute";
    }

    private static T NewChild<T>(Transform parent, string name) where T : Component
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.AddComponent<T>();
    }

    private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void Event(string what)
    {
        s_LastEvent = what;
        s_Log.Add($"{DateTime.Now:HH:mm:ss} {what}");
        if (s_Log.Count > 30)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[SessionNotice] " + what);
    }
}
