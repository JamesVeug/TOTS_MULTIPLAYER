using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's villager service (A-02). The bot needs one so that it can take the host's join snapshot, which has a part for
    /// every service. It runs in the host's process, whose villagers are the host's, so it drives, shows and sends none.
    /// </summary>
    public class SimulatedNpcService : NpcService
    {
        protected override bool IsGame => false;
    }
}
