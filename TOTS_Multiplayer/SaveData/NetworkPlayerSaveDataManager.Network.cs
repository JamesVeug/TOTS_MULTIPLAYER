using System;
using System.Linq;
using RealtimeService.Events;
using TotS;
using UnityEngine;

namespace Multiplayer;

public partial class NetworkPlayerSaveDataManager
{
    private void OnNetworkPlayerEvent(PlayerStatusNetworkEvent obj)
    {
        if (obj.PlayerEventType != PlayerStatusNetworkEvent.EventType.Joined)
        {
            return;
        }

        Debug.Log("Joined " + obj.Player.Name);
        if (!PlayerManager.Exists)
        {
            // No world is loaded (main menu), so there is nowhere to put a hobbit
            Debug.Log("Joined: no world loaded, not creating a hobbit for " + obj.Player.Name);
            return;
        }

        if (IsLocalUser(obj.Player.UserID))
        {
            EnsureLocalPlayer();
            return;
        }

        NetworkPlayerData data = GetPlayerData(obj.Player.UserID);
        if (data == null)
        {
            Debug.Log(
                "Player joined the game and doesn't have data yet. So creating it. Might be their first time joining the server!");
            data = new NetworkPlayerData();
            data.UserID = obj.Player.UserID;
            AllPlayerData.Add(data);
        }

        if (data.Player != null)
        {
            Debug.Log("Joined Player already has a hobbit");
            return;
        }

        if (data.PlayerData == null)
        {
            data.PlayerData = new PlayerManager.PlayerData();
            data.PlayerData.PlayerName = new PlayerName()
            {
                FirstName = new Name(obj.Player.Name, PlayerNameAssignedType.Manual),
                LastName = new Name("", PlayerNameAssignedType.Manual)
            };
        }

        data.PlayerName = data.PlayerData.PlayerName;
        data.Player = CreateRemotePlayer(obj.Player.UserID, obj.Player);
    }
}