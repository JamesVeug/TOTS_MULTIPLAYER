using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's clock service. The bot needs one so that it can take the host's join snapshot, which has a part for
    /// every service. It runs in the host's process, whose clock is the host's, so it follows nothing, sends no vote
    /// (it does not count for the shared clock) and pauses nothing.
    /// </summary>
    public class SimulatedClockService : ClockService
    {
        protected override bool IsGame => false;
    }
}
