using RealtimeService.Scripts;
using RealtimeService.Scripts.Mock;
using RealtimeService.Events;
using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RealtimeService.Scenes {
    public partial class ExampleScene : MonoBehaviour {
        
        public ScrollRect m_MessagesScrollRect;
        public TMP_Text m_MessageText;
        public TMP_InputField m_MessageInputField;
        public TMP_InputField m_PlayerNameInputField;
        public TMP_InputField m_RoomNameInputField;
        public ColorDropdown m_PlayerColorDropdown;
        public TMP_Text m_ServerState;
        public Button m_ToggleServerButton;
        
        public SimulatedPlayer SimulatedPlayerTemplate;
        public MockRelayServer m_MockRelayServer;
        
        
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

        private void Update() {
            if (m_MockRelayServer == null || !m_MockRelayServer.gameObject.activeSelf)
            {
                m_ToggleServerButton.interactable = false;
                m_ServerState.text = $"Photon";
                return;
            }
            string text;
            if (m_MockRelayServer.ServerRunning) {
                int mockServerTotalPlayers = m_MockRelayServer.TotalPlayers;
                text = "Server Running...\n" +
                       $"Total Players: {mockServerTotalPlayers}";
            } else {
                text = "Start Server";
            }

            string color = ColorUtility.ToHtmlStringRGB(m_MockRelayServer.ServerRunning ? Color.green : Color.red);
            m_ServerState.text = $"<color=#{color}>{text}</color>";
        }

        /// <summary>
        /// User typed a message in the input field and pressed send
        /// </summary>
        public void BroadcastMessage() {
            string message = m_MessageInputField.text;
            if(string.IsNullOrEmpty(message)) {
                return;
            }
            
            MessageNetworkEvent.Broadcast(message);
            m_MessageInputField.SetTextWithoutNotify("");
        }

        public void OnReceiveMessageEvent(MessageNetworkEvent networkEvent) {
            DisplayMessageInUI(networkEvent.Packet.OriginalSender, networkEvent.Message);
        }

        private void OnReceiveMessagesSyncEvent(MessagesSyncedNetworkEvent obj)
        {
            foreach (MessagingPacketService.Message message in obj.Messages)
            {
                DisplayMessageInUI(message.Sender, message.MessageText);
            }
        }

        private void DisplayMessageInUI(IPlayer sender, string message) {

            // NOTE: sender can be null because we received a message from a player that left the room before we got there
            // NOTE: player can be null too. not exactly sure why atm but there's a chance it can happen
            string senderName = sender != null ? sender.Name : "Left Player";
            bool senderIsLocal = sender != null && sender.IsLocal;
            string style = !senderIsLocal ? "" : "<b>";
            string postStyle = !senderIsLocal ? "" : "</b>";
            
            Color color = Color.white;
            Player player = sender != null ? PlayerManager.Instance.GetPlayerByActorID(sender.ActorID) : null;
            if(player != null) {
                color = player.Color;
            }
            
            string prefix = ColorString($"{style}{senderName}{postStyle}", color);
            m_MessageText.text += $"\n{prefix}: {message}";
            StartCoroutine(ScrollToBottom());
        }
        
        private string ColorString(string text, Color color) {
            string colorHTML = ColorUtility.ToHtmlStringRGB(color);
            return $"<color=#{colorHTML}>{text}</color>";
        }

        private IEnumerator ScrollToBottom() {
            yield return null;
            m_MessagesScrollRect.verticalNormalizedPosition = 0;
        }

        private void OnReceiveConnectionEvent(ConnectionNetworkEvent obj) {
            if (obj.IsConnected) {
                m_MessageText.text += $"\n<color=green>Connected</color>";
                m_PlayerColorDropdown.OnColorChanged += ColorChanged;
            } else {
                m_MessageText.text += $"\n<color=red>Disconnected</color>";
            }
        }

        private void ColorChanged(Color obj)
        {
            PlayerProperties properties = new PlayerProperties();
            properties.TextColor = obj;
            
            PlayerPropertiesChangedNetworkEvent.Broadcast(properties);
        }

        private void OnReceiveLobbyEvent(LobbyNetworkEvent obj) {
            if (obj.JoinedLobby) {
                m_MessageText.text += $"\n<color=green>Joined {obj.Lobby.Name} Lobby</color>";
            } else {
                m_MessageText.text += $"\n<color=red>Left Lobby</color>";
            }
        }

        private void OnReceiveRoomEvent(RoomStatusChangedNetworkEvent obj) {
            if (obj.StatusEventType == RoomStatusChangedNetworkEvent.EventType.Joined) {
                m_MessageText.text += $"\n<color=green>Joined {obj.Room.Name} Room</color>";
            } else if (obj.StatusEventType == RoomStatusChangedNetworkEvent.EventType.Left) {
                m_MessageText.text += $"\n<color=red>Left Room</color>";
            } else if (obj.StatusEventType == RoomStatusChangedNetworkEvent.EventType.Created) {
                m_MessageText.text += $"\n<color=green>Created {obj.Room.Name} Room</color>";
            }
        }

        public void ConnectToServer() {
            if (RealtimeManager.Instance.Connection.IsConnected) {
                RealtimeManager.Instance.Connection.DisconnectFromServer().Forget();
            } else {
                ConnectToServerAsync().Forget();
            }
        }

        private async UniTask ConnectToServerAsync()
        {
            
            RealtimeManager.Instance.Connection.SetPlayerDetails(GetLocalPlayerProperties());
            bool connected = await RealtimeManager.Instance.Connection.ConnectToServer();
            if (connected) {
                if (!string.IsNullOrEmpty(m_RoomNameInputField.text))
                {
                    RealtimeManager.Instance.Connection.SetRoomToAutoJoin(m_RoomNameInputField.text);
                    await RealtimeManager.Instance.Connection.JoinRoom();
                }
                else
                {
                    RealtimeManager.Instance.Connection.JoinRandomRoom().Forget();
                }
            } else {
                m_MessageText.text += $"\n<color=red>Failed to connect to Server</color>";
            }
        }

        public void AddPlayerButtonPressed() {
            SimulatedPlayer p = Instantiate(SimulatedPlayerTemplate, SimulatedPlayerTemplate.transform.parent);
            p.gameObject.SetActive(true);
            p.Join();
        }

        public void ToggleServer() {
            if (m_MockRelayServer.ServerRunning) {
                m_MockRelayServer.StopServer();
            }
            else {
                m_MockRelayServer.StartServer();
            }
        }

        private IRealtimePlayerProperties GetLocalPlayerProperties()
        {
            PlayerProperties properties = new PlayerProperties();
            properties.Name = m_PlayerNameInputField.text;
            properties.TextColor = m_PlayerColorDropdown.SelectedColor;
            return properties;
        }
    }
}