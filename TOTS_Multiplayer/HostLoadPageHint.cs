using TMPro;
using TotS.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>
/// 1.12: on the game's Load Game page when the Host Game menu opened it, a band at the top of the screen saying that the save
/// picked is hosted, under which room name. On the page's own object, so it goes with the page (Back, or the load).
/// </summary>
public sealed class HostLoadPageHint : MonoBehaviour
{
    private GameObject m_Overlay;

    /// <summary>The band's text, for the control tools (null when not shown).</summary>
    public static string Text { get; private set; }

    public static void Show(FrontEndLoadGamePage page)
    {
        if (page != null && page.GetComponent<HostLoadPageHint>() == null)
        {
            page.gameObject.AddComponent<HostLoadPageHint>();
        }
    }

    private void Start()
    {
        string text = $"Host Game: the save you pick is opened to other players as the room \"{Configs.Photon_RoomName}\"" +
                      (RoomPassword.IsSet ? ", with your room password." : ".");
        m_Overlay = new GameObject("HostLoadPageHint");
        Canvas canvas = m_Overlay.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 29000;
        CanvasScaler scaler = m_Overlay.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject band = new GameObject("Band", typeof(RectTransform), typeof(Image));
        band.transform.SetParent(m_Overlay.transform, false);
        RectTransform bandRect = (RectTransform)band.transform;
        bandRect.anchorMin = bandRect.anchorMax = new Vector2(0.5f, 1f);
        bandRect.pivot = new Vector2(0.5f, 1f);
        bandRect.anchoredPosition = new Vector2(0f, -18f);
        bandRect.sizeDelta = new Vector2(1240f, 56f);
        band.GetComponent<Image>().color = new Color(0.98f, 0.95f, 0.86f, 0.94f);
        Outline edge = band.AddComponent<Outline>();
        edge.effectColor = new Color(0.29f, 0.2f, 0.12f);
        edge.effectDistance = new Vector2(2f, -2f);

        GameObject label = new GameObject("Text", typeof(RectTransform));
        label.transform.SetParent(band.transform, false);
        RectTransform labelRect = (RectTransform)label.transform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(16f, 0f);
        labelRect.offsetMax = new Vector2(-16f, 0f);
        TextMeshProUGUI tmp = label.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
        {
            tmp.font = TMP_Settings.defaultFontAsset;
        }

        tmp.text = text;
        tmp.richText = false; // the room name is typed by the player
        tmp.fontSize = 26f;
        tmp.color = new Color(0.29f, 0.2f, 0.12f);
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 16f;
        tmp.fontSizeMax = 26f;
        Text = text;
    }

    private void OnDestroy()
    {
        Text = null;
        if (m_Overlay != null)
        {
            Destroy(m_Overlay);
        }
    }
}
