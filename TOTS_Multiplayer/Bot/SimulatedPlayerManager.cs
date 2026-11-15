using RealtimeService;
using RealtimeService.Scripts;
using RealtimeService.Events;

namespace Multiplayer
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