using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TotS.DateTime;
using UnityEngine;
using UnofficialPatch.Patches;

namespace UnofficialPatch;

/// <summary>
/// Tools for TOTS_Control, the localhost control server an AI agent drives the game through (a development tool in
/// the TOTS_MCP repository, not part of this mod). TOTS_Control finds <c>Plugin.RegisterControlTools</c> by name
/// through the BepInEx chainloader; nothing here references it, and without it this class is never used.
/// Handlers run on the main thread, take and return JSON, and throw <see cref="ArgumentException"/> (400) or
/// <see cref="InvalidOperationException"/> (409).
/// </summary>
internal static class ControlTools
{
    internal static void Register(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "menu_record",
            "Record a main-menu picture: render the game camera into a JPG with every hobbit (the player's too), animal, fish shadow and ripple, the guide bird, the sparkles on things to use and all UI hidden. " +
            "At the camera's own pose, or at {position, yaw, pitch}. Returns the file, the pose used (pass it back to record the same view at another time of day), " +
            "the player's position and the game's time.",
            (Func<string, string>)Record,
            "{\"type\": \"object\", \"properties\": {" +
            "\"file\": {\"type\": \"string\", \"description\": \"File name (.jpg), in folder.\"}, " +
            "\"folder\": {\"type\": \"string\", \"description\": \"Default: <game data>/UnofficialPatch/MenuRecordings.\"}, " +
            "\"position\": {\"type\": \"object\", \"properties\": {\"x\": {\"type\": \"number\"}, \"y\": {\"type\": \"number\"}, \"z\": {\"type\": \"number\"}}}, " +
            "\"yaw\": {\"type\": \"number\"}, \"pitch\": {\"type\": \"number\"}, " +
            "\"width\": {\"type\": \"integer\", \"description\": \"Default 1920 (16:9).\"}, \"quality\": {\"type\": \"integer\", \"description\": \"JPG quality, default 85.\"}}, " +
            "\"required\": [\"file\"]}");

        Add(addTool, "menu_background",
            "What the main menu shows: the last choice made for the Continue save (its own picture, or its place, time, the shipped picture and why), the last save picture taken, and the pictures shipped. " +
            "With {x, y, z, hour} instead, which picture that place and time would get.",
            (Func<string, string>)Background,
            "{\"type\": \"object\", \"properties\": {\"x\": {\"type\": \"number\"}, \"y\": {\"type\": \"number\"}, \"z\": {\"type\": \"number\"}, \"hour\": {\"type\": \"number\"}}}",
            readOnly: true);

        Add(addTool, "area_floor",
            "Where a game area is (e.g. HomeInteriorAreaId, the home's interior), as boxes for the menu pictures' index: tests a grid of points at height y " +
            "against the area's own detectors (polygons, trigger colliders) and merges the inside cells into boxes [x0, z0, x1, z1].",
            (Func<string, string>)AreaFloor,
            "{\"type\": \"object\", \"properties\": {\"area\": {\"type\": \"string\", \"description\": \"The area id's name.\"}, \"x0\": {\"type\": \"number\"}, \"z0\": {\"type\": \"number\"}, " +
            "\"x1\": {\"type\": \"number\"}, \"z1\": {\"type\": \"number\"}, \"y\": {\"type\": \"number\"}, " +
            "\"cell\": {\"type\": \"number\", \"description\": \"Default 0.5 m.\"}}, \"required\": [\"area\", \"x0\", \"z0\", \"x1\", \"z1\", \"y\"]}",
            readOnly: true);

        Add(addTool, "stores",
            "The game's physical stores loaded now (the pantry, the chicken trough, U-02's woodpiles): each one's object, inventory, storage screen prefab (its inventory name, label key, pantry flag, tab filters) and Use prompt key; " +
            "and U-02's woodpile store: its inventory's contents and capacity, the item types allowed in, the wood pile type's prefab, the save block.",
            (Func<string, string>)Stores,
            "{\"type\": \"object\", \"properties\": {}}",
            readOnly: true);
    }

    private static string Stores(string json)
    {
        var stores = Resources.FindObjectsOfTypeAll<TotS.PhysicalStorage>()
            .Where(s => s != null && s.gameObject.scene.IsValid())
            .Select(s =>
            {
                TotS.UI.StorageUIScreen screen = s.m_UIPrefab != null ? s.m_UIPrefab.GetComponentInChildren<TotS.UI.StorageUIScreen>(true) : null;
                return new
                {
                    path = PathOf(s.transform),
                    active = s.isActiveAndEnabled,
                    inventory = s.m_StorageInventory != null ? s.m_StorageInventory.m_InventoryName : null,
                    tipKey = s.m_OpenPantryTipKey,
                    music = s.m_UIMusicConfiguration != null ? s.m_UIMusicConfiguration.name : null,
                    uiPrefab = s.m_UIPrefab != null ? s.m_UIPrefab.name : null,
                    screen = screen == null ? null : new
                    {
                        inventory = screen.m_StorageInventoryName,
                        labelKey = screen.m_StorageNameLocKey,
                        isPantry = screen.m_IsPantry,
                        filters = screen.m_NavBar != null && screen.m_NavBar.m_DisplayFilters != null
                            ? screen.m_NavBar.m_DisplayFilters.Select(f => f == null ? null : new { type = f.GetType().Name, key = f.FilterDisplayNameKey, icon = f.FilterIcon != null ? f.FilterIcon.name : null }).ToArray()
                            : null,
                    },
                };
            })
            .ToList();
        return JsonConvert.SerializeObject(new { stores, woodpile = Woodpile_Patches.Report() });
    }

    private static string PathOf(Transform t)
    {
        string path = t.name;
        for (Transform p = t.parent; p != null; p = p.parent)
        {
            path = p.name + "/" + path;
        }

        return path;
    }

    private static void Add(Action<IDictionary<string, object>> addTool, string name, string description, Delegate handler, string inputSchema, bool readOnly = false)
    {
        addTool(new Dictionary<string, object>
        {
            ["name"] = name,
            ["description"] = description,
            ["handler"] = handler,
            ["inputSchema"] = inputSchema,
            ["readOnly"] = readOnly,
        });
    }

    private static JObject Args(string json) => string.IsNullOrWhiteSpace(json) ? new JObject() : JObject.Parse(json);

    private static string Record(string json)
    {
        JObject args = Args(json);
        string file = (string)args["file"] ?? throw new ArgumentException("file is required");
        string folder = (string)args["folder"] ?? Path.Combine(Application.persistentDataPath, "UnofficialPatch", "MenuRecordings");
        Vector3? position = null;
        if (args["position"] is JObject p)
        {
            position = new Vector3((float)p["x"], (float)p["y"], (float)p["z"]);
        }
        Quaternion? rotation = null;
        if (args["yaw"] != null || args["pitch"] != null)
        {
            rotation = Quaternion.Euler((float?)args["pitch"] ?? 10f, (float?)args["yaw"] ?? 0f, 0f);
        }
        int width = (int?)args["width"] ?? 1920;
        int quality = (int?)args["quality"] ?? 85;
        string path = Path.Combine(folder, file);
        (Vector3 used, Quaternion usedRotation) = MenuBackgroundRecorder.Record(path, width, quality, position, rotation);
        TotS.PlayerManager.TryGetActivePlayer(out TotS.Player player);
        Vector3 euler = usedRotation.eulerAngles;
        return Json(new
        {
            file = path,
            position = new { x = Round(used.x), y = Round(used.y), z = Round(used.z) },
            yaw = Round(euler.y),
            pitch = Round(euler.x > 180f ? euler.x - 360f : euler.x),
            player = player != null ? new { x = Round(player.Transform.position.x), y = Round(player.Transform.position.y), z = Round(player.Transform.position.z) } : null,
            hour = global::Singleton<DateTimeManager>.Exists ? Round((float)global::Singleton<DateTimeManager>.Instance.CurrentDateTime.Time.TimeSpan.TotalHours) : (float?)null,
        });
    }

    private static string Background(string json)
    {
        JObject args = Args(json);
        object test = null;
        if (args["x"] != null)
        {
            Vector3 point = new((float)args["x"], (float?)args["y"] ?? 0f, (float)args["z"]);
            MenuBackgrounds.Picture picked = MenuBackgrounds.Pick(point, (float?)args["hour"] ?? 12f, out string why);
            test = new { picture = picked?.file, why };
        }
        return Json(new
        {
            enabled = Plugin.MenuBackgroundEnabled,
            savePictures = Plugin.SavePicturesEnabled,
            lastChoice = MenuBackgroundView.LastChoice,
            lastSavePicture = SavePictures.LastEvent,
            savePictureFolder = SavePictures.Folder,
            folder = MenuBackgrounds.Folder,
            locations = MenuBackgrounds.Locations.Select(l => $"{l.name}: {l.pictures.Count}").ToList(),
            test,
        });
    }

    private static string AreaFloor(string json)
    {
        JObject args = Args(json);
        string name = (string)args["area"] ?? throw new ArgumentException("area is required");
        float x0 = (float)args["x0"], z0 = (float)args["z0"], x1 = (float)args["x1"], z1 = (float)args["z1"], y = (float)args["y"];
        float cell = (float?)args["cell"] ?? 0.5f;
        List<TotS.Areas.Area> areas = UnityEngine.Object.FindObjectsOfType<TotS.Areas.Area>()
            .Where(a => a.Id != null && a.Id.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        if (areas.Count == 0)
        {
            throw new InvalidOperationException($"no loaded area '{name}'");
        }
        List<TotS.Areas.BoundaryPolygon2dAreaDetector> polygons = areas.SelectMany(a => a.GetComponentsInChildren<TotS.Areas.BoundaryPolygon2dAreaDetector>(true)).ToList();
        List<Collider> triggers = areas.SelectMany(a => a.GetComponentsInChildren<TotS.Areas.TriggerAreaDetector>(true))
            .SelectMany(t => t.GetComponents<Collider>()).ToList();
        bool Inside(Vector3 point)
        {
            if (polygons.Any(p => p.GetBoundaryStatus(point) == TotS.Areas.BoundaryPolygon2dAreaDetector.BoundaryStatus.IsInBoundary))
            {
                return true;
            }
            return triggers.Any(c => (c.ClosestPoint(point) - point).sqrMagnitude < 0.0001f);
        }
        int columns = Mathf.CeilToInt((x1 - x0) / cell), rows = Mathf.CeilToInt((z1 - z0) / cell);
        if (columns <= 0 || rows <= 0 || columns * rows > 200000)
        {
            throw new ArgumentException("bad grid");
        }
        int inside = 0;
        List<(int start, int end, int firstRow, int lastRow)> open = new(), boxes = new();
        for (int r = 0; r < rows; r++)
        {
            List<(int, int)> runs = new();
            int runStart = -1;
            for (int c = 0; c <= columns; c++)
            {
                bool hit = c < columns && Inside(new Vector3(x0 + (c + 0.5f) * cell, y, z0 + (r + 0.5f) * cell));
                if (hit)
                {
                    inside++;
                }
                if (hit && runStart < 0)
                {
                    runStart = c;
                }
                else if (!hit && runStart >= 0)
                {
                    runs.Add((runStart, c - 1));
                    runStart = -1;
                }
            }
            List<(int start, int end, int firstRow, int lastRow)> next = new();
            foreach ((int start, int end) run in runs)
            {
                int match = open.FindIndex(o => o.start == run.start && o.end == run.end);
                if (match >= 0)
                {
                    next.Add((open[match].start, open[match].end, open[match].firstRow, r));
                    open.RemoveAt(match);
                }
                else
                {
                    next.Add((run.start, run.end, r, r));
                }
            }
            boxes.AddRange(open);
            open = next;
        }
        boxes.AddRange(open);
        return Json(new
        {
            areas = areas.Select(a => a.name + " (" + a.Id.name + ")").ToList(),
            polygons = polygons.Count,
            triggers = triggers.Count,
            cells = inside,
            boxes = boxes.Select(b => new[] { Round(x0 + b.start * cell), Round(z0 + b.firstRow * cell), Round(x0 + (b.end + 1) * cell), Round(z0 + (b.lastRow + 1) * cell) }).ToList(),
        });
    }

    private static float Round(float value) => (float)Math.Round(value, 3);

    private static string Json(object value) => JsonConvert.SerializeObject(value);
}
