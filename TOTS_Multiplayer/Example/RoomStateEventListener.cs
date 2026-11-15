using System;
using RealtimeService.Events;
using UnityEngine;
using UnityEngine.Events;

namespace RealtimeService {
    public class RoomStateEventListener : MonoBehaviour {
        [Serializable]
        public class UnityRoomNameEvent : UnityEvent<string> { }
        
        [SerializeField]
        private UnityRoomNameEvent m_InRoom;
        
        [SerializeField]
        private UnityEvent m_NotInRoom;

        private void Awake()
        {
            m_NotInRoom.Invoke();
        }

        private void OnEnable() {
            NetworkEvents<RoomStatusChangedNetworkEvent>.Listen(OnConnectionEvent);
        }

        private void OnDisable() {
            NetworkEvents<RoomStatusChangedNetworkEvent>.Ignore(OnConnectionEvent);
        }

        private void OnConnectionEvent(RoomStatusChangedNetworkEvent status) {
            if (status.StatusEventType == RoomStatusChangedNetworkEvent.EventType.Left)
            {
                m_NotInRoom.Invoke();
            }
            else if (status.StatusEventType == RoomStatusChangedNetworkEvent.EventType.Joined)
            {
                m_InRoom.Invoke(status.Room.Name);
            }
        }
    }
}