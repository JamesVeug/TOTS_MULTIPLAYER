using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's item ID service. The bot needs one so that it can take the host's join snapshot, which has a part for
    /// every service, and the host gives it a slot like any player. It runs in the host's process and has no world, so it
    /// leaves the game's item counter alone.
    /// </summary>
    public class SimulatedItemIdService : ItemIdService
    {
        protected override bool IsGame => false;
    }
}
