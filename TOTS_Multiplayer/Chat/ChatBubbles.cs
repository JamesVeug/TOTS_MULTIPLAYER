using System;
using System.Collections.Generic;
using System.Linq;
using Articy.Tots;
using RealtimeService;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.Barks;
using UnityEngine;
using UnityEngine.UI;
using GamePlayerManager = TotS.PlayerManager;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>
/// Chat speech bubbles (BACKLOG 5.4): a message shows over its sender's hobbit, like a villager's overhead bark, when that hobbit
/// is within the game's bark range of this game's hobbit (the overhead bark layer's cancellation distance) and in front of the
/// camera; also over this game's own hobbit, so the sender sees what the others see. The bubble is a copy of the game's own
/// overhead bark box (the generic overhead bark UI's default prefab) with the message set on its text directly and the
/// localisation taken off it: not through the game's bark system, whose UI shows one barker at a time and takes a localisation
/// key, so a villager's bark and a chat bubble show side by side. It is placed every frame as the game places a bark
/// (<c>OverheadWorldBarkUI.LateUpdate</c>: the screen point of the hobbit's <c>PlayerBarker</c> locator), above a remote
/// hobbit's name tag, and stays for the game's bark duration (characters times the time per character plus the generic
/// priority's extra, clamped to its minimum and maximum); a newer message from the same player replaces it. Hidden in this
/// game's cutscenes and the night and while the game is paused, like the name tags. Without the game's prefab, a plain
/// bubble of this mod's own.
/// </summary>
public class ChatBubbles : MonoBehaviour
{
    // The game's values when its bark manager cannot be read (BarkManager, BarksLayer and PriorityConfiguration defaults)
    private const float DefaultPerCharacter = 0.2f;
    private const float DefaultExtra = 1f;
    private const float DefaultMin = 2f;
    private const float DefaultMax = 5f;
    private const float DefaultRange = 7.5f;

    /// <summary>A bubble wider than this (in its canvas's units) wraps its text.</summary>
    private const float MaxWidth = 460f;

    /// <summary>The height the game's own layout gives a one-line bark's text (seen in game: its background is 20 taller).</summary>
    private const float OneLineTextHeight = 48f;

    /// <summary>Space kept between a name tag's top and the bubble, pixels at 1080 lines.</summary>
    private const float OverTagMargin = 6f;

    private sealed class Bubble
    {
        public string UserID;
        public string RoomName;
        public string Text;
        public float Start;
        public float Duration;

        public GameObject Box;
        public RectTransform Rect;
        public TMP_Text Label;
        public TMP_Text NameLabel;
        public bool FromGame;
        /// <summary>The prefab's layout padding around the text: left + right, top + bottom.</summary>
        public Vector2 Padding;
        public string ShownText;

        public bool Shown;
        public string HiddenBecause = "not placed yet";
        public string LiveHiddenBecause;
        public int FramesShown;
        public string Over;
        public float Distance = -1f;
        public Vector2 Screen;
        public bool RaisedOverTag;
    }

    private const string TimeUp = "its time is up";

    private static ChatBubbles s_Instance;

    private readonly Dictionary<string, Bubble> m_Bubbles = new Dictionary<string, Bubble>();
    private OverheadWorldBarkUI m_BarkUI;
    private float m_NextSearch;
    private GameObject m_Holder;
    private Canvas m_OwnCanvas;
    private int m_Said;

    private void Awake()
    {
        s_Instance = this;
        m_Holder = new GameObject("ChatBubbleHolder");
        m_Holder.transform.SetParent(transform, false);
        m_Holder.SetActive(false);
    }

    private void OnDestroy()
    {
        foreach (Bubble bubble in m_Bubbles.Values)
        {
            if (bubble.Box != null)
            {
                Destroy(bubble.Box);
            }
        }

        if (s_Instance == this)
        {
            s_Instance = null;
        }
    }

    /// <summary>A message has arrived: show it over its sender's hobbit (a newer one replaces the bubble).</summary>
    public static void Say(MessagingPacketService.Message message)
    {
        ChatBubbles bubbles = s_Instance;
        if (bubbles == null || message == null || !message.Live || message.IsCommand || string.IsNullOrEmpty(message.SenderUserID))
        {
            return;
        }

        string text = MessagingPacketService.Clean(message.MessageText);
        if (text.Length == 0)
        {
            return;
        }

        if (!bubbles.m_Bubbles.TryGetValue(message.SenderUserID, out Bubble bubble))
        {
            bubble = new Bubble { UserID = message.SenderUserID };
            bubbles.m_Bubbles[message.SenderUserID] = bubble;
        }

        bubble.RoomName = message.SenderName;
        bubble.Text = text;
        bubble.Start = Time.unscaledTime;
        bubble.Duration = Duration(text);
        bubble.LiveHiddenBecause = null;
        bubble.FramesShown = 0;
        bubbles.m_Said++;
    }

    // ------------------------------------------------------------------ every frame

    private void LateUpdate()
    {
        if (m_Bubbles.Count == 0)
        {
            return;
        }

        Camera camera = MainCamera();
        Transform local = LocalHobbit();
        string localID = ChatWindow.LocalUserID();
        float range = Range();
        foreach (Bubble bubble in m_Bubbles.Values)
        {
            string hidden = Place(bubble, camera, local, localID, range, out Vector3 screen);
            bubble.HiddenBecause = hidden;
            if (hidden != null && hidden != TimeUp)
            {
                bubble.LiveHiddenBecause = hidden;
            }

            bool show = hidden == null && EnsureBox(bubble);
            if (show)
            {
                bubble.FramesShown++;
            }

            if (bubble.Box != null && bubble.Box.activeSelf != show)
            {
                bubble.Box.SetActive(show);
            }

            bubble.Shown = show;
            if (show)
            {
                Fill(bubble);
                bubble.Rect.position = new Vector3(screen.x, screen.y, 0f);
                bubble.Screen = new Vector2(screen.x, screen.y);
            }
        }
    }

    /// <summary>Where the bubble goes this frame, or why it is hidden.</summary>
    private string Place(Bubble bubble, Camera camera, Transform local, string localID, float range, out Vector3 screen)
    {
        screen = Vector3.zero;
        bubble.Over = null;
        bubble.RaisedOverTag = false;
        if (Time.unscaledTime - bubble.Start > bubble.Duration)
        {
            return TimeUp;
        }

        if (!Configs.Multiplayer_Active || RealtimeManager.Instance == null || !RealtimeManager.Instance.HasJoinedRoom)
        {
            return "in no room";
        }

        if (CutsceneSync.LocalHoldsPlayer)
        {
            return "this game plays a cutscene or the night";
        }

        if (Time.timeScale <= 0f)
        {
            return "game paused";
        }

        if (camera == null || local == null)
        {
            return "no camera or hobbit";
        }

        Transform hobbit;
        RemotePlayer remote = null;
        if (bubble.UserID == localID)
        {
            hobbit = local;
            bubble.Over = "this game's hobbit";
        }
        else
        {
            remote = RemotePlayer.Find(bubble.UserID);
            if (remote == null || !remote.isActiveAndEnabled)
            {
                return "the sender has no hobbit here";
            }

            if (HomeHobbits.IsHidden(remote))
            {
                return "the sender is in another home"; // A-18b
            }

            hobbit = remote.transform;
            bubble.Over = remote.gameObject.name;
        }

        bubble.Distance = Vector3.Distance(local.position, hobbit.position);
        if (bubble.Distance >= range)
        {
            return $"too far ({bubble.Distance:0.0} m, bark range {range:0.0} m)";
        }

        Transform locator = Locator(hobbit);
        screen = camera.WorldToScreenPoint(locator != null ? locator.position : hobbit.position + Vector3.up * 1.9f);
        if (screen.z <= 0f)
        {
            return "behind the camera";
        }

        // Over the remote hobbit's name tag, never on it
        RemoteHobbitNameTag tag = remote != null ? remote.GetComponent<RemoteHobbitNameTag>() : null;
        if (tag != null && tag.Visible && bubble.Rect != null)
        {
            float scale = bubble.Rect.lossyScale.y;
            float bottom = screen.y - bubble.Rect.pivot.y * bubble.Rect.rect.height * scale;
            float wanted = tag.TopScreenY + OverTagMargin * UnityEngine.Screen.height / 1080f;
            if (bottom < wanted)
            {
                screen.y += wanted - bottom;
                bubble.RaisedOverTag = true;
            }
        }

        return null;
    }

    private static Transform Locator(Transform hobbit)
    {
        PlayerBarker barker = hobbit.GetComponentInChildren<PlayerBarker>(true);
        return barker != null ? barker.Locator : null;
    }

    private void Fill(Bubble bubble)
    {
        if (bubble.ShownText == bubble.Text)
        {
            return;
        }

        bubble.ShownText = bubble.Text;
        bubble.Label.text = ChatWindow.Escape(bubble.Text);
        if (bubble.NameLabel != null)
        {
            bubble.NameLabel.text = ChatWindow.SenderLabel(bubble.UserID, bubble.RoomName);
        }

        if (bubble.FromGame)
        {
            // One line up to MaxWidth, then wrapped at MaxWidth (a bark is a short line: the prefab never wraps). The text and
            // its background are sized here (the prefab's layout group and size fitter are off on this copy): the text the
            // game's one-line height, or its lines with the same margin; the background the text plus the layout's padding;
            // the box (pivot at its bottom, on the bark locator) the background's size, so a long message grows upwards
            TMP_Text label = bubble.Label;
            label.enableWordWrapping = false;
            Vector2 oneLine = label.GetPreferredValues(label.text);
            bool wrap = oneLine.x > MaxWidth;
            label.enableWordWrapping = wrap;
            float width = wrap ? MaxWidth : Mathf.Ceil(oneLine.x);
            float height = OneLineTextHeight;
            if (wrap)
            {
                float lines = label.GetPreferredValues(label.text, MaxWidth, 0f).y;
                height = Mathf.Ceil(lines + Mathf.Max(0f, OneLineTextHeight - oneLine.y));
            }

            label.rectTransform.sizeDelta = new Vector2(width, height);
            RectTransform background = label.transform.parent as RectTransform;
            if (background != null && background != bubble.Rect)
            {
                background.sizeDelta = new Vector2(width + bubble.Padding.x, height + bubble.Padding.y);
                bubble.Rect.sizeDelta = background.sizeDelta;
            }
            else
            {
                bubble.Rect.sizeDelta = new Vector2(width + bubble.Padding.x, height + bubble.Padding.y);
            }
        }
        else
        {
            Vector2 size = bubble.Label.GetPreferredValues(bubble.Label.text, MaxWidth - 24f, 0f);
            bubble.Rect.sizeDelta = new Vector2(Mathf.Min(MaxWidth, Mathf.Ceil(size.x) + 24f), Mathf.Ceil(size.y) + 16f);
        }
    }

    // ------------------------------------------------------------------ the box

    private bool EnsureBox(Bubble bubble)
    {
        if (bubble.Box != null)
        {
            return true;
        }

        OverheadWorldBarkUI ui = BarkUI();
        GameObject prefab = ui != null ? ui.m_DefaultUIPrefab : null;
        if (prefab != null && prefab.GetComponent<BarkBox>() != null)
        {
            try
            {
                // Made under an inactive holder, so no Awake or OnEnable of the game's runs before the localisation is taken off
                GameObject box = Instantiate(prefab, m_Holder.transform, false);
                box.name = "ChatBubble " + bubble.UserID;
                BarkBox barkBox = box.GetComponent<BarkBox>();
                TMP_Text label = barkBox.m_Text;
                TMP_Text name = barkBox.m_localizedDisplayName != null ? barkBox.m_localizedDisplayName.Text : null;
                foreach (LocalizedText localized in box.GetComponentsInChildren<LocalizedText>(true))
                {
                    DestroyImmediate(localized);
                }

                // This copy is sized by Fill: its layout off, the text centred in the background and the background in the box,
                // set before its first Awake (the intro tweens keep the positions they find there)
                Vector2 padding = new Vector2(64f, 20f);
                Vector2 textOffset = Vector2.zero;
                if (label != null && label.transform.parent is RectTransform background && background != box.transform)
                {
                    HorizontalOrVerticalLayoutGroup layout = background.GetComponent<HorizontalOrVerticalLayoutGroup>();
                    if (layout != null)
                    {
                        // Its vertical padding is 0: the 20 a one-line bark's background has over its text comes from its own height
                        padding = new Vector2(layout.padding.left + layout.padding.right, Mathf.Max(20f, layout.padding.top + layout.padding.bottom));
                        textOffset = new Vector2((layout.padding.left - layout.padding.right) / 2f, (layout.padding.bottom - layout.padding.top) / 2f);
                        layout.enabled = false;
                    }

                    ContentSizeFitter fitter = background.GetComponent<ContentSizeFitter>();
                    if (fitter != null)
                    {
                        fitter.enabled = false;
                    }

                    Centre(background, Vector2.zero);
                    Centre(label.rectTransform, textOffset);
                }

                if (label != null)
                {
                    barkBox.UpdateUI(null, null, BarkPriority.Generic);
                    box.transform.SetParent(ui.transform, false);
                    bubble.Box = box;
                    bubble.Rect = (RectTransform)box.transform;
                    bubble.Label = label;
                    bubble.NameLabel = name;
                    bubble.FromGame = true;
                    bubble.Padding = padding;
                    bubble.ShownText = null;
                    box.SetActive(false);
                    return true;
                }

                Destroy(box);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Chat: could not make a bubble from the game's bark box: " + e);
            }
        }

        return MakeOwnBox(bubble);
    }

    private static void Centre(RectTransform rect, Vector2 offset)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = offset;
    }

    private bool MakeOwnBox(Bubble bubble)
    {
        if (TMP_Settings.defaultFontAsset == null)
        {
            return false;
        }

        if (m_OwnCanvas == null)
        {
            GameObject canvasObject = new GameObject("ChatBubbles");
            canvasObject.transform.SetParent(transform, false);
            m_OwnCanvas = canvasObject.AddComponent<Canvas>();
            m_OwnCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            m_OwnCanvas.sortingOrder = -95;
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
        }

        GameObject box = new GameObject("ChatBubble " + bubble.UserID, typeof(RectTransform));
        box.transform.SetParent(m_OwnCanvas.transform, false);
        RectTransform rect = (RectTransform)box.transform;
        rect.pivot = new Vector2(0.5f, 0f);
        Image back = box.AddComponent<Image>();
        back.color = new Color(0.98f, 0.95f, 0.86f, 0.92f);
        back.raycastTarget = false;

        GameObject textObject = new GameObject("Text", typeof(RectTransform));
        textObject.transform.SetParent(box.transform, false);
        RectTransform textRect = (RectTransform)textObject.transform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(12f, 8f);
        textRect.offsetMax = new Vector2(-12f, -8f);
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = 24f;
        text.color = new Color(0.18f, 0.13f, 0.08f, 1f);
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = true;
        text.raycastTarget = false;

        bubble.Box = box;
        bubble.Rect = rect;
        bubble.Label = text;
        bubble.NameLabel = null;
        bubble.FromGame = false;
        bubble.ShownText = null;
        box.SetActive(false);
        return true;
    }

    /// <summary>The game's generic overhead bark UI (the villagers' barks over their heads), looked for every 2 s until found.</summary>
    private OverheadWorldBarkUI BarkUI()
    {
        if (m_BarkUI != null)
        {
            return m_BarkUI;
        }

        if (Time.unscaledTime < m_NextSearch)
        {
            return null;
        }

        m_NextSearch = Time.unscaledTime + 2f;
        m_BarkUI = Object.FindObjectsOfType<OverheadWorldBarkUI>(true)
            .FirstOrDefault(ui => ui.m_LayerId == BarksType.GenericOverheadBarks && ui.m_DefaultUIPrefab != null);
        return m_BarkUI;
    }

    // ------------------------------------------------------------------ the game's bark values

    private static BarksLayer OverheadLayer()
    {
        if (!Singleton<BarkManager>.TryGetInstance(out BarkManager manager) || manager == null || manager.m_BarksLayers == null)
        {
            return null;
        }

        return manager.m_BarksLayers.TryGetValue(BarksType.GenericOverheadBarks, out BarksLayer layer) ? layer : null;
    }

    /// <summary>The overhead bark layer's distance from the player at which a bark is cancelled, metres.</summary>
    public static float Range()
    {
        BarksLayer layer = OverheadLayer();
        return layer != null && layer.m_DistanceFromPlayerToCancelPlayingBarks > 0f ? layer.m_DistanceFromPlayerToCancelPlayingBarks : DefaultRange;
    }

    /// <summary>How long a bark of this text shows, seconds (<c>BarkPlayer.GetBarkDuration</c> for a generic bark).</summary>
    public static float Duration(string text)
    {
        float perCharacter = DefaultPerCharacter, extra = DefaultExtra, min = DefaultMin, max = DefaultMax, multiplier = 1f;
        try
        {
            if (Singleton<BarkManager>.TryGetInstance(out BarkManager manager) && manager != null)
            {
                perCharacter = manager.m_DurationPerCharacter;
                multiplier = manager.BarkDurationMultiplier;
            }

            BarksLayer layer = OverheadLayer();
            PriorityConfiguration config = layer?.m_PriorityConfig?.Get(BarkPriority.Generic);
            if (config != null)
            {
                extra = config.AdditionalDuration;
                min = config.MinDuration;
                max = config.MaxDuration;
            }
        }
        catch (Exception)
        {
            // The defaults
        }

        return Mathf.Clamp(text.Length * perCharacter + extra, min, Mathf.Max(min, max)) * (multiplier > 0f ? multiplier : 1f);
    }

    private static Camera MainCamera()
    {
        try
        {
            if (CameraManager.Instance != null && CameraManager.Instance.MainCamera != null)
            {
                return CameraManager.Instance.MainCamera;
            }
        }
        catch (Exception)
        {
            // Camera.main below
        }

        return Camera.main;
    }

    private static Transform LocalHobbit()
    {
        return GamePlayerManager.TryGetActivePlayer(out TotS.Player player) && player != null ? player.transform : null;
    }

    // ------------------------------------------------------------------ status

    /// <summary>Every bubble's state, for multiplayer_chat.</summary>
    public static object Report()
    {
        ChatBubbles bubbles = s_Instance;
        if (bubbles == null)
        {
            return "no chat bubbles";
        }

        OverheadWorldBarkUI ui = bubbles.m_BarkUI;
        return new
        {
            said = bubbles.m_Said,
            barkRange = Math.Round(Range(), 2),
            durationOf10Characters = Math.Round(Duration("0123456789"), 2),
            gameBarkUI = ui != null ? new
            {
                name = ui.name,
                active = ui.isActiveAndEnabled,
                prefab = ui.m_DefaultUIPrefab != null ? ui.m_DefaultUIPrefab.name : null,
            } : null,
            bubbles = bubbles.m_Bubbles.Values.Select(b => new
            {
                userId = b.UserID,
                text = b.Text,
                shown = b.Shown,
                hiddenBecause = b.HiddenBecause,
                // While its time was not up: frames shown, and the last reason it was hidden
                framesShown = b.FramesShown,
                hiddenWhileLiveBecause = b.LiveHiddenBecause,
                over = b.Over,
                distance = Math.Round(b.Distance, 2),
                secondsLeft = Math.Round(Math.Max(0f, b.Start + b.Duration - Time.unscaledTime), 2),
                duration = Math.Round(b.Duration, 2),
                fromGamePrefab = b.FromGame,
                name = b.NameLabel != null ? b.NameLabel.text : null,
                screen = b.Shown ? new { x = Math.Round(b.Screen.x), y = Math.Round(b.Screen.y) } : null,
                raisedOverNameTag = b.RaisedOverTag,
                size = b.Rect != null ? new { w = Math.Round(b.Rect.rect.width), h = Math.Round(b.Rect.rect.height), scale = Math.Round(b.Rect.lossyScale.y, 3) } : null,
                parentActive = b.Box != null && b.Box.transform.parent != null && b.Box.transform.parent.gameObject.activeInHierarchy,
                hierarchy = b.Box != null ? Hierarchy(b.Box.transform, 0) : null,
            }).ToList(),
        };
    }

    private static List<string> Hierarchy(Transform root, int depth)
    {
        List<string> lines = new List<string>();
        void Walk(Transform t, int d)
        {
            RectTransform rect = t as RectTransform;
            string components = string.Join(",", t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => c.GetType().Name));
            TMP_Text text = t.GetComponent<TMP_Text>();
            lines.Add(new string(' ', d * 2) + t.name + (t.gameObject.activeSelf ? "" : " (off)") + " [" + components + "]" +
                      (rect != null ? $" size {rect.rect.width:0}x{rect.rect.height:0} pivot {rect.pivot}" : "") +
                      (text != null ? $" text '{text.text}' wrap {text.enableWordWrapping} size {text.fontSize:0.#}" : ""));
            if (d < 4)
            {
                foreach (Transform child in t)
                {
                    Walk(child, d + 1);
                }
            }
        }

        Walk(root, depth);
        return lines;
    }
}
