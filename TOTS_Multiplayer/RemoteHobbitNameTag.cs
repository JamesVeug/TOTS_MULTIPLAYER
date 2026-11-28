using TMPro;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The player's name over a remote hobbit (backlog G-08). One label per remote hobbit on a shared screen-space canvas,
/// placed every frame over the hobbit's head where the main camera sees it, a little smaller further away. Hidden while
/// the hobbit is behind the camera or far away, while the game is paused (its menus stop time), and while this game plays a
/// cutscene or the night (A-09). While the player watches a cutscene on their own game, a line under the name says so (A-09).
/// Drawn under the game's own screen-space menus; it can show through walls, which helps to find the other player.
/// </summary>
public class RemoteHobbitNameTag : MonoBehaviour
{
    /// <summary>How far above the hobbit's feet the name sits when the hobbit's size is not known, metres.</summary>
    public const float DefaultHeight = 1.6f;

    /// <summary>Further than this from the camera the name is hidden, metres.</summary>
    public const float MaxDistance = 60f;

    // Font size at 1080 lines, close and far away
    private const float NearSize = 30f;
    private const float FarSize = 18f;
    private const float NearDistance = 4f;
    private const float FarDistance = 40f;

    private static Canvas s_Canvas;

    private RemotePlayer m_Owner;
    private float m_Height = DefaultHeight;
    private GameObject m_Label;
    private RectTransform m_Rect;
    private TextMeshProUGUI m_Text;

    /// <summary>The name shown (null before the first frame).</summary>
    public string Text => m_Text != null ? m_Text.text : null;

    /// <summary>Shown on screen this frame.</summary>
    public bool Visible { get; private set; }

    /// <summary>Where it is on screen (pixels from the bottom left), when visible.</summary>
    public Vector2 ScreenPosition { get; private set; }

    /// <summary>Why it is hidden, when it is.</summary>
    public string HiddenBecause { get; private set; } = "not placed yet";

    public float Height => m_Height;

    /// <summary>5.4: the top of the name's text on screen (pixels from the bottom), when visible: a chat bubble goes above it.</summary>
    public float TopScreenY => ScreenPosition.y + (m_Text != null ? m_Text.renderedHeight : 0f);

    /// <summary>The label's state, for multiplayer_status.</summary>
    public string Describe()
    {
        if (m_Label == null)
        {
            return "no label yet";
        }

        return $"active {m_Label.activeInHierarchy}, font {(m_Text.font != null ? m_Text.font.name : "none")}, size {m_Text.fontSize:0.#}, " +
               $"characters {m_Text.textInfo?.characterCount ?? -1}, rect {m_Rect.rect}, at {m_Rect.position}, " +
               $"canvas order {(s_Canvas != null ? s_Canvas.sortingOrder : 0)}, scale {(s_Canvas != null ? s_Canvas.scaleFactor : 0f)}";
    }

    /// <param name="height">How far above the hobbit's feet the name goes, metres.</param>
    public void Setup(RemotePlayer owner, float height)
    {
        m_Owner = owner;
        if (height > 0f)
        {
            m_Height = height;
        }
    }

    private void LateUpdate()
    {
        if (!EnsureLabel())
        {
            return;
        }

        string name = m_Owner != null ? m_Owner.TagName : gameObject.name; // A-17: the hobbit's own name
        string watching = m_Owner != null ? CutsceneSync.TagLine(m_Owner.UserID) : null;
        if (watching != null)
        {
            // A-09: its player watches a cutscene on their own game; their hobbit stands where it was
            name += "\n<size=70%><i>" + watching + "</i></size>";
        }

        if (m_Text.text != name)
        {
            m_Text.text = name;
        }

        Camera camera = Camera.main;
        string hidden = null;
        Vector3 screen = Vector3.zero;
        float distance = 0f;
        if (camera == null)
        {
            hidden = "no main camera";
        }
        else if (Time.timeScale <= 0f)
        {
            hidden = "game paused";
        }
        else if (CutsceneSync.LocalHoldsPlayer)
        {
            hidden = "this game plays a cutscene"; // its own UI is off too (A-09)
        }
        else if (HomeHobbits.IsHidden(m_Owner))
        {
            hidden = "in another home"; // A-18b
        }
        else
        {
            Vector3 head = transform.position + Vector3.up * m_Height;
            distance = Vector3.Distance(camera.transform.position, head);
            screen = camera.WorldToScreenPoint(head);
            if (screen.z <= 0.1f)
            {
                hidden = "behind the camera";
            }
            else if (distance > MaxDistance)
            {
                hidden = "too far";
            }
            else if (screen.x < -200f || screen.x > Screen.width + 200f || screen.y < -100f || screen.y > Screen.height + 100f)
            {
                hidden = "off screen";
            }
        }

        HiddenBecause = hidden;
        Visible = hidden == null;
        if (m_Label.activeSelf != Visible)
        {
            m_Label.SetActive(Visible);
        }

        if (!Visible)
        {
            return;
        }

        ScreenPosition = new Vector2(screen.x, screen.y);
        m_Rect.position = new Vector3(screen.x, screen.y, 0f);
        float t = Mathf.InverseLerp(NearDistance, FarDistance, distance);
        m_Text.fontSize = Mathf.Lerp(NearSize, FarSize, t) * Screen.height / 1080f;
    }

    private void OnDisable()
    {
        Visible = false;
        HiddenBecause = "hobbit inactive";
        if (m_Label != null)
        {
            m_Label.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        if (m_Label != null)
        {
            Destroy(m_Label);
        }
    }

    private bool EnsureLabel()
    {
        if (m_Label != null)
        {
            return true;
        }

        Canvas canvas = EnsureCanvas();
        if (canvas == null)
        {
            return false;
        }

        m_Label = new GameObject("NameTag " + gameObject.name, typeof(RectTransform));
        m_Label.transform.SetParent(canvas.transform, false);
        m_Rect = (RectTransform)m_Label.transform;
        m_Rect.sizeDelta = new Vector2(600f, 80f);
        m_Rect.pivot = new Vector2(0.5f, 0f); // bottom centre on the point over the head

        m_Text = m_Label.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
        {
            m_Text.font = TMP_Settings.defaultFontAsset;
        }

        m_Text.alignment = TextAlignmentOptions.Bottom;
        m_Text.enableWordWrapping = false;
        m_Text.overflowMode = TextOverflowModes.Overflow;
        m_Text.raycastTarget = false;
        m_Text.color = new Color(1f, 0.97f, 0.86f, 1f);
        m_Text.fontStyle = FontStyles.Bold;
        m_Text.fontSize = NearSize;
        m_Text.text = "";

        // A dark edge so the name reads on grass, sky and snow alike (on this label's own copy of the font material)
        m_Text.outlineWidth = 0.22f;
        m_Text.outlineColor = new Color32(30, 22, 12, 230);
        m_Label.SetActive(false);
        return true;
    }

    private static Canvas EnsureCanvas()
    {
        if (s_Canvas != null)
        {
            return s_Canvas;
        }

        if (Plugin.Instance == null)
        {
            return null;
        }

        GameObject go = new GameObject("MultiplayerNameTags");
        go.transform.SetParent(Plugin.Instance.transform, false);
        s_Canvas = go.AddComponent<Canvas>();
        s_Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Under the game's own screen-space menus (and the network metre, 32767)
        s_Canvas.sortingOrder = -100;
        return s_Canvas;
    }
}
