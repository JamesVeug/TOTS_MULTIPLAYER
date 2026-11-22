using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Data;
using TotS.Fishing;
using TotS.Items;
using TotS.Streaming;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// One fishing location's fish shadows as its area's authority has them (backlog A-07, the data of a
/// <see cref="WorldActionKind.FishingSpots"/>): its catch count this day period, its caps, and each shadow's fish, place,
/// heading, the point it swims to and who holds it.
/// <code>
/// [format: byte = 1][location: byte][day period: int32][caught: int32][max: int32][max shown: int32][count: byte]
/// ([key: uint32][fish: uint32, FNV-1a of its item type's SerialisedID][quality: byte][weight: float]
///  [position: 3 × float][yaw: float][swims to: 3 × float][holder actor: int32][behaviour: byte])...
/// </code>
/// </summary>
public sealed class FishSpotState
{
    private const byte Format = 1;

    public sealed class Shadow
    {
        public uint Key;
        public uint Fish;
        public byte Quality;
        public float Weight;
        public Vector3 Position;
        public float Yaw;
        public Vector3 Target;
        public int Holder;
        public byte Behaviour;
    }

    public byte Location;
    public int DayPeriod;
    public int Caught;
    public int Max;
    public int MaxShown;
    public readonly List<Shadow> Shadows = new List<Shadow>();

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(Location);
            writer.Write(DayPeriod);
            writer.Write(Caught);
            writer.Write(Max);
            writer.Write(MaxShown);
            int count = Math.Min(Shadows.Count, byte.MaxValue);
            writer.Write((byte)count);
            for (int i = 0; i < count; i++)
            {
                Shadow s = Shadows[i];
                writer.Write(s.Key);
                writer.Write(s.Fish);
                writer.Write(s.Quality);
                writer.Write(s.Weight);
                WriteVector(writer, s.Position);
                writer.Write(s.Yaw);
                WriteVector(writer, s.Target);
                writer.Write(s.Holder);
                writer.Write(s.Behaviour);
            }
        }

        return stream.ToArray();
    }

    public static FishSpotState Deserialize(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"fishing spots format {format}, this version reads {Format}");
        }

        FishSpotState state = new FishSpotState
        {
            Location = reader.ReadByte(),
            DayPeriod = reader.ReadInt32(),
            Caught = reader.ReadInt32(),
            Max = reader.ReadInt32(),
            MaxShown = reader.ReadInt32(),
        };
        int count = reader.ReadByte();
        for (int i = 0; i < count; i++)
        {
            state.Shadows.Add(new Shadow
            {
                Key = reader.ReadUInt32(),
                Fish = reader.ReadUInt32(),
                Quality = reader.ReadByte(),
                Weight = reader.ReadSingle(),
                Position = ReadVector(reader),
                Yaw = reader.ReadSingle(),
                Target = ReadVector(reader),
                Holder = reader.ReadInt32(),
                Behaviour = reader.ReadByte(),
            });
        }

        return state;
    }

    internal static void WriteVector(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.x);
        writer.Write(v.y);
        writer.Write(v.z);
    }

    internal static Vector3 ReadVector(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}

/// <summary>
/// What a fishing action asks or did (backlog A-07, the data of a <see cref="WorldActionKind.Fishing"/>).
/// <code>
/// [format: byte = 1][op: byte][location: byte][key: uint32][caught: bool][position: 3 × float][yaw: float]
/// [swims to: 3 × float][holder actor: int32][holder name: string][fish: string]
/// </code>
/// </summary>
public sealed class FishAction
{
    private const byte Format = 1;

    public enum Op : byte
    {
        /// <summary>A shadow noticed a player's lure: it is that player's until they release it or it is retired.</summary>
        Claim = 1,

        /// <summary>The holder's shadow lost interest (the lure moved, the fisher gave up): it wanders on from where it is.</summary>
        Release = 2,

        /// <summary>The holder's shadow bit and is gone: landed (<see cref="FishAction.Caught"/>, counts against the cap) or got away.</summary>
        Retire = 3,

        /// <summary>A game that does not decide the location asks for its state (it loaded it, or its own day reset it).</summary>
        State = 4,
    }

    public Op Kind;
    public byte Location;
    public uint Key;
    public bool Caught;
    public Vector3 Position;
    public float Yaw;
    public Vector3 Target;
    public int Holder;
    public string HolderName = "";
    public string Fish = "";

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write((byte)Kind);
            writer.Write(Location);
            writer.Write(Key);
            writer.Write(Caught);
            FishSpotState.WriteVector(writer, Position);
            writer.Write(Yaw);
            FishSpotState.WriteVector(writer, Target);
            writer.Write(Holder);
            writer.Write(HolderName ?? "");
            writer.Write(Fish ?? "");
        }

        return stream.ToArray();
    }

    public static FishAction Deserialize(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"fishing action format {format}, this version reads {Format}");
        }

        return new FishAction
        {
            Kind = (Op)reader.ReadByte(),
            Location = reader.ReadByte(),
            Key = reader.ReadUInt32(),
            Caught = reader.ReadBoolean(),
            Position = FishSpotState.ReadVector(reader),
            Yaw = reader.ReadSingle(),
            Target = FishSpotState.ReadVector(reader),
            Holder = reader.ReadInt32(),
            HolderName = reader.ReadString(),
            Fish = reader.ReadString(),
        };
    }

    /// <summary>A world action's target: [location: 8 bits][op: 8 bits][shadow key: 32 bits], so each op of a shadow has its own pending request.</summary>
    public static ulong TargetOf(byte location, Op op, uint key) => ((ulong)location << 40) | ((ulong)(byte)op << 32) | key;
}

/// <summary>
/// Fishing in a shared world (backlog A-07; <c>docs/systems/16-world-actions.md</c>, Fishing). The player fishing plays the
/// whole minigame on their own game; the fish shadows of a location (<see cref="FishingLocation"/>, its
/// <see cref="MysteryFishable"/>s) are its area's authority's:
/// <list type="bullet">
/// <item>The authority spawns, moves and retires them with the game's code and announces the location's whole state
/// (<see cref="FishSpotState"/>) when anything changes and every <see cref="HeartbeatSeconds"/>.</item>
/// <item>Every other game with the location loaded skips its own spawning (<c>Fishing_Patches</c>) and makes its shadows
/// match (<see cref="ApplyState"/>): makes the ones it lacks with the authority's fish, removes the others, swims them to the
/// authority's points (its own <c>ChangeDirection</c> is skipped, and so is its retiring of a shadow that reached its points)
/// and puts one back where the authority has it when it is more than <see cref="SnapMetres"/> off.</item>
/// <item>A shadow that notices a player's lure is claimed for that player (<see cref="FishingHandler"/>, op Claim: the
/// authority decides, the first claim wins). A claimed shadow waits where it is on every other game and no other lure draws it.
/// The holder's game says how it ended: Release (it lost interest) or Retire (it bit: landed or got away).</item>
/// </list>
/// Each shadow has a key, the same on every game: [actor number of the game that spawned it: 8 bits][counter: 24 bits].
/// </summary>
public static class FishingSync
{
    /// <summary>The authority announces each location it decides at least this often.</summary>
    public const float HeartbeatSeconds = 10f;

    /// <summary>A change is announced at most this often per location.</summary>
    public const float DirtySeconds = 0.25f;

    /// <summary>A game that does not decide a location asks for its state when it has had none for this long.</summary>
    public const float StaleSeconds = 25f;

    /// <summary>A mirrored shadow further than this from the authority's place is put there.</summary>
    public const float SnapMetres = 1f;

    private sealed class LocationInfo
    {
        public FishingLocation Location;
        public string AreaKey = "";
        public string AreaName = "";
        public bool AreaFound;
        public float EnabledAt;
        public bool Dirty;
        public float LastSentAt = -100f;
        public float LastStateAt = -100f;
        public float LastAskedAt = -100f;
        public int StatesApplied;
        public int StatesSent;
        public int DecidesFrame = -1;
        public bool DecidesValue;
        public float KeptOnUntil = -100f; // switched on for a request (BUG-74): stays on until then whoever is near
    }

    /// <summary>A shadow the local fisher held came to an end this frame: told to the authority at the end of the frame.</summary>
    private sealed class PendingEnd
    {
        public FishAction.Op Op;
        public FishingLocation Location;
        public MysteryFishable Fish;
        public uint Key;
        public string FishName;
        public bool Caught;
    }

    private static readonly Dictionary<FishingLocation, LocationInfo> s_Locations = new Dictionary<FishingLocation, LocationInfo>();
    private static readonly Dictionary<MysteryFishable, uint> s_KeyOf = new Dictionary<MysteryFishable, uint>();
    private static readonly Dictionary<uint, MysteryFishable> s_ByKey = new Dictionary<uint, MysteryFishable>();
    private static readonly Dictionary<uint, int> s_Holders = new Dictionary<uint, int>();

    // The holder the authority's last state gave for a shadow this game's player was claiming (kept while the claim is out)
    private static readonly Dictionary<uint, int> s_AuthorityHolder = new Dictionary<uint, int>();
    private static readonly List<PendingEnd> s_PendingEnds = new List<PendingEnd>();

    // Shadows the local fisher's game retired (a fish that bit), with when: a state the authority sent before it heard of it
    // must not make them again
    private static readonly Dictionary<uint, float> s_RetiredHere = new Dictionary<uint, float>();
    private const float RetiredMemorySeconds = 5f;
    private static readonly Dictionary<uint, FishableDatabase.FishableDatabaseEntry> s_FishByHash = new Dictionary<uint, FishableDatabase.FishableDatabaseEntry>();
    private static uint s_NextKey;

    // While this mod makes or removes a shadow to match the authority's (the game's own retire and spawn hooks stay quiet)
    private static bool s_Mirroring;

    /// <summary>The holder value for "another player, not known yet" (a refused claim, until the next state).</summary>
    public const int SomeoneElse = -1;

    // ---- counts for the status
    public static int ClaimsRequested { get; private set; }
    public static int ClaimsGranted { get; internal set; }
    public static int ClaimsRefused { get; private set; }
    public static int ClaimsRefusedAfterHook { get; private set; }
    public static int ClaimsOwn { get; private set; }
    public static int ReleasesSent { get; private set; }
    public static int RetiresSent { get; private set; }
    public static int CatchesSent { get; private set; }
    public static int StatesAnnounced { get; private set; }
    public static int StatesApplied { get; private set; }
    public static int StatesAsked { get; private set; }
    public static int MirrorsMade { get; private set; }
    public static int MirrorsRemoved { get; private set; }
    public static int MirrorsSnapped { get; private set; }
    public static int FishChanged { get; private set; }
    public static int SpawnsSkipped { get; private set; }
    public static int ApproachesBlocked { get; private set; }
    public static int SwitchedOnForRequests { get; private set; }
    public static string LastNotLoaded { get; private set; } = "";
    public static int DecidedForOthers { get; internal set; }
    public static int CatchesCounted { get; internal set; }
    public static string LastRefusal { get; private set; } = "";
    public static string LastAction { get; internal set; } = "";

    private static float Now => Time.realtimeSinceStartup;

    private static int LocalActor => WorldActionService.LocalActorNumber;

    private static void Log(string text) => Debug.Log("[Fishing] " + text);

    // ------------------------------------------------------------------ locations

    public static IEnumerable<FishingLocation> Locations => s_Locations.Keys.Where(l => l != null && l.isActiveAndEnabled);

    public static void OnLocationEnabled(FishingLocation location)
    {
        if (location == null)
        {
            return;
        }

        if (!s_Locations.TryGetValue(location, out LocationInfo info))
        {
            s_Locations[location] = info = new LocationInfo { Location = location };
        }

        info.EnabledAt = Now;
        info.LastStateAt = -100f;
        info.Dirty = true;
    }

    public static void OnLocationDestroyed(FishingLocation location)
    {
        if (!ReferenceEquals(location, null))
        {
            s_Locations.Remove(location);
        }
    }

    private static LocationInfo Info(FishingLocation location)
    {
        if (!s_Locations.TryGetValue(location, out LocationInfo info))
        {
            s_Locations[location] = info = new LocationInfo { Location = location, EnabledAt = Now };
        }

        // A location's scene may not be known to the streaming yet as it wakes up: looked for until found, then kept
        if (!info.AreaFound)
        {
            if (TryFindArea(location, out string key, out string name))
            {
                info.AreaKey = key;
                info.AreaName = name;
                info.AreaFound = true;
            }
            else
            {
                info.AreaKey = "";
                info.AreaName = location.FishingLocationID + " (no streamed area)";
                if (Now - info.EnabledAt > 5f)
                {
                    info.AreaFound = true; // in no streamed scene: the host's (a global location)
                    Log($"{location.FishingLocationID}: in no streamed scene; the host decides it.");
                }
            }
        }

        return info;
    }

    private static bool TryFindArea(FishingLocation location, out string key, out string name)
    {
        if (WorldActionService.TryGetArea(location.gameObject, out key, out name))
        {
            return true;
        }

        StreamedScene streamed = location.GetComponentInParent<StreamedScene>();
        if (streamed == null && location.gameObject.scene.IsValid() && location.gameObject.scene.isLoaded)
        {
            foreach (GameObject root in location.gameObject.scene.GetRootGameObjects())
            {
                streamed = root.GetComponentInChildren<StreamedScene>(true);
                if (streamed != null)
                {
                    break;
                }
            }
        }

        StreamingScene scene = streamed != null ? streamed.StreamingScene : null;
        if (scene != null && !string.IsNullOrEmpty(scene.m_Key))
        {
            key = scene.m_Key;
            name = AreaClaimService.SceneName(scene, key);
            return true;
        }

        key = null;
        name = null;
        return false;
    }

    /// <summary>The location's area key ("" for a location in no streamed scene) and name.</summary>
    public static string AreaKeyOf(FishingLocation location, out string areaName)
    {
        LocationInfo info = Info(location);
        areaName = info.AreaName;
        return info.AreaKey;
    }

    /// <summary>Whether this game decides the location's shadows (true outside a shared world). Cached for the frame.</summary>
    public static bool Decides(FishingLocation location)
    {
        if (location == null || !WorldActionService.InSharedWorld)
        {
            return true;
        }

        LocationInfo info = Info(location);
        if (info.DecidesFrame != Time.frameCount)
        {
            info.DecidesFrame = Time.frameCount;
            info.DecidesValue = WorldActionService.IsAuthorityFor(info.AreaKey);
        }

        return info.DecidesValue;
    }

    /// <summary>
    /// BUG-74: how much further from a remote hobbit than from its own the game keeps a location on. A remote hobbit is shown
    /// about 0.4 s behind its owner (and the game checks the distance now and then), so the owner's game switched a location
    /// on, and asked the authority for its state or claimed a shadow, before the authority's game had it on: refused as
    /// "not loaded here".
    /// </summary>
    public const float RemoteMarginMetres = 15f;

    /// <summary>How long a location switched on for a request stays on whoever is near (BUG-74).</summary>
    public const float KeepOnSeconds = 15f;

    /// <summary>Whether a request switched the location on and the time it stays on has not run out (BUG-74).</summary>
    public static bool KeptOn(FishingLocation location) =>
        location != null && s_Locations.TryGetValue(location, out LocationInfo info) && info.KeptOnUntil > Now;

    /// <summary>
    /// The location a request names, switched on first when this game has it loaded but off (BUG-74): a request means a
    /// player is at it, whatever the distance check here says yet. It then stays on for <see cref="KeepOnSeconds"/>.
    /// </summary>
    public static FishingLocation FindLocationForRequest(byte location, string areaKey, string requester)
    {
        FishingLocation found = FindLocation(location, areaKey);
        if (found != null)
        {
            return found;
        }

        foreach (FishingLocation each in s_Locations.Keys.ToList())
        {
            if (each == null || each.isActiveAndEnabled || !each.gameObject.scene.isLoaded || (byte)each.FishableLocation != location ||
                !string.Equals(Info(each).AreaKey, areaKey ?? "", StringComparison.Ordinal))
            {
                continue;
            }

            each.SetEnabled(true);
            if (!each.isActiveAndEnabled)
            {
                continue; // its parent is off too: not this game's to switch on
            }

            Info(each).KeptOnUntil = Now + KeepOnSeconds;
            SwitchedOnForRequests++;
            Log($"{each.FishingLocationID} ({Info(each).AreaName}) was loaded but off here: switched on for {requester}'s request, " +
                $"kept on for {KeepOnSeconds:0} s (BUG-74).");
            return each;
        }

        // Not found: say what this game has of that kind, to tell an unloaded area from a mismatch (BUG-74)
        TotS.Player local = Singleton<TotS.PlayerManager>.Instance != null ? Singleton<TotS.PlayerManager>.Instance.ActivePlayer : null;
        List<Vector3> hobbits = local != null ? HobbitPositions(local) : new List<Vector3>();
        string known = string.Join("; ", s_Locations.Keys.Where(l => l != null && (byte)l.FishableLocation == location).Select(l =>
        {
            float nearest = hobbits.Count == 0 ? -1f : hobbits.Min(h => Vector3.Distance(h, l.WorldPosition));
            return $"{l.FishingLocationID} area '{Info(l).AreaKey}' activeSelf {l.gameObject.activeSelf} inHierarchy {l.gameObject.activeInHierarchy} " +
                   $"sceneLoaded {l.gameObject.scene.isLoaded} nearest hobbit {nearest:0.0} m";
        }));
        LastNotLoaded = $"location {location} in '{areaKey}' for {requester}: {(known.Length == 0 ? "none of that kind here" : known)}";
        Log("Not loaded here (BUG-74): " + LastNotLoaded);
        return null;
    }

    public static FishingLocation FindLocation(byte location, string areaKey)
    {
        foreach (FishingLocation each in Locations)
        {
            if ((byte)each.FishableLocation == location && string.Equals(Info(each).AreaKey, areaKey ?? "", StringComparison.Ordinal))
            {
                return each;
            }
        }

        return null;
    }

    private static void MarkDirty(FishingLocation location)
    {
        if (location != null && WorldActionService.InSharedWorld)
        {
            Info(location).Dirty = true;
        }
    }

    private static readonly List<Transform> s_RemoteHobbits = new List<Transform>();
    private static readonly List<Vector3> s_HobbitPositions = new List<Vector3>();
    private static float s_RemoteHobbitsAt = -100f;

    /// <summary>Where every hobbit in this world is: the local player's and the remote ones (their list refreshed every second).</summary>
    public static List<Vector3> HobbitPositions(TotS.Player local)
    {
        if (Now - s_RemoteHobbitsAt > 1f)
        {
            s_RemoteHobbitsAt = Now;
            s_RemoteHobbits.Clear();
            s_RemoteHobbits.AddRange(UnityEngine.Object.FindObjectsOfType<RemotePlayer>().Where(r => r != null).Select(r => r.transform));
        }

        s_HobbitPositions.Clear();
        s_HobbitPositions.Add(local.transform.position);
        foreach (Transform remote in s_RemoteHobbits)
        {
            if (remote != null)
            {
                s_HobbitPositions.Add(remote.position);
            }
        }

        return s_HobbitPositions;
    }

    // ------------------------------------------------------------------ shadows

    public static uint KeyOf(MysteryFishable fish) => fish != null && s_KeyOf.TryGetValue(fish, out uint key) ? key : 0;

    public static MysteryFishable ShadowByKey(uint key) => s_ByKey.TryGetValue(key, out MysteryFishable fish) && fish != null ? fish : null;

    private static uint NewKey()
    {
        s_NextKey = s_NextKey % 0xFFFFFF + 1; // 1..0xFFFFFF
        return ((uint)(LocalActor & 0xFF) << 24) | s_NextKey;
    }

    private static void Register(MysteryFishable fish, uint key)
    {
        if (s_KeyOf.TryGetValue(fish, out uint old))
        {
            s_ByKey.Remove(old);
        }

        s_KeyOf[fish] = key;
        s_ByKey[key] = fish;
    }

    /// <summary>Who holds the shadow: an actor number, <see cref="SomeoneElse"/>, or 0 for nobody.</summary>
    public static int HolderOf(uint key) => key != 0 && s_Holders.TryGetValue(key, out int actor) ? actor : 0;

    public static bool HeldByLocal(uint key) => key != 0 && LocalActor != 0 && HolderOf(key) == LocalActor;

    public static bool HeldByOther(uint key)
    {
        int holder = HolderOf(key);
        return holder != 0 && holder != LocalActor && WorldActionService.InSharedWorld;
    }

    public static IReadOnlyDictionary<uint, int> Holders => s_Holders;

    /// <summary>A shadow this game follows from the authority's state: shared world, a location it does not decide, not its own player's.</summary>
    public static bool IsMirrored(MysteryFishable fish)
    {
        if (!WorldActionService.InSharedWorld || fish == null)
        {
            return false;
        }

        FishingLocation location = fish.Fishable != null ? fish.Fishable.FishingLocation : null;
        return location != null && !Decides(location) && !HeldByLocal(KeyOf(fish));
    }

    public static string FishName(Fishable fishable) => fishable != null && fishable.ItemType != null ? fishable.ItemType.DisplayName() ?? fishable.ItemType.name : "?";

    public static uint FishHash(Fishable fishable) => fishable != null ? HobbitAnimationState.ToolTypeHash(fishable.ItemType) : 0;

    private static FishableDatabase.FishableDatabaseEntry FindFish(uint hash)
    {
        if (s_FishByHash.TryGetValue(hash, out FishableDatabase.FishableDatabaseEntry found) && found != null)
        {
            return found;
        }

        if (!Singleton<FishingManager>.TryGetInstance(out FishingManager manager) || manager == null || manager.FishableDatabase == null)
        {
            return null;
        }

        foreach (FishableDatabase.FishableDatabaseEntry entry in manager.FishableDatabase.Entries)
        {
            if (entry?.Fish_ID != null)
            {
                s_FishByHash[HobbitAnimationState.ToolTypeHash(entry.Fish_ID)] = entry;
            }
        }

        return s_FishByHash.TryGetValue(hash, out found) ? found : null;
    }

    // ------------------------------------------------------------------ the game's side (Fishing_Patches)

    /// <summary>Prefix on <c>FishingLocation.SpawnNewMysteryFishable</c>: only the authority spawns (and this mod, mirroring).</summary>
    public static bool MaySpawn(FishingLocation location)
    {
        if (s_Mirroring || Decides(location))
        {
            return true;
        }

        SpawnsSkipped++;
        return false;
    }

    /// <summary>Postfix on <c>FishingLocation.SpawnNewMysteryFishable</c>: the authority's new shadow gets its key.</summary>
    public static void OnSpawned(FishingLocation location)
    {
        if (s_Mirroring || location == null)
        {
            return;
        }

        foreach (MysteryFishable fish in location.m_ActiveMysteryFishables)
        {
            if (fish != null && KeyOf(fish) == 0)
            {
                Register(fish, NewKey());
            }
        }

        MarkDirty(location);
    }

    /// <summary>Prefix on <c>FishingLocation.RetireMysteryFishable</c> (the shadow goes back to the pool).</summary>
    public static void OnRetiring(FishingLocation location, MysteryFishable fish)
    {
        uint key = KeyOf(fish);
        if (key == 0)
        {
            return;
        }

        bool heldHere = HeldByLocal(key);
        s_KeyOf.Remove(fish);
        s_ByKey.Remove(key);
        s_Holders.Remove(key);
        s_AuthorityHolder.Remove(key);
        if (s_Mirroring || !WorldActionService.InSharedWorld)
        {
            return;
        }

        if (Decides(location))
        {
            MarkDirty(location);
        }
        else if (heldHere)
        {
            // The local fisher's shadow bit and is gone (landed or got away): the authority hears of it at the end of the frame,
            // after the catch's bookkeeping (CaughtFishEnter runs right after ReelingFishExit retires it)
            s_PendingEnds.Add(new PendingEnd { Op = FishAction.Op.Retire, Location = location, Fish = fish, Key = key, FishName = FishName(fish.Fishable) });
            s_RetiredHere[key] = Now;
        }
    }

    /// <summary>Postfix on <c>MysteryFishable.ChangeDirection</c>: the authority's shadow swims to a new point, which the others need.</summary>
    public static void OnDirectionChanged(MysteryFishable fish)
    {
        if (!WorldActionService.InSharedWorld || fish == null || KeyOf(fish) == 0)
        {
            return;
        }

        FishingLocation location = fish.Fishable != null ? fish.Fishable.FishingLocation : null;
        if (location != null && Decides(location))
        {
            MarkDirty(location);
        }
    }

    /// <summary>Postfix on <c>FishingController.OnCaughtBookKeeping</c>: a fish of this location was landed here.</summary>
    public static void OnCaught(FishingLocation location)
    {
        if (location == null || !WorldActionService.InSharedWorld)
        {
            return;
        }

        if (Decides(location))
        {
            MarkDirty(location); // its count rose
            return;
        }

        PendingEnd end = s_PendingEnds.LastOrDefault(e => e.Op == FishAction.Op.Retire && e.Location == location);
        if (end != null)
        {
            end.Caught = true;
        }
    }

    /// <summary>Postfix on <c>MysteryFishable.NoticeLure</c>: the local player's lure drew the shadow: it is claimed for them.</summary>
    public static void OnNoticed(MysteryFishable fish)
    {
        if (!WorldActionService.InSharedWorld || fish == null)
        {
            return;
        }

        uint key = KeyOf(fish);
        FishingLocation location = fish.Fishable != null ? fish.Fishable.FishingLocation : null;
        if (key == 0 || location == null)
        {
            return;
        }

        Claim(location, fish, key, "lure");
    }

    /// <summary>Claims a shadow for this game's player: decided here on the authority, else asked of it.</summary>
    public static string Claim(FishingLocation location, MysteryFishable fish, uint key, string why)
    {
        if (HeldByOther(key))
        {
            return $"held by actor {HolderOf(key)}";
        }

        s_Holders[key] = LocalActor;
        string area = AreaKeyOf(location, out string areaName);
        if (Decides(location))
        {
            ClaimsOwn++;
            MarkDirty(location);
            LastAction = $"{FishName(fish.Fishable)} at {location.FishingLocationID} claimed here ({why}; this game decides {areaName})";
            return "claimed here";
        }

        FishAction claim = new FishAction
        {
            Kind = FishAction.Op.Claim,
            Location = (byte)location.FishableLocation,
            Key = key,
            Fish = FishName(fish.Fishable),
        };
        if (WorldActionService.Request(WorldActionKind.Fishing, area, areaName, FishAction.TargetOf(claim.Location, claim.Kind, key), claim.Serialize(), claim))
        {
            ClaimsRequested++;
            LastAction = $"{claim.Fish} at {location.FishingLocationID}: asked for it ({why})";
            return "asked the authority";
        }

        return "a claim for it is already out";
    }

    /// <summary>Postfix on <c>MysteryFishable.ResetMysteryFishable</c>: the local fisher's shadow may have lost interest.</summary>
    public static void OnReset(MysteryFishable fish)
    {
        uint key = KeyOf(fish);
        if (key == 0 || !HeldByLocal(key) || !WorldActionService.InSharedWorld)
        {
            return;
        }

        FishingLocation location = fish.Fishable != null ? fish.Fishable.FishingLocation : null;
        if (location != null && s_PendingEnds.All(e => e.Key != key))
        {
            s_PendingEnds.Add(new PendingEnd { Op = FishAction.Op.Release, Location = location, Fish = fish, Key = key, FishName = FishName(fish.Fishable) });
        }
    }

    /// <summary>Lets go of a shadow this game's player holds (the test aid's release), as a lost interest does.</summary>
    public static string Release(MysteryFishable fish)
    {
        uint key = KeyOf(fish);
        if (key == 0 || !HeldByLocal(key))
        {
            return "not held by this player";
        }

        FishingLocation location = fish.Fishable != null ? fish.Fishable.FishingLocation : null;
        s_PendingEnds.Add(new PendingEnd { Op = FishAction.Op.Release, Location = location, Fish = fish, Key = key, FishName = FishName(fish.Fishable) });
        return "released";
    }

    /// <summary>Prefix on <c>FishingController.StartFishableApproach</c>: a shadow another player holds does not come to this lure.</summary>
    public static bool MayApproach(FishingController controller)
    {
        MysteryFishable fish = controller.m_CurrentFishingTarget != null ? controller.m_CurrentFishingTarget.LinkedMysteryFishable : null;
        if (fish != null && HeldByOther(KeyOf(fish)))
        {
            ApproachesBlocked++;
            return false;
        }

        return true;
    }

    /// <summary>A location's own day reset (date change, <c>ResetDayVariables</c>): a game that does not decide it asks for its state.</summary>
    public static void OnDayReset(FishingLocation location)
    {
        if (location == null || !WorldActionService.InSharedWorld)
        {
            return;
        }

        LocationInfo info = Info(location);
        if (Decides(location))
        {
            info.Dirty = true;
        }
        else
        {
            info.LastStateAt = -100f;
            info.LastAskedAt = Math.Min(info.LastAskedAt, Now - 4f); // asks a second from now: after the date change's other work
        }
    }

    // ------------------------------------------------------------------ every frame

    public static void Tick()
    {
        bool shared = WorldActionService.InSharedWorld;
        FlushEnds(shared);
        if (s_RetiredHere.Count > 0)
        {
            foreach (uint key in s_RetiredHere.Where(p => Now - p.Value > RetiredMemorySeconds).Select(p => p.Key).ToList())
            {
                s_RetiredHere.Remove(key);
            }
        }

        if (!shared)
        {
            s_Holders.Clear();
            s_AuthorityHolder.Clear();
            return;
        }

        // A holder who left the room lets go
        if (s_Holders.Count > 0)
        {
            HashSet<int> inRoom = new HashSet<int>(WorldActionService.PlayersInRoom().Select(p => p.ActorID));
            foreach (KeyValuePair<uint, int> pair in s_Holders.Where(p => p.Value > 0 && !inRoom.Contains(p.Value)).ToList())
            {
                s_Holders.Remove(pair.Key);
                MysteryFishable fish = ShadowByKey(pair.Key);
                FishingLocation location = fish != null && fish.Fishable != null ? fish.Fishable.FishingLocation : null;
                if (location != null && Decides(location))
                {
                    MarkDirty(location);
                    Log($"{FishName(fish.Fishable)} at {location.FishingLocationID}: its holder (actor {pair.Value}) left the room; free again.");
                }
            }
        }

        float now = Now;
        foreach (FishingLocation location in s_Locations.Keys.ToList())
        {
            if (location == null)
            {
                s_Locations.Remove(location);
                continue;
            }

            if (!location.isActiveAndEnabled)
            {
                continue;
            }

            LocationInfo info = Info(location);
            if (Decides(location))
            {
                if ((info.Dirty && now - info.LastSentAt >= DirtySeconds) || now - info.LastSentAt >= HeartbeatSeconds)
                {
                    AnnounceState(location, info);
                }
            }
            else if (now - info.LastStateAt > StaleSeconds && now - info.LastAskedAt > 5f && info.AreaFound)
            {
                info.LastAskedAt = now;
                FishAction ask = new FishAction { Kind = FishAction.Op.State, Location = (byte)location.FishableLocation };
                if (WorldActionService.Request(WorldActionKind.Fishing, info.AreaKey, info.AreaName, FishAction.TargetOf(ask.Location, ask.Kind, 0), ask.Serialize(), null))
                {
                    StatesAsked++;
                }
            }
        }
    }

    private static void FlushEnds(bool shared)
    {
        if (s_PendingEnds.Count == 0)
        {
            return;
        }

        List<PendingEnd> ends = s_PendingEnds.ToList();
        s_PendingEnds.Clear();
        if (!shared)
        {
            return;
        }

        foreach (PendingEnd end in ends)
        {
            if (end.Location == null)
            {
                continue;
            }

            string area = AreaKeyOf(end.Location, out string areaName);
            FishAction action = new FishAction { Kind = end.Op, Location = (byte)end.Location.FishableLocation, Key = end.Key, Caught = end.Caught, Fish = end.FishName };
            if (end.Op == FishAction.Op.Release)
            {
                if (KeyOf(end.Fish) != end.Key || !HeldByLocal(end.Key))
                {
                    continue; // retired in the same frame (a fish that bit: the retire tells it), or let go already
                }

                s_Holders.Remove(end.Key);
                if (Decides(end.Location))
                {
                    MarkDirty(end.Location);
                    continue;
                }

                action.Position = end.Fish.transform.position;
                action.Yaw = end.Fish.transform.eulerAngles.y;
                action.Target = end.Fish.m_SwimTarget;
                if (WorldActionService.Request(WorldActionKind.Fishing, area, areaName, FishAction.TargetOf(action.Location, action.Kind, action.Key), action.Serialize(), action))
                {
                    ReleasesSent++;
                    LastAction = $"{end.FishName} at {end.Location.FishingLocationID}: lost interest; told the authority";
                }
            }
            else if (!Decides(end.Location))
            {
                if (WorldActionService.Request(WorldActionKind.Fishing, area, areaName, FishAction.TargetOf(action.Location, action.Kind, action.Key), action.Serialize(), action))
                {
                    RetiresSent++;
                    if (end.Caught)
                    {
                        CatchesSent++;
                    }

                    LastAction = $"{end.FishName} at {end.Location.FishingLocationID}: {(end.Caught ? "landed" : "got away")}; told the authority";
                }
            }
        }
    }

    // ------------------------------------------------------------------ the authority's state

    public static FishSpotState BuildState(FishingLocation location)
    {
        FishSpotState state = new FishSpotState
        {
            Location = (byte)location.FishableLocation,
            DayPeriod = (int)location.m_CachedDayPeriod,
            Caught = location.m_FishCaughtDuringCurrentDayPeriod,
            Max = location.m_MaxFish,
            MaxShown = location.m_MaxShownFish,
        };
        foreach (MysteryFishable fish in location.m_ActiveMysteryFishables)
        {
            if (fish == null)
            {
                continue;
            }

            uint key = KeyOf(fish);
            if (key == 0)
            {
                Register(fish, key = NewKey());
            }

            int holder = HolderOf(key);
            state.Shadows.Add(new FishSpotState.Shadow
            {
                Key = key,
                Fish = FishHash(fish.Fishable),
                Quality = (byte)Mathf.Clamp(fish.Fishable != null ? fish.Fishable.Quality : 0, 0, 255),
                Weight = fish.Fishable != null ? fish.Fishable.Weight : 0f,
                Position = fish.transform.position,
                Yaw = fish.transform.eulerAngles.y,
                Target = fish.m_SwimTarget,
                Holder = holder > 0 ? holder : 0,
                Behaviour = (byte)fish.m_CurrentFishableBehaviour,
            });
        }

        return state;
    }

    private static void AnnounceState(FishingLocation location, LocationInfo info)
    {
        info.Dirty = false;
        info.LastSentAt = Now;
        info.StatesSent++;
        StatesAnnounced++;
        WorldActionService.Announce(WorldActionKind.FishingSpots, info.AreaKey, info.AreaName, FishAction.TargetOf((byte)location.FishableLocation, 0, 0),
            BuildState(location).Serialize(), quiet: true);
    }

    /// <summary>The authority answers a state request at once (on its next frame).</summary>
    public static void SendSoon(FishingLocation location)
    {
        LocationInfo info = Info(location);
        info.Dirty = true;
        info.LastSentAt = Math.Min(info.LastSentAt, Now - DirtySeconds);
    }

    // ------------------------------------------------------------------ a game that does not decide the location

    /// <summary>Makes this game's shadows of the location match the authority's state.</summary>
    public static void ApplyState(FishSpotState state, string areaKey)
    {
        FishingLocation location = FindLocation(state.Location, areaKey);
        if (location == null || Decides(location))
        {
            return; // not loaded here, or this game decides it (its own state, or a former authority's last one)
        }

        LocationInfo info = Info(location);
        info.LastStateAt = Now;
        info.StatesApplied++;
        StatesApplied++;
        location.m_FishCaughtDuringCurrentDayPeriod = state.Caught;

        HashSet<uint> keys = new HashSet<uint>(state.Shadows.Select(s => s.Key));
        s_Mirroring = true;
        try
        {
            foreach (MysteryFishable fish in location.m_ActiveMysteryFishables.ToList())
            {
                uint key = KeyOf(fish);
                if (fish == null || HeldByLocal(key) || (key != 0 && keys.Contains(key)))
                {
                    continue;
                }

                fish.RetireMysteryFishable(); // the game's own way back to the pool (FishingLocation.RetireMysteryFishable)
                MirrorsRemoved++;
            }

            foreach (FishSpotState.Shadow shadow in state.Shadows)
            {
                MysteryFishable fish = ShadowByKey(shadow.Key);
                if (fish != null && !location.m_ActiveMysteryFishables.Contains(fish))
                {
                    fish = null; // a stale key (the pooled object went elsewhere)
                }

                if (fish != null && HeldByLocal(shadow.Key))
                {
                    s_AuthorityHolder[shadow.Key] = shadow.Holder; // for a refusal: who the authority gave it to
                    continue; // this game's player has it: the claim's answer decides
                }

                if (fish == null && s_RetiredHere.TryGetValue(shadow.Key, out float retiredAt) && Now - retiredAt < RetiredMemorySeconds)
                {
                    continue; // this game's fisher has just had it; the authority's retirement is on its way
                }

                if (fish == null)
                {
                    fish = MakeMirror(location, shadow);
                    if (fish == null)
                    {
                        continue;
                    }
                }
                else
                {
                    Follow(location, fish, shadow);
                }

                if (shadow.Holder > 0 && shadow.Holder != LocalActor)
                {
                    s_Holders[shadow.Key] = shadow.Holder;
                }
                else
                {
                    s_Holders.Remove(shadow.Key);
                }
            }
        }
        finally
        {
            s_Mirroring = false;
        }
    }

    private static MysteryFishable MakeMirror(FishingLocation location, FishSpotState.Shadow shadow)
    {
        FishableDatabase.FishableDatabaseEntry entry = FindFish(shadow.Fish);
        if (entry == null || !Singleton<FishingManager>.TryGetInstance(out FishingManager manager) || manager == null)
        {
            Debug.LogWarning($"[Fishing] {location.FishingLocationID}: no fish with the hash {shadow.Fish:x8}; shadow {shadow.Key:x8} not shown.");
            return null;
        }

        // FishingLocation.SpawnNewMysteryFishable / ConfigureFish's wiring, with the authority's fish instead of a random one
        MysteryFishable fish = manager.GetPooledFish();
        fish.transform.SetParent(location.m_MysteryFishableCollectionParentObject.transform);
        fish.Fishable.SetFishable(entry, location, shadow.Quality, shadow.Weight);
        fish.m_WanderingArea = location.m_WanderingZone.gameObject;
        fish.m_MoveToPoints = location.m_ValidMoveToPoints;
        fish.RetireMysteryFishableEvent += location.RetireMysteryFishable;
        fish.SetAllShadowFishableVisibilityEvent += location.SetAllMysteryFishablesVisibility;
        fish.SetReelingStateEvent += location.SetCurrentlyReeling;
        fish.SetFishID(entry.Fish_ID.SerialisedID);
        Register(fish, shadow.Key); // before SetEnabled: its ChangeDirection is skipped for a mirrored shadow
        fish.Initialise();
        fish.InitPosition(shadow.Position + Vector3.up * 0.5f); // InitPosition puts the shadow half a metre below the point
        fish.transform.rotation = Quaternion.Euler(0f, shadow.Yaw, 0f);
        fish.SetEnabled(enabled: true);
        fish.m_SwimTarget = shadow.Target;
        fish.MatchFishingTargetToMysteryFish();
        location.m_ActiveMysteryFishables.Add(fish);
        MirrorsMade++;
        return fish;
    }

    private static void Follow(FishingLocation location, MysteryFishable fish, FishSpotState.Shadow shadow)
    {
        Fishable fishable = fish.Fishable;
        if (fishable != null && (FishHash(fishable) != shadow.Fish || fishable.Quality != shadow.Quality || Mathf.Abs(fishable.Weight - shadow.Weight) > 0.0005f))
        {
            FishableDatabase.FishableDatabaseEntry entry = FindFish(shadow.Fish);
            if (entry != null)
            {
                fishable.SetFishable(entry, location, shadow.Quality, shadow.Weight); // the authority re-rolled it (its debug override)
                fish.SetFishID(entry.Fish_ID.SerialisedID);
                FishChanged++;
            }
        }

        fish.m_SwimTarget = shadow.Target;
        Vector3 offset = fish.transform.position - shadow.Position;
        offset.y = 0f;
        if (offset.magnitude > SnapMetres)
        {
            fish.transform.position = shadow.Position;
            fish.transform.rotation = Quaternion.Euler(0f, shadow.Yaw, 0f);
            fish.MatchFishingTargetToMysteryFish();
            MirrorsSnapped++;
        }
    }

    // ------------------------------------------------------------------ the authority deciding a request (FishingHandler)

    internal static string ValidateRequest(WorldAction action, FishAction request, out string reasonCode)
    {
        FishingLocation location = FindLocationForRequest(request.Location, action.AreaKey, $"actor {action.RequesterActor}");
        reasonCode = WorldAction.Reasons.Gone;
        if (location == null)
        {
            return "the location is not loaded here";
        }

        if (request.Kind == FishAction.Op.State)
        {
            reasonCode = "";
            return null;
        }

        MysteryFishable fish = ShadowByKey(request.Key);
        if (fish == null || !location.m_ActiveMysteryFishables.Contains(fish))
        {
            return $"shadow {request.Key:x8} is gone";
        }

        int holder = HolderOf(request.Key);
        if (request.Kind == FishAction.Op.Claim)
        {
            if (holder != 0 && holder != action.RequesterActor)
            {
                return $"held by actor {holder}";
            }
        }
        else if (holder != action.RequesterActor)
        {
            reasonCode = WorldAction.Reasons.NotAllowed;
            return holder == 0 ? "nobody holds it" : $"held by actor {holder}";
        }

        reasonCode = "";
        return null;
    }

    internal static void ApplyRequest(WorldAction action, FishAction request)
    {
        FishingLocation location = FindLocation(request.Location, action.AreaKey);
        if (location == null)
        {
            return;
        }

        if (request.Kind == FishAction.Op.State)
        {
            SendSoon(location);
            return;
        }

        MysteryFishable fish = ShadowByKey(request.Key);
        if (fish == null)
        {
            return;
        }

        switch (request.Kind)
        {
            case FishAction.Op.Claim:
                s_Holders[request.Key] = action.RequesterActor;
                break;

            case FishAction.Op.Release:
                s_Holders.Remove(request.Key);
                fish.transform.position = request.Position;
                fish.transform.rotation = Quaternion.Euler(0f, request.Yaw, 0f);
                fish.m_SwimTarget = request.Target;
                fish.m_CurrentFishableBehaviour = MysteryFishable.FishableBehaviourState.Wandering;
                fish.MatchFishingTargetToMysteryFish();
                break;

            case FishAction.Op.Retire:
                s_Holders.Remove(request.Key);
                fish.RetireMysteryFishable(); // OnRetiring marks the location for its next state
                if (request.Caught)
                {
                    location.PlayerCaughtFish(); // the cap counts every player's catches
                    CatchesCounted++;
                }

                break;
        }

        SendSoon(location);
    }

    /// <summary>On every game: a result's holder change (the next state brings the places).</summary>
    internal static void ApplyResultHere(WorldAction result, FishAction done)
    {
        if (done.Kind == FishAction.Op.State)
        {
            return;
        }

        FishingLocation location = FindLocation(done.Location, result.AreaKey);
        if (location == null || Decides(location))
        {
            return; // the authority did it in ApplyRequest
        }

        bool mine = result.RequesterActor == LocalActor;
        switch (done.Kind)
        {
            case FishAction.Op.Claim:
                if (!mine)
                {
                    s_Holders[done.Key] = result.RequesterActor;
                }

                break;

            case FishAction.Op.Release:
                if (!mine && HolderOf(done.Key) == result.RequesterActor)
                {
                    s_Holders.Remove(done.Key);
                }

                break;

            case FishAction.Op.Retire:
                MysteryFishable fish = ShadowByKey(done.Key);
                if (fish != null && !HeldByLocal(done.Key) && location.m_ActiveMysteryFishables.Contains(fish))
                {
                    s_Mirroring = true;
                    try
                    {
                        fish.RetireMysteryFishable();
                        MirrorsRemoved++;
                    }
                    finally
                    {
                        s_Mirroring = false;
                    }
                }

                s_Holders.Remove(done.Key);
                break;
        }
    }

    /// <summary>The requester's claim was refused: its shadow loses interest as the game's own does, unless the fish is hooked already.</summary>
    internal static void ClaimRefused(WorldAction refusal, FishAction claim)
    {
        ClaimsRefused++;
        LastRefusal = $"{claim.Fish}: {refusal.ReasonCode} ({refusal.Reason}) from {refusal.DoneByName}";
        if (HeldByLocal(claim.Key))
        {
            // Who has it, as the authority's last state said; else someone not known yet, until the next state
            s_Holders[claim.Key] = s_AuthorityHolder.TryGetValue(claim.Key, out int holder) && holder > 0 && holder != LocalActor ? holder : SomeoneElse;
        }

        s_AuthorityHolder.Remove(claim.Key);

        MysteryFishable fish = ShadowByKey(claim.Key);
        if (fish == null || !Singleton<FishingController>.TryGetInstance(out FishingController controller) || controller == null)
        {
            return;
        }

        MysteryFishable engaged = controller.m_CurrentFishingTarget != null ? controller.m_CurrentFishingTarget.LinkedMysteryFishable : null;
        if (engaged != fish)
        {
            if (fish.m_CurrentFishableBehaviour != MysteryFishable.FishableBehaviourState.Wandering && fish.m_CurrentFishableBehaviour != MysteryFishable.FishableBehaviourState.Paused)
            {
                fish.ResetMysteryFishable(); // the test aid's claim, or a lure gone meanwhile
            }

            return;
        }

        switch (controller.m_FishingState)
        {
            case FishingController.FishingStates.WaitingForBite:
                // MysteryFishable's own "the lure moved" path (NibblingLure): the shadow swims off, the lure waits for another
                controller.LeavingAttentionEffects();
                fish.ResetMysteryFishable();
                controller.RemoveMysteryFishableReferences();
                break;

            case FishingController.FishingStates.ReadyForStrike:
                // FishingController.ReadyForStrikeUpdate's "not hooked in time", without retiring the other player's shadow
                controller.m_CurrentFishable = null;
                controller.m_CaughtFish = null;
                fish.ResetMysteryFishable();
                controller.m_CurrentFishingTarget = null;
                controller.BobbleReleased();
                controller.SetFishingState(FishingController.FishingStates.WaitingForBite);
                break;

            default:
                ClaimsRefusedAfterHook++;
                Log($"{claim.Fish}: the claim was refused after the fish was hooked ({controller.m_FishingState}); this player plays it out.");
                break;
        }
    }

    // ------------------------------------------------------------------ the status

    /// <summary>A fingerprint of a location's shadows and count (no places): equal on two games that match.</summary>
    public static string Fingerprint(FishingLocation location)
    {
        StringBuilder text = new StringBuilder();
        text.Append(location.FishingLocationID).Append('|').Append(location.m_FishCaughtDuringCurrentDayPeriod);
        foreach (MysteryFishable fish in location.m_ActiveMysteryFishables.Where(f => f != null).OrderBy(KeyOf))
        {
            text.Append('|').Append(KeyOf(fish).ToString("x8")).Append(':').Append(FishHash(fish.Fishable).ToString("x8"))
                .Append(':').Append(fish.Fishable != null ? fish.Fishable.Quality : 0).Append(':')
                .Append(fish.Fishable != null ? fish.Fishable.Weight.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-");
        }

        uint hash = 2166136261;
        foreach (char c in text.ToString())
        {
            hash = (hash ^ c) * 16777619;
        }

        return hash.ToString("x8");
    }

    public static object Describe(FishingLocation location, Vector3? from, bool shadows)
    {
        LocationInfo info = Info(location);
        float now = Now;
        return new
        {
            id = location.FishingLocationID,
            area = info.AreaName,
            areaKey = info.AreaKey,
            decidesHere = Decides(location),
            distance = from.HasValue ? (float?)Mathf.Round(Vector3.Distance(from.Value, location.transform.position) * 10f) / 10f : null,
            caughtThisDayPeriod = location.m_FishCaughtDuringCurrentDayPeriod,
            maxPerDayPeriod = location.m_MaxFish,
            maxShown = location.m_MaxShownFish,
            dayPeriod = location.m_CachedDayPeriod.ToString(),
            count = location.m_ActiveMysteryFishables.Count(f => f != null),
            fingerprint = Fingerprint(location),
            statesSent = info.StatesSent,
            statesApplied = info.StatesApplied,
            lastStateSeconds = info.LastStateAt > 0f ? (float?)Mathf.Round((now - info.LastStateAt) * 10f) / 10f : null,
            shadows = shadows
                ? location.m_ActiveMysteryFishables.Where(f => f != null).OrderBy(KeyOf).Select(f => new
                {
                    key = KeyOf(f).ToString("x8"),
                    fish = FishName(f.Fishable),
                    quality = f.Fishable != null ? f.Fishable.Quality : 0,
                    weight = f.Fishable != null ? Mathf.Round(f.Fishable.Weight * 100f) / 100f : 0f,
                    behaviour = f.m_CurrentFishableBehaviour.ToString(),
                    holder = HolderOf(KeyOf(f)),
                    mirrored = IsMirrored(f),
                    x = Mathf.Round(f.transform.position.x * 100f) / 100f,
                    y = Mathf.Round(f.transform.position.y * 100f) / 100f,
                    z = Mathf.Round(f.transform.position.z * 100f) / 100f,
                    swimsTo = new[] { Mathf.Round(f.m_SwimTarget.x * 100f) / 100f, Mathf.Round(f.m_SwimTarget.z * 100f) / 100f },
                }).ToList()
                : null,
        };
    }
}

/// <summary>
/// A fishing location's state as its area's authority announces it (backlog A-07, <see cref="FishSpotState"/>). Only
/// announced; nobody asks for it (a game asks with <see cref="FishingHandler"/>'s op State, which makes the authority announce).
/// Target: [location: 8 bits] &lt;&lt; 40.
/// </summary>
public sealed class FishingSpotsHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.FishingSpots;

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = WorldAction.Reasons.Unknown;
        return "a location's state is only announced";
    }

    public byte[] Apply(WorldAction request) => Array.Empty<byte>();

    public void ApplyResult(WorldAction result)
    {
        FishingSync.ApplyState(FishSpotState.Deserialize(result.Data), result.AreaKey);
    }

    public void Grant(WorldAction result, object requestContext)
    {
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
    }
}

/// <summary>
/// A fisher's claim on a fish shadow, and how it ended (backlog A-07, <see cref="FishAction"/>), decided by the shadow's
/// area authority: the first claim wins; only the holder releases or retires it. Also a game's request for a location's state.
/// </summary>
public sealed class FishingHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.Fishing;

    public string Validate(WorldAction action, out string reasonCode)
    {
        return FishingSync.ValidateRequest(action, FishAction.Deserialize(action.Data), out reasonCode);
    }

    public byte[] Apply(WorldAction request)
    {
        FishAction action = FishAction.Deserialize(request.Data);
        FishingSync.ApplyRequest(request, action);
        if (action.Kind != FishAction.Op.State)
        {
            FishingSync.DecidedForOthers++;
            FishingSync.LastAction = $"{action.Fish}: {action.Kind} for {request.RequesterName}" + (action.Kind == FishAction.Op.Retire ? action.Caught ? " (landed)" : " (got away)" : "");
        }

        action.Holder = action.Kind == FishAction.Op.Claim ? request.RequesterActor : 0;
        action.HolderName = action.Kind == FishAction.Op.Claim ? request.RequesterName : "";
        return action.Serialize();
    }

    public void ApplyResult(WorldAction result)
    {
        FishingSync.ApplyResultHere(result, FishAction.Deserialize(result.Data));
    }

    public void Grant(WorldAction result, object requestContext)
    {
        FishAction done = FishAction.Deserialize(result.Data);
        if (done.Kind == FishAction.Op.Claim)
        {
            FishingSync.ClaimsGranted++;
            FishingSync.LastAction = $"{done.Fish}: this player's (granted by {result.DoneByName})";
        }
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        if (requestContext is FishAction claim && claim.Kind == FishAction.Op.Claim)
        {
            FishingSync.ClaimRefused(refusal, claim);
        }
        else if (requestContext is FishAction other)
        {
            Debug.Log($"[Fishing] {other.Fish}: {other.Kind} refused by {refusal.DoneByName} ({refusal.ReasonCode}: {refusal.Reason}); nothing to undo.");
        }
    }
}
