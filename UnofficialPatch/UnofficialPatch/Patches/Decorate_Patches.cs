using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TotS;
using TotS.Decoration;
using TotS.Input;
using UnityEngine;

namespace UnofficialPatch.Patches;

/// <summary>
/// U-03: a decoration set down near the edge of where decorating is allowed (the homestead's dotted outline, a room)
/// could not be picked up, moved or put away again when the camera saw only its part over the edge.
/// <para>
/// The cause: decorate mode points with a ray and drops every hit whose point lies outside the decorating boundary,
/// before it looks at what was hit (<c>DecorateInput.Touching.FilterRaycastHitsTrueFirst</c>). Placing checks only the
/// point where the item is set down, not its size, so a large or turned item put down by the edge reaches over it, and
/// only its part inside can then be pointed at.
/// </para>
/// <para>
/// The fix: while nothing is in hand (not while choosing where to put an item), a hit on a placed decoration is kept
/// even when its point is outside, provided the decoration itself stands inside: its own position, or for a stack the
/// position of the bottom one. The village's things outside the boundary stay out of reach, and placing is unchanged.
/// </para>
/// </summary>
[HarmonyPatch]
public static class Decorate_Patches
{
    /// <summary>For the control tool: off, decorate mode drops those hits as the game does (to compare).</summary>
    internal static bool Enabled = true;

    internal static int Kept;
    internal static string LastKept;
    private static bool s_Logged;

    [HarmonyPatch(typeof(DecorateInput.Touching), "FilterRaycastHitsTrueFirst")]
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> FilterRaycastHitsTrueFirst_Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo contains = AccessTools.Method(typeof(IDecorationBoundaryProvider), nameof(IDecorationBoundaryProvider.ContainsWorldPoint), new[] { typeof(Vector3) });
        MethodInfo getPoint = AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.point));
        MethodInfo helper = AccessTools.Method(typeof(Decorate_Patches), nameof(ContainsHit));
        List<CodeInstruction> codes = instructions.ToList();
        int replaced = 0;
        for (int i = 2; i < codes.Count; i++)
        {
            // boundary; ldloca hit; call get_point; callvirt ContainsWorldPoint  →  boundary; point; ldloc hit; ldarg.0; call ContainsHit
            if (codes[i].Calls(contains) && codes[i - 1].Calls(getPoint) && (codes[i - 2].opcode == OpCodes.Ldloca_S || codes[i - 2].opcode == OpCodes.Ldloca))
            {
                object hitLocal = codes[i - 2].operand;
                CodeInstruction call = new(OpCodes.Call, helper);
                call.labels.AddRange(codes[i].labels);
                call.blocks.AddRange(codes[i].blocks);
                codes[i] = call;
                codes.InsertRange(i, new[] { new CodeInstruction(OpCodes.Ldloc_S, hitLocal), new CodeInstruction(OpCodes.Ldarg_0) });
                i += 2;
                replaced++;
            }
        }

        if (replaced != 1)
        {
            Plugin.Log.LogWarning($"[Decorate] Expected one boundary check in the decorate ray's filter, found {replaced}: decorations over the edge stay as the game has them.");
        }

        return codes;
    }

    /// <summary>The game's boundary test, but a hit on a placed decoration that stands inside counts as inside while nothing is in hand.</summary>
    private static bool ContainsHit(IDecorationBoundaryProvider boundary, Vector3 point, RaycastHit hit, DecorateInput.Touching touching)
    {
        if (boundary.ContainsWorldPoint(point))
        {
            return true;
        }

        if (!Enabled || touching?.m_DecorateInput == null || touching.m_DecorateInput.CurrentSubState is DecorateInput.Moving)
        {
            return false;
        }

        Placeable placeable = GameCollider.GetPlaceable(hit.collider);
        if (placeable == null || placeable.Item == null)
        {
            return false;
        }

        Placeable bottom = BottomOf(placeable);
        if (!boundary.ContainsWorldPoint(bottom.transform.position))
        {
            return false;
        }

        Kept++;
        LastKept = placeable.name;
        if (!s_Logged)
        {
            s_Logged = true;
            Plugin.Log.LogInfo($"[Decorate] {placeable.name} reached over the decorating edge and can be picked up there (logged once).");
        }

        return true;
    }

    /// <summary>The bottom placeable of the stack a placeable is on (itself when it stands on nothing placed).</summary>
    internal static Placeable BottomOf(Placeable placeable)
    {
        Placeable bottom = placeable;
        for (Transform parent = placeable.transform.parent; parent != null; parent = parent.parent)
        {
            Placeable below = parent.GetComponent<Placeable>();
            if (below != null)
            {
                bottom = below;
            }
        }

        return bottom;
    }

    // ------------------------------------------------------------------ for the control tool

    /// <summary>The boundary decorate mode uses here and the placed decorations near the player that reach over it.</summary>
    public static object Report(float radius, bool withPoints)
    {
        List<HomeDecorationHomesteadBoundary> homesteads = Resources.FindObjectsOfTypeAll<HomeDecorationHomesteadBoundary>().Where(b => b != null && b.gameObject.scene.IsValid()).OrderBy(b => b.name).ToList();
        DecorationManager manager = DecorationManager.Instance;
        IDecorationBoundaryProvider homestead = manager != null ? manager.HomesteadBoundary : null;
        IDecorationBoundaryProvider area = manager != null ? manager.DecorationBoundary : null;
        DecorateInput input = Object.FindObjectOfType<DecorateInput>();
        IDecorationBoundaryProvider used = input != null && input.DecorateGameState != null ? input.DecorateGameState.Boundary() : null;
        bool homesteadHasPlayer = homestead != null && homestead.ContainsPlayer();
        IDecorationBoundaryProvider boundary = used ?? (homesteadHasPlayer ? homestead : area);
        Vector3 player = TotS.Player.Instance != null ? TotS.Player.Instance.transform.position : Vector3.zero;

        var items = new List<object>();
        if (boundary != null)
        {
            foreach (Placeable placeable in Object.FindObjectsOfType<Placeable>())
            {
                if (placeable == null || placeable.Item == null || (placeable.transform.position - player).magnitude > radius)
                {
                    continue;
                }

                Collider[] colliders = placeable.GetComponentsInChildren<Collider>().Where(c => c.enabled && GameCollider.GetPlaceable(c) == placeable).ToArray();
                if (colliders.Length == 0)
                {
                    continue;
                }

                Bounds bounds = colliders[0].bounds;
                foreach (Collider c in colliders.Skip(1))
                {
                    bounds.Encapsulate(c.bounds);
                }

                // Its footprint's corners and edge middles at its base height
                Vector3 min = bounds.min, max = bounds.max, centre = bounds.center;
                Vector3[] probes =
                {
                    new(min.x, min.y, min.z), new(max.x, min.y, min.z), new(min.x, min.y, max.z), new(max.x, min.y, max.z),
                    new(centre.x, min.y, min.z), new(centre.x, min.y, max.z), new(min.x, min.y, centre.z), new(max.x, min.y, centre.z),
                };
                int outside = probes.Count(p => !boundary.ContainsWorldPoint(p));
                bool standsInside = boundary.ContainsWorldPoint(BottomOf(placeable).transform.position);
                if (outside == 0 && standsInside)
                {
                    continue;
                }

                Vector3 pos = placeable.transform.position;
                items.Add(new
                {
                    name = placeable.name,
                    position = new { x = Round(pos.x), y = Round(pos.y), z = Round(pos.z) },
                    rotationY = Round(placeable.transform.eulerAngles.y),
                    standsInside,
                    cornersOutside = outside,
                    bounds = new[] { Round(min.x), Round(min.z), Round(max.x), Round(max.z) },
                    insideOutlines = homesteads.Where(h => h.ContainsWorldPoint(pos)).Select(h => h.name).ToList(),
                });
            }
        }

        return new
        {
            fix = Enabled,
            kept = Kept,
            lastKept = LastKept,
            decorating = input != null && input.DecorateGameState != null,
            boundary = boundary == null ? null : new
            {
                type = boundary.GetType().Name,
                path = boundary is Component component ? PathOf(component.transform) : null,
                which = used != null ? "decorate mode's" : homesteadHasPlayer ? "the homestead's (player inside)" : "the area's",
                containsPlayer = boundary.ContainsPlayer(),
                points = withPoints ? PointsOf(boundary as BoundaryPolygon2D ?? (boundary as Component)?.GetComponentInChildren<BoundaryPolygon2D>()) : null,
            },
            homestead = homestead is Component h0 ? PathOf(h0.transform) : null,
            homesteadHasPlayer,
            // Every homestead outline (one per garden expansion; the game turns on the largest one unlocked)
            outlines = homesteads.Select(h => new
            {
                name = h.name,
                active = h.isActiveAndEnabled,
                area = h.AreaID.ToString(),
                unlocked = global::Singleton<TotS.Garden.GardenManager>.Exists && global::Singleton<TotS.Garden.GardenManager>.Instance.GardenAreaUnlockController.IsAreaUnlocked(h.AreaID),
                containsPlayer = h.ContainsWorldPoint(player),
            }).ToList(),
            reachingOver = items,
        };
    }

    private static List<float[]> PointsOf(BoundaryPolygon2D polygon) =>
        polygon != null && polygon.Points != null && polygon.Transform != null
            ? polygon.Points.Select(p => polygon.Transform.TransformPoint(new Vector3(p.x, 0f, p.y))).Select(w => new[] { Round(w.x), Round(w.z) }).ToList()
            : null;

    private static string PathOf(Transform t)
    {
        string path = t.name;
        for (Transform p = t.parent; p != null; p = p.parent)
        {
            path = p.name + "/" + path;
        }

        return path;
    }

    private static float Round(float value) => (float)System.Math.Round(value, 3);
}
