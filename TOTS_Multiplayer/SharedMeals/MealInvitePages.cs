using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using TotS;
using TotS.Input;
using TotS.Mail;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>
/// The letter desk's meal planner, choosing players to invite (A-20, <see cref="MealInvites"/>): on the planner's confirmation
/// page (the game's letter with the venue and the villagers) a button of this mod's, "Invite players too" or "Players invited:
/// …", opens this page over it: a row per player of the world (here now or away), each press inviting or not, and Done. By
/// default every player here now is invited. The game's own Send queues the meal with them (<see cref="MealInvites.Planning"/>).
/// </summary>
internal sealed class MealGuestsPage : MonoBehaviour
{
    private const string ButtonName = "Multiplayer_InvitePlayersButton";
    private const int Rows = 8;

    private static MealGuestsPage s_Open;

    private LetterDeskConfirmSharedMealUI m_Confirm;
    private List<(string userId, string name)> m_Candidates = new List<(string, string)>();
    private readonly List<(Button button, TextMeshProUGUI label)> m_Rows = new List<(Button, TextMeshProUGUI)>();
    private Button m_Done;

    public static bool IsOpen => s_Open != null;
    public static int Opened { get; private set; }

    // ------------------------------------------------------------------ the button on the confirmation page

    /// <summary>Postfix of the confirmation page's <c>InitConfirmationUI</c>: its Invite players button, made once, shown when offered.</summary>
    public static void InstallOnConfirm(LetterDeskConfirmSharedMealUI confirm)
    {
        try
        {
            Button send = confirm?.m_ConfirmButton;
            if (send == null)
            {
                return;
            }

            Transform parent = send.transform.parent;
            Transform existing = parent.Find(ButtonName);
            Button invite = existing != null ? existing.GetComponent<Button>() : null;
            if (invite == null)
            {
                RectTransform sendRect = (RectTransform)send.transform;
                LetterDeskConfirmSharedMealUI page = confirm;
                const float width = 560f;
                invite = LetterWritingPage.NewButton(parent, "Invite players too", Vector2.zero, new Vector2(width, 56f), () => Open(page));
                invite.gameObject.name = ButtonName;
                RectTransform rect = (RectTransform)invite.transform;
                rect.anchorMin = sendRect.anchorMin;
                rect.anchorMax = sendRect.anchorMax;
                rect.pivot = new Vector2(0.5f, 0.5f);
                // Beside Send Invites, to its right (above it are the guests' portraits)
                Vector2 sendCentre = sendRect.anchoredPosition + new Vector2(sendRect.rect.width * (0.5f - sendRect.pivot.x), sendRect.rect.height * (0.5f - sendRect.pivot.y));
                rect.anchoredPosition = sendCentre + new Vector2(sendRect.rect.width * 0.5f + 40f + width * 0.5f, 0f);
                TextMeshProUGUI label = invite.GetComponentInChildren<TextMeshProUGUI>();
                label.fontSize = 24f;
                label.enableAutoSizing = true; // many names: smaller, on one line
                label.fontSizeMin = 18f;
                label.fontSizeMax = 24f;
                label.enableWordWrapping = false;
                label.overflowMode = TextOverflowModes.Ellipsis;
                label.margin = new Vector4(16f, 0f, 16f, 0f);
                label.richText = false; // names as typed
                LayoutElement layout = invite.gameObject.AddComponent<LayoutElement>();
                layout.ignoreLayout = true;
                Debug.Log("[MealInvites] The meal planner's confirmation page has an Invite players button.");
            }

            invite.gameObject.SetActive(MealInvites.Offered);
            Relabel(invite);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MealInvites] The confirmation page's Invite players button could not be made: " + e);
        }
    }

    public static Button ButtonOf(LetterDeskConfirmSharedMealUI confirm)
    {
        Transform parent = confirm?.m_ConfirmButton != null ? confirm.m_ConfirmButton.transform.parent : null;
        Transform found = parent != null ? parent.Find(ButtonName) : null;
        return found != null ? found.GetComponent<Button>() : null;
    }

    private static void Relabel(Button invite)
    {
        TextMeshProUGUI label = invite != null ? invite.GetComponentInChildren<TextMeshProUGUI>() : null;
        if (label != null)
        {
            label.text = MealInvites.Label();
        }
    }

    /// <summary>The planner's Back (Esc, B) or Cancel: the page's own while it is open. True when the page took it.</summary>
    public static bool OnBack()
    {
        if (s_Open == null)
        {
            return false;
        }

        s_Open.Close("back");
        return true;
    }

    // ------------------------------------------------------------------ the page

    public static MealGuestsPage Open(LetterDeskConfirmSharedMealUI confirm)
    {
        if (s_Open != null)
        {
            return s_Open;
        }

        GameObject root = new GameObject("Multiplayer_MealGuestsPage", typeof(RectTransform));
        root.SetActive(false);
        MealGuestsPage page = root.AddComponent<MealGuestsPage>();
        page.m_Confirm = confirm;
        page.Build();
        root.SetActive(true);
        s_Open = page;
        Opened++;
        page.Refresh();
        if (InputManager.Instance != null && InputManager.Instance.ControlMode != ControlMode.MouseAndKeyboard && EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject((page.m_Rows.Select(r => r.button).FirstOrDefault(b => b.gameObject.activeSelf) ?? page.m_Done).gameObject);
        }

        MealInvites.Note($"The players page is open ({page.m_Candidates.Count} player(s) to invite).");
        return page;
    }

    public void Close(string why)
    {
        if (s_Open == this)
        {
            s_Open = null;
        }

        Destroy(gameObject);
        Button invite = ButtonOf(m_Confirm);
        Relabel(invite);
        if (invite != null && invite.isActiveAndEnabled && InputManager.Instance != null && InputManager.Instance.ControlMode != ControlMode.MouseAndKeyboard)
        {
            invite.Select();
        }

        MealInvites.Note($"The players page is closed ({why}): {MealInvites.Label()}.");
    }

    private void OnDestroy()
    {
        if (s_Open == this)
        {
            s_Open = null;
        }
    }

    private void Update()
    {
        if (m_Confirm == null || !m_Confirm.isActiveAndEnabled)
        {
            Close("the planner closed");
        }
    }

    private void Row(int index)
    {
        if (index < 0 || index >= m_Candidates.Count)
        {
            return;
        }

        MealInvites.Toggle(m_Candidates[index].userId);
        Refresh();
    }

    private void Refresh()
    {
        for (int i = 0; i < m_Rows.Count; i++)
        {
            bool shown = i < m_Candidates.Count;
            m_Rows[i].button.gameObject.SetActive(shown);
            if (shown)
            {
                (string userId, string name) = m_Candidates[i];
                bool chosen = MealInvites.IsChosen(userId);
                m_Rows[i].label.text = $"{(chosen ? "[ invited ]" : "[  ]")}   {name}, {(PlayerLetters.IsHere(userId) ? "here now" : "away")}";
            }
        }

        List<Button> rows = m_Rows.Select(r => r.button).Where(b => b.gameObject.activeSelf).ToList();
        for (int i = 0; i < rows.Count; i++)
        {
            LetterWritingPage.Link(rows[i], up: i > 0 ? rows[i - 1] : m_Done, down: i < rows.Count - 1 ? rows[i + 1] : m_Done);
        }

        LetterWritingPage.Link(m_Done, up: rows.LastOrDefault() ?? m_Done, down: rows.FirstOrDefault() ?? m_Done);
    }

    private void Build()
    {
        m_Candidates = MealInvites.Candidates();
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30000;
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        gameObject.AddComponent<GraphicRaycaster>();

        Image dim = LetterWritingPage.NewImage("Dim", transform, new Color(0f, 0f, 0f, 0.45f));
        LetterWritingPage.Stretch(dim.rectTransform);
        Image panel = LetterWritingPage.NewImage("Panel", transform, LetterWritingPage.Paper);
        panel.rectTransform.sizeDelta = new Vector2(1100f, 860f);
        Outline edge = panel.gameObject.AddComponent<Outline>();
        edge.effectColor = new Color(LetterWritingPage.Ink.r, LetterWritingPage.Ink.g, LetterWritingPage.Ink.b, 0.8f);
        edge.effectDistance = new Vector2(3f, -3f);
        Transform p = panel.transform;

        LetterWritingPage.Text(p, "Title", "Invite players", 44f, new Vector2(0f, 380f), new Vector2(1000f, 60f), FontStyles.Bold);
        LetterWritingPage.Text(p, "Help", "Each player you invite gets a letter on the morning of the meal, and a place is kept for them at the table.",
            26f, new Vector2(0f, 305f), new Vector2(980f, 80f), FontStyles.Italic);
        for (int r = 0; r < Rows; r++)
        {
            int row = r;
            Button button = LetterWritingPage.NewButton(p, "Player " + r, new Vector2(0f, 220f - r * 66f), new Vector2(900f, 58f), () => Row(row));
            TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.fontStyle = FontStyles.Normal;
            label.fontSize = 26f;
            label.richText = false;
            label.alignment = TextAlignmentOptions.Left;
            label.margin = new Vector4(30f, 0f, 30f, 0f);
            m_Rows.Add((button, label));
        }

        m_Done = LetterWritingPage.NewButton(p, "Done", new Vector2(0f, -370f), new Vector2(360f, 66f), () => Close("done"));
    }

    // ------------------------------------------------------------------ for the control tools

    public static void PressRow(int index) => s_Open?.Row(index);

    public static object Report() => new
    {
        open = IsOpen,
        opened = Opened,
        rows = s_Open?.m_Candidates.Select(c => new { c.name, chosen = MealInvites.IsChosen(c.userId), here = PlayerLetters.IsHere(c.userId) }).ToList(),
    };
}

/// <summary>
/// The answer to a meal's invitation (A-20, <see cref="MealInvites"/>): while the letter screen shows an invitation to the meal
/// planned now, a panel of this mod's at the bottom of the screen asks "Will you come?", with I'll come and I can't come. The
/// answer goes to the planner (a toast on their game) and is kept with the invitation; it can be changed by reading the letter
/// again. Closed with the letter screen.
/// </summary>
internal sealed class MealAnswerPage : MonoBehaviour
{
    private static MealAnswerPage s_Open;

    private InspectingMailUI m_Screen;
    private string m_Meal;
    private TextMeshProUGUI m_Question;
    private Button m_Coming;
    private Button m_NotComing;

    public static bool IsOpen => s_Open != null;
    public static int Opened { get; private set; }

    /// <summary>Postfix of the letter screen's <c>InitMailDisplay</c>: an invitation to the meal planned now opens the panel.</summary>
    public static void OnLetterShown(InspectingMailUI screen, IMail mail)
    {
        string meal = mail != null ? MealInvites.MealOf(mail.MailParams) : null;
        bool current = meal != null && meal == SharedMealSync.UuidOf(SharedMealSync.Manager) && MealInvites.IsInvited(PlayerLetters.LocalUserId());
        if (!current)
        {
            CloseOpen(meal != null ? "an invitation to a meal that is not planned now" : "another letter");
            return;
        }

        if (s_Open != null && s_Open.m_Screen == screen && s_Open.m_Meal == meal)
        {
            s_Open.Refresh();
            return;
        }

        CloseOpen("another invitation");
        GameObject root = new GameObject("Multiplayer_MealAnswerPage", typeof(RectTransform));
        root.SetActive(false);
        MealAnswerPage page = root.AddComponent<MealAnswerPage>();
        page.m_Screen = screen;
        page.m_Meal = meal;
        page.Build();
        root.SetActive(true);
        s_Open = page;
        Opened++;
        page.Refresh();
        if (InputManager.Instance != null && InputManager.Instance.ControlMode != ControlMode.MouseAndKeyboard && EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(page.m_Coming.gameObject);
        }

        MealInvites.Note("The answer panel is open over the invitation.");
    }

    public static void CloseOpen(string why)
    {
        if (s_Open != null)
        {
            s_Open.Close(why);
        }
    }

    private void Close(string why)
    {
        if (s_Open == this)
        {
            s_Open = null;
        }

        Destroy(gameObject);
        MealInvites.Note($"The answer panel is closed ({why}).");
    }

    private void OnDestroy()
    {
        if (s_Open == this)
        {
            s_Open = null;
        }
    }

    private void Update()
    {
        if (m_Screen == null || !m_Screen.isActiveAndEnabled)
        {
            Close("the letter closed");
        }
    }

    private void Answer(MealInvites.Reply reply)
    {
        string why = MealInvites.Answer(reply, "the invitation's panel");
        if (why != null)
        {
            m_Question.text = why;
            return;
        }

        Refresh();
    }

    private void Refresh()
    {
        MealAction.Invitee invitation = MealInvites.InvitationOf(PlayerLetters.LocalUserId());
        string venue = SharedMealSync.VenueName(SharedMealSync.Manager?.QueuedSharedMealLocationConfig?.LocationNameKey);
        string planner = PlayerLetters.NameOf(MealInvites.Planner);
        string question = $"Will you come to {planner}'s shared meal at {venue}?";
        m_Question.text = invitation == null || invitation.Answer == MealInvites.Reply.None
            ? question
            : invitation.Answer == MealInvites.Reply.Coming
                ? $"You said you will come. {planner} knows."
                : $"You said you cannot come. {planner} knows.";
    }

    private void Build()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30000;
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        gameObject.AddComponent<GraphicRaycaster>();

        Image panel = LetterWritingPage.NewImage("Panel", transform, LetterWritingPage.Paper);
        RectTransform rect = panel.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(190f, 24f); // right of the mailbox's button hints, under the letter
        rect.sizeDelta = new Vector2(900f, 150f);
        Outline edge = panel.gameObject.AddComponent<Outline>();
        edge.effectColor = new Color(LetterWritingPage.Ink.r, LetterWritingPage.Ink.g, LetterWritingPage.Ink.b, 0.8f);
        edge.effectDistance = new Vector2(3f, -3f);
        Transform p = panel.transform;
        m_Question = LetterWritingPage.Text(p, "Question", "", 28f, new Vector2(0f, 40f), new Vector2(860f, 50f), FontStyles.Bold);
        m_Question.richText = false;
        m_Coming = LetterWritingPage.NewButton(p, "I'll come", new Vector2(-200f, -30f), new Vector2(340f, 58f), () => Answer(MealInvites.Reply.Coming));
        m_NotComing = LetterWritingPage.NewButton(p, "I can't come", new Vector2(200f, -30f), new Vector2(340f, 58f), () => Answer(MealInvites.Reply.NotComing));
        LetterWritingPage.Link(m_Coming, right: m_NotComing);
        LetterWritingPage.Link(m_NotComing, left: m_Coming);
    }

    // ------------------------------------------------------------------ for the control tools

    public static void Press(bool coming) => s_Open?.Answer(coming ? MealInvites.Reply.Coming : MealInvites.Reply.NotComing);

    public static object Report() => new
    {
        open = IsOpen,
        opened = Opened,
        meal = s_Open?.m_Meal,
        question = s_Open != null ? s_Open.m_Question.text : null,
    };
}
