using Cysharp.Threading.Tasks;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scripts;
using UnityEngine;

namespace Multiplayer;

public class NetworkManager : MonoBehaviour
{
    private void Awake() {
        NetworkEvents<MessageNetworkEvent>.Listen(OnReceiveMessageEvent);
        NetworkEvents<MessagesSyncedNetworkEvent>.Listen(OnReceiveMessagesSyncEvent);
        NetworkEvents<ConnectionNetworkEvent>.Listen(OnReceiveConnectionEvent);
        NetworkEvents<LobbyNetworkEvent>.Listen(OnReceiveLobbyEvent);
        NetworkEvents<RoomStatusChangedNetworkEvent>.Listen(OnReceiveRoomEvent);
        
        NetworkEvents<PlayerStatusNetworkEvent>.Listen(OnReceivePlayerEvent);
        NetworkEvents<PlayerPropertiesChangedNetworkEvent>.Listen(OnReceivePlayerPropertiesChangedEvent);
        NetworkEvents<PlayerHostChangedNetworkEvent>.Listen(OnReceiveHostChangedEvent);
        
        NetworkEvents<NetworkObjectCreatedNetworkEvent>.Listen(OnCreatedNetworkObject);
        NetworkEvents<NetworkObjectDestroyedNetworkEvent>.Listen(OnDestroyedNetworkObject);
        NetworkEvents<NetworkObjectUpdatedNetworkEvent>.Listen(OnUpdatedNetworkObject);
    }

    private void OnDestroy() {
        NetworkEvents<MessageNetworkEvent>.Ignore(OnReceiveMessageEvent);
        NetworkEvents<MessagesSyncedNetworkEvent>.Ignore(OnReceiveMessagesSyncEvent);
        NetworkEvents<ConnectionNetworkEvent>.Ignore(OnReceiveConnectionEvent);
        NetworkEvents<LobbyNetworkEvent>.Ignore(OnReceiveLobbyEvent);
        NetworkEvents<RoomStatusChangedNetworkEvent>.Ignore(OnReceiveRoomEvent);
        
        NetworkEvents<PlayerStatusNetworkEvent>.Ignore(OnReceivePlayerEvent);
        NetworkEvents<PlayerPropertiesChangedNetworkEvent>.Ignore(OnReceivePlayerPropertiesChangedEvent);
        NetworkEvents<PlayerHostChangedNetworkEvent>.Ignore(OnReceiveHostChangedEvent);
        
        NetworkEvents<NetworkObjectCreatedNetworkEvent>.Ignore(OnCreatedNetworkObject);
        NetworkEvents<NetworkObjectDestroyedNetworkEvent>.Ignore(OnDestroyedNetworkObject);
        NetworkEvents<NetworkObjectUpdatedNetworkEvent>.Ignore(OnUpdatedNetworkObject);
    }

    private void Start()
    {
        if (!Configs.Multiplayer_Active)
        {
            Debug.Log("Multiplayer is turned off in the config. Not connecting.");
            return;
        }

        ConnectToServerAsync().Forget();
    }
    
    private async UniTask ConnectToServerAsync()
    {
        RealtimeManager.Instance.Connection.SetPlayerDetails(GetLocalPlayerProperties());
        bool connected = await RealtimeManager.Instance.Connection.ConnectToServer();
        if (connected)
        {
            Debug.Log($"Connected to {Plugin.ActiveTransport}!");

            // SimulatedPlayer simulatedPlayer = LocalSimulatedPlayerManager.Instance.Create();
            // simulatedPlayer.JoinRandomRoom();

        } else {
            Debug.LogError($"Failed to connect to {Plugin.ActiveTransport}");
        }
    }
    
    /// <summary>What other players see of this one, from the config. Also sent again when the name changes (ControlTools).</summary>
    internal static IRealtimePlayerProperties GetLocalPlayerProperties()
    {
        PlayerProperties properties = new PlayerProperties();
        properties.Name = Configs.Photon_PlayerName;
        // Photon connects with this as its user ID (BUG-42); Steam ignores it and uses the Steam ID
        properties.UserID = Configs.Multiplayer_PlayerId;
        properties.TextColor = Color.yellow;
        return properties;
    }

    private void OnUpdatedNetworkObject(NetworkObjectUpdatedNetworkEvent obj)
    {
        Debug.Log("Network object updated: " + obj.PacketCode);
    }

    private void OnDestroyedNetworkObject(NetworkObjectDestroyedNetworkEvent obj)
    {
        Debug.Log("Network object destroyed: " + obj.PacketCode);
    }

    private void OnCreatedNetworkObject(NetworkObjectCreatedNetworkEvent obj)
    {
        Debug.Log("Network object created: " + obj.PacketCode);
    }

    private void OnReceiveHostChangedEvent(PlayerHostChangedNetworkEvent obj)
    {
        Debug.Log("Player host changed: " + obj.Player.Name + " is now host");
    }

    private void OnReceivePlayerPropertiesChangedEvent(PlayerPropertiesChangedNetworkEvent obj)
    {
        Debug.Log("Player properties changed: " + obj.Player.Name);
    }

    private void OnReceivePlayerEvent(PlayerStatusNetworkEvent obj)
    {
        Debug.Log("Player status changed: " + obj.Player.Name + " status: " + obj.PlayerEventType);
    }

    private void OnReceiveRoomEvent(RoomStatusChangedNetworkEvent obj)
    {
        Debug.Log("Room status changed: " + obj.StatusEventType);
    }

    private void OnReceiveLobbyEvent(LobbyNetworkEvent obj)
    {
        Debug.Log("Lobby event received: " + obj.Lobby.Name);
    }

    private void OnReceiveConnectionEvent(ConnectionNetworkEvent obj)
    {
        Debug.Log("Connection event received: Connected: " + obj.IsConnected);
    }

    private void OnReceiveMessagesSyncEvent(MessagesSyncedNetworkEvent obj)
    {
        Debug.Log("Messages synced: " + obj.Messages.Count + " messages synced");
    }

    private void OnReceiveMessageEvent(MessageNetworkEvent obj)
    {
        Debug.Log("Message received: " + obj.Message);
    }
}