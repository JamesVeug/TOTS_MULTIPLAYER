using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService;
using TotS;
using TotS.Items;
using TotS.Streaming;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A-18's spike (an investigation, not a feature; <c>docs/systems/22-homes.md</c>): one game switches the home it shows
/// for another kept in memory, as a home per player would. A home here is the two halves the game keeps it in:
/// <list type="bullet">
/// <item><b>Its styling</b>: the <c>HouseInterior</c> overlay scene's buffer (its static items are the home's styled
/// surfaces). The switch unloads the scene (its unload writes the buffer, kept as the old home's), gives it the other
/// home's buffer (or none: the game's new-game home) and loads it again.</item>
/// <item><b>Its furniture</b>: the placed items inside the home's rooms (the decoration areas' polygons), which the game
/// keeps in the world tile under them (<c>Kinetic.GetStreamingScene</c>: by position), with the outdoor items. The switch
/// takes them out of the world with G-18's calls (<see cref="DecorSync.Hide"/>: the item keeps its record) and shows the
/// other home's (<see cref="DecorSync.Show"/>).</item>
/// </list>
/// Offline or hosting alone only (a client's load of the scene would take the host's copy, G-12). Nothing is saved: a
/// save while another home shows writes that home's styling and leaves the hidden furniture out of the world.
/// </summary>
internal static class HomeSpike
{
    public const string InteriorKey = "assets/tots/scenes/world/houseinterior.unity";
    public const string OwnHome = "own";

    private sealed class Placed
    {
        public ulong Id;
        public string Name;
        public int Depth;
        public DecorWhere At;
    }

    private sealed class Home
    {
        public string Name;
        public bool HasInterior;
        public byte[] Interior;
        public List<Placed> Furniture = new List<Placed>();
    }

    private static readonly Dictionary<string, Home> s_Homes = new Dictionary<string, Home>();
    private static string s_Current = OwnHome;
    private static bool s_Busy;

    /// <summary>The interior's loader while a switch holds it unloaded (a prefix on its update forces the unload).</summary>
    public static StreamingSceneLoaderRuntime Forcing { get; private set; }

    public static string Current => s_Current;

    public static object Report()
    {
        StreamingScene interior = Interior();
        return new
        {
            current = s_Current,
            busy = s_Busy,
            interior = interior == null
                ? null
                : new
                {
                    state = (interior.m_Loader as StreamingSceneLoaderRuntime)?.m_State.ToString(),
                    bufferBytes = interior.m_Buffer?.Length,
                    staticItems = interior.StreamedScene != null ? interior.StreamedScene.GetComponentsInChildren<StaticStreamedItem>(true).Length : (int?)null,
                    dynamicItems = interior.m_DynamicItems?.Count,
                },
            homes = s_Homes.Values.Select(h => new
            {
                name = h.Name,
                interiorBytes = h.HasInterior ? h.Interior?.Length ?? 0 : (int?)null,
                furniture = h.Furniture.Count,
            }).ToList(),
            furnitureNow = Collect(out List<object> outside).Count,
            outsideSample = outside.Take(5).ToList(),
        };
    }

    private static StreamingScene Interior() =>
        Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) && streaming != null &&
        streaming.m_Scenes.TryGetValue(InteriorKey, out StreamingScene scene)
            ? scene
            : null;

    /// <summary>
    /// The placed items of the home shown now: every placeable item in a loaded scene whose bottom-most item stands inside
    /// a room of the home (a decoration area's polygon) and below the rooms' ceiling height. <paramref name="outside"/>:
    /// placed items within 25 m that are not, for the report.
    /// </summary>
    private static List<Placed> Collect(out List<object> outside)
    {
        outside = new List<object>();
        List<Placed> list = new List<Placed>();
        if (!Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) || streaming == null)
        {
            return list;
        }

        DecorationAreaContents[] rooms = UnityEngine.Object.FindObjectsOfType<DecorationAreaContents>(true);
        Vector3? player = Singleton<TotS.PlayerManager>.TryGetInstance(out TotS.PlayerManager players) && players?.ActivePlayer != null
            ? players.ActivePlayer.transform.position
            : (Vector3?)null;
        foreach (StreamingScene scene in streaming.m_Scenes.Values)
        {
            if (scene?.m_DynamicItems == null)
            {
                continue;
            }

            foreach (DynamicStreamedItem streamed in scene.m_DynamicItems.ToList())
            {
                Item item = streamed != null ? streamed.m_ItemClient?.Item : null;
                Placeable placeable = DecorSync.PlaceableOf(item);
                if (placeable == null || placeable.Kinetic == null || !DecorSync.Handles(item))
                {
                    continue;
                }

                int depth = 0;
                Kinetic root = placeable.Kinetic;
                while (root.Parent != null && depth < 16)
                {
                    root = root.Parent;
                    depth++;
                }

                Vector3 at = root.transform.position;
                if (InHome(rooms, at))
                {
                    list.Add(new Placed { Id = (ulong)item.ID, Name = DecorSync.NameOf(item), Depth = depth, At = DecorSync.WhereNow(placeable) });
                }
                else if (player.HasValue && (at - player.Value).sqrMagnitude < 25f * 25f)
                {
                    outside.Add(new { name = DecorSync.NameOf(item), id = (ulong)item.ID, scene = scene.Name, x = at.x, y = at.y, z = at.z });
                }
            }
        }

        return list;
    }

    private static bool InHome(DecorationAreaContents[] rooms, Vector3 at)
    {
        foreach (DecorationAreaContents room in rooms)
        {
            if (room != null && room.Boundary != null && room.Boundary.ContainsWorldPoint(at) && UnderARoof(at))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a home interior's floor is under the point (the rooms' polygons are 2D: the hill above them is not inside).</summary>
    private static bool UnderARoof(Vector3 at)
    {
        RaycastHit[] hits = Physics.RaycastAll(at + Vector3.up * 0.5f, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore);
        return hits.Any(h => h.collider != null && h.collider.GetComponent<HomeInteriorFloorCollider>() != null);
    }

    /// <summary>Shows another home here: its furniture and its styling, the current one kept in memory.</summary>
    public static async UniTask<object> Switch(string to, bool keepFurniture)
    {
        if (s_Busy)
        {
            throw new InvalidOperationException("A switch is under way");
        }

        if (WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost)
        {
            throw new InvalidOperationException("The spike runs offline or hosting alone (a client's load takes the host's copy)");
        }

        StreamingScene interior = Interior();
        if (!(interior?.m_Loader is StreamingSceneLoaderRuntime loader) || !WorldActionService.IsAreaLive(InteriorKey))
        {
            throw new InvalidOperationException("HouseInterior is not loaded here: stand at the home");
        }

        if (to == s_Current)
        {
            return new { switched = false, note = "already shown", report = Report() };
        }

        s_Busy = true;
        float start = Time.realtimeSinceStartup;
        List<string> log = new List<string>();
        try
        {
            Home from = Get(s_Current);
            Home target = Get(to);

            // 1. The furniture out of the world: what stands on something first
            if (!keepFurniture)
            {
                from.Furniture = Collect(out _);
                foreach (Placed placed in from.Furniture.OrderByDescending(p => p.Depth))
                {
                    DecorSync.Hide(DecorSync.FindItem(placed.Id));
                }

                log.Add($"{from.Furniture.Count} placed item(s) of '{from.Name}' taken out of the world");
            }

            // 2. The styling: unload the interior (its buffer is the old home's), give it the other home's, load it again
            Forcing = loader;
            float unloadStart = Time.realtimeSinceStartup;
            while (loader.m_State != StreamingSceneLoaderRuntime.State.Unloaded && Time.realtimeSinceStartup - unloadStart < 30f)
            {
                await UniTask.Yield();
            }

            if (loader.m_State != StreamingSceneLoaderRuntime.State.Unloaded)
            {
                Forcing = null;
                throw new InvalidOperationException($"HouseInterior did not unload in 30 s (state {loader.m_State})");
            }

            from.Interior = interior.m_Buffer;
            from.HasInterior = true;
            interior.m_Buffer = target.HasInterior ? target.Interior : null;
            log.Add($"HouseInterior unloaded in {Time.realtimeSinceStartup - unloadStart:0.00} s ({from.Interior?.Length ?? 0} bytes kept as '{from.Name}'s); " +
                    (target.HasInterior ? $"'{target.Name}'s buffer ({target.Interior?.Length ?? 0} bytes)" : "no buffer (the game's new-game home)") + " in place");
            Forcing = null;
            float loadStart = Time.realtimeSinceStartup;
            while (!WorldActionService.IsAreaLive(InteriorKey) && Time.realtimeSinceStartup - loadStart < 30f)
            {
                await UniTask.Yield();
            }

            log.Add($"HouseInterior loaded again in {Time.realtimeSinceStartup - loadStart:0.00} s (state {loader.m_State}, " +
                    $"{interior.m_DynamicItems?.Count ?? 0} dynamic item(s) of its own)");

            // 3. The other home's furniture: what others stand on first
            int shown = 0;
            List<string> failed = new List<string>();
            if (!keepFurniture)
            {
                foreach (Placed placed in target.Furniture.OrderBy(p => p.Depth))
                {
                    Placeable placeable = DecorSync.Show(DecorSync.FindItem(placed.Id), placed.At, out string why);
                    if (placeable != null)
                    {
                        shown++;
                    }
                    else
                    {
                        failed.Add($"{placed.Name} ({placed.Id}): {why}");
                    }
                }

                log.Add($"{shown} of {target.Furniture.Count} placed item(s) of '{target.Name}' shown");
            }

            s_Current = to;
            Debug.Log($"[HomeSpike] Now showing '{to}' ({Time.realtimeSinceStartup - start:0.00} s): {string.Join("; ", log)}" +
                      (failed.Count > 0 ? $"; not shown: {string.Join(", ", failed)}" : ""));
            return new { switched = true, seconds = Time.realtimeSinceStartup - start, log, failed, report = Report() };
        }
        finally
        {
            Forcing = null;
            s_Busy = false;
        }
    }

    private static Home Get(string name)
    {
        if (!s_Homes.TryGetValue(name, out Home home))
        {
            home = new Home { Name = name };
            s_Homes[name] = home;
        }

        return home;
    }
}
