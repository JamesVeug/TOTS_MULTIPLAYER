using System;
using System.Collections.Generic;
using System.IO;
using RealtimeService.Service;
using Steamworks;
using Steamworks.Data;

// UnityEngine is not imported here: its type names would clash with the Steam wrapper's.

namespace RealtimeService.Scripts.SteamLayer
{
    /// <summary>
    /// IRealtimeLayer over Steam, using the Facepunch.Steamworks wrapper the game ships and initialises.
    ///
    /// A room is a Steam lobby plus one relayed connection from every client to the host:
    /// - The lobby only makes the room findable. Its data holds the room name and the host's Steam ID.
    /// - The connections carry everything else. The host hands out actor IDs, tells everyone who is in
    ///   the room, and forwards packets that one client sends to another.
    ///
    /// Split over several files: Rooms (connect, create, join, leave), Host and Client (what each side
    /// does with what arrives), Packets (game packets and the bytes on the wire).
    /// </summary>
    public partial class SteamService : UnityEngine.MonoBehaviour, IRealtimeLayer
    {
        private static int TOTAL_SERVICES = 0;

        private enum Role
        {
            None,
            Host,
            Client
        }

        /// <summary>One Steam connection: on the host one per client, on a client the one to the host.</summary>
        private sealed class Peer
        {
            public Connection Connection;
            public SteamId SteamId;

            /// <summary>Host only: null until the client's Hello has been accepted.</summary>
            public SteamPlayer Player;

            /// <summary>Host only: when a client that has not said Hello is given up on.</summary>
            public float HelloDeadline;

            /// <summary>Messages Steam has not taken yet, oldest first.</summary>
            public readonly Queue<byte[]> Outbox = new Queue<byte[]>();

            /// <summary>The pieces received so far of a frame that came in more than one message.</summary>
            public MemoryStream Partial;
        }

        public int InstanceID { get { return m_InstanceID; } }

        /// <summary>
        /// There is no server to connect to: "connected" means Steam is running and ConnectToServer was called.
        /// </summary>
        public bool IsConnected { get { return m_Connected && SteamClient.IsValid; } }

        public bool LocalPlayerIsHost { get { return m_CurrentRoom != null && m_Role == Role.Host; } }
        public int LocalPlayerActorID { get { return m_CurrentRoom != null && m_LocalPlayer != null ? m_LocalPlayer.ActorID : -1; } }
        public bool HasJoinedRoom { get { return m_CurrentRoom != null; } }
        public List<IPlayer> ActivePlayers { get { return m_ActivePlayers; } }
        public IRoom CurrentRoom { get { return m_CurrentRoom; } }

        private readonly List<IRealtimePacketListener> m_ReceivePacketListeners = new List<IRealtimePacketListener>();
        private readonly List<IPlayerChangedListener> m_PlayerChangedListeners = new List<IPlayerChangedListener>();
        private readonly List<IRealtimeConnectionChangedListener> m_ConnectionChangedListeners = new List<IRealtimeConnectionChangedListener>();
        private readonly List<IRealtimeObjectUpdateListener> m_ObjectsUpdatedChangedListeners = new List<IRealtimeObjectUpdateListener>();
        private readonly List<IRoomChangedListener> m_RoomChangedListeners = new List<IRoomChangedListener>();

        private int m_InstanceID;
        private RealtimeConfig m_Config;
        private bool m_Connected;
        private Role m_Role = Role.None;

        private SteamRoom m_CurrentRoom;
        private readonly List<IPlayer> m_ActivePlayers = new List<IPlayer>();
        // Unique ID -> player, including players who have left this room
        private readonly Dictionary<int, IPlayer> m_AllPlayers = new Dictionary<int, IPlayer>();
        private SteamPlayer m_LocalPlayer;
        private SteamPlayer m_HostPlayer;

        // The local player's name and colour, kept for the next room
        private readonly SteamPlayerProperties m_LocalProperties = new SteamPlayerProperties();

        private void Awake()
        {
            m_InstanceID = ++TOTAL_SERVICES;
        }

        // Steam reports connections opening and closing from the wrapper's own callback loop. Those
        // reports are queued and run from Update, after the messages that arrived before them, so that
        // everything this layer does happens on Unity's main thread and in a known order.
        private readonly object m_CallbackLock = new object();
        private readonly List<Action> m_PendingCallbacks = new List<Action>();
        private readonly List<Action> m_RunningCallbacks = new List<Action>();

        private void Post(Action callback)
        {
            lock (m_CallbackLock)
            {
                m_PendingCallbacks.Add(callback);
            }
        }

        private void RunPendingCallbacks()
        {
            lock (m_CallbackLock)
            {
                if (m_PendingCallbacks.Count == 0)
                {
                    return;
                }

                m_RunningCallbacks.AddRange(m_PendingCallbacks);
                m_PendingCallbacks.Clear();
            }

            for (int i = 0; i < m_RunningCallbacks.Count; i++)
            {
                try
                {
                    m_RunningCallbacks[i]();
                }
                catch (Exception e)
                {
                    LogError("Error in a Steam connection callback: " + e);
                }
            }
            m_RunningCallbacks.Clear();
        }

        private void Update()
        {
            if (m_Role != Role.None && SteamClient.IsValid)
            {
                try
                {
                    // Runs HostOnMessage / ClientOnMessage for everything that has arrived
                    if (m_Role == Role.Host)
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
                catch (Exception e)
                {
                    LogError("Error while receiving from Steam: " + e);
                }
            }

            // Also when not in a room: late reports from a room that was left must not pile up
            RunPendingCallbacks();
            ServiceBrowsing(); // 5.9 part 3, SteamService.Browsing.cs

            if (m_Role == Role.None || !SteamClient.IsValid)
            {
                return;
            }

            DeliverLocalPackets();
            FlushOutboxes();

            if (m_Role == Role.Host)
            {
                DropSilentPeers();
            }
            else if (m_Role == Role.Client)
            {
                PublishPing();
            }
        }

        private void OnDestroy()
        {
            if (m_Role == Role.None)
            {
                return;
            }

            try
            {
                CloseRoomTransport();
            }
            catch (Exception e)
            {
                LogWarning("Error while closing the Steam room: " + e.Message);
            }
        }

        public void SetConfig(RealtimeConfig config)
        {
            m_Config = config;
        }

        public IPlayer GetLocalPlayer()
        {
            return m_LocalPlayer;
        }

        public IPlayer GetHostPlayer()
        {
            return m_HostPlayer;
        }

        public IPlayer GetPlayerByActorID(int actorID)
        {
            for (int i = 0; i < m_ActivePlayers.Count; i++)
            {
                if (m_ActivePlayers[i].ActorID == actorID)
                {
                    return m_ActivePlayers[i];
                }
            }

            return null;
        }

        public IPlayer GetPlayerByUniqueID(int playerUniqueID)
        {
            IPlayer player;
            m_AllPlayers.TryGetValue(playerUniqueID, out player);
            return player;
        }

        /// <summary>
        /// Sets the local player's name and colour. In a room the change goes through the host,
        /// who tells everyone (this player included).
        /// </summary>
        public void SetLocalPlayerDetails(IRealtimePlayerProperties properties)
        {
            if (properties == null)
            {
                return;
            }

            m_LocalProperties.CopySharedFrom(properties);

            if (m_CurrentRoom == null || m_LocalPlayer == null)
            {
                return;
            }

            SteamPlayerProperties changed = new SteamPlayerProperties();
            changed.CopySharedFrom(properties);
            if (!changed.HasAnyShared)
            {
                return;
            }

            if (m_Role == Role.Host)
            {
                ApplyPlayerProperties(m_LocalPlayer, changed);
            }
            else
            {
                SendFrame(m_HostPeer, BuildFrame(SteamMessageType.SetProperties, changed.WriteShared));
            }
        }

        /// <summary>Host only: change the player limit or stop more players from joining.</summary>
        public void SetRoomProperties(IRealtimeRoomProperties properties)
        {
            if (m_CurrentRoom == null)
            {
                LogError("No current room to set properties for.");
                return;
            }

            if (m_Role != Role.Host)
            {
                LogWarning("Only the host can change a Steam room's properties.");
                return;
            }

            if (properties == null)
            {
                return;
            }

            SteamRoomProperties changed = new SteamRoomProperties();
            if (properties.HasMaxPlayers)
            {
                changed.MaxPlayers = ClampMaxPlayers(properties.MaxPlayers);
            }
            if (properties.HasIsOpen)
            {
                changed.IsOpen = properties.IsOpen;
            }

            if (!changed.HasMaxPlayers && !changed.HasIsOpen)
            {
                LogWarning("A Steam room only has a player limit and an open/closed state to change.");
                return;
            }

            ApplyRoomProperties(changed);

            if (m_HasLobby && SteamClient.IsValid)
            {
                if (changed.HasMaxPlayers)
                {
                    m_Lobby.MaxMembers = changed.MaxPlayers;
                }
                if (changed.HasIsOpen)
                {
                    m_Lobby.SetJoinable(changed.IsOpen);
                }
            }

            BroadcastFrame(BuildFrame(SteamMessageType.RoomProperties, writer => WriteRoomProperties(writer, changed)), null);
            NotifyRoomPropertiesChanged(changed);
        }

        private void ApplyRoomProperties(SteamRoomProperties changed)
        {
            SteamRoomProperties room = m_CurrentRoom.SteamProperties;
            if (changed.HasMaxPlayers)
            {
                room.MaxPlayers = changed.MaxPlayers;
            }
            if (changed.HasIsOpen)
            {
                room.IsOpen = changed.IsOpen;
            }
        }

        private int ClampMaxPlayers(int maxPlayers)
        {
            // 250 is the most members a Steam lobby can have
            if (maxPlayers < 1)
            {
                return 1;
            }

            return maxPlayers > 250 ? 250 : maxPlayers;
        }

        private SteamPlayer FindActivePlayer(int actorID)
        {
            return GetPlayerByActorID(actorID) as SteamPlayer;
        }

        private void AddPlayer(SteamPlayer player)
        {
            m_AllPlayers[player.UniqueID] = player;
            m_ActivePlayers.Add(player);
            m_ActivePlayers.Sort((a, b) => a.ActorID - b.ActorID);

            if (player.IsLocal)
            {
                m_LocalPlayer = player;
            }
            if (player.IsHost)
            {
                m_HostPlayer = player;
            }
        }

        #region Listeners

        public void AddOnReceivePacketListener(IRealtimePacketListener listener)
        {
            if (listener != null && !m_ReceivePacketListeners.Contains(listener))
            {
                m_ReceivePacketListeners.Add(listener);
            }
        }

        public void RemoveOnReceivePacketListener(IRealtimePacketListener listener)
        {
            m_ReceivePacketListeners.Remove(listener);
        }

        public void AddOnPlayerChangedListener(IPlayerChangedListener listener)
        {
            if (listener != null && !m_PlayerChangedListeners.Contains(listener))
            {
                m_PlayerChangedListeners.Add(listener);
            }
        }

        public void RemoveOnPlayerChangedListener(IPlayerChangedListener listener)
        {
            m_PlayerChangedListeners.Remove(listener);
        }

        public void AddOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
        {
            if (listener != null && !m_ConnectionChangedListeners.Contains(listener))
            {
                m_ConnectionChangedListeners.Add(listener);
            }
        }

        public void RemoveOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
        {
            m_ConnectionChangedListeners.Remove(listener);
        }

        /// <summary>Kept for the interface. Like the Photon layer, this layer never raises network-object changes.</summary>
        public void AddOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
        {
            if (listener != null && !m_ObjectsUpdatedChangedListeners.Contains(listener))
            {
                m_ObjectsUpdatedChangedListeners.Add(listener);
            }
        }

        public void RemoveOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
        {
            m_ObjectsUpdatedChangedListeners.Remove(listener);
        }

        public void AddOnRoomChangedListener(IRoomChangedListener listener)
        {
            if (listener != null && !m_RoomChangedListeners.Contains(listener))
            {
                m_RoomChangedListeners.Add(listener);
            }
        }

        public void RemoveOnRoomChangedListener(IRoomChangedListener listener)
        {
            m_RoomChangedListeners.Remove(listener);
        }

        // Listeners are walked by index: one of them may add or remove a listener while being called.

        private void NotifyConnectionChanged(ConnectionResult result)
        {
            for (int i = 0; i < m_ConnectionChangedListeners.Count; i++)
            {
                m_ConnectionChangedListeners[i].OnConnectionChanged(result);
            }
        }

        private void NotifyRoomStatusChanged(RoomChangeType change)
        {
            for (int i = 0; i < m_RoomChangedListeners.Count; i++)
            {
                m_RoomChangedListeners[i].OnRoomStatusChanged(m_CurrentRoom, change);
            }
        }

        private void NotifyRoomPropertiesChanged(SteamRoomProperties changed)
        {
            for (int i = 0; i < m_RoomChangedListeners.Count; i++)
            {
                m_RoomChangedListeners[i].OnRoomPropertiesChanged(m_CurrentRoom, changed);
            }
        }

        private void NotifyPlayerListChanged()
        {
            for (int i = 0; i < m_PlayerChangedListeners.Count; i++)
            {
                m_PlayerChangedListeners[i].OnPlayerListChanged(m_ActivePlayers);
            }
        }

        private void NotifyPlayerStatusChanged(IPlayer player, PlayerChangeType change)
        {
            for (int i = 0; i < m_PlayerChangedListeners.Count; i++)
            {
                m_PlayerChangedListeners[i].OnPlayerStatusChanged(player, change);
            }
        }

        private void NotifyPlayerPropertiesChanged(IPlayer player, IRealtimePlayerProperties changed)
        {
            for (int i = 0; i < m_PlayerChangedListeners.Count; i++)
            {
                m_PlayerChangedListeners[i].OnPlayerPropertiesChanged(player, changed);
            }
        }

        #endregion

        public void Log(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            UnityEngine.Debug.Log("[SteamService][" + m_InstanceID + "] " + message, this);
        }

        public void LogWarning(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            UnityEngine.Debug.LogWarning("[SteamService][" + m_InstanceID + "] " + message, this);
        }

        public void LogError(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            UnityEngine.Debug.LogError("[SteamService][" + m_InstanceID + "] " + message, this);
        }
    }
}
