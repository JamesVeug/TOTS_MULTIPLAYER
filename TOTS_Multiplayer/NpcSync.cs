using System;
using System.Collections.Generic;
using System.Linq;
using Lab42.Platforms;
using RealtimeService;
using TotS;
using TotS.Character;
using TotS.Character.NPCCharacter;
using TotS.Scenarios;
using TotS.World;
using UnityEngine;
using UnityEngine.AI;
using WW;

namespace Multiplayer;

/// <summary>
/// The named villagers in a shared world (backlog A-02; the rule is in <c>docs/systems/17-npcs.md</c>).
/// <list type="bullet">
/// <item>Every villager has one <b>driver</b>, the game that runs it with the game's own code: the host, or while a player talks
/// to it that player's game (its dialogue needs the villager to run its dialogue scenario). Every other game shows the driver's
/// villager: a <see cref="NpcPuppet"/>, its own AI frozen (its registry not ticked, its scenario cancelled) and its spawns and
/// returns to the pool following the driver's.</item>
/// <item>Who talks to which villager is the host's to decide (<see cref="NpcTalkHandler"/>, one talker per villager).</item>
/// <item>The driver sends its villagers (<see cref="NpcService"/>, <see cref="CollectDue"/>); every other game hands them to
/// its puppets (<see cref="Receive"/>).</item>
/// <item>On the host a remote hobbit counts as a player for villager animation (<see cref="TickAnimationReach"/>), so a
/// villager beside a client finishes its routine.</item>
/// </list>
/// Outside a shared world nothing here changes the game.
/// </summary>
public static class NpcSync
{
    /// <summary>A villager that moves or changes is sent this often.</summary>
    public const float SendInterval = 0.2f;

    /// <summary>A villager that stands still is sent this often, so a lost packet or a joiner catches up.</summary>
    public const float IdleSendInterval = 1f;

    /// <summary>After the last change a villager is still sent at the fast rate this long, so its stop gets through.</summary>
    public const float SettleSeconds = 0.5f;

    private const float MinMove = 0.02f;
    private const float MinTurnDegrees = 1f;
    private const float MinVelocityChange = 0.05f;
    private const float WarpDistance = 3f;
    private const float WarpSpeed = 15f;

    /// <summary>A talker whose game has not started its dialogue this long after it was granted is let go.</summary>
    private const float GrantedNoDialogueSeconds = 8f;

    public sealed class Talker
    {
        public int Actor;
        public string Name;
        public string NpcName;
        public float Since;
    }

    /// <summary>What this game knows of one villager.</summary>
    public sealed class Villager
    {
        public string Id;
        public uint Key;
        public NPCManager.NPCLookup Lookup;

        /// <summary>Its own AI is frozen here: it is a puppet.</summary>
        public bool Frozen;

        // As the driver: what was sampled and sent
        public readonly NpcAnimationRecorder Recorder = new NpcAnimationRecorder();
        public bool HasSample;
        public Vector3 LastPosition;
        public bool HasSent;
        public NpcEntry Sent;
        public double LastSentAt;
        public double LastChangeAt;
        public byte WarpCount;
        public bool WarpPending;
        public bool WasOut;

        // As a puppet: the driver's latest
        public bool DriverOut;
        public byte DriverVersion;
        public int DriverActor;
        public double LastReceivedAt;
        public int Spawns;
        public int Releases;
        public bool VersionMismatchLogged;

        // As a puppet: the shop its driver keeps it at, registered here too (BUG-72, NpcShops)
        public TotS.BuySell.BuySellController MirroredShop;
        public uint MirroredShopKey;
        public TotS.Character.NPCCharacter.Scheduling.ServiceBell MirroredBell;
        public NPCHub MirroredHub;
    }

    private static readonly Dictionary<string, Villager> s_Villagers = new Dictionary<string, Villager>();
    private static readonly Dictionary<uint, Villager> s_ByKey = new Dictionary<uint, Villager>();
    private static NPCManager s_Manager;
    private static int s_ManagerCount;

    // Villager ID → who talks to it (the host's table; every other game follows the results)
    private static readonly Dictionary<string, Talker> s_Talkers = new Dictionary<string, Talker>();

    // Villagers in a dialogue on this game (a dialogue scenario of this game's DialogueManager is registered on them)
    private static readonly HashSet<string> s_LocalDialogue = new HashSet<string>();

    // Villager ID → the player whose shared meal holds it as a guest (A-08; the host's table, every other game follows the results)
    private static readonly Dictionary<string, Talker> s_MealGuests = new Dictionary<string, Talker>();

    // Villagers in this game's shared meal (its meal scenario is registered on them): this game drives them for the meal
    private static readonly HashSet<string> s_LocalMeal = new HashSet<string>();

    // Villagers this game was granted (or told the host of) and has not started its dialogue with yet, since when
    private static readonly Dictionary<string, float> s_GrantedAt = new Dictionary<string, float>();

    // Host: villagers it animates for a remote hobbit (not within the game's own reach of its player)
    private static readonly HashSet<CharacterBase> s_AnimatedForRemote = new HashSet<CharacterBase>();

    // Host: the culling mode of each animator it animates for a remote hobbit, put back when it stops. The host does not draw
    // those villagers (their renderers are off beyond its player's draw distance), and an animator culled for invisibility
    // does not evaluate, so their generic animations would never start: they animate always meanwhile.
    private static readonly Dictionary<Animator, AnimatorCullingMode> s_Culling = new Dictionary<Animator, AnimatorCullingMode>();

    // Why each of those animators animates always (bits): a remote hobbit near it (host), a cutscene hiding it (A-09)
    private static readonly Dictionary<Animator, int> s_CullingReasons = new Dictionary<Animator, int>();
    private const int CullingReasonRemoteReach = 1;
    private const int CullingReasonCutscene = 2;

    /// <summary>Host: rate-limited animator updates made for villagers near remote hobbits.</summary>
    public static int ReachUpdates { get; private set; }
    private static float s_NextReachTick;
    private static float s_NextLeaverTick;
    private static bool s_WasShared;

    public static IReadOnlyDictionary<string, Talker> Talkers => s_Talkers;
    public static IReadOnlyCollection<string> LocalDialogue => s_LocalDialogue;
    public static IReadOnlyDictionary<string, Talker> MealGuests => s_MealGuests;
    public static IReadOnlyCollection<string> LocalMeal => s_LocalMeal;
    public static IReadOnlyDictionary<string, Villager> Villagers => s_Villagers;
    public static int AnimatedForRemote => s_AnimatedForRemote.Count;

    /// <summary>Villagers the previous world left out of the primary pool, put back by this mod (BUG-79).</summary>
    public static int OrphansReturned { get; private set; }

    private static float s_OrphanSweepAt;
    private static int s_OrphanSweepsLeft;

    public static int Freezes { get; private set; }
    public static int Unfreezes { get; private set; }
    public static int PacketsWithoutVillager { get; private set; }
    public static int FromWrongDriver { get; private set; }
    public static string LastEvent { get; private set; } = "";

    public static bool Shared => WorldActionService.InSharedWorld;

    private static int LocalActor => WorldActionService.LocalActorNumber;

    // ------------------------------------------------------------------ villagers

    /// <summary>A villager's key in the packets: FNV-1a of its <c>NPCConfig.ID</c>, the same on every game.</summary>
    public static uint KeyOf(string id) => NpcProps.Hash(id);

    /// <summary>A request's target number for a villager and an op of <see cref="NpcTalkAction"/>.</summary>
    public static ulong TargetOf(string id, NpcTalkAction.Op op)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in id + "#talk#" + (int)op)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    /// <summary>Brings the villager table in step with the game's <c>NPCManager</c> (a new world has a new one).</summary>
    private static bool Refresh()
    {
        if (!Singleton<NPCManager>.Exists)
        {
            if (s_Manager != null)
            {
                s_Manager = null;
                s_Villagers.Clear();
                s_ByKey.Clear();
            }

            return false;
        }

        NPCManager manager = Singleton<NPCManager>.Instance;
        List<NPCManager.NPCLookup> lookups = manager.m_NPCLookup;
        if (lookups == null)
        {
            return false;
        }

        if (manager == s_Manager && lookups.Count == s_ManagerCount)
        {
            return true;
        }

        if (manager != s_Manager)
        {
            // A new world's villagers (BUG-79): what the old world left out of the pool is put back, now and once more shortly
            s_OrphanSweepAt = Time.realtimeSinceStartup;
            s_OrphanSweepsLeft = 2;
        }

        s_Manager = manager;
        s_ManagerCount = lookups.Count;
        s_Villagers.Clear();
        s_ByKey.Clear();
        foreach (NPCManager.NPCLookup lookup in lookups)
        {
            if (lookup?.ID == null || string.IsNullOrEmpty(lookup.ID.ID))
            {
                continue;
            }

            Villager villager = new Villager { Id = lookup.ID.ID, Key = KeyOf(lookup.ID.ID), Lookup = lookup };
            s_Villagers[villager.Id] = villager;
            s_ByKey[villager.Key] = villager;
        }

        return true;
    }

    public static bool TryGetVillager(string id, out Villager villager)
    {
        villager = null;
        return id != null && Refresh() && s_Villagers.TryGetValue(id, out villager);
    }

    public static Villager VillagerOf(NPCManager.NPCData data)
    {
        string id = data?.m_NPC != null ? data.m_NPC.ID : null;
        return TryGetVillager(id, out Villager villager) ? villager : null;
    }

    public static Villager VillagerOf(NPCHub hub)
    {
        if (hub == null || hub.NPCInfo == null || !Refresh())
        {
            return null;
        }

        foreach (Villager villager in s_Villagers.Values)
        {
            if (villager.Lookup.Data.m_NPCHub == hub && villager.Lookup.Data.IsActive)
            {
                return villager;
            }
        }

        return null;
    }

    public static string IdOf(ulong articyId)
    {
        return Singleton<NPCManager>.Exists && Singleton<NPCManager>.Instance.TryGetNPCID(articyId, out NPCConfig config) && config != null ? config.ID : null;
    }

    public static NPCHub HubOf(Villager villager)
    {
        NPCManager.NPCData data = villager?.Lookup?.Data;
        return data != null && data.IsActive ? data.m_NPCHub : null;
    }

    public static string NameOf(Villager villager)
    {
        NPCHub hub = HubOf(villager);
        string name = hub != null ? hub.Name : null;
        return string.IsNullOrEmpty(name) ? villager?.Id ?? "a villager" : name;
    }

    // ------------------------------------------------------------------ drivers

    /// <summary>The player talking to a villager (the host's table), or null.</summary>
    public static Talker TalkerOf(string id) => id != null && s_Talkers.TryGetValue(id, out Talker talker) ? talker : null;

    /// <summary>Another player than this game's talks to the villager.</summary>
    public static bool TalkedToByOther(string id, out Talker talker)
    {
        talker = TalkerOf(id);
        return Shared && talker != null && talker.Actor != LocalActor;
    }

    /// <summary>The player whose shared meal holds the villager as a guest (A-08), or null.</summary>
    public static Talker MealHolderOf(string id) => id != null && s_MealGuests.TryGetValue(id, out Talker holder) ? holder : null;

    /// <summary>The villager is a guest at another player's shared meal.</summary>
    public static bool AtOthersMeal(string id, out Talker holder)
    {
        holder = MealHolderOf(id);
        return Shared && holder != null && holder.Actor != LocalActor;
    }

    /// <summary>
    /// Whether this game runs the villager now: always outside a shared world; in one, while it is in a dialogue or a shared
    /// meal here or this game's ring of its bell holds it (BUG-72), else unless another player talks to it or holds it at their
    /// meal, if this game is the host.
    /// </summary>
    public static bool DrivesHere(string id)
    {
        if (!Shared)
        {
            return true;
        }

        if (DrivesHereFor(id))
        {
            return true;
        }

        Talker meal = MealHolderOf(id);
        if (meal != null && meal.Actor != LocalActor)
        {
            return false;
        }

        Talker talker = TalkerOf(id);
        if (talker != null && talker.Actor != LocalActor)
        {
            return false;
        }

        // No talker, or this game's own whose dialogue has not started or is over: the host runs it
        return WorldActionService.LocalIsHost;
    }

    /// <summary>The actor whose packets about this villager this game takes (its driver), or 0 when this game drives it.</summary>
    public static int DriverActor(string id)
    {
        if (DrivesHere(id))
        {
            return 0;
        }

        Talker meal = MealHolderOf(id);
        if (meal != null && meal.Actor != LocalActor)
        {
            return meal.Actor;
        }

        Talker talker = TalkerOf(id);
        if (talker != null && talker.Actor != LocalActor)
        {
            return talker.Actor;
        }

        return WorldActionService.PlayersInRoom().FirstOrDefault(p => p.IsHost)?.ActorID ?? -1;
    }

    /// <summary>Prefix of <c>NPCData.UpdateRegistry</c>: false (skip) while the villager is a puppet here.</summary>
    public static bool BeforeUpdateRegistry(NPCManager.NPCData data)
    {
        Villager villager = VillagerOf(data);
        if (villager == null || !villager.Frozen)
        {
            return true;
        }

        // What UpdateRegistry would also do once: the mood starts (its shared-meal letters, A-08)
        if (!data.m_IsStarted)
        {
            data.Start();
        }

        return false;
    }

    /// <summary>
    /// Every frame (from <see cref="NpcService"/>): freezes the villagers another game drives and unfreezes those this game drives
    /// again; the host frees the villagers of a talker who left and animates villagers near remote hobbits.
    /// </summary>
    public static void Tick()
    {
        bool shared = Shared;
        if (!Refresh())
        {
            s_WasShared = shared;
            return;
        }

        if (s_OrphanSweepsLeft > 0 && Time.realtimeSinceStartup >= s_OrphanSweepAt)
        {
            s_OrphanSweepsLeft--;
            s_OrphanSweepAt = Time.realtimeSinceStartup + 5f;
            ReturnOrphans();
        }

        if (!shared && s_WasShared)
        {
            // Left the room: everything is this game's own again
            s_Talkers.Clear();
            s_MealGuests.Clear();
            s_GrantedAt.Clear();
            NpcBells.Clear();
            StopAnimationReach();
        }

        if (shared && !s_WasShared && WorldActionService.LocalIsHost)
        {
            // BUG-75: a dialogue the host is in (started while alone in the room, or kept while the last other player left and
            // the table was emptied) holds its villager again before a joiner can ask to talk to it
            foreach (string id in s_LocalDialogue.ToList())
            {
                if (TalkerOf(id) == null && TryGetVillager(id, out Villager talking))
                {
                    Note($"{id}: the world is shared again while this game talks to them: holding them (BUG-75).");
                    NpcTalkHandler.BeginTalk(talking);
                }
            }
        }

        s_WasShared = shared;
        foreach (Villager villager in s_Villagers.Values)
        {
            bool puppet = shared && !DrivesHere(villager.Id);
            if (puppet && !villager.Frozen)
            {
                Freeze(villager, "driven by " + DriverName(villager.Id));
            }
            else if (!puppet && villager.Frozen)
            {
                Unfreeze(villager);
            }

            NPCHub hub = HubOf(villager);
            if (villager.Frozen && hub != null)
            {
                NpcPuppet.For(hub).Activate();
            }
        }

        if (!shared)
        {
            return;
        }

        float now = Time.realtimeSinceStartup;
        if (WorldActionService.LocalIsHost)
        {
            if (now >= s_NextLeaverTick)
            {
                s_NextLeaverTick = now + 1f;
                FreeLeavers();
            }

            if (now >= s_NextReachTick)
            {
                s_NextReachTick = now + 0.25f;
                TickAnimationReach();
            }

            UpdateReachedAnimators();
        }

        // A ring whose dialogue never started here: given up, its fade undone (BUG-72)
        NpcBells.Tick(now);

        // A talk granted (or told) whose dialogue never started here: let it go
        foreach (KeyValuePair<string, float> pair in s_GrantedAt.ToList())
        {
            if (s_LocalDialogue.Contains(pair.Key))
            {
                s_GrantedAt.Remove(pair.Key);
            }
            else if (now - pair.Value > GrantedNoDialogueSeconds)
            {
                s_GrantedAt.Remove(pair.Key);
                Talker talker = TalkerOf(pair.Key);
                if (talker != null && talker.Actor == LocalActor)
                {
                    Note($"{pair.Key}: no dialogue started {GrantedNoDialogueSeconds} s after the talk was granted; letting the villager go.");
                    NpcTalkHandler.EndTalk(pair.Key, null);
                }
            }
        }
    }

    private static string DriverName(string id)
    {
        Talker meal = MealHolderOf(id);
        if (meal != null && meal.Actor != LocalActor)
        {
            return meal.Name + "'s shared meal";
        }

        Talker talker = TalkerOf(id);
        if (talker != null && talker.Actor != LocalActor)
        {
            return talker.Name;
        }

        return "the host";
    }

    /// <summary>
    /// BUG-79: a world replaced in place (a client's forced join, a resync, a reconnect after a drop) can leave the old world's
    /// villagers out of the game's primary pool: the old <c>NPCManager</c> releases them as it goes, and that release can throw
    /// part way through the world's unload. Such a villager is an orphan: no <c>NPCData</c> of the new world has it, it keeps its
    /// old activities (which throw every frame once what they point at is gone) and stands in the world as a second copy. Every
    /// instance of the primary pool in use that no villager of the current manager holds is put back, as the game's own release
    /// does.
    /// </summary>
    private static void ReturnOrphans()
    {
        if (s_Manager == null || !Singleton<PlatformManager>.Exists || Singleton<PlatformManager>.Instance.CurrentPlatform == null)
        {
            return;
        }

        NPCPool pool;
        try
        {
            pool = Singleton<PlatformManager>.Instance.CurrentPlatform.PrimaryNPCPool;
        }
        catch (Exception)
        {
            return;
        }

        if (pool?.m_NPCPrefabs == null)
        {
            return;
        }

        HashSet<NPCInstanceInfo> held = new HashSet<NPCInstanceInfo>();
        foreach (NPCManager.NPCLookup lookup in s_Manager.m_NPCLookup)
        {
            NPCInstanceInfo instance = lookup?.Data?.m_ActiveInstance;
            if (instance != null)
            {
                held.Add(instance);
            }
        }

        List<string> returned = new List<string>();
        foreach (NPCPrefab prefab in pool.m_NPCPrefabs.Values)
        {
            foreach (NPCInstanceInfo info in prefab?.InstancesInfo ?? new List<NPCInstanceInfo>())
            {
                if (info == null || !info.InUse || held.Contains(info))
                {
                    continue;
                }

                GameObject instance = info.m_Instance;
                try
                {
                    NPCHub hub = instance != null ? instance.GetComponent<NPCHub>() : null;
                    if (hub != null)
                    {
                        hub.GetComponent<NpcPuppet>()?.Release();
                        if (hub.ActivityRunner != null)
                        {
                            try
                            {
                                hub.ActivityRunner.Cancel();
                            }
                            catch (Exception)
                            {
                                // its broken activity's cancel throws too
                            }

                            hub.ActivityRunner.m_Runner = null;
                        }
                    }

                    info.InUse = false;
                    returned.Add(instance != null ? instance.name : prefab.Prefab != null ? prefab.Prefab.name : "?");
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[NPCs] Putting back an orphaned villager ({(instance != null ? instance.name : "?")}) threw: {e.Message}");
                }
            }
        }

        if (returned.Count > 0)
        {
            OrphansReturned += returned.Count;
            Note($"{returned.Count} villager(s) the previous world left out of the pool put back (BUG-79): {string.Join(", ", returned)}.");
        }
    }

    /// <summary>
    /// Stops the villager's own AI: its scenario is cancelled (its activities, movement request and operating with it) and its
    /// registry is no longer ticked (<see cref="BeforeUpdateRegistry"/>), as the game does when another scenario takes over.
    /// </summary>
    private static void Freeze(Villager villager, string why)
    {
        villager.Frozen = true;
        Freezes++;
        NPCManager.NPCData data = villager.Lookup.Data;
        try
        {
            NPCManager.NPCScenarioEvaluator evaluator = data.m_ScenarioEvaluator;
            IScenario active = evaluator?.m_ActiveScenarioField;
            if (active != null)
            {
                active.Cancel();
                active.DeregisterScenarioCallbackReceiver(evaluator);
                evaluator.m_ActiveScenarioField = null;
            }

            data.m_PreviouslyStartedScenario = null;
            NPCHub hub = HubOf(villager);
            if (hub != null)
            {
                hub.ActivityRunner?.Cancel();
                (hub.Character as NPC)?.CancelOperation();
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[NPCs] {villager.Id}: freezing its own AI threw: {e.Message}");
        }

        villager.HasSent = false;
        villager.HasSample = false;
        Note($"{villager.Id} is a puppet here now ({why}).");
    }

    /// <summary>This game runs the villager again: its puppet lets go (the agent back on where it stands) and its registry picks its scenario afresh.</summary>
    private static void Unfreeze(Villager villager)
    {
        villager.Frozen = false;
        Unfreezes++;
        NPCHub hub = HubOf(villager);
        if (hub != null)
        {
            NpcPuppet puppet = hub.GetComponent<NpcPuppet>();
            puppet?.Deactivate();
        }

        // Its own activities decide its shop now (a dialogue's scenario has already noted the shop it keeps and registers it again)
        NpcShops.Drop(villager, "this game drives it again");

        try
        {
            villager.Lookup.Data.m_ScenarioEvaluator?.SetDirty();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[NPCs] {villager.Id}: waking its own AI threw: {e.Message}");
        }

        villager.HasSent = false;
        villager.HasSample = false;
        villager.WarpPending = true;
        Note($"{villager.Id} is run by this game again.");
    }

    /// <summary>A dialogue scenario of this game's dialogue was registered on a villager (or deregistered).</summary>
    public static void OnLocalDialogueScenario(ulong articyId, bool registered)
    {
        string id = IdOf(articyId);
        if (id == null || !TryGetVillager(id, out Villager villager))
        {
            return;
        }

        if (registered)
        {
            if (!s_LocalDialogue.Add(id))
            {
                return;
            }

            s_GrantedAt.Remove(id);
            if (villager.Frozen)
            {
                // The dialogue's scenario warps the villager into the blocking: its agent must be on before it runs
                Unfreeze(villager);
            }

            Note($"{id}: in a dialogue on this game.");
            NpcBells.OnDialogueStarted(id);
            if (Shared)
            {
                NpcTalkHandler.BeginTalk(villager);
            }

            return;
        }

        if (!s_LocalDialogue.Remove(id))
        {
            return;
        }

        Note($"{id}: its dialogue on this game is over.");
        NpcBells.OnDialogueEnded(id);
        GiveBack(id, "its dialogue here is over");
    }

    /// <summary>
    /// A ring of this game's holds the villager for its bell (BUG-72, <see cref="NpcBells"/>): this game drives it from now, so the
    /// bell's activities (to the counter) run here and the others show them.
    /// </summary>
    public static void TakeForBell(Villager villager)
    {
        if (villager != null && villager.Frozen)
        {
            Unfreeze(villager);
        }
    }

    /// <summary>
    /// This game is done with a villager it took (its dialogue is over, or its ring was given up): a client freezes it at once (no
    /// calendar scenario starts here) and tells the host where it left it; the host goes on with it.
    /// </summary>
    public static void GiveBack(string id, string why)
    {
        if (!Shared || DrivesHereFor(id) || !TryGetVillager(id, out Villager villager))
        {
            return;
        }

        NPCHub hub = HubOf(villager);
        NpcEntry? final = hub != null ? Sample(villager, hub) : (NpcEntry?)null;
        if (!WorldActionService.LocalIsHost && !villager.Frozen)
        {
            // Back to the host at once: the villager stops here (no calendar scenario starts) and shows the host's again
            Freeze(villager, why);
        }

        NpcTalkHandler.EndTalk(id, final);
    }

    // Something of this game's holds the villager: a dialogue, its shared meal, a ring of its bell
    private static bool DrivesHereFor(string id) => s_LocalDialogue.Contains(id) || s_LocalMeal.Contains(id) || NpcBells.IsHeld(id);

    /// <summary>
    /// This game's shared meal registered its meal scenario on a guest (or took it off, A-08): this game drives the guest for
    /// the meal (to its chair, seated, eating) and every other game shows it; after the meal a client's copy is a puppet again.
    /// </summary>
    public static void OnLocalMealScenario(string id, bool registered)
    {
        if (id == null || !TryGetVillager(id, out Villager villager))
        {
            return;
        }

        if (registered)
        {
            if (!s_LocalMeal.Add(id))
            {
                return;
            }

            if (villager.Frozen)
            {
                // The meal's scenario warps the guest to its chair: its agent must be on before it runs
                Unfreeze(villager);
            }

            Note($"{id}: a guest at this game's shared meal.");
            return;
        }

        if (!s_LocalMeal.Remove(id))
        {
            return;
        }

        Note($"{id}: this game's shared meal let them go.");
        if (Shared && !WorldActionService.LocalIsHost)
        {
            Freeze(villager, "its shared meal here is over");
        }
    }

    /// <summary>The host's decision (or its own meal): the player whose shared meal holds a villager as a guest.</summary>
    public static void SetMealHolder(string id, string npcName, int actor, string name)
    {
        Talker old = MealHolderOf(id);
        if (old != null && old.Actor == actor)
        {
            return;
        }

        s_MealGuests[id] = new Talker { Actor = actor, Name = name, NpcName = npcName, Since = Time.realtimeSinceStartup };
        Note($"{npcName}: a guest at {name}'s shared meal.");
        RefreshPrompts();
    }

    public static void ClearMealHolder(string id, int actor)
    {
        Talker holder = MealHolderOf(id);
        if (holder != null && (actor == 0 || holder.Actor == actor))
        {
            s_MealGuests.Remove(id);
            Note($"{holder.NpcName}: {holder.Name}'s shared meal let them go.");
            RefreshPrompts();
        }
    }

    /// <summary>The host's answer (or its own talk): who talks to a villager now.</summary>
    public static void SetTalker(string id, string npcName, int actor, string name)
    {
        Talker old = TalkerOf(id);
        if (old != null && old.Actor == actor)
        {
            return;
        }

        s_Talkers[id] = new Talker { Actor = actor, Name = name, NpcName = npcName, Since = Time.realtimeSinceStartup };
        Note($"{npcName}: {name} is talking to them.");
        RefreshPrompts();
    }

    public static void ClearTalker(string id, int actor)
    {
        Talker talker = TalkerOf(id);
        if (talker != null && (actor == 0 || talker.Actor == actor))
        {
            s_Talkers.Remove(id);
            Note($"{talker.NpcName}: {talker.Name} stopped talking to them.");
            RefreshPrompts();
        }
    }

    public static void NoteGranted(string id)
    {
        s_GrantedAt[id] = Time.realtimeSinceStartup;
    }

    /// <summary>The host: villagers whose talker left the room are its own again.</summary>
    private static void FreeLeavers()
    {
        if (s_Talkers.Count == 0)
        {
            return;
        }

        HashSet<int> inRoom = new HashSet<int>(WorldActionService.PlayersInRoom().Select(p => p.ActorID));
        foreach (KeyValuePair<string, Talker> pair in s_Talkers.Where(p => !inRoom.Contains(p.Value.Actor)).ToList())
        {
            Note($"{pair.Value.Name} left the room while talking to {pair.Value.NpcName}: the villager is the host's again.");
            ClearTalker(pair.Key, pair.Value.Actor);
            NpcTalkHandler.AnnounceEnd(pair.Key, pair.Value.NpcName, pair.Value.Actor, pair.Value.Name, null);
        }
    }

    /// <summary>The host takes a villager back where its talker's game left it (the end of a client's dialogue).</summary>
    public static void PlaceAt(string id, Vector3 position, float yaw)
    {
        if (!TryGetVillager(id, out Villager villager))
        {
            return;
        }

        NPCHub hub = HubOf(villager);
        if (hub == null)
        {
            return;
        }

        hub.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        NpcPuppet puppet = hub.GetComponent<NpcPuppet>();
        if (puppet != null && puppet.Active)
        {
            puppet.Hold(position, yaw); // until Tick wakes the host's own AI there, this frame
        }

        NavMeshAgent agent = hub.NPCMovement != null ? hub.NPCMovement.m_NavMeshAgent : null;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.Warp(position);
        }

        villager.WarpPending = true;
    }

    // ------------------------------------------------------------------ the talk prompt

    /// <summary>A villager another player talks to shows its Talk prompt disabled on this game.</summary>
    public static void RefreshPrompts()
    {
        if (!Refresh())
        {
            return;
        }

        foreach (Villager villager in s_Villagers.Values)
        {
            NPCHub hub = HubOf(villager);
            if (hub != null && hub.Dialogue != null)
            {
                RefreshPrompt(hub.Dialogue);
            }
        }

        NpcBells.RefreshTips();
    }

    public static void RefreshPrompt(NPCDialogue dialogue)
    {
        try
        {
            TotS.UI.ToolTipManager.TipGroup tips = dialogue?.m_NPCDialogueTips;
            if (tips == null || tips.Tips.Count == 0)
            {
                return;
            }

            Villager villager = VillagerOf(dialogue.m_Hub);
            bool busy = villager != null && (TalkedToByOther(villager.Id, out _) || AtOthersMeal(villager.Id, out _));
            tips.Tips[0].Enabled = !busy;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[NPCs] Could not refresh a villager's Talk prompt: " + e.Message);
        }
    }

    // ------------------------------------------------------------------ sending (the driver)

    /// <summary>
    /// A villager's warp (<c>NPCMovement.WarpWrapper</c>): if this game drives it, the next packet goes out at once with a new
    /// warp count, so the others put it there without sliding.
    /// </summary>
    public static void OnWarped(NPCMovement movement)
    {
        if (!Shared || movement == null)
        {
            return;
        }

        Villager villager = VillagerOf(movement.NPCHub);
        if (villager != null && !villager.Frozen)
        {
            villager.WarpPending = true;
        }
    }

    /// <summary>The villagers this game drives that are due to be sent now (every frame from <see cref="NpcService"/>).</summary>
    public static List<NpcEntry> CollectDue(double now)
    {
        List<NpcEntry> due = new List<NpcEntry>();
        if (!Refresh())
        {
            return due;
        }

        foreach (Villager villager in s_Villagers.Values)
        {
            if (villager.Frozen)
            {
                continue;
            }

            NPCHub hub = HubOf(villager);
            bool isOut = hub != null;
            NpcEntry entry;
            bool warped = villager.WarpPending;
            if (isOut)
            {
                Vector3 position = hub.transform.position;
                if (villager.HasSample)
                {
                    Vector3 step = position - villager.LastPosition;
                    float jump = Mathf.Max(WarpDistance, WarpSpeed * Time.deltaTime);
                    if (step.sqrMagnitude > jump * jump)
                    {
                        warped = true;
                    }
                }

                if (!villager.WasOut)
                {
                    warped = true; // out of the pool: it appears where it is
                }

                villager.LastPosition = position;
                villager.HasSample = true;
                entry = Sample(villager, hub);
            }
            else
            {
                if (villager.WasOut)
                {
                    villager.Recorder.Reset();
                }

                villager.HasSample = false;
                entry = new NpcEntry { Key = villager.Key, Out = false, Version = VersionOf(villager) };
            }

            villager.WasOut = isOut;
            villager.WarpPending = false;
            if (warped)
            {
                villager.WarpCount++;
            }

            entry.WarpCount = villager.WarpCount;

            NpcEntry sent = villager.Sent;
            bool changed = !villager.HasSent || warped || entry.Out != sent.Out || entry.Version != sent.Version || entry.Shop != sent.Shop ||
                           (entry.Out && ((entry.Position - sent.Position).sqrMagnitude > MinMove * MinMove ||
                                          Mathf.Abs(Mathf.DeltaAngle(entry.Yaw, sent.Yaw)) > MinTurnDegrees ||
                                          (entry.Velocity - sent.Velocity).sqrMagnitude > MinVelocityChange * MinVelocityChange ||
                                          !entry.Animation.Equals(sent.Animation)));
            if (changed)
            {
                villager.LastChangeAt = now;
            }

            // At once: the first, a warp, out of or back to the pool, a shop kept or left, a new generic animation
            bool urgent = !villager.HasSent || warped || entry.Out != sent.Out || entry.Shop != sent.Shop || entry.Animation.GenericNumber != sent.Animation.GenericNumber;
            double interval = now - villager.LastChangeAt < SettleSeconds ? SendInterval : IdleSendInterval;
            if (!urgent && now < villager.LastSentAt + interval)
            {
                continue;
            }

            villager.Sent = entry;
            villager.HasSent = true;
            villager.LastSentAt = now;
            due.Add(entry);
        }

        return due;
    }

    private static byte VersionOf(Villager villager)
    {
        try
        {
            return (byte)Mathf.Clamp(villager.Lookup.GetActiveVersionIndex(), 0, 255);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static NpcEntry Sample(Villager villager, NPCHub hub)
    {
        Transform root = hub.transform;
        NPCMovement movement = hub.NPCMovement;

        // The villager's own speed: NPCMovement's smoothed velocity updates only while it is drawn (not on a host far away),
        // so it comes from the position's change here
        Vector3 velocity = Vector3.zero;
        if (movement != null && movement.isActiveAndEnabled && movement.m_NavMeshAgent != null && movement.m_NavMeshAgent.enabled)
        {
            velocity = movement.m_NavMeshAgent.velocity;
        }

        return new NpcEntry
        {
            Key = villager.Key,
            Out = true,
            Version = VersionOf(villager),
            Position = root.position,
            Yaw = root.eulerAngles.y,
            Velocity = velocity,
            Animation = villager.Recorder.Capture(hub),
            Shop = NpcShops.ShopOf(hub),
        };
    }

    // ------------------------------------------------------------------ receiving (a puppet)

    /// <summary>One villager from a driver's packet: taken when that actor drives it here; spawned or sent back to the pool to match.</summary>
    public static void Receive(int fromActor, double time, NpcEntry entry)
    {
        if (!Shared || !Refresh())
        {
            return;
        }

        if (!s_ByKey.TryGetValue(entry.Key, out Villager villager))
        {
            PacketsWithoutVillager++;
            return;
        }

        int driver = DriverActor(villager.Id);
        if (driver != fromActor)
        {
            FromWrongDriver++; // the driver changed meanwhile: the new one's packets follow
            return;
        }

        if (!villager.Frozen)
        {
            return; // Tick freezes it this frame
        }

        villager.DriverOut = entry.Out;
        villager.DriverVersion = entry.Version;
        villager.DriverActor = fromActor;
        villager.LastReceivedAt = Time.realtimeSinceStartup;
        if (entry.Version != VersionOf(villager) && !villager.VersionMismatchLogged)
        {
            villager.VersionMismatchLogged = true;
            Note($"{villager.Id}: the driver's villager is version {entry.Version}, this game's {VersionOf(villager)} (each game's story switches them until A-01); shown with this game's.");
        }

        NPCManager.NPCData data = villager.Lookup.Data;
        if (!entry.Out)
        {
            NpcShops.Drop(villager, "back in the pool on its driver's game");
            if (data.IsActive)
            {
                villager.Releases++;
                Note($"{villager.Id} went back to the pool on its driver's game: released here too.");
                Singleton<NPCManager>.Instance.ReleaseNPC(villager.Lookup.ID);
            }

            return;
        }

        if (!data.IsActive && !SpawnPuppet(villager, entry))
        {
            return;
        }

        NPCHub hub = HubOf(villager);
        if (hub == null)
        {
            return;
        }

        NpcPuppet puppet = NpcPuppet.For(hub);
        puppet.Activate();
        puppet.Receive(fromActor, time, entry);
        NpcShops.Mirror(villager, hub, entry.Shop);
    }

    /// <summary>The villager is out on its driver's game: out of the pool here too, where the driver has it (the game's own spawn, at a saved place).</summary>
    private static bool SpawnPuppet(Villager villager, NpcEntry entry)
    {
        if (!Singleton<MapLocationManager>.Exists)
        {
            return false;
        }

        NPCManager.NPCData data = villager.Lookup.Data;
        try
        {
            data.m_SpawnWithSaveData = true;
            data.m_SavedLocation = new Location(entry.Position, Quaternion.Euler(0f, entry.Yaw, 0f));
            data.m_LocationRegistrations = new List<string>();
            data.SpawnNPC(data.m_ScenarioEvaluator?.ActiveScenario);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[NPCs] {villager.Id}: could not take it out of the pool for its driver's: {e.Message}");
            return false;
        }

        if (!data.IsActive)
        {
            return false; // the pool had no instance free this frame: the next packet tries again
        }

        villager.Spawns++;
        Note($"{villager.Id} is out on its driver's game: out of the pool here too, at {entry.Position}.");
        return true;
    }

    // ------------------------------------------------------------------ the host: animation near remote hobbits

    /// <summary>
    /// The host animates villagers within the game's animate distance of a remote hobbit as the game does those near its own
    /// player (<c>NPCAnimatorDistanceDriver</c>): their animator runs and generic animations start and end, so their routines
    /// go on. The game's own driver still decides for those near the host's player.
    /// </summary>
    public static void TickAnimationReach()
    {
        NPCPerformanceManager performance = PerformanceManager();
        if (performance == null)
        {
            StopAnimationReach();
            return;
        }

        float reach = performance.m_PerformanceSettings.MaxNPCAnimateDistance;
        float reachSq = reach * reach;
        List<Vector3> remotes = RemoteHobbitPositions();
        Vector3? local = TotS.Player.Instance != null ? TotS.Player.Instance.transform.position : (Vector3?)null;
        HashSet<CharacterBase> wanted = new HashSet<CharacterBase>();
        if (remotes.Count > 0)
        {
            foreach (NPCPerformanceManager.NPCComponentCache cache in performance.m_Characters)
            {
                if (cache == null || cache.IsPlayer || cache.Character == null || cache.m_NPCPlayerDistanceDriver == null)
                {
                    continue;
                }

                Vector3 at = cache.WorldPosition;
                if (local.HasValue && (at - local.Value).sqrMagnitude <= reachSq)
                {
                    continue; // the game's own reach
                }

                if (remotes.Any(r => (at - r).sqrMagnitude <= reachSq))
                {
                    wanted.Add(cache.Character);
                }
            }
        }

        foreach (NPCPerformanceManager.NPCComponentCache cache in performance.m_Characters)
        {
            if (cache?.Character == null || cache.m_NPCPlayerDistanceDriver?.m_AnimatorDriver == null)
            {
                continue;
            }

            NPCPlayerDistanceDriver.NPCAnimatorDistanceDriver driver = cache.m_NPCPlayerDistanceDriver.m_AnimatorDriver;
            bool want = wanted.Contains(cache.Character);
            bool have = s_AnimatedForRemote.Contains(cache.Character);
            if (want)
            {
                // Also again after the game switched it off itself (a new allocation registers it switched off)
                s_AnimatedForRemote.Add(cache.Character);
                AnimateAlways(cache, true);
                if (!driver.m_InPool && !driver.IsAnimating)
                {
                    driver.ToggleAnimators(enabled: true);
                }
            }
            else if (have)
            {
                s_AnimatedForRemote.Remove(cache.Character);
                AnimateAlways(cache, false);
                bool nearLocal = local.HasValue && (cache.WorldPosition - local.Value).sqrMagnitude <= reachSq;
                if (!driver.m_InPool && !nearLocal && driver.IsAnimating)
                {
                    driver.ToggleAnimators(enabled: false);
                }
            }
        }

        s_AnimatedForRemote.RemoveWhere(c => c == null);
        foreach (Animator gone in s_Culling.Keys.Where(a => a == null).ToList())
        {
            s_Culling.Remove(gone);
            s_CullingReasons.Remove(gone);
        }
    }

    private static void AnimateAlways(NPCPerformanceManager.NPCComponentCache cache, bool always)
    {
        SetAnimateAlways(cache, CullingReasonRemoteReach, always);
    }

    /// <summary>
    /// An animator animates always while it has a reason to (a remote hobbit near it on the host; a cutscene hiding it, A-09), and
    /// gets its own culling mode back when the last reason goes.
    /// </summary>
    private static void SetAnimateAlways(NPCPerformanceManager.NPCComponentCache cache, int reason, bool always)
    {
        foreach (NPCPerformanceManager.NPCComponentCache.AnimatorWrapper wrapper in cache.Animators ?? Array.Empty<NPCPerformanceManager.NPCComponentCache.AnimatorWrapper>())
        {
            Animator animator = wrapper?.m_Animator;
            if (animator == null)
            {
                continue;
            }

            s_CullingReasons.TryGetValue(animator, out int reasons);
            if (always)
            {
                if (!s_Culling.ContainsKey(animator))
                {
                    s_Culling[animator] = animator.cullingMode;
                }

                s_CullingReasons[animator] = reasons | reason;
                if (animator.cullingMode != AnimatorCullingMode.AlwaysAnimate)
                {
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            }
            else if ((reasons & reason) != 0)
            {
                reasons &= ~reason;
                if (reasons != 0)
                {
                    s_CullingReasons[animator] = reasons;
                }
                else if (s_Culling.TryGetValue(animator, out AnimatorCullingMode mode))
                {
                    animator.cullingMode = mode;
                    s_Culling.Remove(animator);
                    s_CullingReasons.Remove(animator);
                }
            }
        }
    }

    /// <summary>
    /// A cutscene hides this villager on this game (A-09, <see cref="CutsceneSync"/>): its animators animate always meanwhile, as a
    /// hidden animator culls and a villager this game drives would wait for its generic animations until the scene ends.
    /// </summary>
    public static void AnimateAlwaysForCutscene(CharacterBase character, bool always)
    {
        NPCPerformanceManager performance = character != null ? PerformanceManager() : null;
        NPCPerformanceManager.NPCComponentCache cache = performance?.m_Characters?.FirstOrDefault(c => c != null && c.Character == character);
        if (cache != null)
        {
            SetAnimateAlways(cache, CullingReasonCutscene, always);
        }
    }

    /// <summary>The cutscene is over: every animator kept animating for it goes back to its own culling (unless a remote hobbit is near).</summary>
    public static void StopAnimateAlwaysForCutscene()
    {
        NPCPerformanceManager performance = PerformanceManager();
        if (performance?.m_Characters == null)
        {
            return;
        }

        foreach (NPCPerformanceManager.NPCComponentCache cache in performance.m_Characters)
        {
            if (cache != null && !cache.IsPlayer)
            {
                SetAnimateAlways(cache, CullingReasonCutscene, false);
            }
        }
    }

    // The game's rate-limited animation updates only villagers near its own player: those near a remote hobbit are updated here
    private static void UpdateReachedAnimators()
    {
        if (s_AnimatedForRemote.Count == 0)
        {
            return;
        }

        NPCPerformanceManager performance = PerformanceManager();
        if (performance == null || !performance.m_PerformanceSettings.PerformAnimationRateLimiting)
        {
            return;
        }

        List<Vector3> remotes = RemoteHobbitPositions();
        foreach (NPCPerformanceManager.NPCComponentCache cache in performance.m_Characters)
        {
            if (cache?.Character == null || !s_AnimatedForRemote.Contains(cache.Character))
            {
                continue;
            }

            NPCPlayerDistanceDriver.NPCAnimatorDistanceDriver driver = cache.m_NPCPlayerDistanceDriver?.m_AnimatorDriver;
            if (driver == null || driver.m_InPool)
            {
                continue;
            }

            float nearest = float.MaxValue;
            foreach (Vector3 remote in remotes)
            {
                nearest = Mathf.Min(nearest, (cache.WorldPosition - remote).sqrMagnitude);
            }

            if (nearest < float.MaxValue)
            {
                performance.RateLimitedAnimation(cache, Time.deltaTime, nearest);
                ReachUpdates++;
            }
        }
    }

    /// <summary>Prefix of the game's own animator distance driver going off: not while a remote hobbit is near (on the host).</summary>
    public static bool KeepAnimating(CharacterBase character)
    {
        return character != null && s_AnimatedForRemote.Contains(character) && Shared && WorldActionService.LocalIsHost;
    }

    private static void StopAnimationReach()
    {
        if (s_AnimatedForRemote.Count == 0)
        {
            return;
        }

        NPCPerformanceManager performance = PerformanceManager();
        Vector3? local = TotS.Player.Instance != null ? TotS.Player.Instance.transform.position : (Vector3?)null;
        if (performance != null)
        {
            float reach = performance.m_PerformanceSettings.MaxNPCAnimateDistance;
            foreach (NPCPerformanceManager.NPCComponentCache cache in performance.m_Characters)
            {
                if (cache?.Character == null || !s_AnimatedForRemote.Contains(cache.Character))
                {
                    continue;
                }

                NPCPlayerDistanceDriver.NPCAnimatorDistanceDriver driver = cache.m_NPCPlayerDistanceDriver?.m_AnimatorDriver;
                bool nearLocal = local.HasValue && (cache.WorldPosition - local.Value).sqrMagnitude <= reach * reach;
                if (driver != null && !driver.m_InPool && !nearLocal && driver.IsAnimating)
                {
                    driver.ToggleAnimators(enabled: false);
                }

                AnimateAlways(cache, false);
            }
        }

        s_AnimatedForRemote.Clear();
    }

    private static NPCPerformanceManager PerformanceManager()
    {
        if (!Singleton<PlatformManager>.Exists || Singleton<PlatformManager>.Instance.CurrentPlatform == null)
        {
            return null;
        }

        return Singleton<PlatformManager>.Instance.CurrentPlatform.m_PerformanceManagers.OfType<NPCPerformanceManager>().FirstOrDefault();
    }

    private static List<Vector3> RemoteHobbitPositions()
    {
        List<Vector3> positions = new List<Vector3>();
        foreach (RemotePlayer remote in RemotePlayer.All)
        {
            if (remote != null && remote.isActiveAndEnabled)
            {
                positions.Add(remote.transform.position);
            }
        }

        return positions;
    }

    // ------------------------------------------------------------------ the game's freezes

    /// <summary>
    /// The game freezes every villager's movement in its dialogue, map, photo mode and modal states. In a shared world they are
    /// everyone's: those states leave them moving (a cutscene's suppression is skipped too, A-09: <see cref="CutsceneSync"/>).
    /// </summary>
    public static GameStateManager.IStateCapabilityAI.GameStateAIMovementBehaviour MovementBehaviour(GameStateManager.IStateCapabilityAI.GameStateAIMovementBehaviour behaviour)
    {
        return Shared && behaviour == GameStateManager.IStateCapabilityAI.GameStateAIMovementBehaviour.Frozen
            ? GameStateManager.IStateCapabilityAI.GameStateAIMovementBehaviour.FreeMovement
            : behaviour;
    }

    /// <summary>
    /// Prefix of <c>NPC.DialogueEntered</c>: the game pauses every villager's operating when a dialogue starts. In a shared world
    /// only those in this game's dialogue pause.
    /// </summary>
    public static bool ShouldPauseForDialogue(NPC npc)
    {
        if (!Shared || npc == null)
        {
            return true;
        }

        NPCDialogue dialogue = npc.NPCHub != null ? npc.NPCHub.Dialogue : null;
        return dialogue == null || dialogue.IsInDialogue();
    }

    public static void Note(string text)
    {
        LastEvent = text;
        Debug.Log("[NPCs] " + text);
    }
}
