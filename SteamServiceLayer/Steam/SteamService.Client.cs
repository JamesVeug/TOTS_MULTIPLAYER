using System;
using System.IO;
using RealtimeService.Service;
using Steamworks;
using Steamworks.Data;

namespace RealtimeService.Scripts.SteamLayer
{
    // What a client does: one connection to the host, over which it is told who is in the room
    // and through which every packet goes.
    public partial class SteamService : ILocalPing
    {
        // The local ping is sent to the host only when it has moved by at least this much
        private const long PingPublishThresholdMs = 10;
        private const float PingIntervalSeconds = 1f;

        /// <summary>
        /// Receives Steam's callbacks for one connection to a host. A separate object per join, so that
        /// a late callback from a connection that was already given up can be told apart and ignored.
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

            // Called from SteamService.Update (through ConnectionManager.Receive), so not queued
            public void OnMessage(IntPtr data, int size, long messageNum, long recvTime, int channel)
            {
                m_Owner.ClientOnMessage(this, data, size);
            }
        }

        private ClientLink m_ClientLink;
        private ConnectionManager m_HostConnection;
        private Peer m_HostPeer;

        private long m_LastPublishedPing = -1000;
        private float m_NextPingTime;

        private bool IsCurrentClientLink(ClientLink link)
        {
            return link == m_ClientLink && m_Role == Role.Client && m_HostPeer != null;
        }

        private void ClientOnConnected(ClientLink link)
        {
            try
            {
                if (!IsCurrentClientLink(link))
                {
                    return;
                }

                Log("Connected to the host. Asking to join.");
                SteamPlayerProperties properties = LocalPropertiesForRoom();
                SendFrame(m_HostPeer, BuildFrame(SteamMessageType.Hello, writer =>
                {
                    writer.Write(SteamWire.ProtocolVersion);
                    properties.WriteShared(writer);
                }));
            }
            catch (Exception e)
            {
                LogError("Error while greeting the host: " + e);
            }
        }

        private void ClientOnDisconnected(ClientLink link, ConnectionInfo info)
        {
            try
            {
                if (!IsCurrentClientLink(link))
                {
                    return;
                }

                string why = info.State + " / " + info.EndReason;
                if (m_CurrentRoom == null)
                {
                    // Still joining. JoinLobby cleans up when it sees the result.
                    FinishJoin(Result.Failure(ErrorJoinRefused, "Could not connect to the host of the room: " + why));
                    return;
                }

                // There is no host migration: without the host there is no room
                LogWarning("Lost the connection to the host (" + why + "). Leaving the room.");
                LeaveCurrentRoom();
            }
            catch (Exception e)
            {
                LogError("Error while handling the loss of the host: " + e);
            }
        }

        private void ClientOnMessage(ClientLink link, IntPtr data, int size)
        {
            try
            {
                if (!IsCurrentClientLink(link))
                {
                    return;
                }

                ReceiveWire(m_HostPeer, data, size);
            }
            catch (Exception e)
            {
                // Must not escape: the Steam wrapper would lose the rest of the messages it is handing over
                LogError("Error while handling a message from the host: " + e);
            }
        }

        private void ClientHandleFrame(SteamMessageType type, BinaryReader reader)
        {
            if (type == SteamMessageType.Welcome)
            {
                ClientOnWelcome(reader);
                return;
            }

            if (type == SteamMessageType.Refuse)
            {
                string reason = reader.ReadString();
                LogWarning("The host refused the join: " + reason);
                FinishJoin(Result.Failure(ErrorJoinRefused, reason));
                return;
            }

            if (m_CurrentRoom == null)
            {
                LogWarning("Ignoring a " + type + " message that arrived before the host's Welcome.");
                return;
            }

            switch (type)
            {
                case SteamMessageType.PlayerJoined:
                {
                    SteamPlayer player = ReadPlayerRecord(reader, -1);
                    SteamPlayer stale = FindActivePlayer(player.ActorID);
                    if (stale != null)
                    {
                        m_ActivePlayers.Remove(stale);
                    }

                    AddPlayer(player);
                    Log("Player " + player.Name + " joined as actor " + player.ActorID + ".");
                    NotifyPlayerStatusChanged(player, PlayerChangeType.Joined);
                    break;
                }
                case SteamMessageType.PlayerLeft:
                {
                    SteamPlayer player = FindActivePlayer(reader.ReadInt32());
                    if (player != null && !player.IsLocal)
                    {
                        m_ActivePlayers.Remove(player);
                        Log("Player " + player.Name + " (actor " + player.ActorID + ") left.");
                        NotifyPlayerStatusChanged(player, PlayerChangeType.Left);
                    }
                    break;
                }
                case SteamMessageType.PlayerProperties:
                {
                    SteamPlayer player = FindActivePlayer(reader.ReadInt32());
                    SteamPlayerProperties changed = SteamPlayerProperties.ReadShared(reader);
                    if (player != null)
                    {
                        player.SteamProperties.CopySharedFrom(changed);
                        NotifyPlayerPropertiesChanged(player, changed);
                    }
                    break;
                }
                case SteamMessageType.RoomProperties:
                {
                    SteamRoomProperties changed = ReadRoomProperties(reader);
                    ApplyRoomProperties(changed);
                    NotifyRoomPropertiesChanged(changed);
                    break;
                }
                case SteamMessageType.Deliver:
                {
                    int senderActorID = reader.ReadInt32();
                    Stream stream = reader.BaseStream;
                    DispatchPacket(senderActorID, reader.ReadBytes((int)(stream.Length - stream.Position)));
                    break;
                }
                default:
                    LogWarning("Ignoring a " + type + " message from the host: only clients send those.");
                    break;
            }
        }

        /// <summary>The host let this player in: take over the room as the host describes it.</summary>
        private void ClientOnWelcome(BinaryReader reader)
        {
            if (m_CurrentRoom != null)
            {
                LogWarning("The host sent a second Welcome. Ignoring it.");
                return;
            }

            int localActorID = reader.ReadInt32();
            string roomName = reader.ReadString();
            SteamRoomProperties properties = ReadRoomProperties(reader);
            int playerCount = reader.ReadInt32();

            ClearRoomState();
            m_LocalPlayer = null;
            for (int i = 0; i < playerCount; i++)
            {
                AddPlayer(ReadPlayerRecord(reader, localActorID));
            }

            if (m_LocalPlayer == null || m_HostPlayer == null)
            {
                string missing = m_HostPlayer == null ? "a host." : "this player.";
                ClearRoomState();
                FinishJoin(Result.Failure(ErrorJoinRefused, "The host's answer did not include " + missing));
                return;
            }

            properties.Name = roomName;
            properties.PlayerCount = playerCount;
            properties.IsVisible = false;
            properties.MasterClientId = m_HostPlayer.ActorID;
            m_CurrentRoom = new SteamRoom(roomName, m_ActivePlayers, properties);

            Log("Joined room: " + roomName + " as actor " + localActorID + " with " + playerCount + " player(s).");

            NotifyPlayerListChanged();
            NotifyRoomStatusChanged(RoomChangeType.Joined);
            FinishJoin(Result.Success);
        }

        /// <param name="localActorID">The local player's actor ID, or -1 when the record cannot be the local player.</param>
        private static SteamPlayer ReadPlayerRecord(BinaryReader reader, int localActorID)
        {
            int actorID = reader.ReadInt32();
            int uniqueID = reader.ReadInt32();
            string userID = reader.ReadString();
            bool isHost = reader.ReadBoolean();
            SteamPlayerProperties shared = SteamPlayerProperties.ReadShared(reader);
            return new SteamPlayer(actorID, uniqueID, userID, isHost, actorID == localActorID, shared);
        }

        private static SteamRoomProperties ReadRoomProperties(BinaryReader reader)
        {
            SteamRoomProperties properties = new SteamRoomProperties();
            byte flags = reader.ReadByte();
            if ((flags & 1) != 0)
            {
                properties.MaxPlayers = reader.ReadInt32();
            }
            if ((flags & 2) != 0)
            {
                properties.IsOpen = reader.ReadBoolean();
            }

            return properties;
        }

        /// <summary>
        /// BACKLOG 5.10: a client's round trip to its host, as Steam measures it on the connection; -1 on the host (it has no
        /// connection of its own to measure) and in no room.
        /// </summary>
        public long LocalPingMs
        {
            get
            {
                if (m_Role != Role.Client || m_CurrentRoom == null || m_HostPeer == null || !SteamClient.IsValid)
                {
                    return -1;
                }

                try
                {
                    long ping = m_HostPeer.Connection.QuickStatus().Ping;
                    return ping >= 0 ? ping : -1;
                }
                catch (Exception)
                {
                    return -1;
                }
            }
        }

        public LocalPingTarget LocalPingTarget
        {
            get { return m_Role == Role.Client && m_CurrentRoom != null && m_HostPeer != null ? LocalPingTarget.Host : LocalPingTarget.None; }
        }

        /// <summary>
        /// Once a second, tells the host this player's ping if it has changed enough to be worth showing.
        /// Steam already measures the round trip to the host, so nothing has to be sent to measure it.
        /// </summary>
        private void PublishPing()
        {
            if (m_CurrentRoom == null || m_HostPeer == null || UnityEngine.Time.realtimeSinceStartup < m_NextPingTime)
            {
                return;
            }

            m_NextPingTime = UnityEngine.Time.realtimeSinceStartup + PingIntervalSeconds;

            long ping = m_HostPeer.Connection.QuickStatus().Ping;
            if (ping < 0 || Math.Abs(ping - m_LastPublishedPing) < PingPublishThresholdMs)
            {
                return;
            }

            m_LastPublishedPing = ping;
            SteamPlayerProperties changed = new SteamPlayerProperties();
            changed.Ping = ping;
            SendFrame(m_HostPeer, BuildFrame(SteamMessageType.SetProperties, changed.WriteShared));
        }
    }
}
