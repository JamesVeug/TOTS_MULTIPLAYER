using RealtimeService.Scripts;
using RealtimeService.Scripts.Mock;
using RealtimeService.Events;

namespace RealtimeService
{
    public class SimulatedPlayerManager : PlayerManager
    {
        private SimulatedPlayer simulatedPlayer;

        protected override void Awake()
        {
            simulatedPlayer = GetComponent<SimulatedPlayer>();
            NetworkEvents<ConnectionNetworkEvent>.Listen(OnConnectionEvent);
        }

        protected override void BroadcastHostChangedEvent(IPlayer player)
        {

        }

        protected override void BroadcastPlayerPropertiesChangedEvent(IRealtimePlayerProperties changedProps,
            Player player)
        {
            // simulatedPlayer.play.
        }

        protected override void BroadcastPlayerStatusChangeEvent(PlayerChangeType playerChangeType, Player p)
        {
            PlayerStatusNetworkEvent playerStatusEvent = new PlayerStatusNetworkEvent(playerChangeType, p);
            simulatedPlayer.OnStatusPlayerChanged(playerStatusEvent);
        }
    }
}