using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Decoration;
using TotS.Items;
using TotS.Streaming;
using TotS.Styling;
using TotS.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>
/// One commit of the styling screen (backlog A-12, the data of a <see cref="WorldActionKind.Styling"/>): a style category's
/// prefab and colour style saved on some surfaces (<c>StylingFeatureValueSwapper</c>s, by area key and static item ID),
/// whether it was "apply everywhere", and the category's universal style set or removed.
/// <code>
/// [format: byte = 1][category: string][prefab style: string][colour style: string][everywhere: bool][universal: byte]
/// [room: string][count: int32]([area key: string][static ID: int32][saved prefab: string][saved colour: string])...
/// </code>
/// Styles are item types by <c>SerialisedID</c> (as the game's own save writes them; empty for none). Each surface carries the
/// state the commit left it in, so a game that already shows it skips it.
/// </summary>
public sealed class StyleChange
{
    private const byte Format = 1;

    public enum UniversalChange : byte
    {
        Unchanged = 0,
        Set = 1,
        Removed = 2,
    }

    public sealed class Surface
    {
        public string Area = "";
        public int StaticId;
        public string Prefab = "";
        public string Colour = "";
    }

    /// <summary>The style category's name (<c>Category.name</c>, as the game's save writes it).</summary>
    public string Category = "";

    public string Prefab = "";
    public string Colour = "";
    public bool Everywhere;
    public UniversalChange Universal;

    /// <summary>The decoration area (room) the commit was made in (<c>HomeDecorAreaAttributes.AreaIdentifier</c>), for the host's check and logs.</summary>
    public string Room = "";

    public readonly List<Surface> Surfaces = new List<Surface>();

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(Category ?? "");
            writer.Write(Prefab ?? "");
            writer.Write(Colour ?? "");
            writer.Write(Everywhere);
            writer.Write((byte)Universal);
            writer.Write(Room ?? "");
            writer.Write(Surfaces.Count);
            foreach (Surface surface in Surfaces)
            {
                writer.Write(surface.Area ?? "");
                writer.Write(surface.StaticId);
                writer.Write(surface.Prefab ?? "");
                writer.Write(surface.Colour ?? "");
            }
        }

        return stream.ToArray();
    }

    public static StyleChange Deserialize(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"style change format {format}, this version reads {Format}");
        }

        StyleChange change = new StyleChange
        {
            Category = reader.ReadString(),
            Prefab = reader.ReadString(),
            Colour = reader.ReadString(),
            Everywhere = reader.ReadBoolean(),
            Universal = (UniversalChange)reader.ReadByte(),
            Room = reader.ReadString(),
        };

        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            change.Surfaces.Add(new Surface { Area = reader.ReadString(), StaticId = reader.ReadInt32(), Prefab = reader.ReadString(), Colour = reader.ReadString() });
        }

        return change;
    }

    public override string ToString()
    {
        string where = Everywhere ? "everywhere" : Surfaces.Count == 1 ? "on 1 surface" : $"on {Surfaces.Count} surfaces";
        return $"{Category} {StylingSync.StyleName(Prefab)} / {StylingSync.StyleName(Colour)} {where}" + (string.IsNullOrEmpty(Room) ? "" : $" ({Room})");
    }
}

/// <summary>
/// The home's styling in a shared world (backlog A-12; <c>docs/systems/16-world-actions.md</c>, Home styling): the styling
/// screen's commits (<c>StylingManager.ApplyStyleLocally</c>, <c>ApplyStyleEverywhere</c>) become <see cref="StyleChange"/>s,
/// a global world action the host orders; every game repeats a change with the game's own calls on the surfaces it has
/// loaded. A surface's saved style is its scene's (the area state, G-12), the universal styles are <c>StylingManager</c>'s
/// save block: the join snapshot and the host's save carry both.
/// </summary>
public static class StylingSync
{
    public const string AreaName = "the home's styling";

    /// <summary>Repeating a change (no commit of this game's own is reported meanwhile).</summary>
    public static bool Applying { get; private set; }

    public static int CommitsHere { get; private set; }
    public static int SurfacesStyled { get; private set; }
    public static int SurfacesAlready { get; private set; }
    public static int SurfacesNotLoaded { get; private set; }
    public static int PagesRefreshed { get; private set; }
    public static string LastChange { get; set; } = "";
    public static string LastRefusal { get; set; } = "";

    private static StylingManager Manager => Singleton<StylingManager>.TryGetInstance(out StylingManager manager) ? manager : null;

    // ------------------------------------------------------------------ names

    public static ItemType FindStyle(string serialisedId)
    {
        if (string.IsNullOrEmpty(serialisedId) || !Singleton<ItemManager>.TryGetInstance(out ItemManager items) || items == null)
        {
            return null;
        }

        try
        {
            return items.TryGetItemTypeBySerialisedID(SerialisedID.Create(serialisedId), out ItemType type) ? type : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string IdOf(ItemType style) => style != null ? style.SerialisedID.ToString() : "";

    public static string StyleName(string serialisedId)
    {
        if (string.IsNullOrEmpty(serialisedId))
        {
            return "-";
        }

        ItemType type = FindStyle(serialisedId);
        return type != null ? type.name : serialisedId;
    }

    public static string NameOf(ItemType style) => style != null ? style.name : "-";

    public static Category FindCategory(string name)
    {
        StylingManager manager = Manager;
        return manager == null || string.IsNullOrEmpty(name) ? null : manager.StylingCategories?.FirstOrDefault(c => c != null && c.name == name);
    }

    public static StyleCategoryOptions OptionsOf(Category category)
    {
        StylingManager manager = Manager;
        return manager?.CategoryOptions?.FirstOrDefault(o => o != null && o.Category != null && category != null && o.Category.name == category.name);
    }

    // ------------------------------------------------------------------ surfaces

    /// <summary>A surface's area (its static streamed item's scene) and static item ID: the same on every game.</summary>
    public static bool TryKey(StylingFeatureValueSwapper swapper, out string areaKey, out int staticId)
    {
        areaKey = null;
        staticId = 0;
        if (swapper == null || swapper.StreamedItem is not StaticStreamedItem item || !WorldActionService.TryGetArea(swapper.gameObject, out areaKey, out _))
        {
            return false;
        }

        staticId = item.StaticID;
        return true;
    }

    /// <summary>The loaded surface with that static item ID in that area here, else null.</summary>
    public static StylingFeatureValueSwapper Find(string areaKey, int staticId)
    {
        if (!Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) || streaming?.m_Scenes == null || areaKey == null ||
            !streaming.m_Scenes.TryGetValue(areaKey, out StreamingScene scene) || scene?.StreamedScene == null)
        {
            return null;
        }

        foreach (StaticStreamedItem item in scene.StreamedScene.GetStaticItems())
        {
            if (item != null && item.StaticID == staticId)
            {
                StylingFeatureValueSwapper swapper = item.GetComponent<StylingFeatureValueSwapper>();
                if (swapper != null)
                {
                    return swapper;
                }
            }
        }

        return null;
    }

    /// <summary>Every surface of the loaded home: the decoration areas' swappers (the rooms and the exterior).</summary>
    public static List<StylingFeatureValueSwapper> LoadedSurfaces()
    {
        HashSet<StylingFeatureValueSwapper> found = new HashSet<StylingFeatureValueSwapper>();
        if (Singleton<HomeDecorSceneLayout>.TryGetInstance(out HomeDecorSceneLayout layout) && layout?.Areas != null)
        {
            foreach (DecorationAreaContents area in layout.Areas)
            {
                if (area?.Swappers == null)
                {
                    continue;
                }

                foreach (StylingFeatureValueSwapper swapper in area.Swappers)
                {
                    if (swapper != null)
                    {
                        found.Add(swapper);
                    }
                }
            }
        }

        foreach (StylingFeatureValueSwapper swapper in Object.FindObjectsOfType<StylingFeatureValueSwapper>())
        {
            found.Add(swapper);
        }

        return found.ToList();
    }

    /// <summary>The surface's saved prefab and colour style for a category (its first feature of that category), or false if it has none.</summary>
    public static bool TryGetSaved(StylingFeatureValueSwapper swapper, Category category, out ItemType prefab, out ItemType colour)
    {
        prefab = null;
        colour = null;
        StylingFeatureValueSwapper.FeatureValueData data = swapper?.FeatureValueDatas?.FirstOrDefault(d => d != null && d.StyleCategory == category);
        if (data == null)
        {
            return false;
        }

        prefab = data.SavedPrefabStyle;
        colour = data.SavedColourStyle;
        return true;
    }

    public static string RoomOf(StylingFeatureValueSwapper swapper)
    {
        HomeDecorAreaAttributes attributes = swapper?.AssociatedDecorationArea != null ? swapper.AssociatedDecorationArea.AreaAttributes : null;
        return attributes != null ? attributes.AreaIdentifier ?? attributes.name : "";
    }

    // ------------------------------------------------------------------ this player's commit

    /// <summary>What a commit is about to change: each surface's style before it, and the universal style before it.</summary>
    public sealed class Commit
    {
        public bool Everywhere;
        public bool EntireRoom;

        /// <summary>The game's set-up as its player opens the styling screen (<see cref="BeforeSetup"/>), not a commit.</summary>
        public bool Setup;

        public Category Category;

        /// <summary>The set-up's surfaces, in the order of <see cref="Before"/>.</summary>
        public readonly List<StylingFeatureValueSwapper> Swappers = new List<StylingFeatureValueSwapper>();
        public readonly List<(string Area, int StaticId, ItemType Prefab, ItemType Colour)> Before = new List<(string, int, ItemType, ItemType)>();
        public bool HadUniversal;
        public ItemType UniversalPrefab;
        public ItemType UniversalColour;
    }

    private static Commit s_Open;

    /// <summary>Prefix of <c>ApplyStyleLocally</c> and <c>ApplyStyleEverywhere</c>: notes the state the commit will change. Null when nothing is to be told.</summary>
    public static Commit BeforeCommit(StylingManager manager, bool entireRoom, bool everywhere)
    {
        if (Applying || s_Open != null || manager == null || manager.m_CurrentSwapper == null || manager.m_CurrentCategory == null || !WorldActionService.InSharedWorld)
        {
            return null;
        }

        if (everywhere && Singleton<DecorationAreaManager>.Instance.AreaProgressionData == null)
        {
            return null; // the game changes nothing
        }

        Commit commit = new Commit { Everywhere = everywhere, EntireRoom = entireRoom || everywhere, Category = manager.m_CurrentCategory };
        foreach (StylingFeatureValueSwapper swapper in Touched(manager, commit))
        {
            if (TryKey(swapper, out string area, out int staticId) && TryGetSaved(swapper, commit.Category, out ItemType prefab, out ItemType colour))
            {
                commit.Before.Add((area, staticId, prefab, colour));
            }
        }

        if (manager.m_UniversalStyles != null && manager.m_UniversalStyles.TryGetValue(commit.Category, out StyleItems universal) && universal != null)
        {
            commit.HadUniversal = true;
            commit.UniversalPrefab = universal.PrefabStyleItem;
            commit.UniversalColour = universal.ColourStyleItem;
        }

        if (everywhere)
        {
            s_Open = commit; // the game's ApplyStyleEverywhere runs ApplyStyleLocally first: that one is part of this commit
        }

        return commit;
    }

    /// <summary>The surfaces a commit saves, as the game's own code picks them.</summary>
    private static List<StylingFeatureValueSwapper> Touched(StylingManager manager, Commit commit)
    {
        List<StylingFeatureValueSwapper> touched = new List<StylingFeatureValueSwapper> { manager.m_CurrentSwapper };
        if (commit.EntireRoom && manager.m_RoomSwappersOfSameCategory != null)
        {
            touched.AddRange(manager.m_RoomSwappersOfSameCategory.Where(s => s != null && !touched.Contains(s)));
        }

        if (commit.Everywhere && Singleton<DecorationAreaManager>.Instance.AreaProgressionData is List<DecorationAreaProgressionData> progression)
        {
            foreach (DecorationAreaProgressionData area in progression)
            {
                if (area == null || area.AreaContents == null || !area.Unlocked || (manager.m_CurrentArea != null && area.AreaAttributes == manager.m_CurrentArea.AreaAttributes))
                {
                    continue;
                }

                touched.AddRange(area.AreaContents.Swappers.Where(s => s != null && s.FeatureHasCategory(commit.Category) && !touched.Contains(s)));
            }
        }

        return touched;
    }

    /// <summary>Finalizer of <c>ApplyStyleEverywhere</c>: the commit is over, whatever happened.</summary>
    public static void EndEverywhere(Commit commit)
    {
        if (commit != null && s_Open == commit)
        {
            s_Open = null;
        }
    }

    /// <summary>Postfix of the commit: tells the host (announced on the host, asked of it on a client).</summary>
    public static void AfterCommit(StylingManager manager, Commit commit)
    {
        if (commit == null || manager == null || !WorldActionService.InSharedWorld)
        {
            return;
        }

        StylingFeatureValueSwapper current = manager.m_CurrentSwapper;
        StyleChange change = new StyleChange
        {
            Category = commit.Category.name,
            Prefab = IdOf(current?.GetSavedPrefabStyle()),
            Colour = IdOf(current?.GetSavedColourStyle()),
            Everywhere = commit.Everywhere,
            Room = RoomOf(current),
        };

        bool hasUniversal = manager.m_UniversalStyles != null && manager.m_UniversalStyles.TryGetValue(commit.Category, out StyleItems universal) && universal != null;
        change.Universal = hasUniversal ? StyleChange.UniversalChange.Set : StyleChange.UniversalChange.Removed;
        AddSurfaces(change, Touched(manager, commit), commit.Category);
        Send(change, commit);
    }

    /// <summary>
    /// Prefix of <c>SetupPrefabAndColourStyles</c>, which the game runs as its player opens the styling screen on a surface:
    /// it gives the category's surfaces in the room the universal style, or the touched surface's, and saves it. Notes their
    /// styles before.
    /// </summary>
    public static Commit BeforeSetup(StylingManager manager)
    {
        if (Applying || s_Open != null || manager?.m_CurrentCategory == null || manager.m_CurrentCategoryFeatures == null || !WorldActionService.InSharedWorld)
        {
            return null;
        }

        Commit commit = new Commit { Category = manager.m_CurrentCategory, Setup = true };
        foreach (StylingFeatureValueSwapper swapper in manager.m_CurrentCategoryFeatures)
        {
            if (swapper != null && TryKey(swapper, out string area, out int staticId) && TryGetSaved(swapper, commit.Category, out ItemType prefab, out ItemType colour))
            {
                commit.Before.Add((area, staticId, prefab, colour));
                commit.Swappers.Add(swapper);
            }
        }

        return commit;
    }

    /// <summary>Postfix of <c>SetupPrefabAndColourStyles</c>: the surfaces whose saved style it changed (usually none) are a change like a commit's.</summary>
    public static void AfterSetup(StylingManager manager, Commit commit)
    {
        if (commit == null || manager == null || !WorldActionService.InSharedWorld)
        {
            return;
        }

        List<StylingFeatureValueSwapper> changed = new List<StylingFeatureValueSwapper>();
        for (int i = 0; i < commit.Swappers.Count; i++)
        {
            StylingFeatureValueSwapper swapper = commit.Swappers[i];
            if (TryGetSaved(swapper, commit.Category, out ItemType prefab, out ItemType colour) && (prefab != commit.Before[i].Prefab || colour != commit.Before[i].Colour))
            {
                changed.Add(swapper);
            }
        }

        if (changed.Count == 0)
        {
            return;
        }

        TryGetSaved(changed[0], commit.Category, out ItemType newPrefab, out ItemType newColour);
        StyleChange change = new StyleChange
        {
            Category = commit.Category.name,
            Prefab = IdOf(newPrefab),
            Colour = IdOf(newColour),
            Universal = StyleChange.UniversalChange.Unchanged,
            Room = RoomOf(changed[0]),
        };

        AddSurfaces(change, changed, commit.Category);
        Debug.Log($"[Styling] Opening the styling screen re-saved {changed.Count} surface(s) here: {change}.");
        Send(change, commit);
    }

    private static void AddSurfaces(StyleChange change, IEnumerable<StylingFeatureValueSwapper> swappers, Category category)
    {
        foreach (StylingFeatureValueSwapper swapper in swappers)
        {
            if (TryKey(swapper, out string area, out int staticId) && TryGetSaved(swapper, category, out ItemType prefab, out ItemType colour))
            {
                change.Surfaces.Add(new StyleChange.Surface { Area = area, StaticId = staticId, Prefab = IdOf(prefab), Colour = IdOf(colour) });
            }
        }
    }

    private static void Send(StyleChange change, Commit commit)
    {
        CommitsHere++;
        byte[] data = change.Serialize();
        string home = HomeRules.TagHouse();
        if (WorldActionService.IsAuthorityFor("", home))
        {
            StylingHandler.AnnouncedHere++;
            LastChange = $"{change}: styled here ({(WorldActionService.LocalIsHost || !WorldActionService.InSharedWorld ? "the host" : "this game decides the home")})";
            WorldActionService.Announce(WorldActionKind.Styling, "", AreaName, StylingHandler.NextTarget(), data, home: home);
            return;
        }

        if (WorldActionService.Request(WorldActionKind.Styling, "", AreaName, StylingHandler.NextTarget(), data, commit, home))
        {
            StylingHandler.Requested++;
            LastChange = $"{change}: styled here, told the host";
            Debug.Log($"[Styling] {LastChange}.");
        }
    }

    // ------------------------------------------------------------------ every game

    /// <summary>
    /// Repeats a change with the game's own calls on every surface of it this game has loaded (and, for "everywhere", every
    /// surface of the category in its loaded unlocked rooms), then the universal style. Returns the surfaces it changed.
    /// </summary>
    public static int Apply(StyleChange change, out int notLoaded)
    {
        notLoaded = 0;
        StylingManager manager = Manager;
        Category category = FindCategory(change.Category);
        if (manager == null || category == null)
        {
            Debug.LogWarning($"[Styling] {change}: no such style category here; not applied.");
            return 0;
        }

        ItemType prefab = FindStyle(change.Prefab);
        ItemType colour = FindStyle(change.Colour);
        List<StylingFeatureValueSwapper> changed = new List<StylingFeatureValueSwapper>();
        HashSet<StylingFeatureValueSwapper> seen = new HashSet<StylingFeatureValueSwapper>();
        Category currentCategory = manager.m_CurrentCategory;
        StyleCategoryOptions currentOptions = manager.m_CurrentCategoryOptions;
        Applying = true;
        try
        {
            // The game's calls for a surface (ApplyColourStyle, SavePrefabChanges, SetColourChanges) act on the manager's
            // current category: the change's, for the call
            manager.m_CurrentCategory = category;
            manager.m_CurrentCategoryOptions = OptionsOf(category) ?? currentOptions;
            foreach (StyleChange.Surface surface in change.Surfaces)
            {
                StylingFeatureValueSwapper swapper = Find(surface.Area, surface.StaticId);
                if (swapper == null)
                {
                    notLoaded++;
                    continue;
                }

                seen.Add(swapper);
                if (StyleSurface(swapper, category, prefab, colour, FindStyle(surface.Prefab), FindStyle(surface.Colour)))
                {
                    changed.Add(swapper);
                }
            }

            if (change.Everywhere && Singleton<DecorationAreaManager>.Instance.AreaProgressionData is List<DecorationAreaProgressionData> progression)
            {
                foreach (DecorationAreaProgressionData area in progression)
                {
                    if (area?.AreaContents == null || !area.Unlocked)
                    {
                        continue;
                    }

                    foreach (StylingFeatureValueSwapper swapper in area.AreaContents.Swappers.ToList())
                    {
                        if (swapper != null && swapper.FeatureHasCategory(category) && seen.Add(swapper) && StyleSurface(swapper, category, prefab, colour, prefab, colour))
                        {
                            changed.Add(swapper);
                        }
                    }
                }
            }

            if (manager.m_UniversalStyles == null)
            {
                manager.m_UniversalStyles = new Dictionary<Category, StyleItems>();
            }

            if (change.Universal == StyleChange.UniversalChange.Set && prefab != null && colour != null)
            {
                if (!manager.m_UniversalStyles.TryGetValue(category, out StyleItems universal) || universal == null)
                {
                    universal = new StyleItems();
                    manager.m_UniversalStyles[category] = universal;
                }

                universal.SetPrefabStyleItem(prefab);
                universal.SetColourStyleItem(colour);
            }
            else if (change.Universal == StyleChange.UniversalChange.Removed)
            {
                manager.m_UniversalStyles.Remove(category);
            }
        }
        finally
        {
            manager.m_CurrentCategory = currentCategory;
            manager.m_CurrentCategoryOptions = currentOptions;
            Applying = false;
        }

        SurfacesNotLoaded += notLoaded;
        if (changed.Count > 0)
        {
            RefreshPageIfShowing(manager, changed);
        }

        return changed.Count;
    }

    /// <summary>
    /// One surface, as the game's commit styles the room's other surfaces: <c>ApplyPrefabStyle</c>, <c>ApplyColourStyle</c>,
    /// <c>SavePrefabChanges</c>, <c>SetColourChanges</c>. Skipped when its saved style is already the change's (this game made
    /// it, or applied it before): a preview of this game's own player on it stays.
    /// </summary>
    private static bool StyleSurface(StylingFeatureValueSwapper swapper, Category category, ItemType prefab, ItemType colour, ItemType expectedPrefab, ItemType expectedColour)
    {
        if (TryGetSaved(swapper, category, out ItemType savedPrefab, out ItemType savedColour) && savedPrefab == (expectedPrefab ?? prefab) &&
            savedColour == (expectedColour ?? colour) && AllFeaturesSaved(swapper, category))
        {
            SurfacesAlready++;
            return false;
        }

        swapper.Init();
        if (prefab != null)
        {
            swapper.ApplyPrefabStyle(prefab, category);
        }

        if (colour != null)
        {
            swapper.ApplyColourStyle(colour);
        }

        swapper.SavePrefabChanges();
        swapper.SetColourChanges();
        SurfacesStyled++;
        return true;
    }

    // Every feature of the category in the surface has the same saved style as its first (a surface the commit styled)
    private static bool AllFeaturesSaved(StylingFeatureValueSwapper swapper, Category category)
    {
        StylingFeatureValueSwapper.FeatureValueData first = null;
        foreach (StylingFeatureValueSwapper.FeatureValueData data in swapper.FeatureValueDatas)
        {
            if (data == null || data.StyleCategory != category)
            {
                continue;
            }

            if (first == null)
            {
                first = data;
            }
            else if (data.SavedPrefabStyle != first.SavedPrefabStyle || data.SavedColourStyle != first.SavedColourStyle)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// This game's player is on the styling screen for one of the surfaces just changed: its page shows the new saved style
    /// (the game's own refresh of the options, as when switching between shapes and colours).
    /// </summary>
    private static void RefreshPageIfShowing(StylingManager manager, List<StylingFeatureValueSwapper> changed)
    {
        try
        {
            if (manager.m_CurrentSwapper == null || (!changed.Contains(manager.m_CurrentSwapper) && !changed.Any(s => manager.m_CurrentCategoryFeatures.Contains(s))))
            {
                return;
            }

            DecorationStylingPage page = Object.FindObjectOfType<DecorationStylingPage>();
            if (page == null || !page.isActiveAndEnabled || manager.CurrentFeature == null || manager.CurrentFeatureData == null)
            {
                return;
            }

            page.SetupOptions();
            PagesRefreshed++;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Styling] Refreshing the styling page: " + e.Message);
        }
    }

    /// <summary>A refused (or unanswered) commit: its surfaces go back to their style before it, if they still have the commit's.</summary>
    public static int Revert(Commit commit, StyleChange change)
    {
        StylingManager manager = Manager;
        if (commit == null || change == null || manager == null)
        {
            return 0;
        }

        int reverted = 0;
        foreach ((string area, int staticId, ItemType prefab, ItemType colour) in commit.Before)
        {
            StylingFeatureValueSwapper swapper = Find(area, staticId);
            StyleChange.Surface done = change.Surfaces.FirstOrDefault(s => s.Area == area && s.StaticId == staticId);
            if (swapper == null || done == null || !TryGetSaved(swapper, commit.Category, out ItemType nowPrefab, out ItemType nowColour) ||
                IdOf(nowPrefab) != done.Prefab || IdOf(nowColour) != done.Colour)
            {
                continue; // gone, or changed again since
            }

            StyleChange one = new StyleChange { Category = commit.Category.name, Prefab = IdOf(prefab), Colour = IdOf(colour) };
            one.Surfaces.Add(new StyleChange.Surface { Area = area, StaticId = staticId, Prefab = IdOf(prefab), Colour = IdOf(colour) });
            reverted += Apply(one, out _);
        }

        if (manager.m_UniversalStyles != null && change.Universal != StyleChange.UniversalChange.Unchanged)
        {
            if (commit.HadUniversal && commit.UniversalPrefab != null && commit.UniversalColour != null)
            {
                StyleItems items = new StyleItems();
                items.SetPrefabStyleItem(commit.UniversalPrefab);
                items.SetColourStyleItem(commit.UniversalColour);
                manager.m_UniversalStyles[commit.Category] = items;
            }
            else
            {
                manager.m_UniversalStyles.Remove(commit.Category);
            }
        }

        return reverted;
    }

    // ------------------------------------------------------------------ the host's check

    /// <summary>Null when the change can be made in the host's world, else why not.</summary>
    public static string Check(StyleChange change, out string reasonCode)
    {
        reasonCode = WorldAction.Reasons.NotAllowed;
        Category category = FindCategory(change.Category);
        StyleCategoryOptions options = category != null ? OptionsOf(category) : null;
        if (options == null)
        {
            return $"no style category {change.Category}";
        }

        ItemType prefab = FindStyle(change.Prefab);
        if (!string.IsNullOrEmpty(change.Prefab) && (prefab == null || !options.CheckIsPrefabStylingItem(prefab)))
        {
            return $"{StyleName(change.Prefab)} is not a {category.name} shape";
        }

        ItemType colour = FindStyle(change.Colour);
        if (!string.IsNullOrEmpty(change.Colour) && (colour == null || !options.CheckIsColourStylingItem(colour)))
        {
            return $"{StyleName(change.Colour)} is not a {category.name} colour";
        }

        if (prefab != null && options.PrefabStyles.FirstOrDefault(s => s.StyleItemMatches(prefab)) is StyleValues prefabValues && !prefabValues.Available)
        {
            return $"{prefab.name} is not available";
        }

        if (colour != null && options.ColourStyles.FirstOrDefault(s => s.StyleItemMatches(colour)) is ColourStyleValues colourValues && !colourValues.Available)
        {
            return $"{colour.name} is not available";
        }

        if (!string.IsNullOrEmpty(change.Room) && Singleton<DecorationAreaManager>.Instance.AreaProgressionData is List<DecorationAreaProgressionData> progression)
        {
            DecorationAreaProgressionData room = progression.FirstOrDefault(a => a != null && (a.AreaID == change.Room || (a.AreaAttributes != null && a.AreaAttributes.AreaIdentifier == change.Room)));
            if (room != null && !room.Unlocked)
            {
                return $"the room {change.Room} is not unlocked in the host's world";
            }
        }

        reasonCode = null;
        return null;
    }

    // ------------------------------------------------------------------ for the tools

    /// <summary>A surface's line for the fingerprint: area, static ID and every category's saved styles.</summary>
    public static string Line(StylingFeatureValueSwapper swapper)
    {
        if (!TryKey(swapper, out string area, out int staticId))
        {
            return null;
        }

        IEnumerable<string> categories = swapper.FeatureValueDatas.Where(d => d?.StyleCategory != null)
            .Select((d, i) => $"{i}:{d.StyleCategory.name}={IdOf(d.SavedPrefabStyle)}/{IdOf(d.SavedColourStyle)}/{IdOf(d.LinkedFeaturePrefabStyle)}");
        return $"{area}#{staticId} " + string.Join(" ", categories);
    }

    public static string UniversalLine()
    {
        StylingManager manager = Manager;
        if (manager?.m_UniversalStyles == null)
        {
            return "";
        }

        return string.Join(" ", manager.m_UniversalStyles.Where(p => p.Key != null && p.Value != null).OrderBy(p => p.Key.name, StringComparer.Ordinal)
            .Select(p => $"{p.Key.name}={IdOf(p.Value.PrefabStyleItem)}/{IdOf(p.Value.ColourStyleItem)}"));
    }

    public static string Fingerprint(IEnumerable<string> lines)
    {
        using SHA1 sha = SHA1.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return BitConverter.ToString(hash, 0, 6).Replace("-", "").ToLowerInvariant();
    }
}

/// <summary>
/// A styling change (backlog A-12, <see cref="WorldActionKind.Styling"/>): a global world action the host orders. The
/// player's own game has already committed it with the game's code (a style takes nothing from anyone); the host's is
/// announced, a client's is asked of the host, which checks it and makes it in its world. Every game repeats it on the
/// surfaces it has loaded, in the host's order, so the last decided is what everyone shows. A refusal puts the requester's
/// surfaces back. Data: a <see cref="StyleChange"/>.
/// </summary>
public sealed class StylingHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.Styling;

    public static int Requested { get; internal set; }
    public static int AnnouncedHere { get; internal set; }
    public static int GrantedHere { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int Reverted { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int AppliedFromOthers { get; private set; }

    private static ulong s_NextTarget;

    /// <summary>Each commit's own number (<see cref="WorldAction.Target"/>): a player can commit again before the last answer.</summary>
    public static ulong NextTarget() => ++s_NextTarget;

    public string Validate(WorldAction action, out string reasonCode)
    {
        return StylingSync.Check(StyleChange.Deserialize(action.Data), out reasonCode);
    }

    public byte[] Apply(WorldAction request)
    {
        StyleChange change = StyleChange.Deserialize(request.Data);
        int styled = StylingSync.Apply(change, out int notLoaded);
        DecidedForOthers++;
        StylingSync.LastChange = $"{change} for {request.RequesterName}: {styled} surface(s) styled here" + (notLoaded > 0 ? $", {notLoaded} not loaded" : "");
        Debug.Log($"[Styling] {StylingSync.LastChange}.");
        return request.Data;
    }

    public void ApplyResult(WorldAction result)
    {
        StyleChange change = StyleChange.Deserialize(result.Data);
        int styled = StylingSync.Apply(change, out int notLoaded);
        bool fromOther = result.DoneByActor != WorldActionService.LocalActorNumber && result.RequesterActor != WorldActionService.LocalActorNumber;
        if (fromOther)
        {
            AppliedFromOthers++;
            string who = result.IsAuthorityOwn ? result.DoneByName : result.RequesterName;
            StylingSync.LastChange = $"{who} styled {change}: {styled} surface(s) styled here" + (notLoaded > 0 ? $", {notLoaded} not loaded" : "");
            Debug.Log($"[Styling] Applied here: {StylingSync.LastChange}.");
        }
        else if (styled > 0)
        {
            // This game's own change, with another one decided between it and its answer: put back in the host's order
            Debug.Log($"[Styling] {change}: styled {styled} surface(s) again here, in the host's order.");
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        GrantedHere++;
        StylingSync.LastChange = $"{StyleChange.Deserialize(result.Data)}: decided by {result.DoneByName}";
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        RefusedHere++;
        StyleChange change = StyleChange.Deserialize(refusal.Data);
        StylingSync.LastRefusal = $"{change}: {refusal.ReasonCode} ({refusal.Reason}" + (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        int back = StylingSync.Revert(requestContext as StylingSync.Commit, change);
        Reverted += back;
        Debug.Log($"[Styling] This player's styling was refused: {StylingSync.LastRefusal}; {back} surface(s) put back.");
    }
}
