using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's background service (A-14). The bot needs one so that it can take the host's join snapshot, which has a part for
    /// every service. It runs in the host's process, whose background villagers and animals are the host's, so it shows and sends none.
    /// </summary>
    public class SimulatedBackgroundService : BackgroundService
    {
        protected override bool IsGame => false;
    }
}
