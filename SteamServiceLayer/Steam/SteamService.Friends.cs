using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts.HostRelay;
using Steamworks;
using Steamworks.Data;

namespace RealtimeService.Scripts.SteamLayer
{
    /// <summary>
    /// Steam friends (F-57): inviting friends to the room, and joining a friend's room from Steam. Written and compiled; a
    /// second Steam account has never run it (as for the rest of this layer's client side, backlog 1.13).
    /// <list type="bullet">
    /// <item>While this game is in a room (hosting or joined), its Steam rich presence says <c>connect</c> =
    /// <c>+connect_lobby &lt;the room's lobby&gt;</c>, so friends see <b>Join Game</b> on this player in Steam's friends
    /// list. The lobby stays invisible to friends (Facepunch creates it <c>Invisible</c>, which a search by name still
    /// returns); the rich presence is what offers the join.</item>
    /// <item><see cref="OpenInviteDialog"/> opens Steam's overlay invite dialog for the lobby.</item>
    /// <item>Three ways in, one path: an invite accepted in Steam's chat (<c>GameLobbyJoinRequested_t</c>), Join Game on a
    /// friend (<c>GameRichPresenceJoinRequested_t</c> with the connect string), and the game started by either (Steam puts
    /// <c>+connect_lobby &lt;id&gt;</c> on the command line). Each gives a lobby, whose room name is read from its data
    /// (<see cref="SteamService.LobbyKeyRoom"/>, asked of Steam, or read by entering the lobby for a moment when Steam does not
    /// answer), and becomes a <see cref="FriendJoinRequest"/> for the game to take. The lobby is remembered: <see
    /// cref="JoinRoom"/> with that room name enters it directly instead of searching by name.</item>
    /// </list>
    /// </summary>
    public partial class SteamService : IFriendInvites
    {
        private const string ConnectLobbyArgument = "+connect_lobby";
        private const string PresenceConnect = "connect";
        private const string PresenceStatus = "status";
        private const float FriendLobbyDataSeconds = 8f;

        private bool m_FriendEventsHooked;
        private ulong m_CommandLineLobby;
        private FriendJoinRequest m_PendingFriendJoin;
        private string m_PresenceLobby;

        // The lobby of the last friend's room resolved, used by JoinRoom for that room name
        private ulong m_FriendLobbyId;
        private string m_FriendLobbyRoom;

        public bool CanInviteFriends { get { return SteamClient.IsValid && m_HasLobby && HasJoinedRoom; } }

        public bool OpenInviteDialog()
        {
            if (!CanInviteFriends)
            {
                return false;
            }

            if (!SteamUtils.IsOverlayEnabled)
            {
                LogWarning("Steam's overlay is off for this game: the invite dialog cannot open.");
                return false;
            }

            SteamFriends.OpenGameInviteOverlay(m_Lobby.Id);
            Log("Opened Steam's invite dialog for the room's lobby " + m_Lobby.Id + ".");
            return true;
        }

        public FriendJoinRequest TakeJoinRequest()
        {
            FriendJoinRequest request = m_PendingFriendJoin;
            m_PendingFriendJoin = null;
            return request;
        }

        /// <summary>The lobby id after <see cref="ConnectLobbyArgument"/> in a command line or connect string, or 0.</summary>
        public static ulong ParseConnectLobby(string[] parts)
        {
            if (parts == null)
            {
                return 0;
            }

            for (int i = 0; i < parts.Length - 1; i++)
            {
                ulong id;
                if (string.Equals(parts[i], ConnectLobbyArgument, StringComparison.OrdinalIgnoreCase) && ulong.TryParse(parts[i + 1], out id) && id != 0)
                {
                    return id;
                }
            }

            return 0;
        }

        protected override void Awake()
        {
            base.Awake();
            try
            {
                m_CommandLineLobby = ParseConnectLobby(Environment.GetCommandLineArgs());
                if (m_CommandLineLobby != 0)
                {
                    Log("Started by Steam to join a friend's room (lobby " + m_CommandLineLobby + "): joined once Steam is ready.");
                }
            }
            catch (Exception e)
            {
                LogWarning("Could not read the command line: " + e.Message);
            }
        }

        protected override void OnDestroy()
        {
            if (m_FriendEventsHooked)
            {
                SteamFriends.OnGameLobbyJoinRequested -= OnGameLobbyJoinRequested;
                SteamFriends.OnGameRichPresenceJoinRequested -= OnGameRichPresenceJoinRequested;
                m_FriendEventsHooked = false;
            }

            if (m_PresenceLobby != null && SteamClient.IsValid)
            {
                SteamFriends.ClearRichPresence();
                m_PresenceLobby = null;
            }

            base.OnDestroy();
        }

        // From Update
        private void ServiceFriends()
        {
            if (!SteamClient.IsValid)
            {
                return;
            }

            if (!m_FriendEventsHooked)
            {
                SteamFriends.OnGameLobbyJoinRequested += OnGameLobbyJoinRequested;
                SteamFriends.OnGameRichPresenceJoinRequested += OnGameRichPresenceJoinRequested;
                m_FriendEventsHooked = true;
            }

            if (m_CommandLineLobby != 0 && IsConnected)
            {
                ulong lobby = m_CommandLineLobby;
                m_CommandLineLobby = 0;
                ResolveFriendLobby(lobby, 0, "launch").Forget();
            }

            UpdatePresence();
        }

        // The rich presence follows the room: Join Game for friends while in one, nothing while in none
        private void UpdatePresence()
        {
            string wanted = HasJoinedRoom && m_HasLobby ? m_Lobby.Id.Value.ToString() : null;
            if (wanted == m_PresenceLobby)
            {
                return;
            }

            if (wanted != null)
            {
                SteamFriends.SetRichPresence(PresenceConnect, ConnectLobbyArgument + " " + wanted);
                SteamFriends.SetRichPresence(PresenceStatus, "Playing together");
                Log("Friends can join through Steam (rich presence connect to lobby " + wanted + ").");
            }
            else
            {
                SteamFriends.ClearRichPresence();
                Log("Friends can no longer join through Steam (no room).");
            }

            m_PresenceLobby = wanted;
        }

        // Steam's callbacks: run from Update, like the connections' (Post)

        private void OnGameLobbyJoinRequested(Lobby lobby, SteamId friend)
        {
            ulong lobbyId = lobby.Id.Value;
            ulong friendId = friend.Value;
            Post(() => ResolveFriendLobby(lobbyId, friendId, "invite").Forget());
        }

        private void OnGameRichPresenceJoinRequested(Friend friend, string connect)
        {
            ulong friendId = friend.Id.Value;
            ulong lobbyId = ParseConnectLobby((connect ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            Post(() =>
            {
                if (lobbyId == 0)
                {
                    LogWarning("A friend's Join Game did not name a room (connect string '" + connect + "').");
                    m_PendingFriendJoin = new FriendJoinRequest { FriendName = FriendName(friendId), Source = "join", Error = "Steam did not say which room to join." };
                    return;
                }

                ResolveFriendLobby(lobbyId, friendId, "join").Forget();
            });
        }

        /// <summary>
        /// Test aid: a friend's request for this lobby, as Steam would make it. <paramref name="allowOwnAccount"/>: a room of
        /// this Steam account is not refused here (two copies of the game on one machine share one account), so the rest of the
        /// path runs until the join itself refuses it.
        /// </summary>
        public void RequestFriendJoin(ulong lobbyId, string source, bool allowOwnAccount = false)
        {
            ResolveFriendLobby(lobbyId, 0, string.IsNullOrEmpty(source) ? "test" : source, allowOwnAccount).Forget();
        }

        /// <summary>The lobby of this game's room now, or 0 (for the test aid and the control tools).</summary>
        public ulong CurrentLobbyId { get { return m_HasLobby ? m_Lobby.Id.Value : 0; } }

        /// <summary>What the rich presence's connect says now (null: none set by this layer).</summary>
        public string PresenceConnectValue { get { return m_PresenceLobby != null ? SteamFriends.GetRichPresence(PresenceConnect) : null; } }

        private static string FriendName(ulong friendId)
        {
            if (friendId == 0 || !SteamClient.IsValid)
            {
                return "";
            }

            try
            {
                return new Friend(friendId).Name ?? "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        private async UniTaskVoid ResolveFriendLobby(ulong lobbyId, ulong friendId, string source, bool allowOwnAccount = false)
        {
            string friendName = FriendName(friendId);
            Log("A friend's request to join (" + source + (friendName.Length > 0 ? ", from " + friendName : "") + "): lobby " + lobbyId + ".");
            FriendJoinRequest request = new FriendJoinRequest { FriendName = friendName, Source = source };
            try
            {
                if (!SteamClient.IsValid)
                {
                    request.Error = "Steam is not running.";
                    return;
                }

                if (HasJoinedRoom && m_HasLobby && m_Lobby.Id.Value == lobbyId)
                {
                    Log("Already in that room.");
                    request = null;
                    return;
                }

                Lobby lobby = new Lobby(lobbyId);
                string room = lobby.GetData(LobbyKeyRoom);
                if (string.IsNullOrEmpty(room) && lobby.Refresh())
                {
                    float until = UnityEngine.Time.realtimeSinceStartup + FriendLobbyDataSeconds;
                    while (string.IsNullOrEmpty(room = lobby.GetData(LobbyKeyRoom)) && UnityEngine.Time.realtimeSinceStartup < until)
                    {
                        await UniTask.Yield();
                    }
                }

                string host = lobby.GetData(LobbyKeyHost);
                string protocol = lobby.GetData(LobbyKeyProtocol);
                if (string.IsNullOrEmpty(room) && !HasJoinedRoom)
                {
                    // Steam may not give a lobby's data to someone outside it: read it from inside, for a moment
                    Log("Steam gave no data for lobby " + lobbyId + ": entering it to read the room's name.");
                    Task<RoomEnter> enter = lobby.Join();
                    bool answered = await WaitWhile(() => !enter.IsCompleted);
                    if (answered && !enter.IsFaulted && !enter.IsCanceled && enter.Result == RoomEnter.Success)
                    {
                        room = lobby.GetData(LobbyKeyRoom);
                        host = lobby.GetData(LobbyKeyHost);
                        protocol = lobby.GetData(LobbyKeyProtocol);
                        if (!m_HasLobby || m_Lobby.Id.Value != lobbyId)
                        {
                            lobby.Leave(); // entered by JoinRoom meanwhile: kept
                        }
                    }
                }

                if (string.IsNullOrEmpty(room))
                {
                    request.Error = "The friend's room could not be found: it may have closed.";
                    return;
                }

                if (host == LocalUserID && !allowOwnAccount)
                {
                    request.Error = "That room is hosted by this Steam account. A second player needs their own Steam account.";
                    return;
                }

                if (protocol != RelayWire.ProtocolVersion.ToString())
                {
                    request.Error = "The friend's room runs a different version of the mod. Everyone needs the same version.";
                    return;
                }

                m_FriendLobbyId = lobbyId;
                m_FriendLobbyRoom = room;
                request.RoomName = room;
                Log("The friend's room is '" + room + "' (lobby " + lobbyId + ").");
            }
            catch (Exception e)
            {
                if (request != null)
                {
                    request.Error = "Could not find the friend's room: " + e.Message;
                }
            }
            finally
            {
                if (request != null)
                {
                    if (request.Error != null)
                    {
                        LogWarning("A friend's request to join failed: " + request.Error);
                    }

                    m_PendingFriendJoin = request; // the latest wins
                }
            }
        }

        /// <summary>
        /// The lobby a friend's request resolved, when <paramref name="roomName"/> is its room's name: <see cref="JoinRoom"/> enters
        /// it directly, so a friend's room is joined even if a search by name would not return it. Taken once.
        /// </summary>
        private bool TakeFriendLobby(string roomName, out Lobby lobby)
        {
            lobby = default(Lobby);
            if (m_FriendLobbyId == 0 || m_FriendLobbyRoom != roomName)
            {
                return false;
            }

            lobby = new Lobby(m_FriendLobbyId);
            m_FriendLobbyId = 0;
            m_FriendLobbyRoom = null;
            return true;
        }
    }
}
