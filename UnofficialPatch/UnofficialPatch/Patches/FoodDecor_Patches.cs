using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TotS;
using TotS.Inventory;
using TotS.Items;
using UnityEngine;

namespace UnofficialPatch.Patches;

/// <summary>
/// Every food item can be placed in decorate mode, as the game's meals can: ingredients, fish, cheeses, jams and
/// seasonings, from the backpack or the pantry, through decorate mode's Food storage.
/// The game makes an item placeable with a <see cref="PlaceableAspect"/> holding a placeable prefab; every meal has
/// one, no ingredient does (ingredients have only the model the inventory shows). As the game registers each ingredient
/// type, this gives it a <see cref="PlaceableAspect"/> with the meals' traits (so it places as a dish does, on tables,
/// shelves and floors) and a prefab built from a meal's placeable prefab: the meal's art swapped for the ingredient's
/// model, its collider fitted to the model, and its meal display state (meal, portion, cut) removed, so a shared meal
/// takes a placed ingredient for a decoration, not a dish to eat. Decorate mode's Food tabs list ingredients beside the
/// meals, except at a shared meal, where only meals go on the table.
/// The game without this mod cannot load a placed ingredient (no placeable for it: the scene's load would stall), so a
/// placed ingredient is saved under an alias of its type's ID that the game skips (the ingredient is lost there, the
/// save loads) and this mod reads back as the ingredient.
/// </summary>
[HarmonyPatch]
public static class FoodDecor_Patches
{
    private const string AliasSuffix = "|UnofficialPatch.PlacedFood";

    /// <summary>Each ingredient type made placeable here, with the ID a placed one is saved under.</summary>
    private static readonly Dictionary<ItemType, SerialisedID> s_Aliases = new();

    private static readonly Dictionary<SerialisedID, ItemType> s_AliasTypes = new();

    /// <summary>Inactive and kept across loads: the generated prefabs live under it, so they never wake.</summary>
    private static GameObject s_PrefabRoot;

    private static GameObject s_MealPrefab;
    private static Trait[] s_MealTraits;
    private static bool s_NoMealPrefab;
    private static int s_Skipped;

    /// <summary>Whether this mod made the type placeable.</summary>
    public static bool IsPlaceableFood(ItemType type) => type != null && s_Aliases.ContainsKey(type);

    [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.RegisterItemTypes))]
    [HarmonyPostfix]
    private static void RegisterItemTypes_Postfix(ItemManager __instance)
    {
        int before = s_Aliases.Count;
        foreach (ItemType type in __instance.m_ItemTypes.Values.ToList())
        {
            TryMakePlaceable(type);
        }

        if (s_Aliases.Count > before)
        {
            Plugin.Log.LogInfo($"[FoodDecor] {s_Aliases.Count} food items can be placed in decorate mode (built from {s_MealPrefab.name}){(s_Skipped > 0 ? $"; {s_Skipped} without a model skipped" : "")}.");
        }
    }

    /// <summary>Types other mods register later (ModdingTools' custom items) once the game's own are done.</summary>
    [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.Register), typeof(ItemType))]
    [HarmonyPostfix]
    private static void Register_Postfix(ItemType itemType)
    {
        if (s_MealPrefab != null)
        {
            TryMakePlaceable(itemType);
        }
    }

    private static void TryMakePlaceable(ItemType type)
    {
        if (type == null || s_Aliases.ContainsKey(type) || !type.HasAspect<CookingAspect>() || type.HasAspect<MealAspect>() || type.HasAspect<PlaceableAspect>())
        {
            return;
        }

        if (s_MealPrefab == null && !FindMealPrefab())
        {
            return;
        }

        GameObject prefab = BuildPrefab(type);
        if (prefab == null)
        {
            s_Skipped++;
            return;
        }

        var aspect = ScriptableObject.CreateInstance<PlaceableAspect>();
        aspect.name = $"{type.name} Placeable Aspect (Unofficial Patch)";
        aspect.hideFlags = HideFlags.HideAndDontSave;
        aspect.m_Prefab = prefab;
        aspect.m_Traits = s_MealTraits;
        aspect.m_ItemType = type;
        type.m_Aspects.Add(aspect);

        var alias = SerialisedID.Create(type.SerialisedID.m_Id + AliasSuffix);
        s_Aliases[type] = alias;
        s_AliasTypes[alias] = type;
    }

    /// <summary>A meal's placeable prefab to build from: a meal display state whose meal has a box collider and a mesh.</summary>
    private static bool FindMealPrefab()
    {
        if (s_NoMealPrefab || !ItemManager.Exists)
        {
            return false;
        }

        GameObject withPlate = null;
        Trait[] withPlateTraits = null;
        foreach (ItemType meal in ItemManager.Instance.m_ItemTypes.Values)
        {
            if (!meal.HasAspect<MealAspect>() || !meal.TryGetAspect(out PlaceableAspect placeable) || placeable.Prefab == null)
            {
                continue;
            }

            var display = placeable.Prefab.GetComponent<DisplayStateMeal>();
            if (display == null || display.m_Meal == null || placeable.Prefab.GetComponent<Placeable>() == null || placeable.Prefab.GetComponent<ItemComponent>() == null
                || KeptCollider(display.m_Meal) == null || KeptArt(display.m_Meal) == null)
            {
                continue;
            }

            if (display.m_PlateSet == null)
            {
                s_MealPrefab = placeable.Prefab;
                s_MealTraits = placeable.Traits;
                break;
            }

            withPlate ??= placeable.Prefab;
            withPlateTraits ??= placeable.Traits;
        }

        if (s_MealPrefab == null && withPlate != null)
        {
            s_MealPrefab = withPlate;
            s_MealTraits = withPlateTraits;
        }

        if (s_MealPrefab == null)
        {
            s_NoMealPrefab = true;
            Plugin.Log.LogWarning("[FoodDecor] No meal prefab to build food placeables from; food stays unplaceable.");
            return false;
        }

        s_PrefabRoot = new GameObject("UnofficialPatch.FoodPlaceables");
        s_PrefabRoot.SetActive(false);
        Object.DontDestroyOnLoad(s_PrefabRoot);
        return true;
    }

    private static PlaceableCollider KeptCollider(GameObject meal) =>
        meal.GetComponentsInChildren<PlaceableCollider>(true).FirstOrDefault(c => c.GetComponent<BoxCollider>() != null);

    private static InteractableRenderer KeptArt(GameObject meal) =>
        meal.GetComponentsInChildren<InteractableRenderer>(true).FirstOrDefault(r => r.GetComponent<MeshFilter>() != null && r.GetComponent<MeshRenderer>() != null);

    /// <summary>The meal's placeable prefab with the ingredient's model in place of the meal's art.</summary>
    private static GameObject BuildPrefab(ItemType type)
    {
        GameObject model = type.GetAspect<PreviewAspect>()?.m_DisplayPrefab;
        if (model == null)
        {
            model = type.GetAspect<CookingAspect>()?.m_Prefab;
        }

        List<ModelPart> parts = model != null ? ModelParts(model) : null;
        if (parts == null || parts.Count == 0)
        {
            return null;
        }

        GameObject go = Object.Instantiate(s_MealPrefab, s_PrefabRoot.transform);
        go.name = $"{type.name}_FoodDecorationPrefab";
        var display = go.GetComponent<DisplayStateMeal>();
        var placeable = go.GetComponent<Placeable>();
        GameObject meal = display.m_Meal;
        PlaceableCollider keptCollider = KeptCollider(meal);
        InteractableRenderer keptArt = KeptArt(meal);

        // The meal's other states, colliders and art go
        foreach (GameObject state in new[] { display.m_Portion, display.m_Cut })
        {
            if (state != null && state != meal)
            {
                Object.DestroyImmediate(state);
            }
        }

        keptCollider.transform.SetParent(meal.transform, false);
        keptArt.transform.SetParent(meal.transform, false);
        foreach (Transform child in meal.transform.Cast<Transform>().ToList())
        {
            if (child != keptCollider.transform && child != keptArt.transform)
            {
                Object.DestroyImmediate(child.gameObject);
            }
        }

        // Without the meal display state the collider and art register with the placeable themselves, as a decoration's do
        placeable.m_DisplayState = null;
        Object.DestroyImmediate(display);
        go.GetComponent<ItemComponent>().ItemType = type;

        for (Transform t = meal.transform; t != go.transform && t != null; t = t.parent)
        {
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one;
        }

        // The ingredient's model, its lowest point on the surface and centred on the placeable
        var art = new List<Transform>();
        Bounds bounds = default;
        for (int i = 0; i < parts.Count; i++)
        {
            ModelPart part = parts[i];
            GameObject piece = i == 0 ? keptArt.gameObject : Object.Instantiate(keptArt.gameObject, meal.transform);
            piece.name = part.Name;
            piece.GetComponent<MeshFilter>().sharedMesh = part.Mesh;
            piece.GetComponent<MeshRenderer>().sharedMaterials = part.Materials;
            piece.transform.localPosition = part.Matrix.GetColumn(3);
            piece.transform.localRotation = part.Matrix.rotation;
            piece.transform.localScale = part.Matrix.lossyScale;
            art.Add(piece.transform);

            Bounds partBounds = TransformBounds(part.Matrix, part.Mesh.bounds);
            if (i == 0)
            {
                bounds = partBounds;
            }
            else
            {
                bounds.Encapsulate(partBounds);
            }
        }

        var offset = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
        foreach (Transform piece in art)
        {
            piece.localPosition += offset;
        }

        keptCollider.transform.localPosition = Vector3.zero;
        keptCollider.transform.localRotation = Quaternion.identity;
        keptCollider.transform.localScale = Vector3.one;
        var box = keptCollider.GetComponent<BoxCollider>();
        box.center = bounds.center + offset;
        box.size = Vector3.Max(bounds.size, Vector3.one * 0.02f);

        placeable.m_ArtPrefabs = art.Select(t => t.GetComponent<PipelineMetadata>()).Where(p => p != null).ToList();
        return go;
    }

    private struct ModelPart
    {
        public string Name;
        public Mesh Mesh;
        public Material[] Materials;
        public Matrix4x4 Matrix; // relative to the model's root
    }

    /// <summary>The model's visible meshes (the first level of detail only).</summary>
    private static List<ModelPart> ModelParts(GameObject model)
    {
        var otherLods = new HashSet<Renderer>();
        foreach (LODGroup group in model.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
            {
                foreach (Renderer r in lods[i].renderers)
                {
                    if (r != null)
                    {
                        otherLods.Add(r);
                    }
                }
            }
        }

        Matrix4x4 toRoot = model.transform.worldToLocalMatrix;
        var parts = new List<ModelPart>();
        foreach (MeshRenderer renderer in model.GetComponentsInChildren<MeshRenderer>(true))
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null || otherLods.Contains(renderer) || !renderer.enabled || !ActiveInModel(renderer.transform, model.transform))
            {
                continue;
            }

            parts.Add(new ModelPart
            {
                Name = renderer.name,
                Mesh = filter.sharedMesh,
                Materials = renderer.sharedMaterials,
                Matrix = toRoot * renderer.transform.localToWorldMatrix,
            });
        }

        return parts;
    }

    private static bool ActiveInModel(Transform t, Transform root)
    {
        for (; t != null; t = t.parent)
        {
            if (!t.gameObject.activeSelf)
            {
                return false;
            }

            if (t == root)
            {
                break;
            }
        }

        return true;
    }

    private static Bounds TransformBounds(Matrix4x4 matrix, Bounds local)
    {
        var result = new Bounds(matrix.MultiplyPoint3x4(local.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y, (i & 4) == 0 ? local.min.z : local.max.z);
            result.Encapsulate(matrix.MultiplyPoint3x4(corner));
        }

        return result;
    }

    // Decorate mode's Food tabs (Backpack, Pantry) list meals only: ingredients too, except for a shared meal's table

    [HarmonyPatch(typeof(InventoryBackpackMealFilter), nameof(InventoryBackpackMealFilter.IsMealAndInBackpack))]
    [HarmonyPostfix]
    private static void IsMealAndInBackpack_Postfix(Item item, ref bool __result)
    {
        if (!__result && IsListedFood(item, out TotS.Inventory.Inventory inventory))
        {
            __result = inventory == InventoryManager.Instance.Backpack;
        }
    }

    [HarmonyPatch(typeof(InventoryPantryMealFilter), nameof(InventoryPantryMealFilter.IsMealAndInPantry))]
    [HarmonyPostfix]
    private static void IsMealAndInPantry_Postfix(Item item, ref bool __result)
    {
        if (!__result && IsListedFood(item, out TotS.Inventory.Inventory inventory))
        {
            __result = inventory == InventoryManager.Instance.Pantry;
        }
    }

    private static bool IsListedFood(Item item, out TotS.Inventory.Inventory inventory)
    {
        inventory = null;
        if (item == null || !IsPlaceableFood(item.ItemType) || !InventoryManager.Exists)
        {
            return false;
        }

        if (TotsGameStates.Exists && TotsGameStates.Instance.SharedMealState != null && TotsGameStates.Instance.SharedMealState.Enabled)
        {
            return false;
        }

        return InventoryManager.Instance.TryGetInventory(item, out inventory);
    }

    // A placed ingredient is saved under its alias, which the game without this mod skips

    /// <summary>The ID the game's item save writes for an item.</summary>
    public static SerialisedID SavedTypeId(Item item)
    {
        ItemType type = item.ItemType;
        if (item.CurrentContext == PlaceableAspect.ContextId && s_Aliases.TryGetValue(type, out SerialisedID alias))
        {
            return alias;
        }

        return type.SerialisedID;
    }

    [HarmonyPatch(typeof(ItemManager), "TotS.SaveGame.ISaveGameSystem.WriteSaveGame")]
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> WriteSaveGame_Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var matcher = new CodeMatcher(instructions)
            .MatchForward(false,
                new CodeMatch(i => i.Calls(AccessTools.PropertyGetter(typeof(Item), nameof(Item.ItemType)))),
                new CodeMatch(i => i.Calls(AccessTools.PropertyGetter(typeof(ItemType), nameof(ItemType.SerialisedID)))));
        if (matcher.IsInvalid)
        {
            Plugin.Log.LogError("[FoodDecor] The game's item save write has changed: placed food is saved under its own ID, which the game without this mod cannot load.");
            return matcher.InstructionEnumeration();
        }

        return matcher
            .RemoveInstructions(2)
            .Insert(new CodeInstruction(System.Reflection.Emit.OpCodes.Call, AccessTools.Method(typeof(FoodDecor_Patches), nameof(SavedTypeId))))
            .InstructionEnumeration();
    }

    [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.TryGetItemType), new[] { typeof(SerialisedID), typeof(ItemType) }, new[] { ArgumentType.Normal, ArgumentType.Out })]
    [HarmonyPostfix]
    private static void TryGetItemType_Postfix(SerialisedID serialisedID, ref ItemType itemType, ref bool __result)
    {
        if (!__result && serialisedID != null && s_AliasTypes.TryGetValue(serialisedID, out ItemType type))
        {
            itemType = type;
            __result = true;
        }
    }

    [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.TryGetItemTypeBySerialisedID))]
    [HarmonyPostfix]
    private static void TryGetItemTypeBySerialisedID_Postfix(SerialisedID id, ref ItemType foundItemType, ref bool __result)
    {
        if (!__result && id != null && s_AliasTypes.TryGetValue(id, out ItemType type))
        {
            foundItemType = type;
            __result = true;
        }
    }
}
