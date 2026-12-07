using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RealtimeService;
using RealtimeService.Scripts;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using RealtimePlayer = RealtimeService.Player;

namespace Multiplayer;

/// <summary>
/// The network metre (BACKLOG 5.10): a small panel in the top-right corner, clear of the game's quest tracker (top left), clock
/// (bottom left) and prompts (bottom right). How much it shows is the player's <c>Multiplayer</c> / <c>Network Metre</c> setting,
/// read at every redraw, so a change applies at once (<see cref="Configs.MetreMode"/>); every mode shows this game's ping, as
/// the transport measures it (<see cref="ILocalPing"/>: Photon's round trip to its server, a Steam client's to its host).
/// The text is rebuilt four times a second and set only when it changed. Hidden while this game plays a cutscene or the night,
/// like the name tags (A-09), when multiplayer is off in the settings, and offline: in no room and not reconnecting to one (the
/// user, 2026-12-08; it said "Offline: in no room" there).
/// </summary>
public class NetworkMetre : MonoBehaviour
{
    private const float RedrawSeconds = 0.25f;

    // Font sizes at 1080 lines (the canvas scales with the screen's height, so 4K reads the same)
    private const float FirstLineSize = 24f;
    private const float LineSize = 21f;
    private const float PadX = 12f;
    private const float PadY = 6f;

    private const string Cream = "#FFF8DB";
    private const string Dim = "#E6DCC0";

    private const string Reconnecting = "Reconnecting…";

    private static NetworkMetre s_Instance;

    private Canvas m_Canvas;
    private GameObject m_Label;
    private RectTransform m_Panel;
    private TextMeshProUGUI m_Text;
    private float m_NextRedraw;

    /// <summary>The text as last drawn (rich text), for the status.</summary>
    private string m_Shown = "";

    /// <summary>Why the panel is hidden now, or null when it shows.</summary>
    private string m_HiddenBecause = "not drawn yet";

    /// <summary>Redraws at the next frame (the setting changed).</summary>
    public static void Refresh()
    {
        if (s_Instance != null)
        {
            s_Instance.m_NextRedraw = 0f;
        }
    }

    private void Awake()
    {
        s_Instance = this;

        m_Canvas = gameObject.AddComponent<Canvas>();
        m_Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Over the game's menus too (the main menu, the pause menu), as before 5.10: it sits in a corner they leave free
        m_Canvas.sortingOrder = 32767;
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
    }

    private void OnDestroy()
    {
        if (s_Instance == this)
        {
            s_Instance = null;
        }
    }

    private void Update()
    {
        if (Time.unscaledTime < m_NextRedraw)
        {
            return;
        }

        m_NextRedraw = Time.unscaledTime + RedrawSeconds;
        if (!EnsureLabel())
        {
            return;
        }

        string hidden = null;
        if (!Configs.Multiplayer_Active)
        {
            hidden = "multiplayer is off in the settings";
        }
        else if (!InSession())
        {
            hidden = "offline: in no room";
        }
        else if (CutsceneSync.LocalHoldsPlayer)
        {
            hidden = "this game plays a cutscene or the night";
        }

        m_HiddenBecause = hidden;
        bool show = hidden == null;
        if (m_Label.activeSelf != show)
        {
            m_Label.SetActive(show);
        }

        if (!show)
        {
            return;
        }

        string text;
        try
        {
            text = BuildText(Configs.Multiplayer_NetworkMetre);
        }
        catch (Exception e)
        {
            text = "Metre: " + e.GetType().Name;
        }

        if (text != m_Shown)
        {
            m_Shown = text;
            m_Text.text = text.TrimEnd('\n');
            Vector2 size = m_Text.GetPreferredValues(m_Text.text);
            m_Panel.sizeDelta = new Vector2(Mathf.Ceil(size.x) + 2f * PadX, Mathf.Ceil(size.y) + 2f * PadY);
        }
    }

    private bool EnsureLabel()
    {
        if (m_Label != null)
        {
            return true;
        }

        TMP_FontAsset font;
        try
        {
            font = TMP_Settings.defaultFontAsset;
        }
        catch (Exception)
        {
            font = null; // TextMesh Pro's settings not loaded yet
        }

        if (font == null)
        {
            return false;
        }

        // A faint dark band behind the text, like the one behind the game's quest tracker, sized to the text
        m_Label = new GameObject("Panel", typeof(RectTransform));
        m_Label.transform.SetParent(m_Canvas.transform, false);
        m_Panel = (RectTransform)m_Label.transform;
        m_Panel.anchorMin = new Vector2(1f, 1f);
        m_Panel.anchorMax = new Vector2(1f, 1f);
        m_Panel.pivot = new Vector2(1f, 1f);
        m_Panel.anchoredPosition = new Vector2(-14f, -12f);
        m_Panel.sizeDelta = new Vector2(10f, 10f);
        Image backdrop = m_Label.AddComponent<Image>();
        backdrop.color = new Color(0.08f, 0.06f, 0.03f, 0.42f);
        backdrop.raycastTarget = false;

        GameObject textObject = new GameObject("Text", typeof(RectTransform));
        textObject.transform.SetParent(m_Panel, false);
        RectTransform rect = (RectTransform)textObject.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(PadX, PadY);
        rect.offsetMax = new Vector2(-PadX, -PadY);

        m_Text = textObject.AddComponent<TextMeshProUGUI>();
        m_Text.font = font;
        m_Text.alignment = TextAlignmentOptions.TopRight;
        m_Text.enableWordWrapping = false;
        m_Text.overflowMode = TextOverflowModes.Overflow;
        m_Text.raycastTarget = false;
        m_Text.richText = true;
        m_Text.fontSize = LineSize;
        m_Text.color = Color.white;
        m_Text.lineSpacing = -4f;
        // A dark edge so it reads on a light wall and on the sky (this label's own copy of the font material)
        m_Text.outlineWidth = 0.2f;
        m_Text.outlineColor = new Color32(30, 22, 12, 230);
        m_Text.text = "";
        return true;
    }

    /// <summary>In a room, or reconnecting to one: the only time the metre shows.</summary>
    private static bool InSession()
    {
        RealtimeManager manager = RealtimeManager.Instance;
        return manager != null && manager.Layer != null
            && (manager.HasJoinedRoom || (manager.Connection != null && manager.Connection.IsRecovering));
    }

    /// <summary>The panel's text for a mode (TextMesh Pro rich text), in a room or reconnecting to one (<see cref="InSession"/>).</summary>
    private static string BuildText(Configs.MetreMode mode)
    {
        RealtimeManager manager = RealtimeManager.Instance;
        IRealtimeLayer layer = manager != null ? manager.Layer : null;
        if (manager == null || layer == null)
        {
            return "";
        }

        bool connected = layer.IsConnected;
        bool inRoom = manager.HasJoinedRoom;
        bool recovering = manager.Connection != null && manager.Connection.IsRecovering;
        string ping = PingText(layer, inRoom, out _);

        if (mode == Configs.MetreMode.Off)
        {
            return Line(ping ?? (recovering ? Reconnecting : connected ? "Ping …" : "Not connected"), FirstLineSize, Cream);
        }

        StringBuilder text = new StringBuilder();
        string first = ping ?? (recovering ? Reconnecting : connected ? null : "Not connected");
        if (first != null)
        {
            text.Append(Line(first, FirstLineSize, Cream));
        }

        List<RealtimePlayer> players = inRoom && RealtimeService.PlayerManager.Instance != null
            ? RealtimeService.PlayerManager.Instance.Players.Where(p => p != null).ToList()
            : new List<RealtimePlayer>();

        if (inRoom)
        {
            Room room = manager.CurrentRoom;
            string roomName = room != null ? room.Name : "?";
            string count = room != null ? $" ({room.PlayerCount}/{room.MaxPlayers})" : "";
            text.Append(Line("Room " + Plain(roomName) + count, LineSize, Cream));

            RealtimePlayer host = players.FirstOrDefault(p => p.IsHost);
            if (layer.LocalPlayerIsHost)
            {
                text.Append(Line("You are the host", LineSize, Dim));
            }
            else
            {
                text.Append(Line("Host: " + (host != null ? Plain(host.Name) : "?"), LineSize, Dim));
            }
        }
        else if (first != Reconnecting)
        {
            // Out of the room while reconnecting, with a ping (Photon back on its server first): say what it is doing
            text.Append(Line(Reconnecting, LineSize, Dim));
        }

        if (mode != Configs.MetreMode.Full)
        {
            return text.ToString();
        }

        // Full: what the metre showed before 5.10, with every player's ping
        text.Append(Line($"State: {manager.Connection?.CurrentState} · {(connected ? "connected" : "not connected")} · {Plugin.ActiveTransport}", LineSize, Dim));
        string toHost = DelayToHost(layer, inRoom, players);
        if (toHost != null)
        {
            text.Append(Line(toHost, LineSize, Dim));
        }

        foreach (RealtimePlayer player in players)
        {
            List<string> marks = new List<string>();
            if (player.IsHost)
            {
                marks.Add("host");
            }

            if (player.IsLocal)
            {
                marks.Add("you");
            }

            if (!player.IsActive)
            {
                marks.Add("away");
            }

            long playerPing = player.IsLocal ? LocalPing(layer) : player.Ping;
            string pingPart = playerPing > 0 ? " " + Ms(playerPing) : "";
            string markPart = marks.Count > 0 ? " (" + string.Join(", ", marks) + ")" : "";
            text.Append(Line("· " + Plain(player.Name) + markPart + pingPart, LineSize, Cream));
        }

        List<SimulatedPlayer> bots = LocalSimulatedPlayerManager.Instance != null
            ? LocalSimulatedPlayerManager.Instance.SimulatedPlayers.Where(b => b != null).ToList()
            : new List<SimulatedPlayer>();
        foreach (SimulatedPlayer bot in bots)
        {
            string state = bot.Connection != null ? bot.Connection.CurrentState.ToString() : "?";
            string botRoom = bot.RealtimeLayer != null && bot.RealtimeLayer.HasJoinedRoom && bot.RealtimeLayer.CurrentRoom != null
                ? " in " + Plain(bot.RealtimeLayer.CurrentRoom.Name)
                : "";
            text.Append(Line("Bot " + Plain(bot.PlayerName) + ": " + state + botRoom, LineSize, Dim));
        }

        return text.ToString();
    }

    /// <summary>"Ping 42 ms" with the number coloured; "Hosting" for a Steam host (no peer of its own); null when there is none.</summary>
    private static string PingText(IRealtimeLayer layer, bool inRoom, out long ms)
    {
        ms = LocalPing(layer);
        if (ms >= 0)
        {
            return "Ping " + Ms(ms);
        }

        if (inRoom && layer.LocalPlayerIsHost && layer is ILocalPing)
        {
            return "Hosting"; // Steam: the host's own game has no connection to measure
        }

        return null;
    }

    private static long LocalPing(IRealtimeLayer layer)
    {
        return layer is ILocalPing pinger && layer.IsConnected ? pinger.LocalPingMs : -1;
    }

    /// <summary>
    /// Full, a Photon client: its packets reach the host through the server, so its delay to the host is about its own round
    /// trip plus the host's (decided by Claude, review: shown in Full only, as an estimate).
    /// </summary>
    private static string DelayToHost(IRealtimeLayer layer, bool inRoom, List<RealtimePlayer> players)
    {
        if (!inRoom || layer.LocalPlayerIsHost || !(layer is ILocalPing pinger) || pinger.LocalPingTarget != LocalPingTarget.Server)
        {
            return null;
        }

        long own = pinger.LocalPingMs;
        RealtimePlayer host = players.FirstOrDefault(p => p.IsHost);
        if (own < 0 || host == null || host.Ping <= 0)
        {
            return null;
        }

        return "To the host, through the server: about " + Ms(own + host.Ping);
    }

    private static string Ms(long ms)
    {
        string colour = ms <= 120 ? "#A8E6A1" : ms <= 250 ? "#F2D27A" : "#F2907A";
        return $"<color={colour}>{ms}</color> ms";
    }

    private static string Line(string text, float size, string colour)
    {
        return $"<size={size:0}><color={colour}>{text}</color></size>\n";
    }

    /// <summary>A name shown as typed: TextMesh Pro tags in it are not applied.</summary>
    private static string Plain(string text)
    {
        return "<noparse>" + (text ?? "").Replace("</noparse>", "</ noparse>") + "</noparse>";
    }

    /// <summary>For multiplayer_status: the mode, whether it shows, the text without tags, the local ping.</summary>
    public static object Report()
    {
        NetworkMetre metre = s_Instance;
        IRealtimeLayer layer = RealtimeManager.Instance != null ? RealtimeManager.Instance.Layer : null;
        ILocalPing pinger = layer as ILocalPing;
        return new
        {
            mode = Configs.Multiplayer_NetworkMetre.ToString(),
            shown = metre != null && metre.m_Label != null && metre.m_Label.activeSelf,
            hiddenBecause = metre != null ? metre.m_HiddenBecause : "no metre",
            text = metre != null ? StripTags(metre.m_Shown) : null,
            localPingMs = pinger != null && layer.IsConnected ? pinger.LocalPingMs : -1,
            pingTarget = pinger != null ? pinger.LocalPingTarget.ToString() : "no ping on this layer",
            fontSize = metre != null && metre.m_Text != null ? metre.m_Text.fontSize : 0f,
            scale = metre != null && metre.m_Canvas != null ? metre.m_Canvas.scaleFactor : 0f,
        };
    }

    private static string StripTags(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        string plain = System.Text.RegularExpressions.Regex.Replace(text, "</?(size|color|noparse)[^>]*>", "");
        return plain.TrimEnd('\n');
    }
}
