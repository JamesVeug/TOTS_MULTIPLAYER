using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts.HostRelay;
using RealtimeService.Service;
using Steamworks;
using Steamworks.Data;

namespace RealtimeService.Scripts.SteamLayer
{
    // Connecting, and creating and joining rooms through Steam lobbies. Leaving, and everything once in a room, is the
    // relay's (HostRelayService).
    public partial class SteamService
    {
        // Lobby data. The lobby exists so that a room can be found by name, and a public one in a room list (5.9 part 3,
        // SteamService.Browsing.cs); nothing else is kept in it.
        private const string LobbyKeyRoom = "tots_mp_room";
        private const string LobbyKeyHost = "tots_mp_host";
        private const string LobbyKeyProtocol = "tots_mp_protocol";

        private Lobby m_Lobby;
        private bool m_HasLobby;

        private sealed class LobbySearch
        {
            public Result Result;
            public readonly List<Lobby> Lobbies = new List<Lobby>();
            public bool FoundOtherVersion;
            public bool FoundOwnRoom;
        }

        /// <summary>
        /// Steam has no server of ours to connect to. This waits for the game to finish starting Steam and warms up the
        /// relay network, so that the first room does not pay for it.
        /// </summary>
        public override async UniTask<Result> ConnectToServer()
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

        /// <param name="roomName">Name for the room; a random one when null or empty. Fails if the name is taken.</param>
        public override async UniTask<Result> CreateRoom(string roomName = null)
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

        public override async UniTask<Result> JoinRoom(string roomName, bool createIfNotExists = false)
        {
            if (string.IsNullOrEmpty(roomName))
            {
                return Result.Failure(-1, "No room name to join.");
            }

            if (CurrentRoom != null && CurrentRoom.Name == roomName)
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
                // A friend's room (an invite or Join Game in Steam, SteamService.Friends.cs): its lobby is known, no search
                Lobby friendLobby;
                if (TakeFriendLobby(roomName, out friendLobby))
                {
                    Log("Joining a friend's room: " + roomName + " (lobby " + friendLobby.Id + ")");
                    Result viaFriend = await JoinLobby(friendLobby, roomName);
                    if (!viaFriend)
                    {
                        LogError("[" + viaFriend.ErrorCode + "] " + viaFriend.Message);
                    }
                    return viaFriend;
                }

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
                    // After a drop Steam may not list the host's room until this game is back online
                    return RetryableWhileRejoining(roomName, Result.PermanentFailure(ErrorRoomNotFound, reason));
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

            HostBeginRoom(roomName, maxPlayers);

            lobby.SetData(LobbyKeyHost, LocalUserID);
            lobby.SetData(LobbyKeyProtocol, RelayWire.ProtocolVersion.ToString());
            lobby.SetData(LobbyKeyRoom, roomName);
            ApplyHostedListing(lobby); // public or private, and what a room list shows (5.9 part 3)
            lobby.SetJoinable(true);

            Log("Created room: " + roomName + " (lobby " + lobby.Id + ", up to " + maxPlayers + " players)");

            HostRoomReady();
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

            string protocol = RelayWire.ProtocolVersion.ToString();
            string localUserID = LocalUserID;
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

            Log("Connecting to the host of room: " + roomName);
            ClientLink link = new ClientLink(this);
            try
            {
                m_HostConnection = SteamNetworkingSockets.ConnectRelay((SteamId)hostId, 0, link);
            }
            catch (Exception e)
            {
                CloseRoomTransport(); // leaves the lobby
                return Result.Failure(-1, "Could not open a Steam relay connection: " + e.Message);
            }

            m_ClientLink = link;
            Connection connection = m_HostConnection.Connection;
            ClientBeginJoin(connection.Id, connection, "the host (Steam user " + hostId + ")");

            // ClientOnConnected sends the Hello; the host's Welcome (or anything going wrong) finishes the join
            return await ClientAwaitWelcome(roomName);
        }
    }
}
