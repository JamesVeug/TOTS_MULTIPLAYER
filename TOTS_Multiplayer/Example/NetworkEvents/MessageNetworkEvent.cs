using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Scripting;

namespace RealtimeService.Events {
    public readonly struct MessageNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(MessageNetworkEvent));
        }
        
        public PacketCodes PacketCode => PacketCodes.ChatMessage;

        public readonly string Message;
        public readonly Packet Packet;

        [Preserve]
        public MessageNetworkEvent(Packet packet, BinaryReader reader) {
            Packet = packet;
            Message = Deserialize(reader);
        }
        
        [Preserve]
        public MessageNetworkEvent(Packet packet, string message) {
            Packet = packet;
            Message = message;
        }
        
        public static void Broadcast(string message) {
            BroadcastNetworkEvent.Broadcast(typeof(MessageNetworkEvent), message);
        }
        
        public byte[] Serialize() {
            return Encoding.UTF8.GetBytes(Message);
        }
        
        public static string Deserialize(byte[] data) {
            return Encoding.UTF8.GetString(data);
        }

        public static string Deserialize(BinaryReader reader) {
            return Deserialize(reader.ReadAllBytes());
        }
    }
}