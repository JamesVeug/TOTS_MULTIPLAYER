using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Steamworks;
using Steamworks.Data;
using RealtimeService.Scripts.HostRelay;

namespace RealtimeService.Scripts.SteamLayer
{
    /// <summary>
    /// BACKLOG 5.9 part 3 on Steam (written, never run, like the rest of this layer). Steam has no regions. A public room's
    /// lobby carries <see cref="LobbyKeyPublic"/> = "1" and its listing's values under <see cref="LobbyKeyListingPrefix"/>; a
    /// player browsing asks Steam's lobby search for those every <see cref="BrowseRefreshSeconds"/> (worldwide, as the search
    /// by name does). A private room's lobby is still found by its name.
    /// </summary>
    public partial class SteamService : IRoomBrowser
    {
        private const string LobbyKeyPublic = "tots_mp_public";
        private const string LobbyKeyListingPrefix = "tots_mp_l_";
        private const float BrowseRefreshSeconds = 5f;

        private HostedRoomListing m_HostedListing = new HostedRoomListing();
        private bool m_Browsing;
        private bool m_BrowseRequestRunning;
        private float m_NextBrowseAt;
        private List<RoomListing> m_Listed = new List<RoomListing>();
        private DateTime m_ListUpdatedUtc = DateTime.MinValue;

        public bool IsBrowsing { get { return m_Browsing && IsConnected && !HasJoinedRoom; } }

        public DateTime ListUpdatedUtc { get { return m_ListUpdatedUtc; } }

        public bool? CurrentRoomListed { get { return m_HasLobby ? m_Lobby.GetData(LobbyKeyPublic) == "1" : (bool?)null; } }

        public List<RoomListing> GetListedRooms()
        {
            if (!IsBrowsing)
            {
                return new List<RoomListing>();
            }

            return m_Listed.Select(r => new RoomListing
            {
                Name = r.Name,
                PlayerCount = r.PlayerCount,
                MaxPlayers = r.MaxPlayers,
                IsOpen = r.IsOpen,
                Properties = new Dictionary<string, string>(r.Properties),
            }).ToList();
        }

        public UniTask<Result> StartBrowsing()
        {
            if (!IsConnected)
            {
                return UniTask.FromResult(Result.Failure(-1, "Not connected to Steam."));
            }

            if (HasJoinedRoom)
            {
                return UniTask.FromResult(Result.Failure(-1, "In a room: the room list is for players in none."));
            }

            if (!m_Browsing)
            {
                m_Browsing = true;
                m_NextBrowseAt = 0f;
                m_Listed.Clear();
                Log("Browsing the public rooms.");
            }

            return UniTask.FromResult(Result.Success);
        }

        public void StopBrowsing()
        {
            m_Browsing = false;
            m_Listed.Clear();
        }

        public void SetHostedRoomListing(HostedRoomListing listing)
        {
            m_HostedListing = listing != null ? listing.Copy() : new HostedRoomListing();
            if (m_HasLobby && IsHostRole)
            {
                ApplyHostedListing(m_Lobby);
            }
        }

        // The listing into the hosted room's lobby data (at its creation, and at every change)
        private void ApplyHostedListing(Lobby lobby)
        {
            lobby.SetData(LobbyKeyPublic, m_HostedListing.Public ? "1" : "0");
            foreach (KeyValuePair<string, string> pair in m_HostedListing.Properties)
            {
                lobby.SetData(LobbyKeyListingPrefix + pair.Key, pair.Value ?? "");
            }
        }

        // From Update
        private void ServiceBrowsing()
        {
            if (!m_Browsing || m_BrowseRequestRunning)
            {
                return;
            }

            if (!IsConnected || HasJoinedRoom)
            {
                m_Browsing = false;
                m_Listed.Clear();
                return;
            }

            if (UnityEngine.Time.realtimeSinceStartup < m_NextBrowseAt)
            {
                return;
            }

            m_BrowseRequestRunning = true;
            RefreshListedRooms().Forget();
        }

        private async UniTaskVoid RefreshListedRooms()
        {
            try
            {
                Task<Lobby[]> request = SteamMatchmaking.LobbyList
                    .WithKeyValue(LobbyKeyPublic, "1")
                    .FilterDistanceWorldwide()
                    .WithMaxResults(50)
                    .RequestAsync();
                bool answered = await WaitWhile(() => !request.IsCompleted);
                if (!answered || request.IsFaulted || request.IsCanceled || !m_Browsing)
                {
                    return;
                }

                string protocol = RelayWire.ProtocolVersion.ToString();
                string localUserID = LocalUserID;
                List<RoomListing> listed = new List<RoomListing>();
                foreach (Lobby lobby in request.Result ?? new Lobby[0])
                {
                    string name = lobby.GetData(LobbyKeyRoom);
                    if (string.IsNullOrEmpty(name) || lobby.GetData(LobbyKeyHost) == localUserID || lobby.GetData(LobbyKeyProtocol) != protocol)
                    {
                        continue;
                    }

                    RoomListing listing = new RoomListing
                    {
                        Name = name,
                        PlayerCount = lobby.MemberCount,
                        MaxPlayers = lobby.MaxMembers,
                        IsOpen = true,
                    };

                    foreach (KeyValuePair<string, string> pair in lobby.Data)
                    {
                        if (pair.Key != null && pair.Key.StartsWith(LobbyKeyListingPrefix, StringComparison.Ordinal))
                        {
                            listing.Properties[pair.Key.Substring(LobbyKeyListingPrefix.Length)] = pair.Value ?? "";
                        }
                    }

                    listed.Add(listing);
                }

                m_Listed = listed;
                m_ListUpdatedUtc = DateTime.UtcNow;
            }
            catch (Exception e)
            {
                LogWarning("Could not list the public rooms: " + e.Message);
            }
            finally
            {
                m_BrowseRequestRunning = false;
                m_NextBrowseAt = UnityEngine.Time.realtimeSinceStartup + BrowseRefreshSeconds;
            }
        }
    }
}
