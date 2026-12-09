using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using TotS;
using TotS.Mail;
using TotS.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using RealtimeService;
using IRoomPlayer = RealtimeService.Scripts.IPlayer;

namespace Multiplayer;

/// <summary>
/// A third tab on the letterbox screen, People (A-18b, <c>docs/systems/22-homes.md</c>), after New Post and Letter Archive:
/// the homes of this world with who is in each, and for a player who joined with no home, Make a new home and Bring my home
/// from a save (A-18f: a list of this player's saves, four at a time, <see cref="BroughtHome"/>), and for a player with a
/// home who may change it (A-18d, <see cref="HomeAccess"/>: a page with the choice, Only you, Everyone or Chosen players,
/// and the players of the world to tick, three at a time). Choosing a home shows it on this game (<see cref="HomeLayer.Show"/>).
/// Shown in a room, or offline in a world that keeps other players' records. Built
/// from the screen's own parts: the tab is a copy of the Letter Archive tab (added to the screen's <c>ModeSelectorUI</c>, so
/// LB / RB and the tab's look work as the game's), each row a copy of the screen's own small button. The screen's
/// <c>DisplayState</c> stays at the archive while the tab shows (the game knows two states); the patches in
/// <c>Patches/MailboxUIScreen_Patches.cs</c> keep its mail inputs off the hidden list meanwhile.
/// </summary>
internal static class MailboxPeopleTab
{
    private const string TabName = "PeopleButton";
    private const string PanelName = "PeoplePanel";

    private sealed class Rows
    {
        public MailboxUIScreen Screen;
        public GameObject Panel;
        public GameObject Template;
        public readonly List<(Button button, TMP_Text text, string key)> Items = new List<(Button, TMP_Text, string)>();
    }

    private static Rows s_Rows;

    /// <summary>Whether the people tab is showing on the open letterbox screen.</summary>
    public static bool Showing { get; private set; }

    /// <summary>A test aid: the tab even offline in a world with no other player (<c>multiplayer_test_home {tab: true}</c>).</summary>
    public static bool Forced { get; set; }

    /// <summary>Whether the tab is offered at the letterbox now: in a room, or in a world that keeps other players' records.</summary>
    public static bool Enabled =>
        Forced || WorldActionService.InSharedWorld ||
        (NetworkPlayerSaveDataManager.Instance?.AllPlayerData.Any(d => d?.UserID != null && !NetworkPlayerSaveDataManager.IsLocalUser(d.UserID)) ?? false);

    public static int Switches { get; private set; }
    public static string LastSwitch { get; private set; } = "";

    /// <summary>Adds the tab to a letterbox screen once (its <c>Init</c> runs at every opening).</summary>
    public static void Install(MailboxUIScreen screen)
    {
        Showing = false;
        s_Picking = false;
        s_Access = false;
        try
        {
            ModeSelectorUI selector = screen.m_ModeSelectorUI;
            if (selector == null || selector.m_ModeButtons == null || selector.m_ModeButtons.Length < 2)
            {
                return;
            }

            bool enabled = Enabled;
            if (selector.m_ModeButtons.Length > 2 && selector.m_ModeButtons[2] != null)
            {
                selector.m_ModeButtons[2].gameObject.SetActive(enabled);
            }

            if (!enabled)
            {
                return;
            }

            if (selector.m_ModeButtons.Length == 2)
            {
                ModeSelectorButton archive = selector.m_ModeButtons[1];
                GameObject copy = UnityEngine.Object.Instantiate(archive.gameObject, archive.transform.parent);
                copy.name = TabName;
                copy.transform.SetSiblingIndex(archive.transform.GetSiblingIndex() + 1);
                ModeSelectorButton tab = copy.GetComponent<ModeSelectorButton>();
                Relabel(copy, "People");
                Button button = copy.GetComponent<Button>();
                if (button != null)
                {
                    button.onClick = new Button.ButtonClickedEvent();
                    button.onClick.AddListener(() => Show(screen));
                }

                selector.m_ModeButtons = selector.m_ModeButtons.Concat(new[] { tab }).ToArray();
            }

            Transform list = screen.m_ScrollRect != null ? screen.m_ScrollRect.transform : null;
            if (list != null && list.Find(PanelName) == null)
            {
                GameObject panel = new GameObject(PanelName, typeof(RectTransform), typeof(VerticalLayoutGroup));
                RectTransform rect = (RectTransform)panel.transform;
                rect.SetParent(list, false);
                if (list.Find("Viewport") is RectTransform viewport)
                {
                    // Where the letters' list is
                    rect.anchorMin = viewport.anchorMin;
                    rect.anchorMax = viewport.anchorMax;
                    rect.pivot = viewport.pivot;
                    rect.anchoredPosition = viewport.anchoredPosition;
                    rect.sizeDelta = viewport.sizeDelta;
                }
                VerticalLayoutGroup layout = panel.GetComponent<VerticalLayoutGroup>();
                layout.spacing = 20f;
                layout.childAlignment = TextAnchor.UpperCenter;
                layout.childControlWidth = false;
                layout.childControlHeight = false;
                layout.childForceExpandWidth = false;
                layout.childForceExpandHeight = false;
                layout.padding = new RectOffset(0, 0, 12, 0);
                panel.SetActive(false);
                s_Rows = new Rows { Screen = screen, Panel = panel, Template = list.Find("ButtonStandardSmall")?.gameObject };
            }
            else if (s_Rows != null && s_Rows.Screen != screen)
            {
                s_Rows = null;
            }

            if (s_Rows?.Panel != null)
            {
                s_Rows.Panel.SetActive(false);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Homes] The letterbox's People tab could not be added: {e}");
        }
    }

    /// <summary>The People tab, from the archive (RB) or a click on the tab.</summary>
    public static void Show(MailboxUIScreen screen)
    {
        if (Showing || s_Rows?.Panel == null || s_Rows.Screen != screen)
        {
            return;
        }

        if (screen.m_CurrentDisplayState != MailboxUIScreen.DisplayState.ArchivedMail)
        {
            screen.OnCycleCategoryRight();
        }

        Showing = true;
        screen.m_ModeSelectorUI.SelectButton(2);
        SetMailShown(screen, false);
        s_Rows.Panel.SetActive(true);
        Rebuild();
    }

    /// <summary>Back to the archive (LB).</summary>
    public static void Hide(MailboxUIScreen screen)
    {
        if (!Showing)
        {
            return;
        }

        Showing = false;
        s_Picking = false;
        s_Access = false;
        if (s_Rows?.Panel != null)
        {
            s_Rows.Panel.SetActive(false);
        }

        SetMailShown(screen, true);
        screen.m_ModeSelectorUI.SelectButton((int)screen.m_CurrentDisplayState);
        screen.m_SelectedMailUIItem = 0;
        screen.UpdateMailListDisplay();
    }

    private static void SetMailShown(MailboxUIScreen screen, bool shown)
    {
        Transform list = screen.m_ScrollRect != null ? screen.m_ScrollRect.transform : null;
        list?.Find("Viewport")?.gameObject.SetActive(shown);
        if (screen.m_InspectMailCanvasGroup != null)
        {
            screen.m_InspectMailCanvasGroup.alpha = shown ? 1f : 0f;
        }

        if (screen.m_InspectingMailUI != null)
        {
            screen.m_InspectingMailUI.gameObject.SetActive(shown);
        }

        if (screen.m_LetterListTips != null)
        {
            screen.m_LetterListTips.Active = shown;
        }
    }

    private const string OwnKey = "own";
    private const string RecordPrefix = "home:";
    private const string MakeKey = "make";
    private const string NonePrefix = "none:";
    private const string BringKey = "bring";
    private const string SavePrefix = "save:";
    private const string BackKey = "back";
    private const string MoreKey = "more";
    private const int SavesPerPage = 4;
    private const string AccessKey = "access";
    private const string ChoiceKey = "access:choice";
    private const string PlayerPrefix = "access:player:";
    private const string MorePlayersKey = "access:more";
    private const int PlayersPerPage = 3;

    // Bring my home from a save: the tab lists this player's saves instead of the homes
    private static bool s_Picking;
    private static int s_SavesPage;

    // Who may change my home (A-18d): the tab shows the choice and the players instead of the homes
    private static bool s_Access;
    private static int s_PlayersPage;
    private static string s_SelectKey;

    private static string CurrentKey => HomeLayer.ShownOwner == null ? OwnKey : RecordPrefix + HomeLayer.ShownOwner;

    /// <summary>
    /// The rows: the host's home, this player's own (or Make a new home, for a player who joined with none), every other player
    /// in the room (their home, or that they have none yet), then the homes of players who are away. Each home says who is in it.
    /// </summary>
    private static List<(string key, string label)> Homes()
    {
        List<(string, string)> rows = new List<(string, string)>();
        bool shared = WorldActionService.InSharedWorld;
        bool client = shared && !WorldActionService.LocalIsHost;
        string local = NetworkPlayerSaveDataManager.LocalUserID;
        List<IRoomPlayer> inRoom = ServerHost.Players(WorldActionService.PlayersInRoom()); // 6.9: not the server
        string host = shared ? WorldActionService.UserIdOf(WorldActionService.HostActorNumber) : null;

        string Who(string home)
        {
            List<string> names = inRoom.Where(p => HomeRules.Same(HomeRules.HomeOf(p.ActorID), home))
                .Select(p => p.ActorID == WorldActionService.LocalActorNumber ? "you" : HomeRules.PlayerName(p.UserID)).ToList();
            return names.Count == 0 ? "" : "  (" + string.Join(", ", names) + ")";
        }

        rows.Add((OwnKey, (client ? "The host's home" : "Your home") + Who("")));
        HashSet<string> listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (host != null)
        {
            listed.Add(host);
        }

        if (!client)
        {
            rows.Add((AccessKey, "Who may change your home: " + HomeAccess.Of("").Words));
        }

        if (client && local != null)
        {
            listed.Add(local);
            if (HomeRules.HasHome(local))
            {
                rows.Add((RecordPrefix + local, "Your home" + Who(local)));
                rows.Add((AccessKey, "Who may change your home: " + HomeAccess.Of(local).Words));
            }
            else
            {
                rows.Add((MakeKey, "Make a new home"));
                rows.Add((BringKey, "Bring my home from a save"));
            }
        }

        foreach (IRoomPlayer player in inRoom)
        {
            if (player?.UserID == null || !listed.Add(player.UserID))
            {
                continue;
            }

            string name = HomeRules.PlayerName(player.UserID);
            rows.Add(HomeRules.HasHome(player.UserID)
                ? (RecordPrefix + player.UserID, $"{name}'s home{Who(player.UserID)}")
                : (NonePrefix + player.UserID, $"{name} has no home yet"));
        }

        NetworkPlayerSaveDataManager records = NetworkPlayerSaveDataManager.Instance;
        if (records != null)
        {
            foreach (NetworkPlayerData record in records.AllPlayerData)
            {
                if (record?.UserID == null || NetworkPlayerSaveDataManager.IsLocalUser(record.UserID) || listed.Contains(record.UserID) ||
                    (!shared && record.Player != null && record.Player.GetComponent<RemotePlayer>() == null))
                {
                    continue; // this game's own player offline: the host's home is theirs
                }

                listed.Add(record.UserID);
                string name = HomeRules.PlayerName(record.UserID);
                rows.Add(HomeRules.HasHome(record.UserID)
                    ? (RecordPrefix + record.UserID, $"{name}'s home (away)")
                    : (NonePrefix + record.UserID, $"{name} has no home yet (away)"));
            }
        }

        return rows;
    }

    /// <summary>Bring my home from a save: Back, a page of this player's saves (newest first), and More saves when there are more.</summary>
    private static List<(string key, string label)> SaveRows()
    {
        List<(string, string)> rows = new List<(string, string)> { (BackKey, "Back to the homes") };
        List<BroughtHome.SaveChoice> saves = BroughtHome.Saves();
        if (saves.Count == 0)
        {
            rows.Add((NonePrefix, "You have no saves to bring a home from"));
            return rows;
        }

        int pages = (saves.Count + SavesPerPage - 1) / SavesPerPage;
        s_SavesPage = ((s_SavesPage % pages) + pages) % pages;
        foreach (BroughtHome.SaveChoice save in saves.Skip(s_SavesPage * SavesPerPage).Take(SavesPerPage))
        {
            rows.Add((SavePrefix + save.Name, "From " + save.Label));
        }

        if (pages > 1)
        {
            rows.Add((MoreKey, $"More saves ({s_SavesPage + 1} of {pages})"));
        }

        return rows;
    }

    /// <summary>The players this world knows (its records, and the room's), but this player: by user ID, with their names.</summary>
    private static List<(string userId, string name)> WorldPlayers()
    {
        Dictionary<string, string> players = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (NetworkPlayerData record in NetworkPlayerSaveDataManager.Instance?.AllPlayerData ?? new List<NetworkPlayerData>())
        {
            if (record?.UserID != null && !NetworkPlayerSaveDataManager.IsLocalUser(record.UserID) && !ServerHost.IsServerUser(record.UserID)) // 6.9
            {
                players[record.UserID] = HomeRules.PlayerName(record.UserID);
            }
        }

        foreach (IRoomPlayer player in WorldActionService.PlayersInRoom())
        {
            if (player?.UserID != null && !NetworkPlayerSaveDataManager.IsLocalUser(player.UserID) && !players.ContainsKey(player.UserID) && !ServerHost.IsServerUser(player.UserID))
            {
                players[player.UserID] = HomeRules.PlayerName(player.UserID);
            }
        }

        return players.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase).Select(p => (p.Key, p.Value)).ToList();
    }

    /// <summary>Who may change my home: Back, the choice (each press the next one), and with Chosen players a page of the world's players to tick.</summary>
    private static List<(string key, string label)> AccessRows()
    {
        List<(string, string)> rows = new List<(string, string)> { (BackKey, "Back to the homes") };
        string home = HomeAccess.OwnHome();
        if (home == null)
        {
            rows.Add((NonePrefix, "You have no home yet"));
            return rows;
        }

        HomeAccess access = HomeAccess.Of(home);
        rows.Add((ChoiceKey, "Who may change your home: " + access.Words));
        if (access.Who != HomeAccess.Choice.Chosen)
        {
            return rows;
        }

        List<(string userId, string name)> players = WorldPlayers();
        if (players.Count == 0)
        {
            rows.Add((NonePrefix, "No other player has been in this world yet"));
            return rows;
        }

        int pages = (players.Count + PlayersPerPage - 1) / PlayersPerPage;
        s_PlayersPage = ((s_PlayersPage % pages) + pages) % pages;
        foreach ((string userId, string name) in players.Skip(s_PlayersPage * PlayersPerPage).Take(PlayersPerPage))
        {
            bool chosen = access.Chosen.Any(c => string.Equals(c, userId, StringComparison.OrdinalIgnoreCase));
            rows.Add((PlayerPrefix + userId, $"{name}: {(chosen ? "may change it" : "may not")}"));
        }

        if (pages > 1)
        {
            rows.Add((MorePlayersKey, $"More players ({s_PlayersPage + 1} of {pages})"));
        }

        return rows;
    }

    /// <summary>A row of the access page: the next choice, or a player ticked or unticked; the owner's game keeps it and tells the room.</summary>
    private static void ChooseAccess(string key)
    {
        string home = HomeAccess.OwnHome();
        if (home == null)
        {
            return;
        }

        HomeAccess access = HomeAccess.Of(home).Clone();
        if (key == ChoiceKey)
        {
            access.Who = access.Who == HomeAccess.Choice.OnlyMe ? HomeAccess.Choice.Everyone
                : access.Who == HomeAccess.Choice.Everyone ? HomeAccess.Choice.Chosen
                : HomeAccess.Choice.OnlyMe;
            s_PlayersPage = 0;
        }
        else if (key.StartsWith(PlayerPrefix, StringComparison.Ordinal))
        {
            string userId = key.Substring(PlayerPrefix.Length);
            if (access.Chosen.RemoveAll(c => string.Equals(c, userId, StringComparison.OrdinalIgnoreCase)) == 0)
            {
                access.Chosen.Add(userId);
            }
        }

        s_SelectKey = key;
        Debug.Log($"[Homes] Chosen on the People tab: who may change {HomeRules.HomeName(home)}: {access}");
        HomeAccess.SetOwn(access);
        Rebuild();
    }

    /// <summary>Rebuilds the rows when the tab shows (a switch, a home made, a player's choice told).</summary>
    public static void Refresh()
    {
        if (Showing)
        {
            Rebuild();
        }
    }

    private static void Rebuild()
    {
        Rows rows = s_Rows;
        if (rows?.Panel == null || rows.Template == null)
        {
            return;
        }

        foreach ((Button button, TMP_Text _, string _) in rows.Items)
        {
            if (button != null)
            {
                UnityEngine.Object.Destroy(button.gameObject);
            }
        }

        rows.Items.Clear();
        foreach ((string key, string label) in s_Picking ? SaveRows() : s_Access ? AccessRows() : Homes())
        {
            GameObject row = UnityEngine.Object.Instantiate(rows.Template, rows.Panel.transform, false);
            row.name = "Home_" + key;
            ((RectTransform)row.transform).sizeDelta = new Vector2(687f, 80f);
            LayoutElement element = row.GetComponent<LayoutElement>();
            if (element != null)
            {
                // The screen's own button is placed by hand (ignoring layout); a row follows the panel's layout
                element.ignoreLayout = false;
                element.preferredWidth = 687f;
                element.preferredHeight = 80f;
            }
            // The copy's tooltip images are the template's, never initialised by the game (their tip is set at run time, not
            // copied): one shown when the row is selected would throw every update. The row's tooltip makes its own.
            foreach (ToolTipImage image in row.GetComponentsInChildren<ToolTipImage>(true))
            {
                image.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(image.gameObject);
            }

            Transform tip = row.transform.Find("StaticToolTip");
            if (tip != null)
            {
                tip.gameObject.SetActive(false);
            }

            TMP_Text text = Relabel(row, (key == CurrentKey ? "> " : "") + label);
            Button button = row.GetComponent<Button>();
            string chosen = key;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() => Choose(chosen));
            row.SetActive(true);
            rows.Items.Add((button, text, key));
        }

        List<Button> buttons = rows.Items.Select(i => i.button).ToList();
        rows.Screen.m_DefaultUISelection?.SetSelectables(buttons, 0);
        if (buttons.Count > 0 && EventSystem.current != null)
        {
            int current = s_SelectKey != null ? rows.Items.FindIndex(i => i.key == s_SelectKey) : -1;
            current = current >= 0 ? current : Math.Max(0, rows.Items.FindIndex(i => i.key == CurrentKey));
            EventSystem.current.SetSelectedGameObject(buttons[current].gameObject);
        }

        s_SelectKey = null;
    }

    /// <summary>A row chosen (a click, or the game's confirm on it); also what the control tool presses.</summary>
    public static void Choose(string key)
    {
        if (key == CurrentKey || s_Working)
        {
            return;
        }

        switch (key)
        {
            case BringKey:
                s_Picking = true;
                s_SavesPage = 0;
                Rebuild();
                return;
            case AccessKey:
                s_Access = true;
                s_PlayersPage = 0;
                s_SelectKey = ChoiceKey;
                Rebuild();
                return;
            case BackKey:
                s_SelectKey = s_Access ? AccessKey : null;
                s_Picking = false;
                s_Access = false;
                Rebuild();
                return;
            case MoreKey:
                s_SavesPage++;
                Rebuild();
                return;
            case MorePlayersKey:
                s_PlayersPage++;
                s_SelectKey = MorePlayersKey;
                Rebuild();
                return;
            case NonePrefix:
                return;
        }

        if (key == ChoiceKey || key.StartsWith(PlayerPrefix, StringComparison.Ordinal))
        {
            ChooseAccess(key);
            return;
        }

        if (key.StartsWith(NonePrefix, StringComparison.Ordinal))
        {
            HomeRules.TellRefused($"{HomeRules.PlayerName(key.Substring(NonePrefix.Length))} has no home yet. They can make one at the letterbox.");
            return;
        }

        Switches++;
        LastSwitch = $"to '{key}' at {Time.realtimeSinceStartup:0.0} s";
        Debug.Log($"[Homes] Chosen on the letterbox's People tab: {key}");
        SwitchAndRefresh(key).Forget();
    }

    private static bool s_Working;

    /// <summary>A switch (or a new home) started from the tab is under way.</summary>
    public static bool Working => s_Working;

    private static async UniTaskVoid SwitchAndRefresh(string key)
    {
        s_Working = true;
        try
        {
            // (a toast shows once the player walks the world again, after the letterbox: it says what was done)
            if (key == MakeKey)
            {
                await NewHome.MakeOwn();
                NightToast.Show("A new home", "Your new home is ready.");
                key = RecordPrefix + NetworkPlayerSaveDataManager.LocalUserID;
            }
            else if (key.StartsWith(SavePrefix, StringComparison.Ordinal))
            {
                await BroughtHome.BringOwn(key.Substring(SavePrefix.Length));
                NightToast.Show("Your home", "Your home from your save is here.");
                s_Picking = false;
                key = RecordPrefix + NetworkPlayerSaveDataManager.LocalUserID;
            }

            await HomeLayer.Show(key == OwnKey ? null : key.Substring(RecordPrefix.Length));
        }
        catch (Exception e)
        {
            LastSwitch += $" (failed: {e.Message})";
            Debug.LogWarning($"[Homes] The switch to '{key}' failed: {e.Message}");
            HomeRules.TellRefused(e.Message);
        }
        finally
        {
            s_Working = false;
        }

        Refresh();
    }

    /// <summary>Sets an object's text, with its localisation taken off so the key does not put the game's text back.</summary>
    private static TMP_Text Relabel(GameObject root, string text)
    {
        foreach (LocalizedText localized in root.GetComponentsInChildren<LocalizedText>(true))
        {
            localized.enabled = false;
        }

        TMP_Text first = null;
        foreach (TMP_Text label in root.GetComponentsInChildren<TMP_Text>(true))
        {
            if (label.gameObject.name.Contains("Tool"))
            {
                continue;
            }

            label.text = text;
            first ??= label;
        }

        return first;
    }

    public static object Report() => new
    {
        installed = s_Rows?.Panel != null,
        showing = Showing,
        enabled = Enabled,
        rows = s_Rows?.Items.Select(i => new { key = i.key, text = i.text != null ? i.text.text : null }).ToList(),
        pickingSave = s_Picking,
        access = s_Access ? AccessRows().Select(r => new { r.key, r.label }).ToList() : null,
        saves = s_Picking ? SaveRows().Select(r => new { r.key, r.label }).ToList() : null,
        homes = Homes().Select(h => new { h.key, h.label }).ToList(),
        switches = Switches,
        lastSwitch = LastSwitch,
    };
}
