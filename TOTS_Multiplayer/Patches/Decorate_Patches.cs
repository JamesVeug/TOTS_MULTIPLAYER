using System;
using HarmonyLib;
using TotS;
using TotS.Input;
using TotS.Items;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;

namespace Multiplayer;

/// <summary>
/// Taking a placeable into the hand (G-18, <see cref="DecorTakeHandler"/>): <c>DecorationUtils.UnstashAndDecorate</c> is what
/// the storage page's pick, the duplicate button and the chain after a placement run. Out of a household inventory the host
/// takes it and announces it; a client asks and takes nothing (the callers ignore the result; its Grant runs this again).
/// </summary>
[HarmonyPatch(typeof(DecorationUtils), nameof(DecorationUtils.UnstashAndDecorate))]
public static class DecorationUtils_UnstashAndDecorate_Patch
{
    [HarmonyPrefix]
    public static bool Prefix(Item item, GameInventory inventory, ref Placeable unstashedPlaceable, DecorateInput.GrabInfo grabInfo, ref bool __result, out bool __state)
    {
        __state = false;
        try
        {
            if (DecorSync.BeforeUnstash(item, inventory, grabInfo, out __state))
            {
                return true;
            }
        }
        catch (Exception e)
        {
            Debug.LogError("[Decor] Taking an item into the hand: " + e);
            return true;
        }

        unstashedPlaceable = null;
        __result = false;
        return false;
    }

    [HarmonyPostfix]
    public static void Postfix(Item item, GameInventory inventory, bool __result, bool __state)
    {
        if (!__state || !__result)
        {
            return;
        }

        try
        {
            DecorTakeHandler.AnnounceOwn(item, inventory);
        }
        catch (Exception e)
        {
            Debug.LogError("[Decor] Announcing a take: " + e);
        }
    }
}

/// <summary>
/// The chain after a placement from storage (G-18): a client does not take the next item of the kind out of a household
/// inventory in the middle of its placement (it would have to ask the host first); the move ends as the game's own does when
/// none is left.
/// </summary>
[HarmonyPatch(typeof(DecorateInput.Moving), nameof(DecorateInput.Moving.CanDecorateAgain))]
public static class DecorateInputMoving_CanDecorateAgain_Patch
{
    [HarmonyPostfix]
    public static void Postfix(ref bool __result, ref GameInventory inventory, ref Item newItemToPlace)
    {
        try
        {
            if (__result && !DecorSync.AllowChain(inventory, newItemToPlace))
            {
                __result = false;
                inventory = null;
                newItemToPlace = null;
            }
        }
        catch (Exception e)
        {
            Debug.LogError("[Decor] The chain after a placement: " + e);
        }
    }
}

/// <summary>
/// Putting a placeable down (G-18, <see cref="DecorPlaceHandler"/>): <c>Placeable.InternalMoveEnd</c> ends every move in
/// decorate mode, placed or put back. A placement from the hand or a move to a new place goes to the area's authority.
/// </summary>
[HarmonyPatch(typeof(Placeable), nameof(Placeable.InternalMoveEnd))]
public static class Placeable_InternalMoveEnd_Patch
{
    [HarmonyPrefix]
    public static void Prefix(Placeable __instance, out DecorSync.MoveStart __state)
    {
        __state = null;
        try
        {
            __state = DecorSync.BeforeMoveEnd(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError("[Decor] Before a move's end: " + e);
        }
    }

    [HarmonyPostfix]
    public static void Postfix(Placeable __instance, DecorSync.MoveStart __state)
    {
        if (__state == null)
        {
            return;
        }

        try
        {
            DecorSync.AfterMoveEnd(__instance, __state);
        }
        catch (Exception e)
        {
            Debug.LogError("[Decor] After a move's end: " + e);
        }
    }
}

/// <summary>
/// Putting a placeable away with the stash button (G-18, <see cref="DecorStashHandler"/>): <c>Placeable.InternalStashed</c>
/// puts it into its inventory (the storage, or the one its storage aspect names), for a placed item and the one in hand.
/// </summary>
[HarmonyPatch(typeof(Placeable), nameof(Placeable.InternalStashed))]
public static class Placeable_InternalStashed_Patch
{
    [HarmonyPrefix]
    public static void Prefix(Placeable __instance, out Item __state)
    {
        __state = null;
        try
        {
            Item item = __instance.Item;
            __state = !DecorSync.Applying && DecorSync.Shared && DecorSync.Handles(item) ? item : null;
        }
        catch (Exception e)
        {
            Debug.LogError("[Decor] Before a stash: " + e);
        }
    }

    [HarmonyPostfix]
    public static void Postfix(Item __state)
    {
        if (__state == null)
        {
            return;
        }

        try
        {
            DecorSync.AfterStash(__state);
        }
        catch (Exception e)
        {
            Debug.LogError("[Decor] After a stash: " + e);
        }
    }
}

/// <summary>
/// A move from storage cancelled (G-18, <see cref="DecorStashHandler"/>): <c>Placeable.Stash</c> puts the item back into the
/// inventory it came from.
/// </summary>
[HarmonyPatch(typeof(Placeable), nameof(Placeable.Stash), new Type[0])]
public static class Placeable_Stash_Patch
{
    [HarmonyPrefix]
    public static void Prefix(Placeable __instance, out Item __state)
    {
        __state = null;
        try
        {
            Item item = __instance.Item;
            __state = !DecorSync.Applying && DecorSync.Shared && DecorSync.Handles(item) ? item : null;
        }
        catch (Exception e)
        {
            Debug.LogError("[Decor] Before putting an item back: " + e);
        }
    }

    [HarmonyPostfix]
    public static void Postfix(Item __state)
    {
        if (__state == null)
        {
            return;
        }

        try
        {
            DecorSync.AfterStash(__state);
        }
        catch (Exception e)
        {
            Debug.LogError("[Decor] After putting an item back: " + e);
        }
    }
}
