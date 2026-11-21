using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using RealtimeService.Scenes;
using Steamworks;
using Steamworks.Data;
using SteamResult = Steamworks.Result;

namespace RealtimeService.Scripts.SteamLayer
{
    // Game packets, and how frames travel as Steam messages.
    //
    // A game packet has the same layout as on the Photon layer:
    //   [packet code: 1 byte][sequence ID: int32][original sender actor ID: int32][payload]
    //
    // A frame is one message type byte (SteamMessageType) and its body. A game packet travels in a
    // Route frame from a client to the host and in a Deliver frame from the host to a client.
    //
    // A Steam message is one marker byte and a frame, or a piece of one: frames over MaxChunkSize are
    // cut up, because Steam refuses messages over 512 KB and a whole save can be larger.
    public partial class SteamService
    {
        // 1 byte packet code + 4 byte sequence ID + 4 byte original sender actor ID
        private const int PacketHeaderSize = 9;

        // Packets the local player sent to themselves, handed over on the next Update like any other
        private readonly Queue<byte[]> m_LocalInbox = new Queue<byte[]>();

        public void SendCustomPacket(PacketCodes code, byte[] data, int actorID, int sequenceID = 0, int originallyFromActorID = 0)
        {
            if (actorID <= 0)
            {
                LogError("Actor ID must be greater than 0.");
                return;
            }

            SendCustomPacket(code, data, new[] { actorID }, sequenceID, originallyFromActorID);
        }

        public void SendCustomPacket(PacketCodes code, byte[] data, int[] actorIDs, int sequenceID = 0, int originallyFromActorID = 0)
        {
            if (m_CurrentRoom == null || m_LocalPlayer == null)
            {
                LogError("Cannot send packet, not in a room.");
                return;
            }

            if (actorIDs == null || actorIDs.Length == 0)
            {
                LogError("Actor IDs array cannot be null or empty.");
                return;
            }

            if (actorIDs.Length > byte.MaxValue)
            {
                LogError("Cannot send a packet to more than " + byte.MaxValue + " players at once.");
                return;
            }

            byte[] packet = Pack(code, sequenceID, originallyFromActorID, data);
            if (FrequentPackets.ShouldLog(code))
            {
                Log("Sending packet with code: " + code + " to actor ID(s): " + string.Join(", ", actorIDs));
            }

            if (m_Role != Role.Host)
            {
                SendFrame(m_HostPeer, BuildFrame(SteamMessageType.Route, writer =>
                {
                    writer.Write((byte)SteamRouteMode.Targets);
                    writer.Write((byte)actorIDs.Length);
                    for (int i = 0; i < actorIDs.Length; i++)
                    {
                        writer.Write(actorIDs[i]);
                    }
                    writer.Write(packet);
                }));
                return;
            }

            byte[][] wire = null;
            for (int i = 0; i < actorIDs.Length; i++)
            {
                if (actorIDs[i] == m_LocalPlayer.ActorID)
                {
                    m_LocalInbox.Enqueue(packet);
                    continue;
                }

                Peer target = FindPeerByActorID(actorIDs[i]);
                if (target == null)
                {
                    LogError("Player with Actor ID " + actorIDs[i] + " not found in the room.");
                    continue;
                }

                if (wire == null)
                {
                    wire = ToWire(BuildDeliver(m_LocalPlayer.ActorID, packet));
                }
                Enqueue(target, wire);
                Flush(target);
            }
        }

        public void BroadcastPacket(PacketCodes code, byte[] data, bool includeLocalPlayer, int sequenceID, int originallyFromActorID = 0)
        {
            if (m_CurrentRoom == null || m_LocalPlayer == null)
            {
                LogError("Cannot broadcast packet, not in a room.");
                return;
            }

            byte[] packet = Pack(code, sequenceID, originallyFromActorID, data);
            if (FrequentPackets.ShouldLog(code))
            {
                Log("Broadcasting packet with code: " + code);
            }

            if (m_Role != Role.Host)
            {
                // The host sends it back as well when it is meant for everyone
                SteamRouteMode mode = includeLocalPlayer ? SteamRouteMode.Everyone : SteamRouteMode.Others;
                SendFrame(m_HostPeer, BuildFrame(SteamMessageType.Route, writer =>
                {
                    writer.Write((byte)mode);
                    writer.Write(packet);
                }));
                return;
            }

            BroadcastFrame(BuildDeliver(m_LocalPlayer.ActorID, packet), null);
            if (includeLocalPlayer)
            {
                m_LocalInbox.Enqueue(packet);
            }
        }

        public void SendUnreliablePacket(PacketCodes code, byte[] data, int[] actorIDs, int originallyFromActorID = 0)
        {
            if (m_CurrentRoom == null || m_LocalPlayer == null)
            {
                return; // nobody to send it to; the next one will do
            }

            if (actorIDs != null && (actorIDs.Length == 0 || actorIDs.Length > byte.MaxValue))
            {
                return;
            }

            byte[] packet = Pack(code, 0, originallyFromActorID, data);

            if (m_Role != Role.Host)
            {
                // Through the host, like every packet from a client. The host passes it on reliably if it is not
                // the only target; a client sends movement to the host alone, which relays it itself.
                byte[] frame = BuildFrame(SteamMessageType.Route, writer =>
                {
                    if (actorIDs == null)
                    {
                        writer.Write((byte)SteamRouteMode.Others);
                    }
                    else
                    {
                        writer.Write((byte)SteamRouteMode.Targets);
                        writer.Write((byte)actorIDs.Length);
                        for (int i = 0; i < actorIDs.Length; i++)
                        {
                            writer.Write(actorIDs[i]);
                        }
                    }

                    writer.Write(packet);
                });
                SendUnreliableFrame(m_HostPeer, frame, code);
                return;
            }

            byte[] deliver = BuildDeliver(m_LocalPlayer.ActorID, packet);
            foreach (Peer peer in m_Peers.Values)
            {
                if (peer.Player == null)
                {
                    continue;
                }

                if (actorIDs != null && Array.IndexOf(actorIDs, peer.Player.ActorID) < 0)
                {
                    continue;
                }

                SendUnreliableFrame(peer, deliver, code);
            }
        }

        /// <summary>
        /// Hands one small frame to Steam unreliably, past the reliable outbox: if Steam does not take it now it is
        /// dropped. A frame too large for one message goes reliably instead, since only whole messages may be lost.
        /// </summary>
        private void SendUnreliableFrame(Peer peer, byte[] frame, PacketCodes code)
        {
            if (peer == null || peer.Connection.Id == 0)
            {
                return;
            }

            if (frame.Length > SteamWire.MaxChunkSize)
            {
                SendFrame(peer, frame);
                return;
            }

            byte[] whole = new byte[frame.Length + 1];
            whole[0] = SteamWire.Whole;
            Buffer.BlockCopy(frame, 0, whole, 1, frame.Length);

            SteamResult result;
            try
            {
                result = peer.Connection.SendMessage(whole, SendType.Unreliable | SendType.NoNagle);
            }
            catch (Exception e)
            {
                result = SteamResult.Fail;
                if (FrequentPackets.ShouldLog(code))
                {
                    LogWarning("Could not hand an unreliable message to Steam: " + e.Message);
                }
            }

            if (result != SteamResult.OK && FrequentPackets.ShouldLog(code))
            {
                LogWarning("Steam did not take an unreliable " + code + " packet (" + result + ").");
            }
        }

        /// <summary>
        /// Builds the wire format of a game packet:
        /// [packet code: 1 byte][sequence ID: int32][original sender actor ID: int32][payload].
        /// Integers are little-endian, as BinaryReader reads them. The payload may be empty.
        /// </summary>
        private static byte[] Pack(PacketCodes code, int sequenceID, int originallyFromActorID, byte[] data)
        {
            int dataLength = data != null ? data.Length : 0;

            byte[] packed = new byte[PacketHeaderSize + dataLength];
            packed[0] = (byte)code;
            WriteInt32(packed, 1, sequenceID);
            WriteInt32(packed, 5, originallyFromActorID);
            if (dataLength > 0)
            {
                Buffer.BlockCopy(data, 0, packed, PacketHeaderSize, dataLength);
            }

            // Pack runs once per send call: what this game hands to the network for that code
            TrafficCounter.CountSent(code, packed.Length);
            return packed;
        }

        private static void WriteInt32(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        private void DeliverLocalPackets()
        {
            // Only what was queued before this call: a listener may send the local player another packet
            int count = m_LocalInbox.Count;
            while (count-- > 0 && m_LocalInbox.Count > 0 && m_LocalPlayer != null)
            {
                DispatchPacket(m_LocalPlayer.ActorID, m_LocalInbox.Dequeue());
            }
        }

        /// <summary>Hands a game packet to the packet listeners.</summary>
        /// <param name="senderActorID">
        /// Who sent it. On the host this comes from the connection the packet arrived on; on a client
        /// from the host, who is trusted. It never comes from the packet itself.
        /// </param>
        private void DispatchPacket(int senderActorID, byte[] packetBytes)
        {
            if (packetBytes == null || packetBytes.Length < PacketHeaderSize)
            {
                LogError("Received a game packet that is too short to have a header.");
                return;
            }

            // See Pack for the layout
            BinaryReader reader = new BinaryReader(new MemoryStream(packetBytes));
            PacketCodes packetCode = (PacketCodes)reader.ReadByte();
            int sequenceID = reader.ReadInt32();
            int middleManActorID = reader.ReadInt32();
            if (m_LocalPlayer == null || senderActorID != m_LocalPlayer.ActorID)
            {
                TrafficCounter.CountReceived(packetCode, packetBytes.Length);
            }

            IPlayer sender = GetPlayerByActorID(senderActorID);
            if (sender == null)
            {
                LogWarning("Ignoring packet with code: " + packetCode + " from unknown actor " + senderActorID);
                return;
            }

            // Only the host relays packets on behalf of other players, so the original-sender field is
            // honoured only on packets the host sent. From anyone else the packet is attributed to the
            // player who sent it, whatever the header claims.
            IPlayer originalSender = sender;
            if (middleManActorID != 0 && middleManActorID != senderActorID)
            {
                if (sender.IsHost)
                {
                    IPlayer relayedFor = GetPlayerByActorID(middleManActorID);
                    if (relayedFor != null)
                    {
                        originalSender = relayedFor;
                    }
                    else
                    {
                        LogError("Received packet with invalid original sender actor ID: " + middleManActorID);
                    }
                }
                else
                {
                    LogWarning("Player " + sender.Name + " (actor " + senderActorID + ") sent " + packetCode + " claiming to be actor " + middleManActorID + ". Only the host relays; treating it as their own packet.");
                }
            }

            if (FrequentPackets.ShouldLog(packetCode))
            {
                Log("Received packet with code: " + packetCode + " from player " + sender.Name + " (Actor ID: " + senderActorID + ")");
            }

            Packet packet = new Packet(GetLocalPlayer(), sender, sequenceID, originalSender);
            for (int i = 0; i < m_ReceivePacketListeners.Count; i++)
            {
                m_ReceivePacketListeners[i].OnReceivePacketFromLayer(reader, packet, packetCode);
            }
        }

        #region Frames

        private static byte[] BuildFrame(SteamMessageType type, Action<BinaryWriter> writeBody)
        {
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write((byte)type);
                if (writeBody != null)
                {
                    writeBody(writer);
                }

                writer.Flush();
                return stream.ToArray();
            }
        }

        private static byte[] BuildDeliver(int senderActorID, byte[] packet)
        {
            byte[] frame = new byte[1 + 4 + packet.Length];
            frame[0] = (byte)SteamMessageType.Deliver;
            WriteInt32(frame, 1, senderActorID);
            Buffer.BlockCopy(packet, 0, frame, 5, packet.Length);
            return frame;
        }

        /// <summary>Turns a frame into the Steam messages that carry it: one, or several pieces for a large frame.</summary>
        private static byte[][] ToWire(byte[] frame)
        {
            if (frame.Length <= SteamWire.MaxChunkSize)
            {
                byte[] whole = new byte[frame.Length + 1];
                whole[0] = SteamWire.Whole;
                Buffer.BlockCopy(frame, 0, whole, 1, frame.Length);
                return new[] { whole };
            }

            int pieces = (frame.Length + SteamWire.MaxChunkSize - 1) / SteamWire.MaxChunkSize;
            byte[][] wire = new byte[pieces][];
            for (int i = 0; i < pieces; i++)
            {
                int offset = i * SteamWire.MaxChunkSize;
                int count = Math.Min(SteamWire.MaxChunkSize, frame.Length - offset);
                byte[] piece = new byte[count + 1];
                piece[0] = i == pieces - 1 ? SteamWire.FragmentLast : SteamWire.FragmentMore;
                Buffer.BlockCopy(frame, offset, piece, 1, count);
                wire[i] = piece;
            }

            return wire;
        }

        private static void Enqueue(Peer peer, byte[][] wire)
        {
            for (int i = 0; i < wire.Length; i++)
            {
                peer.Outbox.Enqueue(wire[i]);
            }
        }

        private void SendFrame(Peer peer, byte[] frame)
        {
            if (peer == null)
            {
                return;
            }

            Enqueue(peer, ToWire(frame));
            Flush(peer);
        }

        /// <summary>Host: sends a frame to every client that is in the room.</summary>
        private void BroadcastFrame(byte[] frame, Peer except)
        {
            byte[][] wire = null;
            foreach (Peer peer in m_Peers.Values)
            {
                if (peer == except || peer.Player == null)
                {
                    continue;
                }

                if (wire == null)
                {
                    wire = ToWire(frame);
                }
                Enqueue(peer, wire);
                Flush(peer);
            }
        }

        /// <summary>
        /// Hands queued messages to Steam, oldest first, until Steam's send buffer is full.
        /// What does not fit stays queued for the next Update, so a transfer of any size gets through in order.
        /// </summary>
        private void Flush(Peer peer)
        {
            while (peer.Outbox.Count > 0)
            {
                SteamResult result;
                try
                {
                    result = peer.Connection.SendMessage(peer.Outbox.Peek(), SendType.Reliable);
                }
                catch (Exception e)
                {
                    LogError("Could not hand a message to Steam: " + e.Message + ". Dropping " + peer.Outbox.Count + " queued message(s) for that connection.");
                    peer.Outbox.Clear();
                    return;
                }

                if (result == SteamResult.OK)
                {
                    peer.Outbox.Dequeue();
                    continue;
                }

                if (result == SteamResult.LimitExceeded)
                {
                    return; // send buffer full
                }

                LogError("Steam refused a message (" + result + "). Dropping " + peer.Outbox.Count + " queued message(s) for that connection.");
                peer.Outbox.Clear();
                return;
            }
        }

        private void FlushOutboxes()
        {
            if (m_Role == Role.Host)
            {
                foreach (Peer peer in m_Peers.Values)
                {
                    Flush(peer);
                }
            }
            else if (m_HostPeer != null)
            {
                Flush(m_HostPeer);
            }
        }

        /// <summary>One Steam message arrived on a connection: a whole frame, or one more piece of one.</summary>
        private void ReceiveWire(Peer peer, IntPtr data, int size)
        {
            if (size < 1)
            {
                return;
            }

            byte[] buffer = new byte[size];
            Marshal.Copy(data, buffer, 0, size);

            byte marker = buffer[0];
            if (marker == SteamWire.Whole)
            {
                HandleFrame(peer, buffer, 1, size - 1);
                return;
            }

            if (marker != SteamWire.FragmentMore && marker != SteamWire.FragmentLast)
            {
                LogWarning("Ignoring a Steam message with an unknown marker byte: " + marker);
                return;
            }

            if (peer.Partial == null)
            {
                peer.Partial = new MemoryStream();
            }

            if (peer.Partial.Length + size - 1 > SteamWire.MaxFrameSize)
            {
                peer.Partial = null;
                LogError("A message of more than " + SteamWire.MaxFrameSize + " bytes is arriving. Closing that connection.");
                if (m_Role == Role.Host)
                {
                    DropPeer(peer, "Message too large");
                }
                else
                {
                    LeaveCurrentRoomOrAbortJoin("The host sent a message that is too large.");
                }
                return;
            }

            peer.Partial.Write(buffer, 1, size - 1);
            if (marker == SteamWire.FragmentLast)
            {
                byte[] frame = peer.Partial.ToArray();
                peer.Partial = null;
                HandleFrame(peer, frame, 0, frame.Length);
            }
        }

        private void HandleFrame(Peer peer, byte[] buffer, int offset, int count)
        {
            if (count < 1)
            {
                return;
            }

            SteamMessageType type = (SteamMessageType)buffer[offset];
            using (MemoryStream stream = new MemoryStream(buffer, offset + 1, count - 1, false))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                if (m_Role == Role.Host)
                {
                    HostHandleFrame(peer, type, reader);
                }
                else
                {
                    ClientHandleFrame(type, reader);
                }
            }
        }

        private void LeaveCurrentRoomOrAbortJoin(string reason)
        {
            if (m_CurrentRoom != null)
            {
                LeaveCurrentRoom();
            }
            else
            {
                FinishJoin(Result.Failure(ErrorJoinRefused, reason));
            }
        }

        #endregion
    }
}
