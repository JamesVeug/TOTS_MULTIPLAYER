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
        if (obj.PlayerEventType == PlayerStatusNetworkEvent.EventType.Joined)
        {
            Debug.Log("Joined " + obj.Player.Name);
            Debug.Log("Joined A");
            string localPlayerUserID = RealtimeService.PlayerManager.Instance.LocalPlayer.UserID;
            Debug.Log("Joined B");
            bool isLocal = obj.Player.UserID.Equals(localPlayerUserID, StringComparison.OrdinalIgnoreCase);

            Debug.Log("Joined C");
            NetworkPlayerData data = AllPlayerData.FirstOrDefault(a => a.UserID == obj.Player.UserID);
            if (data == null)
            {
                Debug.Log("Joined D");
                Debug.Log(
                    "Player joined the game and doesn't have data yet. So creating it. Might be their first time joining the server!");
                NetworkPlayerData localPlayerData = new NetworkPlayerData();
                localPlayerData.UserID = obj.Player.UserID;

                Debug.Log("Joined E");
                PlayerManager.PlayerData playerData = new PlayerManager.PlayerData();
                playerData.PlayerName = new PlayerName()
                {
                    FirstName = new Name(obj.Player.Name, PlayerNameAssignedType.Manual),
                    LastName = new Name("", PlayerNameAssignedType.Manual)
                };

                Debug.Log("Joined F");
                if (isLocal)
                {
                    CreateLocalPlayer(playerData);
                }
                else
                {
                    CreateRemotePlayer(obj.Player.UserID, obj.Player);
                }
                
                Debug.Log("Joined G");
                AllPlayerData.Add(localPlayerData);
            }
            else
            {
                Debug.Log("Joined Player already has data saved");
            }
        }
        Debug.Log("Joined Done");
    }
}