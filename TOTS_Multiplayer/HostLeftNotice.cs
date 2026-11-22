using System;
using System.Collections.Generic;
using System.Linq;
using RealtimeService;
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
/// BACKLOG 4.3a: tells a client on screen that the host has left. There is no host migration: when the host leaves, each
/// client leaves the room and carries on offline in its copy of the host's world, saves allowed (BUG-65). Before this,
/// nothing told the player.
/// <para>
/// The room's end comes from <see cref="RealtimeConnectionController.RoomEndedByHost"/> (transport-agnostic: the room left
/// while this game was a client in it, not by its own leave). When this game is in a world (or loading the host's) the
/// notice waits until the player is free in the world (the game's <c>InGameState</c> is the current state: no dialogue,
/// menu, cutscene or night), then shows in the game's own modal (<c>ModalUI</c>, with a copy of the game's DLC popup:
/// the message and one OK button). A join or host of a new room, or the front end, drops a notice not yet shown.
/// </para>
/// </summary>
public class HostLeftNotice : MonoBehaviour
{
    public const string Message = "The host has left.\nYou are now playing offline in a copy of their world.";

    private static HostLeftNotice s_Instance;

    private RealtimeConnectionController m_Connection;
    private bool m_Pending;
    private string m_PendingRoom;
    private float m_PendingSince;
    private ModalUIInstance m_Modal;
    private GameObject m_Content;

    // For the control tools (multiplayer_status hostLeft)
    private static int s_RoomsEnded;
    private static int s_Shown;
    private static int s_Dropped;
    private static string s_LastRoom;
    private static string s_LastEvent;
    private static string s_LastStyle;
    private static readonly List<string> s_Log = new List<string>();

    /// <summary>The notice's state, for <c>multiplayer_status</c>.</summary>
    public static object Report()
    {
        HostLeftNotice notice = s_Instance;
        return new
        {
            pending = notice != null && notice.m_Pending,
            pendingRoom = notice != null && notice.m_Pending ? notice.m_PendingRoom : null,
            pendingSeconds = notice != null && notice.m_Pending ? Math.Round(Time.realtimeSinceStartup - notice.m_PendingSince, 1) : 0,
            showing = notice != null && notice.m_Modal != null,
            text = Message,
            roomsEnded = s_RoomsEnded,
            shown = s_Shown,
            dropped = s_Dropped,
            lastRoom = s_LastRoom,
            lastEvent = s_LastEvent,
            // "game" = the game's DLC popup with the message; "own" = this mod's own panel (the popup was not found)
            lastStyle = s_LastStyle,
            log = s_Log.ToList(),
        };
    }

    /// <summary>Test aid: queue the notice as if the host had just left (it shows once the player is free).</summary>
    public static bool TestQueue()
    {
        if (s_Instance == null)
        {
            return false;
        }

        s_Instance.Queue("(test)");
        return true;
    }

    /// <summary>Closes the notice, as its OK button does. Whether one was showing.</summary>
    public static bool Dismiss()
    {
        if (s_Instance == null || s_Instance.m_Modal == null)
        {
            return false;
        }

        s_Instance.Close("dismissed by a tool");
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
            Debug.LogWarning("[HostLeftNotice] No connection controller: the host leaving will not be shown.");
            return;
        }

        m_Connection.RoomEndedByHost += OnRoomEndedByHost;
    }

    private void OnDestroy()
    {
        if (m_Connection != null)
        {
            m_Connection.RoomEndedByHost -= OnRoomEndedByHost;
        }

        if (s_Instance == this)
        {
            s_Instance = null;
        }
    }

    private void OnRoomEndedByHost(string roomName)
    {
        s_RoomsEnded++;
        s_LastRoom = roomName;
        TotsSystemGameStates.RunningState running = RunningState();
        if (running != TotsSystemGameStates.RunningState.InWorld && running != TotsSystemGameStates.RunningState.Loading)
        {
            // Still in the main menu (the join's wait for the host's world ends and logs it): no world to carry on in
            Event($"the room '{roomName}' ended while this game was in {running}: nothing to show");
            return;
        }

        Queue(roomName);
    }

    private void Queue(string roomName)
    {
        m_Pending = true;
        m_PendingRoom = roomName;
        m_PendingSince = Time.realtimeSinceStartup;
        Event($"the host of '{roomName}' left: the notice shows once the player is free in the world");
    }

    private void Update()
    {
        if (!m_Pending)
        {
            return;
        }

        try
        {
            if (RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom)
            {
                // In a room again (joined or hosting): old news
                Drop("this game is in a room again");
                return;
            }

            TotsSystemGameStates.RunningState running = RunningState();
            if (running == TotsSystemGameStates.RunningState.FrontEnd)
            {
                Drop("back in the main menu");
                return;
            }

            if (running != TotsSystemGameStates.RunningState.InWorld || !PlayerIsFree())
            {
                return;
            }

            m_Pending = false;
            Show();
        }
        catch (Exception e)
        {
            m_Pending = false;
            Debug.LogError("[HostLeftNotice] Could not show the notice: " + e);
        }
    }

    private void Drop(string why)
    {
        m_Pending = false;
        s_Dropped++;
        Event("not shown: " + why);
    }

    private static TotsSystemGameStates.RunningState RunningState()
    {
        return Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates system) && system != null
            ? system.Current
            : TotsSystemGameStates.RunningState.Undefined;
    }

    /// <summary>The player walks the world with nothing on top: the game's <c>InGameState</c> is the current state.</summary>
    private static bool PlayerIsFree()
    {
        return Singleton<GameStateManager>.TryGetInstance(out GameStateManager states) && states != null &&
               Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates game) && game != null &&
               states.CurrentState != null && states.CurrentState == game.InGameState;
    }

    // ------------------------------------------------------------------ the modal

    private void Show()
    {
        if (m_Modal != null)
        {
            return; // one is already up
        }

        GameStateManager.GameState parent = Singleton<GameStateManager>.Instance.CurrentState;
        Button ok = null;
        m_Content = MakeFromGamePopup(out ok);
        s_LastStyle = m_Content != null ? "game" : "own";
        if (m_Content == null)
        {
            m_Content = MakeOwnPanel(out ok);
        }

        Button okButton = ok;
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
        Event($"shown ({s_LastStyle} style): \"{Message.Replace("\n", " ")}\"");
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
                Debug.LogWarning("[HostLeftNotice] Closing the modal: " + e.Message);
            }

            m_Modal = null;
        }

        if (m_Content != null)
        {
            Destroy(m_Content);
            m_Content = null;
        }

        Event("closed: " + how);
    }

    /// <summary>
    /// A copy of the game's DLC popup (<c>DLCManager.m_DLCPurchasedModalTemplate</c>: a message and Resume / Quit buttons,
    /// shown the way <c>DLCManager.ShowPurchasedDLCPopup</c> shows it), with this message, its Resume button saying OK and
    /// its Quit button hidden. Null when the template is not there or not as expected.
    /// </summary>
    private GameObject MakeFromGamePopup(out Button ok)
    {
        ok = null;
        if (!Singleton<DLCManager>.TryGetInstance(out DLCManager dlc) || dlc == null || dlc.m_DLCPurchasedModalTemplate == null)
        {
            Event("the game's popup template is not there: using this mod's own panel");
            return null;
        }

        DLCPurchasedModal popup = Instantiate(dlc.m_DLCPurchasedModalTemplate, dlc.transform);
        GameObject root = popup.gameObject;
        root.name = "Multiplayer_HostLeftNotice";
        root.SetActive(false); // ModalUI shows it
        try
        {
            popup.Init(_ => Close("OK"));

            // The message: the texts outside the buttons; the first one says it, the others are emptied
            List<TMP_Text> texts = root.GetComponentsInChildren<TMP_Text>(true)
                .Where(t => t.GetComponentInParent<Button>(true) == null && !string.IsNullOrWhiteSpace(t.text))
                .ToList();
            if (texts.Count == 0)
            {
                Event("the game's popup has no message text: using this mod's own panel");
                Destroy(root);
                return null;
            }

            for (int i = 0; i < texts.Count; i++)
            {
                SetText(texts[i], i == 0 ? Message : "");
            }

            // The buttons: Resume (its onClick runs DLCPurchasedModal.Resume) becomes OK, Quit is hidden
            Button[] buttons = root.GetComponentsInChildren<Button>(true);
            foreach (Button button in buttons)
            {
                string method = PersistentMethods(button).FirstOrDefault(m => m == nameof(DLCPurchasedModal.Resume) || m == nameof(DLCPurchasedModal.Quit));
                if (method == nameof(DLCPurchasedModal.Resume) && ok == null)
                {
                    ok = button;
                }
                else
                {
                    button.gameObject.SetActive(false);
                }
            }

            if (ok == null)
            {
                Event($"the game's popup has no Resume button (buttons: {string.Join(", ", buttons.Select(b => b.name))}): using this mod's own panel");
                Destroy(root);
                return null;
            }

            foreach (TMP_Text label in ok.GetComponentsInChildren<TMP_Text>(true))
            {
                SetText(label, "OK");
            }

            Event($"the game's popup: message in '{texts[0].name}', {texts.Count - 1} other text(s) emptied, OK is '{ok.name}', {buttons.Length - 1} button(s) hidden");
            return root;
        }
        catch (Exception e)
        {
            Event("the game's popup could not be changed (" + e.Message + "): using this mod's own panel");
            Destroy(root);
            return null;
        }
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

    /// <summary>This mod's own panel, used when the game's popup is not found: a dimmed screen, the message and OK.</summary>
    private GameObject MakeOwnPanel(out Button ok)
    {
        GameObject root = new GameObject("Multiplayer_HostLeftNotice", typeof(RectTransform));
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

        TextMeshProUGUI message = NewChild<TextMeshProUGUI>(panel.transform, "Message");
        message.text = Message;
        message.color = new Color(0.2f, 0.15f, 0.1f, 1f);
        message.fontSize = 36;
        message.alignment = TextAlignmentOptions.Center;
        Stretch(message.rectTransform, new Vector2(0.05f, 0.35f), new Vector2(0.95f, 0.95f));

        Image buttonImage = NewChild<Image>(panel.transform, "OK");
        buttonImage.color = new Color(0.36f, 0.45f, 0.25f, 1f);
        Stretch(buttonImage.rectTransform, new Vector2(0.4f, 0.08f), new Vector2(0.6f, 0.28f));
        ok = buttonImage.gameObject.AddComponent<Button>();
        ok.targetGraphic = buttonImage;
        ok.onClick.AddListener(() => Close("OK"));

        TextMeshProUGUI label = NewChild<TextMeshProUGUI>(buttonImage.transform, "Label");
        label.text = "OK";
        label.color = Color.white;
        label.fontSize = 32;
        label.alignment = TextAlignmentOptions.Center;
        Stretch(label.rectTransform, Vector2.zero, Vector2.one);
        return root;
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
        if (s_Log.Count > 20)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[HostLeftNotice] " + what);
    }
}
