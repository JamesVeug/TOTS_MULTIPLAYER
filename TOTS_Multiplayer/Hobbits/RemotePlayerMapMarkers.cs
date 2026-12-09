using System.Collections.Generic;
using System.Linq;
using TMPro;
using TotS;
using TotS.Map;
using UnityEngine;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>
/// Every other player's hobbit on this game's map screen (A-16). The map screen (<see cref="WorldMapUIScreen"/>) draws
/// this game's own hobbit with its player marker (<c>m_PlayerMapElementPrefab</c>, a <see cref="PlayerMapUIElement"/> that
/// reads <c>PlayerManager.ActivePlayer</c>); this adds a copy of that marker for each remote hobbit, tinted per player, with
/// the hobbit's name under it (<see cref="RemotePlayer.TagName"/>, A-17), placed as the game places its own
/// (<see cref="WorldMap.MapUtils.WorldToMiniMapLocalPosition"/> of the hobbit's position, turned to its facing) every frame,
/// since in a room the world goes on while the map is open (G-10). Players who join or leave while the map is open come and
/// go. Added to the screen by <c>WorldMapUIScreen_Patches</c> as it makes its own player's marker; the markers are below it
/// and take no clicks or hovers (they are not map elements the screen knows: nothing to track or inspect).
/// </summary>
public sealed class RemotePlayerMapMarkers : MonoBehaviour
{
    private static readonly Color[] Tints =
    {
        new Color(0.55f, 0.78f, 1f),
        new Color(1f, 0.66f, 0.8f),
        new Color(0.62f, 0.95f, 0.62f),
        new Color(0.85f, 0.7f, 1f),
        new Color(1f, 0.85f, 0.5f),
    };

    private WorldMapUIScreen m_Screen;
    private readonly Dictionary<RemotePlayer, Marker> m_Markers = new Dictionary<RemotePlayer, Marker>();

    /// <summary>The open map screen's markers, or null when no map screen is open.</summary>
    public static RemotePlayerMapMarkers Current { get; private set; }

    private sealed class Marker
    {
        public GameObject Root;      // placed, not turned
        public Transform Arrow;      // the game's marker, turned to the hobbit's facing
        public TextMeshProUGUI Name;
        public Color Tint;
    }

    /// <summary>What each marker shows: the player, the hobbit's name, where on the map, and where it should be.</summary>
    public IEnumerable<object> Report()
    {
        float tileSize = m_Screen != null ? m_Screen.GetCurrentTileSize() : 0f;
        foreach (KeyValuePair<RemotePlayer, Marker> pair in m_Markers)
        {
            RemotePlayer remote = pair.Key;
            Marker marker = pair.Value;
            Vector2 expected = remote != null ? WorldMap.MapUtils.WorldToMiniMapLocalPosition(remote.transform.position, tileSize) : Vector2.zero;
            Vector3 shown = marker.Root != null ? marker.Root.transform.localPosition : Vector3.zero;
            yield return new
            {
                player = remote != null ? remote.PlayerName : null,
                name = marker.Name != null ? marker.Name.text.Replace("<noparse>", "").Replace("</noparse>", "") : null,
                shown = new { x = System.Math.Round(shown.x, 1), y = System.Math.Round(shown.y, 1) },
                expected = new { x = System.Math.Round(expected.x, 1), y = System.Math.Round(expected.y, 1) },
                facing = marker.Arrow != null ? System.Math.Round(360f - marker.Arrow.localEulerAngles.z, 1) % 360 : 0,
                hobbitYaw = remote != null ? System.Math.Round(remote.transform.eulerAngles.y, 1) : 0,
                active = marker.Root != null && marker.Root.activeInHierarchy,
                tint = "#" + ColorUtility.ToHtmlStringRGB(marker.Tint),
            };
        }
    }

    /// <summary>The local player's marker on the open map (its place), for comparing with the remote ones.</summary>
    public object LocalReport()
    {
        PlayerMapUIElement local = m_Screen != null ? m_Screen.m_PlayerUIElement : null;
        if (local == null)
        {
            return null;
        }

        Vector3 p = local.transform.localPosition;
        return new { x = System.Math.Round(p.x, 1), y = System.Math.Round(p.y, 1), siblingIndex = local.transform.GetSiblingIndex() };
    }

    public int Count => m_Markers.Count;

    public static void Attach(WorldMapUIScreen screen)
    {
        if (screen == null || screen.m_LocatorRect == null || screen.m_PlayerMapElementPrefab == null)
        {
            return;
        }

        RemotePlayerMapMarkers markers = screen.GetComponent<RemotePlayerMapMarkers>() ?? screen.gameObject.AddComponent<RemotePlayerMapMarkers>();
        markers.m_Screen = screen;
        markers.Refresh();
    }

    private void OnEnable() => Current = this;

    private void OnDisable()
    {
        if (Current == this)
        {
            Current = null;
        }
    }

    private void OnDestroy()
    {
        foreach (Marker marker in m_Markers.Values)
        {
            if (marker.Root != null)
            {
                Destroy(marker.Root);
            }
        }

        m_Markers.Clear();
    }

    private void LateUpdate()
    {
        if (m_Screen == null)
        {
            return;
        }

        Refresh();
    }

    // Keeps one marker per remote hobbit and places each
    private void Refresh()
    {
        IReadOnlyCollection<RemotePlayer> all = RemotePlayer.All;
        foreach (RemotePlayer gone in m_Markers.Keys.Where(r => r == null || !all.Contains(r)).ToList())
        {
            if (m_Markers[gone].Root != null)
            {
                Destroy(m_Markers[gone].Root);
            }

            m_Markers.Remove(gone);
        }

        float tileSize = m_Screen.GetCurrentTileSize();
        foreach (RemotePlayer remote in all)
        {
            if (remote == null)
            {
                continue;
            }

            if (!m_Markers.TryGetValue(remote, out Marker marker) || marker.Root == null)
            {
                marker = Create(remote);
                if (marker == null)
                {
                    continue;
                }

                m_Markers[remote] = marker;
            }

            Place(remote, marker, tileSize);
        }
    }

    private void Place(RemotePlayer remote, Marker marker, float tileSize)
    {
        // As PlayerMapUIElement.UpdateMapElement places this game's own
        Transform hobbit = remote.transform;
        marker.Root.transform.localPosition = WorldMap.MapUtils.WorldToMiniMapLocalPosition(hobbit.position, tileSize);
        marker.Arrow.localRotation = Quaternion.Euler(0f, 0f, 360f - hobbit.rotation.eulerAngles.y);
        string name = remote.TagName + HomeHobbits.MapSuffix(remote); // A-18b: whose home it is in
        if (marker.Name != null && marker.Name.text != name)
        {
            marker.Name.text = name;
        }
    }

    private Marker Create(RemotePlayer remote)
    {
        Transform locator = m_Screen.m_LocatorRect;
        GameObject root = new GameObject("Remote player " + remote.PlayerName, typeof(RectTransform));
        RectTransform rootRect = (RectTransform)root.transform;
        rootRect.SetParent(locator, false);
        rootRect.sizeDelta = Vector2.zero;

        GameObject arrow = Instantiate(m_Screen.m_PlayerMapElementPrefab, rootRect, false);
        arrow.name = "Marker";
        // The game's marker script follows this game's own hobbit: not this one's
        foreach (PlayerMapUIElement element in arrow.GetComponentsInChildren<PlayerMapUIElement>(true))
        {
            DestroyImmediate(element);
        }

        ((RectTransform)arrow.transform).anchoredPosition = Vector2.zero;
        arrow.transform.localPosition = Vector3.zero;

        Color tint = TintFor(remote);
        foreach (Graphic graphic in arrow.GetComponentsInChildren<Graphic>(true))
        {
            graphic.color = graphic.color * tint;
            graphic.raycastTarget = false;
        }

        foreach (Selectable selectable in arrow.GetComponentsInChildren<Selectable>(true))
        {
            selectable.interactable = false;
        }

        Marker marker = new Marker { Root = root, Arrow = arrow.transform, Tint = tint, Name = CreateName(rootRect, tint) };

        // Below this game's own marker, so its own hobbit stays on top where two stand together
        PlayerMapUIElement local = m_Screen.m_PlayerUIElement;
        if (local != null && local.transform.parent == locator)
        {
            rootRect.SetSiblingIndex(local.transform.GetSiblingIndex());
        }

        Debug.Log($"Map: shows {remote.PlayerName}'s hobbit ({arrow.GetComponentsInChildren<Graphic>(true).Length} graphics, tint #{ColorUtility.ToHtmlStringRGB(tint)})");
        return marker;
    }

    private TextMeshProUGUI CreateName(RectTransform parent, Color tint)
    {
        GameObject label = new GameObject("Name", typeof(RectTransform));
        RectTransform rect = (RectTransform)label.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(320f, 40f);
        rect.anchoredPosition = new Vector2(0f, -38f);

        TextMeshProUGUI text = label.AddComponent<TextMeshProUGUI>();
        // TextMesh Pro's default font, as the name tags over the hobbits use (the map panels' own font asset comes with a material
        // preset for their dark panels that turned this label pale)
        if (TMP_Settings.defaultFontAsset != null)
        {
            text.font = TMP_Settings.defaultFontAsset;
        }

        text.fontSize = 24f;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        // Dark ink in the player's colour with a light edge, as the map's own labels read on its paper (the edge on this label's
        // own copy of the font material)
        text.color = Color.Lerp(tint, new Color(0.1f, 0.06f, 0.03f), 0.8f); // the map's paper wash lightens it
        text.outlineWidth = 0.18f;
        text.outlineColor = new Color32(250, 240, 215, 230);

        return text;
    }

    // One colour per player, the same every time the map opens (by user id)
    private static Color TintFor(RemotePlayer remote)
    {
        string id = remote.UserID ?? remote.PlayerName ?? "";
        uint hash = 2166136261;
        foreach (char c in id)
        {
            hash = (hash ^ c) * 16777619;
        }

        return Tints[hash % (uint)Tints.Length];
    }
}
