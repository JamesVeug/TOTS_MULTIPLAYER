using RealtimeService;

namespace Multiplayer
{
    /// <summary>
    /// A test bot's area claim service. The bot needs one so that it can take the host's join snapshot, which has a part
    /// for every service. It runs in the host's process, whose scenes are the host's, so it claims nothing by itself;
    /// <c>multiplayer_test_area_race</c> makes bots claim a scene (<see cref="AreaClaimService.SendClaim"/>) to test
    /// two claims arriving together.
    /// </summary>
    public class SimulatedAreaClaimService : AreaClaimService
    {
        protected override bool IsGame => false;
    }
}
