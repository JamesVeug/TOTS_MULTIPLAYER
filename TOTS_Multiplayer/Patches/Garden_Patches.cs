using HarmonyLib;
using RealtimeService;
using TotS.Garden;
using TotS.Input;
using TotS.Items;
using UnityEngine;

namespace Multiplayer;

/// <summary>Where the game decides who acts, for the garden patches below (backlog G-17).</summary>
public sealed class GardenArea
{
    public string Key;
    public string Name;

    /// <summary>The home the bed is in (A-18b, <see cref="WorldAction.Home"/>), or null.</summary>
    public string Home;

    /// <summary>
    /// In a shared world, for a bed or plant shown here: true with the area when this game decides it (the game's code runs
    /// and the patch announces it), false with the area when another game does (the patch asks instead). Null: not shared,
    /// or not shown here, so the game acts as always.
    /// </summary>
    public static bool? Decides(Item item, out GardenArea area)
    {
        area = null;
        if (!WorldActionService.InSharedWorld || !GardenSync.TryGetArea(item, out string key, out string name))
        {
            return null;
        }

        area = new GardenArea { Key = key, Name = name, Home = HomeRules.TagFor(item, key) };
        return WorldActionService.IsAuthorityFor(key);
    }
}

/// <summary>
/// Planting (G-17, <see cref="GardenPlantHandler"/>): <c>GrowthMediumAspect.Instance.Plant(ItemType, Vector3, Quaternion)</c>
/// is what a placed seed runs (<c>PlacedSeedPlantSpawner.OnMoveEnd</c>, and a skipped planting quest). The bed's area
/// authority plants and announces; any other game asks and plants nothing (the callers ignore the item it returns).
/// </summary>
[HarmonyPatch(typeof(GrowthMediumAspect.Instance), nameof(GrowthMediumAspect.Instance.Plant), typeof(ItemType), typeof(Vector3), typeof(Quaternion))]
public static class GrowthMediumAspect_Plant_Patch
{
    [HarmonyPrefix]
    public static bool Prefix(GrowthMediumAspect.Instance __instance, ItemType plantItemType, Vector3 position, Quaternion rotation, ref Item __result, out GardenArea __state)
    {
        __state = null;
        if (GardenPlantHandler.Making || plantItemType == null)
        {
            return true;
        }

        bool? decides = GardenArea.Decides(__instance.ItemInstance, out GardenArea area);
        if (decides == true && area.Home != null && HomeRules.EditRefusal(area.Key) != null)
        {
            decides = false; // A-18b: not this game's to change: asked, and refused there (the seed comes back)
        }

        if (decides != false)
        {
            __state = decides == true ? area : null;
            return true;
        }

        GardenPlantHandler.RequestPlant(__instance, plantItemType, position, rotation, area.Key, area.Name);
        __result = null;
        return false;
    }

    [HarmonyPostfix]
    public static void Postfix(GrowthMediumAspect.Instance __instance, ItemType plantItemType, Vector3 position, Quaternion rotation, Item __result, GardenArea __state)
    {
        if (__state != null && __result != null)
        {
            GardenPlantHandler.AnnounceOwn(__result, plantItemType, position, rotation, __instance, __state.Key, __state.Name);
        }
    }
}

/// <summary>
/// The game's planted event (quests) is the planter's: when this mod plants for another player's request, or shows a plant
/// another game made, it is not raised here (the planter's game raises it, <see cref="GardenPlantHandler.Grant"/>).
/// </summary>
[HarmonyPatch(typeof(GardenManager), nameof(GardenManager.NewPlaceableSeedPlantedEvent))]
public static class GardenManager_NewPlaceableSeedPlantedEvent_Patch
{
    [HarmonyPrefix]
    public static bool Prefix() => !GardenPlantHandler.Making;
}

/// <summary>
/// A bed's day (G-17, <see cref="GardenDayHandler"/>): <c>GrowthMediumAspect.Instance.DateChanged</c> takes the day's rain,
/// grows the bed's plants and takes a day of water. A game that shows the bed but does not decide its area skips it and
/// waits for the authority's state; the authority announces its state after it.
/// </summary>
[HarmonyPatch(typeof(GrowthMediumAspect.Instance), "DateChanged")]
public static class GrowthMediumAspect_DateChanged_Patch
{
    [HarmonyPrefix]
    public static bool Prefix(GrowthMediumAspect.Instance __instance, out GardenArea __state)
    {
        __state = null;
        if (!__instance.m_PlacedInWorld)
        {
            return true;
        }

        bool? decides = GardenArea.Decides(__instance.ItemInstance, out GardenArea area);
        if (decides == false && HomeRules.ShownKey.Length > 0 && !HomeRules.Same(HomeRules.ShownKey, HomeRules.HostHome) && HomeLayer.InShape(__instance.ItemInstance.ContextGameObject != null ? __instance.ItemInstance.ContextGameObject.transform.position : Vector3.zero))
        {
            // A-18b: a bed of a player's home shown here while the host shows another: the host grows it with no object and
            // announces nothing, so this game grows its own (its next copy of the home from the host is the truth). The host's
            // home's beds keep their switched-off objects on the host, which announces their day.
            return true;
        }

        if (decides == false)
        {
            GardenDayHandler.CountSkipped();
            return false;
        }

        __state = decides == true ? area : null;
        return true;
    }

    [HarmonyPostfix]
    public static void Postfix(GrowthMediumAspect.Instance __instance, GardenArea __state)
    {
        if (__state != null)
        {
            GardenDayHandler.AnnounceDay(__instance, __state.Key, __state.Name);
        }
    }
}

/// <summary>
/// Watering (G-17, <see cref="GardenWaterHandler"/>): the can adds each frame's pour to every bed under its splash through
/// <c>GrowthMedium.AddWater</c> (<c>IWaterable</c>). The bed's area authority adds it and announces the level now and then;
/// any other game collects it and asks.
/// </summary>
[HarmonyPatch(typeof(GrowthMedium), nameof(GrowthMedium.AddWater))]
public static class GrowthMedium_AddWater_Patch
{
    [HarmonyPrefix]
    public static bool Prefix(GrowthMedium __instance, float amount, out GardenArea __state)
    {
        __state = null;
        Item bed = __instance.m_ItemComponent != null ? __instance.m_ItemComponent.Item : null;
        bool? decides = GardenArea.Decides(bed, out GardenArea area);
        if (decides != null && area.Home != null && HomeRules.Blocks(area.Key))
        {
            return false; // A-18b: a home this player may not change now
        }

        if (decides != false)
        {
            __state = decides == true ? area : null;
            return true;
        }

        GardenWaterHandler.Pour(__instance.Medium, amount, area.Key, area.Name);
        return false;
    }

    [HarmonyPostfix]
    public static void Postfix(GrowthMedium __instance, GardenArea __state)
    {
        if (__state != null)
        {
            GardenWaterHandler.OwnPoured(__instance.Medium, __state.Key, __state.Name);
        }
    }
}

/// <summary>The can stopped pouring on a bed: what is left of the pour goes now (G-17).</summary>
[HarmonyPatch(typeof(GrowthMedium), nameof(GrowthMedium.WateringStopped))]
public static class GrowthMedium_WateringStopped_Patch
{
    [HarmonyPostfix]
    public static void Postfix(GrowthMedium __instance)
    {
        Item bed = __instance.m_ItemComponent != null ? __instance.m_ItemComponent.Item : null;
        if (bed != null)
        {
            GardenWaterHandler.Stopped(bed.ID);
        }
    }
}

/// <summary>
/// Harvesting and digging up (G-17, <see cref="GardenHarvestHandler"/>): <c>Gardenable.Interact</c> is what Use runs on a
/// plant once the game allows it (ripe and the produce fits, or the removal tool in hand). The bed's area authority does it
/// with the game's code and announces it; any other game asks, and a granted harvest runs this method again for its player.
/// </summary>
[HarmonyPatch(typeof(Gardenable), nameof(Gardenable.Interact))]
public static class Gardenable_Interact_Patch
{
    public sealed class OwnHarvest
    {
        public ulong Id;
        public bool DigUp;
        public ItemType Produce;
        public int Quality;
        public int Yield;
        public GardenArea Area;
    }

    [HarmonyPrefix]
    public static bool Prefix(Gardenable __instance, InputManager.IHoldable heldTool, out OwnHarvest __state)
    {
        __state = null;
        if (GardenHarvestHandler.Granting)
        {
            return true;
        }

        Item plant = __instance.Item;
        bool? decides = GardenArea.Decides(plant, out GardenArea area);
        if (decides == null)
        {
            return true;
        }

        if (area.Home != null && HomeRules.Blocks(area.Key))
        {
            return false; // A-18b: a home this player may not change now
        }

        bool digUp = heldTool != null && __instance.m_RemoveInteractionConfig.MeetsInteractionRequirements(heldTool, successOnNoRequirements: false);
        if (decides == true)
        {
            GardenableAspect.Instance aspect = plant.GetAspect<GardenableAspect.Instance>();
            __state = new OwnHarvest
            {
                Id = plant.ID,
                DigUp = digUp,
                Produce = aspect?.Aspect.HarvestedItemType,
                Quality = aspect?.HarvestableQuality ?? 1,
                Yield = aspect?.Aspect.HarvestYield ?? 0,
                Area = area,
            };
            return true;
        }

        GardenHarvestHandler.RequestHarvest(__instance, plant, digUp, area.Key, area.Name);
        return false;
    }

    [HarmonyPostfix]
    public static void Postfix(OwnHarvest __state)
    {
        if (__state != null)
        {
            GardenHarvestHandler.AnnounceOwn(__state.Id, __state.DigUp, __state.Produce, __state.Quality, __state.Yield, __state.Area.Key, __state.Area.Name, __state.Area.Home);
        }
    }
}
