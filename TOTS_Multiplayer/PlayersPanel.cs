using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RealtimeService;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.Lorebook;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using RealtimePlayer = RealtimeService.Player;

namespace Multiplayer;

/// <summary>
/// The in-game list of the players in the room (BACKLOG 5.3), with the host's Remove (5.5). Opened from the pause menu's Game
/// Options by the button that reads Host Multiplayer while this game is in no room (5.8) and <b>Players</b> while it is in one
/// (<see cref="LorebookHostButton"/>). It shows the room's name (what the others join with, 5.1), how many are in it, for the
/// host whether it has a password and is listed publicly, and a row per player: the hobbit's name as its name tag shows it
/// (A-17) with the player's name in the room, whether they host, are this player, are away (dropped, within the room's
/// player TTL), watch a cutscene (A-09) or wait in bed (A-13), and their ping (5.10). For the host each other player's row has
/// <b>Remove</b>, which asks first: <b>Remove</b> (their game leaves the room and carries on offline in a copy of this
/// world; they can join again) or <b>Remove and block</b> (also refused when they try to join again, until this room ends:
/// <see cref="HostPacketService"/>), or Cancel.
/// <para>Built in code over the pause menu as the main menu's multiplayer menu is (<see cref="MultiplayerMenu"/>'s paper and
/// ink): the pause menu stays open beneath it, its buttons and tabs switched off meanwhile, and its Back (Escape, the
/// gamepad's B) closes this panel first (<see cref="PlayersPanel_Patches"/>). In a room the game is not paused (G-10), so the
/// world carries on meanwhile. Closing the pause menu closes it too.</para>
/// </summary>
public sealed class PlayersPanel : MonoBehaviour
{
    private const int MaxRows = 10;
    private const float RowStep = 50f;
    private const float FirstRowY = 205f;

    private LorebookOptions m_Options;
    private TextMeshProUGUI m_RoomLine;
    private TextMeshProUGUI m_DetailLine;
    private TextMeshProUGUI m_Status;
    private TextMeshProUGUI m_More;
    private Button m_Close;
    private readonly Image[] m_RowBacks = new Image[MaxRows];
    private readonly TextMeshProUGUI[] m_RowNames = new TextMeshProUGUI[MaxRows];
    private readonly TextMeshProUGUI[] m_RowMarks = new TextMeshProUGUI[MaxRows];
    private readonly TextMeshProUGUI[] m_RowPings = new TextMeshProUGUI[MaxRows];
    private readonly Button[] m_RowRemove = new Button[MaxRows];
    private GameObject m_Confirm;
    private TextMeshProUGUI m_ConfirmText;
    private Button m_ConfirmRemove;
    private Button m_ConfirmBlock;
    private Button m_ConfirmCancel;
    private List<Row> m_Rows = new List<Row>();
    private Row m_Asking;
    private bool m_StatusIsError;
    private float m_NextRefresh;
    private string m_LastSignature;

    /// <summary>The open panel, or null.</summary>
    public static PlayersPanel Current { get; private set; }

    /// <summary>The frame it last closed on (the pause menu's Back that closed it closes nothing else that frame).</summary>
    public static int ClosedOnFrame { get; private set; } = -1;

    /// <summary>Times it was opened, for the status.</summary>
    public static int Opened { get; private set; }

    /// <summary>The rows shown now.</summary>
    public IReadOnlyList<Row> Rows => m_Rows;

    /// <summary>The player the Remove question is about, or null.</summary>
    public Row Asking => m_Asking;

    public string RoomLine => m_RoomLine != null ? m_RoomLine.text : null;
    public string DetailLine => m_DetailLine != null ? m_DetailLine.text : null;
    public string StatusText => m_Status != null ? m_Status.text : null;
    public bool StatusIsError => m_StatusIsError;
    public string ConfirmText => m_Confirm != null && m_Confirm.activeSelf ? m_ConfirmText.text : null;

    /// <summary>One player's row.</summary>
    public sealed class Row
    {
        public int ActorID;
        public string UserID;
        public string RoomName;      // the player's name in the room (Photon / Player Name)
        public string Label;         // what the row shows as its name (TextMesh Pro text: names escaped)
        public string PlainName;     // the hobbit's name, or the room name, for the questions and the log
        public List<string> Marks = new List<string>();
        public long PingMs = -1;
        public bool IsHost;
        public bool IsLocal;
        public bool IsActive;
        public bool CanRemove;
        public bool Removing;
    }

    // ------------------------------------------------------------------ opening and closing

    /// <summary>Whether the pause menu's button opens this now: multiplayer on, in a world, in a room.</summary>
    public static bool CanOpen(out string why)
    {
        RealtimeManager manager = RealtimeManager.Instance;
        if (!Configs.Multiplayer_Active) { why = "multiplayer is off in the settings"; return false; }
        if (manager == null || !manager.HasJoinedRoom) { why = "in no room"; return false; }
        if (!Singleton<TotsSystemGameStates>.Exists || Singleton<TotsSystemGameStates>.Instance.Current != TotsSystemGameStates.RunningState.InWorld)
        {
            why = "not in a world";
            return false;
        }

        why = null;
        return true;
    }

    /// <summary>Opens the panel over the pause menu's options page.</summary>
    public static PlayersPanel Open(LorebookOptions options, string why)
    {
        if (Current != null)
        {
            return Current;
        }

        GameObject root = new GameObject("MultiplayerPlayersPanel");
        PlayersPanel panel = root.AddComponent<PlayersPanel>();
        panel.m_Options = options;
        panel.Build();
        Current = panel;
        Opened++;
        panel.HoldPauseMenu(true);
        panel.Refresh(force: true);
        panel.SelectDefault();
        Debug.Log($"[PlayersPanel] Opened ({why})");
        return panel;
    }

    public void Close(string why)
    {
        if (Current == this)
        {
            Current = null;
        }

        ClosedOnFrame = Time.frameCount;
        HoldPauseMenu(false);
        Debug.Log($"[PlayersPanel] Closed ({why})");
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (Current == this)
        {
            Current = null;
            HoldPauseMenu(false);
        }
    }

    // The pause menu's options page beneath: its buttons and the tabs off while this is open (as the game does while one of
    // its sections is open), back on when it closes; the button that opened it selected again
    private void HoldPauseMenu(bool hold)
    {
        if (m_Options == null)
        {
            return;
        }

        try
        {
            m_Options.ToggleButtonsEnabled(!hold);
            if (m_Options.m_LorebookUIScreen != null)
            {
                m_Options.m_LorebookUIScreen.EnableDisableTabControls(!hold);
            }

            if (!hold && LorebookHostButton.Current != null && EventSystem.current != null && LorebookHostButton.Current.isActiveAndEnabled)
            {
                EventSystem.current.SetSelectedGameObject(LorebookHostButton.Current.gameObject);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[PlayersPanel] Could not {(hold ? "hold" : "free")} the pause menu: {e.Message}");
        }
    }

    private void Update()
    {
        // The pause menu closed (its own close, or the game left it), the world or the room gone: nothing to show over
        bool paused = Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates game) && game != null && game.PauseGameState.Enabled;
        if (!paused || m_Options == null || !m_Options.isActiveAndEnabled)
        {
            Close("the pause menu closed");
            return;
        }

        if (!CanOpen(out string why))
        {
            Close(why);
            return;
        }

        if (Time.unscaledTime >= m_NextRefresh)
        {
            Refresh(force: false);
        }
    }

    // ------------------------------------------------------------------ actions

    /// <summary>A row's Remove: asks first (the host only).</summary>
    public string PressRemove(int actorID)
    {
        Row row = m_Rows.FirstOrDefault(r => r.ActorID == actorID);
        if (row == null)
        {
            return "no such player in the list";
        }

        if (!row.CanRemove)
        {
            return "that player cannot be removed now";
        }

        m_Asking = row;
        SetStatus("", error: false);
        m_ConfirmText.text = $"Remove {row.Label} from the room?\n" +
                             "Their game leaves the room and carries on offline in a copy of this world.\n" +
                             "Remove and block also refuses them if they try to join again, until you host anew.";
        m_Confirm.SetActive(true);
        WireNavigation();
        EventSystem.current?.SetSelectedGameObject(m_ConfirmCancel.gameObject);
        Debug.Log($"[PlayersPanel] Asking whether to remove {row.PlainName} (actor {row.ActorID})");
        return null;
    }

    /// <summary>The question's answer: remove (with block or not), or cancel (<paramref name="remove"/> false).</summary>
    public string Answer(bool remove, bool block)
    {
        Row row = m_Asking;
        m_Asking = null;
        m_Confirm.SetActive(false);
        WireNavigation();
        if (row == null)
        {
            return "nothing was asked";
        }

        if (!remove)
        {
            Debug.Log($"[PlayersPanel] Not removing {row.PlainName}");
            SelectDefault();
            return null;
        }

        HostPacketService service = RealtimeManager.Instance != null ? RealtimeManager.Instance.GetComponent<HostPacketService>() : null;
        string refused = service == null ? "no host service" : service.Remove(row.ActorID, block);
        if (refused != null)
        {
            SetStatus($"Could not remove {row.Label}: {refused}.", error: true);
        }
        else
        {
            SetStatus(block ? $"{row.Label} has been removed and cannot join this room again." : $"{row.Label} has been removed.", error: false);
        }

        Refresh(force: true);
        SelectDefault();
        return refused;
    }

    // ------------------------------------------------------------------ the rows

    /// <summary>Every player in the room as the panel lists them (the host first, then this player, then by name).</summary>
    public static List<Row> CurrentRows()
    {
        List<Row> rows = new List<Row>();
        RealtimeManager manager = RealtimeManager.Instance;
        IRealtimeLayer layer = manager != null ? manager.Layer : null;
        if (manager == null || layer == null || !manager.HasJoinedRoom || RealtimeService.PlayerManager.Instance == null)
        {
            return rows;
        }

        bool host = layer.LocalPlayerIsHost;
        HostPacketService service = manager.GetComponent<HostPacketService>();
        HashSet<int> removing = service != null ? new HashSet<int>(service.PendingRemovals.Select(r => r.ActorID)) : new HashSet<int>();
        HashSet<int> inBed = new HashSet<int>();
        try
        {
            ClockService clock = ClockService.Local;
            if (clock != null)
            {
                inBed.UnionWith(clock.BedState().inBed);
            }
        }
        catch (Exception)
        {
            // The clock is between worlds: no one is in bed
        }

        long localPing = layer is ILocalPing pinger && layer.IsConnected ? pinger.LocalPingMs : -1;
        foreach (RealtimePlayer player in RealtimeService.PlayerManager.Instance.Players.Where(p => p != null))
        {
            Row row = new Row
            {
                ActorID = player.ActorID,
                UserID = player.UserID,
                RoomName = player.Name ?? "",
                IsHost = player.IsHost,
                IsLocal = player.IsLocal,
                IsActive = player.IsActive,
                PingMs = player.IsLocal ? localPing : player.Ping > 0 ? player.Ping : -1,
                Removing = removing.Contains(player.ActorID),
            };

            string hobbit = ChatWindow.SenderLabel(player.UserID, player.Name);
            string plainHobbit = StripNoParse(hobbit);
            bool hobbitIsRoomName = string.Equals(plainHobbit, row.RoomName, StringComparison.Ordinal) || string.IsNullOrEmpty(row.RoomName);
            row.Label = hobbitIsRoomName ? hobbit : hobbit + " <size=80%>(" + ChatWindow.Escape(row.RoomName) + ")</size>";
            row.PlainName = plainHobbit;

            if (row.IsHost) { row.Marks.Add("host"); }
            if (row.IsLocal) { row.Marks.Add("you"); }
            if (!row.IsActive) { row.Marks.Add("away"); }
            if (row.Removing) { row.Marks.Add("leaving"); }
            if (IsWatching(row)) { row.Marks.Add("watching a cutscene"); }
            if (inBed.Contains(row.ActorID)) { row.Marks.Add("in bed"); }

            row.CanRemove = host && !row.IsLocal && row.IsActive && !row.Removing;
            rows.Add(row);
        }

        return rows.OrderByDescending(r => r.IsHost).ThenByDescending(r => r.IsLocal).ThenBy(r => r.PlainName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsWatching(Row row)
    {
        if (row.IsLocal)
        {
            return CutsceneSync.Local.IsWatching;
        }

        foreach (CutsceneSync.PlayerCutscene cutscene in CutsceneSync.Players)
        {
            if (cutscene != null && string.Equals(cutscene.UserID, row.UserID, StringComparison.OrdinalIgnoreCase))
            {
                return cutscene.Watching.IsWatching;
            }
        }

        return false;
    }

    private static string StripNoParse(string text)
    {
        return (text ?? "").Replace("<noparse>", "").Replace("</noparse>", "").Replace("</​noparse", "</noparse");
    }

    private void Refresh(bool force)
    {
        m_NextRefresh = Time.unscaledTime + 0.5f;
        RealtimeManager manager = RealtimeManager.Instance;
        IRealtimeLayer layer = manager != null ? manager.Layer : null;
        if (manager == null || layer == null)
        {
            return;
        }

        List<Row> rows = CurrentRows();
        RealtimeService.Room room = manager.CurrentRoom;
        bool host = layer.LocalPlayerIsHost;
        string roomLine = room != null
            ? $"Room <b>{ChatWindow.Escape(room.Name)}</b> · {rows.Count} of {room.MaxPlayers} players"
            : "In no room";
        string detail;
        if (host)
        {
            detail = "You are the host. The others join with this room name" + (RoomPassword.IsSet ? " and your password" : "") + "." +
                     (Configs.Photon_PublicRoom ? " It is listed in the open rooms." : " It is not listed publicly.");
        }
        else
        {
            Row hostRow = rows.FirstOrDefault(r => r.IsHost);
            detail = "Hosted by " + (hostRow != null ? hostRow.Label : "?") + ". Only the host can remove players.";
        }

        string signature = roomLine + "|" + detail + "|" + string.Join("|", rows.Select(r => $"{r.ActorID}:{r.Label}:{string.Join(",", r.Marks)}:{r.PingMs}:{r.CanRemove}"));
        if (!force && signature == m_LastSignature)
        {
            return;
        }

        m_LastSignature = signature;
        m_Rows = rows;
        m_RoomLine.text = roomLine;
        m_DetailLine.text = detail;
        for (int i = 0; i < MaxRows; i++)
        {
            bool shown = i < rows.Count;
            m_RowBacks[i].gameObject.SetActive(shown);
            if (!shown)
            {
                continue;
            }

            Row row = rows[i];
            m_RowNames[i].text = row.Label;
            m_RowMarks[i].text = string.Join(" · ", row.Marks);
            m_RowPings[i].text = row.PingMs >= 0 ? $"{row.PingMs} ms" : "";
            m_RowRemove[i].gameObject.SetActive(host && !row.IsLocal);
            m_RowRemove[i].interactable = row.CanRemove && m_Asking == null;
        }

        m_More.text = rows.Count > MaxRows ? $"and {rows.Count - MaxRows} more" : "";

        // The question is about a player who has gone meanwhile: nothing to ask
        if (m_Asking != null && rows.All(r => r.ActorID != m_Asking.ActorID))
        {
            string gone = m_Asking.Label;
            Answer(remove: false, block: false);
            SetStatus($"{gone} has left.", error: false);
        }

        WireNavigation();
    }

    private void SetStatus(string text, bool error)
    {
        m_StatusIsError = error;
        m_Status.text = text ?? "";
        m_Status.color = error ? MultiplayerMenu.ErrorInk : MultiplayerMenu.Ink;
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

        // A veil over the pause menu, which also takes the clicks meant for it
        Image veil = MultiplayerMenu.NewImage("Veil", transform, new Color(0.05f, 0.03f, 0.02f, 0.45f));
        veil.rectTransform.sizeDelta = new Vector2(8000f, 8000f);

        Image panel = MultiplayerMenu.NewImage("Panel", transform, MultiplayerMenu.Paper);
        panel.rectTransform.sizeDelta = new Vector2(1240f, 860f);
        Outline edge = panel.gameObject.AddComponent<Outline>();
        edge.effectColor = MultiplayerMenu.Ink;
        edge.effectDistance = new Vector2(4f, -4f);
        Transform p = panel.transform;

        MultiplayerMenu.Text(p, "Title", "Players", 46f, new Vector2(0f, 375f), new Vector2(1100f, 64f), FontStyles.Bold);
        m_RoomLine = MultiplayerMenu.Text(p, "Room", "", 28f, new Vector2(0f, 315f), new Vector2(1160f, 44f), FontStyles.Normal);
        m_DetailLine = MultiplayerMenu.Text(p, "Detail", "", 21f, new Vector2(0f, 270f), new Vector2(1160f, 40f), FontStyles.Italic);

        for (int i = 0; i < MaxRows; i++)
        {
            int index = i;
            float y = FirstRowY - i * RowStep;
            Image back = MultiplayerMenu.NewImage("Row" + i, p, MultiplayerMenu.RowPaper);
            back.rectTransform.anchoredPosition = new Vector2(0f, y);
            back.rectTransform.sizeDelta = new Vector2(1160f, 44f);
            back.raycastTarget = false;
            m_RowBacks[i] = back;
            m_RowNames[i] = MultiplayerMenu.Text(back.transform, "Name", "", 24f, new Vector2(-300f, 0f), new Vector2(520f, 42f), FontStyles.Bold, TextAlignmentOptions.Left);
            m_RowMarks[i] = MultiplayerMenu.Text(back.transform, "Marks", "", 20f, new Vector2(180f, 0f), new Vector2(420f, 42f), FontStyles.Italic, TextAlignmentOptions.Left);
            m_RowPings[i] = MultiplayerMenu.Text(back.transform, "Ping", "", 21f, new Vector2(365f, 0f), new Vector2(100f, 42f), FontStyles.Normal, TextAlignmentOptions.Right);
            foreach (TextMeshProUGUI text in new[] { m_RowNames[i], m_RowMarks[i], m_RowPings[i] })
            {
                text.enableWordWrapping = false;
                text.overflowMode = TextOverflowModes.Ellipsis;
            }

            m_RowRemove[i] = MultiplayerMenu.NewButton(back.transform, "Remove", new Vector2(510f, 0f), new Vector2(120f, 38f), () =>
            {
                if (index < m_Rows.Count)
                {
                    PressRemove(m_Rows[index].ActorID);
                }
            });
            m_RowRemove[i].GetComponentInChildren<TextMeshProUGUI>().fontSize = 21f;
            back.gameObject.SetActive(false);
        }

        m_More = MultiplayerMenu.Text(p, "More", "", 20f, new Vector2(0f, FirstRowY - MaxRows * RowStep + 10f), new Vector2(1100f, 30f), FontStyles.Italic);
        m_Status = MultiplayerMenu.Text(p, "Status", "", 23f, new Vector2(0f, -330f), new Vector2(1160f, 40f), FontStyles.Normal);
        m_Close = MultiplayerMenu.NewButton(p, "Close", new Vector2(0f, -385f), new Vector2(240f, 54f), () => Close("Close"));

        // The question before a removal, over the rows
        m_Confirm = MultiplayerMenu.Group(p, "Confirm");
        Image shade = MultiplayerMenu.NewImage("Shade", m_Confirm.transform, new Color(MultiplayerMenu.Paper.r, MultiplayerMenu.Paper.g, MultiplayerMenu.Paper.b, 0.7f));
        shade.rectTransform.sizeDelta = new Vector2(1240f, 860f);
        Image box = MultiplayerMenu.NewImage("Box", m_Confirm.transform, MultiplayerMenu.Paper);
        box.rectTransform.sizeDelta = new Vector2(960f, 330f);
        Outline boxEdge = box.gameObject.AddComponent<Outline>();
        boxEdge.effectColor = MultiplayerMenu.Ink;
        boxEdge.effectDistance = new Vector2(3f, -3f);
        m_ConfirmText = MultiplayerMenu.Text(box.transform, "Question", "", 24f, new Vector2(0f, 55f), new Vector2(900f, 180f), FontStyles.Normal);
        m_ConfirmRemove = MultiplayerMenu.NewButton(box.transform, "Remove", new Vector2(-300f, -105f), new Vector2(260f, 56f), () => Answer(remove: true, block: false));
        m_ConfirmBlock = MultiplayerMenu.NewButton(box.transform, "Remove and block", new Vector2(0f, -105f), new Vector2(300f, 56f), () => Answer(remove: true, block: true));
        m_ConfirmCancel = MultiplayerMenu.NewButton(box.transform, "Cancel", new Vector2(300f, -105f), new Vector2(260f, 56f), () => Answer(remove: false, block: false));
        foreach (Button button in new[] { m_ConfirmRemove, m_ConfirmBlock, m_ConfirmCancel })
        {
            button.GetComponentInChildren<TextMeshProUGUI>().fontSize = 25f;
        }

        m_Confirm.SetActive(false);
    }

    // Explicit navigation for the keyboard and gamepad, so it never leaves the panel for the pause menu beneath
    private void WireNavigation()
    {
        List<Selectable> order = new List<Selectable>();
        if (m_Confirm != null && m_Confirm.activeSelf)
        {
            order.AddRange(new Selectable[] { m_ConfirmRemove, m_ConfirmBlock, m_ConfirmCancel });
            for (int i = 0; i < order.Count; i++)
            {
                Navigation nav = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = order[(i + order.Count - 1) % order.Count],
                    selectOnRight = order[(i + 1) % order.Count],
                };
                order[i].navigation = nav;
            }

            return;
        }

        for (int i = 0; i < MaxRows; i++)
        {
            if (m_RowRemove[i] != null && m_RowRemove[i].gameObject.activeInHierarchy && m_RowRemove[i].interactable)
            {
                order.Add(m_RowRemove[i]);
            }
        }

        order.Add(m_Close);
        for (int i = 0; i < order.Count; i++)
        {
            Navigation nav = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = order[(i + order.Count - 1) % order.Count],
                selectOnDown = order[(i + 1) % order.Count],
            };
            order[i].navigation = nav;
        }

        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected == null || !selected.activeInHierarchy || selected.transform.root != transform)
        {
            SelectDefault();
        }
    }

    private void SelectDefault()
    {
        if (EventSystem.current != null && m_Close != null)
        {
            EventSystem.current.SetSelectedGameObject(m_Close.gameObject);
        }
    }
}

/// <summary>The pause menu's Back closes the Players panel (5.3) first, not the pause menu.</summary>
[HarmonyPatch]
public static class PlayersPanel_Patches
{
    [HarmonyPatch(typeof(LorebookOptions), nameof(LorebookOptions.OnBack))]
    [HarmonyPrefix]
    private static bool OnBack_Prefix()
    {
        PlayersPanel panel = PlayersPanel.Current;
        if (panel != null)
        {
            panel.Close("the pause menu's Back");
            return false;
        }

        // Closed by this same press a moment ago (its own Escape): the pause menu stays
        return PlayersPanel.ClosedOnFrame != Time.frameCount;
    }

    [HarmonyPatch(typeof(LorebookUIScreen), nameof(LorebookUIScreen.OnTabLeft))]
    [HarmonyPatch(typeof(LorebookUIScreen), nameof(LorebookUIScreen.OnTabRight))]
    [HarmonyPrefix]
    private static bool Tab_Prefix() => PlayersPanel.Current == null;
}
