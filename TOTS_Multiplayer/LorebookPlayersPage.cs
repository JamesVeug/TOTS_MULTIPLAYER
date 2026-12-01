using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RealtimeService;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.Audio;
using TotS.Input;
using TotS.Lorebook;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using RealtimePlayer = RealtimeService.Player;

namespace Multiplayer;

/// <summary>
/// The Lorebook's <b>Players</b> tab (BACKLOG 5.3, with the host's Remove, 5.5): while this game is in a room, the pause menu's
/// Lorebook gets a tab after Game Options with a page of its own, made from the game's own parts so it reads as part of the
/// book. The left page lists the room's players as the options page lists its options (a copy of its header and of its option
/// button for each player: the hobbit's name as its name tag shows it, A-17, and short marks); the right page has two of the
/// options page's photo-frame cards: the room (its name, the code the others join with, 5.1; how many are in it; for the host
/// whether it has a password and is listed) and the player picked on the left (hobbit and room names, ping, marks). For the
/// host, two of the game's small buttons under the card, <b>Remove</b> and <b>Remove and block</b>, ask first in a copy of the
/// game's own warning prompt (Exit to Menu's): Remove, Remove and block, or Cancel (<see cref="HostPacketService.Remove"/>).
/// <para>The Lorebook is made from its prefab every time the pause menu opens (<c>GameUI.OpenState</c>), so the tab is added as
/// it is initialised (<see cref="LorebookPlayersPage_Patches"/>, a prefix on <c>LorebookUIScreen.Init</c>): a copy of the Game
/// Options tab, made inactive and given this page's category (<see cref="Category"/>, a value the game does not use) before its
/// <c>Awake</c> registers it with the tab bar, so it comes last. The game switches pages by category in
/// <c>LorebookUIScreen.UpdateTab</c>; a prefix shows this page for this tab. The tab's art is the Game Options tab's, tinted,
/// with a people icon over its gear (the game's tab icons are part of their sprites). The page handles the Lorebook's Back as
/// the game's pages do (the prompt first, else the pause menu closes). A room left while the Lorebook is open leaves the tab
/// in place until it closes, saying the game is in no room.</para>
/// </summary>
public sealed class LorebookPlayersPage : MonoBehaviour, ILorebookCategory
{
    /// <summary>The tab's category: not one of the game's (they are 0 to 5).</summary>
    public const LorebookTab.Category Category = (LorebookTab.Category)101;

    public const string TabLabel = "Players";

    // Rows that fit on the left page before the list is drawn smaller
    private const float ListHeight = 590f;
    private const float RowPitch = 92f;

    // The tab's tint and its icon's (the Game Options tab is a pale grey-blue, which takes a tint well)
    private static readonly Color TabTint = new Color(0.98f, 0.78f, 0.72f);
    private static readonly Color IconColour = new Color(0.69f, 0.42f, 0.36f); // a rose brown, the tab's colour deepened
    private static readonly Color MarkColour = new Color(0.533f, 0.553f, 0.302f); // the Lorebook's green-grey (#888D4D)

    /// <summary>The page of the Lorebook open now, or null (no Lorebook, or no tab: in no room as it opened).</summary>
    public static LorebookPlayersPage Current { get; private set; }

    /// <summary>Times the tab was added, and the page shown, for the status.</summary>
    public static int TabsAdded { get; private set; }
    public static int Shown { get; private set; }
    public static string LastProblem { get; private set; } = "";

    public LorebookTab Tab { get; private set; }

    private LorebookUIScreen m_Screen;
    private Transform m_RowList;
    private GameObject m_RowTemplate;
    private readonly List<RowView> m_RowViews = new List<RowView>();
    private TMP_Text m_RoomHeading;
    private TMP_Text m_RoomTitle;
    private TMP_Text m_RoomBody;
    private TMP_Text m_PlayerHeading;
    private TMP_Text m_PlayerTitle;
    private TMP_Text m_PlayerBody;
    private Button m_Remove;
    private Button m_RemoveBlock;
    private Button m_Invite;
    private GameObject m_Prompt;
    private TMP_Text m_PromptHeading;
    private TMP_Text m_PromptText;
    private Button m_PromptRemove;
    private Button m_PromptBlock;
    private Button m_PromptCancel;
    private List<Row> m_Rows = new List<Row>();
    private int m_SelectedActor = -1;
    private Row m_Asking;
    private string m_Status = "";
    private float m_NextRefresh;
    private string m_LastSignature;
    private UIInput.LorebookWrapper m_Actions;

    private sealed class RowView
    {
        public GameObject Go;
        public Button Button;
        public TMP_Text Label;
        public int ActorID;
    }

    /// <summary>One player's row.</summary>
    public sealed class Row
    {
        public int ActorID;
        public string UserID;
        public string RoomName;      // the player's name in the room (Photon / Player Name)
        public string Label;         // the hobbit's name as text for TextMesh Pro (escaped)
        public string PlainName;     // the hobbit's name, or the room name, for the questions and the log
        public List<string> Marks = new List<string>();
        public long PingMs = -1;
        public bool IsHost;
        public bool IsLocal;
        public bool IsActive;
        public bool CanRemove;
        public bool Removing;
    }

    public IReadOnlyList<Row> Rows => m_Rows;
    public int SelectedActor => m_SelectedActor;
    public Row Asking => m_Asking;
    public bool IsShown => gameObject.activeInHierarchy;
    public bool PromptOpen => m_Prompt != null && m_Prompt.activeSelf;
    public string RoomText => m_RoomBody != null ? m_RoomTitle.text + " | " + m_RoomBody.text : null;
    public string PlayerText => m_PlayerBody != null ? m_PlayerTitle.text + " | " + m_PlayerBody.text : null;
    public string PromptHeadingText => PromptOpen ? m_PromptHeading.text : null;
    public string Status => m_Status;
    public bool RemoveShown => m_Remove != null && m_Remove.gameObject.activeSelf;

    // ------------------------------------------------------------------ the tab

    /// <summary>Whether the tab belongs in the Lorebook: multiplayer on, in a world, in a room.</summary>
    public static bool ShouldShow(out string why)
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

    /// <summary>As the Lorebook is initialised: adds the tab and its page when this game is in a room.</summary>
    internal static void Install(LorebookUIScreen screen)
    {
        if (screen == null || !ShouldShow(out _))
        {
            return;
        }

        LorebookTabNavbar navbar = screen.m_NavBar;
        LorebookTab template = navbar != null && navbar.m_AllTabs != null
            ? navbar.m_AllTabs.FirstOrDefault(t => t != null && t.TabCategory == LorebookTab.Category.Options)
            : null;
        LorebookOptions options = screen.m_OptionsPage;
        if (template == null || options == null)
        {
            Problem("the Lorebook has no Game Options tab or page to copy");
            return;
        }

        LorebookPlayersPage page = Build(screen, options);
        if (page == null)
        {
            return;
        }

        page.Tab = MakeTab(template);
        Current = page;
        TabsAdded++;
        Debug.Log("[LorebookPlayersPage] Added the Players tab to the Lorebook");
    }

    private static LorebookTab MakeTab(LorebookTab template)
    {
        Transform tabs = template.transform.parent;
        GameObject holder = new GameObject("PlayersTabHolder", typeof(RectTransform));
        holder.SetActive(false);
        holder.transform.SetParent(tabs, false);
        GameObject copy = Instantiate(template.gameObject, holder.transform, false);
        copy.name = "LorebookTab_Players";
        LorebookTab tab = copy.GetComponent<LorebookTab>();
        tab.m_TabCategory = Category;
        tab.m_SectionUnlockKey = "";
        Disarm(copy);
        Relabel(copy, TabLabel);

        // The Game Options tab's art, tinted, with a people icon over its gear
        foreach (string backing in new[] { "Anim/Content/BackingNormal", "Anim/Content/BackingSelected" })
        {
            Image image = copy.transform.Find(backing)?.GetComponent<Image>();
            if (image == null)
            {
                continue;
            }

            image.color = TabTint;

            // The game's round medallion (the one behind the option rows' icons) over the gear, the people icon on it
            Image medallion = NewImage("PlayersMedallion", image.transform, SpriteNamed("BackingToastRound"), Color.white);
            Place(medallion.rectTransform, new Vector2(0f, -49f), new Vector2(60f, 60f));
            Image icon = NewImage("PlayersIcon", medallion.transform, SpriteNamed("CategoryIcons_Fellowship") ?? SpriteNamed("CategoryIcons_Character"), IconColour);
            Place(icon.rectTransform, Vector2.zero, new Vector2(40f, 40f));
            icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        }

        // The template is copied while its intro holds it at its start (lowered, smaller): the copy's intro would end there. Each
        // tween is put where the template's ends, which the copy's Awake takes as its resting place.
        TotS.UI.IntroTween[] mine = copy.GetComponentsInChildren<TotS.UI.IntroTween>(true);
        TotS.UI.IntroTween[] theirs = template.GetComponentsInChildren<TotS.UI.IntroTween>(true);
        for (int i = 0; i < mine.Length && i < theirs.Length; i++)
        {
            if (theirs[i].m_IsInitialised)
            {
                mine[i].transform.localPosition = theirs[i].m_InitialPosition;
                mine[i].transform.localScale = theirs[i].m_InitialScale;
                mine[i].transform.localEulerAngles = theirs[i].m_InitialRotation;
            }
            else if (mine[i].name == "Anim")
            {
                mine[i].transform.localPosition = Vector3.zero;
                mine[i].transform.localScale = Vector3.one;
            }
        }

        // Out of the inactive holder: its Awake registers it with the tab bar now, after the game's tabs
        copy.transform.SetParent(tabs, false);
        Destroy(holder);

        // The Lorebook plays its tabs' intro as it opens, which this copy misses: played here, and completed after a moment
        copy.AddComponent<IntroPlayer>();
        return tab;
    }

    /// <summary>
    /// Plays the intros (fade, move, scale) of a copy of the game's UI each time it is shown, as the game's own screens do for
    /// theirs, then makes sure they ended shown: the copies miss the calls that play the originals'.
    /// </summary>
    private sealed class IntroPlayer : MonoBehaviour
    {
        private float m_CompleteAt = float.MaxValue;

        private void OnEnable()
        {
            foreach (TotS.UI.IntroTween tween in GetComponentsInChildren<TotS.UI.IntroTween>(true))
            {
                if (tween.gameObject.activeInHierarchy)
                {
                    tween.PlayIntroTween();
                }
            }

            m_CompleteAt = Time.unscaledTime + 1.2f;
        }

        private void Update()
        {
            if (Time.unscaledTime < m_CompleteAt)
            {
                return;
            }

            m_CompleteAt = float.MaxValue;
            foreach (TotS.UI.IntroTween tween in GetComponentsInChildren<TotS.UI.IntroTween>(true))
            {
                if (tween.gameObject.activeInHierarchy)
                {
                    tween.ForceComplete();
                }
            }
        }
    }

    // ------------------------------------------------------------------ the page

    private static LorebookPlayersPage Build(LorebookUIScreen screen, LorebookOptions options)
    {
        Transform manu = options.transform.Find("PauseMenuContent/Manu");
        Transform card = options.transform.Find("PauseMenuContent/Help/LatestEntry");
        Button settings = options.m_SectionButtons != null && options.m_SectionButtons.Length > (int)OptionType.Settings
            ? options.m_SectionButtons[(int)OptionType.Settings]
            : null;
        Transform prompt = screen.transform.Find("LorebookQuitUI/WarningPrompt_ExitToMenu");
        Transform smallButton = prompt != null ? prompt.Find("Content/ButtonContainer/ButtonConfirm") : null;
        if (manu == null || card == null || settings == null || prompt == null || smallButton == null)
        {
            Problem($"the Lorebook's parts are not where expected (menu {manu != null}, card {card != null}, option button {settings != null}, prompt {prompt != null}, button {smallButton != null})");
            return null;
        }

        RectTransform optionsRect = (RectTransform)options.transform;
        GameObject root = new GameObject("LorebookPlayers", typeof(RectTransform));
        root.SetActive(false);
        root.transform.SetParent(options.transform.parent, false);
        RectTransform rect = (RectTransform)root.transform;
        rect.anchorMin = optionsRect.anchorMin;
        rect.anchorMax = optionsRect.anchorMax;
        rect.pivot = optionsRect.pivot;
        rect.anchoredPosition = optionsRect.anchoredPosition;
        rect.sizeDelta = optionsRect.sizeDelta;
        LorebookPlayersPage page = root.AddComponent<LorebookPlayersPage>();
        root.AddComponent<IntroPlayer>();
        page.m_Screen = screen;

        string step = "the list";
        try
        {
            page.BuildLeft(manu, settings.gameObject);
            step = "the cards";
            page.BuildRight(card.gameObject, smallButton.gameObject);
            step = "the prompt";
            page.BuildPrompt(prompt.gameObject);
        }
        catch (Exception e)
        {
            Problem($"could not build the Players page ({step}): {e.GetType().FullName}: {e.Message} at {e.StackTrace?.Replace("\n", " | ")}");
            Destroy(root);
            return null;
        }

        return page;
    }

    // The left page: the options page's header and list, one option button per player
    private void BuildLeft(Transform manu, GameObject optionButton)
    {
        GameObject left = Instantiate(manu.gameObject, transform, false);
        left.name = "PlayersList";
        Disarm(left);
        TMP_Text header = left.transform.Find("LorebookHeader/HeaderText")?.GetComponent<TMP_Text>();
        if (header != null)
        {
            Relabel(header.gameObject, TabLabel, children: false);
        }

        m_RowList = left.transform.Find("Contents");
        if (m_RowList == null)
        {
            throw new InvalidOperationException("the options page's list has no Contents");
        }

        for (int i = m_RowList.childCount - 1; i >= 0; i--)
        {
            DestroyImmediate(m_RowList.GetChild(i).gameObject);
        }

        // Scaled from the top when the list is longer than the page
        RectTransform list = (RectTransform)m_RowList;
        Vector2 offsetMin = list.offsetMin;
        Vector2 offsetMax = list.offsetMax;
        list.pivot = new Vector2(0.5f, 1f);
        list.offsetMin = offsetMin;
        list.offsetMax = offsetMax;

        m_RowTemplate = Instantiate(optionButton, transform, false);
        m_RowTemplate.name = "PlayerRowTemplate";
        m_RowTemplate.SetActive(false);
        foreach (LorebookOptionsButton script in m_RowTemplate.GetComponentsInChildren<LorebookOptionsButton>(true))
        {
            DestroyImmediate(script);
        }

        Disarm(m_RowTemplate);
        Relabel(m_RowTemplate, "");
        Image icon = m_RowTemplate.transform.Find("Content/Mask/Icon")?.GetComponent<Image>();
        Sprite character = SpriteNamed("CategoryIcons_Character");
        if (icon != null && character != null)
        {
            icon.sprite = character;
        }

        foreach (TMP_Text text in m_RowTemplate.GetComponentsInChildren<TMP_Text>(true))
        {
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
        }
    }

    // The right page: the room's card and the picked player's (copies of the options page's latest-entry card), and the host's two buttons
    private void BuildRight(GameObject card, GameObject smallButton)
    {
        GameObject right = new GameObject("PlayersRight", typeof(RectTransform));
        right.transform.SetParent(transform, false);
        RectTransform rect = (RectTransform)right.transform;
        rect.anchorMin = new Vector2(0.55f, 0f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;

        (m_RoomHeading, m_RoomTitle, m_RoomBody) = Card(card, right.transform, "RoomCard", new Vector2(0f, 205f), new Vector2(484f, 190f));
        (m_PlayerHeading, m_PlayerTitle, m_PlayerBody) = Card(card, right.transform, "PlayerCard", new Vector2(0f, -40f), new Vector2(484f, 260f));
        m_RoomHeading.text = "Room";
        m_RoomTitle.font = m_RoomBody.font; // a code to type: the plain font, not the heading's
        m_RoomTitle.fontStyle = FontStyles.Normal;
        m_PlayerHeading.text = "Player";

        m_Remove = SmallButton(smallButton, right.transform, "RemoveButton", "Remove", new Vector2(-125f, -235f), () => PressRemove(m_SelectedActor));
        m_RemoveBlock = SmallButton(smallButton, right.transform, "RemoveBlockButton", "Remove and block", new Vector2(125f, -235f), () => PressRemove(m_SelectedActor));

        // F-57: Steam's own invite dialog (on Steam only)
        m_Invite = SmallButton(smallButton, right.transform, "InviteButton", "Invite Steam friends", new Vector2(0f, -320f), () => PressInvite());
        ((RectTransform)m_Invite.transform).sizeDelta = new Vector2(320f, 80f);
        m_Invite.gameObject.SetActive(false);
    }

    /// <summary>F-57: Invite Steam friends: Steam's overlay invite dialog for the room. Says what happened.</summary>
    public string PressInvite()
    {
        IFriendInvites friends = FriendInvites.Layer;
        if (friends == null || !friends.CanInviteFriends)
        {
            return "no Steam room to invite friends to";
        }

        if (friends.OpenInviteDialog())
        {
            m_Status = "";
            return "opened";
        }

        m_Status = "Steam's overlay is off for this game, so its invite window cannot open. Your friends can join you from Steam's friends list.";
        Refresh(force: true);
        return "the overlay is off";
    }

    public bool InviteShown => m_Invite != null && m_Invite.gameObject.activeSelf;

    // A card: its small heading, a title in the Lorebook's heading font, and lines in its body font (the heading's, plain)
    private static (TMP_Text heading, TMP_Text title, TMP_Text body) Card(GameObject template, Transform parent, string name, Vector2 position, Vector2 size)
    {
        GameObject card = Instantiate(template, parent, false);
        card.name = name;
        foreach (LorebookOptionsButton script in card.GetComponentsInChildren<LorebookOptionsButton>(true))
        {
            DestroyImmediate(script);
        }

        Disarm(card);
        Relabel(card, null);
        foreach (Selectable selectable in card.GetComponentsInChildren<Selectable>(true))
        {
            selectable.enabled = false; // a card to read, not a button
        }

        foreach (EventTrigger trigger in card.GetComponentsInChildren<EventTrigger>(true))
        {
            trigger.enabled = false;
        }

        RectTransform rect = (RectTransform)card.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        TMP_Text heading = card.transform.Find("LatestEntryHeading")?.GetComponent<TMP_Text>();
        TMP_Text title = card.transform.Find("TutorialHeadingText")?.GetComponent<TMP_Text>();
        if (heading == null || title == null)
        {
            throw new InvalidOperationException("the latest-entry card's texts are not where expected");
        }

        RectTransform titleRect = title.rectTransform;
        titleRect.sizeDelta = new Vector2(titleRect.sizeDelta.x, 40f);
        title.enableWordWrapping = false;
        title.overflowMode = TextOverflowModes.Ellipsis;
        title.enableAutoSizing = true;
        title.fontSizeMin = 18f;
        title.fontSizeMax = 28f;
        title.richText = true;

        GameObject bodyGo = Instantiate(heading.gameObject, card.transform, false);
        bodyGo.name = "Details";
        TMP_Text body = bodyGo.GetComponent<TMP_Text>();
        RectTransform bodyRect = body.rectTransform;
        bodyRect.anchorMin = titleRect.anchorMin;
        bodyRect.anchorMax = titleRect.anchorMax;
        bodyRect.pivot = new Vector2(0f, 1f);
        bodyRect.anchoredPosition = new Vector2(titleRect.anchoredPosition.x, titleRect.anchoredPosition.y - 46f);
        bodyRect.sizeDelta = new Vector2(titleRect.sizeDelta.x, size.y - 76f - 46f - 24f);
        body.fontStyle = FontStyles.Normal;
        body.color = title.color;
        body.alignment = TextAlignmentOptions.TopLeft;
        body.enableWordWrapping = true;
        body.enableAutoSizing = true;
        body.fontSizeMin = 15f;
        body.fontSizeMax = 22f;
        body.richText = true;
        body.text = "";
        return (heading, title, body);
    }

    private static Button SmallButton(GameObject template, Transform parent, string name, string label, Vector2 position, UnityAction onClick)
    {
        GameObject go = Instantiate(template, parent, false);
        go.name = name;
        Disarm(go);
        Relabel(go, label);
        RectTransform rect = (RectTransform)go.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(240f, 80f);
        Button button = go.GetComponent<Button>();
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(onClick);
        return button;
    }

    // The game's own warning prompt (Exit to Menu's), with this question and a third button
    private void BuildPrompt(GameObject template)
    {
        GameObject prompt = Instantiate(template, transform, false); // under this inactive page while it is set up
        prompt.name = "PlayersRemovePrompt";
        Disarm(prompt);
        foreach (MonoBehaviour behaviour in prompt.GetComponentsInChildren<MonoBehaviour>(true))
        {
            // The last save's time would overwrite the text
            if (behaviour != null && behaviour.GetType().Name == "LocalizeLastSaveDurationText")
            {
                behaviour.enabled = false;
            }
        }

        Transform content = prompt.transform.Find("Content");
        m_PromptHeading = content.Find("HeadingText").GetComponent<TMP_Text>();
        m_PromptText = content.Find("PromptText").GetComponent<TMP_Text>();
        Relabel(m_PromptHeading.gameObject, "", children: false);
        Relabel(m_PromptText.gameObject, "", children: false);
        Transform buttons = content.Find("ButtonContainer");
        m_PromptRemove = buttons.Find("ButtonConfirm").GetComponent<Button>();
        m_PromptCancel = buttons.Find("ButtonCancel").GetComponent<Button>();
        GameObject block = Instantiate(m_PromptRemove.gameObject, buttons, false);
        block.name = "ButtonRemoveBlock";
        block.transform.SetSiblingIndex(m_PromptRemove.transform.GetSiblingIndex() + 1);
        m_PromptBlock = block.GetComponent<Button>();

        foreach ((Button button, string label, UnityAction action) in new (Button, string, UnityAction)[]
                 {
                     (m_PromptRemove, "Remove", () => Answer(remove: true, block: false)),
                     (m_PromptBlock, "Remove and block", () => Answer(remove: true, block: true)),
                     (m_PromptCancel, "Cancel", () => Answer(remove: false, block: false)),
                 })
        {
            Relabel(button.gameObject, label);
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(action);
        }

        Selectable[] order = { m_PromptRemove, m_PromptBlock, m_PromptCancel };
        for (int i = 0; i < order.Length; i++)
        {
            order[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnLeft = i > 0 ? order[i - 1] : null,
                selectOnRight = i < order.Length - 1 ? order[i + 1] : null,
            };
        }

        prompt.AddComponent<IntroPlayer>();
        prompt.SetActive(false);
        prompt.transform.SetParent(m_Screen.transform, false); // over the whole screen, as the game's prompts are
        m_Prompt = prompt;
    }

    // ------------------------------------------------------------------ the Lorebook's calls

    public void SelectCategory()
    {
        gameObject.SetActive(true);
        Shown++;
        m_Screen.EnableDisableTabControls(enabled: true);
        m_Screen.SetBackCloseTip(canClose: true);
        m_Screen.NewPageChangedEvent(rootPage: true);
        Refresh(force: true);
        SelectRow(m_SelectedActor);
        Debug.Log("[LorebookPlayersPage] Shown");
    }

    public void DeselectCategory()
    {
        ClosePrompt();
        gameObject.SetActive(false);
    }

    public void PauseCategory(bool paused)
    {
    }

    private void Awake() => Current = this;

    private void OnDestroy()
    {
        if (Current == this)
        {
            Current = null;
        }

        if (m_Prompt != null)
        {
            Destroy(m_Prompt);
        }
    }

    private void OnEnable()
    {
        m_Actions = InputManager.Instance != null ? InputManager.Instance.UI.LorebookScreen : null;
        if (m_Actions != null)
        {
            m_Actions.Back += OnBack;
        }
    }

    private void OnDisable()
    {
        if (m_Actions != null)
        {
            m_Actions.Back -= OnBack;
        }
    }

    /// <summary>The Lorebook's Back on this page: the prompt's Cancel, else the pause menu closes (the game's pages' top level).</summary>
    public void OnBack()
    {
        if (PromptOpen)
        {
            Answer(remove: false, block: false);
            return;
        }

        if (Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates game) && game != null)
        {
            game.PauseGameState.Enabled = false;
        }
    }

    private void Update()
    {
        if (Time.unscaledTime >= m_NextRefresh)
        {
            Refresh(force: false);
        }

        // The player picked on the left follows the selection (the keyboard, the gamepad, the mouse)
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        RowView view = selected != null ? m_RowViews.FirstOrDefault(v => v.Go == selected) : null;
        if (view != null && view.ActorID != m_SelectedActor)
        {
            m_SelectedActor = view.ActorID;
            ShowSelected();
        }
    }

    // ------------------------------------------------------------------ actions

    /// <summary>The host's Remove (either button): asks in the game's warning prompt.</summary>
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
        m_PromptHeading.text = $"Remove {row.Label} from the room?";
        m_PromptText.text = "Their game carries on offline in a copy of this world. Remove and block also keeps them out until you host again.";
        m_Prompt.transform.SetAsLastSibling();
        m_Prompt.SetActive(true);
        m_Screen.EnableDisableTabControls(enabled: false);
        EventSystem.current?.SetSelectedGameObject(m_PromptCancel.gameObject);
        Debug.Log($"[LorebookPlayersPage] Asking whether to remove {row.PlainName} (actor {row.ActorID})");
        return null;
    }

    /// <summary>The prompt's answer: remove (with block or not), or cancel.</summary>
    public string Answer(bool remove, bool block)
    {
        Row row = m_Asking;
        ClosePrompt();
        if (row == null)
        {
            return "nothing was asked";
        }

        string refused = null;
        if (remove)
        {
            HostPacketService service = RealtimeManager.Instance != null ? RealtimeManager.Instance.GetComponent<HostPacketService>() : null;
            refused = service == null ? "no host service" : service.Remove(row.ActorID, block);
            m_Status = refused != null ? $"{row.Label} could not be removed: {refused}."
                : block ? $"{row.Label} was removed and cannot join this room again." : $"{row.Label} was removed and can join again.";
        }
        else
        {
            Debug.Log($"[LorebookPlayersPage] Not removing {row.PlainName}");
        }

        Refresh(force: true);
        SelectRow(row.ActorID);
        return refused;
    }

    private void ClosePrompt()
    {
        m_Asking = null;
        if (m_Prompt != null && m_Prompt.activeSelf)
        {
            m_Prompt.SetActive(false);
            if (m_Screen != null && gameObject.activeInHierarchy)
            {
                m_Screen.EnableDisableTabControls(enabled: true);
            }
        }
    }

    // ------------------------------------------------------------------ the rows

    /// <summary>Every player in the room (the host first, then this player, then by name).</summary>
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
        foreach (RealtimePlayer player in RealtimeService.PlayerManager.Instance.Players.Where(p => p != null && !ServerHost.IsServerUser(p.UserID))) // 6.9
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

            row.Label = ChatWindow.SenderLabel(player.UserID, player.Name);
            row.PlainName = StripNoParse(row.Label);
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
        List<Row> rows = CurrentRows();
        RealtimeService.Room room = manager != null && manager.HasJoinedRoom ? manager.CurrentRoom : null;
        bool host = layer != null && layer.LocalPlayerIsHost && room != null;

        string roomTitle;
        string roomText;
        if (room == null)
        {
            roomTitle = "No room";
            roomText = "This game has left the room: you are playing offline.";
        }
        else
        {
            Row hostRow = rows.FirstOrDefault(r => r.IsHost);
            roomTitle = ChatWindow.Escape(room.Name);
            roomText = $"{rows.Count} of {room.MaxPlayers} players. " +
                       (host
                           ? (Plugin.ActiveTransport == Configs.TransportType.Direct ? "The others join with this address" : "The others join with this room name") +
                             (RoomPassword.IsSet ? " and your password" : "") + "." +
                             (Configs.Photon_PublicRoom ? " It is listed in the open rooms." : "")
                           : "Hosted by " + (hostRow != null ? hostRow.Label : "?") + ". Only the host can remove players.");
        }

        // The last removal's outcome, under the room (the removed player's own card goes with them)
        if (!string.IsNullOrEmpty(m_Status))
        {
            roomText += "\n<i>" + m_Status + "</i>";
        }

        string signature = roomTitle + "|" + roomText + "|" + m_SelectedActor + "|" + m_Status + "|" + (FriendInvites.Layer?.CanInviteFriends == true) + "|" + string.Join("|", rows.Select(r => $"{r.ActorID}:{r.Label}:{string.Join(",", r.Marks)}:{r.PingMs}:{r.CanRemove}"));
        if (!force && signature == m_LastSignature)
        {
            return;
        }

        m_LastSignature = signature;
        bool sameActors = rows.Select(r => r.ActorID).SequenceEqual(m_RowViews.Select(v => v.ActorID));
        m_Rows = rows;
        m_RoomTitle.text = roomTitle;
        m_RoomBody.text = roomText;
        if (!sameActors)
        {
            RebuildRows();
        }

        for (int i = 0; i < m_RowViews.Count && i < rows.Count; i++)
        {
            m_RowViews[i].Label.text = rows[i].Label;
        }

        if (rows.All(r => r.ActorID != m_SelectedActor))
        {
            Row first = rows.FirstOrDefault(r => !r.IsLocal) ?? rows.FirstOrDefault();
            m_SelectedActor = first != null ? first.ActorID : -1;
        }

        ShowSelected();
    }

    private void RebuildRows()
    {
        bool hadSelection = EventSystem.current != null && m_RowViews.Any(v => v.Go == EventSystem.current.currentSelectedGameObject);
        foreach (RowView view in m_RowViews)
        {
            Destroy(view.Go);
        }

        m_RowViews.Clear();
        foreach (Row row in m_Rows)
        {
            GameObject go = Instantiate(m_RowTemplate, m_RowList, false);
            go.name = "PlayerRow_" + row.ActorID;
            go.SetActive(true);
            int actor = row.ActorID;
            Button button = go.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() => SelectRow(actor));
            TMP_Text label = go.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.gameObject.name.StartsWith("Text"));
            m_RowViews.Add(new RowView { Go = go, Button = button, Label = label, ActorID = actor });
        }

        // Rows made while the page shows (a player joined) miss its intro: shown as they end
        if (gameObject.activeInHierarchy)
        {
            foreach (RowView view in m_RowViews)
            {
                foreach (TotS.UI.IntroTween tween in view.Go.GetComponentsInChildren<TotS.UI.IntroTween>(true))
                {
                    tween.ForceComplete();
                }
            }
        }

        float scale = Mathf.Min(1f, ListHeight / Mathf.Max(1f, m_Rows.Count * RowPitch));
        m_RowList.localScale = new Vector3(scale, scale, 1f);
        WireNavigation();
        if (hadSelection && gameObject.activeInHierarchy)
        {
            SelectRow(m_SelectedActor);
        }
    }

    /// <summary>Picks a player's row, as the keyboard, gamepad or mouse does.</summary>
    public void SelectRowFor(int actorID) => SelectRow(actorID);

    private void SelectRow(int actorID)
    {
        RowView view = m_RowViews.FirstOrDefault(v => v.ActorID == actorID) ?? m_RowViews.FirstOrDefault();
        if (view == null)
        {
            return;
        }

        m_SelectedActor = view.ActorID;
        ShowSelected();
        if (EventSystem.current != null && gameObject.activeInHierarchy && !PromptOpen)
        {
            EventSystem.current.SetSelectedGameObject(view.Go);
        }
    }

    private void ShowSelected()
    {
        if (m_Invite != null)
        {
            m_Invite.gameObject.SetActive(FriendInvites.Layer?.CanInviteFriends == true);
        }

        Row row = m_Rows.FirstOrDefault(r => r.ActorID == m_SelectedActor);
        if (row == null)
        {
            m_PlayerHeading.text = "Player";
            m_PlayerTitle.text = "";
            m_PlayerBody.text = "";
            m_Remove.gameObject.SetActive(false);
            m_RemoveBlock.gameObject.SetActive(false);
            return;
        }

        m_PlayerHeading.text = row.IsLocal ? "You" : row.IsHost ? "The host" : "Player";
        m_PlayerTitle.text = row.Label;
        List<string> lines = new List<string>
        {
            "Name in the room: " + ChatWindow.Escape(row.RoomName),
            "Ping: " + (row.PingMs >= 0 ? $"{row.PingMs} ms" : "not known"),
        };
        if (row.Marks.Count > 0)
        {
            string marks = string.Join(" · ", row.Marks);
            lines.Add($"<color=#{ColorUtility.ToHtmlStringRGB(MarkColour)}>{char.ToUpperInvariant(marks[0]) + marks.Substring(1)}</color>");
        }

        m_PlayerBody.text = string.Join("\n", lines);
        bool hostCanRemove = RealtimeManager.Instance != null && RealtimeManager.Instance.Layer != null && RealtimeManager.Instance.Layer.LocalPlayerIsHost && !row.IsLocal;
        m_Remove.gameObject.SetActive(hostCanRemove);
        m_RemoveBlock.gameObject.SetActive(hostCanRemove);
        m_Remove.interactable = m_RemoveBlock.interactable = row.CanRemove;
        WireNavigation();
    }

    // Explicit navigation: up and down through the players, right to the Remove buttons
    private void WireNavigation()
    {
        RowView current = m_RowViews.FirstOrDefault(v => v.ActorID == m_SelectedActor);
        bool removable = m_Remove != null && m_Remove.gameObject.activeSelf && m_Remove.interactable;
        Button invite = m_Invite != null && m_Invite.gameObject.activeSelf ? m_Invite : null;
        for (int i = 0; i < m_RowViews.Count; i++)
        {
            m_RowViews[i].Button.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = m_RowViews[(i + m_RowViews.Count - 1) % m_RowViews.Count].Button,
                selectOnDown = m_RowViews[(i + 1) % m_RowViews.Count].Button,
                selectOnRight = removable ? m_Remove : invite,
            };
        }

        if (m_Remove != null)
        {
            m_Remove.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = current?.Button, selectOnRight = m_RemoveBlock, selectOnDown = invite };
            m_RemoveBlock.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = m_Remove, selectOnDown = invite };
        }

        if (invite != null)
        {
            invite.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = current?.Button, selectOnUp = removable ? m_Remove : null };
        }
    }

    // ------------------------------------------------------------------ helpers

    // A copy of the game's UI calls the original's scripts from its events (the options page, the quit prompt): every call to
    // an object outside the copy is switched off, except the Lorebook screen's sounds
    private static void Disarm(GameObject root)
    {
        HashSet<Transform> inside = new HashSet<Transform>(root.GetComponentsInChildren<Transform>(true));
        void Check(UnityEventBase unityEvent)
        {
            if (unityEvent == null)
            {
                return;
            }

            for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
            {
                UnityEngine.Object target = unityEvent.GetPersistentTarget(i);
                string method = unityEvent.GetPersistentMethodName(i) ?? "";
                // A target destroyed since (the copy's own scripts taken off) is Unity's null: nothing to call
                Transform targetTransform = target == null ? null : target is Component component ? component.transform : target is GameObject go ? go.transform : null;
                bool isInside = targetTransform != null && inside.Contains(targetTransform);
                bool isSound = target is LorebookUIScreen && (method.Contains("Sfx") || method.StartsWith("MouseOver"));
                if (!isInside && !isSound)
                {
                    unityEvent.SetPersistentListenerState(i, UnityEventCallState.Off);
                }
            }
        }

        foreach (Button button in root.GetComponentsInChildren<Button>(true))
        {
            Check(button.onClick);
        }

        foreach (EventTrigger trigger in root.GetComponentsInChildren<EventTrigger>(true))
        {
            if (trigger.triggers == null)
            {
                continue;
            }

            foreach (EventTrigger.Entry entry in trigger.triggers)
            {
                Check(entry.callback);
            }
        }

        foreach (LorebookTab tab in root.GetComponentsInChildren<LorebookTab>(true))
        {
            Check(tab.OnSelect);
            Check(tab.OnDeselect);
        }
    }

    // The game's localised texts would put their own words back: switched off, and the text set (null keeps it)
    private static void Relabel(GameObject root, string text, bool children = true)
    {
        IEnumerable<LocalizedText> localized = children ? root.GetComponentsInChildren<LocalizedText>(true) : root.GetComponents<LocalizedText>();
        foreach (LocalizedText l in localized)
        {
            l.enabled = false;
        }

        if (text == null)
        {
            return;
        }

        IEnumerable<TMP_Text> texts = children ? root.GetComponentsInChildren<TMP_Text>(true) : root.GetComponents<TMP_Text>();
        foreach (TMP_Text t in texts)
        {
            t.text = text;
        }
    }

    private static readonly Dictionary<string, Sprite> s_Sprites = new Dictionary<string, Sprite>();

    private static Sprite SpriteNamed(string name)
    {
        if (s_Sprites.TryGetValue(name, out Sprite cached) && cached != null)
        {
            return cached;
        }

        Sprite sprite = Resources.FindObjectsOfTypeAll<Sprite>().FirstOrDefault(s => s != null && s.name == name);
        if (sprite != null)
        {
            s_Sprites[name] = sprite;
        }

        return sprite;
    }

    private static Image NewImage(string name, Transform parent, Sprite sprite, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        image.preserveAspect = true;
        return image;
    }

    // Anchored to the top centre of its parent
    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static void Problem(string problem)
    {
        LastProblem = problem;
        Debug.LogWarning("[LorebookPlayersPage] " + problem);
    }
}

/// <summary>The Lorebook gets the Players tab as it is initialised, and shows its page for it (5.3).</summary>
[HarmonyPatch]
public static class LorebookPlayersPage_Patches
{
    [HarmonyPatch(typeof(LorebookUIScreen), nameof(LorebookUIScreen.Init))]
    [HarmonyPrefix]
    private static void Init_Prefix(LorebookUIScreen __instance)
    {
        try
        {
            LorebookPlayersPage.Install(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[LorebookPlayersPage] Could not add the Players tab: " + e);
        }
    }

    [HarmonyPatch(typeof(LorebookUIScreen), nameof(LorebookUIScreen.UpdateTab))]
    [HarmonyPrefix]
    private static bool UpdateTab_Prefix(LorebookUIScreen __instance)
    {
        LorebookTab tab = __instance.m_CurrentTab;
        if (tab == null || tab.TabCategory != LorebookPlayersPage.Category)
        {
            return true;
        }

        LorebookPlayersPage page = __instance.GetComponentInChildren<LorebookPlayersPage>(true);
        if (page == null)
        {
            return true;
        }

        try
        {
            __instance.m_CurrentPage?.DeselectCategory();
            EventSystem.current?.SetSelectedGameObject(null);
            __instance.m_CurrentPage = page;
            page.SelectCategory();
            SFXController.Instance.PlayGlobalUISound(Singleton<AudioManager>.Instance.AudioLibrary.LorebookAudioCollection.TabOptions);
        }
        catch (Exception e)
        {
            Debug.LogError("[LorebookPlayersPage] Could not show the Players page: " + e);
        }

        return false;
    }
}
