using System.Collections.Generic;
using System.IO;
using System.Text;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// The background villagers and animals (backlog A-14, <see cref="BackgroundSync"/>). Every frame this game checks whether it
    /// runs its own or shows the host's; the host sends every instance of the tertiary pool it has in use, and those it put back,
    /// that are due (<see cref="BackgroundStateNetworkEvent"/>, unreliable and unsequenced, several to a packet), to everyone. A
    /// client hands them to its puppets.
    ///
    /// The join snapshot carries the host's pool fingerprint (its instances' keys), which the joiner compares with its own; the
    /// instances themselves come with the packets that follow (a joiner drops those that arrive before its world has loaded).
    /// </summary>
    public class BackgroundService : ANetworkService
    {
        private static BackgroundService s_Local;
        private double m_NextCollectAt;

        public override ServiceTypes ServiceType => ServiceTypes.BackgroundService;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static BackgroundService Local => s_Local;

        /// <summary>Whether this service runs this game's background. A test bot's does not: its world is the host's.</summary>
        protected virtual bool IsGame => true;

        public int PacketsSent { get; private set; }
        public int EntriesSent { get; private set; }
        public long BytesSent { get; private set; }
        public int PacketsReceived { get; private set; }
        public int EntriesReceived { get; private set; }
        public long BytesReceived { get; private set; }
        public int Unreadable { get; private set; }
        public string LastUnreadable { get; private set; }
        public double LastSentAt { get; private set; }
        public double LastReceivedAt { get; private set; }

        /// <summary>The host's pool as its join snapshot gave it (count and fingerprint), and whether this game's agrees.</summary>
        public static int HostPoolCount { get; private set; } = -1;
        public static uint HostPoolHash { get; private set; }
        public static bool? PoolMatches { get; private set; }

        /// <summary>This code's own time per frame (milliseconds, a moving average over about a second), puppets' playback included.</summary>
        public static double FrameMs { get; private set; }
        public static double FrameMsMax { get; private set; }

        private static readonly System.Diagnostics.Stopwatch s_Watch = new System.Diagnostics.Stopwatch();
        private static long s_PuppetTicks;
        private static float s_MaxResetAt;

        /// <summary>An animal puppet's playback took this long this frame (counted into <see cref="FrameMs"/>).</summary>
        public static void AddPuppetTicks(long ticks) => s_PuppetTicks += ticks;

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
            // Sent by this service itself, straight to the layer. The pre-send callback exists because the dispatcher drops a
            // packet nobody pre-sends; a broadcast through it is refused.
            OnPreSendPacket<BackgroundStateNetworkEvent>(_ => false);
            OnReceivedPacket<BackgroundStateNetworkEvent>(OnBackgroundState);
        }

        // A packet that arrives during a join is older than the joiner's world; the next ones place every instance
        protected override bool KeepUntilSynced(PacketCodes code) => code != PacketCodes.BackgroundState;

        private void LateUpdate()
        {
            if (!IsGame)
            {
                return;
            }

            s_Watch.Restart();
            try
            {
                UpdateBackground();
            }
            finally
            {
                s_Watch.Stop();
                double ms = (s_Watch.ElapsedTicks + s_PuppetTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                s_PuppetTicks = 0;
                FrameMs = FrameMs * 0.98 + ms * 0.02;
                if (Time.realtimeSinceStartup >= s_MaxResetAt)
                {
                    s_MaxResetAt = Time.realtimeSinceStartup + 10f;
                    FrameMsMax = 0;
                }

                FrameMsMax = System.Math.Max(FrameMsMax, ms);
            }
        }

        private void UpdateBackground()
        {
            BackgroundSync.Tick();
            if (!BackgroundSync.HostRuns || m_RealtimeLayer == null || !m_RealtimeLayer.HasJoinedRoom || !m_RealtimeLayer.LocalPlayerIsHost)
            {
                return;
            }

            // One round every CollectInterval: what is due goes in as few packets as fit, not one packet a frame
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < m_NextCollectAt)
            {
                return;
            }

            m_NextCollectAt = now + BackgroundSync.CollectInterval;
            List<KeyValuePair<BackgroundEntry, bool>> due = BackgroundSync.CollectDue(now);
            if (due.Count == 0)
            {
                return;
            }

            // As many instances to a packet as fit under the datagram size
            int start = 0;
            while (start < due.Count)
            {
                using MemoryStream body = new MemoryStream();
                int count = 0;
                using (MemoryStream entries = new MemoryStream())
                {
                    using (BinaryWriter writer = new BinaryWriter(entries, Encoding.UTF8, true))
                    {
                        while (start + count < due.Count && count < byte.MaxValue)
                        {
                            long before = entries.Length;
                            BackgroundStatePacket.WriteEntry(writer, due[start + count].Key, due[start + count].Value);
                            writer.Flush();
                            if (entries.Length + 10 > BackgroundStatePacket.MaxBytes && count > 0)
                            {
                                entries.SetLength(before);
                                break;
                            }

                            count++;
                        }
                    }

                    using (BinaryWriter header = new BinaryWriter(body, Encoding.UTF8, true))
                    {
                        BackgroundStatePacket.WriteHeader(header, now, count);
                    }

                    entries.Position = 0;
                    entries.CopyTo(body);
                }

                byte[] data = body.ToArray();
                m_RealtimeLayer.SendUnreliablePacket(PacketCodes.BackgroundState, data, null);
                PacketsSent++;
                EntriesSent += count;
                BytesSent += data.Length;
                start += count;
            }

            LastSentAt = now;
        }

        private void OnBackgroundState(BackgroundStateNetworkEvent state)
        {
            if (!IsGame)
            {
                return;
            }

            Packet packet = state.Packet;
            IPlayer sender = packet?.OriginalSender ?? packet?.Sender;
            if (sender == null || sender.IsLocal || !sender.IsHost)
            {
                return; // only the host runs the background
            }

            PacketsReceived++;
            BytesReceived += state.Data.Length;
            LastReceivedAt = Time.realtimeSinceStartupAsDouble;
            if (!BackgroundStatePacket.TryRead(state.Data, out double time, out List<BackgroundEntry> entries, out string error))
            {
                Unreadable++;
                if (LastUnreadable != error)
                {
                    LastUnreadable = error;
                    Debug.LogWarning($"[Background] An unreadable background packet from {sender.Name}: {error}");
                }

                return;
            }

            EntriesReceived += entries.Count;
            foreach (BackgroundEntry entry in entries)
            {
                BackgroundSync.Receive(sender.ActorID, time, entry);
            }
        }

        public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(Room, roomChangeType);
            if (roomChangeType == RoomChangeType.Left || roomChangeType == RoomChangeType.Joined)
            {
                PacketsSent = 0;
                EntriesSent = 0;
                BytesSent = 0;
                PacketsReceived = 0;
                EntriesReceived = 0;
                BytesReceived = 0;
                HostPoolCount = -1;
                HostPoolHash = 0;
                PoolMatches = null;
            }
        }

        /// <summary>The host's tertiary pool: how many instances and a fingerprint of their keys.</summary>
        public override void GetSyncPacketData(BinaryWriter writer)
        {
            BackgroundSync.Fingerprint(out int count, out uint hash);
            writer.Write((byte)1);
            writer.Write(count);
            writer.Write(hash);
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            byte version = reader.ReadByte();
            if (version != 1)
            {
                Debug.LogWarning($"[Background] The join snapshot's background part is version {version} (this game reads 1).");
                return true;
            }

            int count = reader.ReadInt32();
            uint hash = reader.ReadUInt32();
            if (!IsGame)
            {
                return true;
            }

            HostPoolCount = count;
            HostPoolHash = hash;
            BackgroundSync.Fingerprint(out int ownCount, out uint ownHash);
            PoolMatches = ownCount == count && ownHash == hash;
            if (PoolMatches == true)
            {
                BackgroundSync.Note($"The host's background pool matches this game's ({count} instances).");
            }
            else
            {
                Debug.LogWarning($"[Background] The host's background pool ({count} instances, {hash:x8}) differs from this game's " +
                                 $"({ownCount}, {ownHash:x8}): instances the host names that this game lacks are not shown.");
            }

            return true;
        }
    }
}
