using System.Collections.Generic;
using System.Linq;
using TotS;
using TotS.DateTime;
using RealtimeService;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A-18e, the night with several homes (<c>docs/systems/22-homes.md</c>, section 13): when the host's bed ends the day (G-23)
/// a client whose game shows another home than the host's sleeps beside a bed of the home it shows, not beside the host's
/// bed in a home it does not see. At its own home that is its own bed. The clients showing the same home share out that
/// bed's bedside spots, by actor. The spot is found where the bed is loaded; a player far from the home it shows is warped
/// beside the host's bed (in the same house) for the night and moved beside its home's bed as the night wakes them, once
/// the house has loaded around them. A home with no bed: beside the host's bed, as before. With several beds, the one nearest
/// the player.
/// </summary>
internal static class HomeBeds
{
    /// <summary>Nights this game's player slept beside a bed of its own shown home, for the status.</summary>
    public static int SleptHere { get; private set; }

    public static string Last { get; private set; } = "";

    /// <summary>A client in a shared world whose game shows another home than the host's.</summary>
    public static bool Wanted =>
        WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost && !HomeRules.Same(HomeRules.ShownKey, HomeRules.HostHome);

    /// <summary>
    /// This player's spot beside a bed of the home this game shows, if one is loaded: the bed inside the homestead (those of
    /// other homes are switched off here) nearest this player's hobbit (the game picks one of a home's beds at random), the
    /// spot by this player's place among the clients showing this home.
    /// </summary>
    public static bool TryFind(out NightPlan.BedSpot spot, out string how)
    {
        spot = null;
        how = null;
        Vector3 me = Singleton<TotS.PlayerManager>.TryGetInstance(out TotS.PlayerManager players) && players?.ActivePlayer != null
            ? players.ActivePlayer.transform.position
            : Vector3.zero;
        List<DayTransitionTrigger> beds = Object.FindObjectsOfType<DayTransitionTrigger>()
            .Where(b => b != null && b.isActiveAndEnabled && HomeLayer.InShape(b.transform.position))
            .OrderBy(b => (b.transform.position - me).sqrMagnitude)
            .ToList();
        if (beds.Count == 0)
        {
            return false;
        }

        DayTransitionTrigger bed = beds[0];
        string home = HomeRules.ShownKey;
        int host = WorldActionService.HostActorNumber;
        int local = WorldActionService.LocalActorNumber;
        List<int> sharers = HomeRules.ShownByActor()
            .Where(p => p.Key != host && HomeRules.Same(p.Value, home))
            .Select(p => p.Key)
            .OrderBy(a => a)
            .ToList();
        int index = sharers.IndexOf(local);
        if (index < 0)
        {
            sharers.Add(local);
            index = sharers.Count - 1;
        }

        Vector3 at = bed.transform.position;
        List<NightPlan.BedSpot> spots = RealtimeService.ClockService.SpotsBeside(bed, at, sharers.Count, new Location(at, bed.transform.rotation));
        spot = spots[index];
        spot.Actor = local;
        how = $"beside a bed of {HomeRules.HomeName(home)} at {NightPlan.Fmt(at)} ({beds.Count} bed(s) there), spot {index + 1} of {sharers.Count}";
        return true;
    }

    /// <summary>The night woke this player in its home's bed (for the status and logs).</summary>
    public static void Noted(string how)
    {
        SleptHere++;
        Last = how;
    }
}
