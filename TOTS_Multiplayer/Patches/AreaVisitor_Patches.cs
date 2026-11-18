using System.Collections.Generic;
using HarmonyLib;
using TotS.Areas;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A hobbit carries <see cref="AreaVisitor"/>s, and the game's areas (trigger and polygon detectors) find them on any
/// collider that enters, without asking whose hobbit it is (<see cref="FindAreaVisitor"/>). Much of what an area does
/// on entry is about the player of this game: entering a map location (<c>MapLocation</c>), quest conditions "the
/// player is in the area" (<c>IsPlayerInAreaCondition</c>), objects shown or hidden while someone is inside
/// (<c>AreaGameObjectEnabler</c>, which a remote hobbit leaving would undo for the local one), the location music
/// (<c>LocationMusicControl</c> follows the first visitor), the fireplace sound. A remote hobbit's visitors are
/// therefore never found (G-07 audit): each player's own game counts them for its own hobbit. Streaming, which a
/// remote hobbit does take part in on the host (G-06), goes through <c>StreamingAgent</c>, not areas.
/// </summary>
[HarmonyPatch]
public static class AreaVisitor_Patches
{
    [HarmonyPatch(typeof(FindAreaVisitor), nameof(FindAreaVisitor.Find))]
    [HarmonyPrefix]
    private static bool Find_Prefix(Collider other, ref AreaVisitor __result)
    {
        if (RemotePlayer.IsPartOfRemoteHobbit(other))
        {
            __result = null;
            return false;
        }

        return true;
    }

    [HarmonyPatch(typeof(FindAreaVisitor), nameof(FindAreaVisitor.FindAll))]
    [HarmonyPrefix]
    private static bool FindAll_Prefix(Collider other, ref IEnumerable<AreaVisitor> __result)
    {
        if (RemotePlayer.IsPartOfRemoteHobbit(other))
        {
            __result = null;
            return false;
        }

        return true;
    }
}
