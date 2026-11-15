using RealtimeService.Events;
using UnityEngine;
using UnityEngine.Events;

namespace RealtimeService {
    public class NetworkConnectionEventListener : MonoBehaviour {
        [SerializeField]
        private UnityEvent m_OnConnected;
        
        [SerializeField]
        private UnityEvent m_OnDisconnected;
        
        private void OnEnable() {
            NetworkEvents<ConnectionNetworkEvent>.Listen(OnConnectionEvent);
        }

        private void OnDisable() {
            NetworkEvents<ConnectionNetworkEvent>.Ignore(OnConnectionEvent);
        }

        private void OnConnectionEvent(ConnectionNetworkEvent connectionNetworkEvent) {
            if (connectionNetworkEvent.IsConnected) {
                m_OnConnected.Invoke();
            } else {
                m_OnDisconnected.Invoke();
            }
        }
    }
}