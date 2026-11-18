using System;
using RealtimeService.Events;
using TotS;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Keeps the remote hobbits in line with the room.
/// The rule: while a world is loaded, every other player in the room has exactly one hobbit, and nobody else has one.
/// </summary>
public partial class NetworkPlayerSaveDataManager
{
    // True once this system has been read for the loaded world (so the local player exists);
    // false again when that world goes away. Network events are ignored in between.
    private bool m_WorldReady;

    private void OnNetworkPlayerEvent(PlayerStatusNetworkEvent obj)
    {
        Debug.Log("Player " + obj.Player.Name + " " + obj.PlayerEventType);
        SyncRemotePlayersWithRoom();
    }

    private void OnNetworkPlayerListEvent(PlayerListChangedNetworkEvent obj)
    {
        // Raised when we join a room (the list of everyone already there) and when we disconnect (empty list).
        // Players who were in the room before us never produce a Joined event.
        SyncRemotePlayersWithRoom();
    }

    private void OnRoomStatusEvent(RoomStatusChangedNetworkEvent obj)
    {
        // Leaving a room with the world still loaded (multiplayer_leave) raises no player events.
        // Both transports have forgotten the room by now, so nobody counts as in it: every remote hobbit goes.
        if (obj.StatusEventType == RoomStatusChangedNetworkEvent.EventType.Left)
        {
            SyncRemotePlayersWithRoom();
        }
    }

    /// <summary>
    /// Removes the hobbit and record of every stored player who is not in the room,
    /// and creates a record and hobbit for every other player who is.
    /// Safe to call at any time and any number of times.
    /// </summary>
    private void SyncRemotePlayersWithRoom()
    {
        if (!m_WorldReady || !PlayerManager.Exists)
        {
            // No world loaded (main menu) or still loading: there is nowhere to put a hobbit yet.
            // The read that finishes the load calls this again.
            return;
        }

        try
        {
            Player localHobbit = PlayerManager.Instance.ActivePlayer;
            for (int i = AllPlayerData.Count - 1; i >= 0; i--)
            {
                NetworkPlayerData data = AllPlayerData[i];
                if (IsLocalUser(data.UserID) || IsInRoom(data.UserID))
                {
                    continue;
                }

                if (data.Player != null && data.Player == localHobbit)
                {
                    // The local player's record, filed under the user ID of a room we have since left
                    continue;
                }

                Debug.Log("Player " + data.UserID + " is not in the room. Removing their hobbit");
                DestroyRemoteHobbit(data, immediate: false);
                AllPlayerData.RemoveAt(i);
            }

            RealtimeService.PlayerManager networkPlayers = RealtimeService.PlayerManager.Instance;
            if (networkPlayers == null || LocalUserID == null)
            {
                return; // not in a room
            }

            foreach (RealtimeService.Player networkPlayer in networkPlayers.Players)
            {
                if (networkPlayer.IsLocal || IsLocalUser(networkPlayer.UserID))
                {
                    continue;
                }

                EnsureRemotePlayer(networkPlayer);
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    /// <summary>The hobbit this mod created for another player, if they have one here now.</summary>
    public bool TryGetRemoteHobbit(string userID, out Player hobbit)
    {
        hobbit = null;
        if (string.IsNullOrEmpty(userID) || IsLocalUser(userID))
        {
            return false;
        }

        NetworkPlayerData data = GetPlayerData(userID);
        if (data?.Player == null || data.Player.GetComponent<RemotePlayer>() == null)
        {
            return false;
        }

        hobbit = data.Player;
        return true;
    }

    /// <summary>Makes sure a player who is in the room has a record and a hobbit.</summary>
    private void EnsureRemotePlayer(RealtimeService.Player networkPlayer)
    {
        NetworkPlayerData data = GetPlayerData(networkPlayer.UserID);
        if (data == null)
        {
            Debug.Log("Player " + networkPlayer.Name + " doesn't have data yet. So creating it. Might be their first time joining the server!");
            data = new NetworkPlayerData();
            data.UserID = networkPlayer.UserID;
            AllPlayerData.Add(data);
        }

        if (data.Player != null)
        {
            return; // already has a hobbit
        }

        if (data.PlayerData == null)
        {
            data.PlayerData = new PlayerManager.PlayerData();
            data.PlayerData.PlayerName = new PlayerName()
            {
                FirstName = new Name(networkPlayer.Name, PlayerNameAssignedType.Manual),
                LastName = new Name("", PlayerNameAssignedType.Manual)
            };
        }

        data.PlayerName = data.PlayerData.PlayerName;
        data.Player = CreateRemotePlayer(networkPlayer.UserID, networkPlayer);
    }

    /// <summary>
    /// Destroys the hobbit of a stored player, if it is one this mod created.
    /// The RemotePlayer component is the proof: the game's own hobbit never has it and is never destroyed here.
    /// </summary>
    private static void DestroyRemoteHobbit(NetworkPlayerData data, bool immediate)
    {
        Player hobbit = data.Player;
        data.Player = null;
        if (hobbit == null || hobbit.GetComponent<RemotePlayer>() == null)
        {
            return;
        }

        // The game's weather may be following this hobbit (BUG-56)
        UniStormSystem_Patches.BeforeRemoteHobbitDestroyed(hobbit.transform);

        if (immediate)
        {
            DestroyImmediate(hobbit.gameObject);
        }
        else
        {
            Destroy(hobbit.gameObject);
        }
    }

    /// <summary>
    /// The world is unloading: take down every remote hobbit and forget the records.
    /// Done immediately, while the game's PlayerManager still exists, because Player.OnDestroy calls into it.
    /// </summary>
    private void RemoveAllRemotePlayers()
    {
        m_WorldReady = false;
        foreach (NetworkPlayerData data in AllPlayerData)
        {
            try
            {
                DestroyRemoteHobbit(data, immediate: PlayerManager.Exists);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        AllPlayerData.Clear();
    }
}