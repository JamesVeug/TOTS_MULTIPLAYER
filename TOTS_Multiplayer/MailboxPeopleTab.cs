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

namespace Multiplayer;

/// <summary>
/// A-18's spike (<c>docs/systems/22-homes.md</c>): a third tab on the letterbox screen, after New Post and Letter Archive,
/// listing the homes this world keeps; choosing one shows that home on this game (<see cref="HomeLayer.Show"/>). Built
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

    /// <summary>The spike's tab is added only once a test has asked for it (<c>multiplayer_test_home {tab: true}</c>).</summary>
    public static bool Enabled { get; set; }

    public static int Switches { get; private set; }
    public static string LastSwitch { get; private set; } = "";

    /// <summary>Adds the tab to a letterbox screen once (its <c>Init</c> runs at every opening).</summary>
    public static void Install(MailboxUIScreen screen)
    {
        Showing = false;
        if (!Enabled)
        {
            return;
        }

        try
        {
            ModeSelectorUI selector = screen.m_ModeSelectorUI;
            if (selector == null || selector.m_ModeButtons == null || selector.m_ModeButtons.Length < 2)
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
        Refresh();
    }

    /// <summary>Back to the archive (LB).</summary>
    public static void Hide(MailboxUIScreen screen)
    {
        if (!Showing)
        {
            return;
        }

        Showing = false;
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

    private static string CurrentKey => HomeLayer.ShownOwner == null ? OwnKey : RecordPrefix + HomeLayer.ShownOwner;

    /// <summary>The homes this world keeps: the game's own (the host's), then every other player's record.</summary>
    private static List<(string key, string label)> Homes()
    {
        List<(string, string)> homes = new List<(string, string)> { (OwnKey, "The host's home") };
        NetworkPlayerSaveDataManager records = NetworkPlayerSaveDataManager.Instance;
        TotS.Player local = Singleton<TotS.PlayerManager>.TryGetInstance(out TotS.PlayerManager players) ? players?.ActivePlayer : null;
        if (records != null)
        {
            foreach (NetworkPlayerData record in records.AllPlayerData)
            {
                if (record == null || string.IsNullOrEmpty(record.UserID) || (local != null && record.Player == local))
                {
                    continue;
                }

                string name = record.PlayerName == null ? null : PlayerLook.DisplayName(record.PlayerName, sanitise: true);
                bool here = record.Player != null && record.Player.GetComponent<RemotePlayer>() != null;
                homes.Add((RecordPrefix + record.UserID, $"{(string.IsNullOrEmpty(name) ? "A player" : name)}'s home{(here ? "" : " (away)")}{(record.Home == null ? " (none yet)" : "")}"));
            }
        }

        return homes;
    }

    private static void Refresh()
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
        foreach ((string key, string label) in Homes())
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
            Transform tip = row.transform.Find("StaticToolTip");
            if (tip != null)
            {
                tip.gameObject.SetActive(false);
            }

            TMP_Text text = Relabel(row, label + (key == CurrentKey ? "  - shown" : ""));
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
            EventSystem.current.SetSelectedGameObject(buttons[0].gameObject);
        }
    }

    private static void Choose(string key)
    {
        if (key == CurrentKey)
        {
            return;
        }

        Switches++;
        LastSwitch = $"to '{key}' at {Time.realtimeSinceStartup:0.0} s";
        Debug.Log($"[Homes] Chosen on the letterbox's People tab: {key}");
        SwitchAndRefresh(key).Forget();
    }

    private static async UniTaskVoid SwitchAndRefresh(string key)
    {
        try
        {
            await HomeLayer.Show(key == OwnKey ? null : key.Substring(RecordPrefix.Length));
        }
        catch (Exception e)
        {
            LastSwitch += $" (failed: {e.Message})";
            Debug.LogWarning($"[Homes] The switch to '{key}' failed: {e.Message}");
        }

        if (Showing)
        {
            Refresh();
        }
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
        rows = s_Rows?.Items.Select(i => i.text != null ? i.text.text : i.key).ToList(),
        switches = Switches,
        lastSwitch = LastSwitch,
    };
}
