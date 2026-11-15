using RealtimeService.Scripts;
using RealtimeService.Scripts.Mock;

namespace RealtimeService
{
    public class SimulatedRealtimeConnectionController : RealtimeConnectionController
    {
        public SimulatedPlayer SimulatedPlayer { get; private set; }


        protected override void Awake()
        {
            base.Awake();
            SimulatedPlayer = GetComponent<SimulatedPlayer>();
        }

        protected override void BroadCastConnectionChanged(ConnectionResult result)
        {
            // Avoid broadcasting connection changes in simulated mode
        }
    }
}