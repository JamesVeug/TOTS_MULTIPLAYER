using System.Collections.Generic;
using RealtimeService.Scenes;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct MessagesSyncedNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(MessagesSyncedNetworkEvent));
        }

        public PacketCodes PacketCode => PacketCodes.ChatMessagesSynced;

        public readonly List<MessagingPacketService.Message> Messages;

        public MessagesSyncedNetworkEvent(List<MessagingPacketService.Message> messages) {
            Messages = messages;
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}