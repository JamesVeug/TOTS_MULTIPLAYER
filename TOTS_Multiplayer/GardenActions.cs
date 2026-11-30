using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Audio;
using TotS.Clubs;
using TotS.DateTime;
using TotS.Garden;
using TotS.Items;
using UnityEngine;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// What the four garden actions share (backlog G-17, <c>docs/systems/16-world-actions.md</c>, Gardening): finding a bed's
/// area, and a bed's and a plant's state in the game's own save layout (<c>GrowthMediumAspect.Instance</c>: water and the
/// last day it took rain; <c>GardenableAspect.Instance</c>: stage, growth, quality, harvests, days).
/// </summary>
public static class GardenSync
{
    /// <summary>The area name of a bed that is in no streamed area (the host decides it, as a global action).</summary>
    public const string UnstreamedName = "the garden";

    public static Item FindItem(ulong id) => ForagePickHandler.FindItem(id);

    public static GrowthMediumAspect.Instance FindBed(ulong id) => FindItem(id)?.GetAspect<GrowthMediumAspect.Instance>();

    public static GardenableAspect.Instance FindPlant(ulong id) => FindItem(id)?.GetAspect<GardenableAspect.Instance>();

    /// <summary>
    /// The area that decides a shown bed or plant: its streamed scene, or (shown but in no streamed scene, so every game
    /// has it) a global action the host decides. False when the item is not shown here.
    /// </summary>
    public static bool TryGetArea(Item item, out string key, out string name)
    {
        key = "";
        name = UnstreamedName;
        GameObject shown = item?.ContextGameObject;
        if (shown == null)
        {
            return false;
        }

        if (WorldActionService.TryGetArea(shown, out string sceneKey, out string sceneName))
        {
            key = sceneKey;
            name = sceneName;
        }

        return true;
    }

    public static ItemType TypeOf(string serialisedId)
    {
        return !string.IsNullOrEmpty(serialisedId) && Singleton<ItemManager>.TryGetInstance(out ItemManager items) && items != null &&
               items.TryGetItemType(SerialisedID.Create(serialisedId), out ItemType type)
            ? type
            : null;
    }

    public static string IdOf(ItemType type) => type != null ? type.SerialisedID.ToString() : "";

    /// <summary>A plant's name for logs: its produce ("Lettuce"), else its item type's name.</summary>
    public static string NameOf(ItemType plantType)
    {
        ItemType produce = plantType != null && plantType.TryGetAspect(out GardenableAspect aspect) ? aspect.HarvestedItemType : null;
        return produce != null ? produce.name : plantType != null ? plantType.name : "?";
    }

    public static byte[] StateOf(GardenableAspect.Instance plant)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            plant.WriteSaveGame(writer);
        }

        return stream.ToArray();
    }

    public static byte[] StateOf(GrowthMediumAspect.Instance bed)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            bed.WriteSaveGame(writer);
        }

        return stream.ToArray();
    }

    /// <summary>Gives a plant the state another game wrote (its stage, growth, quality, harvests and days; it stays in its bed).</summary>
    public static void SetState(GardenableAspect.Instance plant, byte[] state)
    {
        if (plant == null || state == null || state.Length == 0)
        {
            return;
        }

        using BinaryReader reader = new BinaryReader(new MemoryStream(state), Encoding.UTF8);
        plant.ReadSaveGame(reader);
    }

    /// <summary>Gives a bed the water level and rain day another game wrote.</summary>
    public static void SetState(GrowthMediumAspect.Instance bed, byte[] state)
    {
        if (bed == null || state == null || state.Length == 0)
        {
            return;
        }

        using BinaryReader reader = new BinaryReader(new MemoryStream(state), Encoding.UTF8);
        bed.ReadSaveGame(reader);
    }

    public static void WriteBytes(BinaryWriter writer, byte[] bytes)
    {
        bytes ??= Array.Empty<byte>();
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    public static byte[] ReadBytes(BinaryReader reader)
    {
        int length = reader.ReadInt32();
        return length > 0 ? reader.ReadBytes(length) : Array.Empty<byte>();
    }

    public static void PlayPlantFailSound()
    {
        try
        {
            SFXController.Instance?.PlayGlobalUISound(Singleton<AudioManager>.Instance.AudioLibrary.GardeningUISfxCollection.PlantSeedsFail);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Garden] Could not play the failed-planting sound: " + e.Message);
        }
    }
}

/// <summary>
/// Planting a seed in a shared world (backlog G-17). The game plants through <c>GrowthMediumAspect.Instance.Plant(ItemType,
/// Vector3, Quaternion)</c> once its placement check (<c>Placeable.CheckPlantValidity</c>) has passed: the seed's spawner
/// calls it as the seed is placed, and the planting mode destroys the seed (it came out of the planter's own seed bag,
/// G-14).
/// <list type="bullet">
/// <item>The bed's area authority plants with the game's code (the plant is made in its ID range, G-09) and announces it
/// (<c>GrowthMediumAspect_Patches</c>).</item>
/// <item>Any other game asks instead and plants nothing: the seed is gone from its bag, the plant shows when the answer
/// comes. The authority checks the bed is there, the season and the distance to the plants in it now (the first request
/// wins a spot), plants it, and broadcasts the plant's ID, place and state.</item>
/// <item>Every game makes the same plant with the authority's ID in its bed (the game's own <c>Plant</c>, with the item
/// counter set to that ID for the one call) and gives it the authority's state. The planter's game raises the game's
/// planted event (<c>GardenManager.NewPlaceableSeedPlantedEvent</c>: its quests); the authority does not, for someone
/// else's seed.</item>
/// <item>A refusal puts a seed of that kind back into the planter's seed bag and plays the game's failed-planting sound.</item>
/// </list>
/// Request data: <c>[plant type: string][position: 3 floats][rotation: 4 floats][bed ID: uint64]</c> (the target is a
/// number of the requester's, so one bed can take several requests at once). Result data: <c>[plant ID: uint64][plant
/// type: string][position][rotation][bed ID: uint64][plant state]</c>.
/// </summary>
public sealed class GardenPlantHandler : IWorldActionHandler
{
    private sealed class PlantContext
    {
        public ItemType Plant;
        public ItemType Seed;
        public string Name;
    }

    private struct PlantData
    {
        public ulong PlantId;
        public ItemType Type;
        public string TypeId;
        public Vector3 Position;
        public Quaternion Rotation;
        public ulong BedId;
        public byte[] State;
    }

    // The requester's own numbers for its plant requests (WorldAction.Target), apart from item IDs
    private const ulong RequestTargetBit = 1UL << 63;
    private static ulong s_NextRequestTarget;

    // While this mod runs the game's Plant: deciding someone's request, or showing a plant another game made
    private static bool s_Making;

    public WorldActionKind Kind => WorldActionKind.GardenPlant;

    /// <summary>True while this mod runs <c>GrowthMediumAspect.Instance.Plant</c> (its patch lets it through and announces nothing).</summary>
    public static bool Making => s_Making;

    public static int Requested { get; private set; }
    public static int GrantedHere { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int ShownFromOthers { get; private set; }
    public static string LastRefusal { get; private set; } = "";

    // ------------------------------------------------------------------ the requester

    /// <summary>Prefix half on a game that does not decide the bed's area: asks the authority; nothing is planted here yet.</summary>
    public static void RequestPlant(GrowthMediumAspect.Instance bed, ItemType plantType, Vector3 position, Quaternion rotation, string areaKey, string areaName)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(GardenSync.IdOf(plantType));
            WriteVector(writer, position);
            WriteRotation(writer, rotation);
            writer.Write(bed.ItemInstance.ID);
        }

        PlantContext context = new PlantContext
        {
            Plant = plantType,
            Seed = plantType.TryGetAspect(out GardenableAspect aspect) ? aspect.Seed : null,
            Name = GardenSync.NameOf(plantType),
        };

        ulong target = RequestTargetBit | ++s_NextRequestTarget;
        if (WorldActionService.Request(WorldActionKind.GardenPlant, areaKey, areaName, target, stream.ToArray(), context, HomeRules.TagFor(bed.ItemInstance, areaKey)))
        {
            Requested++;
            Debug.Log($"[Garden] Asked to plant a {context.Name} at {position} in bed {bed.ItemInstance.ID} ({areaName}); the seed is spent, the plant shows with the answer.");
        }
        else
        {
            // Not in a shared world after all (it ended this frame): the seed is gone, give it back
            GiveSeedBack(context, "the request could not be sent");
        }
    }

    // ------------------------------------------------------------------ the authority

    public string Validate(WorldAction action, out string reasonCode)
    {
        PlantData data;
        try
        {
            data = ReadRequest(action.Data);
        }
        catch (Exception e)
        {
            reasonCode = WorldAction.Reasons.Unknown;
            return "unreadable request: " + e.Message;
        }

        GrowthMediumAspect.Instance bed = GardenSync.FindBed(data.BedId);
        if (bed == null)
        {
            reasonCode = WorldAction.Reasons.Gone;
            return $"bed {data.BedId} is gone";
        }

        if (bed.ItemInstance.ContextGameObject == null)
        {
            reasonCode = WorldAction.Reasons.Gone;
            return $"bed {data.BedId} is not in the world here";
        }

        if (data.Type == null || !data.Type.TryGetAspect(out GardenableAspect plant))
        {
            reasonCode = WorldAction.Reasons.NotAllowed;
            return $"no plant of type {data.TypeId} in this game";
        }

        ShireDateTimeConstants.Season season = Singleton<DateTimeManager>.Instance.CurrentSeason;
        if (!plant.PlantableSeasons.IsAvailableIn(season))
        {
            reasonCode = WorldAction.Reasons.NotAllowed;
            return $"a {GardenSync.NameOf(data.Type)} is not planted in {season}";
        }

        string tooClose = TooCloseTo(bed, data.Type, data.Position);
        if (tooClose != null)
        {
            reasonCode = WorldAction.Reasons.NotAllowed;
            return tooClose;
        }

        reasonCode = null;
        return null;
    }

    /// <summary>
    /// The game's own distance check (<c>Placeable.IsTooCloseToOtherPlants</c>) against the plants in the bed now: null when
    /// the spot is free. A small allowance: the requester's game found it valid against the same plants.
    /// </summary>
    private static string TooCloseTo(GrowthMediumAspect.Instance bed, ItemType plantType, Vector3 position)
    {
        const float Allowance = 0.05f;
        float mine = RadiusOf(plantType);
        bool overlappingPlant = Singleton<GardenManager>.Instance.ProximityDetection == GardenManager.ProximityDetectionMode.OverlappingPlant;
        foreach (GardenableAspect.Instance other in bed.Plants)
        {
            GameObject shown = other?.ItemInstance?.ContextGameObject;
            Gardenable gardenable = shown != null ? shown.GetComponentInChildren<Gardenable>() : null;
            if (gardenable == null)
            {
                continue;
            }

            float distance = Vector3.Distance(position, gardenable.transform.position);
            bool tooClose = overlappingPlant
                ? distance < gardenable.NoPlantingRadius - Allowance || distance < mine - Allowance
                : distance < mine + gardenable.NoPlantingRadius - Allowance;
            if (tooClose)
            {
                return $"too close to the {GardenSync.NameOf(other.ItemInstance.ItemType)} (item {other.ItemInstance.ID}), {distance:0.00} m away";
            }
        }

        return null;
    }

    private static float RadiusOf(ItemType plantType)
    {
        GameObject prefab = plantType != null && plantType.TryGetAspect(out GardenableAspect aspect) ? aspect.Prefab : null;
        Gardenable gardenable = prefab != null ? prefab.GetComponent<TotS.Hub>()?.Gardenable : null;
        return gardenable != null ? gardenable.NoPlantingRadius : 0.55f;
    }

    public byte[] Apply(WorldAction request)
    {
        PlantData data = ReadRequest(request.Data);
        GrowthMediumAspect.Instance bed = GardenSync.FindBed(data.BedId);
        Item plant;
        s_Making = true;
        try
        {
            plant = bed.Plant(data.Type, data.Position, data.Rotation);
        }
        finally
        {
            s_Making = false;
        }

        DecidedForOthers++;
        Debug.Log($"[Garden] Planted a {GardenSync.NameOf(data.Type)} for {request.RequesterName}: item {plant.ID} in bed {data.BedId} ({request.AreaName}).");
        return ResultData(plant, data.Type, data.Position, data.Rotation, bed);
    }

    /// <summary>The authority's own player planted with the game's code (postfix of Plant): tell everyone.</summary>
    public static void AnnounceOwn(Item plant, ItemType plantType, Vector3 position, Quaternion rotation, GrowthMediumAspect.Instance bed, string areaKey, string areaName)
    {
        AnnouncedHere++;
        WorldActionService.Announce(WorldActionKind.GardenPlant, areaKey, areaName, plant.ID, ResultData(plant, plantType, position, rotation, bed),
            home: HomeRules.TagFor(bed.ItemInstance, areaKey));
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        PlantData data = ReadResult(result.Data);
        GardenableAspect.Instance existing = GardenSync.FindPlant(data.PlantId);
        if (existing != null)
        {
            if (!WorldActionService.IsAuthorityFor(result.AreaKey, result.Home))
            {
                GardenSync.SetState(existing, data.State);
            }

            return;
        }

        if (Show(data, out string why) != null)
        {
            ShownFromOthers++;
        }
        else if (Configs.Debug_TraceLogging)
        {
            Debug.Log($"[Garden] {result}: not shown here ({why}).");
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        PlantContext context = requestContext as PlantContext;
        PlantData data = ReadResult(result.Data);
        Item plant = GardenSync.FindItem(data.PlantId);
        string why = null;
        if (plant == null)
        {
            plant = Show(data, out why);
        }

        GrowthMediumAspect.Instance bed = GardenSync.FindBed(data.BedId);
        if (plant == null || bed == null)
        {
            Debug.LogWarning($"[Garden] {result}: planted by {result.DoneByName}, but not shown here ({why ?? "the bed is gone here"}).");
            return;
        }

        GrantedHere++;
        // The game's planted event, for this player: its quests (and the harness) see the seed planted
        Singleton<GardenManager>.Instance.NewPlaceableSeedPlantedEvent(plant, bed);
        Debug.Log($"[Garden] This player's {context?.Name ?? GardenSync.NameOf(data.Type)} is planted (item {data.PlantId}, decided by {result.DoneByName}).");
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        PlantContext context = requestContext as PlantContext;
        RefusedHere++;
        string name = context?.Name ?? "plant";
        LastRefusal = $"{name}: {refusal.ReasonCode} ({refusal.Reason}" + (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        GiveSeedBack(context, $"{refusal.ReasonCode}: {refusal.Reason}");
        GardenSync.PlayPlantFailSound();
    }

    private static void GiveSeedBack(PlantContext context, string why)
    {
        if (context?.Seed == null)
        {
            Debug.LogWarning($"[Garden] A planting was refused ({why}) and this game does not know its seed: nothing given back.");
            return;
        }

        Item seed = Variation.Default(context.Seed).CreateItem();
        Singleton<GameInventoryManager>.Instance.SeedBag.Add(seed, showGainedItemPrompt: false);
        Debug.Log($"[Garden] The {context.Name} was not planted ({why}): its seed is back in the seed bag.");
    }

    /// <summary>
    /// Makes the plant another game made, with its ID, in its bed here, with the game's own <c>Plant</c> (prefab, parent,
    /// streamed scene), then gives it that game's state. Null when the bed is not shown here (its area's copy brings the
    /// plant when this game loads it, G-12).
    /// </summary>
    private static Item Show(PlantData data, out string why)
    {
        why = null;
        GrowthMediumAspect.Instance bed = GardenSync.FindBed(data.BedId);
        if (bed == null || bed.ItemInstance.ContextGameObject == null)
        {
            why = bed == null ? $"no bed {data.BedId} here" : $"bed {data.BedId} is not shown here";
            return null;
        }

        if (data.Type == null)
        {
            why = $"no plant type {data.TypeId} here";
            return null;
        }

        ItemManager items = Singleton<ItemManager>.Instance;
        ulong counter = items.m_NextItemId;
        Item plant;
        items.m_NextItemId = data.PlantId;
        s_Making = true;
        try
        {
            plant = bed.Plant(data.Type, data.Position, data.Rotation);
        }
        finally
        {
            s_Making = false;
            items.m_NextItemId = counter;
        }

        if (plant.ID != data.PlantId)
        {
            Debug.LogWarning($"[Garden] The {GardenSync.NameOf(data.Type)} was made as item {plant.ID}, not {data.PlantId}.");
        }

        GardenSync.SetState(plant.GetAspect<GardenableAspect.Instance>(), data.State);
        return plant;
    }

    // ------------------------------------------------------------------ data

    private static byte[] ResultData(Item plant, ItemType plantType, Vector3 position, Quaternion rotation, GrowthMediumAspect.Instance bed)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(plant.ID);
            writer.Write(GardenSync.IdOf(plantType));
            WriteVector(writer, position);
            WriteRotation(writer, rotation);
            writer.Write(bed.ItemInstance.ID);
            GardenSync.WriteBytes(writer, GardenSync.StateOf(plant.GetAspect<GardenableAspect.Instance>()));
        }

        return stream.ToArray();
    }

    private static PlantData ReadRequest(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()), Encoding.UTF8);
        PlantData data = new PlantData { TypeId = reader.ReadString() };
        data.Type = GardenSync.TypeOf(data.TypeId);
        data.Position = ReadVector(reader);
        data.Rotation = ReadRotation(reader);
        data.BedId = reader.ReadUInt64();
        return data;
    }

    private static PlantData ReadResult(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()), Encoding.UTF8);
        PlantData data = new PlantData { PlantId = reader.ReadUInt64(), TypeId = reader.ReadString() };
        data.Type = GardenSync.TypeOf(data.TypeId);
        data.Position = ReadVector(reader);
        data.Rotation = ReadRotation(reader);
        data.BedId = reader.ReadUInt64();
        data.State = GardenSync.ReadBytes(reader);
        return data;
    }

    private static void WriteVector(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.x);
        writer.Write(v.y);
        writer.Write(v.z);
    }

    private static Vector3 ReadVector(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static void WriteRotation(BinaryWriter writer, Quaternion q)
    {
        writer.Write(q.x);
        writer.Write(q.y);
        writer.Write(q.z);
        writer.Write(q.w);
    }

    private static Quaternion ReadRotation(BinaryReader reader) => new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}

/// <summary>
/// Watering a garden bed in a shared world (backlog G-17). The can pours every frame it is held over soil
/// (<c>ToolWateringCan.UpdateWater</c>), and each frame adds a little water to every bed under the splash through
/// <c>GrowthMedium.AddWater</c>; the can's own water is each player's (every game empties only its own copy of the can).
/// <list type="bullet">
/// <item>The bed's area authority adds the water with the game's code; its pours are announced as the bed's level, at most
/// every <see cref="AnnounceEverySeconds"/> and when the pour stops (<c>GrowthMedium.WateringStopped</c>).</item>
/// <item>Any other game adds nothing: it collects the pour per bed and asks for it, one request out per bed at a time (the
/// next carries what was poured meanwhile). The authority adds it to the bed and broadcasts the bed's new level.</item>
/// <item>Every game takes the level (the authority's own stays as it is). The game's "watered" event
/// (<c>GardenManager.PlantWateredEvent</c>: quests that ask for watered plants) is raised on the game whose pour made the
/// bed watered: the authority's own by the game, a requester's by its <see cref="Grant"/>.</item>
/// </list>
/// Request data: <c>[amount: float]</c>. Result data: <c>[level: float][made it watered: bool]</c>.
/// </summary>
public sealed class GardenWaterHandler : IWorldActionHandler
{
    /// <summary>A requester sends a bed's pour once it has collected it this long (or at once when the pour stops).</summary>
    public const float SendEverySeconds = 0.15f;

    /// <summary>The authority tells the others its own pour at most this often per bed (and when the pour stops).</summary>
    public const float AnnounceEverySeconds = 0.25f;

    private sealed class Batch
    {
        public ulong Bed;
        public string AreaKey;
        public string AreaName;
        public float Amount;
        public float Since;
    }

    private sealed class OwnPour
    {
        public string AreaKey;
        public string AreaName;
        public float LastAnnounced = float.MinValue;
        public bool Unannounced;
    }

    private static readonly Dictionary<ulong, Batch> s_Batches = new Dictionary<ulong, Batch>();
    private static readonly Dictionary<ulong, OwnPour> s_OwnPours = new Dictionary<ulong, OwnPour>();

    public WorldActionKind Kind => WorldActionKind.GardenWater;

    public static int Requested { get; private set; }
    public static float AmountRequested { get; private set; }
    public static int GrantedHere { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int AppliedFromOthers { get; private set; }
    public static string LastRefusal { get; private set; } = "";

    /// <summary>Water collected here and not asked for yet, over every bed.</summary>
    public static float Unsent => s_Batches.Values.Sum(b => b.Amount);

    // ------------------------------------------------------------------ the requester

    /// <summary>Prefix half on a game that does not decide the bed's area: collects the pour; the bed gets nothing here yet.</summary>
    public static void Pour(GrowthMediumAspect.Instance bed, float amount, string areaKey, string areaName)
    {
        if (amount <= 0f)
        {
            return;
        }

        ulong id = bed.ItemInstance.ID;
        if (!s_Batches.TryGetValue(id, out Batch batch))
        {
            batch = new Batch { Bed = id };
            s_Batches[id] = batch;
        }

        if (batch.Amount <= 0f)
        {
            batch.Since = Time.realtimeSinceStartup;
        }

        batch.Amount += amount;
        batch.AreaKey = areaKey;
        batch.AreaName = areaName;
        TrySend(batch, now: false);
    }

    /// <summary>The pour on this bed stopped (<c>GrowthMedium.WateringStopped</c>): send what is left, or announce the authority's last.</summary>
    public static void Stopped(ulong bedId)
    {
        if (s_Batches.TryGetValue(bedId, out Batch batch))
        {
            TrySend(batch, now: true);
        }

        if (s_OwnPours.TryGetValue(bedId, out OwnPour own) && own.Unannounced)
        {
            GrowthMediumAspect.Instance bed = GardenSync.FindBed(bedId);
            if (bed != null)
            {
                AnnounceOwn(bedId, bed, own);
            }
        }
    }

    private static void TrySend(Batch batch, bool now)
    {
        if (batch.Amount <= 0f || WorldActionService.HasPending(WorldActionKind.GardenWater, batch.Bed))
        {
            return; // nothing to send, or the answer to the last is on its way: this goes with the next
        }

        if (!now && Time.realtimeSinceStartup - batch.Since < SendEverySeconds)
        {
            return;
        }

        float amount = batch.Amount;
        if (WorldActionService.Request(WorldActionKind.GardenWater, batch.AreaKey, batch.AreaName, batch.Bed, BitConverter.GetBytes(amount), amount,
                HomeRules.TagFor(GardenSync.FindItem(batch.Bed), batch.AreaKey)))
        {
            batch.Amount = 0f;
            Requested++;
            AmountRequested += amount;
        }
        else if (!WorldActionService.InSharedWorld)
        {
            batch.Amount = 0f; // the room ended: this pour is lost, as a pour on no soil
        }
    }

    // ------------------------------------------------------------------ the authority

    public string Validate(WorldAction action, out string reasonCode)
    {
        GrowthMediumAspect.Instance bed = GardenSync.FindBed(action.Target);
        if (bed == null || bed.ItemInstance.ContextGameObject == null)
        {
            reasonCode = WorldAction.Reasons.Gone;
            return bed == null ? "the bed is gone" : "the bed is not in the world here";
        }

        if (action.Data == null || action.Data.Length < 4 || !(BitConverter.ToSingle(action.Data, 0) > 0f))
        {
            reasonCode = WorldAction.Reasons.Unknown;
            return "no water in the request";
        }

        reasonCode = null;
        return null;
    }

    public byte[] Apply(WorldAction request)
    {
        GrowthMediumAspect.Instance bed = GardenSync.FindBed(request.Target);
        bool wasWatered = bed.IsWatered;
        bed.AddWater(BitConverter.ToSingle(request.Data, 0));
        DecidedForOthers++;
        return ResultData(bed.WaterLevel, !wasWatered && bed.IsWatered);
    }

    /// <summary>The authority's own player poured on this bed this frame (postfix of <c>GrowthMedium.AddWater</c>).</summary>
    public static void OwnPoured(GrowthMediumAspect.Instance bed, string areaKey, string areaName)
    {
        ulong id = bed.ItemInstance.ID;
        if (!s_OwnPours.TryGetValue(id, out OwnPour own))
        {
            own = new OwnPour();
            s_OwnPours[id] = own;
        }

        own.AreaKey = areaKey;
        own.AreaName = areaName;
        own.Unannounced = true;
        if (Time.realtimeSinceStartup - own.LastAnnounced >= AnnounceEverySeconds)
        {
            AnnounceOwn(id, bed, own);
        }
    }

    private static void AnnounceOwn(ulong id, GrowthMediumAspect.Instance bed, OwnPour own)
    {
        own.Unannounced = false;
        own.LastAnnounced = Time.realtimeSinceStartup;
        if (!WorldActionService.InSharedWorld)
        {
            return;
        }

        AnnouncedHere++;
        WorldActionService.Announce(WorldActionKind.GardenWater, own.AreaKey, own.AreaName, id, ResultData(bed.WaterLevel, false),
            home: HomeRules.TagFor(GardenSync.FindItem(id), own.AreaKey));
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        if (WorldActionService.IsAuthorityFor(result.AreaKey, result.Home))
        {
            return; // the authority's own bed is the level
        }

        GrowthMediumAspect.Instance bed = GardenSync.FindBed(result.Target);
        if (bed == null || result.Data == null || result.Data.Length < 4)
        {
            return;
        }

        bed.m_WaterLevel = BitConverter.ToSingle(result.Data, 0);
        AppliedFromOthers++;
    }

    public void Grant(WorldAction result, object requestContext)
    {
        GrantedHere++;
        GrowthMediumAspect.Instance bed = GardenSync.FindBed(result.Target);
        bool madeWatered = result.Data != null && result.Data.Length >= 5 && result.Data[4] != 0;
        if (bed != null && madeWatered)
        {
            // This player's pour made the bed watered: the game's event for it, here (quests that ask for watered plants)
            bed.m_WaterLevel = BitConverter.ToSingle(result.Data, 0);
            Singleton<GardenManager>.Instance.PlantWateredEvent(bed.Plants);
            Debug.Log($"[Garden] This player's pour made bed {result.Target} watered ({bed.WaterLevel:0.##}).");
        }

        if (s_Batches.TryGetValue(result.Target, out Batch batch))
        {
            TrySend(batch, now: true); // what was poured while this one was out
        }
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        RefusedHere++;
        LastRefusal = $"bed {refusal.Target}: {refusal.ReasonCode} ({refusal.Reason})";
        if (!s_Batches.TryGetValue(refusal.Target, out Batch batch))
        {
            return;
        }

        if (refusal.ReasonCode == WorldAction.Reasons.Gone)
        {
            s_Batches.Remove(refusal.Target);
            return;
        }

        TrySend(batch, now: true);
    }

    private static byte[] ResultData(float level, bool madeWatered)
    {
        byte[] data = new byte[5];
        Buffer.BlockCopy(BitConverter.GetBytes(level), 0, data, 0, 4);
        data[4] = madeWatered ? (byte)1 : (byte)0;
        return data;
    }
}

/// <summary>
/// Harvesting a plant, or digging one up with the removal tool, in a shared world (backlog G-17). The game's Use runs
/// <c>Gardenable.Interact</c> once its <c>AllowInteraction</c> has allowed it (ripe, and the produce fits the backpack; or
/// the removal tool in hand).
/// <list type="bullet">
/// <item>The bed's area authority harvests with the game's code and announces the plant's state after it (or that it went).</item>
/// <item>Any other game asks instead and changes nothing. The authority checks the plant is there and ripe, does the plant's
/// half (<c>GardenableAspect.Instance.Harvest</c>: back to growing its crop, or gone after its last harvest; a dug-up plant
/// goes), and broadcasts it. The harvester's <see cref="Grant"/> runs the game's own <c>Interact</c> for its player: the
/// produce (made in its own ID range, G-09) and any seeds into its backpack and seed bag with the "item gained" prompts,
/// gardening club XP and the game's harvested event (quests). If the plant is no longer shown there, the produce is made
/// from what the authority saw.</item>
/// <item>Every game then gives the plant the authority's state, or removes it.</item>
/// </list>
/// Request data: <c>[dig up: bool]</c>. Result data: <c>[dig up: bool][gone: bool][produce type: string][quality: int32]
/// [yield: int32][plant state]</c>.
/// </summary>
public sealed class GardenHarvestHandler : IWorldActionHandler, IWorldActionLateGrant
{
    private sealed class HarvestContext
    {
        public string Name;
        public Vector3 Position;
    }

    private struct HarvestData
    {
        public bool DigUp;
        public bool Gone;
        public ItemType Produce;
        public int Quality;
        public int Yield;
        public byte[] State;
    }

    // While the requester's game runs the game's own Interact for a granted harvest
    private static bool s_Granting;

    public WorldActionKind Kind => WorldActionKind.GardenHarvest;

    public static bool Granting => s_Granting;

    public static int Requested { get; private set; }
    public static int GrantedHere { get; private set; }
    /// <summary>Answers that came after this game had given up on them, acted on late (BUG-89).</summary>
    public static int GrantedLate { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static string LastRefusal { get; private set; } = "";

    // ------------------------------------------------------------------ the requester

    /// <summary>Prefix half on a game that does not decide the plant's area: asks the authority, harvests nothing yet.</summary>
    public static void RequestHarvest(Gardenable gardenable, Item plant, bool digUp, string areaKey, string areaName)
    {
        if (WorldActionService.HasPending(WorldActionKind.GardenHarvest, plant.ID))
        {
            return; // asked already: the answer is on its way
        }

        HarvestContext context = new HarvestContext { Name = GardenSync.NameOf(plant.ItemType), Position = gardenable.transform.position };
        if (WorldActionService.Request(WorldActionKind.GardenHarvest, areaKey, areaName, plant.ID, new[] { digUp ? (byte)1 : (byte)0 }, context, HomeRules.TagFor(plant, areaKey)))
        {
            Requested++;
        }
    }

    // ------------------------------------------------------------------ the authority

    public string Validate(WorldAction action, out string reasonCode)
    {
        Item plant = GardenSync.FindItem(action.Target);
        GardenableAspect.Instance aspect = plant?.GetAspect<GardenableAspect.Instance>();
        if (aspect == null || plant.ContextGameObject == null)
        {
            reasonCode = WorldAction.Reasons.Gone;
            return aspect == null ? "the plant is gone" : "the plant is not in the world here";
        }

        bool digUp = action.Data != null && action.Data.Length > 0 && action.Data[0] != 0;
        if (!digUp && !(aspect.IsPlanted && aspect.IsHarvestable))
        {
            reasonCode = WorldAction.Reasons.Gone;
            return $"the {GardenSync.NameOf(plant.ItemType)} is not ripe (harvested already)";
        }

        reasonCode = null;
        return null;
    }

    public byte[] Apply(WorldAction request)
    {
        Item plant = GardenSync.FindItem(request.Target);
        GardenableAspect.Instance aspect = plant.GetAspect<GardenableAspect.Instance>();
        bool digUp = request.Data != null && request.Data.Length > 0 && request.Data[0] != 0;
        ItemType produce = aspect.Aspect.HarvestedItemType;
        int quality = aspect.HarvestableQuality;
        int yield = aspect.Aspect.HarvestYield;
        bool gone = digUp || !aspect.Harvest(out _, out _);
        byte[] state = gone ? null : GardenSync.StateOf(aspect);
        if (gone)
        {
            Singleton<ItemManager>.Instance.DestroyItem(plant);
        }

        DecidedForOthers++;
        Debug.Log($"[Garden] {(digUp ? "Dug up" : "Harvested")} the {GardenSync.NameOf(plant.ItemType)} (item {request.Target}) for {request.RequesterName}" +
                  (digUp ? "." : gone ? ": its last harvest, the plant is gone." : ": it grows its crop again."));
        return ResultData(digUp, gone, produce, quality, yield, state);
    }

    /// <summary>The authority's own player harvested (or dug up) with the game's code (postfix of Interact): tell everyone.</summary>
    public static void AnnounceOwn(ulong id, bool digUp, ItemType produce, int quality, int yield, string areaKey, string areaName, string home = null)
    {
        GardenableAspect.Instance aspect = GardenSync.FindPlant(id);
        AnnouncedHere++;
        WorldActionService.Announce(WorldActionKind.GardenHarvest, areaKey, areaName, id,
            ResultData(digUp, aspect == null, produce, quality, yield, aspect != null ? GardenSync.StateOf(aspect) : null), home: home);
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        HarvestData data = ReadResult(result.Data);
        Item plant = GardenSync.FindItem(result.Target);
        if (plant == null)
        {
            return; // gone here already, or never shown
        }

        if (data.Gone)
        {
            Singleton<ItemManager>.Instance.DestroyItem(plant);
        }
        else if (!WorldActionService.IsAuthorityFor(result.AreaKey, result.Home))
        {
            GardenSync.SetState(plant.GetAspect<GardenableAspect.Instance>(), data.State);
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        HarvestContext context = requestContext as HarvestContext;
        HarvestData data = ReadResult(result.Data);
        GrantedHere++;
        if (data.DigUp)
        {
            return; // digging up gives nothing; every game removes the plant
        }

        Item plant = GardenSync.FindItem(result.Target);
        GardenableAspect.Instance aspect = plant?.GetAspect<GardenableAspect.Instance>();
        Gardenable gardenable = plant?.ContextGameObject != null ? plant.ContextGameObject.GetComponentInChildren<Gardenable>() : null;
        if (gardenable != null && aspect != null && aspect.IsPlanted && aspect.IsHarvestable)
        {
            // The game's own harvest, for this player: produce into its backpack and seeds into its seed bag (with the
            // "item gained" prompts), gardening club XP and the PlantHarvested event; the plant's own half is redone with the
            // authority's state just after (ApplyResult)
            s_Granting = true;
            try
            {
                gardenable.Interact(null);
            }
            finally
            {
                s_Granting = false;
            }

            return;
        }

        // The plant is no longer shown here, or not ripe here: make the produce from what the authority saw
        if (data.Produce == null || data.Yield <= 0)
        {
            Debug.LogWarning($"[Garden] {result}: granted, but this game does not know what it gave; nothing given.");
            return;
        }

        List<Variation> variations = Enumerable.Range(0, data.Yield).Select(_ => new Variation(data.Produce, data.Quality)).ToList();
        IList<Item> produce = Variation.CreateItems(variations);
        Singleton<GameInventoryManager>.Instance.Backpack.AddRange(produce, showGainedItemPrompt: true);
        Singleton<GardenManager>.Instance.NewPlantHarvestedEvent(produce);
        Debug.Log($"[Garden] {result}: the {context?.Name ?? data.Produce.name} is not shown here; its produce was made from the result ({data.Yield} × {data.Produce.name}, quality {data.Quality}).");
    }

    /// <summary>
    /// BUG-89 (E-6.2): the authority harvested the plant for this player after this game had given up on the answer: the
    /// plant is harvested for everyone (ApplyResult), so the produce is this player's, as <see cref="Grant"/> gives it.
    /// </summary>
    public void GrantLate(WorldAction result, object requestContext)
    {
        GrantedLate++;
        Debug.LogWarning($"[Garden] {result}: the answer came after this game had given up on it; harvesting now.");
        Grant(result, requestContext);
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        HarvestContext context = requestContext as HarvestContext;
        RefusedHere++;
        string name = context?.Name ?? $"item {refusal.Target}";
        LastRefusal = $"{name}: {refusal.ReasonCode} ({refusal.Reason}" + (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        Debug.Log($"[Garden] This player's harvest of the {name} was refused: {refusal.ReasonCode} ({refusal.Reason}).");
    }

    private static byte[] ResultData(bool digUp, bool gone, ItemType produce, int quality, int yield, byte[] state)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(digUp);
            writer.Write(gone);
            writer.Write(GardenSync.IdOf(produce));
            writer.Write(quality);
            writer.Write(yield);
            GardenSync.WriteBytes(writer, state);
        }

        return stream.ToArray();
    }

    private static HarvestData ReadResult(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()), Encoding.UTF8);
        HarvestData data = new HarvestData { DigUp = reader.ReadBoolean(), Gone = reader.ReadBoolean() };
        data.Produce = GardenSync.TypeOf(reader.ReadString());
        data.Quality = reader.ReadInt32();
        data.Yield = reader.ReadInt32();
        data.State = GardenSync.ReadBytes(reader);
        return data;
    }
}

/// <summary>
/// A garden bed's day (backlog G-17). At a date change every placed bed takes the day's rain, grows its plants
/// (<c>GardenableAspect.Instance.UpdatePlantGrowth</c>: by the season and whether the bed is watered, with a random draw for
/// quality) and loses a day of water (<c>GrowthMediumAspect.Instance.DateChanged</c>).
/// <list type="bullet">
/// <item>The bed's area authority does that with the game's code and announces the bed's state after it, with every
/// plant's.</item>
/// <item>A game that shows the bed but does not decide its area skips the game's own day for it
/// (<c>GrowthMediumAspect_Patches</c>) and takes the authority's state when it comes; a bed it does not show grows as the
/// game does, and its area's copy (G-12) replaces it when the area loads.</item>
/// </list>
/// Result data: <c>[bed state][plant count: int32]([plant ID: uint64][plant state])...</c>
/// </summary>
public sealed class GardenDayHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.GardenDay;

    public static int AnnouncedHere { get; private set; }
    public static int AppliedFromOthers { get; private set; }
    public static int SkippedHere { get; private set; }
    public static string LastApplied { get; private set; } = "";

    /// <summary>A game that does not decide the bed's area skipped the game's own day for it (prefix of DateChanged).</summary>
    public static void CountSkipped() => SkippedHere++;

    /// <summary>The authority grew the bed's plants for the new day (postfix of DateChanged): tell everyone.</summary>
    public static void AnnounceDay(GrowthMediumAspect.Instance bed, string areaKey, string areaName)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            GardenSync.WriteBytes(writer, GardenSync.StateOf(bed));
            List<GardenableAspect.Instance> plants = bed.Plants.Where(p => p?.ItemInstance != null).ToList();
            writer.Write(plants.Count);
            foreach (GardenableAspect.Instance plant in plants)
            {
                writer.Write(plant.ItemInstance.ID);
                GardenSync.WriteBytes(writer, GardenSync.StateOf(plant));
            }
        }

        AnnouncedHere++;
        WorldActionService.Announce(WorldActionKind.GardenDay, areaKey, areaName, bed.ItemInstance.ID, stream.ToArray(), home: HomeRules.TagFor(bed.ItemInstance, areaKey));
    }

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = WorldAction.Reasons.NotAllowed;
        return "a bed's day is announced by its area's authority, never asked for";
    }

    public byte[] Apply(WorldAction request) => Array.Empty<byte>();

    public void ApplyResult(WorldAction result)
    {
        if (WorldActionService.IsAuthorityFor(result.AreaKey, result.Home))
        {
            return;
        }

        GrowthMediumAspect.Instance bed = GardenSync.FindBed(result.Target);
        using BinaryReader reader = new BinaryReader(new MemoryStream(result.Data ?? Array.Empty<byte>()), Encoding.UTF8);
        byte[] bedState = GardenSync.ReadBytes(reader);
        int count = reader.ReadInt32();
        int applied = 0;
        int missing = 0;
        for (int i = 0; i < count; i++)
        {
            ulong id = reader.ReadUInt64();
            byte[] state = GardenSync.ReadBytes(reader);
            Item item = GardenSync.FindItem(id);
            GardenableAspect.Instance plant = item?.GetAspect<GardenableAspect.Instance>();
            if (plant == null)
            {
                missing++;
                continue;
            }

            bool wasRipe = plant.IsHarvestable;
            GardenSync.SetState(plant, state);
            applied++;
            if (!wasRipe && plant.IsHarvestable && item.ContextGameObject != null)
            {
                Singleton<GardenManager>.Instance.GardenableFullGrown(item); // as GrowOneDay raises it (the encyclopedia's "grown")
            }
        }

        if (bed != null)
        {
            GardenSync.SetState(bed, bedState);
        }

        AppliedFromOthers++;
        LastApplied = $"bed {result.Target} ({result.AreaName}) from {result.DoneByName}: water {(bed != null ? bed.WaterLevel.ToString("0.##") : "?")}, " +
                      $"{applied} plant(s)" + (missing > 0 ? $", {missing} not here" : "") + (bed == null ? "; the bed is not here" : "");
        Debug.Log($"[Garden] The day of {LastApplied}.");
    }

    public void Grant(WorldAction result, object requestContext)
    {
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
    }
}
