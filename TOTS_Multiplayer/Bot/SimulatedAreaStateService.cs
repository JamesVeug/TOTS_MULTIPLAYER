using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's area state service (G-12). The bot needs one so that it can take the host's join snapshot, which has a
    /// part for every service. It runs in the host's process, whose scenes are the host's, so it loads, writes and sends
    /// no area: asked for a snapshot of an area it was granted (<c>multiplayer_test_area_race</c>), it answers that it has
    /// none.
    /// </summary>
    public class SimulatedAreaStateService : AreaStateService
    {
        protected override bool IsGame => false;
    }
}
