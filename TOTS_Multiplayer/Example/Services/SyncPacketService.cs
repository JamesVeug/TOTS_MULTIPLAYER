using System;
using System.Collections.Generic;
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
    /// table, which says per sender the first sequence ID the snapshot does not contain.</item>
    /// <item>The client applies each service's snapshot (the world one starts loading the world) and keeps parking.</item>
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

        public JoinPhase Phase { get; private set; } = JoinPhase.None;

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
            OnPreSendPacket<ServiceSyncNetworkEvent>(OnPreSendSyncNetworkEvent);
            OnReceivedPacket<ServiceSyncNetworkEvent>(OnServiceSyncPacket);
        }

        private bool OnPreSendSyncNetworkEvent(ServiceSyncNetworkEvent arg)
        {
            return true;
        }

        private bool OnPreSendRequestSyncPacket(RequestSyncNetworkEvent arg)
        {
            return true;
        }

        public override void GetSyncPacketData(System.IO.BinaryWriter writer)
        {
            // No state of its own
        }

        public override bool SyncUsingPacketDataFromHost(System.IO.BinaryReader reader)
        {
            return true;
        }

        public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(Room, roomChangeType);
            if (roomChangeType == RoomChangeType.Left)
            {
                m_RoomGeneration++;
                Phase = JoinPhase.None;
            }
            else if (roomChangeType == RoomChangeType.Joined)
            {
                m_RoomGeneration++;
                JoinedAt = Time.realtimeSinceStartup;
                RequestedAt = SnapshotAt = SyncedAt = -1f;
                Replayed = AlreadyApplied = 0;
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
            Log($"Asking the host ({host.Name}) for the snapshot, {RequestedAt - JoinedAt:0.000} s after joining the room. " +
                "Incoming packets stay parked until the world has loaded.");
            m_RealtimeLayer.SendCustomPacket(PacketCodes.RequestSyncServices, Array.Empty<byte>(), host.ActorID);
        }

        private void OnServiceSyncPacket(ServiceSyncNetworkEvent obj)
        {
            if (Phase != JoinPhase.WaitingForSnapshot)
            {
                LogWarning($"Ignoring a snapshot for {obj.ServiceType}: not waiting for one ({Phase}).");
                return;
            }

            ANetworkService service = m_NetworkDispatcher.Services.FirstOrDefault(s => s.ServiceType == obj.ServiceType);
            if (service == null)
            {
                LogError($"No service found for sync packet of type: {obj.ServiceType}");
                return;
            }

            if (!service.SyncUsingPacket(obj))
            {
                Fail($"the host's snapshot for {obj.ServiceType} could not be applied");
                return;
            }

            if (m_NetworkDispatcher.Services.Any(s => !s.HasSnapshot))
            {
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

        private void Fail(string why)
        {
            Phase = JoinPhase.Failed;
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

            SaveGameManagerService world = GetComponent<SaveGameManagerService>();
            if (world != null)
            {
                await world.SnapshotWorld(Capture);
            }
            else
            {
                Capture();
            }

            if (generation != m_RoomGeneration || !m_RealtimeLayer.LocalPlayerIsHost)
            {
                Log($"Not sending the snapshot to {player.Name}: this game is no longer hosting that room.");
                return;
            }

            if (m_RealtimeLayer.GetPlayerByActorID(player.ActorID) == null)
            {
                Log($"Not sending the snapshot to {player.Name}: they have left.");
                return;
            }

            if (packets == null)
            {
                LogError($"The snapshot for {player.Name} could not be taken; nothing sent.");
                return;
            }

            foreach (byte[] packet in packets)
            {
                m_RealtimeLayer.SendCustomPacket(PacketCodes.ServiceSync, packet, player.ActorID);
            }

            Log($"Sent the snapshot ({packets.Count} services, {packets.Sum(p => p.Length)} bytes) to {player.Name}, " +
                $"{Time.realtimeSinceStartup - requestedAt:0.000} s after the request.");
        }
    }
}
