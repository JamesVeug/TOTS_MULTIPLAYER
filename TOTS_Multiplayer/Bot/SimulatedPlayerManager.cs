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

            // Listen to the bot's own layer. (For the main client RealtimeManager does this wiring.)
            // The base class's subscription to NetworkEvents<ConnectionNetworkEvent> is deliberately not made:
            // that bus is process-wide and carries the main client's connection events, not the bot's.
            GetComponentInChildren<IRealtimeLayer>(false).AddOnPlayerChangedListener(this);
        }

        protected override void BroadcastPlayerListChangedEvent()
        {
            // The bot's player list is its own business; the global bus belongs to the main client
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