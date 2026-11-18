using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's look service. The bot needs one so that it can take the host's join snapshot, which has a part for
    /// every service. It runs in the host's process, whose hobbits are the host's, so it dresses no hobbits and sends no
    /// look: the bot's remote hobbit keeps the default look.
    /// </summary>
    public class SimulatedPlayerLookService : PlayerLookService
    {
        protected override bool IsGame => false;
    }
}
