using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's cutscene service (A-09). The bot needs one so that it can take the host's join snapshot, which has a part for
    /// every service. It has no game of its own, so it plays, hides and tells nothing.
    /// </summary>
    public class SimulatedCutsceneService : CutsceneService
    {
        protected override bool IsGame => false;
    }
}
