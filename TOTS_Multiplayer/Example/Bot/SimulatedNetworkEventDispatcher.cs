using System;
using System.Collections.Generic;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;

namespace RealtimeService {
    public class SimulatedNetworkEventDispatcher : NetworkEventDispatcher
    {
        private string m_RoomJoined;
        
        private void Awake() {
            m_RealtimeLayer = GetComponentInChildren<IRealtimeLayer>(false);
            m_RealtimeLayer.AddOnReceivePacketListener(this);
        }
        
        private void OnDestroy() {
            m_RealtimeLayer.RemoveOnReceivePacketListener(this);
        }
        
        public void ListenToPacket<T>(PacketCodes packetCode, Action<T> action) where T : INetworkEvent
        {
            if (!m_ReceivePacketListeners.TryGetValue(packetCode, out var listeners))
            {
                listeners = new List<PacketCallback>();
                m_ReceivePacketListeners[packetCode] = listeners;
            }
            
            PacketCallback callback = new PacketCallback(typeof(T), action.Target, action.Method);
            listeners.Add(callback);
        }
    }
}