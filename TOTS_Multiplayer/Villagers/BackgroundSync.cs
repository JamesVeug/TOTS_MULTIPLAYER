using System;
using System.Collections.Generic;
using System.Linq;
using Lab42.Platforms;
using RealtimeService;
using TotS;
using TotS.Activities;
using TotS.Animals;
using TotS.Character;
using TotS.Character.NPCCharacter;
using UnityEngine;
using UnityEngine.AI;
using WW;

namespace Multiplayer;

/// <summary>
/// The background villagers and animals in a shared world (backlog A-14; the rule is in <c>docs/systems/17-npcs.md</c>,
/// Background villagers and animals). They are every instance of the game's tertiary NPC pool (<c>Platform.TertiaryNPCPool</c>):
/// the hobbits of the village (<c>Hbt_TertiaryNN_NPC</c>, run by <c>TertiaryNPCCharacterActivities</c>) and the animals (ducks,
/// swans, sheep, pigs, chickens: an <c>AnimalHub</c> with its state machine), placed by the streamed scenes'
/// <c>TertiaryNPCSpawner</c>s around the player.
/// <list type="bullet">
/// <item><b>The host runs them for everyone</b>: its spawners place them around every player (a remote hobbit counts as the
/// player for a spawner's priority, the pool's relocation, the despawn checks and a chicken's flight: <c>Background_Patches</c>),
/// and it sends every instance it has in use (<see cref="CollectDue"/>, <see cref="BackgroundService"/>).</item>
/// <item><b>A client spawns none of its own</b> while it loads the host's world or shares it (its spawners' <c>AddNPCs</c> and
/// <c>AddSpecificNPCs</c> are skipped; what they had out is put back as the world becomes shared), and shows the host's: it
/// takes the same pool instance out of its own pool (the pool is built the same on every game, so an instance's key, its race,
/// prefab and place in the prefab's list, names the same one) and plays the host's packets on it (<see cref="NpcPuppet"/> for a
/// villager, <see cref="AnimalPuppet"/> for an animal).</item>
/// </list>
/// Outside a shared world nothing here changes the game.
/// </summary>
public static class BackgroundSync
{
    /// <summary>An instance that moves or changes is sent this often.</summary>
    public const float SendInterval = 0.2f;

    /// <summary>One that stands still is sent this often, so a lost packet or a joiner catches up.</summary>
    public const float IdleSendInterval = 1f;

    /// <summary>One in the pool on the host is sent this often (and at once when it goes back).</summary>
    public const float PoolSendInterval = 5f;

    /// <summary>After the last change an instance is still sent at the fast rate this long, so its stop gets through.</summary>
    public const float SettleSeconds = 0.5f;

    /// <summary>A client puts back an instance the host has not sent for this long.</summary>
    public const float PuppetTimeoutSeconds = 12f;

    /// <summary>The game's "can the player see it" distance for a tertiary NPC (<c>TertiaryNPCSpawner.CanPlayerSeeNPC</c>: 1500 m², about 39 m).</summary>
    public const float SeeDistanceSq = 1500f;

    private const float MinMove = 0.02f;
    private const float MinTurnDegrees = 1f;
    private const float MinVelocityChange = 0.05f;
    private const float WarpDistance = 3f;
    private const float WarpSpeed = 15f;

    /// <summary>What this game knows of one instance of the tertiary pool.</summary>
    public sealed class Background
    {
        public uint Key;
        public string Name;
        public string Race;
        public int Index;
        public bool IsAnimal;
        public NPCInstanceInfo Info;

        // Its components, once the pool has made the instance
        public GameObject Object;
        public NPCHub Hub;
        public AnimalHub AnimalHub;

        // As the host: what was sampled and sent
        public readonly NpcAnimationRecorder Recorder = new NpcAnimationRecorder();
        public bool HasSample;
        public Vector3 LastPosition;
        public bool HasSent;
        public BackgroundEntry Sent;
        public double LastSentAt;
        public double LastChangeAt;
        public byte WarpCount;
        public bool WasOut;
        public byte Startles;
        public int TimesOut;

        // As a client: shown from the host's packets
        public bool PuppetOut;
        public double LastReceivedAt;
        public int Spawns;
        public int Releases;
    }

    private static readonly Dictionary<uint, Background> s_ByKey = new Dictionary<uint, Background>();
    private static readonly Dictionary<GameObject, Background> s_ByObject = new Dictionary<GameObject, Background>();
    private static NPCPool s_Pool;
    private static int s_PoolCount;
    private static bool s_WasMirroring;
    private static double s_LastCollectAt;

    /// <summary>How often the host gathers what is due into packets (a round's instances go in as few packets as fit).</summary>
    public const float CollectInterval = 0.1f;

    // A client's background villagers shown from the host: their activity runners run nothing (Background_Patches)
    private static readonly HashSet<NPCActivityRunner> s_HeldRunners = new HashSet<NPCActivityRunner>();

    /// <summary>
    /// Prefix of a villager's <c>NPCActivityRunner.Run</c> and <c>ScriptUpdate</c>: false (skip) for a background villager this game
    /// shows from the host's packets (its activities are the host's; an old list left from before a reload would throw every frame).
    /// </summary>
    public static bool RunnerHeld(NPCActivityRunner runner) => runner != null && s_HeldRunners.Count > 0 && s_HeldRunners.Contains(runner);

    /// <summary>
    /// A pool instance on a client that shows the host's (a background villager or an animal: both have an activity runner): its
    /// runner runs nothing from now (<see cref="RunnerHeld"/>), and what it had is dropped.
    /// </summary>
    private static void HoldRunner(GameObject instance)
    {
        if (instance == null)
        {
            return;
        }

        NPCHub hub = instance.GetComponent<NPCHub>();
        NPCActivityRunner runner = hub != null && hub.ActivityRunner != null ? hub.ActivityRunner : instance.GetComponentInChildren<NPCActivityRunner>(true);
        if (runner == null || !s_HeldRunners.Add(runner))
        {
            return;
        }

        try
        {
            runner.Cancel();
        }
        catch (Exception)
        {
            // a broken activity's cancel throws too
        }

        runner.m_Runner = null;
        s_HeldRunners.RemoveWhere(r => r == null);
    }

    // The remote hobbits' places, once a frame
    private static readonly List<Vector3> s_RemotePositions = new List<Vector3>();
    private static readonly List<TotS.Player> s_RemotePlayers = new List<TotS.Player>();
    private static int s_RemoteFrame = -1;

    public static IReadOnlyDictionary<uint, Background> Instances => s_ByKey;

    /// <summary>A client's pool instances whose activity runners run nothing while it shows the host's.</summary>
    public static int HeldRunners => s_HeldRunners.Count;

    public static int OwnDespawned { get; private set; }
    public static int SpawnsSkipped { get; private set; }
    public static int PacketsWithoutInstance { get; private set; }
    public static int Timeouts { get; private set; }
    public static int PriorityRaised { get; private set; }
    public static int RelocationsKept { get; private set; }
    public static int DespawnsHeld { get; private set; }
    public static int ScaredByRemote { get; private set; }
    public static string LastEvent { get; private set; } = "";

    public static bool Shared => WorldActionService.InSharedWorld;

    /// <summary>The host of a shared world: it runs every background villager and animal around every player.</summary>
    public static bool HostRuns => Shared && WorldActionService.LocalIsHost;

    /// <summary>
    /// A client loading the host's world or sharing it: it spawns no background villager or animal of its own and shows the host's.
    /// </summary>
    public static bool ClientMirrors => !WorldActionService.LocalIsHost && (WorldActionService.InSharedWorld || WorldActionService.JoiningAsClient);

    // ------------------------------------------------------------------ the pool

    /// <summary>An instance's key: FNV-1a of its race, prefab and place in the prefab's list, the same on every game.</summary>
    public static uint KeyOf(string race, string prefab, int index) => NpcProps.Hash((race ?? "") + "/" + (prefab ?? "") + "#" + index);

    private static NPCPool Pool()
    {
        if (!Singleton<PlatformManager>.Exists)
        {
            return null;
        }

        Platform platform = Singleton<PlatformManager>.Instance.CurrentPlatform;
        if (platform == null || platform.m_PerformanceManagers == null)
        {
            return null;
        }

        try
        {
            return platform.TertiaryNPCPool;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Brings the table in step with the game's tertiary pool (made once at start; an instance destroyed leaves it).</summary>
    private static bool Refresh()
    {
        NPCPool pool = Pool();
        if (pool == null || pool.m_NPCPrefabs == null)
        {
            if (s_Pool != null)
            {
                s_Pool = null;
                s_ByKey.Clear();
                s_ByObject.Clear();
            }

            return false;
        }

        int count = 0;
        foreach (NPCPrefab prefab in pool.m_NPCPrefabs.Values)
        {
            count += prefab?.InstancesInfo?.Count ?? 0;
        }

        if (pool == s_Pool && count == s_PoolCount)
        {
            return true;
        }

        Dictionary<NPCInstanceInfo, Background> old = s_ByKey.Values.Where(b => b.Info != null).ToDictionary(b => b.Info);
        s_Pool = pool;
        s_PoolCount = count;
        s_ByKey.Clear();
        s_ByObject.Clear();
        foreach (NPCPrefab prefab in pool.m_NPCPrefabs.Values)
        {
            if (prefab?.InstancesInfo == null)
            {
                continue;
            }

            string race = prefab.Race != null ? prefab.Race.name : "";
            string name = prefab.Prefab != null ? prefab.Prefab.name : "";
            for (int i = 0; i < prefab.InstancesInfo.Count; i++)
            {
                NPCInstanceInfo info = prefab.InstancesInfo[i];
                uint key = KeyOf(race, name, i);
                if (s_ByKey.ContainsKey(key))
                {
                    continue; // the same prefab listed twice under one race: its first list names it
                }

                if (!old.TryGetValue(info, out Background background) || background.Key != key)
                {
                    background = new Background { Key = key, Name = name, Race = race, Index = i, Info = info };
                }

                background.IsAnimal = prefab.Race != null && prefab.Race.IsAnimal;
                s_ByKey[key] = background;
            }
        }

        return true;
    }

    /// <summary>The instance's object and components, once the pool has made it (without hurrying its load).</summary>
    private static GameObject ObjectOf(Background background)
    {
        GameObject instance = background.Info?.m_Instance;
        if (instance == null)
        {
            return null;
        }

        if (background.Object != instance)
        {
            if (background.Object != null)
            {
                s_ByObject.Remove(background.Object);
            }

            background.Object = instance;
            background.Hub = instance.GetComponent<NPCHub>();
            background.AnimalHub = instance.GetComponent<AnimalHub>();
            background.IsAnimal |= background.AnimalHub != null;
            s_ByObject[instance] = background;
        }

        return instance;
    }

    public static Background Of(GameObject instance)
    {
        if (instance == null || !Refresh())
        {
            return null;
        }

        if (s_ByObject.TryGetValue(instance, out Background background))
        {
            return background;
        }

        foreach (Background candidate in s_ByKey.Values)
        {
            if (ObjectOf(candidate) == instance)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>The pool's instances and a fingerprint of their keys: two games show each other's only when they agree.</summary>
    public static void Fingerprint(out int count, out uint hash)
    {
        count = 0;
        hash = 2166136261;
        if (!Refresh())
        {
            return;
        }

        foreach (uint key in s_ByKey.Keys.OrderBy(k => k))
        {
            count++;
            hash ^= key;
            hash *= 16777619;
        }
    }

    // ------------------------------------------------------------------ every frame

    /// <summary>
    /// Every frame (from <see cref="BackgroundService"/>): a client that starts mirroring the host's puts back what its own
    /// spawners had out; one that stops puts back what it showed, so its own spawners place them again; a puppet the host has
    /// not sent for a while goes back to the pool.
    /// </summary>
    public static void Tick()
    {
        bool mirrors = ClientMirrors;
        if (!Refresh())
        {
            s_WasMirroring = mirrors;
            return;
        }

        if (mirrors && !s_WasMirroring)
        {
            DespawnOwn();
        }
        else if (!mirrors && s_WasMirroring)
        {
            ReleaseAllPuppets("this game runs its own again");
            s_HeldRunners.Clear();
        }

        s_WasMirroring = mirrors;
        if (!mirrors)
        {
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        foreach (Background background in s_ByKey.Values)
        {
            if (background.PuppetOut && now - background.LastReceivedAt > PuppetTimeoutSeconds)
            {
                Timeouts++;
                ReleasePuppet(background, $"nothing from the host for {PuppetTimeoutSeconds} s");
            }
        }
    }

    /// <summary>A client starts showing the host's: every spawner of its own puts back what it has out.</summary>
    private static void DespawnOwn()
    {
        int before = s_ByKey.Values.Count(b => b.Info != null && b.Info.InUse && !b.PuppetOut);
        if (Singleton<NPCManager>.Exists && Singleton<NPCManager>.Instance.m_AllSpawners != null)
        {
            foreach (TertiaryNPCSpawner spawner in Singleton<NPCManager>.Instance.m_AllSpawners.ToList())
            {
                try
                {
                    spawner?.DespawnActiveNPCs();
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Background] {spawner?.name}: putting back its background villagers and animals threw: {e.Message}");
                }
            }
        }

        int after = s_ByKey.Values.Count(b => b.Info != null && b.Info.InUse && !b.PuppetOut);
        OwnDespawned += before - after;

        // No instance runs activities of its own while this game shows the host's: one its spawner restarted as the old world
        // went (an activity that threw on the way leaves its runner broken) would throw every frame once the host's takes it out
        foreach (Background background in s_ByKey.Values)
        {
            HoldRunner(ObjectOf(background));
        }
        Note($"This game shows the host's background villagers and animals now: {before - after} of its own put back" +
             (after > 0 ? $", {after} still out with no spawner" : "") + ".");
    }

    private static void ReleaseAllPuppets(string why)
    {
        int released = 0;
        foreach (Background background in s_ByKey.Values)
        {
            if (background.PuppetOut)
            {
                ReleasePuppet(background, null);
                released++;
            }
        }

        Note($"{released} background villager(s) and animal(s) shown from the host put back ({why}).");
    }

    // ------------------------------------------------------------------ the host: sending

    /// <summary>
    /// The instances the host has in use or back in the pool that are due to be sent now (from <see cref="BackgroundService"/>, every
    /// <see cref="CollectInterval"/>: one packet a round rather than one a frame).
    /// </summary>
    public static List<KeyValuePair<BackgroundEntry, bool>> CollectDue(double now)
    {
        List<KeyValuePair<BackgroundEntry, bool>> due = new List<KeyValuePair<BackgroundEntry, bool>>();
        if (!HostRuns || !Refresh())
        {
            s_LastCollectAt = 0;
            return due;
        }

        // A jump faster than a run since the last round is a warp
        float sinceLast = s_LastCollectAt > 0 ? (float)Math.Min(1.0, now - s_LastCollectAt) : Time.deltaTime;
        s_LastCollectAt = now;
        foreach (Background background in s_ByKey.Values)
        {
            GameObject instance = ObjectOf(background);
            bool isOut = instance != null && background.Info.InUse;
            bool warped = false;
            BackgroundEntry entry;
            if (isOut)
            {
                Vector3 position = instance.transform.position;
                if (background.HasSample)
                {
                    Vector3 step = position - background.LastPosition;
                    float jump = Mathf.Max(WarpDistance, WarpSpeed * sinceLast);
                    if (step.sqrMagnitude > jump * jump)
                    {
                        warped = true;
                    }
                }

                if (!background.WasOut)
                {
                    warped = true; // out of the pool: it appears where it is
                    background.TimesOut++;
                }

                background.LastPosition = position;
                background.HasSample = true;
                entry = Sample(background, instance);
            }
            else
            {
                if (background.WasOut)
                {
                    background.Recorder.Reset();
                }

                background.HasSample = false;
                entry = new BackgroundEntry { Key = background.Key, Out = false };
            }

            background.WasOut = isOut;
            if (warped)
            {
                background.WarpCount++;
            }

            entry.WarpCount = background.WarpCount;

            BackgroundEntry sent = background.Sent;
            bool changed = !background.HasSent || warped || entry.Out != sent.Out ||
                           (entry.Out && ((entry.Position - sent.Position).sqrMagnitude > MinMove * MinMove ||
                                          Mathf.Abs(Mathf.DeltaAngle(entry.Yaw, sent.Yaw)) > MinTurnDegrees ||
                                          (entry.Velocity - sent.Velocity).sqrMagnitude > MinVelocityChange * MinVelocityChange ||
                                          !entry.Villager.Equals(sent.Villager) || !entry.Animal.Equals(sent.Animal)));
            if (changed)
            {
                background.LastChangeAt = now;
            }

            // At once: the first, a warp, out of or back to the pool, a new generic animation, a startle
            bool urgent = !background.HasSent || warped || entry.Out != sent.Out ||
                          entry.Villager.GenericNumber != sent.Villager.GenericNumber || entry.Animal.Startles != sent.Animal.Startles;
            double interval = !entry.Out ? PoolSendInterval : now - background.LastChangeAt < SettleSeconds ? SendInterval : IdleSendInterval;
            if (!urgent && now < background.LastSentAt + interval)
            {
                continue;
            }

            background.Sent = entry;
            background.HasSent = true;
            background.LastSentAt = now;
            due.Add(new KeyValuePair<BackgroundEntry, bool>(entry, background.IsAnimal));
        }

        return due;
    }

    private static BackgroundEntry Sample(Background background, GameObject instance)
    {
        Transform root = instance.transform;
        BackgroundEntry entry = new BackgroundEntry
        {
            Key = background.Key,
            Out = true,
            Position = root.position,
            Yaw = root.eulerAngles.y,
        };

        if (background.AnimalHub != null)
        {
            NavMeshAgent agent = background.AnimalHub.Movement != null ? background.AnimalHub.Movement.NavMeshAgent : null;
            if (agent != null && agent.enabled)
            {
                entry.Velocity = agent.velocity;
            }

            AnimalAnimator animator = background.AnimalHub.AnimalAnimator;
            string blend = animator != null ? animator.m_ActiveBlendHandle?.BlendVariable : null;
            entry.Animal = new AnimalAnimationState { Blend = string.IsNullOrEmpty(blend) ? 0u : NpcProps.Hash(blend), Startles = background.Startles };
        }
        else if (background.Hub != null)
        {
            NPCMovement movement = background.Hub.NPCMovement;
            if (movement != null && movement.isActiveAndEnabled && movement.m_NavMeshAgent != null && movement.m_NavMeshAgent.enabled)
            {
                entry.Velocity = movement.m_NavMeshAgent.velocity;
            }

            entry.Villager = background.Recorder.Capture(background.Hub);
        }

        return entry;
    }

    /// <summary>The host's animal was startled (a chicken taking flight, <c>Background_Patches</c>): the others play its startle too.</summary>
    public static void NoteStartle(AnimalHub hub)
    {
        if (!HostRuns || hub == null)
        {
            return;
        }

        Background background = Of(hub.gameObject);
        if (background != null)
        {
            background.Startles = (byte)(background.Startles + 1);
        }
    }

    // ------------------------------------------------------------------ a client: showing the host's

    /// <summary>One instance from the host's packet: taken out of the pool here to match and shown, or put back.</summary>
    public static void Receive(int hostActor, double time, BackgroundEntry entry)
    {
        if (!ClientMirrors || !Shared || !Refresh())
        {
            return;
        }

        if (!s_ByKey.TryGetValue(entry.Key, out Background background))
        {
            PacketsWithoutInstance++;
            return;
        }

        background.LastReceivedAt = Time.realtimeSinceStartupAsDouble;
        if (!entry.Out)
        {
            if (background.PuppetOut)
            {
                ReleasePuppet(background, null);
            }

            return;
        }

        if (!background.PuppetOut && !TakeOut(background, entry))
        {
            return;
        }

        GameObject instance = ObjectOf(background);
        if (instance == null)
        {
            return; // the pool is still making it: a later packet shows it
        }

        HoldRunner(instance);
        if (background.AnimalHub != null)
        {
            AnimalPuppet puppet = AnimalPuppet.For(background.AnimalHub);
            puppet.Activate();
            puppet.Receive(time, entry);
        }
        else if (background.Hub != null)
        {
            NpcPuppet puppet = NpcPuppet.For(background.Hub);
            puppet.Activate();
            puppet.Receive(hostActor, time, new NpcEntry
            {
                Key = entry.Key,
                Out = true,
                WarpCount = entry.WarpCount,
                Position = entry.Position,
                Yaw = entry.Yaw,
                Velocity = entry.Velocity,
                Animation = entry.Villager,
            });
        }
    }

    /// <summary>The host has the instance in use: this game takes the same one out of its pool, where the host has it.</summary>
    private static bool TakeOut(Background background, BackgroundEntry entry)
    {
        NPCInstanceInfo info = background.Info;
        if (info == null)
        {
            return false;
        }

        try
        {
            if (!info.InUse)
            {
                info.InUse = true; // the game's own: its poolable parts start (or the pool hurries its load)
            }

            GameObject instance = ObjectOf(background);
            if (instance != null)
            {
                instance.transform.SetPositionAndRotation(entry.Position, Quaternion.Euler(0f, entry.Yaw, 0f));
                info.Relocated();
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Background] {background.Name} #{background.Index}: could not take it out of the pool for the host's: {e.Message}");
            return false;
        }

        background.PuppetOut = true;
        background.Spawns++;
        return true;
    }

    /// <summary>The host put the instance back (or this game stops showing the host's): back into this game's pool.</summary>
    private static void ReleasePuppet(Background background, string why)
    {
        background.PuppetOut = false;
        background.Releases++;
        GameObject instance = ObjectOf(background);
        if (instance != null)
        {
            if (background.AnimalHub != null)
            {
                background.AnimalHub.GetComponent<AnimalPuppet>()?.Release();
            }
            else if (background.Hub != null)
            {
                background.Hub.GetComponent<NpcPuppet>()?.Deactivate();
            }
        }

        try
        {
            if (background.Info != null && background.Info.InUse)
            {
                background.Info.InUse = false;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Background] {background.Name} #{background.Index}: putting it back into the pool threw: {e.Message}");
        }

        if (why != null)
        {
            Note($"{background.Name} #{background.Index} put back into the pool ({why}).");
        }
    }

    /// <summary>Prefix of a spawner's <c>AddNPCs</c> / <c>AddSpecificNPCs</c>: false (skip) on a client that shows the host's.</summary>
    public static bool MaySpawn()
    {
        if (!ClientMirrors)
        {
            return true;
        }

        SpawnsSkipped++;
        return false;
    }

    // ------------------------------------------------------------------ the host: every player counts

    private static void RefreshRemotes()
    {
        if (s_RemoteFrame == Time.frameCount)
        {
            return;
        }

        s_RemoteFrame = Time.frameCount;
        s_RemotePositions.Clear();
        s_RemotePlayers.Clear();
        foreach (RemotePlayer remote in RemotePlayer.All)
        {
            if (remote != null && remote.isActiveAndEnabled)
            {
                s_RemotePositions.Add(remote.transform.position);
                TotS.Player player = remote.GetComponent<TotS.Player>();
                if (player != null)
                {
                    s_RemotePlayers.Add(player);
                }
            }
        }
    }

    /// <summary>The remote hobbits' places (host in a shared world; empty otherwise).</summary>
    public static List<Vector3> RemotePositions()
    {
        if (!HostRuns)
        {
            s_RemotePositions.Clear();
            s_RemoteFrame = -1;
            return s_RemotePositions;
        }

        RefreshRemotes();
        return s_RemotePositions;
    }

    /// <summary>Whether a remote hobbit is within this squared distance of the place (host only).</summary>
    public static bool NearRemote(Vector3 position, float distanceSq)
    {
        foreach (Vector3 remote in RemotePositions())
        {
            if ((remote - position).sqrMagnitude <= distanceSq)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Postfix of the spawner's distance priority (<c>DistanceToPlayerRequestPriorityModifier</c>): on the host the nearest hobbit's,
    /// remote ones included, so spawners near a client place villagers and animals there too.
    /// </summary>
    public static double PriorityFor(Vector3 spawner, float thresholdSq, double ownValue)
    {
        if (thresholdSq <= 0f)
        {
            return ownValue;
        }

        double best = ownValue;
        foreach (Vector3 remote in RemotePositions())
        {
            float sq = (spawner - remote).sqrMagnitude;
            double value = sq <= thresholdSq ? 1f - sq / thresholdSq : 0f;
            if (value > best)
            {
                best = value;
            }
        }

        if (best > ownValue)
        {
            PriorityRaised++;
        }

        return best;
    }

    /// <summary>Postfix of the pool's relocatable instances: on the host one near a remote hobbit stays where it is.</summary>
    public static void KeepNearRemotes(List<NPCInstanceInfo> relocatable, float thresholdSq)
    {
        if (relocatable == null || relocatable.Count == 0 || RemotePositions().Count == 0)
        {
            return;
        }

        int removed = relocatable.RemoveAll(info =>
        {
            GameObject instance = info?.m_Instance;
            return instance != null && NearRemote(instance.transform.position, thresholdSq);
        });
        RelocationsKept += removed;
    }

    /// <summary>
    /// The player a chicken runs from or follows (its flight, avoidance and follow states read the game's active player): on the
    /// host the nearest hobbit, remote ones included, so a client's hobbit herds the host's chickens.
    /// </summary>
    public static TotS.Player ScaringPlayer(TotS.PlayerManager manager, Component state)
    {
        TotS.Player own = manager != null ? manager.ActivePlayer : null;
        if (!HostRuns || state == null)
        {
            return own;
        }

        RefreshRemotes();
        Vector3 at = state.transform.position;
        TotS.Player nearest = own;
        float best = own != null ? (own.transform.position - at).sqrMagnitude : float.MaxValue;
        foreach (TotS.Player remote in s_RemotePlayers)
        {
            if (remote == null)
            {
                continue;
            }

            float sq = (remote.transform.position - at).sqrMagnitude;
            if (sq < best)
            {
                best = sq;
                nearest = remote;
            }
        }

        if (nearest != own)
        {
            ScaredByRemote++;
        }

        return nearest;
    }

    /// <summary>A pending despawn's "off camera long enough" (host): not while a remote hobbit could see it.</summary>
    public static bool HoldDespawn(Collider[] colliders)
    {
        if (colliders == null || RemotePositions().Count == 0)
        {
            return false;
        }

        foreach (Collider collider in colliders)
        {
            if (collider != null && NearRemote(collider.bounds.center, SeeDistanceSq))
            {
                DespawnsHeld++;
                return true;
            }
        }

        return false;
    }

    public static void Note(string text)
    {
        LastEvent = text;
        Debug.Log("[Background] " + text);
    }
}
