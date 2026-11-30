using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.Scripts.DLC;
using TotS.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>
/// The main menu's Multiplayer screen (BACKLOG 5.9). The main menu's Multiplayer button opens it instead of joining at once.
/// It edits the settings a session needs, the player's name (<c>Photon</c> / <c>Player Name</c>: the room's player list, chat,
/// the host's messages, the room list; since A-17 the tag over a hobbit is its in-game name), the room name (<c>Photon</c> /
/// <c>Room Name</c>, how players find each other) and the room's password (<c>Photon</c> / <c>Room Password</c>, part 2: empty
/// for none; the one the hosted room asks for, and the one offered when joining, as the room name is both;
/// <see cref="RoomPassword"/>), saved to the same config entries the Mods tab edits, and offers:
/// <list type="bullet">
/// <item><b>Join</b>: joins the room by name (<see cref="FrontEndMainMenuPagePatches.JoinRoom"/>) and waits for the host's
/// world; a failure is shown on the screen with the reason in words (no such room, full, closed, the room needs a password
/// or it is wrong, refused by the host for a different build, the world not arriving, not connected) and the player can try
/// again.</item>
/// <item>Opened by the main menu's <b>Host Game</b> (1.12, <see cref="Mode.Host"/>), in place of Join and the open rooms:
/// the room's options (listed publicly, everyone goes to bed) and <b>New Game</b> / <b>Continue</b> / <b>Load Game</b>: the
/// game's own, hosted under the room name (a new game once the game's opening is over, <see cref="NewGameHosting"/>; a save
/// as it loads, <see cref="FrontEndMainMenuPagePatches"/>). The main menu's own buttons load offline, as unmodded. Hosting
/// from inside a world is the pause menu's Host Multiplayer (5.8).</item>
/// <item>Part 3, <b>Open rooms</b>: the public rooms of this region (<see cref="RoomListings"/>: the layer's room list, kept
/// while the menu is open and the game is in no room), each with its host's name, its players and whether it asks for a
/// password; picking one fills the room name and joins (or asks for the password first). <b>List my room publicly</b> sets
/// <c>Photon</c> / <c>Public Room</c> for the rooms this game hosts. On Photon, <b>Change region</b> shows every region with
/// its measured ping and moves the connection to the one picked (<see cref="RegionSwitch"/>; saved to <c>Fixed
/// Region</c>).</item>
/// </list>
/// Built in code as an overlay over the main menu: a paper panel in the game's ink and paper colours, with TextMesh Pro's
/// default font (the game's popup sprites are ornaments, not panels). Keyboard and mouse, or a gamepad: on a Steam Deck, or with
/// a gamepad in Steam's Big Picture mode, a field is typed on Steam's on-screen keyboard (<see cref="SteamKeyboardField"/>,
/// opened by A or a tap), and B goes back as Escape does.
/// </summary>
public sealed class MultiplayerMenu : MonoBehaviour
{
    private static readonly Color Ink = new Color(0.29f, 0.2f, 0.12f);
    private static readonly Color ErrorInk = new Color(0.62f, 0.16f, 0.1f);
    private static readonly Color Paper = new Color(0.98f, 0.95f, 0.86f);
    private static readonly Color ButtonPaper = new Color(0.93f, 0.85f, 0.62f);
    private static readonly Color RowPaper = new Color(0.96f, 0.9f, 0.74f);

    // The two columns' centres on the panel: the fields and buttons on the left, the open rooms (or the regions) on the right
    private const float Left = -430f;
    private const float Right = 430f;

    private FrontEndMainMenuPage m_Page;
    private TMP_InputField m_Name;
    private TMP_InputField m_Room;
    private TMP_InputField m_Password;
    private TextMeshProUGUI m_Status;
    private TextMeshProUGUI m_Note;
    private Button m_Join;
    private Button m_HostNewGame;
    private Button m_HostContinue;
    private Button m_HostLoad;
    private Button m_Back;
    private Button m_Public;
    private TextMeshProUGUI m_PublicLabel;
    private Button m_EveryoneToBed;
    private TextMeshProUGUI m_EveryoneToBedLabel;
    private bool m_Busy;
    private bool m_StatusIsError;

    // Part 3: the open rooms (a page of the list) and the region picker
    private const int RowsPerPage = 7;
    private GameObject m_ListArea;
    private TextMeshProUGUI m_ListHint;
    private readonly Button[] m_RoomRows = new Button[RowsPerPage];
    private readonly TextMeshProUGUI[] m_RoomNames = new TextMeshProUGUI[RowsPerPage];
    private readonly TextMeshProUGUI[] m_RoomDetails = new TextMeshProUGUI[RowsPerPage];
    private TextMeshProUGUI m_ListEmpty;
    private Button m_PrevPage;
    private Button m_NextPage;
    private TextMeshProUGUI m_PageText;
    private TextMeshProUGUI m_RegionText;
    private Button m_ChangeRegion;
    private GameObject m_RegionArea;
    private Button[] m_RegionButtons;
    private TextMeshProUGUI[] m_RegionLabels;
    private Configs.PhotonRegion[] m_RegionOrder;
    private TextMeshProUGUI m_RegionStatus;
    private Button m_PingAgain;
    private Button m_RegionCancel;
    private List<RoomListing> m_Rooms = new List<RoomListing>();
    private int m_ListPage;
    private float m_NextTick;
    private float m_NextBrowseTry;

    /// <summary>The open menu, or null.</summary>
    public static MultiplayerMenu Current { get; private set; }

    public string NameText => m_Name != null ? m_Name.text : null;
    public string RoomText => m_Room != null ? m_Room.text : null;
    public bool HasPasswordText => m_Password != null && !string.IsNullOrEmpty(m_Password.text);
    public bool PasswordSelected => m_Password != null && EventSystem.current != null && EventSystem.current.currentSelectedGameObject == m_Password.gameObject;
    public string StatusText => m_Status != null ? m_Status.text : null;

    /// <summary>The field taking typing now (its caret shown), or null.</summary>
    public string FocusedField => new[] { m_Name, m_Room, m_Password }.FirstOrDefault(f => f != null && f.isFocused)?.name;
    public bool StatusIsError => m_StatusIsError;
    public bool Busy => m_Busy;
    public bool RegionPickerOpen => m_RegionArea != null && m_RegionArea.activeSelf;
    public string ListHint => m_ListHint != null ? m_ListHint.text : null;
    public string ListNote => m_ListEmpty != null && m_ListEmpty.gameObject.activeSelf ? m_ListEmpty.text : null;
    public string PageLine => m_PageText != null && m_PageText.gameObject.activeSelf ? m_PageText.text : null;
    public string RegionLine => m_RegionText != null ? m_RegionText.text : null;
    public string RegionStatus => m_RegionStatus != null ? m_RegionStatus.text : null;
    public string PublicLabel => m_PublicLabel != null ? m_PublicLabel.text : null;
    public string EveryoneToBedLabel => m_EveryoneToBedLabel != null ? m_EveryoneToBedLabel.text : null;
    public int ListPage => m_ListPage;

    /// <summary>The open rooms the list holds (every page), in the order shown.</summary>
    public IReadOnlyList<RoomListing> Rooms => m_Rooms;

    /// <summary>The rows shown on this page: the room's name, the row's two texts, whether it can be picked.</summary>
    public IEnumerable<(string room, string name, string detail, bool enabled)> RowsShown =>
        Enumerable.Range(0, RowsPerPage)
            .Where(i => m_RoomRows[i] != null && m_RoomRows[i].gameObject.activeSelf)
            .Select(i => (m_Rooms[m_ListPage * RowsPerPage + i].Name, m_RoomNames[i].text, m_RoomDetails[i].text, m_RoomRows[i].interactable));

    /// <summary>The region picker's buttons in the order shown: the region, its label, whether it can be picked.</summary>
    public IEnumerable<(string region, string label, bool enabled)> RegionButtons =>
        m_RegionOrder == null ? Enumerable.Empty<(string, string, bool)>()
            : m_RegionOrder.Select((r, i) => (r.DisplayName, m_RegionLabels[i].text, m_RegionButtons[i].interactable));

    // ------------------------------------------------------------------ opening and closing

    /// <summary>Which of the main menu's buttons opened it.</summary>
    public enum Mode
    {
        /// <summary>The Multiplayer button (a placeholder, the user, 2026-11-25): join a room by name or from the open rooms.</summary>
        Join,

        /// <summary>
        /// Host Game (1.12): the room's settings, then a new game (hosted once the game's opening is over), Continue or a save
        /// picked on the game's Load Game page, hosted. The main menu's own buttons load offline.
        /// </summary>
        Host,
    }

    private Mode m_Mode;

    public Mode CurrentMode => m_Mode;

    /// <summary>Opens the menu over the main menu: the Multiplayer button's (join) or Host Game's.</summary>
    public static MultiplayerMenu Open(FrontEndMainMenuPage page, Mode mode = Mode.Join)
    {
        if (Current != null)
        {
            return Current;
        }

        GameObject root = new GameObject(mode == Mode.Host ? "HostGameMenu" : "MultiplayerMenu");
        DontDestroyOnLoad(root); // destroyed when it closes, or when the world loads
        MultiplayerMenu menu = root.AddComponent<MultiplayerMenu>();
        menu.m_Page = page;
        menu.m_Mode = mode;
        menu.Build();
        Current = menu;
        Debug.Log($"[MultiplayerMenu] Opened ({mode})");

        // A region chosen in the Mods tab while in a room (5.9 part 3): moved to now
        if (RegionSwitch.Pending)
        {
            RegionSwitch.ApplyConfigured("the multiplayer menu opened").Forget();
        }

        return menu;
    }

    /// <param name="keepList">A room is about to be created: the room list is left to it (Photon leaves its lobby as a room
    /// is entered; leaving the lobby at the same moment would race the create).</param>
    public void Close(string why, bool keepList = false)
    {
        Debug.Log($"[MultiplayerMenu] Closed ({why})");
        if (Current == this)
        {
            Current = null;
        }

        if (!keepList && RealtimeManager.Instance != null && !RealtimeManager.Instance.HasJoinedRoom)
        {
            RoomListings.Browser?.StopBrowsing();
        }

        RestoreOthersNavigation();
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        RestoreOthersNavigation();
        if (Current == this)
        {
            Current = null;
        }
    }

    // The game's own controls (the main menu's buttons under the veil), out of gamepad navigation while the menu is open: Unity's
    // automatic navigation looks across every canvas, so the D-pad went from Join to the main menu's Continue (and A loaded it)
    private readonly List<(Selectable selectable, Navigation navigation)> m_OthersNavigation = new List<(Selectable, Navigation)>();

    private void HideOthersFromNavigation()
    {
        foreach (Selectable selectable in Selectable.allSelectablesArray)
        {
            if (selectable == null || selectable.transform.IsChildOf(transform) || selectable.navigation.mode == Navigation.Mode.None)
            {
                continue;
            }

            m_OthersNavigation.Add((selectable, selectable.navigation));
            selectable.navigation = new Navigation { mode = Navigation.Mode.None };
        }
    }

    private void RestoreOthersNavigation()
    {
        foreach ((Selectable selectable, Navigation navigation) in m_OthersNavigation)
        {
            if (selectable != null)
            {
                selectable.navigation = navigation;
            }
        }

        m_OthersNavigation.Clear();
    }

    private void Update()
    {
        // The front end gone (a world loads, a join's load started): nothing left to show the menu over
        if (Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates states) && states.Current != TotsSystemGameStates.RunningState.FrontEnd)
        {
            Close("the front end is gone");
            return;
        }

        // Keyboard: Enter joins from a field, Escape goes back (or closes the region picker); a gamepad's B does as Escape.
        // Not while Steam's keyboard is up or has just closed: its own B cancels it.
        bool back = (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame)
                    || (UnityEngine.InputSystem.Gamepad.current != null && UnityEngine.InputSystem.Gamepad.current.buttonEast.wasPressedThisFrame);
        if (back && !m_Busy && !SteamTextInput.Active && !SteamTextInput.JustClosed)
        {
            if (RegionPickerOpen)
            {
                CloseRegionPicker();
            }
            else
            {
                Close("Escape or B");
                return;
            }
        }

        if (Time.unscaledTime >= m_NextTick)
        {
            m_NextTick = Time.unscaledTime + 0.25f;
            if (m_Mode == Mode.Join)
            {
                TickRoomList();
            }
            else
            {
                ShowRegionLine();
            }

            TickRegions();
        }
    }

    // ------------------------------------------------------------------ actions

    /// <summary>Join, as its button does (also the control tool's press).</summary>
    public void PressJoin()
    {
        if (m_Mode == Mode.Join)
        {
            JoinAsync().Forget();
        }
    }

    /// <summary>Host Game's New Game: the game's own New Game, hosted once the game's opening is over (<see cref="NewGameHosting"/>).</summary>
    public void PressHostNewGame()
    {
        if (m_Mode != Mode.Host || m_Busy || !SaveFields(out _) || m_Page == null)
        {
            return;
        }

        Close("Host Game: New Game", keepList: true);
        NewGameHosting.Arm("the Host Game menu's New Game");
        m_Page.OnNewGame();
    }

    /// <summary>Host Game's Continue: the game's own Continue, with a room created first (FrontEndMainMenuPagePatches).</summary>
    public void PressHostContinue()
    {
        if (m_Mode != Mode.Host || m_Busy || !SaveFields(out _) || !CanContinue())
        {
            return;
        }

        Close("Host Game: Continue", keepList: true);
        if (m_Page != null)
        {
            FrontEndMainMenuPagePatches.HostNextContinue("the Host Game menu's Continue");
            m_Page.OnContinue();
        }
    }

    /// <summary>Host Game's Load Game: the game's own Load Game page; the save picked there is hosted (FrontEndMainMenuPagePatches).</summary>
    public void PressHostLoad()
    {
        if (m_Mode != Mode.Host || m_Busy || !SaveFields(out _))
        {
            return;
        }

        Close("Host Game: Load Game", keepList: true);
        if (m_Page != null && m_Page.m_LoadButton != null)
        {
            FrontEndMainMenuPagePatches.HostNextLoadPage("the Host Game menu's Load Game");
            m_Page.m_LoadButton.onClick.Invoke(); // the game's Load Game page, marked as hosting as it opens
        }
    }

    public void PressBack()
    {
        if (!m_Busy)
        {
            Close("Back");
        }
    }

    /// <summary>List my room publicly: flips it, or sets it to <paramref name="value"/>.</summary>
    public void PressPublic(bool? value = null)
    {
        if (m_Busy)
        {
            return;
        }

        bool listed = value ?? !Configs.Photon_PublicRoom;
        if (listed != Configs.Photon_PublicRoom)
        {
            Configs.Photon_PublicRoom = listed; // its SettingChanged tells the layer (RoomListings)
        }

        ShowPublic();
        SetStatus(listed
            ? "Rooms you host will be listed: players pick yours from their list of open rooms."
            : "Rooms you host will not be listed: players join yours by its name.", error: false);
    }

    /// <summary>A room picked from the list (by its row, or by name for the control tool).</summary>
    public void PressRoom(string roomName)
    {
        RoomListing room = m_Rooms.FirstOrDefault(r => r.Name == roomName);
        if (room == null)
        {
            throw new ArgumentException($"no open room named \"{roomName}\" in the list");
        }

        PressRoom(room);
    }

    private void PressRoom(RoomListing room)
    {
        if (m_Busy)
        {
            return;
        }

        m_Room.text = room.Name;
        if (RoomListings.OtherVersion(room))
        {
            SetStatus($"\"{room.Name}\" runs version {room.Get(RoomListings.KeyVersion)} of the mod and you have {Plugin.PLUGIN_VERSION}. Everyone needs the same version.", error: true);
            return;
        }

        if (RoomListings.IsFull(room))
        {
            SetStatus($"The room \"{room.Name}\" is full.", error: true);
            return;
        }

        if (!room.IsOpen)
        {
            SetStatus($"The room \"{room.Name}\" is closed.", error: true);
            return;
        }

        if (RoomListings.HasPassword(room) && string.IsNullOrEmpty((m_Password.text ?? "").Trim()))
        {
            SetStatus($"\"{room.Name}\" needs a password. Type the host's password and press Join.", error: false);
            AskForPassword();
            return;
        }

        PressJoin();
    }

    public void PressPage(int delta)
    {
        int pages = Math.Max(1, (m_Rooms.Count + RowsPerPage - 1) / RowsPerPage);
        m_ListPage = Mathf.Clamp(m_ListPage + delta, 0, pages - 1);
        ShowRooms();
    }

    /// <summary>Puts text into the fields as the player would type it (the control tool).</summary>
    public void Fill(string name, string room, string password = null)
    {
        if (name != null && m_Name != null) { m_Name.text = name; }
        if (room != null && m_Room != null) { m_Room.text = room; }
        if (password != null && m_Password != null) { m_Password.text = password; }
    }

    // The fields into the config (the same entries the Mods tab edits); false with a message when one is empty
    private bool SaveFields(out string room)
    {
        string name = (m_Name.text ?? "").Trim();
        room = (m_Room.text ?? "").Trim();
        if (name.Length == 0)
        {
            SetStatus("Type your name.", error: true);
            return false;
        }

        if (room.Length == 0)
        {
            SetStatus(OnDirect ? "Type the host's address, like 192.168.1.20 (the host's Players tab shows it)."
                : "Type a room name: the host chooses it, and everyone joins with the same name.", error: true);
            return false;
        }

        if (name != Configs.Photon_PlayerName)
        {
            Configs.Photon_PlayerName = name;
            if (RealtimeManager.Instance != null && Configs.Multiplayer_Active)
            {
                // Connected: the transport sends it now (as multiplayer_configure does), so the room lists this name
                RealtimeManager.Instance.Connection.SetPlayerDetails(NetworkManager.GetLocalPlayerProperties());
            }
        }

        if (room != Configs.Photon_RoomName)
        {
            Configs.Photon_RoomName = room;
        }

        // May be empty: no password
        string password = (m_Password.text ?? "").Trim();
        if (password != Configs.Photon_RoomPassword)
        {
            Configs.Photon_RoomPassword = password;
        }

        return true;
    }

    private async UniTaskVoid JoinAsync()
    {
        if (m_Busy || !SaveFields(out string room))
        {
            return;
        }

        SetBusy(true);
        SetStatus($"Joining \"{room}\"…", error: false);
        try
        {
            RealtimeManager manager = RealtimeManager.Instance;
            if (manager == null || manager.Connection == null)
            {
                SetStatus("Multiplayer is not running (is it switched off in the Mods settings?).", error: true);
                return;
            }

            Result result = await FrontEndMainMenuPagePatches.JoinRoom(room);
            if (this == null)
            {
                return;
            }

            if (!result.Successful)
            {
                SetStatus(JoinFailure(result, room), error: true);
                return;
            }

            // In the room: the join handshake brings the host's world; the front end goes when it starts to load
            SetStatus("Joined. Waiting for the host's world…", error: false);
            SyncPacketService sync = manager.GetComponent<SyncPacketService>();
            while (this != null && manager.HasJoinedRoom)
            {
                if (sync != null && sync.Phase is SyncPacketService.JoinPhase.LoadingWorld or SyncPacketService.JoinPhase.Synced)
                {
                    SetStatus("Loading the host's world…", error: false);
                }

                await UniTask.Delay(100, ignoreTimeScale: true);
            }

            if (this == null)
            {
                return;
            }

            // Left before the world came: the handshake failed or was refused, or the room went
            if (sync != null && sync.RefusalKind is JoinRefusal.PasswordMissing or JoinRefusal.PasswordWrong)
            {
                SetStatus(sync.RefusalKind == JoinRefusal.PasswordMissing
                    ? $"The room \"{room}\" needs a password. Type the host's password and press Join."
                    : $"Wrong password for \"{room}\". Check it with the host and try again.", error: true);
                m_AskForPassword = true;
                return;
            }

            if (sync != null && sync.RefusalKind == JoinRefusal.Blocked)
            {
                SetStatus($"The host has removed you from \"{room}\". You cannot join it again until they host it anew.", error: true);
                return;
            }

            string why = sync != null && !string.IsNullOrEmpty(sync.FailReason) ? sync.FailReason
                : sync != null && !string.IsNullOrEmpty(sync.LastRefusal) ? sync.LastRefusal
                : "the host's world did not arrive";
            SetStatus($"Could not join \"{room}\": {why}.", error: true);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            if (this != null)
            {
                SetStatus("Could not join: " + e.Message, error: true);
            }
        }
        finally
        {
            if (this != null)
            {
                SetBusy(false);
                if (m_AskForPassword)
                {
                    m_AskForPassword = false;
                    AskForPassword();
                }
            }
        }
    }

    // Set by a join the host refused for its password: once the fields can be used again, the cursor goes to the password
    private bool m_AskForPassword;

    /// <summary>Puts the cursor in the password field with its text selected, to type the right one over it.</summary>
    private void AskForPassword()
    {
        if (m_Password == null)
        {
            return;
        }

        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(m_Password.gameObject);
        }

        m_Password.ActivateInputField();
        m_Password.selectionAnchorPosition = 0;
        m_Password.selectionFocusPosition = m_Password.text.Length;
    }

    /// <summary>A failed join in words (Photon's codes for the common ones).</summary>
    public static string JoinFailure(Result result, string room)
    {
        RealtimeManager manager = RealtimeManager.Instance;
        bool photon = Plugin.ActiveTransport == Configs.TransportType.Photon;
        string region = photon ? $" and the same region ({Configs.Photon_FixedRegion.DisplayName})" : "";
        switch (result.ErrorCode)
        {
            case 32758: // GameDoesNotExist
                return $"No room named \"{room}\" is open. Check the name with the host, that they are hosting (Host Game on their main menu){region}. " +
                       "A new game's room opens once the game's opening is over.";
            case 32765: // GameFull
                return $"The room \"{room}\" is full.";
            case 32764: // GameClosed
                return $"The room \"{room}\" is closed.";
            case 32746: // JoinFailedFoundActiveJoiner
            case 32750: // JoinFailedWithRejoinerNotFound / user ID clash
                return "Someone with your player ID is in that room already (two copies of the game sharing one settings file?).";
        }

        if (manager != null && manager.Layer != null && !manager.Layer.IsConnected)
        {
            return photon ? "Not connected to the network. Check your connection and try again." : "Not connected to Steam.";
        }

        if (result.Message != null && result.Message.IndexOf("already in progress", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "A join is already under way.";
        }

        return $"Could not join \"{room}\": {(string.IsNullOrEmpty(result.Message) ? "error " + result.ErrorCode : result.Message)}";
    }

    /// <summary>A-13, everyone goes to bed to end the day when I host: flips it, or sets it to <paramref name="value"/>.</summary>
    public void PressEveryoneToBed(bool? value = null)
    {
        if (m_Busy)
        {
            return;
        }

        bool everyone = value ?? !Configs.Photon_EveryoneToBed;
        if (everyone != Configs.Photon_EveryoneToBed)
        {
            Configs.Photon_EveryoneToBed = everyone; // a world hosted now: the host's clock tells everyone at once
        }

        ShowEveryoneToBed();
        SetStatus(everyone
            ? "In worlds you host, the day will end when every player has gone to bed."
            : "In worlds you host, the day will end when you go to bed; the others sleep beside your bed.", error: false);
    }

    private void SetBusy(bool busy)
    {
        m_Busy = busy;
        foreach (Selectable control in new Selectable[] { m_Name, m_Room, m_Password, m_Join, m_HostNewGame, m_HostContinue, m_HostLoad, m_Back, m_Public, m_EveryoneToBed, m_ChangeRegion })
        {
            if (control != null)
            {
                control.interactable = !busy && (control != m_HostContinue || CanContinue());
            }
        }

        ShowRooms();
        ShowRegions();
    }

    /// <summary>Shows a line on the status line (F-57: why a friend's room could not be joined).</summary>
    public void ShowStatus(string text, bool error) => SetStatus(text, error);

    private void SetStatus(string text, bool error)
    {
        m_StatusIsError = error;
        if (m_Status != null)
        {
            m_Status.text = text;
            m_Status.color = error ? ErrorInk : Ink;
        }

        Debug.Log($"[MultiplayerMenu] {(error ? "Error: " : "")}{text}");
    }

    private bool CanContinue()
    {
        try
        {
            return m_Page != null && m_Page.HasSaveGame();
        }
        catch
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ the open rooms (5.9 part 3)

    private static bool OnPhoton => Plugin.ActiveTransport == Configs.TransportType.Photon;

    // 6.5: a room is joined by the host's address, and the room list is the local network's
    private static bool OnDirect => Plugin.ActiveTransport == Configs.TransportType.Direct;

    // Keeps the layer's list going while the game is in no room, and shows it
    private void TickRoomList()
    {
        RealtimeManager manager = RealtimeManager.Instance;
        IRoomBrowser browser = RoomListings.Browser;
        if (browser != null && manager != null && manager.Layer.IsConnected && !manager.HasJoinedRoom && !m_Busy && !RegionSwitch.Switching
            && !browser.IsBrowsing && Time.unscaledTime >= m_NextBrowseTry)
        {
            m_NextBrowseTry = Time.unscaledTime + 3f;
            browser.StartBrowsing().Forget();
        }

        List<RoomListing> rooms = browser != null && browser.IsBrowsing ? browser.GetListedRooms() : new List<RoomListing>();
        rooms = rooms
            .OrderBy(r => RoomListings.OtherVersion(r) || RoomListings.IsFull(r) || !r.IsOpen) // the joinable first
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        m_Rooms = rooms;
        ShowRooms();
    }

    private void ShowRooms()
    {
        if (m_ListArea == null || m_Mode != Mode.Join)
        {
            return;
        }

        RealtimeManager manager = RealtimeManager.Instance;
        IRoomBrowser browser = RoomListings.Browser;
        string where = OnPhoton ? $"in {Configs.Photon_FixedRegion.DisplayName}" : OnDirect ? "on your local network" : "on Steam";
        m_ListHint.text = $"Public rooms {where}. Pick one to join it.";

        int pages = Math.Max(1, (m_Rooms.Count + RowsPerPage - 1) / RowsPerPage);
        m_ListPage = Mathf.Clamp(m_ListPage, 0, pages - 1);
        for (int i = 0; i < RowsPerPage; i++)
        {
            int index = m_ListPage * RowsPerPage + i;
            bool shown = index < m_Rooms.Count;
            m_RoomRows[i].gameObject.SetActive(shown);
            if (!shown)
            {
                continue;
            }

            RoomListing room = m_Rooms[index];
            string host = room.Get(RoomListings.KeyHost);
            m_RoomNames[i].text = string.IsNullOrEmpty(host) ? room.Name : $"{room.Name}  (host: {host})";
            string players = room.MaxPlayers > 0 ? $"{room.PlayerCount}/{room.MaxPlayers}" : room.PlayerCount.ToString();
            string detail = RoomListings.OtherVersion(room) ? $"version {room.Get(RoomListings.KeyVersion)}"
                : RoomListings.IsFull(room) ? $"{players} full"
                : !room.IsOpen ? "closed"
                : players + (RoomListings.HasPassword(room) ? ", password" : "");
            m_RoomDetails[i].text = detail;
            m_RoomRows[i].interactable = !m_Busy;
        }

        string note = null;
        if (browser == null)
        {
            note = "This network has no room list. Join with the room name the host gives you.";
        }
        else if (!Configs.Multiplayer_Active || manager == null)
        {
            note = "Multiplayer is switched off in the Mods settings.";
        }
        else if (RegionSwitch.Switching)
        {
            note = $"Moving to {Configs.Photon_FixedRegion.DisplayName}…";
        }
        else if (!manager.Layer.IsConnected)
        {
            note = OnPhoton ? "Not connected to the network yet." : OnDirect ? "Not ready yet." : "Not connected to Steam yet.";
        }
        else if (manager.HasJoinedRoom)
        {
            note = "In a room: the list is shown when you are in none.";
        }
        else if (!browser.IsBrowsing)
        {
            note = "Looking for rooms…";
        }
        else if (m_Rooms.Count == 0)
        {
            note = $"No public rooms {where} right now.\nA room shows here when its host has \"List my room publicly\" on.";
        }

        m_ListEmpty.gameObject.SetActive(note != null);
        m_ListEmpty.text = note ?? "";

        bool paged = m_Rooms.Count > RowsPerPage;
        m_PageText.gameObject.SetActive(paged);
        m_PrevPage.gameObject.SetActive(paged);
        m_NextPage.gameObject.SetActive(paged);
        if (paged)
        {
            int first = m_ListPage * RowsPerPage + 1;
            int last = Math.Min(m_Rooms.Count, first + RowsPerPage - 1);
            m_PageText.text = $"Rooms {first}-{last} of {m_Rooms.Count}";
            m_PrevPage.interactable = !m_Busy && m_ListPage > 0;
            m_NextPage.interactable = !m_Busy && m_ListPage < pages - 1;
        }

        ShowRegionLine();
    }

    private void ShowRegionLine()
    {
        if (OnPhoton && m_RegionText != null)
        {
            string region = Configs.Photon_FixedRegion.DisplayName;
            int? ping = RegionSwitch.PingOf(Configs.Photon_FixedRegion.Code);
            m_RegionText.text = $"Region: {region}" + (ping == null ? "" : ping < 0 ? " (no answer)" : $" ({ping} ms)");
        }
    }

    private void ShowPublic()
    {
        if (m_PublicLabel != null)
        {
            m_PublicLabel.text = (Configs.Photon_PublicRoom ? "[x]" : "[  ]") + "  List my room publicly when I host";
        }
    }

    private void ShowEveryoneToBed()
    {
        if (m_EveryoneToBedLabel != null)
        {
            m_EveryoneToBedLabel.text = (Configs.Photon_EveryoneToBed ? "[x]" : "[  ]") + "  Everyone goes to bed to end the day";
        }
    }

    // ------------------------------------------------------------------ the region picker (5.9 part 3, Photon)

    public void OpenRegionPicker()
    {
        if (m_Busy || m_RegionArea == null)
        {
            return;
        }

        m_ListArea.SetActive(false);
        m_RegionArea.SetActive(true);
        IRegionPinger pinger = RegionSwitch.Pinger;
        if (pinger != null && !pinger.IsPingingRegions && (pinger.RegionPingsUtc == DateTime.MinValue || DateTime.UtcNow - pinger.RegionPingsUtc > TimeSpan.FromMinutes(5)))
        {
            pinger.StartPingingRegions();
        }

        ShowRegions();
        if (EventSystem.current != null && m_RegionButtons.Length > 0)
        {
            EventSystem.current.SetSelectedGameObject(m_RegionButtons[0].gameObject);
        }
    }

    public void CloseRegionPicker()
    {
        if (m_RegionArea == null)
        {
            return;
        }

        m_RegionArea.SetActive(false);
        m_ListArea.SetActive(true);
        if (EventSystem.current != null && m_ChangeRegion != null)
        {
            EventSystem.current.SetSelectedGameObject(m_ChangeRegion.gameObject);
        }
    }

    public void PressPingAgain()
    {
        RegionSwitch.Pinger?.StartPingingRegions();
        ShowRegions();
    }

    /// <summary>A region picked (by its button, or by name or code for the control tool).</summary>
    public void PressRegion(string nameOrCode)
    {
        Configs.PhotonRegion region = Configs.PhotonRegions.FirstOrDefault(r =>
            string.Equals(r.DisplayName, nameOrCode, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Code, nameOrCode, StringComparison.OrdinalIgnoreCase));
        if (region == null)
        {
            throw new ArgumentException($"no region named \"{nameOrCode}\"");
        }

        PressRegion(region);
    }

    private void PressRegion(Configs.PhotonRegion region)
    {
        if (m_Busy)
        {
            return;
        }

        CloseRegionPicker();
        if (region.Code == Configs.Photon_FixedRegion.Code && !RegionSwitch.Pending)
        {
            SetStatus($"Region: {region.DisplayName}.", error: false);
            return;
        }

        SwitchRegionAsync(region).Forget();
    }

    private async UniTaskVoid SwitchRegionAsync(Configs.PhotonRegion region)
    {
        SetBusy(true);
        SetStatus($"Moving to {region.DisplayName}…", error: false);
        try
        {
            Result result = await RegionSwitch.SwitchTo(region);
            if (this == null)
            {
                return;
            }

            SetStatus(result.Successful
                ? $"Region: {region.DisplayName}. Everyone who plays together must use the same region."
                : $"Could not move to {region.DisplayName}: {result.Message}", error: !result.Successful);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            if (this != null)
            {
                SetStatus($"Could not move to {region.DisplayName}: {e.Message}", error: true);
            }
        }
        finally
        {
            if (this != null)
            {
                m_NextBrowseTry = 0f;
                SetBusy(false);
            }
        }
    }

    private void TickRegions()
    {
        if (RegionPickerOpen)
        {
            ShowRegions();
        }
    }

    // The regions by ping (measured first, fastest first; then those that did not answer; then the rest, by name)
    private void ShowRegions()
    {
        if (m_RegionArea == null || m_RegionButtons == null)
        {
            return;
        }

        IRegionPinger pinger = RegionSwitch.Pinger;
        List<RegionPing> pings = pinger != null ? pinger.GetRegionPings() : new List<RegionPing>();
        bool measured = pings.Count > 0;
        m_RegionOrder = Configs.PhotonRegions
            .OrderBy(r =>
            {
                RegionPing ping = pings.FirstOrDefault(p => p.Code == r.Code);
                return ping == null ? 2 : ping.PingMs < 0 ? 1 : 0;
            })
            .ThenBy(r => pings.FirstOrDefault(p => p.Code == r.Code)?.PingMs ?? 0)
            .ThenBy(r => r.DisplayName)
            .ToArray();

        for (int i = 0; i < m_RegionButtons.Length; i++)
        {
            bool shown = i < m_RegionOrder.Length;
            m_RegionButtons[i].gameObject.SetActive(shown);
            if (!shown)
            {
                continue;
            }

            Configs.PhotonRegion region = m_RegionOrder[i];
            RegionPing ping = pings.FirstOrDefault(p => p.Code == region.Code);
            string value = ping != null ? (ping.PingMs < 0 ? "no answer" : $"{ping.PingMs} ms")
                : measured ? "not offered"
                : pinger != null && pinger.IsPingingRegions ? "…" : "";
            bool current = region.Code == Configs.Photon_FixedRegion.Code;
            m_RegionLabels[i].text = $"{region.DisplayName}{(value.Length > 0 ? "   " + value : "")}{(current ? "   (current)" : "")}";
            m_RegionLabels[i].fontStyle = current ? FontStyles.Bold : FontStyles.Normal;

            // A region the app does not offer cannot be connected to
            m_RegionButtons[i].interactable = !m_Busy && (!measured || ping != null);
        }

        if (pinger == null)
        {
            m_RegionStatus.text = "Pings are not available.";
        }
        else if (pinger.IsPingingRegions)
        {
            m_RegionStatus.text = "Measuring each region's ping…";
        }
        else if (!string.IsNullOrEmpty(pinger.RegionPingError))
        {
            m_RegionStatus.text = "Could not measure the pings: " + pinger.RegionPingError;
        }
        else if (measured)
        {
            int seconds = (int)(DateTime.UtcNow - pinger.RegionPingsUtc).TotalSeconds;
            m_RegionStatus.text = seconds < 60 ? "Pings measured just now." : $"Pings measured {seconds / 60} min ago.";
        }
        else
        {
            m_RegionStatus.text = "";
        }

        m_PingAgain.interactable = pinger != null && !pinger.IsPingingRegions && !m_Busy;
    }

    // ------------------------------------------------------------------ building

    private void Build()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30000;
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        gameObject.AddComponent<GraphicRaycaster>();

        // A dark veil over the main menu, which also takes the clicks meant for it (sized past any screen's edges)
        Image veil = NewImage("Veil", transform, new Color(0.05f, 0.03f, 0.02f, 0.6f));
        veil.rectTransform.sizeDelta = new Vector2(8000f, 8000f);

        Image panel = NewImage("Panel", transform, Paper);
        panel.rectTransform.sizeDelta = new Vector2(1740f, 880f);
        Outline edge = panel.gameObject.AddComponent<Outline>();
        edge.effectColor = Ink;
        edge.effectDistance = new Vector2(4f, -4f);
        Transform p = panel.transform;

        bool host = m_Mode == Mode.Host;
        Text(p, "Title", host ? "Host Game" : "Multiplayer", 46f, new Vector2(0f, 385f), new Vector2(1600f, 70f), FontStyles.Bold);

        // The left column: who and where, then Join (the Multiplayer button) or the room's options and the three ways to host
        Text(p, "NameLabel", "Your name", 28f, new Vector2(Left - 270f, 290f), new Vector2(230f, 50f), FontStyles.Normal, TextAlignmentOptions.Right);
        m_Name = Field(p, "NameField", Configs.Photon_PlayerName, "Your name in the room", new Vector2(Left + 100f, 290f), 32);
        TextMeshProUGUI roomLabel = Text(p, "RoomLabel", OnDirect && !host ? "Host address" : "Room name", 28f, new Vector2(Left - 270f, 220f), new Vector2(230f, 50f), FontStyles.Normal, TextAlignmentOptions.Right);
        m_Room = Field(p, "RoomField", Configs.Photon_RoomName, host ? "Your room's name" : OnDirect ? "Like 192.168.1.20" : "The host's room name", new Vector2(Left + 100f, 220f), 40);
        if (OnDirect && host)
        {
            // 6.5: a direct room is named by the host's address, so the hosting game has no name to choose
            roomLabel.gameObject.SetActive(false);
            m_Room.gameObject.SetActive(false);
        }
        Text(p, "PasswordLabel", "Password", 28f, new Vector2(Left - 270f, 150f), new Vector2(230f, 50f), FontStyles.Normal, TextAlignmentOptions.Right);
        m_Password = Field(p, "PasswordField", Configs.Photon_RoomPassword, "None", new Vector2(Left + 100f, 150f), 64, password: true);
        m_Note = Text(p, "Note", NoteText(m_Mode), 20f, new Vector2(Left, 65f), new Vector2(790f, 80f), FontStyles.Italic);

        if (host)
        {
            // The host's options for the room: listed (5.9 part 3), and how the day ends (A-13)
            m_Public = NewButton(p, "Public", new Vector2(Left, -10f), new Vector2(620f, 44f), () => PressPublic());
            m_PublicLabel = m_Public.GetComponentInChildren<TextMeshProUGUI>();
            m_PublicLabel.fontSize = 24f;
            m_PublicLabel.fontStyle = FontStyles.Normal;
            ShowPublic();
            m_EveryoneToBed = NewButton(p, "EveryoneToBed", new Vector2(Left, -62f), new Vector2(620f, 44f), () => PressEveryoneToBed());
            m_EveryoneToBedLabel = m_EveryoneToBed.GetComponentInChildren<TextMeshProUGUI>();
            m_EveryoneToBedLabel.fontSize = 24f;
            m_EveryoneToBedLabel.fontStyle = FontStyles.Normal;
            ShowEveryoneToBed();

            // 1.12: the game's own New Game, Continue and Load Game, hosted (a new game once the game's opening is over)
            m_HostNewGame = NewButton(p, "New Game", new Vector2(Left - 265f, -150f), new Vector2(255f, 64f), PressHostNewGame);
            m_HostContinue = NewButton(p, "Continue", new Vector2(Left, -150f), new Vector2(255f, 64f), PressHostContinue);
            m_HostLoad = NewButton(p, "Load Game", new Vector2(Left + 265f, -150f), new Vector2(255f, 64f), PressHostLoad);
            m_Status = Text(p, "Status", "", 23f, new Vector2(Left, -250f), new Vector2(800f, 110f), FontStyles.Normal);
        }
        else
        {
            m_Join = NewButton(p, "Join", new Vector2(Left, -25f), new Vector2(360f, 64f), PressJoin);
            m_Status = Text(p, "Status", "", 23f, new Vector2(Left, -125f), new Vector2(800f, 110f), FontStyles.Normal);
        }

        m_Back = NewButton(p, "Back", new Vector2(0f, -385f), new Vector2(240f, 56f), PressBack);

        // A line between the columns
        Image rule = NewImage("Rule", p, new Color(Ink.r, Ink.g, Ink.b, 0.25f));
        rule.rectTransform.anchoredPosition = new Vector2(0f, -10f);
        rule.rectTransform.sizeDelta = new Vector2(2f, 700f);

        if (host)
        {
            BuildHostInfo(p);
        }
        else
        {
            BuildRoomList(p);
        }

        if (OnPhoton)
        {
            BuildRegionPicker(p);
        }

        // On a Steam Deck, or with a gamepad in Big Picture mode, A or a tap on a field opens Steam's keyboard for it
        SteamKeyboardField.Attach(m_Name, "Your name");
        SteamKeyboardField.Attach(m_Room, roomLabel.text);
        SteamKeyboardField.Attach(m_Password, "Room password", password: true);

        m_Name.onSubmit.AddListener(_ => { if (UnityEngine.InputSystem.Keyboard.current?.enterKey.wasPressedThisFrame == true) { m_Room.Select(); } });
        m_Room.onSubmit.AddListener(_ => { if (UnityEngine.InputSystem.Keyboard.current?.enterKey.wasPressedThisFrame == true) { m_Password.Select(); } });
        if (!host)
        {
            m_Password.onSubmit.AddListener(_ => { if (UnityEngine.InputSystem.Keyboard.current?.enterKey.wasPressedThisFrame == true) { PressJoin(); } });
        }

        SetStatus(Configs.Multiplayer_Active ? "" : "Multiplayer is switched off in the Mods settings.", error: !Configs.Multiplayer_Active);
        SetBusy(false); // every control's state (Continue greyed out with no save)
        if (host)
        {
            ShowRegionLine();
        }
        else
        {
            TickRoomList();
        }

        HideOthersFromNavigation();
        if (EventSystem.current != null)
        {
            GameObject first = string.IsNullOrEmpty(m_Room.text) ? m_Room.gameObject
                : host ? (CanContinue() ? m_HostContinue.gameObject : m_HostNewGame.gameObject)
                : m_Join.gameObject;
            EventSystem.current.SetSelectedGameObject(first);
        }
    }

    // Host Game's right column: what the others need, how each way of hosting goes, and the region with its ping
    private void BuildHostInfo(Transform panel)
    {
        m_ListArea = Group(panel, "HostInfo");
        Transform info = m_ListArea.transform;
        Text(info, "HostTitle", "Your room", 32f, new Vector2(Right, 300f), new Vector2(760f, 50f), FontStyles.Bold);
        Text(info, "HostText",
            (OnDirect
                ? "The others join with the Multiplayer button on their main menu, your address (shown once you host) and, if you set one, the password. "
                : "The others join with the Multiplayer button on their main menu, the room name and, if you set one, the password. ") +
            "With \"List my room publicly\" on, they can pick your room from their list of open rooms instead.\n\n" +
            "New Game: your new world is opened to them once the game's opening (the first cutscenes and making your hobbit) is over.\n\n" +
            "Continue loads your latest save, Load Game lets you pick one; either is opened to them as it loads.\n\n" +
            "The main menu's own Continue, New Game and Load Game play offline.",
            22f, new Vector2(Right, 30f), new Vector2(740f, 470f), FontStyles.Normal, TextAlignmentOptions.TopLeft);
        if (OnPhoton)
        {
            m_RegionText = Text(info, "Region", "", 24f, new Vector2(Right - 130f, -310f), new Vector2(500f, 52f), FontStyles.Normal, TextAlignmentOptions.Left);
            m_ChangeRegion = NewButton(info, "Change region", new Vector2(Right + 250f, -310f), new Vector2(260f, 52f), OpenRegionPicker);
            m_ChangeRegion.GetComponentInChildren<TextMeshProUGUI>().fontSize = 24f;
        }
    }

    // The right column: the open rooms of this region, a page at a time, and the region with its ping
    private void BuildRoomList(Transform panel)
    {
        m_ListArea = Group(panel, "OpenRooms");
        Transform list = m_ListArea.transform;
        Text(list, "RoomsTitle", "Open rooms", 32f, new Vector2(Right, 300f), new Vector2(760f, 50f), FontStyles.Bold);
        m_ListHint = Text(list, "RoomsHint", "", 20f, new Vector2(Right, 258f), new Vector2(760f, 36f), FontStyles.Italic);

        for (int i = 0; i < RowsPerPage; i++)
        {
            int row = i;
            Button button = NewButton(list, "Room" + i, new Vector2(Right, 200f - i * 62f), new Vector2(760f, 56f), () =>
            {
                int index = m_ListPage * RowsPerPage + row;
                if (index < m_Rooms.Count)
                {
                    PressRoom(m_Rooms[index]);
                }
            });
            button.GetComponent<Image>().color = RowPaper;
            Destroy(button.GetComponentInChildren<TextMeshProUGUI>().gameObject);
            m_RoomNames[i] = Text(button.transform, "Name", "", 24f, new Vector2(-110f, 0f), new Vector2(510f, 50f), FontStyles.Bold, TextAlignmentOptions.Left);
            m_RoomDetails[i] = Text(button.transform, "Detail", "", 21f, new Vector2(260f, 0f), new Vector2(210f, 50f), FontStyles.Normal, TextAlignmentOptions.Right);
            foreach (TextMeshProUGUI text in new[] { m_RoomNames[i], m_RoomDetails[i] })
            {
                text.enableWordWrapping = false;
                text.overflowMode = TextOverflowModes.Ellipsis;
                text.richText = false; // names are typed by players
            }

            m_RoomRows[i] = button;
        }

        m_ListEmpty = Text(list, "RoomsNote", "", 23f, new Vector2(Right, 50f), new Vector2(700f, 220f), FontStyles.Italic);
        m_PrevPage = NewButton(list, "Previous", new Vector2(Right - 280f, -240f), new Vector2(180f, 46f), () => PressPage(-1));
        m_PageText = Text(list, "Page", "", 21f, new Vector2(Right, -240f), new Vector2(360f, 46f), FontStyles.Normal);
        m_NextPage = NewButton(list, "Next", new Vector2(Right + 280f, -240f), new Vector2(180f, 46f), () => PressPage(1));
        foreach (Button button in new[] { m_PrevPage, m_NextPage })
        {
            button.GetComponentInChildren<TextMeshProUGUI>().fontSize = 22f;
        }

        if (OnPhoton)
        {
            m_RegionText = Text(list, "Region", "", 24f, new Vector2(Right - 130f, -310f), new Vector2(500f, 52f), FontStyles.Normal, TextAlignmentOptions.Left);
            m_ChangeRegion = NewButton(list, "Change region", new Vector2(Right + 250f, -310f), new Vector2(260f, 52f), OpenRegionPicker);
            m_ChangeRegion.GetComponentInChildren<TextMeshProUGUI>().fontSize = 24f;
        }
        else
        {
            Text(list, "Region", OnDirect
                    ? $"Only rooms on your local network (port {Configs.Direct_Port}) are listed: join others by their address."
                    : "Steam lists rooms from everywhere.", 22f, new Vector2(Right, -310f), new Vector2(760f, 52f), FontStyles.Italic);
        }
    }

    // In place of the room list: every region with its ping, two columns
    private void BuildRegionPicker(Transform panel)
    {
        m_RegionArea = Group(panel, "Regions");
        Transform area = m_RegionArea.transform;
        Text(area, "RegionsTitle", "Choose a region", 32f, new Vector2(Right, 300f), new Vector2(760f, 50f), FontStyles.Bold);
        Text(area, "RegionsHint", "Everyone who plays together must use the same region. A lower ping is better.", 20f,
            new Vector2(Right, 258f), new Vector2(760f, 36f), FontStyles.Italic);

        int count = Configs.PhotonRegions.Count;
        int rows = (count + 1) / 2;
        m_RegionButtons = new Button[count];
        m_RegionLabels = new TextMeshProUGUI[count];
        for (int i = 0; i < count; i++)
        {
            int index = i;
            int column = i / rows;
            int row = i % rows;
            Button button = NewButton(area, "Region" + i, new Vector2(Right - 190f + column * 380f, 205f - row * 50f), new Vector2(366f, 44f),
                () => { if (m_RegionOrder != null && index < m_RegionOrder.Length) { PressRegion(m_RegionOrder[index]); } });
            button.GetComponent<Image>().color = RowPaper;
            m_RegionLabels[i] = button.GetComponentInChildren<TextMeshProUGUI>();
            m_RegionLabels[i].fontSize = 21f;
            m_RegionLabels[i].fontStyle = FontStyles.Normal;
            m_RegionLabels[i].enableWordWrapping = false;
            m_RegionLabels[i].overflowMode = TextOverflowModes.Ellipsis;
            m_RegionButtons[i] = button;
        }

        m_RegionStatus = Text(area, "RegionsStatus", "", 20f, new Vector2(Right, 205f - rows * 50f - 5f), new Vector2(760f, 36f), FontStyles.Italic);
        m_PingAgain = NewButton(area, "Ping again", new Vector2(Right - 140f, -310f), new Vector2(240f, 52f), PressPingAgain);
        m_RegionCancel = NewButton(area, "Cancel", new Vector2(Right + 140f, -310f), new Vector2(240f, 52f), CloseRegionPicker);
        foreach (Button button in new[] { m_PingAgain, m_RegionCancel })
        {
            button.GetComponentInChildren<TextMeshProUGUI>().fontSize = 24f;
        }

        m_RegionArea.SetActive(false);
    }

    private static string NoteText(Mode mode)
    {
        if (mode == Mode.Host)
        {
            return (OnPhoton ? "Over Photon: everyone must use the same region (bottom right)."
                       : OnDirect ? $"Direct: the others join with your address. Over the internet, your router must forward port {Configs.Direct_Port} (UDP)."
                       : "Over Steam: the others join with your room name.") +
                   "\nThe password is optional: players who join must type the same one.";
        }

        string transport = OnPhoton
            ? "Over Photon: everyone must use the same region (bottom right)."
            : OnDirect
                ? "Direct: type the host's address, or pick a room on your local network."
                : "Over Steam: join with the room name the host chose, or pick a public room.";
        return transport + "\nThe password is optional: type the host's if they set one. To host, use Host Game on the main menu.";
    }

    // An empty holder at the panel's centre, so its children are placed as the panel's are
    private static GameObject Group(Transform parent, string name)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)go.transform;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        return go;
    }

    private static Image NewImage(string name, Transform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.color = color;
        return image;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static TextMeshProUGUI Text(Transform parent, string name, string text, float size, Vector2 position, Vector2 box, FontStyles style,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)go.transform;
        rect.anchoredPosition = position;
        rect.sizeDelta = box;
        TextMeshProUGUI label = go.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
        {
            label.font = TMP_Settings.defaultFontAsset;
        }

        label.text = text;
        label.fontSize = size;
        label.fontStyle = style;
        label.color = Ink;
        label.alignment = alignment;
        label.enableWordWrapping = true;
        label.raycastTarget = false;
        return label;
    }

    private static TMP_InputField Field(Transform parent, string name, string value, string placeholder, Vector2 position, int limit, bool password = false)
    {
        // Built inactive: TMP_InputField wants its parts in place before it wakes
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.SetActive(false);
        go.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)go.transform;
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(460f, 54f);
        Image background = go.AddComponent<Image>();
        background.color = Color.white;
        Outline fieldEdge = go.AddComponent<Outline>();
        fieldEdge.effectColor = new Color(Ink.r, Ink.g, Ink.b, 0.6f);
        fieldEdge.effectDistance = new Vector2(2f, -2f);

        GameObject area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
        area.transform.SetParent(go.transform, false);
        RectTransform areaRect = (RectTransform)area.transform;
        Stretch(areaRect);
        areaRect.offsetMin = new Vector2(14f, 6f);
        areaRect.offsetMax = new Vector2(-14f, -6f);

        TextMeshProUGUI hint = Text(area.transform, "Placeholder", placeholder, 26f, Vector2.zero, Vector2.zero, FontStyles.Italic, TextAlignmentOptions.Left);
        Stretch(hint.rectTransform);
        hint.color = new Color(Ink.r, Ink.g, Ink.b, 0.45f);
        hint.enableWordWrapping = false;
        TextMeshProUGUI text = Text(area.transform, "Text", "", 26f, Vector2.zero, Vector2.zero, FontStyles.Normal, TextAlignmentOptions.Left);
        Stretch(text.rectTransform);
        text.enableWordWrapping = false;
        text.richText = false;

        TMP_InputField field = go.AddComponent<TMP_InputField>();
        field.textViewport = areaRect;
        field.textComponent = text;
        field.placeholder = hint;
        field.targetGraphic = background;
        field.lineType = TMP_InputField.LineType.SingleLine;
        if (password)
        {
            // Shown as asterisks
            field.contentType = TMP_InputField.ContentType.Password;
        }

        field.characterLimit = limit;
        field.richText = false;
        if (TMP_Settings.defaultFontAsset != null)
        {
            field.fontAsset = TMP_Settings.defaultFontAsset;
        }

        field.pointSize = 26f;
        go.SetActive(true);
        field.text = value ?? "";
        return field;
    }

    private static Button NewButton(Transform parent, string label, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction onClick)
    {
        Image image = NewImage(label.Replace(" ", "").Replace(":", "") + "Button", parent, ButtonPaper);
        Outline buttonEdge = image.gameObject.AddComponent<Outline>();
        buttonEdge.effectColor = new Color(Ink.r, Ink.g, Ink.b, 0.7f);
        buttonEdge.effectDistance = new Vector2(2f, -2f);
        image.rectTransform.anchoredPosition = position;
        image.rectTransform.sizeDelta = size;
        Button button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(1.08f, 1.05f, 0.95f);
        colors.selectedColor = new Color(1.08f, 1.05f, 0.95f);
        colors.disabledColor = new Color(0.75f, 0.75f, 0.75f, 0.6f);
        button.colors = colors;
        button.onClick.AddListener(onClick);
        TextMeshProUGUI text = Text(image.transform, "Label", label, 28f, Vector2.zero, size, FontStyles.Bold);
        Stretch(text.rectTransform);
        return button;
    }
}
