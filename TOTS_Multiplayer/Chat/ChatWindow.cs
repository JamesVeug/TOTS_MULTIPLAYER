using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.UI;
using GamePlayerManager = TotS.PlayerManager;

namespace Multiplayer;

/// <summary>
/// The chat (BACKLOG 5.4): the log in the bottom-left corner and the field a message is typed in. The chat key
/// (<c>Multiplayer</c> / <c>Chat Key</c>, Enter by default; a keyboard key, which a Steam Deck's button can be given in Steam's
/// controller settings) opens the field while the player walks about in a room (<see cref="SessionNotice.PlayerIsFree"/>); Enter
/// sends, Escape cancels. While it is open the game takes no input from any device (its input actions are limited to no device,
/// as the game's own debug panel limits them to one gamepad), so the hobbit stands still and no menu opens; the typed characters
/// come from the keyboard's text input, or on a Steam Deck (or with a gamepad in Big Picture mode) from Steam's on-screen
/// keyboard, which opens with the field and sends what is submitted there (<see cref="SteamTextInput"/>). The log shows the last
/// messages (the sender's hobbit name as its name tag shows it, A-17, then the text, shown as typed) and fades out a while after
/// the newest; while the field is open it shows more and does not fade. Chat commands (<c>!name</c>) are sent but never shown.
/// Hidden in this game's cutscenes and the night, like the name tags (A-09), out of a room and out of the world. The speech
/// bubbles are <see cref="ChatBubbles"/>'.
/// </summary>
public class ChatWindow : MonoBehaviour
{
    private const int LogLines = 5;
    private const int OpenLogLines = 10;
    private const float FadeAfterSeconds = 10f;
    private const float FadeSeconds = 1.5f;
    private const float RedrawSeconds = 0.25f;
    private const float LingerAfterCloseSeconds = 4f;

    // Layout at 1080 lines (the canvas scales with the screen's height)
    private const float Left = 24f;
    private const float FieldBottom = 250f;
    private const float FieldHeight = 40f;
    private const float Gap = 8f;
    private const float Width = 600f;
    private const float FontSize = 22f;
    private const float PadX = 12f;
    private const float PadY = 7f;

    private const string NameColour = "#F2D27A";
    private const string HintColour = "#BDB49C";

    // Backspace held down repeats after this long, this often
    private const float RepeatDelay = 0.45f;
    private const float RepeatEvery = 0.04f;

    // The game's input comes back once every key is up, or after this long at most
    private const float RestoreAfterSeconds = 1f;

    private static ChatWindow s_Instance;

    private Canvas m_Canvas;
    private GameObject m_Log;
    private CanvasGroup m_LogGroup;
    private RectTransform m_LogPanel;
    private TextMeshProUGUI m_LogText;
    private GameObject m_Field;
    private RectTransform m_FieldPanel;
    private TextMeshProUGUI m_FieldText;

    private MessagingPacketService m_Service;
    private float m_NextRedraw;
    private string m_LogShown = "";
    private string m_FieldShown;
    private float m_NewestAt = -1000f;
    private string m_HiddenBecause = "not drawn yet";

    private bool m_Open;
    private readonly StringBuilder m_Draft = new StringBuilder();
    private Keyboard m_TextKeyboard;
    private float m_BackspaceNext;
    private float m_OpenedAt;

    // The game's input, limited to no device while the field is open
    private bool m_Blocking;
    private ReadOnlyArray<InputDevice>? m_SavedDevices;
    private float m_RestoreBy;
    private float m_RestoreNotBefore;
    private bool m_RestorePending;

    // The message is being typed on Steam's keyboard (a Steam Deck, or a gamepad in Big Picture mode)
    private bool m_OnSteamKeyboard;

    private int m_Sent;
    private int m_Cancelled;
    private string m_LastClosed = "";

    /// <summary>The field is open now.</summary>
    public static bool IsOpen => s_Instance != null && s_Instance.m_Open;

    /// <summary>The game takes no input now (the field is open, or was just closed with a key still down).</summary>
    public static bool BlocksGameInput => s_Instance != null && s_Instance.m_Blocking;

    private void Awake()
    {
        s_Instance = this;

        m_Canvas = gameObject.AddComponent<Canvas>();
        m_Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Under the game's own screen-space menus (they cover it), over the name tags (-100)
        m_Canvas.sortingOrder = -90;
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
    }

    private void OnDestroy()
    {
        Close("the chat window went", sent: false);
        RestoreGameInput();
        Listen(null);
        if (s_Instance == this)
        {
            s_Instance = null;
        }
    }

    // ------------------------------------------------------------------ every frame

    private void Update()
    {
        MessagingPacketService service = MainService();
        Listen(service);

        if (m_RestorePending && Time.unscaledTime >= m_RestoreNotBefore
                             && (Time.unscaledTime >= m_RestoreBy || Keyboard.current == null || !Keyboard.current.anyKey.isPressed))
        {
            RestoreGameInput();
        }

        string blocked = WhyNotOpen(service);
        if (m_Open)
        {
            if (blocked != null)
            {
                Close(blocked, sent: false);
            }
            else if (!m_OnSteamKeyboard)
            {
                Type(service);
            }
        }
        else if (blocked == null && Keyboard.current != null && !m_RestorePending)
        {
            KeyControl key = KeyOf(Keyboard.current, Configs.Multiplayer_ChatKey);
            if (key != null && key.wasPressedThisFrame)
            {
                Open();
            }
        }

        if (!EnsureUI())
        {
            return;
        }

        Draw(service);
    }

    /// <summary>Why the field cannot be open now, or null when it can.</summary>
    private static string WhyNotOpen(MessagingPacketService service)
    {
        if (!Configs.Multiplayer_Active)
        {
            return "multiplayer is off";
        }

        if (service == null || RealtimeManager.Instance == null || !RealtimeManager.Instance.HasJoinedRoom)
        {
            return "in no room";
        }

        if (!service.IsSynced)
        {
            return "still joining";
        }

        if (CutsceneSync.LocalHoldsPlayer)
        {
            return "this game plays a cutscene or the night";
        }

        if (!SessionNotice.PlayerIsFree())
        {
            return "the player is busy (a menu, a dialogue, ...)";
        }

        return null;
    }

    private void Open()
    {
        m_Open = true;
        m_OpenedAt = Time.unscaledTime;
        m_Draft.Clear();
        m_TextKeyboard = Keyboard.current;
        m_TextKeyboard.onTextInput += OnTextInput;
        BlockGameInput();
        m_NextRedraw = 0f;
        Debug.Log("Chat: the field is open");

        // No keyboard to type on (a Steam Deck, or a gamepad in Big Picture mode): the message is typed on Steam's keyboard
        m_OnSteamKeyboard = SteamTextInput.Wanted
                            && SteamTextInput.Show("Chat message", "", MessagingPacketService.MaxLength, password: false, OnSteamKeyboardText);
    }

    // Steam's keyboard closed: its text is sent as Enter sends the field's, or the field closes as Escape closes it
    private void OnSteamKeyboardText(string text)
    {
        if (!m_Open || !m_OnSteamKeyboard)
        {
            Debug.Log("Chat: Steam's keyboard closed after the field did; its text is dropped");
            return;
        }

        m_OnSteamKeyboard = false;
        if (text == null)
        {
            Close("cancelled on Steam's keyboard", sent: false);
            return;
        }

        string clean = MessagingPacketService.Clean(text);
        if (clean.Length == 0)
        {
            Close("nothing typed", sent: false);
            return;
        }

        if (WhyNotOpen(MainService()) is string blocked)
        {
            Close(blocked, sent: false);
            return;
        }

        MessageNetworkEvent.Broadcast(clean);
        m_Sent++;
        Close("sent", sent: true);
    }

    private void Close(string why, bool sent)
    {
        if (!m_Open)
        {
            return;
        }

        m_Open = false;
        bool steamKeyboard = m_OnSteamKeyboard || SteamTextInput.JustClosed;
        m_OnSteamKeyboard = false; // a Steam keyboard still up: its text is dropped when it closes
        if (m_TextKeyboard != null)
        {
            m_TextKeyboard.onTextInput -= OnTextInput;
            m_TextKeyboard = null;
        }

        if (!sent)
        {
            m_Cancelled++;
        }

        m_LastClosed = why;
        m_Draft.Clear();
        m_NextRedraw = 0f;

        // The log stays a few seconds after the field closes, then fades as usual
        m_NewestAt = Mathf.Max(m_NewestAt, Time.unscaledTime - FadeAfterSeconds + LingerAfterCloseSeconds);

        // The key that closed it is still down: the game gets its input back once it is let go
        m_RestorePending = m_Blocking;
        m_RestoreBy = Time.unscaledTime + RestoreAfterSeconds;

        // Steam's keyboard closed with a gamepad button (or a tap) that may still be down: a moment's wait, so it does not reach the hobbit
        m_RestoreNotBefore = steamKeyboard ? Time.unscaledTime + 0.3f : 0f;
        Debug.Log($"Chat: the field is closed ({why})");
    }

    private void OnTextInput(char c)
    {
        if (!m_Open || char.IsControl(c) || m_Draft.Length >= MessagingPacketService.MaxLength)
        {
            return;
        }

        m_Draft.Append(c);
    }

    private void Type(MessagingPacketService service)
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            Close("no keyboard", sent: false);
            return;
        }

        if (keyboard.escapeKey.wasPressedThisFrame)
        {
            Close("cancelled", sent: false);
            return;
        }

        if ((keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame) && Time.unscaledTime > m_OpenedAt)
        {
            string text = MessagingPacketService.Clean(m_Draft.ToString());
            if (text.Length == 0)
            {
                Close("nothing typed", sent: false);
                return;
            }

            MessageNetworkEvent.Broadcast(text);
            m_Sent++;
            Close("sent", sent: true);
            return;
        }

        if (keyboard.ctrlKey.isPressed && keyboard.vKey.wasPressedThisFrame)
        {
            Paste();
        }

        if (keyboard.backspaceKey.wasPressedThisFrame)
        {
            Backspace(keyboard.ctrlKey.isPressed);
            m_BackspaceNext = Time.unscaledTime + RepeatDelay;
        }
        else if (keyboard.backspaceKey.isPressed && Time.unscaledTime >= m_BackspaceNext)
        {
            Backspace(keyboard.ctrlKey.isPressed);
            m_BackspaceNext = Time.unscaledTime + RepeatEvery;
        }
    }

    private void Backspace(bool word)
    {
        if (m_Draft.Length == 0)
        {
            return;
        }

        if (word)
        {
            int end = m_Draft.Length;
            while (end > 0 && m_Draft[end - 1] == ' ')
            {
                end--;
            }

            while (end > 0 && m_Draft[end - 1] != ' ')
            {
                end--;
            }

            m_Draft.Length = end;
            return;
        }

        int remove = m_Draft.Length >= 2 && char.IsLowSurrogate(m_Draft[m_Draft.Length - 1]) && char.IsHighSurrogate(m_Draft[m_Draft.Length - 2]) ? 2 : 1;
        m_Draft.Length -= remove;
    }

    private void Paste()
    {
        string clip;
        try
        {
            clip = GUIUtility.systemCopyBuffer;
        }
        catch (Exception)
        {
            return;
        }

        foreach (char c in clip ?? "")
        {
            if (m_Draft.Length >= MessagingPacketService.MaxLength)
            {
                break;
            }

            m_Draft.Append(char.IsControl(c) ? ' ' : c);
        }
    }

    // ------------------------------------------------------------------ the game's input

    private void BlockGameInput()
    {
        m_RestorePending = false;
        if (m_Blocking)
        {
            return;
        }

        InputActions actions = InputManager.Instance != null ? InputManager.Instance.Actions : null;
        if (actions == null)
        {
            return;
        }

        m_SavedDevices = actions.asset.devices;
        actions.asset.devices = new ReadOnlyArray<InputDevice>(Array.Empty<InputDevice>());
        m_Blocking = true;
    }

    private void RestoreGameInput()
    {
        m_RestorePending = false;
        if (!m_Blocking)
        {
            return;
        }

        m_Blocking = false;
        InputActions actions = InputManager.Instance != null ? InputManager.Instance.Actions : null;
        if (actions != null)
        {
            actions.asset.devices = m_SavedDevices;
        }

        m_SavedDevices = null;
    }

    // ------------------------------------------------------------------ the messages

    private static MessagingPacketService MainService()
    {
        RealtimeManager manager = RealtimeManager.Instance;
        return manager != null ? manager.GetComponent<MessagingPacketService>() : null;
    }

    private void Listen(MessagingPacketService service)
    {
        if (ReferenceEquals(service, m_Service))
        {
            return;
        }

        if (m_Service != null)
        {
            m_Service.MessageAdded -= OnMessage;
        }

        m_Service = service;
        if (m_Service != null)
        {
            m_Service.MessageAdded += OnMessage;
        }
    }

    private void OnMessage(MessagingPacketService.Message message)
    {
        if (message.IsCommand)
        {
            return;
        }

        m_NewestAt = Time.unscaledTime;
        m_NextRedraw = 0f;
        ChatBubbles.Say(message);
    }

    /// <summary>
    /// The name a message shows under: the sender's hobbit name as its name tag shows it (A-17), this game's own hobbit's for
    /// its own messages, else the sender's name in the room; text-safe for TextMesh Pro.
    /// </summary>
    public static string SenderLabel(string userID, string roomName)
    {
        try
        {
            if (userID != null && userID == LocalUserID())
            {
                if (Singleton<GamePlayerManager>.TryGetInstance(out GamePlayerManager players) && players != null)
                {
                    string own = PlayerLook.DisplayName(players.PlayerName, sanitise: true);
                    if (!string.IsNullOrEmpty(own))
                    {
                        return own;
                    }
                }
            }
            else
            {
                RemotePlayer remote = RemotePlayer.Find(userID);
                if (remote != null)
                {
                    return remote.TagName;
                }
            }
        }
        catch (Exception)
        {
            // The game's player is being replaced: the room's name will do
        }

        return Escape(string.IsNullOrEmpty(roomName) ? "Someone" : roomName);
    }

    public static string LocalUserID()
    {
        IRealtimeLayer layer = RealtimeManager.Instance != null ? RealtimeManager.Instance.Layer : null;
        return layer?.GetLocalPlayer()?.UserID;
    }

    private static readonly Regex s_EndNoParse = new Regex("</noparse", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Text TextMesh Pro shows as typed, never as markup.</summary>
    public static string Escape(string text)
    {
        return "<noparse>" + s_EndNoParse.Replace(text ?? "", "</​noparse") + "</noparse>";
    }

    // ------------------------------------------------------------------ drawing

    private void Draw(MessagingPacketService service)
    {
        string hidden = null;
        TotsSystemGameStates.RunningState running = Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates system) && system != null
            ? system.Current
            : TotsSystemGameStates.RunningState.Undefined;
        if (!Configs.Multiplayer_Active)
        {
            hidden = "multiplayer is off";
        }
        else if (service == null || RealtimeManager.Instance == null || !RealtimeManager.Instance.HasJoinedRoom)
        {
            hidden = "in no room";
        }
        else if (running != TotsSystemGameStates.RunningState.InWorld)
        {
            hidden = "not in the world";
        }
        else if (CutsceneSync.LocalHoldsPlayer)
        {
            hidden = "this game plays a cutscene or the night";
        }

        if (hidden == null && m_HiddenBecause != null)
        {
            // Back in view (a join's world loaded, a cutscene over): the latest lines show again for a while
            m_NewestAt = Time.unscaledTime;
            m_NextRedraw = 0f;
        }

        m_HiddenBecause = hidden;

        // The field
        bool fieldUp = m_Open && hidden == null;
        if (m_Field.activeSelf != fieldUp)
        {
            m_Field.SetActive(fieldUp);
        }

        if (fieldUp)
        {
            string field = FieldText();
            if (field != m_FieldShown)
            {
                m_FieldShown = field;
                m_FieldText.text = field;
                // From the left while it fits; once longer, its end (the caret) stays in view
                bool overflows = m_FieldText.GetPreferredValues(field).x > m_FieldText.rectTransform.rect.width;
                m_FieldText.alignment = overflows ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
            }
        }

        // The log
        float alpha = m_Open ? 1f : 1f - Mathf.Clamp01((Time.unscaledTime - m_NewestAt - FadeAfterSeconds) / FadeSeconds);
        bool logUp = hidden == null && alpha > 0f;
        if (logUp && Time.unscaledTime >= m_NextRedraw)
        {
            m_NextRedraw = Time.unscaledTime + RedrawSeconds;
            string log = LogText(service, m_Open ? OpenLogLines : LogLines);
            if (log != m_LogShown)
            {
                m_LogShown = log;
                m_LogText.text = log;
                Vector2 size = m_LogText.GetPreferredValues(log, Width - 2f * PadX, 0f);
                m_LogPanel.sizeDelta = new Vector2(Width, Mathf.Ceil(size.y) + 2f * PadY);
            }
        }

        logUp &= m_LogShown.Length > 0;
        if (m_Log.activeSelf != logUp)
        {
            m_Log.SetActive(logUp);
        }

        if (logUp)
        {
            m_LogGroup.alpha = alpha;
            m_LogPanel.anchoredPosition = new Vector2(Left, (fieldUp ? FieldBottom + FieldHeight + Gap : FieldBottom));
        }
    }

    private string FieldText()
    {
        bool caret = ((int)((Time.unscaledTime - m_OpenedAt) * 2f) & 1) == 0;
        string caretText = caret ? "|" : "<color=#00000000>|</color>";
        if (m_OnSteamKeyboard)
        {
            return $"<color={HintColour}><i>Type your message on Steam's keyboard</i></color>";
        }

        if (m_Draft.Length == 0)
        {
            return caretText + $"<color={HintColour}><i>Type a message: Enter sends, Esc cancels</i></color>";
        }

        // The end of a long message stays in view
        return Escape(m_Draft.ToString()) + caretText;
    }

    private static string LogText(MessagingPacketService service, int lines)
    {
        IReadOnlyList<MessagingPacketService.Message> history = service.History;
        List<MessagingPacketService.Message> shown = new List<MessagingPacketService.Message>(lines);
        for (int i = history.Count - 1; i >= 0 && shown.Count < lines; i--)
        {
            if (!history[i].IsCommand)
            {
                shown.Add(history[i]);
            }
        }

        StringBuilder text = new StringBuilder();
        for (int i = shown.Count - 1; i >= 0; i--)
        {
            MessagingPacketService.Message message = shown[i];
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            text.Append("<color=").Append(NameColour).Append('>').Append(SenderLabel(message.SenderUserID, message.SenderName)).Append("</color>  ")
                .Append(Escape(MessagingPacketService.Clean(message.MessageText)));
        }

        return text.ToString();
    }

    private bool EnsureUI()
    {
        if (m_Log != null)
        {
            return true;
        }

        if (TMP_Settings.defaultFontAsset == null)
        {
            return false;
        }

        m_Log = Panel("ChatLog", out m_LogPanel, out m_LogText, wrap: true);
        m_LogGroup = m_Log.AddComponent<CanvasGroup>();
        m_LogGroup.blocksRaycasts = false;
        m_LogGroup.interactable = false;

        m_Field = Panel("ChatField", out m_FieldPanel, out m_FieldText, wrap: false);
        m_FieldPanel.sizeDelta = new Vector2(Width, FieldHeight);
        m_FieldPanel.anchoredPosition = new Vector2(Left, FieldBottom);
        m_FieldPanel.GetComponent<Image>().color = new Color(0.08f, 0.06f, 0.03f, 0.7f);
        m_FieldText.alignment = TextAlignmentOptions.MidlineLeft;
        m_FieldText.overflowMode = TextOverflowModes.Masking;
        m_FieldText.gameObject.AddComponent<RectMask2D>();
        m_Log.SetActive(false);
        m_Field.SetActive(false);
        return true;
    }

    private GameObject Panel(string name, out RectTransform panel, out TextMeshProUGUI text, bool wrap)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(transform, false);
        panel = (RectTransform)go.transform;
        panel.anchorMin = panel.anchorMax = Vector2.zero;
        panel.pivot = Vector2.zero;
        Image back = go.AddComponent<Image>();
        back.color = new Color(0.08f, 0.06f, 0.03f, 0.45f);
        back.raycastTarget = false;

        GameObject label = new GameObject("Text", typeof(RectTransform));
        label.transform.SetParent(go.transform, false);
        RectTransform rect = (RectTransform)label.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(PadX, PadY);
        rect.offsetMax = new Vector2(-PadX, -PadY);

        text = label.AddComponent<TextMeshProUGUI>();
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = FontSize;
        text.color = new Color(1f, 0.97f, 0.86f, 1f);
        text.alignment = TextAlignmentOptions.BottomLeft;
        text.enableWordWrapping = wrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        text.richText = true;
        text.outlineWidth = 0.2f;
        text.outlineColor = new Color32(30, 22, 12, 220);
        text.text = "";
        return go;
    }

    private static KeyControl KeyOf(Keyboard keyboard, Key key)
    {
        try
        {
            return key == Key.None ? null : keyboard[key];
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ status

    /// <summary>The chat window's state, for multiplayer_chat.</summary>
    public static object Report()
    {
        ChatWindow window = s_Instance;
        if (window == null)
        {
            return "no chat window";
        }

        InputActions actions = InputManager.Instance != null ? InputManager.Instance.Actions : null;
        ReadOnlyArray<InputDevice>? devices = actions?.asset.devices;
        return new
        {
            key = Configs.Multiplayer_ChatKey.ToString(),
            open = window.m_Open,
            onSteamKeyboard = window.m_OnSteamKeyboard,
            steamKeyboard = SteamTextInput.Report(),
            draft = window.m_Open ? window.m_Draft.ToString() : null,
            canOpen = WhyNotOpen(MainService()) ?? "yes",
            gameInputBlocked = window.m_Blocking,
            gameInputDevices = devices.HasValue ? devices.Value.Count.ToString() : "all",
            logShown = window.m_Log != null && window.m_Log.activeSelf,
            logAlpha = window.m_LogGroup != null ? Math.Round(window.m_LogGroup.alpha, 2) : 0,
            logHiddenBecause = window.m_HiddenBecause,
            log = StripTags(window.m_LogShown),
            field = window.m_Field != null && window.m_Field.activeSelf ? StripTags(window.m_FieldShown) : null,
            sent = window.m_Sent,
            cancelled = window.m_Cancelled,
            lastClosed = window.m_LastClosed,
        };
    }

    private static readonly Regex s_Tags = new Regex("<(?!/?noparse)[^<>]*>");

    private static string StripTags(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        // Markup inside <noparse> is a message's own text: keep it, drop the rest
        StringBuilder plain = new StringBuilder();
        int at = 0;
        while (at < text.Length)
        {
            int open = text.IndexOf("<noparse>", at, StringComparison.Ordinal);
            string outside = open < 0 ? text.Substring(at) : text.Substring(at, open - at);
            plain.Append(s_Tags.Replace(outside, ""));
            if (open < 0)
            {
                break;
            }

            int close = text.IndexOf("</noparse>", open + 9, StringComparison.Ordinal);
            plain.Append(close < 0 ? text.Substring(open + 9) : text.Substring(open + 9, close - open - 9));
            at = close < 0 ? text.Length : close + 10;
        }

        return plain.ToString().Replace("​", "");
    }
}
