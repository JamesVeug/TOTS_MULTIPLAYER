using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Decoration;
using TotS.Items;
using TotS.Styling;
using TotS.UI;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>The home's styling (A-12): every loaded surface's saved styles with fingerprints, the status's <c>worldActions.styling</c>, and a timed commit.</summary>
internal static partial class ControlTools
{
    private sealed class TestStyle
    {
        public string Surface;
        public string Category;
        public string Style;
        public string Scope;
        public long FiresAtMs;
        public long FiredAtMs;
        public string Outcome = "scheduled";
    }

    private static readonly List<TestStyle> s_TestStyles = new List<TestStyle>();

    private static void RegisterStyling(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "styling",
            "The home's styling (A-12): every loaded styled surface (StylingFeatureValueSwapper: walls, floors, ceilings, frames, the " +
            "exterior's parts) with its area, static item ID, room and whether the room is unlocked, and each style category's saved " +
            "prefab (shape) and colour style (and the applied one while a preview differs); the universal styles (\"apply everywhere\"); " +
            "a fingerprint of all of it and one per area (equal on two games = the same styling). room / category: only surfaces of " +
            "that room / with that category (part of the name). options: also each category's shapes and colours with whether they " +
            "are available. Read only.",
            (Func<string, string>)StylingTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"room\": {\"type\": \"string\", \"description\": \"Only surfaces of this room (part of its identifier).\"}, " +
            "\"category\": {\"type\": \"string\", \"description\": \"Only surfaces with this style category (part of its name).\"}, " +
            "\"options\": {\"type\": \"boolean\", \"description\": \"Also list each category's styles.\"}}}",
            readOnly: true);

        Add(addTool, "test_style",
            "TEST AID (A-12): style a surface as the styling screen would, without the screen: the game's own StylingManager set-up for " +
            "the surface (as touching it and pressing Style does), the style previewed (StylingOptionSelected) and committed: scope " +
            "here = Apply here (ApplyStyleLocally: the whole room for a category not styled item by item), room = apply to the room, " +
            "everywhere = Apply everywhere (ApplyStyleEverywhere). Now or at a set wall-clock moment, so two games can style the same " +
            "surface at once. In a shared world the host orders every change; multiplayer_status worldActions.styling shows the " +
            "round. The surface: surface (\"<area key or name>#<static ID>\" from multiplayer_styling), else the first loaded surface " +
            "with the category in an unlocked room (room narrows it). Refused while this game's player is on the styling screen. " +
            "Answers at once.",
            (Func<string, string>)TestStyleTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"category\": {\"type\": \"string\", \"description\": \"The style category (part of its name, e.g. Wall, Floor).\"}, " +
            "\"style\": {\"type\": \"string\", \"description\": \"A shape or colour style of that category (part of its item name).\"}, " +
            "\"surface\": {\"type\": \"string\", \"description\": \"<area key or name>#<static ID>, from multiplayer_styling.\"}, " +
            "\"room\": {\"type\": \"string\", \"description\": \"The room (part of its identifier) when surface is not given.\"}, " +
            "\"scope\": {\"type\": \"string\", \"enum\": [\"here\", \"room\", \"everywhere\"], \"description\": \"Default here.\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when at is not given).\"}}, \"required\": [\"category\", \"style\"]}");
    }

    /// <summary>Home styling (A-12), for multiplayer_status worldActions.</summary>
    private static object StylingReport() => new
    {
        commitsHere = StylingSync.CommitsHere,
        requested = StylingHandler.Requested,
        granted = StylingHandler.GrantedHere,
        refused = StylingHandler.RefusedHere,
        surfacesPutBack = StylingHandler.Reverted,
        announcedAsHost = StylingHandler.AnnouncedHere,
        decidedForOthers = StylingHandler.DecidedForOthers,
        appliedFromOthers = StylingHandler.AppliedFromOthers,
        surfacesStyled = StylingSync.SurfacesStyled,
        surfacesAlreadyStyled = StylingSync.SurfacesAlready,
        surfacesNotLoaded = StylingSync.SurfacesNotLoaded,
        stylingPagesRefreshed = StylingSync.PagesRefreshed,
        lastChange = StylingSync.LastChange,
        lastRefusal = StylingSync.LastRefusal,
        testStyles = s_TestStyles.Select(t => new { t.Surface, t.Category, t.Style, t.Scope, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, outcome = t.Outcome }).ToList(),
    };

    private static string SurfaceName(StylingFeatureValueSwapper swapper)
    {
        return StylingSync.TryKey(swapper, out string area, out int staticId) && WorldActionService.TryGetArea(swapper.gameObject, out _, out string name)
            ? $"{name}#{staticId}"
            : swapper != null ? swapper.name : "?";
    }

    private static bool RoomUnlocked(StylingFeatureValueSwapper swapper)
    {
        return swapper?.AssociatedDecorationArea != null && swapper.AssociatedDecorationArea.IsUnlocked;
    }

    private static string StylingTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (!Singleton<StylingManager>.TryGetInstance(out StylingManager manager) || manager == null)
        {
            throw new InvalidOperationException("no world loaded (no StylingManager)");
        }

        string room = Simplify(Str(args, "room"));
        string category = Simplify(Str(args, "category"));
        List<StylingFeatureValueSwapper> all = StylingSync.LoadedSurfaces().Where(s => StylingSync.TryKey(s, out _, out _)).ToList();
        List<(StylingFeatureValueSwapper Swapper, string Area, string Line)> lines = all
            .Select(s => (s, WorldActionService.TryGetArea(s.gameObject, out _, out string name) ? name : "?", StylingSync.Line(s)))
            .Where(t => t.Item3 != null).OrderBy(t => t.Item3, StringComparer.Ordinal).ToList();
        string universal = StylingSync.UniversalLine();

        var surfaces = lines
            .Where(t => (room.Length == 0 || Simplify(StylingSync.RoomOf(t.Swapper)).Contains(room)) &&
                        (category.Length == 0 || t.Swapper.FeatureValueDatas.Any(d => d?.StyleCategory != null && Simplify(d.StyleCategory.name).Contains(category))))
            .Select(t => new
            {
                surface = SurfaceName(t.Swapper),
                name = t.Swapper.name,
                room = StylingSync.RoomOf(t.Swapper),
                unlocked = RoomUnlocked(t.Swapper),
                styles = t.Swapper.FeatureValueDatas.Where(d => d?.StyleCategory != null).Select(d => new
                {
                    category = d.StyleCategory.name,
                    prefab = StylingSync.NameOf(d.SavedPrefabStyle),
                    colour = StylingSync.NameOf(d.SavedColourStyle),
                    linked = d.LinkedFeaturePrefabStyle != null ? d.LinkedFeaturePrefabStyle.name : null,
                    // A preview this game's player has not applied
                    previewing = d.AppliedPrefabStyle != d.SavedPrefabStyle || d.AppliedColourStyle != d.SavedColourStyle
                        ? $"{StylingSync.NameOf(d.AppliedPrefabStyle)} / {StylingSync.NameOf(d.AppliedColourStyle)}"
                        : null,
                }).ToList(),
            }).ToList();

        object options = null;
        if (Bool(args, "options"))
        {
            options = manager.CategoryOptions.Where(o => o?.Category != null && (category.Length == 0 || Simplify(o.Category.name).Contains(category))).Select(o => new
            {
                category = o.Category.name,
                individually = o.StyleIndividualItems,
                exterior = o.ExteriorStylingCategory,
                initial = $"{StylingSync.NameOf(o.InitialPrefabStyleItem)} / {StylingSync.NameOf(o.InitialColourStyleItem)}",
                shapes = o.PrefabStyles.Where(v => v?.StyleItem != null).Select(v => new { style = v.StyleItem.name, available = v.Available }).ToList(),
                colours = o.ColourStyles.Where(v => v?.StyleItem != null).Select(v => new { style = v.StyleItem.name, available = v.Available, forShape = v.LinkedPrefabStyleItem != null ? v.LinkedPrefabStyleItem.name : null }).ToList(),
            }).ToList();
        }

        return Json(new
        {
            fingerprint = StylingSync.Fingerprint(lines.Select(t => t.Line).Append("universal " + universal)),
            areas = lines.GroupBy(t => t.Area).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => new { surfaces = g.Count(), fingerprint = StylingSync.Fingerprint(g.Select(t => t.Line)) }),
            universal = manager.m_UniversalStyles?.Where(p => p.Key != null && p.Value != null)
                .ToDictionary(p => p.Key.name, p => $"{StylingSync.NameOf(p.Value.PrefabStyleItem)} / {StylingSync.NameOf(p.Value.ColourStyleItem)}"),
            stylingScreenOpen = StylingPageOpen(),
            count = surfaces.Count,
            surfaces,
            options,
        });
    }

    private static bool StylingPageOpen()
    {
        DecorationStylingPage page = Object.FindObjectOfType<DecorationStylingPage>();
        return page != null && page.isActiveAndEnabled;
    }

    private static string TestStyleTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string category = Str(args, "category") ?? throw new ArgumentException("give category: the style category (e.g. Wall)");
        string style = Str(args, "style") ?? throw new ArgumentException("give style: a shape or colour style of that category");
        string scope = (Str(args, "scope") ?? "here").ToLowerInvariant();
        if (scope != "here" && scope != "room" && scope != "everywhere")
        {
            throw new ArgumentException("scope: here, room or everywhere");
        }

        if (!Singleton<StylingManager>.TryGetInstance(out StylingManager manager) || manager == null)
        {
            throw new InvalidOperationException("no world loaded (no StylingManager)");
        }

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestStyle test = new TestStyle
        {
            Surface = Str(args, "surface") ?? (Str(args, "room") is string room ? "room " + room : ""),
            Category = category,
            Style = style,
            Scope = scope,
            FiresAtMs = firesAt,
        };

        s_TestStyles.Add(test);
        if (s_TestStyles.Count > 10)
        {
            s_TestStyles.RemoveAt(0);
        }

        RunTestStyle(test, Str(args, "surface"), Str(args, "room")).Forget();
        return Json(new { scheduled = new { test.Surface, test.Category, test.Style, test.Scope }, firesAtMs = firesAt, inMs = firesAt - nowMs });
    }

    private static async UniTaskVoid RunTestStyle(TestStyle test, string surfaceArg, string roomArg)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= test.FiresAtMs);
        test.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            test.Outcome = StyleNow(surfaceArg, roomArg, test.Category, test.Style, test.Scope);
        }
        catch (Exception e)
        {
            test.Outcome = "failed: " + e.Message;
        }
    }

    /// <summary>The styling screen's commit for one surface, with the game's own calls (what touching it, Style, a pick and Apply run).</summary>
    private static string StyleNow(string surfaceArg, string roomArg, string categoryArg, string styleArg, string scope)
    {
        if (!Singleton<StylingManager>.TryGetInstance(out StylingManager manager) || manager == null)
        {
            return "no world loaded";
        }

        if (StylingPageOpen())
        {
            return "refused: this game's player is on the styling screen";
        }

        string categoryMatch = Simplify(categoryArg);
        Category category = manager.StylingCategories.FirstOrDefault(c => c != null && Simplify(c.name) == categoryMatch) ??
                            manager.StylingCategories.FirstOrDefault(c => c != null && Simplify(c.name).Contains(categoryMatch));
        if (category == null)
        {
            return $"no style category {categoryArg}: " + string.Join(", ", manager.StylingCategories.Where(c => c != null).Select(c => c.name));
        }

        StylingFeatureValueSwapper swapper;
        List<StylingFeatureValueSwapper> loaded = StylingSync.LoadedSurfaces();
        if (!string.IsNullOrWhiteSpace(surfaceArg))
        {
            swapper = loaded.FirstOrDefault(s => string.Equals(SurfaceName(s), surfaceArg, StringComparison.OrdinalIgnoreCase) ||
                                                 (StylingSync.TryKey(s, out string key, out int id) && string.Equals($"{key}#{id}", surfaceArg, StringComparison.OrdinalIgnoreCase)));
        }
        else
        {
            string room = Simplify(roomArg);
            swapper = loaded.Where(s => s.FeatureHasCategory(category) && RoomUnlocked(s) && (room.Length == 0 || Simplify(StylingSync.RoomOf(s)).Contains(room)))
                .OrderBy(SurfaceName, StringComparer.Ordinal).FirstOrDefault();
        }

        if (swapper == null)
        {
            return $"no loaded surface {(surfaceArg ?? (roomArg != null ? "in room " + roomArg : ""))} with {category.name}";
        }

        StylingFeatureValueSwapper.FeatureValueData data = swapper.FeatureValueDatas.FirstOrDefault(d => d != null && d.StyleCategory == category);
        StylingFeature feature = data?.StylingFeatures?.FirstOrDefault(f => f != null);
        if (feature == null)
        {
            return $"{SurfaceName(swapper)} has no {category.name} feature";
        }

        if (!RoomUnlocked(swapper))
        {
            return $"{SurfaceName(swapper)}'s room ({StylingSync.RoomOf(swapper)}) is not unlocked";
        }

        // ActivateStylingState's set-up, without the decorate state and camera
        manager.m_CurrentFeature = feature;
        manager.m_CurrentSwapper = swapper;
        swapper.SetCurrentDataWithSelectedFeature(feature);
        manager.m_RoomSwappersOfSameCategory.Clear();
        if (swapper.GetSavedPrefabStyle() == null)
        {
            swapper.SetupStyling();
        }

        if (Singleton<HomeDecorSceneLayout>.TryGetInstance(out HomeDecorSceneLayout layout) && layout?.Areas != null)
        {
            foreach (DecorationAreaContents area in layout.Areas)
            {
                foreach (StylingFeatureValueSwapper each in area.Swappers)
                {
                    each.Init();
                }
            }
        }

        manager.m_CurrentArea = swapper.AssociatedDecorationArea;
        if (!manager.SetCurrentCategoryOptions() || manager.m_CurrentCategory != category)
        {
            return $"could not select {category.name} on {SurfaceName(swapper)}";
        }

        manager.m_CurrentFeatureData = swapper.GetFeatureValueDataByStylingFeature(feature);
        if (!manager.SetCurrentAreaFeatures())
        {
            return $"{SurfaceName(swapper)}'s room has no surfaces";
        }

        StyleCategoryOptions options = manager.m_CurrentCategoryOptions;
        string styleMatch = Simplify(styleArg);
        ItemType savedPrefab = swapper.GetSavedPrefabStyle();
        List<StyleValues> candidates = options.PrefabStyles.Where(v => v?.StyleItem != null)
            .Concat(options.ColourStyles.Where(v => v?.StyleItem != null && (v.LinkedPrefabStyleItem == null || v.LinkedPrefabStyleMatches(savedPrefab))).Cast<StyleValues>())
            .ToList();
        StyleValues pick = candidates.FirstOrDefault(v => Simplify(v.StyleItem.name) == styleMatch) ?? candidates.FirstOrDefault(v => Simplify(v.StyleItem.name).Contains(styleMatch));
        string result;
        try
        {
            if (pick == null)
            {
                return $"no {category.name} style {styleArg} for {StylingSync.NameOf(savedPrefab)}: " + string.Join(", ", candidates.Select(v => v.StyleItem.name));
            }

            if (!pick.Available)
            {
                return $"{pick.StyleItem.name} is not available";
            }

            string before = $"{StylingSync.NameOf(swapper.GetSavedPrefabStyle())} / {StylingSync.NameOf(swapper.GetSavedColourStyle())}";
            manager.StylingOptionSelected(pick.StyleItem);
            switch (scope)
            {
                case "everywhere":
                    manager.ConfirmedApplyStyleToAll();
                    break;
                case "room":
                    manager.ApplyStyleLocally(applyToEntireRoom: true);
                    break;
                default:
                    manager.ApplyStyleLocally(!options.StyleIndividualItems);
                    break;
            }

            result = $"styled {SurfaceName(swapper)} {category.name}: {before} -> {StylingSync.NameOf(swapper.GetSavedPrefabStyle())} / {StylingSync.NameOf(swapper.GetSavedColourStyle())} ({scope})";
        }
        finally
        {
            // StylingExitAwake's clean-up: what was previewed and not saved goes back
            foreach (StylingFeatureValueSwapper each in manager.m_CurrentCategoryFeatures)
            {
                each.ResetPrefabChangesIfNotSaved();
                each.ResetColourChangesIfNotSaved();
            }

            manager.m_CurrentCategoryFeatures.Clear();
            manager.m_CurrentAreaFeatures.Clear();
        }

        return result;
    }
}
