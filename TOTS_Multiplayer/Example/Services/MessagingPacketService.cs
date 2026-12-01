using System;
using System.Collections.Generic;
using System.IO;
using RealtimeService.Scripts;
using RealtimeService.Events;
using EditorAttributes;


namespace RealtimeService
{
    public class MessagingPacketService : ANetworkService
    {
        [Serializable]
        public class Message
        {
            public IPlayer Sender;
            public string MessageText;

            /// <summary>5.4: who sent it, kept after they leave (null when not known).</summary>
            public string SenderUserID;

            /// <summary>5.4: the sender's name in the room when it arrived (null when not known).</summary>
            public string SenderName;

            /// <summary>5.4: <c>Time.realtimeSinceStartup</c> when this game got it (a join snapshot's: when the snapshot was applied).</summary>
            public float ReceivedAt;

            /// <summary>5.4: arrived as it was sent, not in a join snapshot's history.</summary>
            public bool Live;

            /// <summary>5.4: a chat command (<c>!name</c>...): sent and kept, never shown.</summary>
            public bool IsCommand => MessageText != null && MessageText.StartsWith("!");

            public Message(IPlayer sender, string messageText)
            {
                Sender = sender;
                MessageText = messageText;
                SenderUserID = sender?.UserID;
                SenderName = sender?.Name;
                ReceivedAt = UnityEngine.Time.realtimeSinceStartup;
            }
        }

        /// <summary>5.4: the longest message, in characters (UTF-16 code units).</summary>
        public const int MaxLength = 150;

        /// <summary>5.4: raised for each message as it arrives (not for a join snapshot's history).</summary>
        public event Action<Message> MessageAdded;

        /// <summary>
        /// 5.4: a message as it is sent and shown: control characters (line breaks, tabs) turned into spaces, trimmed, at most
        /// <see cref="MaxLength"/> characters (never half a surrogate pair). Empty for nothing to send.
        /// </summary>
        public static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }

            System.Text.StringBuilder clean = new System.Text.StringBuilder(text.Length);
            foreach (char c in text)
            {
                clean.Append(char.IsControl(c) ? ' ' : c);
            }

            string result = clean.ToString().Trim();
            if (result.Length > MaxLength)
            {
                int length = MaxLength;
                if (char.IsHighSurrogate(result[length - 1]))
                {
                    length--;
                }

                result = result.Substring(0, length).TrimEnd();
            }

            return result;
        }

        public override ServiceTypes ServiceType => ServiceTypes.MessagingPacketService;

        // A chat message lost on the way is not worth reloading the world for (4.2)
        public override bool ResyncOnGap => false;

        [ShowInInspector, ReadOnly] private List<Message> Messages = new List<Message>();

        /// <summary>The chat as this player has it, oldest first.</summary>
        public IReadOnlyList<Message> History => Messages;

        protected override void StartListeningForPackets()
        {
            // I am sending a packet so parse the command
            OnPreSendPacket<MessageNetworkEvent>(OnPreSendMessage);

            // I am receiving a packet from the network. Nothing to do here 
            // !kick playerName is a separate packet send after this packet
            OnReceivedPacket<MessageNetworkEvent>(OnReceiveMessage);
        }

        private bool OnPreSendMessage(MessageNetworkEvent obj)
        {
            // Send the message if we didn't send a local command
            if (obj.Message.StartsWith("!"))
            {
                if (m_RealtimeLayer.LocalPlayerIsHost)
                {
                    ProcessHostCommands(obj);
                }

                ProcessLocalCommand(obj.Message);
            }

            return true;
        }

        private void OnReceiveMessage(MessageNetworkEvent obj)
        {
            // We received a packet from the network.
            // Do nothing with it since commands are done in OnPreSendMessage by the sender
            string text = Clean(obj.Message);
            if (text.Length == 0)
            {
                return;
            }

            // 6.9: a server takes an admin's ! command (and answers in the chat); the message still shows as theirs
            Multiplayer.ServerAdmin.OnChat(obj.Packet.OriginalSender, text);

            Message message = new Message(obj.Packet.OriginalSender, text) { Live = true };
            Messages.Add(message);
            try
            {
                MessageAdded?.Invoke(message);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
            }
        }

        private void ProcessHostCommands(MessageNetworkEvent messageNetworkEvent)
        {
            // !kick playerName
        }

        private void ProcessLocalCommand(string message)
        {
            if (!message.StartsWith("!"))
            {
                return;
            }

            // !changeName playerName newName
            // !changeColor r g b


            string[] words = message.Split([' '], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2)
            {
                return;
            }

            string command = words[0];
            if (command == "!name")
            {
                PlayerProperties properties = new PlayerProperties();
                properties.Name = words[1];
                PlayerPropertiesChangedNetworkEvent.Broadcast(properties);
            }
        }

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            writer.Write(Messages.Count);
            foreach (var message in Messages)
            {
                // 0 when the sender is unknown (a message synced from a player no longer in the room)
                writer.Write(message.Sender?.UniqueID ?? 0);
                // 5.4: who sent it by user ID and name, so a joiner shows a message from a player who has left under their name
                writer.Write(message.SenderUserID ?? "");
                writer.Write(message.SenderName ?? "");
                writer.Write(message.MessageText);
            }
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            // This service does not use sync packets
            int messageCount = reader.ReadInt32();
            Messages.Clear();
            for (int i = 0; i < messageCount; i++)
            {
                int playerUniqueID = reader.ReadInt32();
                string userID = reader.ReadString();
                string name = reader.ReadString();
                string messageText = reader.ReadString();
                IPlayer player = playerUniqueID != 0 ? m_RealtimeLayer.GetPlayerByUniqueID(playerUniqueID) : null;
                Message message = new Message(player, messageText);
                message.SenderUserID = player?.UserID ?? (userID.Length > 0 ? userID : null);
                message.SenderName = player?.Name ?? (name.Length > 0 ? name : null);
                Messages.Add(message);
            }

            DoMessagesSyncedEvent();
            return true;
        }

        protected virtual void DoMessagesSyncedEvent()
        {
            MessagesSyncedNetworkEvent synced = new MessagesSyncedNetworkEvent(Messages);
            NetworkEvents<MessagesSyncedNetworkEvent>.Raise(synced);
        }
    }
}