using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's inventory service (G-14). The bot needs one so that it can take the host's join snapshot, which has a
    /// part for every service. It has no world, so it has no inventory to send.
    /// </summary>
    public class SimulatedPlayerInventoryService : PlayerInventoryService
    {
        protected override bool IsGame => false;
    }
}
