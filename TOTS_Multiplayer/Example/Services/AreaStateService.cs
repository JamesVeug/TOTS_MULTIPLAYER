using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using TotS;
using TotS.SaveGame;
using TotS.Streaming;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// Moves areas' state between games (backlog G-12; the rule is in <c>docs/systems/14-authority-and-areas.md</c>,
    /// "Keeping the host's copy current" and "Handoffs"). An area is a streamed scene; its state is its buffer plus the
    /// item records the buffer refers to (<see cref="AreaState"/>).
    /// <list type="bullet">
    /// <item><b>A client loads an area only from the host's latest copy.</b> When one of its world scenes is queued to load it
    /// asks the host (<see cref="AreaStateRequestNetworkEvent"/>), and the scene's load waits, after Unity has loaded the
    /// scene and before <c>StreamingScene.LoadEnd</c> reads its buffer, until the answer is in (at most
    /// <see cref="ClientHoldSeconds"/>). The answer replaces the scene's buffer and brings the item records.</item>
    /// <item><b>The host answers from its live scene</b> when it has the area loaded (written as an unload writes it), and
    /// first waits for its own load to finish when it is loading it, or <see cref="AreaClaimService.ClaimGraceSeconds"/>
    /// for that load to start (its copy of the client's hobbit enters the zone a little after the client's). An area it
    /// has not loaded is answered with its stored buffer, after getting a fresh snapshot from the area's owner if a
    /// client owns it.</item>
    /// <item><b>Owners keep the host's copy current</b> (the fallback areas of G-11): an owner sends a snapshot every
    /// <see cref="PeriodicSeconds"/> while it changes, a final one when it unloads the area, and one whenever the host
    /// asks: another player is loading the area, the host is loading it itself (its load waits for that snapshot, at most
    /// <see cref="HostHoldSeconds"/>), or a player is joining (the join snapshot is taken after every owner has
    /// answered, at most <see cref="OwnerAnswerSeconds"/>). The host stores each as that scene's buffer, merges the item
    /// records, and counts a version per area.</item>
    /// </list>
    /// World actions (picks, G-13) are not this service's: <see cref="WorldActionService"/> carries them live to every game
    /// that has the area loaded; an owner asked for a snapshot because the host is loading the area freezes it there
    /// (<see cref="TakeOverReason"/>).
    /// </summary>
    public class AreaStateService : ANetworkService
    {
        /// <summary>A loading client waits at most this long for the host's copy, then loads from its own buffer.</summary>
        public const float ClientHoldSeconds = 20f;

        /// <summary>The host's own load of an area a client owned waits at most this long for the owner's snapshot.</summary>
        public const float HostHoldSeconds = 10f;

        /// <summary>The host waits at most this long for an owner's answer before it answers a loader or takes a join snapshot.</summary>
        public const float OwnerAnswerSeconds = 5f;

        /// <summary>A snapshot from a client that owned the area until this long ago is still taken (its final one).</summary>
        public const float LastOwnerSeconds = 10f;

        /// <summary>An owner writes its areas this often and sends those that changed.</summary>
        public const float PeriodicSeconds = 5f;

        /// <summary>The host answers a loader within this long whatever happens (its own load failing, say).</summary>
        public const float MaxAnswerSeconds = 15f;

        /// <summary>
        /// The reason of the host's snapshot request when it is loading an area a client owns: the owner freezes the area
        /// (G-13, <see cref="WorldActionService.FreezeForTakeOver"/>).
        /// </summary>
        public const string TakeOverReason = "the host is loading it";

        private const int LogSize = 80;

        private static AreaStateService s_Local;

        public override ServiceTypes ServiceType => ServiceTypes.AreaStateService;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static AreaStateService Local => s_Local;

        /// <summary>Whether this service reads and writes this game's scenes. A test bot's does not.</summary>
        protected virtual bool IsGame => true;

        // ------------------------------------------------------------------ state

        /// <summary>The host's record of its copy of an area.</summary>
        public sealed class Copy
        {
            public string Key;
            public string Name;
            public int Version;
            public string Hash = "";
            public int Bytes;
            public int ItemRecords;
            public string Source = "";
            public float At;

            // The items the copy refers to, as known when it was captured (null: read from the buffer when needed)
            public HashSet<ulong> ItemIds;
        }

        /// <summary>A client's record of the last copy it received for an area.</summary>
        public sealed class Received
        {
            public string Key;
            public string Name;
            public int Version;
            public string Hash = "";
            public int Bytes;
            public string Kind = "";
            public string From = "";
            public float At;
            public float WaitedSeconds;
            public string Items = "";
            public bool UsedByLoad;
        }

        private sealed class PendingLoad
        {
            public string Key;
            public string Name;
            public int RequestID;
            public float RequestedAt;
            public bool Answered;
            public bool HoldLogged;
            public AreaState State;
        }

        private sealed class Awaiting
        {
            public string Key;
            public string Name;
            public int Actor;
            public string ActorName;
            public int RequestID;
            public float Since;
            public float Deadline;
            public string Reason;
            public bool Done;
            public string Outcome;
        }

        // Host: its copies, the owner snapshots it waits for, and who owned an area until a moment ago
        private readonly Dictionary<string, Copy> m_Copies = new Dictionary<string, Copy>(StringComparer.Ordinal);
        private readonly Dictionary<string, Awaiting> m_Awaiting = new Dictionary<string, Awaiting>(StringComparer.Ordinal);
        private readonly Dictionary<string, (int actor, float at)> m_LastOwner = new Dictionary<string, (int, float)>(StringComparer.Ordinal);
        private readonly Dictionary<string, (int actor, float at)> m_LastFinal = new Dictionary<string, (int, float)>(StringComparer.Ordinal);

        // Client: loads waiting for the host's copy, scenes the host said hold no state, the copies received
        private readonly Dictionary<string, PendingLoad> m_Pending = new Dictionary<string, PendingLoad>(StringComparer.Ordinal);
        private readonly HashSet<string> m_Stateless = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, Received> m_Received = new Dictionary<string, Received>(StringComparer.Ordinal);

        // Client as owner: when the table last said this game owns an area, and the hash of the last snapshot sent
        private readonly Dictionary<string, float> m_LastOwnedAt = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> m_LastSentHash = new Dictionary<string, string>(StringComparer.Ordinal);
        private float m_NextPeriodic;
        private bool m_Capturing;

        // Transfers in (per sender and transfer ID) and the next number out
        private readonly Dictionary<(int, int), SnapshotTransfer.Receiver> m_Incoming = new Dictionary<(int, int), SnapshotTransfer.Receiver>();
        private int m_NextTransferID;
        private int m_NextRequestID;

        // World scene keys (those with a LoadCount), refreshed now and then
        private readonly HashSet<string> m_WorldKeys = new HashSet<string>(StringComparer.Ordinal);
        private float m_WorldKeysAt = float.NegativeInfinity;

        private readonly List<AreaClaimService.Decision> m_Log = new List<AreaClaimService.Decision>();
        private int m_RoomGeneration;

        // Counters
        public int RequestsReceived { get; private set; }
        public int AnsweredLive { get; private set; }
        public int AnsweredStored { get; private set; }
        public int AnsweredStateless { get; private set; }
        public int OwnerSnapshotsTaken { get; private set; }
        public int OwnerSnapshotsRefused { get; private set; }
        public int OwnerRequestsSent { get; private set; }
        public int HostHolds { get; private set; }
        public int HostHoldTimeouts { get; private set; }
        public int RequestsSent { get; private set; }
        public int AnswersReceived { get; private set; }
        public int ClientHolds { get; private set; }
        public int ClientHoldTimeouts { get; private set; }
        public int AnswersTooLate { get; private set; }
        public float LongestHoldSeconds { get; private set; }
        public int PeriodicSent { get; private set; }
        public int FinalsSent { get; private set; }
        public int OwnerAnswersSent { get; private set; }

        public IReadOnlyList<AreaClaimService.Decision> EventLog => m_Log;
        public IReadOnlyDictionary<string, Copy> Copies => m_Copies;
        public IReadOnlyDictionary<string, Received> ReceivedCopies => m_Received;
        public int PendingLoads => m_Pending.Count;
        public int AwaitingOwners => m_Awaiting.Values.Count(a => !a.Done && Time.realtimeSinceStartup <= a.Deadline);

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
            // Every packet is sent by this service itself, straight to the layer
            OnPreSendPacket<AreaStateRequestNetworkEvent>(_ => false);
            OnPreSendPacket<AreaStateChunkNetworkEvent>(_ => false);
            OnPreSendPacket<AreaSnapshotRequestNetworkEvent>(_ => false);
            OnReceivedPacket<AreaStateRequestNetworkEvent>(OnStateRequest);
            OnReceivedPacket<AreaStateChunkNetworkEvent>(OnStateChunk);
            OnReceivedPacket<AreaSnapshotRequestNetworkEvent>(OnSnapshotRequest);
        }

        // Nothing sent before a joiner's world has loaded is for it: requests go to the host, which is synced from the start
        protected override bool KeepUntilSynced(PacketCodes code) => false;

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            // A joiner's buffers come in the world save; nothing else to send
            writer.Write(0);
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            reader.ReadInt32();
            m_Pending.Clear();
            m_Stateless.Clear();
            m_Received.Clear();
            m_LastOwnedAt.Clear();
            m_LastSentHash.Clear();
            return true;
        }

        public override void OnRoomStatusChanged(IRoom room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(room, roomChangeType);
            m_RoomGeneration++;
            m_Copies.Clear();
            m_Awaiting.Clear();
            m_LastOwner.Clear();
            m_LastFinal.Clear();
            m_Pending.Clear();
            m_Stateless.Clear();
            m_Received.Clear();
            m_LastOwnedAt.Clear();
            m_LastSentHash.Clear();
            m_Incoming.Clear();
            m_Capturing = false;
        }

        // ------------------------------------------------------------------ roles

        private bool InRoom => m_RealtimeLayer != null && m_RealtimeLayer.HasJoinedRoom;

        private bool IsHost => InRoom && m_RealtimeLayer.LocalPlayerIsHost;

        /// <summary>A synced client of a room whose host is someone else.</summary>
        private bool IsSyncedClient
        {
            get
            {
                if (!InRoom || m_RealtimeLayer.LocalPlayerIsHost || !IsSynced)
                {
                    return false;
                }

                IPlayer host = m_RealtimeLayer.GetHostPlayer();
                return host != null && !host.IsLocal;
            }
        }

        private bool OthersInRoom => InRoom && m_RealtimeLayer.ActivePlayers != null && m_RealtimeLayer.ActivePlayers.Count >= 2;

        private static bool TryGetStreaming(out StreamingManager streaming)
        {
            return Singleton<StreamingManager>.TryGetInstance(out streaming) && streaming != null && streaming.m_Scenes != null;
        }

        private static StreamingScene FindScene(string key)
        {
            return TryGetStreaming(out StreamingManager streaming) && streaming.m_Scenes.TryGetValue(key, out StreamingScene scene) ? scene : null;
        }

        private static StreamingSceneLoaderRuntime.State? LoaderState(StreamingScene scene)
        {
            return scene?.m_Loader is StreamingSceneLoaderRuntime runtime ? runtime.m_State : (StreamingSceneLoaderRuntime.State?)null;
        }

        /// <summary>The scene has read its state and is not unloading: it can be written from its live objects.</summary>
        private static bool IsLive(StreamingScene scene)
        {
            StreamingSceneLoaderRuntime.State? state = LoaderState(scene);
            return state == StreamingSceneLoaderRuntime.State.Active || state == StreamingSceneLoaderRuntime.State.UnloadQueued;
        }

        /// <summary>The scene has not read a buffer yet in its current load (or is not loading): a new buffer may replace its own.</summary>
        private static bool BeforeLoadEnd(StreamingScene scene)
        {
            StreamingSceneLoaderRuntime.State? state = LoaderState(scene);
            return state == null || state == StreamingSceneLoaderRuntime.State.Unloaded || state == StreamingSceneLoaderRuntime.State.LoadQueued ||
                   state == StreamingSceneLoaderRuntime.State.Loading || state == StreamingSceneLoaderRuntime.State.LoadFail;
        }

        /// <summary>A scene of the streamed world (it has a <c>LoadCount</c>): those are the areas whose loads wait.</summary>
        private bool IsWorldScene(string key)
        {
            if (Time.realtimeSinceStartup - m_WorldKeysAt > 2f && TryGetStreaming(out StreamingManager streaming))
            {
                m_WorldKeysAt = Time.realtimeSinceStartup;
                m_WorldKeys.Clear();
                foreach (string worldKey in AreaClaimService.LoadCounts(streaming).Keys)
                {
                    m_WorldKeys.Add(worldKey);
                }
            }

            return m_WorldKeys.Contains(key);
        }

        private static string NameOf(IPlayer player) => string.IsNullOrEmpty(player?.Name) ? "actor " + player?.ActorID : player.Name;

        private string LocalName => NameOf(m_RealtimeLayer?.GetLocalPlayer());

        // ------------------------------------------------------------------ the game's loads (patches)

        /// <summary>
        /// Postfix on <c>StreamingSceneLoaderRuntime.Update</c>: a scene was just queued to load. A client asks the host
        /// for its copy at once, so the answer is usually in by the time Unity has loaded the scene; the host asks the
        /// area's owner, if a client owns it, for its last snapshot.
        /// </summary>
        public static void OnLoadQueued(StreamingSceneLoaderRuntime loader)
        {
            AreaStateService service = s_Local;
            string key = loader?.StreamingScene?.m_Key;
            if (service == null || string.IsNullOrEmpty(key))
            {
                return;
            }

            try
            {
                if (service.IsSyncedClient && service.IsWorldScene(key) && !service.m_Stateless.Contains(key))
                {
                    service.Request(key, AreaClaimService.SceneName(loader.StreamingScene, key), queued: true);
                }
                else if (service.IsHost)
                {
                    service.HostCheckOwnerBeforeLoad(key, AreaClaimService.SceneName(loader.StreamingScene, key));
                }
            }
            catch (Exception e)
            {
                service.LogError($"Could not handle the queued load of {key}: {e}");
            }
        }

        /// <summary>
        /// Prefix on <c>StreamingSceneLoaderRuntime.UpdateLoadingState</c>: true holds the load for this frame, after Unity
        /// has loaded the scene and before <c>LoadEnd</c> reads its buffer. A client holds every world scene until the
        /// host's copy is in; the host holds an area a client owned until that owner's last snapshot is in.
        /// </summary>
        public static bool HoldLoad(StreamingSceneLoaderRuntime loader)
        {
            AreaStateService service = s_Local;
            string key = loader?.StreamingScene?.m_Key;
            if (service == null || string.IsNullOrEmpty(key) || !UnityLoadDone(loader))
            {
                return false; // Unity is still loading it: let the game go on with that
            }

            try
            {
                if (service.IsSyncedClient)
                {
                    return service.ClientHold(loader, key);
                }

                if (service.IsHost)
                {
                    return service.HostHold(key, AreaClaimService.SceneName(loader.StreamingScene, key));
                }
            }
            catch (Exception e)
            {
                service.LogError($"Could not decide whether to hold the load of {key}: {e}");
            }

            return false;
        }

        /// <summary>Unity has finished loading the scene: the next <c>UpdateLoadingState</c> would run <c>LoadEnd</c>.</summary>
        private static bool UnityLoadDone(StreamingSceneLoaderRuntime loader)
        {
            switch (loader)
            {
                case StreamingSceneLoaderByPath byPath:
                    return byPath.m_LoadOperation != null && byPath.m_LoadOperation.isDone;
                case StreamingSceneLoaderAddressable addressable:
                    return addressable.m_LoadHandle.IsValid() && addressable.m_LoadHandle.IsDone;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Postfix on <c>StreamingScene.UnloadStart</c>: the scene has just written its buffer and its live objects still
        /// exist. The host records its copy; an owner sends it to the host as its final snapshot.
        /// </summary>
        public static void OnUnloadStart(StreamingScene scene)
        {
            AreaStateService service = s_Local;
            string key = scene?.m_Key;
            if (service == null || string.IsNullOrEmpty(key) || !service.OthersInRoom)
            {
                return;
            }

            try
            {
                string name = AreaClaimService.SceneName(scene, key);
                if (service.IsHost)
                {
                    if (scene.StreamedScene != null || service.m_Copies.ContainsKey(key))
                    {
                        service.RecordCopy(key, name, scene.m_Buffer, AreaState.CollectItemIds(scene), "the host's unload");
                    }
                }
                else if (service.IsSyncedClient && service.OwnedRecently(key) && scene.StreamedScene != null)
                {
                    AreaState state = service.MakeState(key, name, AreaState.StateKind.OwnerFinal, scene.m_Buffer, AreaState.CollectItemIds(scene), 0,
                        $"{service.LocalName} (unloading it)");
                    service.SendStateToHost(state);
                    service.FinalsSent++;
                    service.m_LastSentHash[key] = AreaState.HashOf(scene.m_Buffer);
                    service.Record($"{name}: unloading it as its owner: sent the final snapshot to the host ({state.BufferLength:N0} bytes, " +
                                   $"hash {AreaState.HashOf(scene.m_Buffer)}, {state.Items.Count} item record(s)).");
                }
            }
            catch (Exception e)
            {
                service.LogError($"Could not handle the unload of {key}: {e}");
            }
        }

        // ------------------------------------------------------------------ a client loading an area

        /// <summary>
        /// Asks the host for an area's copy, unless a request for it is already out: from the moment a load is queued
        /// (<paramref name="queued"/>: a request older than a few seconds belongs to an earlier load and is replaced) or
        /// while a load waits for it (never replaced).
        /// </summary>
        private PendingLoad Request(string key, string name, bool queued)
        {
            if (m_Pending.TryGetValue(key, out PendingLoad existing) && (!queued || Time.realtimeSinceStartup - existing.RequestedAt < 3f))
            {
                return existing;
            }

            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            PendingLoad pending = new PendingLoad
            {
                Key = key,
                Name = name,
                RequestID = ++m_NextRequestID,
                RequestedAt = Time.realtimeSinceStartup,
            };

            m_Pending[key] = pending;
            m_RealtimeLayer.SendCustomPacket(PacketCodes.AreaStateRequest, new AreaStateRequestNetworkEvent(null, key, name, pending.RequestID).Serialize(),
                host.ActorID);
            RequestsSent++;
            if (Configs.Debug_TraceLogging)
            {
                Log($"{name}: queued to load here; asked the host for its copy (request {pending.RequestID}).");
            }

            return pending;
        }

        private bool ClientHold(StreamingSceneLoaderRuntime loader, string key)
        {
            if (!IsWorldScene(key) || m_Stateless.Contains(key))
            {
                return false;
            }

            string name = AreaClaimService.SceneName(loader.StreamingScene, key);
            PendingLoad pending = Request(key, name, queued: false);
            float waited = Time.realtimeSinceStartup - pending.RequestedAt;
            if (pending.Answered)
            {
                m_Pending.Remove(key);
                if (m_Received.TryGetValue(key, out Received received) && received.Version == pending.State.Version && received.Hash == AreaState.HashOf(pending.State.Buffer))
                {
                    received.UsedByLoad = true;
                }

                LongestHoldSeconds = Math.Max(LongestHoldSeconds, waited);
                if (pending.HoldLogged || Configs.Debug_TraceLogging)
                {
                    Log($"{name}: loading it from the host's copy ({pending.State}); {waited:0.00} s after asking.");
                }

                return false;
            }

            if (waited > ClientHoldSeconds)
            {
                m_Pending.Remove(key);
                ClientHoldTimeouts++;
                LogWarning($"{name}: the host's copy did not come within {ClientHoldSeconds:0} s (request {pending.RequestID}): loading it from " +
                           "this game's own buffer, which may be out of date.");
                return false;
            }

            if (!pending.HoldLogged)
            {
                pending.HoldLogged = true;
                ClientHolds++;
                Record($"{name}: loaded by Unity; holding it before it reads its state until the host's copy arrives (asked {waited:0.00} s ago).");
            }

            return true;
        }

        private void OnClientState(AreaState state, IPlayer sender, float receivedAt)
        {
            AnswersReceived++;
            StreamingScene scene = FindScene(state.Key);
            bool forLoad = m_Pending.TryGetValue(state.Key, out PendingLoad pending) && pending.RequestID == state.RequestID;
            if (!state.HasState)
            {
                m_Stateless.Add(state.Key);
                if (forLoad)
                {
                    pending.Answered = true;
                    pending.State = state;
                }

                Log($"{state.Name}: the host says it holds no world state; it loads as it is from now on.");
                return;
            }

            if (scene == null || !BeforeLoadEnd(scene))
            {
                AnswersTooLate++;
                LogWarning($"{state.Name}: the host's copy ({state}) arrived after this game had already read the scene ({AreaState.StateOf(scene)}); not used.");
                if (forLoad)
                {
                    m_Pending.Remove(state.Key);
                }

                return;
            }

            AreaState.ApplyResult items = state.ApplyItemRecords();
            scene.m_Buffer = state.Buffer;
            m_Received[state.Key] = new Received
            {
                Key = state.Key,
                Name = state.Name,
                Version = state.Version,
                Hash = AreaState.HashOf(state.Buffer),
                Bytes = state.BufferLength,
                Kind = state.Kind.ToString(),
                From = state.From,
                At = receivedAt,
                WaitedSeconds = forLoad ? receivedAt - pending.RequestedAt : -1f,
                Items = items.ToString(),
            };

            if (forLoad)
            {
                pending.Answered = true;
                pending.State = state;
            }
            else if (LoaderState(scene) == StreamingSceneLoaderRuntime.State.Unloaded && m_Pending.TryGetValue(state.Key, out PendingLoad older))
            {
                // The load it was for was called off; the copy is still newer than this game's own
                m_Pending.Remove(older.Key);
            }

            Record($"{state.Name}: got the host's copy ({state}); {items}" +
                   (forLoad ? $"; {receivedAt - pending.RequestedAt:0.00} s after asking." : " (its load was called off; kept as this game's buffer)."));
        }

        // ------------------------------------------------------------------ the host answering a loader

        private void OnStateRequest(AreaStateRequestNetworkEvent request)
        {
            IPlayer sender = request.Packet?.Sender;
            if (sender == null || sender.IsLocal || !IsHost || string.IsNullOrEmpty(request.Key))
            {
                return;
            }

            RequestsReceived++;
            AnswerLoad(sender, request.Key, string.IsNullOrEmpty(request.Name) ? request.Key : request.Name, request.RequestID, m_RoomGeneration).Forget();
        }

        private async UniTaskVoid AnswerLoad(IPlayer requester, string key, string name, int requestID, int generation)
        {
            float start = Time.realtimeSinceStartup;
            string waitedFor = null;
            bool askedOwner = false;
            while (true)
            {
                if (generation != m_RoomGeneration || !IsHost || m_RealtimeLayer.GetPlayerByActorID(requester.ActorID) == null)
                {
                    return;
                }

                float now = Time.realtimeSinceStartup;
                StreamingScene scene = FindScene(key);
                AreaState state = null;
                if (scene == null)
                {
                    state = MakeStateless(key, name, requestID);
                }
                else if (now - start > MaxAnswerSeconds)
                {
                    LogWarning($"{name}: still no copy to send {NameOf(requester)} after {MaxAnswerSeconds:0} s ({waitedFor ?? "?"}; the host's scene is " +
                               $"{AreaState.StateOf(scene)}): sending the stored buffer.");
                    state = StoredState(key, name, scene, requestID);
                }
                else if (m_Awaiting.TryGetValue(key, out Awaiting awaiting) && StillWaiting(awaiting))
                {
                    waitedFor = $"{awaiting.ActorName}'s snapshot ({awaiting.Reason})";
                }
                else
                {
                    StreamingSceneLoaderRuntime.State? loaderState = LoaderState(scene);
                    int hostCount = HostLoadCount(key);
                    if (IsLive(scene) || loaderState == StreamingSceneLoaderRuntime.State.Ignore || loaderState == null)
                    {
                        if (scene.StreamedScene == null && (loaderState != null || scene.m_Buffer == null))
                        {
                            state = MakeStateless(key, name, requestID);
                        }
                        else if (loaderState == null)
                        {
                            state = StoredState(key, name, scene, requestID);
                        }
                        else if (CanCapture())
                        {
                            state = await CaptureLive(scene, key, name, AreaState.StateKind.HostLive, requestID, "the host (live)");
                            if (state != null)
                            {
                                Copy copy = RecordCopy(key, name, state.Buffer, new HashSet<ulong>(state.Items.Select(i => i.ID)), "the host (live, for a loading player)");
                                state.Version = copy.Version;
                            }
                        }
                        else
                        {
                            waitedFor = "the host's own save or load to finish";
                        }
                    }
                    else if (loaderState == StreamingSceneLoaderRuntime.State.Unloaded || loaderState == StreamingSceneLoaderRuntime.State.LoadFail)
                    {
                        if (hostCount > 0)
                        {
                            waitedFor = "the host's own load to be queued";
                        }
                        else if (!askedOwner && Claims != null && Claims.TryGetOwner(key, out int owner, out string ownerName) && owner != requester.ActorID)
                        {
                            // A client owns it: its latest changes first (once; then the stored buffer holds its answer)
                            askedOwner = true;
                            StartAwaiting(key, name, owner, ownerName, $"{NameOf(requester)} is loading it", OwnerAnswerSeconds);
                            waitedFor = $"{ownerName}'s snapshot";
                        }
                        else if (!askedOwner && now - start < AreaClaimService.ClaimGraceSeconds)
                        {
                            waitedFor = "the host's own load to start";
                        }
                        else
                        {
                            state = StoredState(key, name, scene, requestID);
                        }
                    }
                    else
                    {
                        // Queued, loading, reading its state, or writing it as it unloads: the copy comes when that is done
                        waitedFor = $"the host's own {(loaderState == StreamingSceneLoaderRuntime.State.PreUnloading || loaderState == StreamingSceneLoaderRuntime.State.Unloading ? "unload" : "load")}";
                    }
                }

                if (state != null)
                {
                    if (generation != m_RoomGeneration || m_RealtimeLayer.GetPlayerByActorID(requester.ActorID) == null)
                    {
                        return;
                    }

                    SendState(state, requester.ActorID);
                    switch (state.Kind)
                    {
                        case AreaState.StateKind.HostLive:
                            AnsweredLive++;
                            break;
                        case AreaState.StateKind.Stateless:
                            AnsweredStateless++;
                            break;
                        default:
                            AnsweredStored++;
                            break;
                    }

                    if (state.Kind != AreaState.StateKind.Stateless || Configs.Debug_TraceLogging)
                    {
                        Record($"{name}: sent {NameOf(requester)} the host's copy ({state}), {Time.realtimeSinceStartup - start:0.00} s after its request" +
                               (waitedFor != null ? $" (waited for {waitedFor})." : "."));
                    }

                    return;
                }

                await UniTask.Yield();
            }
        }

        private AreaState MakeStateless(string key, string name, int requestID)
        {
            return new AreaState { Key = key, Name = name, Kind = AreaState.StateKind.Stateless, RequestID = requestID, From = LocalName, HasState = false };
        }

        /// <summary>The host's stored buffer of an area it has not loaded, with the records of the items it refers to.</summary>
        private AreaState StoredState(string key, string name, StreamingScene scene, int requestID)
        {
            m_Copies.TryGetValue(key, out Copy copy);
            HashSet<ulong> ids = new HashSet<ulong>();
            try
            {
                ids.UnionWith(AreaState.DynamicItemIds(scene.m_Buffer));
            }
            catch (Exception e)
            {
                LogWarning($"{name}: could not read the item IDs of the stored buffer: {e.Message}");
            }

            if (copy?.ItemIds != null)
            {
                ids.UnionWith(copy.ItemIds);
            }

            copy = RecordCopy(key, name, scene.m_Buffer, copy?.ItemIds, copy?.Source ?? "the save");
            AreaState state = MakeState(key, name, AreaState.StateKind.HostStored, scene.m_Buffer, ids, requestID, $"{LocalName} (stored: {copy.Source})");
            state.Version = copy.Version;
            return state;
        }

        private AreaState MakeState(string key, string name, AreaState.StateKind kind, byte[] buffer, IEnumerable<ulong> itemIds, int requestID, string from)
        {
            AreaState state = new AreaState
            {
                Key = key,
                Name = name,
                Kind = kind,
                RequestID = requestID,
                From = from,
                HasState = true,
                Buffer = buffer,
            };

            int missing = state.AddItemRecords(itemIds ?? Enumerable.Empty<ulong>());
            if (missing > 0 && Configs.Debug_TraceLogging)
            {
                Log($"{name}: {missing} item(s) the copy refers to do not exist here.");
            }

            return state;
        }

        /// <summary>Whether a scene can be written now: no save is being written or read, which writes scenes too.</summary>
        private static bool CanCapture()
        {
            if (SaveGameManager.Instance != null && !SaveGameManager.Instance.IsIdle)
            {
                return false;
            }

            return !TryGetStreaming(out StreamingManager streaming) || streaming.m_SaveLoadState == StreamingManager.SaveLoadState.Idle;
        }

        /// <summary>
        /// Writes a loaded scene as its unload would (PreWrite, which may read the terrain back from the GPU over a few
        /// frames; Write; PostWrite), with the records of the items it refers to. Null if the scene stopped being live.
        /// </summary>
        private async UniTask<AreaState> CaptureLive(StreamingScene scene, string key, string name, AreaState.StateKind kind, int requestID, string from)
        {
            StreamContext context = new StreamContext();
            scene.PreWrite(context);
            float deadline = Time.realtimeSinceStartup + 5f;
            while (true)
            {
                context.UpdateAsyncTasks();
                if (!context.IsAsyncTaskRunning)
                {
                    break;
                }

                if (Time.realtimeSinceStartup > deadline)
                {
                    LogWarning($"{name}: writing it took more than 5 s (its PreWrite tasks did not finish); not written.");
                    return null;
                }

                await UniTask.Yield();
            }

            if (!IsLive(scene))
            {
                return null; // it started unloading meanwhile: the caller looks again
            }

            byte[] buffer;
            using (MemoryStream stream = new MemoryStream())
            {
                scene.Write(context, stream);
                buffer = stream.ToArray();
            }

            scene.PostWrite(context);
            return MakeState(key, name, kind, buffer, AreaState.CollectItemIds(scene), requestID, from);
        }

        // ------------------------------------------------------------------ the host's copies

        private AreaClaimService Claims => GetComponent<AreaClaimService>();

        private static int HostLoadCount(string key)
        {
            if (!TryGetStreaming(out StreamingManager streaming))
            {
                return 0;
            }

            return AreaClaimService.LoadCounts(streaming).TryGetValue(key, out int count) ? count : 0;
        }

        /// <summary>Records the host's copy of an area; its version goes up when the copy differs from the last one recorded.</summary>
        private Copy RecordCopy(string key, string name, byte[] buffer, HashSet<ulong> itemIds, string source, int itemRecords = -1)
        {
            string hash = AreaState.HashOf(buffer);
            if (!m_Copies.TryGetValue(key, out Copy copy))
            {
                copy = new Copy { Key = key, Name = name };
                m_Copies[key] = copy;
            }

            if (copy.Hash != hash)
            {
                copy.Version++;
                copy.Hash = hash;
                copy.Bytes = buffer?.Length ?? 0;
                copy.Source = source;
                copy.At = Time.realtimeSinceStartup;
                if (itemRecords >= 0)
                {
                    copy.ItemRecords = itemRecords;
                }

                if (copy.Version > 1)
                {
                    Record($"{name}: the host's copy is now v{copy.Version} ({copy.Bytes:N0} bytes, hash {hash}; from {source}).");
                }
            }

            if (itemIds != null)
            {
                copy.ItemIds = itemIds;
                copy.ItemRecords = itemIds.Count;
            }

            return copy;
        }

        /// <summary>The host's copy of an area for the status: version, hash, size; null when it has none recorded.</summary>
        public Copy CopyOf(string key) => m_Copies.TryGetValue(key, out Copy copy) ? copy : null;

        // ------------------------------------------------------------------ the host and owners

        /// <summary>Called by <see cref="AreaClaimService"/> when the host's LoadCount rises in an area a client owns.</summary>
        public void OnHostTakeOver(string key, string name, int ownerActor, string ownerName)
        {
            if (!IsGame || !IsHost)
            {
                return;
            }

            StartAwaiting(key, name, ownerActor, ownerName, TakeOverReason, HostHoldSeconds, onceForTakeOver: true);
        }

        /// <summary>Called by <see cref="AreaClaimService"/> when an owner releases an area: its final snapshot is on its way.</summary>
        public void OnOwnerReleased(string key, string name, int ownerActor, string ownerName)
        {
            if (!IsGame || !IsHost)
            {
                return;
            }

            m_LastOwner[key] = (ownerActor, Time.realtimeSinceStartup);

            // The final snapshot is written at UnloadStart, which can come before the poll that sends the release: then
            // it is already here and nothing is due
            if (m_LastFinal.TryGetValue(key, out (int actor, float at) final) && final.actor == ownerActor &&
                Time.realtimeSinceStartup - final.at <= LastOwnerSeconds)
            {
                return;
            }

            if (!m_Awaiting.TryGetValue(key, out Awaiting awaiting) || awaiting.Done)
            {
                m_Awaiting[key] = new Awaiting
                {
                    Key = key,
                    Name = name,
                    Actor = ownerActor,
                    ActorName = ownerName,
                    Since = Time.realtimeSinceStartup,
                    Deadline = Time.realtimeSinceStartup + OwnerAnswerSeconds,
                    Reason = "it released it; its final snapshot is due",
                };
            }
        }

        /// <summary>Called by <see cref="AreaClaimService"/> when an owner leaves the room: no snapshot will come.</summary>
        public void OnOwnerGone(string key, string name, string ownerName)
        {
            if (!IsGame || !IsHost)
            {
                return;
            }

            if (m_Awaiting.TryGetValue(key, out Awaiting awaiting) && !awaiting.Done)
            {
                Resolve(awaiting, "its owner left the room");
            }

            Copy copy = CopyOf(key);
            Record($"{name}: its owner {ownerName} left the room; the host keeps its last copy" +
                   (copy != null ? $" (v{copy.Version}, hash {copy.Hash}, from {copy.Source}, {Time.realtimeSinceStartup - copy.At:0.0} s old)." : " (the save's: no snapshot came)."));
        }

        private void HostCheckOwnerBeforeLoad(string key, string name)
        {
            if (Claims != null && Claims.TryGetOwner(key, out int owner, out string ownerName))
            {
                StartAwaiting(key, name, owner, ownerName, TakeOverReason, HostHoldSeconds, onceForTakeOver: true);
            }
        }

        private bool HostHold(string key, string name)
        {
            HostCheckOwnerBeforeLoad(key, name);
            if (!m_Awaiting.TryGetValue(key, out Awaiting awaiting) || awaiting.Done)
            {
                return false;
            }

            bool timedOut = Time.realtimeSinceStartup > awaiting.Deadline;
            if (!StillWaiting(awaiting))
            {
                if (timedOut)
                {
                    HostHoldTimeouts++;
                    LogWarning($"{name}: the host loads its own copy: {awaiting.ActorName}'s snapshot did not come in time.");
                }

                return false;
            }

            if (awaiting.Outcome == null)
            {
                awaiting.Outcome = "holding";
                HostHolds++;
                Record($"{name}: the host's load holds before it reads its state until {awaiting.ActorName}'s snapshot arrives ({awaiting.Reason}).");
            }

            return true;
        }

        /// <summary>
        /// Asks an owner for a fresh snapshot and records that the host waits for it, unless it has already asked and is
        /// waiting. <paramref name="onceForTakeOver"/>: the host loading the area asks once (for 30 s), however often it looks.
        /// </summary>
        private void StartAwaiting(string key, string name, int actor, string actorName, string reason, float seconds, bool onceForTakeOver = false)
        {
            float now = Time.realtimeSinceStartup;
            m_Awaiting.TryGetValue(key, out Awaiting current);
            if (current != null && current.Actor == actor && current.RequestID != 0 && (!current.Done || (onceForTakeOver && now - current.Since < 30f)))
            {
                return;
            }

            if (m_RealtimeLayer.GetPlayerByActorID(actor) == null)
            {
                return;
            }

            int requestID = ++m_NextRequestID;
            Awaiting awaiting = current != null && !current.Done && current.Actor == actor
                ? current
                : new Awaiting { Key = key, Name = name, Actor = actor, ActorName = actorName, Since = now };
            awaiting.Deadline = Math.Max(awaiting.Deadline, now + seconds);
            awaiting.RequestID = requestID;
            awaiting.Reason = reason;
            m_Awaiting[key] = awaiting;
            m_RealtimeLayer.SendCustomPacket(PacketCodes.AreaSnapshotRequest, new AreaSnapshotRequestNetworkEvent(null, key, name, requestID, reason).Serialize(), actor);
            OwnerRequestsSent++;
            Record($"{name}: asked its owner {actorName} for a fresh snapshot ({reason}).");
        }

        private void Resolve(Awaiting awaiting, string outcome)
        {
            awaiting.Done = true;
            awaiting.Outcome = outcome;
        }

        /// <summary>The host still waits for this owner snapshot: not in, its time not up, and its owner still in the room.</summary>
        private bool StillWaiting(Awaiting awaiting)
        {
            if (awaiting.Done)
            {
                return false;
            }

            if (Time.realtimeSinceStartup > awaiting.Deadline)
            {
                Resolve(awaiting, "timed out");
                Record($"{awaiting.Name}: {awaiting.ActorName}'s snapshot did not come within {awaiting.Deadline - awaiting.Since:0.0} s ({awaiting.Reason}); " +
                       "the host goes on with its stored copy.");
                return false;
            }

            if (m_RealtimeLayer.GetPlayerByActorID(awaiting.Actor) == null)
            {
                Resolve(awaiting, "its owner left the room");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Before a join snapshot: asks every client that owns an area for a fresh snapshot and waits until each has
        /// answered (at most <see cref="OwnerAnswerSeconds"/>), so the world the joiner gets has their latest changes.
        /// </summary>
        public async UniTask RefreshOwnedAreasForJoin(string joiner)
        {
            await RefreshOwnedAreas($"{joiner} is joining", $"Before {joiner}'s join snapshot");
        }

        /// <summary>
        /// Asks every client that owns an area for a fresh snapshot and waits until each has answered (at most
        /// <see cref="OwnerAnswerSeconds"/>): before a join snapshot, and before the host writes a save (G-20). Returns one
        /// line per area (its name, owner and what came of it); empty when no client owns an area.
        /// </summary>
        public async UniTask<List<string>> RefreshOwnedAreas(string reason, string logPrefix)
        {
            List<string> outcomes = new List<string>();
            if (!IsGame || !IsHost || Claims == null)
            {
                return outcomes;
            }

            List<(string key, string name, int actor, string ownerName)> owned = Claims.OwnedAreas();
            if (owned.Count == 0)
            {
                return outcomes;
            }

            float start = Time.realtimeSinceStartup;
            foreach ((string key, string name, int actor, string ownerName) in owned)
            {
                StartAwaiting(key, name, actor, ownerName, reason, OwnerAnswerSeconds);
            }

            while (owned.Any(o => m_Awaiting.TryGetValue(o.key, out Awaiting a) && StillWaiting(a)))
            {
                await UniTask.Yield();
            }

            outcomes.AddRange(owned.Select(o => $"{o.name} ({o.ownerName}): " +
                                                (m_Awaiting.TryGetValue(o.key, out Awaiting a) && a.Done ? a.Outcome : "no answer")));

            Record($"{logPrefix}: asked the owners of {owned.Count} area(s) for fresh snapshots; {Time.realtimeSinceStartup - start:0.00} s; " +
                   string.Join("; ", outcomes) + ".");
            return outcomes;
        }

        private void OnOwnerState(AreaState state, IPlayer sender)
        {
            string key = state.Key;
            float now = Time.realtimeSinceStartup;
            m_Awaiting.TryGetValue(key, out Awaiting awaiting);
            bool awaited = awaiting != null && !awaiting.Done && awaiting.Actor == sender.ActorID;
            if (state.Kind == AreaState.StateKind.OwnerNone)
            {
                if (awaited && (state.RequestID == 0 || state.RequestID == awaiting.RequestID))
                {
                    Resolve(awaiting, "it has no copy");
                }

                Record($"{state.Name}: {NameOf(sender)} has no copy of it to send ({state.From}).");
                return;
            }

            bool owner = Claims != null && Claims.TryGetOwner(key, out int ownerActor, out _) && ownerActor == sender.ActorID;
            bool lastOwner = m_LastOwner.TryGetValue(key, out (int actor, float at) last) && last.actor == sender.ActorID && now - last.at <= LastOwnerSeconds;
            StreamingScene scene = FindScene(key);
            string refuse = null;
            if (!owner && !lastOwner && !awaited)
            {
                refuse = $"{NameOf(sender)} does not own it";
            }
            else if (HomeRules.HomeOf(sender.ActorID).Length > 0 && HomeLayer.IsHomesteadArea(key))
            {
                // A-18b: its copy of the host's home there is not kept up to date while it shows another player's home
                refuse = $"{NameOf(sender)} shows another player's home";
            }
            else if (scene == null)
            {
                refuse = "no such scene here";
            }
            else if (!BeforeLoadEnd(scene))
            {
                refuse = $"the host has it loaded ({AreaState.StateOf(scene)}) and decides it";
            }

            if (refuse != null)
            {
                OwnerSnapshotsRefused++;
                if (awaited)
                {
                    Resolve(awaiting, "refused: " + refuse);
                }

                Record($"{state.Name}: {NameOf(sender)}'s snapshot ({state.Kind}) not taken: {refuse}.");
                return;
            }

            AreaState.ApplyResult items = state.ApplyItemRecords();
            scene.m_Buffer = state.Buffer;
            HomeLayer.KeptAreaBuffer(scene); // an interior of the host's home while the host shows another (A-18c)
            HashSet<ulong> ids = new HashSet<ulong>(state.Items.Select(i => i.ID));
            Copy copy = RecordCopy(key, state.Name, state.Buffer, ids, $"{NameOf(sender)}'s {KindText(state.Kind)}");
            OwnerSnapshotsTaken++;
            if (state.Kind == AreaState.StateKind.OwnerFinal)
            {
                m_LastFinal[key] = (sender.ActorID, now);
            }
            if (awaited)
            {
                Resolve(awaiting, $"got v{copy.Version}");
            }

            if (state.Kind != AreaState.StateKind.OwnerPeriodic || Configs.Debug_TraceLogging || copy.Version > 1)
            {
                Record($"{state.Name}: took {NameOf(sender)}'s {KindText(state.Kind)} ({state.BufferLength:N0} bytes, hash {AreaState.HashOf(state.Buffer)}): " +
                       $"the host's copy is v{copy.Version}; {items}.");
            }
        }

        private static string KindText(AreaState.StateKind kind)
        {
            switch (kind)
            {
                case AreaState.StateKind.OwnerAnswer: return "snapshot (asked for)";
                case AreaState.StateKind.OwnerPeriodic: return "periodic snapshot";
                case AreaState.StateKind.OwnerFinal: return "final snapshot";
                default: return kind.ToString();
            }
        }

        // ------------------------------------------------------------------ a client owning areas

        /// <summary>
        /// A-18b, a client about to show another player's home: sends the host a last snapshot of every area of the homestead it
        /// owns, written now (it still shows the host's home); the host then takes them back (a client showing another home
        /// decides none of them, <see cref="HomeLayer.IsHomesteadArea"/>).
        /// </summary>
        public static async UniTask<string> GiveUpHomestead()
        {
            AreaStateService service = s_Local;
            if (service == null || !service.IsGame || !service.IsSyncedClient)
            {
                return "no area of the homestead decided here";
            }

            List<string> owned = service.NoteOwnership().Where(HomeLayer.IsHomesteadArea).ToList();
            int sent = 0;
            foreach (string key in owned)
            {
                StreamingScene scene = FindScene(key);
                if (scene?.StreamedScene == null || !IsLive(scene))
                {
                    continue;
                }

                string name = AreaClaimService.SceneName(scene, key);
                AreaState state = await service.CaptureLive(scene, key, name, AreaState.StateKind.OwnerFinal, 0, $"{service.LocalName} (now showing another home)");
                if (state == null)
                {
                    continue;
                }

                service.SendStateToHost(state);
                service.FinalsSent++;
                service.m_LastSentHash[key] = AreaState.HashOf(state.Buffer);
                service.Record($"{name}: this game will show another player's home: sent the host a last snapshot ({state.BufferLength:N0} bytes); the host decides it now.");
                sent++;
            }

            return owned.Count == 0 ? "no area of the homestead decided here" : $"{sent} of {owned.Count} area(s) of the homestead handed back to the host with a last snapshot";
        }

        /// <summary>This game owned the area at some moment of the last <see cref="LastOwnerSeconds"/> (by the host's table).</summary>
        private bool OwnedRecently(string key)
        {
            NoteOwnership();
            return m_LastOwnedAt.TryGetValue(key, out float at) && Time.realtimeSinceStartup - at <= LastOwnerSeconds;
        }

        /// <summary>The areas the host's latest table says this game owns, noted with the time.</summary>
        private List<string> NoteOwnership()
        {
            List<string> owned = new List<string>();
            AreaTable table = AreaClaimService.Local?.CurrentTable;
            if (table == null || m_RealtimeLayer == null)
            {
                return owned;
            }

            int local = m_RealtimeLayer.LocalPlayerActorID;
            float now = Time.realtimeSinceStartup;
            foreach (AreaTable.Entry entry in table.Entries)
            {
                if (entry.OwnerActor == local && !entry.HostHas)
                {
                    m_LastOwnedAt[entry.Key] = now;
                    owned.Add(entry.Key);
                }
            }

            return owned;
        }

        private void LateUpdate()
        {
            if (!IsGame || !IsSyncedClient || m_Capturing || Time.realtimeSinceStartup < m_NextPeriodic)
            {
                return;
            }

            m_NextPeriodic = Time.realtimeSinceStartup + 1f;
            try
            {
                List<string> owned = NoteOwnership();
                if (owned.Count == 0 || !CanCapture())
                {
                    return;
                }

                SendPeriodic(owned, m_RoomGeneration).Forget();
            }
            catch (Exception e)
            {
                LogError("Owner update failed: " + e);
            }
        }

        private readonly Dictionary<string, float> m_LastPeriodicAt = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>
        /// BUG-95 (E-2.5): a client about to quit sends a final snapshot of each area it owns that changed since its last one
        /// (the periodic ones go every 5 s). Answers how many it sent; stops at <paramref name="deadline"/> (real time).
        /// </summary>
        public async UniTask<int> SendFinalsBeforeLeaving(float deadline)
        {
            if (!IsGame || !IsSyncedClient)
            {
                return 0;
            }

            List<string> owned = NoteOwnership();
            if (owned.Count == 0)
            {
                return 0;
            }

            while ((m_Capturing || !CanCapture()) && Time.realtimeSinceStartup < deadline)
            {
                await UniTask.Yield(); // a periodic write under way, or the game saving
            }

            int sent = 0;
            int generation = m_RoomGeneration;
            m_Capturing = true;
            try
            {
                foreach (string key in owned)
                {
                    StreamingScene scene = FindScene(key);
                    if (Time.realtimeSinceStartup >= deadline || scene?.StreamedScene == null || !IsLive(scene) || !CanCapture())
                    {
                        continue;
                    }

                    string name = AreaClaimService.SceneName(scene, key);
                    AreaState state = await CaptureLive(scene, key, name, AreaState.StateKind.OwnerFinal, 0, $"{LocalName} (leaving the room)");
                    if (state == null || generation != m_RoomGeneration || !IsSyncedClient)
                    {
                        continue;
                    }

                    string hash = AreaState.HashOf(state.Buffer);
                    if (m_LastSentHash.TryGetValue(key, out string last) && last == hash)
                    {
                        continue; // the host has this one
                    }

                    m_LastSentHash[key] = hash;
                    SendStateToHost(state);
                    FinalsSent++;
                    sent++;
                    Record($"{name}: leaving the room as its owner: sent the final snapshot to the host ({state.BufferLength:N0} bytes, hash {hash}).");
                }
            }
            finally
            {
                m_Capturing = false;
            }

            return sent;
        }

        /// <summary>Writes each owned area that is due (every <see cref="PeriodicSeconds"/>) and sends those that changed.</summary>
        private async UniTaskVoid SendPeriodic(List<string> owned, int generation)
        {
            m_Capturing = true;
            try
            {
                foreach (string key in owned)
                {
                    float now = Time.realtimeSinceStartup;
                    if (m_LastPeriodicAt.TryGetValue(key, out float at) && now - at < PeriodicSeconds)
                    {
                        continue;
                    }

                    StreamingScene scene = FindScene(key);
                    if (scene?.StreamedScene == null || !IsLive(scene) || !CanCapture())
                    {
                        continue;
                    }

                    m_LastPeriodicAt[key] = now;
                    string name = AreaClaimService.SceneName(scene, key);
                    AreaState state = await CaptureLive(scene, key, name, AreaState.StateKind.OwnerPeriodic, 0, $"{LocalName} (periodic)");
                    if (generation != m_RoomGeneration || !IsSyncedClient)
                    {
                        return;
                    }

                    if (state == null)
                    {
                        continue;
                    }

                    string hash = AreaState.HashOf(state.Buffer);
                    if (m_LastSentHash.TryGetValue(key, out string sent) && sent == hash)
                    {
                        continue; // unchanged since the last one sent
                    }

                    // The first periodic write after the load is the state this game loaded from the host (plus any
                    // refresh of its own as owner): sent too, so the host has what the owner runs
                    m_LastSentHash[key] = hash;
                    SendStateToHost(state);
                    PeriodicSent++;
                    if (Configs.Debug_TraceLogging || sent != null)
                    {
                        Record($"{name}: owner: sent a periodic snapshot to the host ({state.BufferLength:N0} bytes, hash {hash}, {state.Items.Count} item record(s)).");
                    }
                }
            }
            finally
            {
                m_Capturing = false;
            }
        }

        private void OnSnapshotRequest(AreaSnapshotRequestNetworkEvent request)
        {
            IPlayer sender = request.Packet?.Sender;
            if (sender == null || sender.IsLocal || !sender.IsHost || string.IsNullOrEmpty(request.Key))
            {
                return;
            }

            string name = string.IsNullOrEmpty(request.Name) ? request.Key : request.Name;
            if (IsGame && request.Reason == TakeOverReason)
            {
                // G-13: from now on the host decides this area; this game's own actions there go through the host
                WorldActionService.FreezeForTakeOver(request.Key, name);
            }

            AnswerOwnerRequest(request.Key, name, request.RequestID, request.Reason, m_RoomGeneration).Forget();
        }

        /// <summary>Answers the host's request for a snapshot: from the live scene, else the buffer written at its unload, else "none".</summary>
        protected virtual async UniTaskVoid AnswerOwnerRequest(string key, string name, int requestID, string reason, int generation)
        {
            float start = Time.realtimeSinceStartup;
            AreaState state = null;
            while (state == null && Time.realtimeSinceStartup - start < OwnerAnswerSeconds)
            {
                if (generation != m_RoomGeneration || !InRoom)
                {
                    return;
                }

                StreamingScene scene = IsGame ? FindScene(key) : null;
                if (scene == null)
                {
                    break;
                }

                if (IsLive(scene) && scene.StreamedScene != null)
                {
                    if (!m_Capturing && CanCapture())
                    {
                        m_Capturing = true;
                        try
                        {
                            state = await CaptureLive(scene, key, name, AreaState.StateKind.OwnerAnswer, requestID, $"{LocalName} (live)");
                        }
                        finally
                        {
                            m_Capturing = false;
                        }
                    }
                }
                else if (LoaderState(scene) == StreamingSceneLoaderRuntime.State.Unloaded && scene.m_Buffer != null && OwnedRecently(key))
                {
                    HashSet<ulong> ids = new HashSet<ulong>();
                    try
                    {
                        ids = AreaState.DynamicItemIds(scene.m_Buffer);
                    }
                    catch (Exception)
                    {
                        // sent without item records; the host has most of them
                    }

                    state = MakeState(key, name, AreaState.StateKind.OwnerAnswer, scene.m_Buffer, ids, requestID, $"{LocalName} (written at its unload)");
                }
                else if (!IsLive(scene) && BeforeLoadEnd(scene))
                {
                    break; // not loaded here, or loading: nothing to give
                }

                if (state == null)
                {
                    await UniTask.Yield();
                }
            }

            if (generation != m_RoomGeneration || !InRoom)
            {
                return;
            }

            if (state == null)
            {
                state = new AreaState { Key = key, Name = name, Kind = AreaState.StateKind.OwnerNone, RequestID = requestID, From = LocalName, HasState = false };
            }

            SendStateToHost(state);
            OwnerAnswersSent++;
            if (state.HasState)
            {
                m_LastSentHash[key] = AreaState.HashOf(state.Buffer);
            }

            Record($"{name}: the host asked for a snapshot ({reason}); sent {state}.");
        }

        // ------------------------------------------------------------------ transfers

        private void SendStateToHost(AreaState state)
        {
            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host != null && !host.IsLocal)
            {
                SendState(state, host.ActorID);
            }
        }

        /// <summary>Sends one area state, compressed and cut into pieces, all at once (usually one or two pieces).</summary>
        private void SendState(AreaState state, int actorID)
        {
            SnapshotTransfer.Outgoing outgoing = new SnapshotTransfer.Outgoing(state.Serialize());
            int transferID = ++m_NextTransferID;
            for (int i = 0; i < outgoing.Pieces.Count; i++)
            {
                AreaStateChunkNetworkEvent chunk = new AreaStateChunkNetworkEvent(null, transferID, i, outgoing.Pieces.Count, outgoing.PackedLength, outgoing.RawLength,
                    outgoing.Compressed, outgoing.Hash, outgoing.Pieces[i]);
                m_RealtimeLayer.SendCustomPacket(PacketCodes.AreaStateChunk, chunk.Serialize(), actorID);
            }

            if (Configs.Debug_TraceLogging)
            {
                Log($"Sent {state} to actor {actorID}: {outgoing.RawLength:N0} bytes, {outgoing.PackedLength:N0} packed, {outgoing.Pieces.Count} piece(s).");
            }
        }

        private void OnStateChunk(AreaStateChunkNetworkEvent chunk)
        {
            IPlayer sender = chunk.Packet?.Sender;
            if (sender == null || sender.IsLocal || !InRoom)
            {
                return;
            }

            (int, int) id = (sender.ActorID, chunk.TransferID);
            if (!m_Incoming.TryGetValue(id, out SnapshotTransfer.Receiver receiver))
            {
                receiver = new SnapshotTransfer.Receiver();
                m_Incoming[id] = receiver;
            }

            string problem = receiver.Accept(chunk.AsSnapshotChunk());
            if (problem != null)
            {
                m_Incoming.Remove(id);
                LogError($"An area state from {NameOf(sender)} (transfer {chunk.TransferID}) is lost: {problem}.");
                return;
            }

            if (!receiver.Complete)
            {
                return;
            }

            m_Incoming.Remove(id);
            AreaState state;
            try
            {
                state = AreaState.Deserialize(receiver.Assemble());
            }
            catch (Exception e)
            {
                LogError($"Could not read an area state from {NameOf(sender)} (transfer {chunk.TransferID}): {e.Message}");
                return;
            }

            try
            {
                if (IsHost)
                {
                    if (state.IsFromOwner || state.Kind == AreaState.StateKind.OwnerNone)
                    {
                        OnOwnerState(state, sender);
                    }
                }
                else if (sender.IsHost && IsGame)
                {
                    OnClientState(state, sender, Time.realtimeSinceStartup);
                }
            }
            catch (Exception e)
            {
                LogError($"Could not apply {state} from {NameOf(sender)}: {e}");
            }
        }

        // ------------------------------------------------------------------ log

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
