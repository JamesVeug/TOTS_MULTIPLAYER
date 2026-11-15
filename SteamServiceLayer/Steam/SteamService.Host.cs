using System;
using System.Collections.Generic;
using System.IO;
using Steamworks;
using Steamworks.Data;
using SteamResult = Steamworks.Result;

namespace RealtimeService.Scripts.SteamLayer
{
    // What the host does: accept connections, hand out actor IDs, keep everyone's player list
    // in step, and forward packets between clients.
    public partial class SteamService
    {
        // How long a client that has connected may take to say Hello
        private const float HelloTimeoutSeconds = 15f;

        /// <summary>
        /// Receives Steam's callbacks for one listen socket. A separate object per room, so that
        /// a late callback from a room that was already left can be told apart and ignored.
        /// </summary>
        private sealed class HostLink : ISocketManager
        {
            private readonly SteamService m_Owner;

            public HostLink(SteamService owner)
            {
                m_Owner = owner;
            }

            public void OnConnecting(Connection connection, ConnectionInfo info)
            {
                m_Owner.Post(() => m_Owner.HostOnConnecting(this, connection, info));
            }

            public void OnConnected(Connection connection, ConnectionInfo info)
            {
                m_Owner.Post(() => m_Owner.HostOnConnected(this, connection));
            }

            public void OnDisconnected(Connection connection, ConnectionInfo info)
            {
                m_Owner.Post(() => m_Owner.HostOnDisconnected(this, connection, info));
            }

            // Called from SteamService.Update (through SocketManager.Receive), so not queued

            public void OnMessage(Connection connection, NetIdentity identity, IntPtr data, int size, long messageNum, long recvTime, int channel)
            {
                m_Owner.HostOnMessage(this, connection, data, size);
            }
        }

        private HostLink m_HostLink;
        private SocketManager m_Socket;

        // Connection ID -> client. Includes clients that have connected but not yet said Hello.
        private readonly Dictionary<uint, Peer> m_Peers = new Dictionary<uint, Peer>();
        private readonly List<Peer> m_PeerScratch = new List<Peer>();

        private int m_NextActorID = 1;
        private int m_NextUniqueID = 1;
        // Steam ID -> unique ID, so a player who comes back to this room gets the same one
        private readonly Dictionary<string, int> m_UserIDToUniqueID = new Dictionary<string, int>();

        private bool IsCurrentHostLink(HostLink link)
        {
            return link == m_HostLink && m_Role == Role.Host && m_CurrentRoom != null;
        }

        private int GetOrAssignUniqueID(string userID)
        {
            int uniqueID;
            if (!m_UserIDToUniqueID.TryGetValue(userID, out uniqueID))
            {
                uniqueID = m_NextUniqueID++;
                m_UserIDToUniqueID[userID] = uniqueID;
            }

            return uniqueID;
        }

        private void HostOnConnecting(HostLink link, Connection connection, ConnectionInfo info)
        {
            try
            {
                if (!IsCurrentHostLink(link))
                {
                    connection.Close(false, 0, "Not hosting a room");
                    return;
                }

                SteamId steamId = info.Identity.SteamId;
                if (!steamId.IsValid)
                {
                    LogWarning("Refusing a connection that has no Steam ID.");
                    connection.Close(false, 0, "No Steam ID");
                    return;
                }

                SteamRoomProperties room = m_CurrentRoom.SteamProperties;
                if (!room.IsOpen)
                {
                    Log("Refusing " + steamId + ": the room is closed.");
                    connection.Close(false, 0, "The room is closed");
                    return;
                }

                // The host counts as one player
                if (m_Peers.Count + 1 >= room.MaxPlayers)
                {
                    Log("Refusing " + steamId + ": the room is full.");
                    connection.Close(false, 0, "The room is full");
                    return;
                }

                SteamResult accepted = connection.Accept();
                if (accepted != SteamResult.OK)
                {
                    LogWarning("Could not accept the connection from " + steamId + ": " + accepted);
                    connection.Close(false, 0, "Could not accept");
                    return;
                }

                Peer peer = new Peer();
                peer.Connection = connection;
                peer.SteamId = steamId;
                peer.HelloDeadline = UnityEngine.Time.realtimeSinceStartup + OperationTimeoutSeconds + HelloTimeoutSeconds;
                m_Peers[connection.Id] = peer;
                Log("Steam user " + steamId + " is connecting.");
            }
            catch (Exception e)
            {
                LogError("Error while accepting a connection: " + e);
            }
        }

        private void HostOnConnected(HostLink link, Connection connection)
        {
            Peer peer;
            if (IsCurrentHostLink(link) && m_Peers.TryGetValue(connection.Id, out peer))
            {
                // Their Hello is expected next
                peer.HelloDeadline = UnityEngine.Time.realtimeSinceStartup + HelloTimeoutSeconds;
            }
        }

        private void HostOnDisconnected(HostLink link, Connection connection, ConnectionInfo info)
        {
            try
            {
                // Steam keeps a closed connection around until it is closed from this side too
                connection.Close(false, 0, "Closed");

                Peer peer;
                if (link != m_HostLink || !m_Peers.TryGetValue(connection.Id, out peer))
                {
                    return;
                }

                m_Peers.Remove(connection.Id);
                if (peer.Player != null)
                {
                    Log("Player " + peer.Player.Name + " (actor " + peer.Player.ActorID + ") disconnected: " + info.State + " / " + info.EndReason);
                    RemovePlayerAsHost(peer.Player);
                }
            }
            catch (Exception e)
            {
                LogError("Error while handling a disconnect: " + e);
            }
        }

        private void HostOnMessage(HostLink link, Connection connection, IntPtr data, int size)
        {
            try
            {
                Peer peer;
                if (!IsCurrentHostLink(link) || !m_Peers.TryGetValue(connection.Id, out peer))
                {
                    return;
                }

                ReceiveWire(peer, data, size);
            }
            catch (Exception e)
            {
                // Must not escape: the Steam wrapper would lose the rest of the messages it is handing over
                LogError("Error while handling a message from a client: " + e);
            }
        }

        private void HostHandleFrame(Peer peer, SteamMessageType type, BinaryReader reader)
        {
            switch (type)
            {
                case SteamMessageType.Hello:
                    HostOnHello(peer, reader);
                    break;
                case SteamMessageType.SetProperties:
                    if (peer.Player != null)
                    {
                        ApplyPlayerProperties(peer.Player, SteamPlayerProperties.ReadShared(reader));
                    }
                    break;
                case SteamMessageType.Route:
                    HostOnRoute(peer, reader);
                    break;
                default:
                    LogWarning("Ignoring a " + type + " message from a client: only the host sends those.");
                    break;
            }
        }

        private void HostOnHello(Peer peer, BinaryReader reader)
        {
            if (peer.Player != null)
            {
                LogWarning("Player " + peer.Player.Name + " said Hello twice. Ignoring the second one.");
                return;
            }

            int protocol = reader.ReadInt32();
            if (protocol != SteamWire.ProtocolVersion)
            {
                Refuse(peer, "The host runs a different version of the mod (protocol " + SteamWire.ProtocolVersion + ", yours is " + protocol + ").");
                return;
            }

            SteamPlayerProperties shared = SteamPlayerProperties.ReadShared(reader);
            string userID = peer.SteamId.ToString();

            // The same account again: its earlier connection has died without Steam noticing yet
            Peer earlier = FindPeerByUserID(userID, peer);
            if (earlier != null)
            {
                Log("Steam user " + userID + " connected again. Dropping their earlier connection.");
                DropPeer(earlier, "Replaced by a newer connection");
            }

            SteamPlayer player = new SteamPlayer(m_NextActorID++, GetOrAssignUniqueID(userID), userID, false, false, shared);
            peer.Player = player;
            AddPlayer(player);
            Log("Player " + player.Name + " joined as actor " + player.ActorID + " (Steam user " + userID + ").");

            // The newcomer gets the whole room; everyone else hears about the newcomer
            SendFrame(peer, BuildFrame(SteamMessageType.Welcome, writer =>
            {
                writer.Write(player.ActorID);
                writer.Write(m_CurrentRoom.Name);
                WriteRoomProperties(writer, m_CurrentRoom.SteamProperties);
                writer.Write(m_ActivePlayers.Count);
                for (int i = 0; i < m_ActivePlayers.Count; i++)
                {
                    WritePlayerRecord(writer, (SteamPlayer)m_ActivePlayers[i]);
                }
            }));
            BroadcastFrame(BuildFrame(SteamMessageType.PlayerJoined, writer => WritePlayerRecord(writer, player)), peer);

            NotifyPlayerStatusChanged(player, PlayerChangeType.Joined);
        }

        /// <summary>A client's game packet: pass it on to whoever it is for, stamped with who really sent it.</summary>
        private void HostOnRoute(Peer peer, BinaryReader reader)
        {
            if (peer.Player == null)
            {
                return; // not in the room yet
            }

            SteamRouteMode mode = (SteamRouteMode)reader.ReadByte();
            int[] targets = null;
            if (mode == SteamRouteMode.Targets)
            {
                targets = new int[reader.ReadByte()];
                for (int i = 0; i < targets.Length; i++)
                {
                    targets[i] = reader.ReadInt32();
                }
            }

            Stream stream = reader.BaseStream;
            byte[] packet = reader.ReadBytes((int)(stream.Length - stream.Position));

            // The sender is taken from the connection the packet came in on, never from the packet
            int senderActorID = peer.Player.ActorID;
            byte[][] wire = null;
            bool forHost = false;

            if (mode == SteamRouteMode.Targets)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    if (m_LocalPlayer != null && targets[i] == m_LocalPlayer.ActorID)
                    {
                        forHost = true;
                        continue;
                    }

                    Peer target = FindPeerByActorID(targets[i]);
                    if (target == null)
                    {
                        LogWarning("Player " + peer.Player.Name + " sent a packet to actor " + targets[i] + ", who is not in the room.");
                        continue;
                    }

                    if (wire == null)
                    {
                        wire = ToWire(BuildDeliver(senderActorID, packet));
                    }
                    Enqueue(target, wire);
                }
            }
            else
            {
                forHost = true;
                foreach (Peer other in m_Peers.Values)
                {
                    if (other.Player == null || (other == peer && mode == SteamRouteMode.Others))
                    {
                        continue;
                    }

                    if (wire == null)
                    {
                        wire = ToWire(BuildDeliver(senderActorID, packet));
                    }
                    Enqueue(other, wire);
                }
            }

            if (forHost)
            {
                DispatchPacket(senderActorID, packet);
            }
        }

        /// <summary>Changes a player's name, colour or ping and tells everyone, that player included.</summary>
        private void ApplyPlayerProperties(SteamPlayer player, SteamPlayerProperties changed)
        {
            if (!changed.HasAnyShared)
            {
                return;
            }

            player.SteamProperties.CopySharedFrom(changed);
            BroadcastFrame(BuildFrame(SteamMessageType.PlayerProperties, writer =>
            {
                writer.Write(player.ActorID);
                changed.WriteShared(writer);
            }), null);
            NotifyPlayerPropertiesChanged(player, changed);
        }

        private void RemovePlayerAsHost(SteamPlayer player)
        {
            if (!m_ActivePlayers.Remove(player))
            {
                return;
            }

            BroadcastFrame(BuildFrame(SteamMessageType.PlayerLeft, writer => writer.Write(player.ActorID)), null);
            NotifyPlayerStatusChanged(player, PlayerChangeType.Left);
        }

        private void Refuse(Peer peer, string reason)
        {
            Log("Refusing Steam user " + peer.SteamId + ": " + reason);
            SendFrame(peer, BuildFrame(SteamMessageType.Refuse, writer => writer.Write(reason)));
            m_Peers.Remove(peer.Connection.Id);
            // Lingers so that the reason gets there before the connection closes
            peer.Connection.Close(true, 0, "Refused");
        }

        /// <summary>Closes a client's connection and takes them out of the room.</summary>
        private void DropPeer(Peer peer, string reason)
        {
            m_Peers.Remove(peer.Connection.Id);
            peer.Connection.Close(false, 0, reason);
            if (peer.Player != null)
            {
                RemovePlayerAsHost(peer.Player);
            }
        }

        private Peer FindPeerByActorID(int actorID)
        {
            foreach (Peer peer in m_Peers.Values)
            {
                if (peer.Player != null && peer.Player.ActorID == actorID)
                {
                    return peer;
                }
            }

            return null;
        }

        private Peer FindPeerByUserID(string userID, Peer except)
        {
            foreach (Peer peer in m_Peers.Values)
            {
                if (peer != except && peer.Player != null && peer.Player.UserID == userID)
                {
                    return peer;
                }
            }

            return null;
        }

        /// <summary>Gives up on clients that connected and then never said Hello.</summary>
        private void DropSilentPeers()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            m_PeerScratch.Clear();
            foreach (Peer peer in m_Peers.Values)
            {
                if (peer.Player == null && now > peer.HelloDeadline)
                {
                    m_PeerScratch.Add(peer);
                }
            }

            for (int i = 0; i < m_PeerScratch.Count; i++)
            {
                LogWarning("Steam user " + m_PeerScratch[i].SteamId + " connected but never joined. Dropping the connection.");
                DropPeer(m_PeerScratch[i], "No Hello");
            }
            m_PeerScratch.Clear();
        }

        private static void WritePlayerRecord(BinaryWriter writer, SteamPlayer player)
        {
            writer.Write(player.ActorID);
            writer.Write(player.UniqueID);
            writer.Write(player.UserID);
            writer.Write(player.IsHost);
            player.SteamProperties.WriteShared(writer);
        }

        private static void WriteRoomProperties(BinaryWriter writer, SteamRoomProperties properties)
        {
            byte flags = 0;
            if (properties.HasMaxPlayers)
            {
                flags |= 1;
            }
            if (properties.HasIsOpen)
            {
                flags |= 2;
            }

            writer.Write(flags);
            if (properties.HasMaxPlayers)
            {
                writer.Write(properties.MaxPlayers);
            }
            if (properties.HasIsOpen)
            {
                writer.Write(properties.IsOpen);
            }
        }
    }
}
