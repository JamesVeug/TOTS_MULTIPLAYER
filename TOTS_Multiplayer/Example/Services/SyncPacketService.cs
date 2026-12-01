using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using RealtimeService.Events;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// The join handshake. The rule every service relies on:
    /// <list type="number">
    /// <item>A client parks every incoming packet from the moment it joins the room (so before it asks for the snapshot).</item>
    /// <item>It asks the host for the snapshot as soon as it is in the room and can take a world.</item>
    /// <item>The host takes the snapshot of every service in one instant: the moment the game writes the world save
    /// (<see cref="SaveGameManagerService.SnapshotWorld"/>). Each service's packet carries its data and its sequence
    /// table, which says per sender the first sequence ID the snapshot does not contain. Every service's part goes
    /// into one block, compressed and sent in pieces (<see cref="SnapshotTransfer"/>).</item>
    /// <item>Once every piece has arrived and checks out, the client applies each service's part (the world one last:
    /// it starts loading the world) and keeps parking. A piece that is lost or late fails the join before anything
    /// is applied.</item>
    /// <item>Once every service has its snapshot and the world has loaded, it replays every parked packet in arrival
    /// order; those the snapshot already contains are skipped by sequence ID (<see cref="ANetworkService.FinishSync"/>).</item>
    /// </list>
    /// </summary>
    public class SyncPacketService : ANetworkService
    {
        public enum JoinPhase
        {
            /// <summary>Not in a room.</summary>
            None,
            /// <summary>Hosting: synced from the start.</summary>
            Host,
            /// <summary>In the room, waiting to know the host and for this game to be able to take a world.</summary>
            Joined,
            /// <summary>Asked the host for the snapshot, waiting for every service's part of it.</summary>
            WaitingForSnapshot,
            /// <summary>Every service has its snapshot; waiting for the world to finish loading.</summary>
            LoadingWorld,
            /// <summary>The parked packets have been replayed; packets are handled as they arrive.</summary>
            Synced,
            /// <summary>The handshake failed and the client left the room.</summary>
            Failed,
        }

        public override ServiceTypes ServiceType => ServiceTypes.SyncPacketService;

        // How long a joiner waits to know the host and to be free to load a world before asking anyway
        private const float ReadyWaitSeconds = 30f;

        // How long a joiner waits for the host's world to load once the snapshot is in
        private const float WorldLoadWaitSeconds = 300f;

        // How long a joiner waits for the next piece of the snapshot once the first has come
        private const float LateChunkSeconds = 15f;

        // BUG-96 (E-1.16): how long a joiner waits for the first piece once it has asked (the menu's join waits as long)
        private const float FirstChunkSeconds = 120f;

        /// <summary>Joins given up because the host's world never started to arrive (BUG-96).</summary>
        public int WorldNeverCame { get; private set; }

        public JoinPhase Phase { get; private set; } = JoinPhase.None;

        /// <summary>Why the last join failed, until the next join.</summary>
        public string FailReason { get; private set; }

        /// <summary>The snapshot being received in the current join, or the last one; null before its first piece.</summary>
        public SnapshotTransfer.Receiver Transfer { get; private set; }

        /// <summary>Time.realtimeSinceStartup of the first and of the latest piece of the snapshot, or -1.</summary>
        public float FirstChunkAt { get; private set; } = -1f;
        public float LastChunkAt { get; private set; } = -1f;

        // The host's number for the next snapshot it sends
        private int m_NextTransferID;

        // Time.realtimeSinceStartup of each step of the current join, or -1
        public float JoinedAt { get; private set; } = -1f;
        public float RequestedAt { get; private set; } = -1f;
        public float SnapshotAt { get; private set; } = -1f;
        public float SyncedAt { get; private set; } = -1f;

        /// <summary>Parked packets applied after the world loaded, at the end of the last join.</summary>
        public int Replayed { get; private set; }

        /// <summary>Parked packets skipped at the end of the last join because the snapshot already had them.</summary>
        public int AlreadyApplied { get; private set; }

        // Bumped on every join and leave, so a step of an earlier join that finishes late does nothing
        private int m_RoomGeneration;

        protected override void StartListeningForPackets()
        {
            OnPreSendPacket<RequestSyncNetworkEvent>(OnPreSendRequestSyncPacket);
            OnReceivedPacket<RequestSyncNetworkEvent>(OnRequestSyncPacket);
            OnPreSendPacket<SnapshotChunkNetworkEvent>(OnPreSendSnapshotChunk);
            OnReceivedPacket<SnapshotChunkNetworkEvent>(OnSnapshotChunk);
            OnPreSendPacket<JoinRefusedNetworkEvent>(_ => true);
            OnReceivedPacket<JoinRefusedNetworkEvent>(OnJoinRefused);

            // Only a host running a version before G-03 sends these
            OnPreSendPacket<ServiceSyncNetworkEvent>(OnPreSendSyncNetworkEvent);
            OnReceivedPacket<ServiceSyncNetworkEvent>(OnServiceSyncPacket);
        }

        private bool OnPreSendSyncNetworkEvent(ServiceSyncNetworkEvent arg)
        {
            return true;
        }

        private bool OnPreSendSnapshotChunk(SnapshotChunkNetworkEvent arg)
        {
            return true;
        }

        private bool OnPreSendRequestSyncPacket(RequestSyncNetworkEvent arg)
        {
            return true;
        }

        // ---- BACKLOG 4.9: the build check ----

        /// <summary>The host's build identity from its snapshot (a joiner), or null.</summary>
        public Multiplayer.BuildIdentity HostBuild { get; private set; }

        /// <summary>The other plugins the host and this game do not share (since 2026-11-22 a difference refuses the join).</summary>
        public List<string> PluginDifferences { get; private set; } = new List<string>();

        /// <summary>Joins this host refused, and the last refusal (either side).</summary>
        public int JoinsRefused { get; private set; }
        public string LastRefusal { get; private set; } = "";

        /// <summary>A joiner: why the host refused the current (or last) join, or <see cref="JoinRefusal.Other"/> (5.9 part 2: the menu asks for the password).</summary>
        public JoinRefusal RefusalKind { get; private set; }

        public override void GetSyncPacketData(System.IO.BinaryWriter writer)
        {
            // The host's build identity: the joiner checks it before applying anything (an older host writes nothing here)
            Multiplayer.BuildIdentity.Local.Write(writer);

            // 6.9: whether this host is a server (a host nobody plays): its clients make no hobbit for it
            writer.Write(Multiplayer.HeadlessServer.IsServer);
        }

        public override bool SyncUsingPacketDataFromHost(System.IO.BinaryReader reader)
        {
            // Checked before anything was applied (ApplySnapshot); kept for the status
            Multiplayer.BuildIdentity.TryRead(reader, out Multiplayer.BuildIdentity host);
            HostBuild = host;
            Multiplayer.ServerHost.FromSnapshot(reader.BaseStream.Position < reader.BaseStream.Length && reader.ReadBoolean()); // 6.9
            return true;
        }

        /// <summary>The host's build identity in its snapshot part for this service, or null (an older host).</summary>
        private static Multiplayer.BuildIdentity ReadHostBuild(byte[] part)
        {
            try
            {
                using (BinaryReader reader = new BinaryReader(new MemoryStream(part)))
                {
                    if ((ServiceTypes)reader.ReadByte() != ServiceTypes.SyncPacketService)
                    {
                        return null;
                    }

                    int count = reader.ReadInt32();
                    for (int i = 0; i < count; i++)
                    {
                        reader.ReadInt32();
                        reader.ReadInt32();
                    }

                    return Multiplayer.BuildIdentity.TryRead(reader, out Multiplayer.BuildIdentity host) ? host : null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void OnJoinRefused(JoinRefusedNetworkEvent refused)
        {
            if (Phase != JoinPhase.WaitingForSnapshot && Phase != JoinPhase.Joined)
            {
                LogWarning($"The host refused a join this game is not making ({Phase}): {refused.Reason}");
                return;
            }

            LastRefusal = refused.Reason;
            RefusalKind = refused.Kind;
            Fail("the host refused the join: " + refused.Reason);
        }

        public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(Room, roomChangeType);
            if (roomChangeType == RoomChangeType.Left)
            {
                m_RoomGeneration++;

                // A failed join leaves the room: Failed (and why) stays readable until the next join
                if (Phase != JoinPhase.Failed)
                {
                    Phase = JoinPhase.None;
                }
            }
            else if (roomChangeType == RoomChangeType.Joined)
            {
                m_RoomGeneration++;
                JoinedAt = Time.realtimeSinceStartup;
                RequestedAt = SnapshotAt = SyncedAt = FirstChunkAt = LastChunkAt = -1f;
                Replayed = AlreadyApplied = 0;
                FailReason = null;
                RefusalKind = JoinRefusal.Other;
                Transfer = null;
                if (m_RealtimeLayer.LocalPlayerIsHost)
                {
                    Phase = JoinPhase.Host;
                }
                else
                {
                    Phase = JoinPhase.Joined;
                    RequestSnapshotWhenReady(m_RoomGeneration).Forget();
                }
            }
        }

        // ---- client ----

        private async UniTaskVoid RequestSnapshotWhenReady(int generation)
        {
            // Normally both hold on the frame of the join: the room names its host when it is joined, and a joiner is
            // in the main menu. Every service parks incoming packets in the meantime.
            SaveGameManagerService world = GetComponent<SaveGameManagerService>();
            float deadline = Time.realtimeSinceStartup + ReadyWaitSeconds;
            while (m_RealtimeLayer.GetHostPlayer() == null || (world != null && !world.IsReadyToLoadWorld))
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    break;
                }

                await UniTask.Yield();
                if (generation != m_RoomGeneration)
                {
                    return;
                }
            }

            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host == null)
            {
                Fail($"the room named no host within {ReadyWaitSeconds} s");
                return;
            }

            Phase = JoinPhase.WaitingForSnapshot;
            RequestedAt = Time.realtimeSinceStartup;
            Log($"Asking the host ({host.Name}) for the snapshot, {RequestedAt - JoinedAt:0.000} s after joining the room" +
                (Multiplayer.RoomPassword.IsSet ? ", with this game's room password. " : ". ") +
                "Incoming packets stay parked until the world has loaded.");
            m_RealtimeLayer.SendCustomPacket(PacketCodes.RequestSyncServices, JoinRequest(), host.ActorID);
            WatchForFirstChunk(m_RoomGeneration).Forget();
        }

        /// <summary>
        /// BUG-96 (E-1.16): fails the join if the host's snapshot has not started to arrive within <see cref="FirstChunkSeconds"/>.
        /// Only the menu's join had a limit; a rejoin after a drop (and a resync's) stayed in the room, every packet parked,
        /// for good, the banner gone after 150 s. A player in a world is then told, with the choices to save their copy.
        /// </summary>
        private async UniTaskVoid WatchForFirstChunk(int generation)
        {
            float deadline = Time.realtimeSinceStartup + FirstChunkSeconds;
            while (generation == m_RoomGeneration && Phase == JoinPhase.WaitingForSnapshot && Transfer == null)
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    WorldNeverCame++;
                    string why = $"the host's world did not start to arrive within {FirstChunkSeconds:0} s of asking for it";
                    Fail(why);
                    if (RealtimeManager.Instance != null && RealtimeManager.Instance.GetComponent<SyncPacketService>() == this)
                    {
                        Multiplayer.SessionNotice.OnWorldNeverCame(why);
                    }

                    return;
                }

                await UniTask.Yield();
            }
        }

        /// <summary>
        /// The snapshot request's data: this game's build identity (4.9), which the host checks against its own, then the
        /// proof of this game's room password for the room it is in (5.9 part 2: never the password itself).
        /// </summary>
        private byte[] JoinRequest()
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                {
                    Multiplayer.BuildIdentity.Local.Write(writer);
                    Multiplayer.RoomPassword.WriteProof(writer, m_RealtimeLayer.CurrentRoom?.Name);
                }

                return stream.ToArray();
            }
        }

        private void OnServiceSyncPacket(ServiceSyncNetworkEvent obj)
        {
            if (Phase != JoinPhase.WaitingForSnapshot)
            {
                LogWarning($"Ignoring a single-packet snapshot for {obj.ServiceType}: not waiting for one ({Phase}).");
                return;
            }

            Fail("the host sent its snapshot as single ServiceSync packets, as versions of the Multiplayer mod before G-03 did. " +
                 "Everyone in a room needs the same version");
        }

        /// <summary>A piece of the host's snapshot. Nothing is applied until the last piece is in and the whole checks out.</summary>
        private void OnSnapshotChunk(SnapshotChunkNetworkEvent chunk)
        {
            if (Phase != JoinPhase.WaitingForSnapshot)
            {
                LogWarning($"Ignoring piece {chunk.Index + 1} of {chunk.Count} of snapshot transfer {chunk.TransferID}: not waiting for a snapshot ({Phase}).");
                return;
            }

            float now = Time.realtimeSinceStartup;
            Transfer ??= new SnapshotTransfer.Receiver();
            bool first = !Transfer.Started;
            string problem = Transfer.Accept(chunk);
            if (problem != null)
            {
                Fail($"the host's snapshot did not arrive whole: {problem}");
                return;
            }

            LastChunkAt = now;
            if (first)
            {
                FirstChunkAt = now;
                Log($"The host's snapshot is coming as transfer {Transfer.TransferID}: {Transfer.Count} piece(s), {Transfer.PackedLength:N0} bytes" +
                    (Transfer.Compressed ? $" deflated from {Transfer.RawLength:N0}" : " (not compressed)") +
                    $", SHA-256 {SnapshotTransfer.ShortHash(Transfer.Hash)}…; first piece {now - RequestedAt:0.000} s after asking.");
                WatchForLateChunks(m_RoomGeneration).Forget();
            }

            Log($"Snapshot piece {chunk.Index + 1}/{Transfer.Count}: {Transfer.ReceivedBytes:N0} of {Transfer.PackedLength:N0} bytes " +
                $"({Percent(Transfer.ReceivedBytes, Transfer.PackedLength)}%).");
            if (!Transfer.Complete)
            {
                return;
            }

            List<byte[]> parts;
            try
            {
                byte[] raw = Transfer.Assemble();
                parts = SnapshotTransfer.Unpack(raw);
            }
            catch (Exception e)
            {
                Fail($"the host's snapshot is damaged: {e.Message}");
                return;
            }

            Log($"Received the whole snapshot in {now - FirstChunkAt:0.000} s: {Transfer.Count} piece(s), {Transfer.PackedLength:N0} bytes, " +
                $"{Transfer.RawLength:N0} bytes unpacked, SHA-256 {SnapshotTransfer.ShortHash(Transfer.Hash)}… matches; {parts.Count} service(s).");
            ApplySnapshot(chunk.Packet, parts);
        }

        /// <summary>Fails the join if the next piece of the snapshot takes longer than <see cref="LateChunkSeconds"/>.</summary>
        private async UniTaskVoid WatchForLateChunks(int generation)
        {
            while (generation == m_RoomGeneration && Phase == JoinPhase.WaitingForSnapshot && Transfer != null && !Transfer.Complete)
            {
                if (Time.realtimeSinceStartup - LastChunkAt > LateChunkSeconds)
                {
                    Fail($"piece {Transfer.Received + 1} of {Transfer.Count} of the host's snapshot did not come within {LateChunkSeconds} s " +
                         $"({Transfer.ReceivedBytes:N0} of {Transfer.PackedLength:N0} bytes in)");
                    return;
                }

                await UniTask.Yield();
            }
        }

        /// <summary>
        /// Applies every service's part of a whole, checked snapshot. A part without a service, or a service without a
        /// part, fails the join before anything is applied. The world goes last, so that nothing has started loading
        /// if another part cannot be applied.
        /// </summary>
        private void ApplySnapshot(Packet packet, List<byte[]> parts)
        {
            // 4.9: the host's build first, before any part is read as this version's layout
            Multiplayer.BuildIdentity hostBuild = parts.Select(ReadHostBuild).FirstOrDefault(b => b != null);
            string mismatch = Multiplayer.BuildIdentity.Mismatch(hostBuild, Multiplayer.BuildIdentity.Local);
            if (mismatch != null)
            {
                LastRefusal = mismatch;
                RefusalKind = JoinRefusal.Build;
                Fail("this game cannot join this host: " + mismatch);
                return;
            }

            PluginDifferences = Multiplayer.BuildIdentity.Local.PluginDifferences(hostBuild);
            if (PluginDifferences.Count > 0)
            {
                LogWarning($"The host's other plugins differ from this game's (- only here, + only the host's): {string.Join(", ", PluginDifferences)}. Joining anyway.");
            }

            List<(ANetworkService service, ServiceSyncNetworkEvent part)> applies = new List<(ANetworkService, ServiceSyncNetworkEvent)>();
            foreach (byte[] bytes in parts)
            {
                ServiceSyncNetworkEvent part;
                using (BinaryReader reader = new BinaryReader(new MemoryStream(bytes)))
                {
                    part = new ServiceSyncNetworkEvent(packet, reader);
                }

                ANetworkService service = m_NetworkDispatcher.Services.FirstOrDefault(s => s.ServiceType == part.ServiceType);
                if (service == null)
                {
                    Fail($"the host's snapshot has a part for {part.ServiceType}, which this game does not have");
                    return;
                }

                if (applies.Any(a => a.service == service))
                {
                    Fail($"the host's snapshot has two parts for {part.ServiceType}");
                    return;
                }

                applies.Add((service, part));
            }

            ANetworkService missing = m_NetworkDispatcher.Services.FirstOrDefault(s => applies.All(a => a.service != s));
            if (missing != null)
            {
                Fail($"the host's snapshot has no part for {missing.ServiceType}");
                return;
            }

            // Stable: the others keep the host's order
            applies = applies.OrderBy(a => a.service is SaveGameManagerService ? 1 : 0).ToList();
            foreach ((ANetworkService service, ServiceSyncNetworkEvent part) in applies)
            {
                if (!service.SyncUsingPacket(part))
                {
                    Fail($"the host's snapshot for {part.ServiceType} could not be applied");
                    return;
                }
            }

            if (m_NetworkDispatcher.Services.Any(s => !s.HasSnapshot))
            {
                Fail("a service still has no snapshot after applying the host's");
                return;
            }

            SnapshotAt = Time.realtimeSinceStartup;
            Phase = JoinPhase.LoadingWorld;
            int parked = m_NetworkDispatcher.Services.Sum(s => s.ParkedCount);
            Log($"Every service has the host's snapshot, {SnapshotAt - RequestedAt:0.000} s after asking; {parked} packet(s) parked. Waiting for the world to load.");
            FinishWhenWorldLoaded(m_RoomGeneration).Forget();
        }

        private async UniTaskVoid FinishWhenWorldLoaded(int generation)
        {
            SaveGameManagerService world = GetComponent<SaveGameManagerService>();
            bool loaded = world == null || await world.WaitForWorldLoaded(WorldLoadWaitSeconds);
            if (generation != m_RoomGeneration)
            {
                return;
            }

            if (!loaded)
            {
                Fail($"the host's world did not finish loading within {WorldLoadWaitSeconds} s");
                return;
            }

            (int replayed, int alreadyApplied) = FinishSync(m_NetworkDispatcher.Services);
            Replayed = replayed;
            AlreadyApplied = alreadyApplied;
            SyncedAt = Time.realtimeSinceStartup;
            Phase = JoinPhase.Synced;
            Log($"Synced with the host, {SyncedAt - JoinedAt:0.000} s after joining. Replayed {replayed} parked packet(s) in arrival order; " +
                $"skipped {alreadyApplied} the snapshot already had.");
        }

        private static int Percent(long part, long whole) => whole <= 0 ? 100 : (int)(part * 100 / whole);

        private void Fail(string why)
        {
            Phase = JoinPhase.Failed;
            FailReason = why;
            LogError($"The join failed: {why}. Leaving the room.");
            if (m_RealtimeLayer.HasJoinedRoom)
            {
                m_ConnectionController.LeaveRoom().Forget();
            }
        }

        // ---- host ----

        private void OnRequestSyncPacket(RequestSyncNetworkEvent obj)
        {
            if (obj.Packet.Receiver.IsHost)
            {
                Log($"I am the host and received a sync request from {obj.Packet.OriginalSender.Name}");

                // The joiner's build identity (an older mod sends none) and the proof of its room password (none: no password)
                Multiplayer.BuildIdentity joiner = null;
                byte[] proof = Array.Empty<byte>();
                if (obj.Data != null && obj.Data.Length > 0)
                {
                    using (BinaryReader reader = new BinaryReader(new MemoryStream(obj.Data)))
                    {
                        if (Multiplayer.BuildIdentity.TryRead(reader, out joiner))
                        {
                            proof = Multiplayer.RoomPassword.ReadProof(reader);
                        }
                    }
                }

                // 5.5: a player the host removed with block is refused until the room ends, before anything else
                if (HostPacketService.IsBlocked(obj.Packet.OriginalSender.UserID))
                {
                    const string blocked = "the host has removed you from this room";
                    JoinsRefused++;
                    LastRefusal = $"{obj.Packet.OriginalSender.Name}: {blocked}";
                    LogWarning($"Refusing {obj.Packet.OriginalSender.Name}'s join: they were removed from this room with block.");
                    m_RealtimeLayer.SendCustomPacket(PacketCodes.JoinRefused, new JoinRefusedNetworkEvent(obj.Packet, blocked, JoinRefusal.Blocked).Serialize(), obj.Packet.OriginalSender.ActorID);
                    return;
                }

                // BUG-97: a world whose players' block was kept unread is not hosted (its host leaves the room); a join that comes first is refused
                if (Multiplayer.NetworkPlayerSaveDataManager.HostingBlocked is string kept)
                {
                    const string unreadable = "the host's world has players this version of the mod cannot read, so it cannot be joined";
                    JoinsRefused++;
                    LastRefusal = $"{obj.Packet.OriginalSender.Name}: {unreadable}";
                    LogWarning($"Refusing {obj.Packet.OriginalSender.Name}'s join: {kept}.");
                    m_RealtimeLayer.SendCustomPacket(PacketCodes.JoinRefused, new JoinRefusedNetworkEvent(obj.Packet, unreadable, JoinRefusal.Other).Serialize(), obj.Packet.OriginalSender.ActorID);
                    return;
                }

                // 5.9 part 2: the room's password first, so a player without it learns nothing about this game
                Multiplayer.RoomPassword.Outcome password = Multiplayer.RoomPassword.Check(m_RealtimeLayer.CurrentRoom?.Name, proof);
                if (password is Multiplayer.RoomPassword.Outcome.Missing or Multiplayer.RoomPassword.Outcome.Wrong)
                {
                    string reason = Multiplayer.RoomPassword.Reason(password);
                    JoinsRefused++;
                    LastRefusal = $"{obj.Packet.OriginalSender.Name}: {reason}";
                    LogWarning($"Refusing {obj.Packet.OriginalSender.Name}'s join: {reason}.");
                    JoinRefusal kind = password == Multiplayer.RoomPassword.Outcome.Missing ? JoinRefusal.PasswordMissing : JoinRefusal.PasswordWrong;
                    m_RealtimeLayer.SendCustomPacket(PacketCodes.JoinRefused, new JoinRefusedNetworkEvent(obj.Packet, reason, kind).Serialize(), obj.Packet.OriginalSender.ActorID);
                    return;
                }

                // 4.9: a joiner whose mod, game or other mods differ is refused
                string mismatch = Multiplayer.BuildIdentity.Mismatch(Multiplayer.BuildIdentity.Local, joiner);
                if (mismatch != null && !Multiplayer.BuildIdentity.HostCheckEnabled)
                {
                    LogWarning($"Not refusing {obj.Packet.OriginalSender.Name}'s join (test aid: the host's check is off): {mismatch}.");
                }
                else if (mismatch != null)
                {
                    JoinsRefused++;
                    LastRefusal = $"{obj.Packet.OriginalSender.Name}: {mismatch}";
                    LogError($"Refusing {obj.Packet.OriginalSender.Name}'s join: {mismatch}. This game: {Multiplayer.BuildIdentity.Local}.");
                    m_RealtimeLayer.SendCustomPacket(PacketCodes.JoinRefused, new JoinRefusedNetworkEvent(obj.Packet, mismatch, JoinRefusal.Build).Serialize(), obj.Packet.OriginalSender.ActorID);
                    return;
                }

                List<string> differences = Multiplayer.BuildIdentity.Local.PluginDifferences(joiner);
                if (differences.Count > 0)
                {
                    LogWarning($"{obj.Packet.OriginalSender.Name}'s other plugins differ from the host's (- only the host's, + only theirs): {string.Join(", ", differences)}. Letting them join.");
                }

                if (password == Multiplayer.RoomPassword.Outcome.Matches)
                {
                    Log($"{obj.Packet.OriginalSender.Name} gave the room's password.");
                }

                SendSnapshotTo(obj.Packet.OriginalSender, m_RoomGeneration).Forget();
            }
            else
            {
                Log($"I am a client and received a sync request from {obj.Packet.OriginalSender.Name}. Only the host answers.");
            }
        }

        private async UniTaskVoid SendSnapshotTo(IPlayer player, int generation)
        {
            float requestedAt = Time.realtimeSinceStartup;
            List<byte[]> packets = null;
            void Capture()
            {
                // Every service, in the one call: nothing can be handled between two of them.
                // All or nothing: a client waits for every service's part, so a partial snapshot is never sent.
                List<byte[]> captured = new List<byte[]>();
                foreach (ANetworkService service in m_NetworkDispatcher.Services)
                {
                    byte[] packet = service.CreateSyncPacket();
                    Log($"Snapshot of {service.ServiceType}: {packet.Length} bytes, {service.DescribeSequenceTable()}.");
                    captured.Add(packet);
                }

                packets = captured;
            }

            // G-12: areas a client owns (the host has not loaded them) go into the snapshot as their owners have them now
            AreaStateService areas = GetComponent<AreaStateService>();
            if (areas != null)
            {
                await areas.RefreshOwnedAreasForJoin(player.Name);
                if (!StillSendingTo(player, generation))
                {
                    return;
                }
            }

            SaveGameManagerService world = GetComponent<SaveGameManagerService>();
            if (world != null)
            {
                await world.SnapshotWorld(Capture);
            }
            else
            {
                Capture();
            }

            if (!StillSendingTo(player, generation))
            {
                return;
            }

            if (packets == null)
            {
                LogError($"The snapshot for {player.Name} could not be taken; nothing sent.");
                return;
            }

            SnapshotTransfer.Outgoing outgoing;
            try
            {
                outgoing = new SnapshotTransfer.Outgoing(SnapshotTransfer.Pack(packets));
            }
            catch (Exception e)
            {
                LogError($"The snapshot for {player.Name} could not be compressed; nothing sent. {e}");
                return;
            }

            int transferID = ++m_NextTransferID;
            int count = outgoing.Pieces.Count;
            SnapshotTransfer.FaultMode fault = SnapshotTransfer.Fault.TakeFor(count, out int faultPiece, out float faultDelay);
            Log($"Sending the snapshot to {player.Name} as transfer {transferID}: {packets.Count} services, {outgoing.RawLength:N0} bytes" +
                (outgoing.Compressed
                    ? $", deflated to {outgoing.PackedLength:N0} bytes ({Percent(outgoing.PackedLength, outgoing.RawLength)}%)"
                    : " (not compressed: deflating did not make it smaller)") +
                $" in {outgoing.PrepareMilliseconds} ms; {count} piece(s) of up to {SnapshotTransfer.ChunkSize / 1024} KB, one a frame; " +
                $"SHA-256 {SnapshotTransfer.ShortHash(outgoing.Hash)}….");
            if (fault != SnapshotTransfer.FaultMode.None)
            {
                LogWarning($"TEST: {(fault == SnapshotTransfer.FaultMode.Drop ? "dropping" : $"holding back for {faultDelay} s")} piece {faultPiece + 1} of {count} of this snapshot (multiplayer_test_snapshot_fault).");
            }

            Packet header = m_NetworkDispatcher.CreatePacket();
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    await UniTask.Yield();
                    if (!StillSendingTo(player, generation))
                    {
                        return;
                    }
                }

                if (fault == SnapshotTransfer.FaultMode.Drop && i == faultPiece)
                {
                    LogWarning($"TEST: not sending piece {i + 1} of {count} of transfer {transferID}.");
                    continue;
                }

                if (fault == SnapshotTransfer.FaultMode.Delay && i == faultPiece)
                {
                    LogWarning($"TEST: holding piece {i + 1} of {count} of transfer {transferID} back for {faultDelay} s.");
                    float until = Time.realtimeSinceStartup + faultDelay;
                    while (Time.realtimeSinceStartup < until)
                    {
                        await UniTask.Yield();
                    }

                    if (!StillSendingTo(player, generation))
                    {
                        return;
                    }
                }

                m_RealtimeLayer.SendCustomPacket(PacketCodes.SnapshotChunk, outgoing.Chunk(header, transferID, i).Serialize(), player.ActorID);
            }

            Log($"Sent the snapshot to {player.Name} (transfer {transferID}, {count} piece(s), {outgoing.PackedLength:N0} bytes" +
                (fault == SnapshotTransfer.FaultMode.Drop ? $"; TEST: piece {faultPiece + 1} left out" : "") +
                $"), {Time.realtimeSinceStartup - requestedAt:0.000} s after the request.");
        }

        /// <summary>This game still hosts the room the request came in, and the player who asked is still in it.</summary>
        private bool StillSendingTo(IPlayer player, int generation)
        {
            if (generation != m_RoomGeneration || !m_RealtimeLayer.LocalPlayerIsHost)
            {
                Log($"Not sending (the rest of) the snapshot to {player.Name}: this game is no longer hosting that room.");
                return false;
            }

            if (m_RealtimeLayer.GetPlayerByActorID(player.ActorID) == null)
            {
                Log($"Not sending (the rest of) the snapshot to {player.Name}: they have left.");
                return false;
            }

            return true;
        }
    }
}
