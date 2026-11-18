using RealtimeService.Events;
using RealtimeService.Scripts;

namespace RealtimeService
{
    /// <summary>
    /// A test bot's movement service. The bot needs one so that it can take the host's join snapshot, which has a part
    /// for every service. It has no hobbit of its own (it runs in the host's process, whose hobbit is the host's), so it
    /// sends nothing, and it moves no hobbits. Backlog H-02 makes it send movement along a path.
    /// </summary>
    public class SimulatedHobbitMovementService : HobbitMovementService
    {
        protected override bool SendsLocalHobbit => false;

        protected override void Apply(IPlayer owner, HobbitMoveNetworkEvent hobbitMove)
        {
        }
    }
}
