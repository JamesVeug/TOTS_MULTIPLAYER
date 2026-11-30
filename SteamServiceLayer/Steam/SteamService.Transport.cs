using System;
using System.Runtime.InteropServices;
using RealtimeService.Scripts.HostRelay;
using Steamworks;
using Steamworks.Data;
using SteamResult = Steamworks.Result;

// UnityEngine is not imported here: its type names would clash with the Steam wrapper's.

namespace RealtimeService.Scripts.SteamLayer
{
    /// <summary>
    /// IRealtimeLayer over Steam, using the Facepunch.Steamworks wrapper the game ships and initialises: the host-relay
    /// protocol (<see cref="HostRelayService"/>) over Steam's relay network.
    ///
    /// A room is a Steam lobby plus one relayed connection from every client to the host:
    /// - The lobby only makes the room findable. Its data holds the room name and the host's Steam ID.
    /// - The connections carry everything else (the relay protocol). Steam vouches for who is at the other end of each.
    ///
    /// Split over several files: Transport (the connections), Rooms (connect, create, join through the lobby), Browsing
    /// (the public rooms).
    /// </summary>
    public partial class SteamService : HostRelayService
    {
        protected override string LayerName { get { return "SteamService"; } }

        protected override bool TransportValid { get { return SteamClient.IsValid; } }

        protected override string LocalUserID { get { return SteamClient.SteamId.ToString(); } }

        protected override string LocalDefaultName { get { return SteamClient.Name; } }

        /// <summary>Steam refuses messages over 512 KB (k_cbMaxSteamNetworkingSocketsMessageSizeSend).</summary>
        protected override int MaxChunkSize { get { return 256 * 1024; } }

        /// <summary>250 is the most members a Steam lobby can have.</summary>
        protected override int MaxPlayersCap { get { return 250; } }

        #region Steam's callbacks

        /// <summary>
        /// Receives Steam's callbacks for one listen socket. A separate object per room, so that a late callback from a
        /// room that was already left can be told apart and ignored.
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

            // Called from Update (through SocketManager.Receive), so not queued

            public void OnMessage(Connection connection, NetIdentity identity, IntPtr data, int size, long messageNum, long recvTime, int channel)
            {
                m_Owner.HostOnMessage(this, connection, data, size);
            }
        }

        /// <summary>
        /// Receives Steam's callbacks for one connection to a host. A separate object per join, so that a late callback
        /// from a connection that was already given up can be told apart and ignored.
        /// </summary>
        private sealed class ClientLink : IConnectionManager
        {
            private readonly SteamService m_Owner;

            public ClientLink(SteamService owner)
            {
                m_Owner = owner;
            }

            public void OnConnecting(ConnectionInfo info)
            {
            }

            public void OnConnected(ConnectionInfo info)
            {
                m_Owner.Post(() => m_Owner.ClientOnConnected(this));
            }

            public void OnDisconnected(ConnectionInfo info)
            {
                m_Owner.Post(() => m_Owner.ClientOnDisconnected(this, info));
            }

            // Called from Update (through ConnectionManager.Receive), so not queued
            public void OnMessage(IntPtr data, int size, long messageNum, long recvTime, int channel)
            {
                m_Owner.ClientOnMessage(this, data, size);
            }
        }

        private HostLink m_HostLink;
        private SocketManager m_Socket;
        private ClientLink m_ClientLink;
        private ConnectionManager m_HostConnection;

        private bool IsCurrentHostLink(HostLink link)
        {
            return link == m_HostLink && IsHosting;
        }

        private bool IsCurrentClientLink(ClientLink link)
        {
            return link == m_ClientLink && IsClientRole && HostPeer != null;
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

                string refusal;
                if (!HostCanAdmit(out refusal))
                {
                    Log("Refusing " + steamId + ": " + refusal + ".");
                    connection.Close(false, 0, refusal);
                    return;
                }

                SteamResult accepted = connection.Accept();
                if (accepted != SteamResult.OK)
                {
                    LogWarning("Could not accept the connection from " + steamId + ": " + accepted);
                    connection.Close(false, 0, "Could not accept");
                    return;
                }

                HostAddPeer(connection.Id, connection, steamId.ToString(), "Steam user " + steamId, OperationTimeoutSeconds + HelloTimeoutSeconds);
            }
            catch (Exception e)
            {
                LogError("Error while accepting a connection: " + e);
            }
        }

        private void HostOnConnected(HostLink link, Connection connection)
        {
            if (IsCurrentHostLink(link))
            {
                HostPeerConnected(HostFindPeer(connection.Id));
            }
        }

        private void HostOnDisconnected(HostLink link, Connection connection, ConnectionInfo info)
        {
            try
            {
                // Steam keeps a closed connection around until it is closed from this side too
                connection.Close(false, 0, "Closed");

                if (link != m_HostLink)
                {
                    return;
                }

                HostPeerDisconnected(connection.Id, info.State + " / " + info.EndReason);
            }
            catch (Exception e)
            {
                LogError("Error while handling a disconnect: " + e);
            }
        }

        private void HostOnMessage(HostLink link, Connection connection, IntPtr data, int size)
        {
            if (!IsCurrentHostLink(link))
            {
                return;
            }

            PeerReceived(HostFindPeer(connection.Id), Copy(data, size), 0, size);
        }

        private void ClientOnConnected(ClientLink link)
        {
            if (IsCurrentClientLink(link))
            {
                ClientConnectedToHost();
            }
        }

        private void ClientOnDisconnected(ClientLink link, ConnectionInfo info)
        {
            if (IsCurrentClientLink(link))
            {
                // ClosedByPeer: the host closed it (left the room). ProblemDetectedLocally: the connection died (a timeout,
                // the network gone), so the game tries to get back in (BACKLOG 4.4)
                ClientHostDisconnected(info.State + " / " + info.EndReason, false, info.State == ConnectionState.ProblemDetectedLocally);
            }
        }

        private void ClientOnMessage(ClientLink link, IntPtr data, int size)
        {
            if (!IsCurrentClientLink(link))
            {
                return;
            }

            PeerReceived(HostPeer, Copy(data, size), 0, size);
        }

        private static byte[] Copy(IntPtr data, int size)
        {
            byte[] buffer = new byte[Math.Max(size, 0)];
            if (size > 0)
            {
                Marshal.Copy(data, buffer, 0, size);
            }

            return buffer;
        }

        #endregion

        #region The relay's transport

        // Runs HostOnMessage / ClientOnMessage for everything that has arrived
        protected override void TransportReceive()
        {
            if (IsHostRole)
            {
                if (m_Socket != null)
                {
                    m_Socket.Receive();
                }
            }
            else if (m_HostConnection != null)
            {
                m_HostConnection.Receive();
            }
        }

        protected override RelaySendStatus TransportSend(RelayPeer peer, byte[] message, bool reliable)
        {
            Connection connection = (Connection)peer.Link;
            if (connection.Id == 0)
            {
                return RelaySendStatus.Failed;
            }

            SteamResult result = connection.SendMessage(message, reliable ? SendType.Reliable : SendType.Unreliable | SendType.NoNagle);
            if (result == SteamResult.OK)
            {
                return RelaySendStatus.Sent;
            }

            if (result == SteamResult.LimitExceeded)
            {
                return RelaySendStatus.Full; // send buffer full
            }

            LogWarning("Steam refused a message to " + peer.Label + " (" + result + ").");
            return RelaySendStatus.Failed;
        }

        protected override void TransportClosePeer(RelayPeer peer, string reason, bool linger)
        {
            if (!SteamClient.IsValid)
            {
                return;
            }

            if (IsClientRole && peer == HostPeer && m_HostConnection != null)
            {
                m_HostConnection.Close(linger, 0, reason);
                return;
            }

            ((Connection)peer.Link).Close(linger, 0, reason);
        }

        protected override long TransportPing(RelayPeer peer)
        {
            return ((Connection)peer.Link).QuickStatus().Ping;
        }

        protected override void TransportHideRoom()
        {
            if (m_HasLobby)
            {
                m_Lobby.SetJoinable(false);
                m_Lobby.DeleteData(LobbyKeyRoom);
            }
        }

        protected override void TransportCloseRoom(bool wasHost)
        {
            bool steamValid = SteamClient.IsValid;
            if (wasHost && m_Socket != null && steamValid)
            {
                m_Socket.Close();
            }

            m_Socket = null;
            m_HostLink = null;
            m_HostConnection = null;
            m_ClientLink = null;

            if (m_HasLobby && steamValid)
            {
                m_Lobby.Leave();
            }

            m_HasLobby = false;
        }

        protected override void OnHostedRoomPropertiesChanged(RelayRoomProperties changed)
        {
            if (!m_HasLobby || !SteamClient.IsValid)
            {
                return;
            }

            if (changed.HasMaxPlayers)
            {
                m_Lobby.MaxMembers = changed.MaxPlayers;
            }
            if (changed.HasIsOpen)
            {
                m_Lobby.SetJoinable(changed.IsOpen);
            }
        }

        protected override void OnServiceUpdate()
        {
            ServiceBrowsing(); // 5.9 part 3, SteamService.Browsing.cs
            ServiceFriends(); // F-57, SteamService.Friends.cs
        }

        #endregion
    }
}
