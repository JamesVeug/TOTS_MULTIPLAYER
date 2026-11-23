using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using RealtimeService.Service;
using Steamworks;
using Steamworks.Data;

namespace RealtimeService.Scripts.SteamLayer
{
    public partial class SteamService
    {
        // Result.ErrorCode values this layer reports. A failure that a retry cannot cure (no such room, the name is taken,
        // no Steam) is a Result.PermanentFailure, which RealtimeConnectionController does not retry.
        public const int ErrorRoomNotFound = 1;
        public const int ErrorRoomNameTaken = 2;
        public const int ErrorJoinRefused = 3;
        public const int ErrorTimedOut = 4;

        // Lobby data. The lobby exists so that a room can be found by name, and a public one in a room list (5.9 part 3,
        // SteamService.Browsing.cs); nothing else is kept in it.
        private const string LobbyKeyRoom = "tots_mp_room";
        private const string LobbyKeyHost = "tots_mp_host";
        private const string LobbyKeyProtocol = "tots_mp_protocol";

        // How long an operation waits for Steam before it is reported as failed
        private const float OperationTimeoutSeconds = 30f;

        private Lobby m_Lobby;
        private bool m_HasLobby;

        // True while a create or join is running, so that a second one cannot start on top of it
        private bool m_RoomOperationRunning;

        // Client: the join that is waiting for the host's answer
        private bool m_Joining;
        private bool m_JoinFinished;
        private Result m_JoinResult;

        private sealed class LobbySearch
        {
            public Result Result;
            public readonly List<Lobby> Lobbies = new List<Lobby>();
            public bool FoundOtherVersion;
            public bool FoundOwnRoom;
        }

        /// <summary>
        /// Polls until isWaiting returns false. Returns false if the timeout passed first,
        /// so an answer that never comes cannot hang the caller.
        /// </summary>
        private static async UniTask<bool> WaitWhile(Func<bool> isWaiting)
        {
            float deadline = UnityEngine.Time.realtimeSinceStartup + OperationTimeoutSeconds;
            while (isWaiting())
            {
                if (UnityEngine.Time.realtimeSinceStartup > deadline)
                {
                    return false;
                }

                // Unscaled: a paused game (time scale 0) must not stall a join
                await UniTask.Delay(100, true);
            }

            return true;
        }

        private static Result TimedOut(string operation)
        {
            return Result.Failure(ErrorTimedOut, "Timed out after " + OperationTimeoutSeconds + " seconds waiting for Steam to answer: " + operation);
        }

        /// <summary>
        /// Steam has no server of ours to connect to. This waits for the game to finish starting Steam
        /// and warms up the relay network, so that the first room does not pay for it.
        /// </summary>
        public async UniTask<Result> ConnectToServer()
        {
            if (IsConnected)
            {
                return Result.Success;
            }

            Log("Waiting for Steam.");
            bool steamReady = await WaitWhile(() => !SteamClient.IsValid);
            if (!steamReady)
            {
                Result failure = Result.PermanentFailure(-1, "Steam is not available. The Steam transport needs the game to be started through Steam.");
                LogError(failure.Message);
                return failure;
            }

            if (m_Connected)
            {
                return Result.Success; // another call got here first while this one was waiting
            }

            try
            {
                SteamNetworkingUtils.InitRelayNetworkAccess();
            }
            catch (Exception e)
            {
                // Not fatal: Steam starts the relay network by itself on the first connection
                LogWarning("Could not start the Steam relay network early: " + e.Message);
            }

            m_Connected = true;
            Log("Steam is ready. Signed in as " + SteamClient.Name + " (" + SteamClient.SteamId + ").");
            NotifyConnectionChanged(ConnectionResult.Connected());
            return Result.Success;
        }

        public UniTask<Result> Disconnect()
        {
            if (!m_Connected)
            {
                LogWarning("Not connected, nothing to disconnect from.");
                return UniTask.FromResult(Result.Success);
            }

            if (m_CurrentRoom != null)
            {
                LeaveCurrentRoom();
            }
            else if (m_Role != Role.None)
            {
                // A join that has not finished
                FinishJoin(Result.Failure(-1, "Disconnected while joining."));
                CloseRoomTransport();
            }

            m_Connected = false;
            Log("Disconnected.");
            NotifyConnectionChanged(ConnectionResult.Disconnected(ConnectionResult.Reason.ManualDisconnection, string.Empty));
            return UniTask.FromResult(Result.Success);
        }

        /// <param name="roomName">Name for the room; a random one when null or empty. Fails if the name is taken.</param>
        public async UniTask<Result> CreateRoom(string roomName = null)
        {
            Result ready = CheckReadyForRoom("create a room");
            if (!ready)
            {
                return ready;
            }

            m_RoomOperationRunning = true;
            try
            {
                Result result = await CreateRoomCore(roomName, true);
                if (!result)
                {
                    LogError("Failed to create room: " + result.Message);
                }
                return result;
            }
            finally
            {
                m_RoomOperationRunning = false;
            }
        }

        /// <summary>Steam rooms are only ever joined by name, so there is never a random room to join.</summary>
        public UniTask<Result> JoinRandomRoom()
        {
            LogWarning("Joining a random room is not supported on Steam: rooms are joined by name.");
            return UniTask.FromResult(Result.PermanentFailure(ErrorRoomNotFound, "No room to join: Steam rooms are joined by name."));
        }

        public async UniTask<Result> JoinRoom(string roomName, bool createIfNotExists = false)
        {
            if (string.IsNullOrEmpty(roomName))
            {
                return Result.Failure(-1, "No room name to join.");
            }

            if (m_CurrentRoom != null && m_CurrentRoom.Name == roomName)
            {
                // Already there
                return Result.Success;
            }

            Result ready = CheckReadyForRoom("join a room");
            if (!ready)
            {
                return ready;
            }

            m_RoomOperationRunning = true;
            try
            {
                Log("Looking for room: " + roomName);
                LobbySearch search = await FindLobbies(roomName);
                if (!search.Result)
                {
                    LogError(search.Result.Message);
                    return search.Result;
                }

                if (search.Lobbies.Count == 0)
                {
                    if (createIfNotExists && !search.FoundOtherVersion)
                    {
                        return await CreateRoomCore(roomName, false);
                    }

                    string reason;
                    if (search.FoundOtherVersion)
                    {
                        reason = "A room named '" + roomName + "' exists, but its host runs a different version of the mod.";
                    }
                    else if (search.FoundOwnRoom)
                    {
                        reason = "The only room named '" + roomName + "' is hosted by this Steam account. A second player needs their own Steam account.";
                    }
                    else
                    {
                        reason = "No room named '" + roomName + "' was found.";
                    }
                    LogError(reason);
                    return Result.PermanentFailure(ErrorRoomNotFound, reason);
                }

                // Normally one. More than one means two hosts picked the same name at the same moment.
                Result result = default(Result);
                for (int i = 0; i < search.Lobbies.Count; i++)
                {
                    result = await JoinLobby(search.Lobbies[i], roomName);
                    if (result)
                    {
                        break;
                    }
                }

                if (!result)
                {
                    LogError("[" + result.ErrorCode + "] " + result.Message);
                }
                return result;
            }
            finally
            {
                m_RoomOperationRunning = false;
            }
        }

        public UniTask<Result> LeaveRoom(bool becomeInactive = false)
        {
            if (m_CurrentRoom == null)
            {
                LogWarning("Not in a room to leave.");
                return UniTask.FromResult(Result.Failure(-1, "Not in a room to leave."));
            }

            Log("Leaving room...");
            LeaveCurrentRoom();
            return UniTask.FromResult(Result.Success);
        }

        private Result CheckReadyForRoom(string operation)
        {
            if (!IsConnected)
            {
                LogError("Cannot " + operation + ", not connected to Steam.");
                return Result.Failure(-1, "Not connected to server.");
            }

            if (m_CurrentRoom != null)
            {
                return Result.Failure(-1, "Cannot " + operation + " while in room '" + m_CurrentRoom.Name + "'. Leave it first.");
            }

            if (m_RoomOperationRunning || m_Role != Role.None)
            {
                return Result.Failure(-1, "Cannot " + operation + ": another room is still being created or joined.");
            }

            return Result.Success;
        }

        private async UniTask<Result> CreateRoomCore(string roomName, bool failIfNameTaken)
        {
            if (string.IsNullOrEmpty(roomName))
            {
                roomName = Guid.NewGuid().ToString().Substring(0, 5);
            }

            if (failIfNameTaken)
            {
                // Lobbies do not have unique names. Two rooms with one name would send joiners to either.
                LobbySearch existing = await FindLobbies(roomName);
                if (!existing.Result)
                {
                    return existing.Result;
                }

                // A room of this player's own does not count: it is one they just left, still in Steam's list
                if (existing.Lobbies.Count > 0 || existing.FoundOtherVersion)
                {
                    return Result.PermanentFailure(ErrorRoomNameTaken, "A room named '" + roomName + "' already exists.");
                }
            }

            int maxPlayers = ClampMaxPlayers(m_Config != null ? m_Config.MaxPlayers : 10);

            Log("Creating room: " + roomName);
            Task<Lobby?> create = SteamMatchmaking.CreateLobbyAsync(maxPlayers);
            bool createAnswered = await WaitWhile(() => !create.IsCompleted);
            if (!createAnswered)
            {
                return TimedOut("create lobby");
            }

            if (create.IsFaulted || create.IsCanceled || !create.Result.HasValue)
            {
                return Result.Failure(-1, "Steam could not create a lobby for the room.");
            }

            Lobby lobby = create.Result.Value;

            if (!IsConnected)
            {
                lobby.Leave();
                return Result.Failure(-1, "Disconnected while the room was being created.");
            }

            // Listen before the lobby can be found, so nobody can find a room that is not answering yet
            HostLink link = new HostLink(this);
            try
            {
                m_Socket = SteamNetworkingSockets.CreateRelaySocket(0, link);
            }
            catch (Exception e)
            {
                lobby.Leave();
                return Result.Failure(-1, "Could not open a Steam relay socket: " + e.Message);
            }

            m_HostLink = link;
            m_Lobby = lobby;
            m_HasLobby = true;
            m_Role = Role.Host;

            ClearRoomState();
            string localUserID = SteamClient.SteamId.ToString();
            SteamPlayer host = new SteamPlayer(m_NextActorID++, GetOrAssignUniqueID(localUserID), localUserID, true, true, LocalPropertiesForRoom());
            AddPlayer(host);

            SteamRoomProperties properties = new SteamRoomProperties();
            properties.Name = roomName;
            properties.MaxPlayers = maxPlayers;
            properties.PlayerCount = 1;
            properties.IsOpen = true;
            properties.IsVisible = false; // found by name only
            properties.MasterClientId = host.ActorID;
            m_CurrentRoom = new SteamRoom(roomName, m_ActivePlayers, properties);

            lobby.SetData(LobbyKeyHost, localUserID);
            lobby.SetData(LobbyKeyProtocol, SteamWire.ProtocolVersion.ToString());
            lobby.SetData(LobbyKeyRoom, roomName);
            ApplyHostedListing(lobby); // public or private, and what a room list shows (5.9 part 3)
            lobby.SetJoinable(true);

            Log("Created room: " + roomName + " (lobby " + lobby.Id + ", up to " + maxPlayers + " players)");

            NotifyRoomStatusChanged(RoomChangeType.Created);
            NotifyPlayerListChanged();
            NotifyRoomStatusChanged(RoomChangeType.Joined);
            return Result.Success;
        }

        private async UniTask<LobbySearch> FindLobbies(string roomName)
        {
            LobbySearch search = new LobbySearch();

            Task<Lobby[]> request;
            try
            {
                // Worldwide: by default Steam only returns lobbies it considers close to this player
                request = SteamMatchmaking.LobbyList
                    .WithKeyValue(LobbyKeyRoom, roomName)
                    .FilterDistanceWorldwide()
                    .WithMaxResults(10)
                    .RequestAsync();
            }
            catch (Exception e)
            {
                search.Result = Result.Failure(-1, "Could not ask Steam for the room list: " + e.Message);
                return search;
            }

            bool answered = await WaitWhile(() => !request.IsCompleted);
            if (!answered)
            {
                search.Result = TimedOut("find room " + roomName);
                return search;
            }

            if (request.IsFaulted || request.IsCanceled)
            {
                search.Result = Result.Failure(-1, "Steam could not list rooms.");
                return search;
            }

            search.Result = Result.Success;

            Lobby[] lobbies = request.Result; // null when nothing matched
            if (lobbies == null)
            {
                return search;
            }

            string protocol = SteamWire.ProtocolVersion.ToString();
            string localUserID = SteamClient.SteamId.ToString();
            for (int i = 0; i < lobbies.Length; i++)
            {
                // Checked again here: the name must match exactly
                if (lobbies[i].GetData(LobbyKeyRoom) != roomName)
                {
                    continue;
                }

                // Steam's list can still show a room for a short while after its host has left it
                if (lobbies[i].GetData(LobbyKeyHost) == localUserID)
                {
                    search.FoundOwnRoom = true;
                    continue;
                }

                if (lobbies[i].GetData(LobbyKeyProtocol) != protocol)
                {
                    search.FoundOtherVersion = true;
                    continue;
                }

                search.Lobbies.Add(lobbies[i]);
            }

            return search;
        }

        private async UniTask<Result> JoinLobby(Lobby lobby, string roomName)
        {
            Task<RoomEnter> enter = lobby.Join();
            bool enterAnswered = await WaitWhile(() => !enter.IsCompleted);
            if (!enterAnswered)
            {
                lobby.Leave();
                return TimedOut("enter lobby of room " + roomName);
            }

            if (enter.IsFaulted || enter.IsCanceled || enter.Result != RoomEnter.Success)
            {
                string answer = enter.IsFaulted || enter.IsCanceled ? "no answer" : enter.Result.ToString();
                return Result.Failure(ErrorJoinRefused, "Steam did not let this player into room '" + roomName + "': " + answer);
            }

            ulong hostId;
            if (!ulong.TryParse(lobby.GetData(LobbyKeyHost), out hostId) || hostId == 0)
            {
                lobby.Leave();
                return Result.Failure(ErrorJoinRefused, "Room '" + roomName + "' does not say who its host is.");
            }

            if (hostId == SteamClient.SteamId.Value)
            {
                lobby.Leave();
                return Result.PermanentFailure(ErrorJoinRefused, "Room '" + roomName + "' is hosted by this Steam account. A second player needs their own Steam account.");
            }

            m_Lobby = lobby;
            m_HasLobby = true;
            m_Role = Role.Client;
            m_Joining = true;
            m_JoinFinished = false;
            m_JoinResult = default(Result);

            Log("Connecting to the host of room: " + roomName);
            ClientLink link = new ClientLink(this);
            try
            {
                m_HostConnection = SteamNetworkingSockets.ConnectRelay((SteamId)hostId, 0, link);
            }
            catch (Exception e)
            {
                m_Joining = false;
                CloseRoomTransport();
                return Result.Failure(-1, "Could not open a Steam relay connection: " + e.Message);
            }

            m_ClientLink = link;
            m_HostPeer = new Peer();
            m_HostPeer.Connection = m_HostConnection.Connection;
            m_HostPeer.SteamId = hostId;

            // ClientOnConnected sends the Hello; the host's Welcome (or anything going wrong) finishes the join
            bool joinAnswered = await WaitWhile(() => !m_JoinFinished);
            m_Joining = false;

            if (!joinAnswered)
            {
                CloseRoomTransport();
                return TimedOut("join room " + roomName);
            }

            if (!m_JoinResult)
            {
                // Nothing to do if the room was already closed (Disconnect during the join)
                if (m_Role == Role.Client && m_CurrentRoom == null)
                {
                    CloseRoomTransport();
                }
                return m_JoinResult;
            }

            if (m_CurrentRoom == null)
            {
                // The Welcome arrived, and the connection dropped before this method got to run again
                return Result.Failure(ErrorJoinRefused, "Lost the connection to the host right after joining room '" + roomName + "'.");
            }

            return Result.Success;
        }

        private void FinishJoin(Result result)
        {
            if (!m_Joining || m_JoinFinished)
            {
                return;
            }

            m_JoinResult = result;
            m_JoinFinished = true;
        }

        /// <summary>The local player's name and colour as they go into a room. The name falls back to the Steam name.</summary>
        private SteamPlayerProperties LocalPropertiesForRoom()
        {
            SteamPlayerProperties properties = new SteamPlayerProperties();
            properties.CopySharedFrom(m_LocalProperties);
            if (string.IsNullOrEmpty(properties.Name))
            {
                properties.Name = SteamClient.Name;
            }

            return properties;
        }

        /// <summary>Leaves the room this player is in and tells the listeners.</summary>
        private void LeaveCurrentRoom()
        {
            CloseRoomTransport();
            ClearRoomState();
            m_CurrentRoom = null;

            Log("Left room.");
            NotifyRoomStatusChanged(RoomChangeType.Left);
        }

        /// <summary>Closes the connections and leaves the lobby. Does not touch the player list or tell anyone.</summary>
        private void CloseRoomTransport()
        {
            bool steamValid = SteamClient.IsValid;

            if (m_Role == Role.Host)
            {
                if (steamValid && m_HasLobby)
                {
                    // So that nobody finds the room while Steam is still closing the lobby
                    m_Lobby.SetJoinable(false);
                    m_Lobby.DeleteData(LobbyKeyRoom);
                }

                if (steamValid)
                {
                    foreach (Peer peer in m_Peers.Values)
                    {
                        peer.Connection.Close(true, 0, "The host left the room");
                    }
                }
                m_Peers.Clear();

                if (m_Socket != null && steamValid)
                {
                    m_Socket.Close();
                }
            }
            else if (m_Role == Role.Client)
            {
                if (m_HostConnection != null && steamValid)
                {
                    m_HostConnection.Close(true, 0, "Left the room");
                }
            }

            m_Socket = null;
            m_HostLink = null;
            m_HostConnection = null;
            m_ClientLink = null;
            m_HostPeer = null;

            if (m_HasLobby && steamValid)
            {
                m_Lobby.Leave();
            }

            m_HasLobby = false;
            m_Role = Role.None;
            m_LocalInbox.Clear();
        }

        private void ClearRoomState()
        {
            m_AllPlayers.Clear();
            m_ActivePlayers.Clear();
            m_HostPlayer = null;
            m_NextActorID = 1;
            m_NextUniqueID = 1;
            m_UserIDToUniqueID.Clear();
            m_LastPublishedPing = -1000;
        }
    }
}
