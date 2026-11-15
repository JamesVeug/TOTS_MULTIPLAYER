using RealtimeService;
using RealtimeService.Scripts;
using RealtimeService.Service;

namespace Multiplayer
{
    public class SimulatedRoomManager : RoomManager
    {
        private SimulatedPlayer m_SimulatedPlayer;
        private IRealtimeLayer m_RealtimeLayer;

        private void Awake()
        {
            m_SimulatedPlayer = GetComponent<SimulatedPlayer>();
            m_RealtimeLayer = GetComponentInChildren<IRealtimeLayer>(false);
            ListenToEvents(m_RealtimeLayer);
        }

        protected override void BroadCastRoomStatusChangeEvent(Room room, RoomChangeType roomChangeType)
        {
            m_SimulatedPlayer.OnRoomStatusChanged(room, roomChangeType);
        }

        protected override void BroadCastRoomPropertiesChangedEvent(Room room, IRealtimeRoomProperties properties)
        {
            m_SimulatedPlayer.OnRoomPropertiesChanged(room, properties);
        }
    }
}