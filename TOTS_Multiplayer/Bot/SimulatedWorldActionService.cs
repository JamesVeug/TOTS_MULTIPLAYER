using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's world action service (G-13). The bot needs one so that it can take the host's join snapshot, which has a
    /// part for every service. It runs in the host's process, whose world is the host's, so it applies no result and
    /// decides no request: one passed on to it (a bot owning an area, <c>multiplayer_test_area_race</c>) goes back to the host.
    /// </summary>
    public class SimulatedWorldActionService : WorldActionService
    {
        protected override bool IsGame => false;
    }
}
