using HarmonyLib;
using RealtimeService;
using TotS;
using TotS.Items;

namespace Multiplayer;

/// <summary>
/// Picking a forageable in a shared world (G-13, <see cref="ForagePickHandler"/>, <see cref="WorldActionService"/>).
/// <c>ForageableItem.Interact</c> is what the game's Use runs once it has decided the pick is allowed (its
/// <c>InteractableItem</c> checks the tool and the room first). Out of a room, alone in one, or for a forageable outside the
/// streamed world, the game picks as always.
/// <list type="bullet">
/// <item>The game that decides the forageable's area picks with the game's own code; the postfix announces the pick to
/// everyone.</item>
/// <item>Any other game asks the area's authority instead and picks nothing yet: the plant stays until the answer comes,
/// and a granted pick runs this method again for this player (<see cref="ForagePickHandler.Granting"/>).</item>
/// <item>A-18e: an egg is its home's (<see cref="HomeEggs"/>): its pick is a home action, decided by the home's decider and
/// refused, as a harvest is, where this player may not change the home.</item>
/// </list>
/// </summary>
[HarmonyPatch(typeof(ForageableItem), nameof(ForageableItem.Interact))]
public static class ForageableItem_Patches
{
    /// <summary>What the authority's own pick looked like before the game's code ran.</summary>
    public sealed class OwnPick
    {
        public ulong Id;
        public string AreaKey;
        public string AreaName;
        public string Name;
        public string Home;
    }

    [HarmonyPrefix]
    public static bool Prefix(ForageableItem __instance, out OwnPick __state)
    {
        __state = null;
        if (ForagePickHandler.Granting || !WorldActionService.InSharedWorld)
        {
            return true;
        }

        Item item = __instance.ItemComponent != null ? __instance.ItemComponent.Item : null;
        if (item == null || !WorldActionService.TryGetArea(__instance.gameObject, out string areaKey, out string areaName))
        {
            return true; // not an item of a streamed area: nobody else has it
        }

        string home = HomeEggs.IsEgg(item) ? HomeEggs.Tag() : null;
        if (home != null && HomeRules.Blocks(areaKey))
        {
            return false; // A-18d: a home this player may not change (a toast says whose)
        }

        if (WorldActionService.IsAuthorityFor(areaKey, home))
        {
            ForageableAspect.Instance aspect = item.GetAspect<ForageableAspect.Instance>();
            if (aspect != null && aspect.IsHarvestable())
            {
                __state = new OwnPick { Id = item.ID, AreaKey = areaKey, AreaName = areaName, Name = ForagePickHandler.NameOf(item), Home = home };
            }

            return true;
        }

        return ForagePickHandler.RequestPick(__instance, item, areaKey, areaName, home);
    }

    [HarmonyPostfix]
    public static void Postfix(OwnPick __state)
    {
        if (__state == null)
        {
            return;
        }

        // Interact picks nothing when the item does not fit: then there is nothing to tell
        Item item = ForagePickHandler.FindItem(__state.Id);
        ForageableAspect.Instance aspect = item?.GetAspect<ForageableAspect.Instance>();
        if (item != null && aspect != null && aspect.IsHarvestable())
        {
            return;
        }

        ForagePickHandler.AnnounceOwnPick(__state.Id, __state.AreaKey, __state.AreaName, destroyed: item == null, __state.Name, __state.Home);
    }
}
