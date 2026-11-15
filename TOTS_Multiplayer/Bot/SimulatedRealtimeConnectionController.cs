using RealtimeService;
using RealtimeService.Scripts;

namespace Multiplayer
{
    public class SimulatedRealtimeConnectionController : RealtimeConnectionController
    {
        public SimulatedPlayer SimulatedPlayer { get; private set; }


        protected override void Awake()
        {
            base.Awake();
            SimulatedPlayer = GetComponent<SimulatedPlayer>();

            // Room joins and leaves drive the controller's state. (For the main client RealtimeManager does this wiring.)
            m_RealtimeService.AddOnRoomChangedListener(this);
        }

        protected override void BroadCastConnectionChanged(ConnectionResult result)
        {
            // Avoid broadcasting connection changes in simulated mode
        }
    }
}