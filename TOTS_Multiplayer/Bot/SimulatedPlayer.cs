using System.Collections.Generic;
using System.Linq;
using System.Text;
using Cysharp.Threading.Tasks;
using RealtimeService.Scenes;
using RealtimeService.Service;
using RealtimeService.Events;
using RealtimeService;
using RealtimeService.Scripts;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Multiplayer {
    public class SimulatedPlayer : MonoBehaviour {
        public RealtimeConfig RealtimeConfig
        {
            get => m_RealtimeConfig;
            set => m_RealtimeConfig = value;
        }

        public IRealtimeLayer RealtimeLayer => m_RealtimeLayer;
        public SimulatedRealtimeConnectionController Connection => m_SimulatedRealtimeConnectionController;
        public string PlayerName => botName;

        private static int s_TotalBotCount;
        
        [SerializeField]
        private RealtimeConfig m_RealtimeConfig;

        private int botIndex = 0;
        private string botName = "<Unnamed>";
        private IRealtimeLayer m_RealtimeLayer;
        private SimulatedNetworkEventDispatcher m_NetworkEventDispatcher;
        private SimulatedRealtimeConnectionController m_SimulatedRealtimeConnectionController;

        private void Awake() {
            botIndex = ++s_TotalBotCount;
            botName = $"Bot_{botIndex}";
            
            m_NetworkEventDispatcher = GetComponent<SimulatedNetworkEventDispatcher>();
            m_NetworkEventDispatcher.ListenToPacket<MessageNetworkEvent>(PacketCodes.ChatMessage, OnReceiveMessage);
            m_SimulatedRealtimeConnectionController = GetComponent<SimulatedRealtimeConnectionController>();
            m_RealtimeLayer = GetComponentInChildren<IRealtimeLayer>(false);
            m_RealtimeLayer.SetConfig(m_RealtimeConfig);
        }

        public void JoinRandomRoom() {
            JoinAsync("").Forget();
        }

        public void JoinRoom(string roomName) {
            JoinAsync(roomName).Forget();
        }

        /// <summary>Connects if needed and joins the room; true when the bot is in it.</summary>
        public UniTask<bool> JoinRoomAsync(string roomName) {
            return JoinAsync(roomName);
        }

        private void OnDisable()
        {
            Log("SimulatedPlayer disabled, stopping join process.");
        }

        private async UniTask<bool> JoinAsync(string roomName)
        {
            Log("Simulated player joining room: " + roomName);
            if (!m_RealtimeLayer.IsConnected)
            {
                Log("Not connected to connecting to photon");
                PlayerProperties playerPropertyTypes = new PlayerProperties();
                playerPropertyTypes.Name = botName;
                // Its own user ID, the same in every session: Photon allows one player per user ID in a room,
                // and a bot's save record should be found again like a person's
                playerPropertyTypes.UserID = $"{Configs.Multiplayer_PlayerId}-bot{botIndex}";

                Color[] colors = new Color[10];
                colors[0] = Color.red;
                colors[1] = Color.blue;
                colors[2] = new Color(0.25f, 0.5f, 0.75f); // Light Blue
                colors[3] = Color.yellow;
                colors[4] = Color.cyan;
                colors[5] = Color.magenta;
                colors[6] = Color.black;
                colors[7] = new Color(1f, 0.5f, 0f); // Orange
                colors[8] = new Color(0.5f, 0f, 1f); // Purple
                colors[9] = new Color(0.5f, 0.5f, 0.5f); // Gray
                playerPropertyTypes.TextColor = colors[colors.Length % (botIndex + 2)];

                m_RealtimeLayer.SetLocalPlayerDetails(playerPropertyTypes);
                Result result = await m_SimulatedRealtimeConnectionController.ConnectToServer();
                if (!result.Successful)
                {
                    LogError($"[{playerPropertyTypes.Name}] Failed to connect: {result.Message}");
                    return false;
                }
                else
                {
                    Log($"[{playerPropertyTypes.Name}] Connected to server: {result.Message}");
                }
            }

            if (!string.IsNullOrEmpty(roomName))
            {
                Log("Joining room: " + roomName);
                m_SimulatedRealtimeConnectionController.SetRoomToAutoJoin(roomName);
                Result joinRoom = await m_SimulatedRealtimeConnectionController.JoinRoom();
                if (!joinRoom.Successful)
                {
                    Debug.LogError($"[Bot] Failed to join room: {roomName}\n{joinRoom.Message}");
                    return false;
                }
                Log($"[Bot] Joined room: {roomName}");
                return joinRoom;
            }
            else if (!string.IsNullOrEmpty(m_SimulatedRealtimeConnectionController.PreviousRoomName))
            {
                Log("Joining Previous room: " + m_SimulatedRealtimeConnectionController.PreviousRoomName);
                m_SimulatedRealtimeConnectionController.SetRoomToAutoJoin(m_SimulatedRealtimeConnectionController.PreviousRoomName);
                Result joinRoom = await m_SimulatedRealtimeConnectionController.JoinRoom();
                if (!joinRoom.Successful)
                {
                    Debug.LogError($"[Bot] Failed to join previous random room\n{joinRoom.Message}");
                    return false;
                }
                Debug.Log($"[Bot] Joined room: {roomName}");
                return joinRoom;
            }
            else
            {
                Log("Joining Random room");
                Result joinRoom = await m_SimulatedRealtimeConnectionController.JoinRandomRoom();
                if (!joinRoom.Successful)
                {
                    Debug.LogError($"[Bot] Failed to join random room\n{joinRoom.Message}");
                    return false;
                }
                Debug.Log($"[Bot] Joined random room");
                return joinRoom;
            }
        }

        static string[] allGreetings =
        {
            "Hello!", "Hi!", "Hey!", "Greetings!", "Salutations!", "Howdy!", "Yo!", "What's up?", "Sup?",
            "How's it going?"
        };
        
        static string[] allGoodbyes =
        {
            "Goodbye!", "See you later!", "Take care!", "Farewell!", "Bye!", "Catch you later!",
            "Until next time!", "Adios!", "Ciao!", "Later!"
        };
    
        public void OnStatusPlayerChanged(PlayerStatusNetworkEvent playerStatusNetworkEvent)
        {
            string[] sayings;
            if (playerStatusNetworkEvent.PlayerEventType == PlayerStatusNetworkEvent.EventType.Joined)
            {
                sayings = allGreetings;
            }
            else if (playerStatusNetworkEvent.PlayerEventType == PlayerStatusNetworkEvent.EventType.Left)
            {
                sayings = allGoodbyes;
            }
            else
            {
                return; // No greeting for changes
            }
            
            
            string message = sayings[Random.Range(0, sayings.Length)];
            
            byte[] messageBytes = Encoding.UTF8.GetBytes(message);
            m_RealtimeLayer.BroadcastPacket(PacketCodes.ChatMessage, messageBytes, true, 0);
        }

        private void OnReceiveMessage(MessageNetworkEvent obj) {
            if (obj.Packet.OriginalSender == m_RealtimeLayer.GetLocalPlayer()) {
                Debug.Log("Ignoring local message: " + obj.PacketCode + " - " + obj.Message);
                return;
            }

            m_RealtimeLayer.Log("Received packet: " + obj.PacketCode + " - " + obj.Message);
            string objMessage = obj.Message;
            if(objMessage.Contains("@" + m_RealtimeLayer.GetLocalPlayer().Name)) {
                MessageIsToMe(objMessage);
            }
        }

        private void MessageIsToMe(string objMessage) {
            if(!objMessage.EndsWith("?")) {
                return;
            }
            
            bool replyYes = Random.Range(0, 2) == 0;
            string reply = replyYes ? "Yes" : "No";
            string message = reply + ". " + RandomMessage();

            SendMessageToEveryone(message);
        }

        private string RandomMessage() {

            List<IPlayer> players = m_RealtimeLayer.ActivePlayers
                .Where(a=>a.UserID != m_RealtimeLayer.GetLocalPlayer().UserID)
                .ToList();
            
            if(players.Count == 0) {
                return "I'm all alone!";
            }
            
            // Random player
            IPlayer randomPlayer = players[Random.Range(0, players.Count)];

            // Random message
            string[] messages = {
                "Do you like pizza?", "Do you like ice cream?", "Do you like hamburgers?", "Do you like hot dogs?",
                "Do you like tacos?", "Do you like burritos?", "Do you like sushi?", "Do you like ramen?",
                "Do you like curry?", "Do you like fried chicken?", "Do you like steak?", "Do you like fish?",
                "Do you like shrimp?", "Do you like crab?", "Do you like lobster?", "Do you like oysters?",
                "Do you like clams?", "Do you like mussels?", "Do you like calamari?", "Do you like octopus?",
                "Do you like squid?", "Do you like eel?", "Do you like frog legs?", "Do you like escargot?",
                "Do you like caviar?", "Do you like foie gras?", "Do you like pate?", "Do you like liver?",
                "Do you like kidneys?", "Do you like tripe?", "Do you like sweetbreads?", "Do you like brains?",
                "Do you like tongue?", "Do you like heart?", "Do you like liver?", "Do you like gizzards?",
                "Do you like feet?", "Do you like tails?", "Do you like ears?", "Do you like eyes?",
                "Do you like cheeks?", "Do you like snouts?", "Do you like intestines?", "Do you like stomach?",
                "Do you like blood?", "Do you like bone marrow?", "Do you like cartilage?", "Do you like tendons?",
                "Do you like ligaments?", "Do you like skin?", "Do you like fat?", "Do you like gristle?",
                "Do you like sinew?", "Do you like hooves?", "Do you like horns?", "Do you like antlers?",
                "Do you like tusks?", "Do you like teeth?", "Do you like scales?", "Do you like feathers?",
                "Do you like fur?", "Do you like hair?",
            };

            string message = "@" + randomPlayer.Name + ", " + messages[Random.Range(0, messages.Length)];
            return message;
        }
        
        static string[] joinMessages =
        {
            "I'm here to play!", "Ready to have some fun!", "Let's get this party started!",
            "Excited to join the game!", "Can't wait to play with you all!", "Here to make new friends!",
            "Let's have a great time together!", "Looking forward to some epic gameplay!",
            "Ready to show off my skills!", "Let's make some memories!"
        };
        
        static string[] joinMessagesNoPlayers =
        {
            "Hello? Is anyone here?", "All alone, but ready to play!", "Where is everyone?",
            "I guess it's just me for now.", "Waiting for some friends to join!",
            "It's a quiet start, but I'm ready!", "Solo mode activated!", "Let's see if anyone joins soon!",
            "Just me and my thoughts for now.", "Hoping for some company soon!"
        };

        public void OnRoomStatusChanged(Room room, RoomChangeType roomChangeType)
        {
            if (roomChangeType == RoomChangeType.Joined)
            {
                string[] messages = room.PlayerCount > 0 ? joinMessages : joinMessagesNoPlayers;
                string message = messages[Random.Range(0, messages.Length)];
                // SendMessageToEveryone(message);
            }
        }
        
        public void OnRoomPropertiesChanged(Room Room, IRealtimeRoomProperties properties)
        {
            // Handle room properties changes if needed
            string changes = properties.GetProperties().Select(a=> $"{a.Key}: {a.Value}").Aggregate((current, next) => current + ", " + next);
            SendMessageToEveryone(changes);
        }
        
        private void SendMessageToEveryone(string message) {
            List<object> args = new List<object>();
            args.Add(message);
            m_NetworkEventDispatcher.OnLocalPlayerRequestSendingPacket(typeof(MessageNetworkEvent), args);
        }
        
        string[] randomMessages =
        {
            "How's everyone doing?", "Anyone up for a game?", "What are you all playing?",
            "Let's team up!", "Who's ready for some action?", "Any challenges for me?",
            "What's the plan, team?", "Ready to dominate the leaderboard!", "Let's crush the competition!",
            "Who's got the best strategy?"
        };

        public void SendRandomMessage()
        {
            string message = randomMessages[Random.Range(0, randomMessages.Length)];
            SendMessageToEveryone(message);
        }

        private void Log(string message)
        {
            Debug.Log($"[{botName}] {message}");
        }

        private void LogError(string message)
        {
            Debug.LogError($"[{botName}] {message}");
        }
    }
}