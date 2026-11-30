using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using TotS;
using TotS.Streaming;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// The shared request, apply and broadcast round for changes to the world (backlog G-13; the rule is in
    /// <c>docs/systems/14-authority-and-areas.md</c>, "How a player acts on an area it does not own"; the helper is described
    /// in <c>docs/systems/16-world-actions.md</c>). Every world task (foraging, gardening, decorating, ...) describes its
    /// change as a <see cref="WorldAction"/> and registers an <see cref="IWorldActionHandler"/> for its kind; this service
    /// decides who does it and carries it to everyone.
    /// <list type="bullet">
    /// <item><b>The area's authority acts with the game's own code and announces it</b> (<see cref="Announce"/>): the host
    /// when it decides the area, the owner in the fallback (G-11). The result goes to everyone (Host-sequenced: an owner's goes
    /// through the host), and every game with the area repeats the world half (<see cref="IWorldActionHandler.ApplyResult"/>).</item>
    /// <item><b>Any other player asks</b> (<see cref="Request"/>) and changes nothing itself: the request goes to the host,
    /// which decides it against its live objects when it has the area loaded, waits when its own load or a grant is under
    /// way, or passes it on to the area's owner. The authority checks it (<see cref="IWorldActionHandler.Validate"/>), does
    /// the world half (<see cref="IWorldActionHandler.Apply"/>) and broadcasts the result; the player who asked gets its half
    /// (<see cref="IWorldActionHandler.Grant"/>) from that result. Requests are decided in the order they reach the
    /// authority: the first wins, a later one for the same thing is refused (<see cref="IWorldActionHandler.OnRefused"/>).</item>
    /// <item><b>An owner freezes an area</b> the host is taking over from the moment the host asks for its last snapshot:
    /// from then on its own player's actions there go through the host like anyone's, and the host holds requests until its
    /// own load of the area has read that snapshot.</item>
    /// </list>
    /// </summary>
    public class WorldActionService : ANetworkService
    {
        /// <summary>A requester gives up on an answer after this long (the action counts as refused).</summary>
        public const float RequestTimeoutSeconds = 10f;

        /// <summary>The host holds a request this long at most for the area to have an authority that can decide it.</summary>
        public const float RouteWaitSeconds = 8f;

        /// <summary>The host routes one request at most this often (an owner can bounce it during a handoff).</summary>
        public const int MaxHops = 6;

        /// <summary>
        /// A request this game gave up on (<see cref="RequestTimeoutSeconds"/>) is remembered this long, so a result that comes
        /// later still gives the requester its share (E-6.2, BUG-89; <see cref="IWorldActionLateGrant"/>).
        /// </summary>
        public const float LateAnswerSeconds = 300f;

        private const int LogSize = 80;

        private static WorldActionService s_Local;
        private static readonly Dictionary<WorldActionKind, IWorldActionHandler> s_Handlers = new Dictionary<WorldActionKind, IWorldActionHandler>();

        public override ServiceTypes ServiceType => ServiceTypes.WorldActionService;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static WorldActionService Local => s_Local;

        /// <summary>Whether this service acts on this game's world. A test bot's does not: it runs in the host's process.</summary>
        protected virtual bool IsGame => true;

        /// <summary>A request this game sent and has no answer for yet.</summary>
        public sealed class Pending
        {
            public WorldAction Action;
            public object Context;
            public float SentAt;
        }

        private sealed class Waiting
        {
            public WorldAction Action;
            public int FromActor;
            public float Since;
            public string Why = "";
        }

        // Requester: requests out, by request ID
        private readonly Dictionary<int, Pending> m_Pending = new Dictionary<int, Pending>();

        // Requester: requests given up on after the timeout, by request ID, with when (BUG-89: a late result still counts)
        private readonly Dictionary<int, (Pending pending, float gaveUpAt)> m_GaveUp = new Dictionary<int, (Pending, float)>();
        private int m_NextRequestID;

        // Host: requests waiting for an authority that can decide them
        private readonly List<Waiting> m_Waiting = new List<Waiting>();

        // Owner: areas frozen for the host's take-over, with the area table version at the freeze
        private readonly Dictionary<string, int> m_Frozen = new Dictionary<string, int>(StringComparer.Ordinal);

        private readonly List<AreaClaimService.Decision> m_Log = new List<AreaClaimService.Decision>();

        // Counters
        public int RequestsSent { get; private set; }
        public int RequestsReceived { get; private set; }
        public int Forwarded { get; private set; }
        public int HeldForAuthority { get; private set; }
        public int Decided { get; private set; }
        public int RefusedHere { get; private set; }
        public int Announced { get; private set; }
        public int ResultsApplied { get; private set; }
        public int Granted { get; private set; }
        public int RefusalsReceived { get; private set; }
        public int TimedOut { get; private set; }

        /// <summary>Results for this game's requests that came after it had given up on them (BUG-89).</summary>
        public int LateResults { get; private set; }

        /// <summary>Of those, the ones whose handler gave this player its share late (<see cref="IWorldActionLateGrant"/>).</summary>
        public int GrantedLate { get; private set; }

        /// <summary>Refusals for this game's requests that came after it had given up on them.</summary>
        public int LateRefusals { get; private set; }
        public int Bounced { get; private set; }
        public int Freezes { get; private set; }
        public float LongestAnswerSeconds { get; private set; }

        public IReadOnlyList<AreaClaimService.Decision> EventLog => m_Log;
        public IReadOnlyDictionary<int, Pending> PendingRequests => m_Pending;

        /// <summary>Requests given up on after the timeout and still remembered for a late answer (BUG-89).</summary>
        public int GaveUpCount => m_GaveUp.Count;
        public int WaitingCount => m_Waiting.Count;
        public IReadOnlyDictionary<string, int> FrozenAreas => m_Frozen;

        /// <summary>Registers the game half of one kind of world action. Every game registers the same handlers at start.</summary>
        public static void RegisterHandler(IWorldActionHandler handler)
        {
            s_Handlers[handler.Kind] = handler;
        }

        protected override void Awake()
        {
            base.Awake();
            if (IsGame)
            {
                s_Local = this;
            }
        }

        private void OnDestroy()
        {
            if (s_Local == this)
            {
                s_Local = null;
            }
        }

        protected override void StartListeningForPackets()
        {
            // Requests and refusals are sent by this service itself, straight to the layer; results go through the
            // dispatcher, Host-sequenced, so a joiner parks and replays them like any world event
            OnPreSendPacket<WorldActionRequestNetworkEvent>(_ => false);
            OnPreSendPacket<WorldActionResultNetworkEvent>(_ => true);
            OnPreSendPacket<WorldActionRefusedNetworkEvent>(_ => false);
            OnReceivedPacket<WorldActionRequestNetworkEvent>(OnRequest);
            OnReceivedPacket<WorldActionResultNetworkEvent>(OnResult);
            OnReceivedPacket<WorldActionRefusedNetworkEvent>(OnRefusal);
        }

        // Requests go to synced games only (the host, an owner), and a refusal answers a request sent once synced: only
        // results matter to a joiner
        protected override bool KeepUntilSynced(PacketCodes code) => code == PacketCodes.WorldActionResult;

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            // The world itself is in the join snapshot; results after it are replayed from the sequence table. Layout 1 adds
            // which home each player's game shows (A-18b)
            writer.Write(1);
            HomeRules.WriteSnapshot(writer);
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            int layout = reader.ReadInt32();
            if (layout >= 1)
            {
                HomeRules.ReadSnapshot(reader);
            }

            m_Pending.Clear();
            m_GaveUp.Clear();
            m_Waiting.Clear();
            m_Frozen.Clear();
            return true;
        }

        public override void OnRoomStatusChanged(IRoom room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(room, roomChangeType);
            if (IsGame)
            {
                HomeRules.RoomChanged();
            }

            m_Pending.Clear();
            m_GaveUp.Clear();
            m_Waiting.Clear();
            m_Frozen.Clear();
        }

        // ------------------------------------------------------------------ roles

        private bool InRoom => m_RealtimeLayer != null && m_RealtimeLayer.HasJoinedRoom;

        private bool IsHost => InRoom && m_RealtimeLayer.LocalPlayerIsHost;

        private bool OthersInRoom => InRoom && m_RealtimeLayer.ActivePlayers != null && m_RealtimeLayer.ActivePlayers.Count >= 2;

        private AreaClaimService Claims => GetComponent<AreaClaimService>();

        private int LocalActor => m_RealtimeLayer?.LocalPlayerActorID ?? 0;

        private string LocalName => NameOf(m_RealtimeLayer?.GetLocalPlayer());

        private static string NameOf(IPlayer player) => string.IsNullOrEmpty(player?.Name) ? "actor " + player?.ActorID : player.Name;

        /// <summary>
        /// The world is shared: this game is in a room with another player and synced. Outside that, the game acts as it
        /// always does and nothing is sent.
        /// </summary>
        public static bool InSharedWorld
        {
            get
            {
                WorldActionService service = s_Local;
                return service != null && service.OthersInRoom && service.IsSynced;
            }
        }

        /// <summary>
        /// Whether this game decides an area now, so its player acts there with the game's own code and announces it. True
        /// outside a shared world. The host decides every area no client owns; a client decides an area the host's table says
        /// it owns, unless it has frozen it for the host's take-over since.
        /// </summary>
        public static bool IsAuthorityFor(string areaKey)
        {
            WorldActionService service = s_Local;
            return !InSharedWorld || service.DecidesHere(areaKey, trustHost: false);
        }

        /// <summary>
        /// As <see cref="IsAuthorityFor(string)"/>, for an action that changes a home (A-18c, <see cref="HomeDeciders"/>): a
        /// player's home the host does not show is decided by its decider's game, whatever the area; otherwise the area's rule.
        /// </summary>
        public static bool IsAuthorityFor(string areaKey, string home)
        {
            if (!InSharedWorld)
            {
                return true;
            }

            return HomeDeciders.ClientDecides(home, out int decider) ? decider != 0 && decider == LocalActorNumber : IsAuthorityFor(areaKey);
        }

        private bool DecidesHere(string areaKey, bool trustHost)
        {
            if (string.IsNullOrEmpty(areaKey))
            {
                return IsHost;
            }

            AreaClaimService claims = Claims;
            if (IsHost)
            {
                return claims == null || !claims.TryGetOwner(areaKey, out int owner, out _) || owner == LocalActor;
            }

            AreaTable table = claims?.CurrentTable;
            if (m_Frozen.TryGetValue(areaKey, out int frozenAt))
            {
                AreaTable.Entry later = table != null && table.Version > frozenAt ? table.Entries.FirstOrDefault(e => e.Key == areaKey) : null;
                if (later == null || later.HostHas || later.OwnerActor != LocalActor)
                {
                    return false;
                }

                // Granted to this game again since the freeze
                m_Frozen.Remove(areaKey);
                Record($"{later.Name}: this game owns it again (table v{table.Version}); no longer frozen.");
                return true;
            }

            if (trustHost)
            {
                return true; // the host passed the request on to this game as the area's owner; its table may be a moment behind
            }

            AreaTable.Entry entry = table?.Entries.FirstOrDefault(e => e.Key == areaKey);
            return entry != null && !entry.HostHas && entry.OwnerActor == LocalActor;
        }

        // ------------------------------------------------------------------ this game's scenes

        private static bool TryGetStreaming(out StreamingManager streaming)
        {
            return Singleton<StreamingManager>.TryGetInstance(out streaming) && streaming != null && streaming.m_Scenes != null;
        }

        /// <summary>The area (streamed scene) an object of the world belongs to: its streamed item's scene.</summary>
        public static bool TryGetArea(GameObject gameObject, out string key, out string name)
        {
            key = null;
            name = null;
            StreamedItem streamed = gameObject != null ? gameObject.GetComponentInParent<StreamedItem>() : null;
            StreamingScene scene = streamed != null ? streamed.StreamingScene : null;
            if (scene == null || string.IsNullOrEmpty(scene.m_Key))
            {
                return false;
            }

            key = scene.m_Key;
            name = AreaClaimService.SceneName(scene, key);
            return true;
        }

        /// <summary>The scene has read its state and is not unloading: its live objects are what the area holds.</summary>
        public static bool IsAreaLive(string key)
        {
            if (!TryGetStreaming(out StreamingManager streaming) || key == null || !streaming.m_Scenes.TryGetValue(key, out StreamingScene scene) || scene == null)
            {
                return false;
            }

            if (scene.m_Loader is not StreamingSceneLoaderRuntime loader)
            {
                return scene.StreamedScene != null; // always loaded (no runtime loader)
            }

            return loader.m_State == StreamingSceneLoaderRuntime.State.Active || loader.m_State == StreamingSceneLoaderRuntime.State.UnloadQueued;
        }

        private static bool SceneExists(string key)
        {
            return TryGetStreaming(out StreamingManager streaming) && key != null && streaming.m_Scenes.ContainsKey(key);
        }

        private static int HostLoadCount(string key)
        {
            return TryGetStreaming(out StreamingManager streaming) && AreaClaimService.LoadCounts(streaming).TryGetValue(key, out int count) ? count : 0;
        }

        // ------------------------------------------------------------------ the game's side

        /// <summary>
        /// The authority did an action with the game's own code: tells everyone (nothing in a world that is not shared).
        /// The result is Host-sequenced: an owner's goes to the host, which applies it to its copy and passes it on.
        /// </summary>
        /// <param name="quiet">Not logged unless trace logging is on (A-07's periodic fishing spots).</param>
        /// <param name="home">The home the action changes (A-18b, <see cref="WorldAction.Home"/>), or null.</param>
        public static void Announce(WorldActionKind kind, string areaKey, string areaName, ulong target, byte[] data, bool quiet = false, string home = null)
        {
            WorldActionService service = s_Local;
            if (!InSharedWorld)
            {
                return;
            }

            WorldAction result = new WorldAction
            {
                Kind = kind,
                Stage = WorldActionStage.Done,
                AreaKey = areaKey ?? "",
                AreaName = areaName ?? "",
                Target = target,
                DoneByActor = service.LocalActor,
                DoneByName = service.LocalName,
                Data = data ?? Array.Empty<byte>(),
                Home = home,
            };

            service.Announced++;
            if (!quiet || Configs.Debug_TraceLogging)
            {
                string role = result.IsHomeAction && !service.IsHost && HomeDeciders.DecidesHere(result.Home)
                    ? $"{HomeRules.HomeName(result.Home)}'s decider"
                    : result.IsGlobal ? "the host" : "the area's authority";
                service.Record($"{result}: done here as {role}; telling everyone.");
            }

            WorldActionResultNetworkEvent.Broadcast(result.Serialize());
        }

        /// <summary>This game's actor number in the room (0 outside one).</summary>
        public static int LocalActorNumber => s_Local?.LocalActor ?? 0;

        private static int s_ApplyingOthers;

        /// <summary>
        /// This game is applying another player's action (deciding their request, or repeating a result neither asked nor done
        /// here): what the game's own code counts then is that player's, counted on their game (A-01's quest counters).
        /// </summary>
        public static bool ApplyingOthers => s_ApplyingOthers > 0;

        /// <summary>The player whose request this game is deciding now (0: none): a quest change it causes is theirs (A-01).</summary>
        public static int ApplyingFor { get; private set; }

        /// <summary>A player's user ID by actor number (the key of their record, <c>NetworkPlayerData</c>), or null.</summary>
        public static string UserIdOf(int actor)
        {
            WorldActionService service = s_Local;
            return actor == 0 || service?.m_RealtimeLayer == null ? null : service.m_RealtimeLayer.GetPlayerByActorID(actor)?.UserID;
        }

        /// <summary>This game's player's user ID in the room (null outside one).</summary>
        public static string LocalUserId => s_Local?.m_RealtimeLayer?.HasJoinedRoom == true ? s_Local.m_RealtimeLayer.GetLocalPlayer()?.UserID : null;

        /// <summary>Whether this game is the room's host.</summary>
        public static bool LocalIsHost => s_Local != null && s_Local.IsHost;

        /// <summary>The host's actor number in the room (0 outside one).</summary>
        public static int HostActorNumber => s_Local?.m_RealtimeLayer?.HasJoinedRoom == true ? s_Local.m_RealtimeLayer.GetHostPlayer()?.ActorID ?? 0 : 0;

        /// <summary>
        /// Whether the host decides an area now (A-18b's edit rule): no client owns it in the host's table (the host may still
        /// be loading it). True outside a shared world and for a global action (empty key).
        /// </summary>
        public static bool HostDecidesArea(string areaKey)
        {
            WorldActionService service = s_Local;
            if (!InSharedWorld || string.IsNullOrEmpty(areaKey))
            {
                return true;
            }

            AreaClaimService claims = service.Claims;
            if (service.IsHost)
            {
                return claims == null || !claims.TryGetOwner(areaKey, out int owner, out _) || owner == service.LocalActor;
            }

            AreaTable.Entry entry = claims?.CurrentTable?.Entries.FirstOrDefault(e => e.Key == areaKey);
            return entry == null || entry.HostHas || entry.OwnerActor == 0;
        }

        /// <summary>
        /// Whether the host has an area loaded now (A-18b: another player's home is changed only where the host's live objects
        /// are). True outside a shared world and for a global action (empty key).
        /// </summary>
        public static bool HostHasArea(string areaKey)
        {
            WorldActionService service = s_Local;
            if (!InSharedWorld || string.IsNullOrEmpty(areaKey))
            {
                return true;
            }

            if (service.IsHost)
            {
                return IsAreaLive(areaKey);
            }

            AreaTable.Entry entry = service.Claims?.CurrentTable?.Entries.FirstOrDefault(e => e.Key == areaKey);
            return entry != null && entry.HostHas;
        }

        /// <summary>The client that owns an area in the host's table (0: the host decides it).</summary>
        public static int OwnerOfArea(string areaKey)
        {
            WorldActionService service = s_Local;
            if (!InSharedWorld || string.IsNullOrEmpty(areaKey))
            {
                return 0;
            }

            AreaClaimService claims = service.Claims;
            if (service.IsHost)
            {
                return claims != null && claims.TryGetOwner(areaKey, out int owner, out _) ? owner : 0;
            }

            AreaTable.Entry entry = claims?.CurrentTable?.Entries.FirstOrDefault(e => e.Key == areaKey);
            return entry == null || entry.HostHas ? 0 : entry.OwnerActor;
        }

        /// <summary>
        /// A client in a room whose world is not synced yet: loading the host's world (a join, a resync, a rejoin after a
        /// drop). Every area is the host's (or its owner's) until this game's claims are granted.
        /// </summary>
        public static bool JoiningAsClient => s_Local != null && s_Local.InRoom && !s_Local.IsHost && !s_Local.IsSynced;

        /// <summary>The players in the room now (this game's own included); empty outside one.</summary>
        public static List<IPlayer> PlayersInRoom()
        {
            WorldActionService service = s_Local;
            return service != null && service.InRoom && service.m_RealtimeLayer.ActivePlayers != null
                ? service.m_RealtimeLayer.ActivePlayers.Where(p => p != null).ToList()
                : new List<IPlayer>();
        }

        /// <summary>A player in the room by user ID, or null.</summary>
        public static IPlayer PlayerByUserId(string userId)
        {
            return string.IsNullOrEmpty(userId) ? null : PlayersInRoom().FirstOrDefault(p => string.Equals(p.UserID, userId, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Whether this game is waiting for an answer to a request of this kind for this target.</summary>
        public static bool HasPending(WorldActionKind kind, ulong target)
        {
            WorldActionService service = s_Local;
            return service != null && service.m_Pending.Values.Any(p => p.Action.Kind == kind && p.Action.Target == target);
        }

        /// <summary>
        /// A player acts on an area this game does not decide: asks the area's authority, through the host, and changes
        /// nothing here. <paramref name="context"/> is kept for the handler's <see cref="IWorldActionHandler.Grant"/> or
        /// <see cref="IWorldActionHandler.OnRefused"/>. False when a request for the same thing is already out.
        /// </summary>
        public static bool Request(WorldActionKind kind, string areaKey, string areaName, ulong target, byte[] data, object context, string home = null)
        {
            WorldActionService service = s_Local;
            if (!InSharedWorld || HasPending(kind, target))
            {
                return false;
            }

            WorldAction request = new WorldAction
            {
                Kind = kind,
                Stage = WorldActionStage.Request,
                AreaKey = areaKey ?? "",
                AreaName = areaName ?? "",
                Target = target,
                RequestID = ++service.m_NextRequestID,
                RequesterActor = service.LocalActor,
                RequesterName = service.LocalName,
                Data = data ?? Array.Empty<byte>(),
                Home = home,
            };

            service.m_Pending[request.RequestID] = new Pending { Action = request, Context = context, SentAt = Time.realtimeSinceStartup };
            service.RequestsSent++;
            if (service.IsHost)
            {
                // The host's player in an area a client owns (only during a handoff): routed like anyone's
                service.Record($"{request}: asked here (a client decides this area).");
                service.Route(request, service.LocalActor);
            }
            else
            {
                IPlayer host = service.m_RealtimeLayer.GetHostPlayer();
                service.m_RealtimeLayer.SendCustomPacket(PacketCodes.WorldActionRequest, new WorldActionRequestNetworkEvent(null, request.Serialize()).Serialize(),
                    host.ActorID);
                service.Record($"{request}: sent to the host ({(request.IsGlobal ? "the host decides it" : "this game does not decide the area")}).");
            }

            return true;
        }

        /// <summary>
        /// Called on an owner when the host asks for its snapshot because the host is loading the area (G-12): from now on
        /// this game does not decide it, so its player's actions there go through the host, which holds them until its own
        /// load has read the snapshot.
        /// </summary>
        public static void FreezeForTakeOver(string areaKey, string areaName)
        {
            WorldActionService service = s_Local;
            if (service == null || string.IsNullOrEmpty(areaKey) || service.IsHost)
            {
                return;
            }

            service.m_Frozen[areaKey] = service.Claims?.CurrentTable?.Version ?? 0;
            service.Freezes++;
            service.Record($"{areaName}: the host is taking it over; frozen here (this player's actions there now go through the host).");
        }

        // ------------------------------------------------------------------ requests

        private void OnRequest(WorldActionRequestNetworkEvent requestEvent)
        {
            IPlayer sender = requestEvent.Packet?.Sender;
            if (sender == null || sender.IsLocal)
            {
                return;
            }

            WorldAction request;
            try
            {
                request = WorldAction.Deserialize(requestEvent.Action);
            }
            catch (Exception e)
            {
                LogError($"Could not read a world action request from {NameOf(sender)}: {e.Message}");
                return;
            }

            RequestsReceived++;
            if (IsHost)
            {
                Route(request, sender.ActorID);
            }
            else if (sender.IsHost)
            {
                // Passed on by the host to this game, the area's owner
                DecideAsOwner(request);
            }
        }

        /// <summary>The host: decides a request here, holds it until an authority can decide it, or passes it on to the owner.</summary>
        private void Route(WorldAction request, int fromActor)
        {
            if (request.Hops >= MaxHops)
            {
                Refuse(request, WorldAction.Reasons.NoAuthority, $"routed {request.Hops} times without an authority deciding it");
                return;
            }

            request.Hops++;
            request.ToOwner = false;
            if (!TryRouteNow(request, out string why))
            {
                HeldForAuthority++;
                m_Waiting.Add(new Waiting { Action = request, FromActor = fromActor, Since = Time.realtimeSinceStartup, Why = why });
                Record($"{request}: held: {why}.");
            }
        }

        /// <summary>False when nobody can decide the request yet (<paramref name="why"/>); otherwise it is decided or passed on.</summary>
        private bool TryRouteNow(WorldAction request, out string why)
        {
            why = null;
            string home = HomeDeciders.RoutedHome(request);
            if (home != null && HomeDeciders.ClientDecides(home, out int decider) && decider != 0 && decider != LocalActor && decider != request.RequesterActor)
            {
                // A-18c: a player's home the host does not show is decided by the client the host named, whatever the area
                WorldAction forward = request.Clone();
                forward.ToOwner = true;
                m_RealtimeLayer.SendCustomPacket(PacketCodes.WorldActionRequest, new WorldActionRequestNetworkEvent(null, forward.Serialize()).Serialize(), decider);
                Forwarded++;
                Record($"{request}: passed on to actor {decider}, who decides {HomeRules.HomeName(home)}.");
                return true;
            }

            if (request.IsGlobal)
            {
                // Global state (the household's inventories, G-15): the host decides it, always with its live objects
                Decide(request);
                return true;
            }

            if (!SceneExists(request.AreaKey))
            {
                Refuse(request, WorldAction.Reasons.NoAuthority, "the host has no such area");
                return true;
            }

            AreaClaimService claims = Claims;
            if (claims != null && claims.TryGetOwner(request.AreaKey, out int owner, out string ownerName) && owner != LocalActor)
            {
                WorldAction forward = request.Clone();
                forward.ToOwner = true;
                m_RealtimeLayer.SendCustomPacket(PacketCodes.WorldActionRequest, new WorldActionRequestNetworkEvent(null, forward.Serialize()).Serialize(), owner);
                Forwarded++;
                Record($"{request}: passed on to {ownerName}, who owns the area.");
                return true;
            }

            if (IsAreaLive(request.AreaKey))
            {
                Decide(request);
                return true;
            }

            why = HostLoadCount(request.AreaKey) > 0 ? "the host is loading the area" : "nobody decides the area yet";
            return false;
        }

        /// <summary>An owner: decides a request the host passed on, or sends it back when it no longer decides the area.</summary>
        private void DecideAsOwner(WorldAction request)
        {
            string home = HomeDeciders.RoutedHome(request);
            if (home != null)
            {
                // A-18c: passed on as the home's decider (a player's home the host does not show): this game decides it while
                // it shows it, whatever the area
                if (!IsGame || !HomeRules.ShowsHere(home) || HomeLayer.Busy)
                {
                    Bounced++;
                    Refuse(request, WorldAction.Reasons.NotAuthority, !IsGame ? "a test bot decides nothing" : $"it no longer shows {HomeRules.HomeName(home)}");
                    return;
                }

                Decide(request);
                return;
            }

            if (!IsGame || !DecidesHere(request.AreaKey, trustHost: request.ToOwner) || !IsAreaLive(request.AreaKey))
            {
                string why = !IsGame ? "a test bot decides nothing" : !IsAreaLive(request.AreaKey) ? "it no longer has the area loaded" : "it no longer decides the area";
                Bounced++;
                Refuse(request, WorldAction.Reasons.NotAuthority, why);
                return;
            }

            Decide(request);
        }

        /// <summary>The authority: checks the request against its live objects, does it and broadcasts the result, or refuses it.</summary>
        private void Decide(WorldAction request)
        {
            if (!s_Handlers.TryGetValue(request.Kind, out IWorldActionHandler handler) || !IsGame)
            {
                Refuse(request, WorldAction.Reasons.Unknown, IsGame ? $"no handler for {request.Kind}" : "a test bot decides nothing");
                return;
            }

            string refusal;
            string code;
            byte[] data;
            try
            {
                refusal = HomeRules.RefusalForDecider(request, IsHost, out code) ?? handler.Validate(request, out code);
                int previousFor = ApplyingFor;
                s_ApplyingOthers++;
                ApplyingFor = request.RequesterActor != LocalActor ? request.RequesterActor : 0;
                try
                {
                    data = refusal == null ? handler.Apply(request) : null;
                }
                finally
                {
                    s_ApplyingOthers--;
                    ApplyingFor = previousFor;
                }
            }
            catch (Exception e)
            {
                LogError($"{request}: failed while deciding it: {e}");
                Refuse(request, WorldAction.Reasons.Unknown, "failed: " + e.Message);
                return;
            }

            if (refusal != null)
            {
                Refuse(request, code, refusal);
                return;
            }

            WorldAction result = request.Clone();
            result.Stage = WorldActionStage.Done;
            result.DoneByActor = LocalActor;
            result.DoneByName = LocalName;
            result.ReasonCode = "";
            result.Reason = "";
            result.Data = data ?? Array.Empty<byte>();
            Decided++;
            string role = !IsHost && HomeDeciders.RoutedHome(request) is string home
                ? $"{HomeRules.HomeName(home)}'s decider"
                : request.IsGlobal ? "the host" : "the area's authority";
            Record($"{request}: done here as {role}; telling everyone.");
            WorldActionResultNetworkEvent.Broadcast(result.Serialize());
        }

        private void Refuse(WorldAction request, string code, string reason)
        {
            WorldAction refusal = request.Clone();
            refusal.Stage = WorldActionStage.Refused;
            refusal.DoneByActor = LocalActor;
            refusal.DoneByName = LocalName;
            refusal.ReasonCode = code ?? WorldAction.Reasons.Unknown;
            refusal.Reason = reason ?? "";
            RefusedHere++;
            Record($"{request}: refused here ({refusal.ReasonCode}: {refusal.Reason}).");
            SendRefusal(refusal);
        }

        private void SendRefusal(WorldAction refusal)
        {
            byte[] body = new WorldActionRefusedNetworkEvent(null, refusal.Serialize()).Serialize();
            if (!IsHost)
            {
                IPlayer host = m_RealtimeLayer.GetHostPlayer();
                if (host != null)
                {
                    m_RealtimeLayer.SendCustomPacket(PacketCodes.WorldActionRefused, body, host.ActorID);
                }

                return;
            }

            if (refusal.RequesterActor == LocalActor)
            {
                HandleOwnRefusal(refusal);
            }
            else if (m_RealtimeLayer.GetPlayerByActorID(refusal.RequesterActor) != null)
            {
                m_RealtimeLayer.SendCustomPacket(PacketCodes.WorldActionRefused, body, refusal.RequesterActor);
            }
        }

        private void OnRefusal(WorldActionRefusedNetworkEvent refusalEvent)
        {
            IPlayer sender = refusalEvent.Packet?.Sender;
            if (sender == null || sender.IsLocal)
            {
                return;
            }

            WorldAction refusal;
            try
            {
                refusal = WorldAction.Deserialize(refusalEvent.Action);
            }
            catch (Exception e)
            {
                LogError($"Could not read a world action refusal from {NameOf(sender)}: {e.Message}");
                return;
            }

            if (IsHost)
            {
                // From an owner. One that no longer decides the area sends the request back: ask whoever decides it now.
                if (refusal.ReasonCode == WorldAction.Reasons.NotAuthority)
                {
                    WorldAction again = refusal.Clone();
                    again.Stage = WorldActionStage.Request;
                    again.ReasonCode = "";
                    again.Reason = "";
                    Record($"{again}: {NameOf(sender)} sent it back ({refusal.Reason}); asking the area's authority again.");
                    Route(again, sender.ActorID);
                    return;
                }

                Record($"{refusal}: refused by {NameOf(sender)} ({refusal.ReasonCode}: {refusal.Reason}); passing it on.");
                SendRefusal(refusal);
                return;
            }

            if (sender.IsHost && refusal.RequesterActor == LocalActor)
            {
                HandleOwnRefusal(refusal);
            }
        }

        private void HandleOwnRefusal(WorldAction refusal)
        {
            RefusalsReceived++;
            if (!m_Pending.TryGetValue(refusal.RequestID, out Pending pending))
            {
                if (m_GaveUp.Remove(refusal.RequestID))
                {
                    // BUG-89: counted as refused at the timeout already, and nothing was done for it: nothing to undo
                    LateRefusals++;
                }

                Record($"{refusal}: refused ({refusal.ReasonCode}), but this game no longer waits for it.");
                return;
            }

            m_Pending.Remove(refusal.RequestID);
            float waited = Time.realtimeSinceStartup - pending.SentAt;
            LongestAnswerSeconds = Math.Max(LongestAnswerSeconds, waited);
            Record($"{refusal}: refused by {refusal.DoneByName} after {waited:0.00} s ({refusal.ReasonCode}: {refusal.Reason}).");
            if (IsGame)
            {
                HomeRules.TellDeciderRefused(refusal);
            }

            if (IsGame && s_Handlers.TryGetValue(refusal.Kind, out IWorldActionHandler handler))
            {
                try
                {
                    handler.OnRefused(refusal, pending.Context);
                }
                catch (Exception e)
                {
                    LogError($"{refusal}: showing the refusal failed: {e}");
                }
            }
        }

        // ------------------------------------------------------------------ results

        private void OnResult(WorldActionResultNetworkEvent resultEvent)
        {
            Packet packet = resultEvent.Packet;
            WorldAction result;
            try
            {
                result = WorldAction.Deserialize(resultEvent.Action);
            }
            catch (Exception e)
            {
                LogError($"Could not read a world action result: {e.Message}");
                return;
            }

            if (IsHost && packet?.Sender != null && !packet.Sender.IsLocal && !result.IsGlobal &&
                !(result.IsHomeAction && HomeDeciders.DeciderOf(result.Home) == packet.Sender.ActorID))
            {
                // A client's result: it should be the area's owner (a moment after a take-over it may still think it is)
                AreaClaimService claims = Claims;
                if (claims != null && (!claims.TryGetOwner(result.AreaKey, out int owner, out _) || owner != packet.Sender.ActorID))
                {
                    LogWarning($"{result}: done by {NameOf(packet.Sender)}, which does not own the area in the host's table; applied and passed on anyway.");
                }
            }

            if (!IsGame)
            {
                return; // a test bot: the world in this process is the host's
            }

            if (!s_Handlers.TryGetValue(result.Kind, out IWorldActionHandler handler))
            {
                LogWarning($"{result}: no handler for {result.Kind} here; not applied.");
                return;
            }

            try
            {
                if (result.RequesterActor != 0 && result.RequesterActor == LocalActor && m_Pending.TryGetValue(result.RequestID, out Pending pending))
                {
                    m_Pending.Remove(result.RequestID);
                    float waited = Time.realtimeSinceStartup - pending.SentAt;
                    LongestAnswerSeconds = Math.Max(LongestAnswerSeconds, waited);
                    Granted++;
                    Record($"{result}: done by {result.DoneByName} after {waited:0.00} s; this player gets its share.");
                    handler.Grant(result, pending.Context);
                }
                else if (result.RequesterActor != 0 && result.RequesterActor == LocalActor && m_GaveUp.TryGetValue(result.RequestID, out (Pending pending, float gaveUpAt) late))
                {
                    // BUG-89 (E-6.2): the authority did it after this game had counted it refused. The world half stands
                    // (ApplyResult, below), so the requester's half must too, or a take-out is in no inventory, a pick gone
                    // with nothing given, a put-in in two places, a villager held by nobody's dialogue
                    m_GaveUp.Remove(result.RequestID);
                    LateResults++;
                    float waited = Time.realtimeSinceStartup - late.pending.SentAt;
                    LongestAnswerSeconds = Math.Max(LongestAnswerSeconds, waited);
                    if (handler is IWorldActionLateGrant lateHandler)
                    {
                        GrantedLate++;
                        Record($"{result}: done by {result.DoneByName} after {waited:0.00} s, after this game had given up on it; this player gets its share now.");
                        lateHandler.GrantLate(result, late.pending.Context);
                    }
                    else
                    {
                        Record($"{result}: done by {result.DoneByName} after {waited:0.00} s, after this game had given up on it; {result.Kind} has no late share here.");
                    }
                }

                // A-18b: an action in the home this game is switching to, newer than the host's copy it switches with: applied
                // once the switch is done
                if (result.IsHomeAction && HomeLayer.Defers(result))
                {
                    return;
                }

                // A-18b: an action in a home this game does not show changes nothing here (this game's copy of that home is
                // fetched afresh when it shows it)
                if (result.IsHomeAction && !HomeRules.ShowsHere(result.Home))
                {
                    HomeRules.SkippedResults++;
                    if (Configs.Debug_TraceLogging)
                    {
                        Log($"{result}: in a home this game does not show; not applied here.");
                    }

                    return;
                }

                ApplyHere(handler, result);
                ResultsApplied++;
                if (result.IsHomeAction)
                {
                    HomeDeciders.NoteChange(result.Home); // A-18c: a decider sends the home to the host soon
                }

                if (Configs.Debug_TraceLogging && result.DoneByActor != LocalActor)
                {
                    Log($"{result}: applied here (done by {result.DoneByName}).");
                }
            }
            catch (Exception e)
            {
                LogError($"{result}: applying it failed: {e}");
            }
        }

        private void ApplyHere(IWorldActionHandler handler, WorldAction result)
        {
            // Another player's action (not this game's request nor its own; a gift is its receiver's own inventory)
            bool others = result.RequesterActor != LocalActor && result.DoneByActor != LocalActor && result.Kind != WorldActionKind.Gift;
            s_ApplyingOthers += others ? 1 : 0;
            try
            {
                handler.ApplyResult(result);
            }
            finally
            {
                s_ApplyingOthers -= others ? 1 : 0;
            }
        }

        /// <summary>A-18b: a result held while this game switched to its home (<see cref="HomeLayer.Defers"/>), applied now.</summary>
        public static void ApplyDeferred(WorldAction result)
        {
            WorldActionService service = s_Local;
            if (service == null || !service.IsGame || !s_Handlers.TryGetValue(result.Kind, out IWorldActionHandler handler))
            {
                return;
            }

            try
            {
                if (!HomeRules.ShowsHere(result.Home))
                {
                    HomeRules.SkippedResults++;
                    return;
                }

                service.ApplyHere(handler, result);
                service.ResultsApplied++;
                HomeDeciders.NoteChange(result.Home);
            }
            catch (Exception e)
            {
                service.LogError($"{result}: applying it after the switch failed: {e}");
            }
        }

        // ------------------------------------------------------------------ every frame

        /// <summary>Every frame on the game's own service (not a test bot's): for handlers with work of their own (G-18's leavers).</summary>
        public static event Action EveryFrame;

        // LateUpdate, not Update: an Update here would hide ANetworkService's
        private void LateUpdate()
        {
            float now = Time.realtimeSinceStartup;
            if (IsGame && EveryFrame != null)
            {
                try
                {
                    EveryFrame();
                }
                catch (Exception e)
                {
                    LogError("A world action's frame work failed: " + e);
                }
            }

            if (m_Pending.Count > 0)
            {
                foreach (Pending pending in m_Pending.Values.Where(p => now - p.SentAt > RequestTimeoutSeconds).ToList())
                {
                    m_Pending.Remove(pending.Action.RequestID);
                    m_GaveUp[pending.Action.RequestID] = (pending, now);
                    TimedOut++;
                    WorldAction refusal = pending.Action.Clone();
                    refusal.Stage = WorldActionStage.Refused;
                    refusal.ReasonCode = WorldAction.Reasons.NoAnswer;
                    refusal.Reason = $"no answer within {RequestTimeoutSeconds:0} s";
                    Record($"{pending.Action}: {refusal.Reason}; counted as refused.");
                    if (IsGame && s_Handlers.TryGetValue(refusal.Kind, out IWorldActionHandler handler))
                    {
                        try
                        {
                            handler.OnRefused(refusal, pending.Context);
                        }
                        catch (Exception e)
                        {
                            LogError($"{refusal}: showing the refusal failed: {e}");
                        }
                    }
                }
            }

            if (m_GaveUp.Count > 0)
            {
                foreach (int id in m_GaveUp.Where(e => now - e.Value.gaveUpAt > LateAnswerSeconds).Select(e => e.Key).ToList())
                {
                    m_GaveUp.Remove(id);
                }
            }

            if (m_Waiting.Count == 0 || !IsHost)
            {
                return;
            }

            // Taken out first: deciding one can add another (a refusal, a re-route)
            List<Waiting> waiting = new List<Waiting>(m_Waiting);
            m_Waiting.Clear();
            foreach (Waiting entry in waiting)
            {
                if (TryRouteNow(entry.Action, out string why))
                {
                    continue;
                }

                if (now - entry.Since > RouteWaitSeconds)
                {
                    Refuse(entry.Action, WorldAction.Reasons.NoAuthority, $"held {now - entry.Since:0.0} s: {why}");
                    continue;
                }

                entry.Why = why;
                m_Waiting.Add(entry);
            }
        }

        private void Record(string text)
        {
            m_Log.Add(new AreaClaimService.Decision(Time.realtimeSinceStartup, text));
            if (m_Log.Count > LogSize)
            {
                m_Log.RemoveRange(0, m_Log.Count - LogSize);
            }

            Log(text);
        }
    }
}
