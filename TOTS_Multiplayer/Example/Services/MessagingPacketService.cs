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

            public Message(IPlayer sender, string messageText)
            {
                Sender = sender;
                MessageText = messageText;
            }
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
            Messages.Add(new Message(obj.Packet.OriginalSender, obj.Message));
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
                string messageText = reader.ReadString();
                IPlayer player = m_RealtimeLayer.GetPlayerByUniqueID(playerUniqueID);
                Messages.Add(new Message(player, messageText));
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