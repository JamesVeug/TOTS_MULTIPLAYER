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
    /// The named villagers (backlog A-02, <see cref="NpcSync"/>). Every frame this game freezes or wakes its villagers' own AI
    /// (who drives each), and sends the villagers it drives that are due (<see cref="NpcStateNetworkEvent"/>, unreliable and
    /// unsequenced, several to a packet): the host to everyone, a talking client to the host, which passes it on. Every game
    /// hands the villagers of a packet to its puppets.
    ///
    /// The join snapshot carries who talks to which villager; the villagers themselves come with the joiner's world (the host's
    /// <c>NPCManager</c> block) and the packets that follow: a joiner drops those that arrive before its world has loaded.
    /// </summary>
    public class NpcService : ANetworkService
    {
        private static NpcService s_Local;

        public override ServiceTypes ServiceType => ServiceTypes.NpcService;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static NpcService Local => s_Local;

        /// <summary>Whether this service runs this game's villagers. A test bot's does not: its world is the host's.</summary>
        protected virtual bool IsGame => true;

        public int PacketsSent { get; private set; }
        public int EntriesSent { get; private set; }
        public long BytesSent { get; private set; }
        public int PacketsReceived { get; private set; }
        public int EntriesReceived { get; private set; }
        public long BytesReceived { get; private set; }
        public int Relayed { get; private set; }
        public int Unreadable { get; private set; }
        public string LastUnreadable { get; private set; }
        public double LastSentAt { get; private set; }
        public double LastReceivedAt { get; private set; }

        /// <summary>
        /// The NPC code's own time per frame (milliseconds, a moving average over about a second): this service's update (who drives
        /// what, sampling, sending) and every puppet's playback.
        /// </summary>
        public static double FrameMs { get; private set; }
        public static double FrameMsMax { get; private set; }

        private static readonly System.Diagnostics.Stopwatch s_Watch = new System.Diagnostics.Stopwatch();
        private static long s_PuppetTicks;
        private static float s_MaxResetAt;

        /// <summary>A puppet's playback took this long this frame (counted into <see cref="FrameMs"/>).</summary>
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
            OnPreSendPacket<NpcStateNetworkEvent>(_ => false);
            OnReceivedPacket<NpcStateNetworkEvent>(OnNpcState);
        }

        // A villager packet that arrives during a join is older than the joiner's world; the next ones place every villager
        protected override bool KeepUntilSynced(PacketCodes code) => code != PacketCodes.NpcState;

        private void LateUpdate()
        {
            if (!IsGame)
            {
                return;
            }

            s_Watch.Restart();
            try
            {
                UpdateVillagers();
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

        private void UpdateVillagers()
        {
            NpcSync.Tick();
            if (!NpcSync.Shared || !TryGetTargets(out int[] targets))
            {
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            List<NpcEntry> due = NpcSync.CollectDue(now);
            if (due.Count == 0)
            {
                return;
            }

            // As many villagers to a packet as fit under the datagram size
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
                            NpcStatePacket.WriteEntry(writer, due[start + count]);
                            writer.Flush();
                            if (entries.Length + 11 > NpcStatePacket.MaxBytes && count > 0)
                            {
                                entries.SetLength(before);
                                break;
                            }

                            count++;
                        }
                    }

                    using (BinaryWriter header = new BinaryWriter(body, Encoding.UTF8, true))
                    {
                        NpcStatePacket.WriteHeader(header, now, count);
                    }

                    entries.Position = 0;
                    entries.CopyTo(body);
                }

                byte[] data = body.ToArray();
                m_RealtimeLayer.SendUnreliablePacket(PacketCodes.NpcState, data, targets);
                PacketsSent++;
                EntriesSent += count;
                BytesSent += data.Length;
                start += count;
            }

            LastSentAt = now;
        }

        /// <summary>Who this game's villager packets go to: everyone else from the host, the host from a client.</summary>
        private bool TryGetTargets(out int[] targets)
        {
            targets = null;
            if (m_RealtimeLayer == null || !m_RealtimeLayer.HasJoinedRoom || m_RealtimeLayer.ActivePlayers == null || m_RealtimeLayer.ActivePlayers.Count < 2)
            {
                return false;
            }

            if (m_RealtimeLayer.LocalPlayerIsHost)
            {
                return true; // null: everyone else
            }

            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host == null || host.IsLocal)
            {
                return false;
            }

            targets = new[] { host.ActorID };
            return true;
        }

        private void OnNpcState(NpcStateNetworkEvent npcState)
        {
            if (!IsGame)
            {
                return;
            }

            Packet packet = npcState.Packet;
            IPlayer sender = packet?.Sender;
            IPlayer driver = packet?.OriginalSender ?? sender;
            if (driver == null || driver.IsLocal)
            {
                return;
            }

            PacketsReceived++;
            BytesReceived += npcState.Data.Length;
            LastReceivedAt = Time.realtimeSinceStartupAsDouble;

            // The host passes a talking client's villager on to the other clients (only what came straight from that client)
            if (m_RealtimeLayer.LocalPlayerIsHost && sender != null && sender.ActorID == driver.ActorID)
            {
                Relay(npcState, driver);
            }

            if (!NpcStatePacket.TryRead(npcState.Data, out double time, out List<NpcEntry> entries, out string error))
            {
                Unreadable++;
                if (LastUnreadable != error)
                {
                    LastUnreadable = error;
                    Debug.LogWarning($"[NPCs] An unreadable villager packet from {driver.Name}: {error}");
                }

                return;
            }

            EntriesReceived += entries.Count;
            foreach (NpcEntry entry in entries)
            {
                NpcSync.Receive(driver.ActorID, time, entry);
            }
        }

        private void Relay(NpcStateNetworkEvent npcState, IPlayer driver)
        {
            List<IPlayer> players = m_RealtimeLayer.ActivePlayers;
            if (players == null)
            {
                return;
            }

            List<int> targets = null;
            foreach (IPlayer player in players)
            {
                if (player == null || player.IsLocal || player.ActorID == driver.ActorID)
                {
                    continue;
                }

                (targets ??= new List<int>()).Add(player.ActorID);
            }

            if (targets == null)
            {
                return;
            }

            m_RealtimeLayer.SendUnreliablePacket(PacketCodes.NpcState, npcState.Data, targets.ToArray(), driver.ActorID);
            Relayed++;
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
                Relayed = 0;
            }
        }

        /// <summary>The host's talkers: who talks to which villager now.</summary>
        public override void GetSyncPacketData(BinaryWriter writer)
        {
            writer.Write((byte)1);
            List<KeyValuePair<string, NpcSync.Talker>> talkers = new List<KeyValuePair<string, NpcSync.Talker>>(NpcSync.Talkers);
            writer.Write(talkers.Count);
            foreach (KeyValuePair<string, NpcSync.Talker> pair in talkers)
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value.NpcName ?? "");
                writer.Write(pair.Value.Actor);
                writer.Write(pair.Value.Name ?? "");
            }
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            byte version = reader.ReadByte();
            if (version != 1)
            {
                Debug.LogWarning($"[NPCs] The join snapshot's villager part is version {version} (this game reads 1): no talkers taken.");
                return true;
            }

            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string npc = reader.ReadString();
                string npcName = reader.ReadString();
                int actor = reader.ReadInt32();
                string name = reader.ReadString();
                if (IsGame)
                {
                    NpcSync.SetTalker(npc, npcName, actor, name);
                }
            }

            return true;
        }
    }
}
