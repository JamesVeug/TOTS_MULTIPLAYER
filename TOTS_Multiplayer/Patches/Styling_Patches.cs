using System;
using HarmonyLib;
using TotS.Styling;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The styling screen's "Apply here" (and "apply to the room") commit (A-12, <see cref="StylingSync"/>): the game saves the
/// style on the surface (and the room's others of its category) and removes the category's universal style; in a shared world
/// the change then goes to the host (announced there, asked of it on a client).
/// </summary>
[HarmonyPatch(typeof(StylingManager), nameof(StylingManager.ApplyStyleLocally))]
public static class StylingManager_ApplyStyleLocally_Patch
{
    [HarmonyPrefix]
    public static void Prefix(StylingManager __instance, bool applyToEntireRoom, out StylingSync.Commit __state)
    {
        __state = null;
        try
        {
            __state = StylingSync.BeforeCommit(__instance, applyToEntireRoom, everywhere: false);
        }
        catch (Exception e)
        {
            Debug.LogError("[Styling] Before applying a style: " + e);
        }
    }

    [HarmonyPostfix]
    public static void Postfix(StylingManager __instance, StylingSync.Commit __state)
    {
        try
        {
            StylingSync.AfterCommit(__instance, __state);
        }
        catch (Exception e)
        {
            Debug.LogError("[Styling] Telling a style applied here: " + e);
        }
    }
}

/// <summary>
/// The styling screen's "Apply everywhere" commit (A-12): the game styles the room, then every surface of the category in
/// every other unlocked room, and sets the category's universal style. One change for the whole commit (the
/// <c>ApplyStyleLocally</c> it runs first is part of it).
/// </summary>
[HarmonyPatch(typeof(StylingManager), nameof(StylingManager.ApplyStyleEverywhere))]
public static class StylingManager_ApplyStyleEverywhere_Patch
{
    [HarmonyPrefix]
    public static void Prefix(StylingManager __instance, out StylingSync.Commit __state)
    {
        __state = null;
        try
        {
            __state = StylingSync.BeforeCommit(__instance, entireRoom: true, everywhere: true);
        }
        catch (Exception e)
        {
            Debug.LogError("[Styling] Before applying a style everywhere: " + e);
        }
    }

    [HarmonyPostfix]
    public static void Postfix(StylingManager __instance, StylingSync.Commit __state)
    {
        try
        {
            StylingSync.AfterCommit(__instance, __state);
        }
        catch (Exception e)
        {
            Debug.LogError("[Styling] Telling a style applied everywhere: " + e);
        }
    }

    [HarmonyFinalizer]
    public static void Finalizer(StylingSync.Commit __state)
    {
        StylingSync.EndEverywhere(__state);
    }
}

/// <summary>
/// The game's set-up as its player opens the styling screen on a surface (A-12): the category's surfaces in the room get the
/// universal style, or the touched surface's, and are saved. Usually nothing changes; when something does, it is sent like a
/// commit.
/// </summary>
[HarmonyPatch(typeof(StylingManager), nameof(StylingManager.SetupPrefabAndColourStyles))]
public static class StylingManager_SetupPrefabAndColourStyles_Patch
{
    [HarmonyPrefix]
    public static void Prefix(StylingManager __instance, out StylingSync.Commit __state)
    {
        __state = null;
        try
        {
            __state = StylingSync.BeforeSetup(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[Styling] Before the styling screen's set-up: " + e);
        }
    }

    [HarmonyPostfix]
    public static void Postfix(StylingManager __instance, StylingSync.Commit __state)
    {
        try
        {
            StylingSync.AfterSetup(__instance, __state);
        }
        catch (Exception e)
        {
            Debug.LogError("[Styling] Telling the styling screen's set-up: " + e);
        }
    }
}
