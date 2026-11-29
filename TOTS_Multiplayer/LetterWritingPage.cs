using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using TotS;
using TotS.Input;
using TotS.Items;
using TotS.Mail;
using TotS.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>
/// Writing a letter to another player at the letter desk (backlog A-19, <see cref="PlayerLetters"/>). The desk's screen
/// gets a third button, Write a letter (a copy of its own mail button, after it), offered in a room or in a world that keeps
/// other players' records. It opens this page over the desk: To (each press the next player of the world), the letter
/// (selected and pressed, it takes the keyboard's typing: Enter a new line, Backspace, Ctrl+V, Esc or Tab to stop; on a
/// Steam Deck or in gamepad mode Steam's on-screen keyboard), Add items from your backpack (a page of the backpack's kinds of
/// item, each press one more to send), Send and Cancel. While the letter takes typing the game takes no input from any
/// device (its input actions are limited to no device, as the chat does), and the characters come from
/// <c>Keyboard.onTextInput</c>. The draft is kept until it is sent, also if the page or the desk is closed.
/// </summary>
internal sealed class LetterWritingPage : MonoBehaviour
{
    private const string DeskButtonName = "Multiplayer_WriteLetterButton";
    private const int RowsPerPage = 7;
    private const float RepeatDelay = 0.45f;
    private const float RepeatEvery = 0.04f;
    private const float RestoreAfterSeconds = 1f;

    internal static readonly Color Ink = new Color(0.29f, 0.2f, 0.12f);
    internal static readonly Color ErrorInk = new Color(0.62f, 0.16f, 0.1f);
    internal static readonly Color Paper = new Color(0.98f, 0.95f, 0.86f);
    internal static readonly Color ButtonPaper = new Color(0.93f, 0.85f, 0.62f);
    private static readonly Color Sheet = new Color(1f, 0.99f, 0.95f);

    private static LetterWritingPage s_Open;

    // The draft, kept until it is sent
    private static readonly StringBuilder s_Text = new StringBuilder();
    private static string s_DraftTo;
    private static readonly Dictionary<int, int> s_DraftCounts = new Dictionary<int, int>();

    public static bool IsOpen => s_Open != null;
    public static int Opened { get; private set; }
    public static string LastNote { get; private set; } = "";
    public static string LastSent { get; private set; } = "";

    private LetterDeskUIScreen m_Desk;
    private List<(string userId, string name)> m_Recipients = new List<(string, string)>();
    private int m_To;
    private List<PlayerLetters.Stack> m_Stacks = new List<PlayerLetters.Stack>();
    private int[] m_Counts = Array.Empty<int>();
    private bool m_AttachView;
    private int m_Page;

    private bool m_Writing;
    private bool m_OnSteamKeyboard;
    private Keyboard m_TextKeyboard;
    private float m_BackspaceNext;
    private float m_WritingSince;
    private bool m_Blocking;
    private bool m_RestorePending;
    private float m_RestoreBy;
    private float m_RestoreNotBefore;
    private ReadOnlyArray<InputDevice>? m_SavedDevices;

    // The parts
    private GameObject m_LetterView;
    private GameObject m_AttachRoot;
    private Button m_ToButton;
    private TextMeshProUGUI m_ToLabel;
    private Button m_WriteButton;
    private TextMeshProUGUI m_TextLabel;
    private TextMeshProUGUI m_CountLabel;
    private Button m_AttachButton;
    private TextMeshProUGUI m_Summary;
    private TextMeshProUGUI m_Note;
    private Button m_Send;
    private Button m_Cancel;
    private readonly List<(Button button, TextMeshProUGUI label)> m_Rows = new List<(Button, TextMeshProUGUI)>();
    private Button m_More;
    private Button m_Done;
    private TextMeshProUGUI m_AttachTitle;

    // ------------------------------------------------------------------ the desk's button

    /// <summary>The desk's screen opened (its <c>Init</c>): its Write a letter button, made once, shown when letters are offered.</summary>
    public static void InstallOnDesk(LetterDeskUIScreen desk)
    {
        try
        {
            Button mail = desk?.m_MailButton;
            if (mail == null)
            {
                return;
            }

            Transform existing = mail.transform.parent.Find(DeskButtonName);
            Button write = existing != null ? existing.GetComponent<Button>() : null;
            if (write == null)
            {
                GameObject copy = Instantiate(mail.gameObject, mail.transform.parent, false);
                copy.name = DeskButtonName;
                copy.transform.SetSiblingIndex(mail.transform.GetSiblingIndex() + 1);
                write = copy.GetComponent<Button>();
                for (int i = 0; i < write.onClick.GetPersistentEventCount(); i++)
                {
                    write.onClick.SetPersistentListenerState(i, UnityEventCallState.Off);
                }

                write.onClick.RemoveAllListeners();
                LetterDeskUIScreen screen = desk;
                write.onClick.AddListener(() => Open(screen));
                foreach (LocalizedText text in copy.GetComponentsInChildren<LocalizedText>(true))
                {
                    text.Key = "Write a letter";
                }

                foreach (TMP_Text text in copy.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (text.GetComponent<LocalizedText>() == null)
                    {
                        text.text = "Write a letter";
                    }
                }

                Debug.Log("[PlayerLetters] The letter desk has a Write a letter button.");
            }

            write.gameObject.SetActive(PlayerLetters.Offered);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PlayerLetters] The letter desk's Write a letter button could not be made: " + e);
        }
    }

    /// <summary>After the desk sets its buttons: Write a letter joins what the gamepad selects.</summary>
    public static void AfterButtonStates(LetterDeskUIScreen desk)
    {
        Button write = DeskButton(desk);
        DefaultUISelection selection = desk?.m_DefaultUISelection;
        if (write == null || selection == null || !write.gameObject.activeSelf)
        {
            return;
        }

        List<Selectable> selectables = (selection.m_Selectables ?? Array.Empty<Selectable>()).Where(s => s != null && s != write).ToList();
        selectables.Add(write);
        selection.m_Selectables = selectables.ToArray();
    }

    public static Button DeskButton(LetterDeskUIScreen desk)
    {
        Transform parent = desk?.m_MailButton != null ? desk.m_MailButton.transform.parent : null;
        Transform found = parent != null ? parent.Find(DeskButtonName) : null;
        return found != null ? found.GetComponent<Button>() : null;
    }

    /// <summary>The desk's Back (Esc, B): the page's own back while it is open. True when the page took it.</summary>
    public static bool OnDeskBack()
    {
        if (s_Open == null)
        {
            return false;
        }

        s_Open.Back();
        return true;
    }

    // ------------------------------------------------------------------ opening and closing

    public static LetterWritingPage Open(LetterDeskUIScreen desk)
    {
        if (s_Open != null)
        {
            return s_Open;
        }

        string why = PlayerLetters.WhyNot();
        if (why != null)
        {
            NightToast.Show("Letter", why);
            LastNote = why;
            return null;
        }

        GameObject root = new GameObject("Multiplayer_LetterWritingPage", typeof(RectTransform));
        root.SetActive(false);
        LetterWritingPage page = root.AddComponent<LetterWritingPage>();
        page.m_Desk = desk;
        page.Build();
        root.SetActive(true);
        s_Open = page;
        Opened++;
        page.Refresh();
        page.SelectFirst();
        Debug.Log($"[PlayerLetters] The writing page is open ({page.m_Recipients.Count} player(s) to write to, {page.m_Stacks.Count} kind(s) of item in the backpack).");
        return page;
    }

    public void Close(string why)
    {
        StopWriting(why);
        KeepDraft();
        RestoreGameInput();
        if (s_Open == this)
        {
            s_Open = null;
        }

        Debug.Log($"[PlayerLetters] The writing page is closed ({why}).");
        Destroy(gameObject);
        if (m_Desk != null && m_Desk.isActiveAndEnabled)
        {
            Button write = DeskButton(m_Desk);
            if (write != null && InputManager.Instance != null && InputManager.Instance.ControlMode != ControlMode.MouseAndKeyboard)
            {
                write.Select();
            }
        }
    }

    private void Back()
    {
        if (m_Writing)
        {
            return; // Esc stops the writing itself
        }

        if (m_AttachView)
        {
            ShowAttach(false);
            return;
        }

        Close("back");
    }

    private void OnDestroy()
    {
        StopWriting("the page went");
        RestoreGameInput();
        if (s_Open == this)
        {
            s_Open = null;
        }
    }

    private void KeepDraft()
    {
        s_DraftTo = m_To < m_Recipients.Count ? m_Recipients[m_To].userId : s_DraftTo;
        s_DraftCounts.Clear();
        for (int i = 0; i < m_Counts.Length; i++)
        {
            if (m_Counts[i] > 0)
            {
                s_DraftCounts[i] = m_Counts[i];
            }
        }
    }

    // ------------------------------------------------------------------ every frame

    private void Update()
    {
        if (m_Desk == null || !m_Desk.isActiveAndEnabled)
        {
            Close("the desk closed");
            return;
        }

        if (m_RestorePending && Time.unscaledTime >= m_RestoreNotBefore &&
            (Time.unscaledTime >= m_RestoreBy || ((Keyboard.current == null || !Keyboard.current.anyKey.isPressed) && !GamepadButtonHeld())))
        {
            RestoreGameInput();
        }

        if (m_Writing && !m_OnSteamKeyboard)
        {
            Type();
        }

        if (m_Writing)
        {
            RefreshText();
        }
    }

    private static bool GamepadButtonHeld()
    {
        Gamepad pad = Gamepad.current;
        return pad != null && (pad.buttonEast.isPressed || pad.buttonSouth.isPressed || pad.startButton.isPressed);
    }

    // ------------------------------------------------------------------ writing

    private void StartWriting()
    {
        if (m_Writing || SteamTextInput.JustClosed)
        {
            return;
        }

        m_Writing = true;
        m_WritingSince = Time.unscaledTime;
        BlockGameInput();
        m_TextKeyboard = Keyboard.current;
        if (m_TextKeyboard != null)
        {
            m_TextKeyboard.onTextInput += OnTextInput;
        }

        m_OnSteamKeyboard = SteamTextInput.Wanted &&
                            SteamTextInput.Show("Your letter", s_Text.ToString(), PlayerLetters.MaxLength, password: false, OnSteamKeyboardText, multiLine: true);
        Note("");
        RefreshText();
    }

    private void StopWriting(string why)
    {
        if (!m_Writing)
        {
            return;
        }

        m_Writing = false;
        bool steam = m_OnSteamKeyboard || SteamTextInput.JustClosed;
        m_OnSteamKeyboard = false;
        if (m_TextKeyboard != null)
        {
            m_TextKeyboard.onTextInput -= OnTextInput;
            m_TextKeyboard = null;
        }

        // The key that stopped it is still down: the game gets its input back once it is let go
        m_RestorePending = m_Blocking;
        m_RestoreBy = Time.unscaledTime + RestoreAfterSeconds;
        m_RestoreNotBefore = steam ? Time.unscaledTime + 0.3f : 0f;
        RefreshText();
        Debug.Log($"[PlayerLetters] The letter stops taking typing ({why}, {s_Text.Length} characters).");
    }

    private void OnSteamKeyboardText(string text)
    {
        if (!m_Writing || !m_OnSteamKeyboard)
        {
            return;
        }

        m_OnSteamKeyboard = false;
        if (text != null)
        {
            s_Text.Clear();
            s_Text.Append(PlayerLetters.Clean(text));
        }

        StopWriting(text == null ? "cancelled on Steam's keyboard" : "written on Steam's keyboard");
    }

    private void OnTextInput(char c)
    {
        if (!m_Writing || char.IsControl(c) || s_Text.Length >= PlayerLetters.MaxLength)
        {
            return;
        }

        s_Text.Append(c);
    }

    private void Type()
    {
        Keyboard keyboard = Keyboard.current;
        Gamepad pad = Gamepad.current;
        if (pad != null && pad.buttonEast.wasPressedThisFrame)
        {
            StopWriting("B");
            return;
        }

        if (keyboard == null)
        {
            return;
        }

        if (keyboard.escapeKey.wasPressedThisFrame || keyboard.tabKey.wasPressedThisFrame)
        {
            StopWriting(keyboard.escapeKey.wasPressedThisFrame ? "Esc" : "Tab");
            return;
        }

        if ((keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame) && Time.unscaledTime > m_WritingSince + 0.1f)
        {
            if (keyboard.ctrlKey.isPressed)
            {
                StopWriting("Ctrl+Enter");
                return;
            }

            if (s_Text.Length < PlayerLetters.MaxLength)
            {
                s_Text.Append('\n');
            }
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

    private static void Backspace(bool word)
    {
        if (s_Text.Length == 0)
        {
            return;
        }

        if (word)
        {
            int end = s_Text.Length;
            while (end > 0 && char.IsWhiteSpace(s_Text[end - 1]))
            {
                end--;
            }

            while (end > 0 && !char.IsWhiteSpace(s_Text[end - 1]))
            {
                end--;
            }

            s_Text.Length = end;
            return;
        }

        int remove = s_Text.Length >= 2 && char.IsLowSurrogate(s_Text[s_Text.Length - 1]) && char.IsHighSurrogate(s_Text[s_Text.Length - 2]) ? 2 : 1;
        s_Text.Length -= remove;
    }

    private static void Paste()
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

        foreach (char c in (clip ?? "").Replace("\r\n", "\n").Replace('\r', '\n'))
        {
            if (s_Text.Length >= PlayerLetters.MaxLength)
            {
                break;
            }

            s_Text.Append(c == '\n' ? '\n' : char.IsControl(c) ? ' ' : c);
        }
    }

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

    // ------------------------------------------------------------------ the buttons

    private void NextRecipient()
    {
        if (m_Recipients.Count > 0)
        {
            m_To = (m_To + 1) % m_Recipients.Count;
        }

        Refresh();
    }

    private void ShowAttach(bool show)
    {
        m_AttachView = show;
        m_Page = 0;
        Note("");
        Refresh();
        SelectFirst();
    }

    private void Row(int index)
    {
        if (index < 0 || index >= m_Stacks.Count)
        {
            return;
        }

        int next = m_Counts[index] + 1;
        if (next > m_Stacks[index].Count)
        {
            next = 0;
        }

        if (m_Counts[index] == 0 && next > 0 && m_Counts.Count(c => c > 0) >= PlayerLetters.MaxKinds)
        {
            Note($"A letter carries at most {PlayerLetters.MaxKinds} kinds of item.");
            return;
        }

        m_Counts[index] = next;
        Note("");
        Refresh();
    }

    private void MoreRows()
    {
        int pages = Math.Max(1, (m_Stacks.Count + RowsPerPage - 1) / RowsPerPage);
        m_Page = (m_Page + 1) % pages;
        Refresh();
        SelectFirst();
    }

    private void Send()
    {
        if (m_Writing)
        {
            StopWriting("Send");
        }

        if (m_Recipients.Count == 0)
        {
            Note("No one else plays in this world yet.");
            return;
        }

        (string userId, string name) to = m_Recipients[m_To];
        List<(Variation, int)> attach = new List<(Variation, int)>();
        for (int i = 0; i < m_Stacks.Count; i++)
        {
            if (m_Counts[i] > 0)
            {
                attach.Add((m_Stacks[i].Variation, m_Counts[i]));
            }
        }

        string why = PlayerLetters.Send(to.userId, s_Text.ToString(), attach, "the letter desk");
        if (why != null)
        {
            Note(why);
            return;
        }

        LastSent = $"to {to.name}: {s_Text.Length} characters, {attach.Sum(a => a.Item2)} item(s)";
        s_Text.Clear();
        s_DraftCounts.Clear();
        m_Counts = new int[m_Stacks.Count];
        NightToast.Show("Letter", $"Your letter to {to.name} is on its way. It arrives in their letterbox tomorrow morning.");
        Close("sent");
    }

    // ------------------------------------------------------------------ what it shows

    private void Refresh()
    {
        bool letter = !m_AttachView;
        m_LetterView.SetActive(letter);
        m_AttachRoot.SetActive(!letter);
        m_Send.gameObject.SetActive(letter);
        m_Cancel.gameObject.SetActive(letter);

        string name = m_Recipients.Count > 0 ? m_Recipients[m_To].name + (PlayerLetters.IsHere(m_Recipients[m_To].userId) ? ", here now" : ", away") : "nobody";
        m_ToLabel.text = m_Recipients.Count > 1 ? $"To: {name}   (press for another player)" : $"To: {name}";
        RefreshText();
        m_Summary.text = Summary();

        if (!letter)
        {
            int pages = Math.Max(1, (m_Stacks.Count + RowsPerPage - 1) / RowsPerPage);
            m_AttachTitle.text = m_Stacks.Count == 0
                ? "Your backpack has nothing to send."
                : $"Press an item for one more to send (again past all of them for none). At most {PlayerLetters.MaxKinds} kinds.";
            for (int r = 0; r < m_Rows.Count; r++)
            {
                int index = m_Page * RowsPerPage + r;
                (Button button, TextMeshProUGUI label) row = m_Rows[r];
                bool shown = index < m_Stacks.Count;
                row.button.gameObject.SetActive(shown);
                if (shown)
                {
                    PlayerLetters.Stack stack = m_Stacks[index];
                    string quality = stack.Variation.HasQuality && stack.Variation.Quality > 0 ? $" (quality {stack.Variation.Quality})" : "";
                    row.label.text = $"{stack.Name}{quality}: you have {stack.Count}" + (m_Counts[index] > 0 ? $", sending {m_Counts[index]}" : "");
                }
            }

            m_More.gameObject.SetActive(pages > 1);
            m_More.GetComponentInChildren<TextMeshProUGUI>().text = $"More ({m_Page + 1} of {pages})";
        }

        Navigation();
    }

    private void RefreshText()
    {
        bool caret = m_Writing && !m_OnSteamKeyboard && Mathf.Repeat(Time.unscaledTime, 1f) < 0.55f;
        if (s_Text.Length == 0 && !m_Writing)
        {
            m_TextLabel.fontStyle = FontStyles.Italic;
            m_TextLabel.color = new Color(Ink.r, Ink.g, Ink.b, 0.5f);
            m_TextLabel.text = SteamTextInput.Wanted
                ? "Press here to write your letter."
                : "Press here and write your letter. Enter starts a new line; Esc or Tab stops writing.";
        }
        else
        {
            m_TextLabel.fontStyle = FontStyles.Normal;
            m_TextLabel.color = Ink;
            m_TextLabel.text = s_Text + (caret ? "|" : m_Writing && !m_OnSteamKeyboard ? " " : "");
        }

        m_CountLabel.text = $"{s_Text.Length} / {PlayerLetters.MaxLength}" + (m_Writing ? m_OnSteamKeyboard ? "   writing on Steam's keyboard" : "   writing" : "");
    }

    private string Summary()
    {
        List<string> parts = new List<string>();
        for (int i = 0; i < m_Stacks.Count; i++)
        {
            if (m_Counts[i] > 0)
            {
                parts.Add($"{m_Counts[i]} {m_Stacks[i].Name}");
            }
        }

        return parts.Count == 0 ? "No items." : "Sending: " + string.Join(", ", parts);
    }

    private void Note(string text)
    {
        LastNote = text ?? "";
        if (m_Note != null)
        {
            m_Note.text = text ?? "";
        }
    }

    private void SelectFirst()
    {
        if (InputManager.Instance == null || InputManager.Instance.ControlMode == ControlMode.MouseAndKeyboard || EventSystem.current == null)
        {
            return;
        }

        Button first = m_AttachView ? m_Rows.Select(r => r.button).FirstOrDefault(b => b.gameObject.activeSelf) ?? m_Done : m_WriteButton;
        EventSystem.current.SetSelectedGameObject(first.gameObject);
    }

    private void Navigation()
    {
        if (!m_AttachView)
        {
            Link(m_ToButton, up: m_Send, down: m_WriteButton);
            Link(m_WriteButton, up: m_ToButton, down: m_AttachButton);
            Link(m_AttachButton, up: m_WriteButton, down: m_Send);
            Link(m_Send, up: m_AttachButton, down: m_ToButton, right: m_Cancel);
            Link(m_Cancel, up: m_AttachButton, down: m_ToButton, left: m_Send);
            return;
        }

        List<Button> rows = m_Rows.Select(r => r.button).Where(b => b.gameObject.activeSelf).ToList();
        Button bottom = m_More.gameObject.activeSelf ? m_More : m_Done;
        for (int i = 0; i < rows.Count; i++)
        {
            Link(rows[i], up: i > 0 ? rows[i - 1] : m_Done, down: i < rows.Count - 1 ? rows[i + 1] : bottom);
        }

        Button last = rows.Count > 0 ? rows[rows.Count - 1] : null;
        Link(m_More, up: last ?? m_Done, down: rows.FirstOrDefault() ?? m_Done, right: m_Done);
        Link(m_Done, up: last ?? m_Done, down: rows.FirstOrDefault() ?? m_Done, left: m_More.gameObject.activeSelf ? m_More : null);
    }

    internal static void Link(Selectable selectable, Selectable up = null, Selectable down = null, Selectable left = null, Selectable right = null)
    {
        UnityEngine.UI.Navigation navigation = new UnityEngine.UI.Navigation
        {
            mode = UnityEngine.UI.Navigation.Mode.Explicit,
            selectOnUp = up,
            selectOnDown = down,
            selectOnLeft = left,
            selectOnRight = right,
        };
        selectable.navigation = navigation;
    }

    // ------------------------------------------------------------------ building it

    private void Build()
    {
        m_Recipients = PlayerLetters.Recipients();
        m_To = Math.Max(0, m_Recipients.FindIndex(r => string.Equals(r.userId, s_DraftTo, StringComparison.OrdinalIgnoreCase)));
        m_Stacks = PlayerLetters.BackpackStacks();
        m_Counts = new int[m_Stacks.Count];
        foreach (KeyValuePair<int, int> pair in s_DraftCounts)
        {
            if (pair.Key < m_Counts.Length)
            {
                m_Counts[pair.Key] = Math.Min(pair.Value, m_Stacks[pair.Key].Count);
            }
        }

        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30000; // over the desk, under the session's notices (32000)
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        gameObject.AddComponent<GraphicRaycaster>();

        Image dim = NewImage("Dim", transform, new Color(0f, 0f, 0f, 0.45f));
        Stretch(dim.rectTransform);

        Image panel = NewImage("Panel", transform, Paper);
        panel.rectTransform.sizeDelta = new Vector2(1240f, 860f);
        Outline edge = panel.gameObject.AddComponent<Outline>();
        edge.effectColor = new Color(Ink.r, Ink.g, Ink.b, 0.8f);
        edge.effectDistance = new Vector2(3f, -3f);
        Transform p = panel.transform;

        Text(p, "Title", "A letter", 44f, new Vector2(0f, 380f), new Vector2(1100f, 60f), FontStyles.Bold);

        m_LetterView = Group(p, "Letter");
        m_ToButton = NewButton(m_LetterView.transform, "To", new Vector2(0f, 300f), new Vector2(1120f, 64f), NextRecipient);
        m_ToLabel = m_ToButton.GetComponentInChildren<TextMeshProUGUI>();
        m_ToLabel.richText = false; // a name as typed

        Image sheet = NewImage("Sheet", m_LetterView.transform, Sheet);
        sheet.rectTransform.anchoredPosition = new Vector2(0f, 40f);
        sheet.rectTransform.sizeDelta = new Vector2(1120f, 420f);
        Outline sheetEdge = sheet.gameObject.AddComponent<Outline>();
        sheetEdge.effectColor = new Color(Ink.r, Ink.g, Ink.b, 0.5f);
        sheetEdge.effectDistance = new Vector2(2f, -2f);
        m_WriteButton = sheet.gameObject.AddComponent<Button>();
        m_WriteButton.targetGraphic = sheet;
        ColorBlock sheetColors = m_WriteButton.colors;
        sheetColors.highlightedColor = new Color(1f, 1f, 0.9f);
        sheetColors.selectedColor = new Color(1f, 0.97f, 0.82f);
        m_WriteButton.colors = sheetColors;
        m_WriteButton.onClick.AddListener(StartWriting);
        m_TextLabel = Text(sheet.transform, "Text", "", 28f, Vector2.zero, Vector2.zero, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        Stretch(m_TextLabel.rectTransform);
        m_TextLabel.rectTransform.offsetMin = new Vector2(24f, 18f);
        m_TextLabel.rectTransform.offsetMax = new Vector2(-24f, -18f);
        m_TextLabel.richText = false; // shown as typed
        m_TextLabel.overflowMode = TextOverflowModes.Truncate;

        m_CountLabel = Text(m_LetterView.transform, "Count", "", 22f, new Vector2(260f, -195f), new Vector2(600f, 32f), FontStyles.Italic, TextAlignmentOptions.Right);
        m_AttachButton = NewButton(m_LetterView.transform, "Add items from your backpack", new Vector2(-300f, -245f), new Vector2(520f, 60f), () => ShowAttach(true));
        m_Summary = Text(m_LetterView.transform, "Summary", "", 24f, new Vector2(290f, -245f), new Vector2(600f, 60f), FontStyles.Normal, TextAlignmentOptions.Left);

        m_AttachRoot = Group(p, "Attach");
        m_AttachTitle = Text(m_AttachRoot.transform, "Help", "", 26f, new Vector2(0f, 310f), new Vector2(1100f, 60f), FontStyles.Italic);
        for (int r = 0; r < RowsPerPage; r++)
        {
            int row = r;
            Button button = NewButton(m_AttachRoot.transform, "Item " + r, new Vector2(0f, 240f - r * 66f), new Vector2(960f, 58f), () => Row(m_Page * RowsPerPage + row));
            TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.fontStyle = FontStyles.Normal;
            label.fontSize = 26f;
            m_Rows.Add((button, label));
        }

        m_More = NewButton(m_AttachRoot.transform, "More", new Vector2(-220f, -250f), new Vector2(360f, 60f), MoreRows);
        m_Done = NewButton(m_AttachRoot.transform, "Done", new Vector2(220f, -250f), new Vector2(360f, 60f), () => ShowAttach(false));

        m_Note = Text(p, "Note", "", 26f, new Vector2(0f, -310f), new Vector2(1100f, 40f), FontStyles.Bold);
        m_Note.color = ErrorInk;
        m_Send = NewButton(p, "Send", new Vector2(-220f, -375f), new Vector2(360f, 66f), Send);
        m_Cancel = NewButton(p, "Cancel", new Vector2(220f, -375f), new Vector2(360f, 66f), () => Close("cancel"));
    }

    internal static GameObject Group(Transform parent, string name)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)go.transform;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        return go;
    }

    internal static Image NewImage(string name, Transform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.color = color;
        return image;
    }

    internal static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    internal static TextMeshProUGUI Text(Transform parent, string name, string text, float size, Vector2 position, Vector2 box, FontStyles style,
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

    internal static Button NewButton(Transform parent, string label, Vector2 position, Vector2 size, UnityAction onClick)
    {
        Image image = NewImage(label.Replace(" ", "") + "Button", parent, ButtonPaper);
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

    // ------------------------------------------------------------------ for the control tools

    /// <summary>The open page, for the control tools.</summary>
    public static LetterWritingPage Current => s_Open;

    public string Recipient => m_To < m_Recipients.Count ? m_Recipients[m_To].name : null;

    public bool Writing => m_Writing;

    public bool AttachView => m_AttachView;

    public static string Draft => s_Text.ToString();

    public void PressTo() => NextRecipient();

    public void PressWrite() => StartWriting();

    public void PressAttach(bool show) => ShowAttach(show);

    public void PressRow(int index) => Row(index);

    public void PressMore() => MoreRows();

    public void PressSend() => Send();

    public static object Report() => new
    {
        open = IsOpen,
        opened = Opened,
        recipient = s_Open?.Recipient,
        recipients = s_Open?.m_Recipients.Select(r => r.name).ToList(),
        writing = s_Open?.m_Writing,
        steamKeyboard = s_Open?.m_OnSteamKeyboard,
        attachView = s_Open?.m_AttachView,
        blockingGameInput = s_Open?.m_Blocking,
        draft = Draft,
        draftLength = s_Text.Length,
        items = s_Open?.m_Stacks.Select((s, i) => new { item = s.Name, have = s.Count, sending = s_Open.m_Counts[i] }).ToList(),
        summary = s_Open?.Summary(),
        note = LastNote,
        lastSent = LastSent,
    };
}
