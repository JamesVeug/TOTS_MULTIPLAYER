using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using TotS.Audio;
using TotS.Inventory;
using TotS.Items;
using TotS.UI;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Giving items to another player from the game's own backpack screen (backlog G-16). The game has no player-to-player
/// exchange; in the base game, choosing an item in the backpack (the grid's pick: click, or the confirm button) does
/// something only for a seed (planting). With another player's hobbit within <see cref="GiftHandler.GiveRange"/> metres:
/// <list type="bullet">
/// <item>selecting an item that can be given shows the screen's own "use" hint as "Give to <i>name</i>";</item>
/// <item>choosing it opens the screen's own quantity picker (as its trash does, with the transfer look), up to the stack's
/// count; confirming it gives that many to the nearest player (<see cref="GiftHandler.Give"/>), closing it gives nothing.</item>
/// </list>
/// Seeds, quest items, the fishing screen and items the game does not let the player throw away keep the game's behaviour.
/// </summary>
[HarmonyPatch]
public static class BackpackInventoryScreen_Patches
{
    // The screen with the give picker open, the stack it was opened for and who gets it
    private static BackpackInventoryScreen s_Screen;
    private static List<Item> s_Stack = new List<Item>();
    private static string s_ToUser;
    private static string s_ToName;

    /// <summary>The last thing the screen's give did, for the status.</summary>
    public static string LastScreenGive { get; private set; } = "";

    private static bool OnBackpackTab(BackpackInventoryScreen screen) =>
        screen != null && screen.GetType() == typeof(BackpackInventoryScreen) && screen.m_ActiveState == BackpackInventoryScreen.ActiveState.BackpackItems;

    /// <summary>An item a player may give away: not a seed (the game plants those), and one the game lets them throw away.</summary>
    public static bool CanGive(Item item)
    {
        return item?.ItemType != null && item.GetAspect<SeedAspect>() == null && Singleton<ItemManager>.Instance.CanTrash(item.ItemType);
    }

    // A-17: the name over their hobbit (its hobbit name), else their name in the room
    private static string PlayerName(IPlayer player) =>
        RemotePlayer.Find(player?.UserID)?.TagName ?? (string.IsNullOrEmpty(player?.Name) ? "actor " + player?.ActorID : player.Name);

    [HarmonyPatch(typeof(BackpackInventoryScreen), nameof(BackpackInventoryScreen.OnGridSelectionChanged))]
    [HarmonyPostfix]
    private static void AfterSelectionChanged(BackpackInventoryScreen __instance, int selectedIndex)
    {
        try
        {
            // Not skipped while the picker flag is set: the screen re-selects the cell as its picker closes, a frame before
            // it clears the flag, and the hint would be gone until the next selection
            if (!OnBackpackTab(__instance) || selectedIndex < 0 ||
                !__instance.m_Grid.InventoryLayoutGroup.TryGetVisualElementAt(selectedIndex, out var cell) || !CanGive(cell?.IndexItem?.Top))
            {
                return;
            }

            (IPlayer player, float distance)? near = GiftHandler.NearestPlayer(GiftHandler.GiveRange);
            if (near == null)
            {
                return;
            }

            __instance.m_UseableToolTip.Active = true;
            __instance.m_UseableToolTip.Enabled = true;
            __instance.m_UseableToolTip.SetVariable("usage", "Give to " + PlayerName(near.Value.player));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Gift] Backpack screen: could not show the give hint: " + e.Message);
        }
    }

    [HarmonyPatch(typeof(BackpackInventoryScreen), nameof(BackpackInventoryScreen.OnPick))]
    [HarmonyPrefix]
    private static bool BeforePick(BackpackInventoryScreen __instance, IGridItem pickedItem)
    {
        try
        {
            return !TryOpenGivePicker(__instance, pickedItem);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Gift] Backpack screen: could not open the give picker: " + e);
            return true;
        }
    }

    [HarmonyPatch(typeof(BackpackInventoryScreen), nameof(BackpackInventoryScreen.OnDisable))]
    [HarmonyPostfix]
    private static void AfterDisable(BackpackInventoryScreen __instance)
    {
        if (s_Screen != null && s_Screen == __instance)
        {
            __instance.m_QuantityPicker.ValueSelected -= OnGiveCount;
            s_Screen = null;
        }
    }

    /// <summary>
    /// The pick of an item that can be given, with another player near: opens the screen's quantity picker for a gift, as
    /// its own trash does (the screen's "picker open" state, so its close button closes the picker first). False to leave
    /// the pick to the game.
    /// </summary>
    private static bool TryOpenGivePicker(BackpackInventoryScreen screen, IGridItem picked)
    {
        if (!OnBackpackTab(screen) || screen.m_Trashing || s_Screen != null || picked?.IndexItem == null || picked.IndexItem.Count <= 0 ||
            !CanGive(picked.IndexItem.Top))
        {
            return false;
        }

        (IPlayer player, float distance)? near = GiftHandler.NearestPlayer(GiftHandler.GiveRange);
        if (near == null)
        {
            return false;
        }

        s_Screen = screen;
        s_Stack = picked.IndexItem.Items.Where(i => i != null).ToList();
        s_ToUser = near.Value.player.UserID;
        s_ToName = PlayerName(near.Value.player);

        QuantityPickerUI picker = screen.m_QuantityPicker;
        picker.gameObject.SetActive(true);
        SFXController.Instance.PlayGlobalUISound(Singleton<AudioManager>.Instance.AudioLibrary.InventoryUISfxCollection.TrashMenuOpen);
        picker.InitQualityPicker(s_Stack.Count, "INVENTORY_USAGE_TRANSFER", QuantityPickerUI.QuantityPickerContext.Transfer);
        picker.ValueSelected += OnGiveCount;
        picker.gameObject.transform.position = picked.GameObject.transform.position + new Vector3(0f, -80f, 0f);
        screen.m_Grid.PauseGridInteraction(paused: true, focusSelectedItem: true);
        screen.m_CloseToolTip.TipKey = "INVENTORY_TOOLTIP_CANCEL";
        screen.m_Trashing = true;
        LastScreenGive = $"picker open: {s_Stack.Count} {GiftHandler.NameOf(s_Stack[0])} for {s_ToName} ({near.Value.distance:0.0} m away)";
        Debug.Log($"[Gift] Backpack screen: {LastScreenGive}.");
        return true;
    }

    /// <summary>The quantity picker answered: a count gives that many; -1 (closed) gives nothing, and the screen's close ends the picker state itself.</summary>
    private static void OnGiveCount(int count)
    {
        BackpackInventoryScreen screen = s_Screen;
        s_Screen = null;
        if (screen == null)
        {
            return;
        }

        screen.m_QuantityPicker.ValueSelected -= OnGiveCount;
        if (count <= 0)
        {
            LastScreenGive = "picker closed: nothing given";
            return;
        }

        try
        {
            TotS.Inventory.Inventory backpack = Singleton<TotS.Inventory.InventoryManager>.Instance.Backpack;
            List<Item> items = s_Stack.Where(i => backpack.Items.Contains(i)).Take(count).ToList();
            IPlayer receiver = WorldActionService.PlayerByUserId(s_ToUser);
            string refusal = receiver == null ? $"{s_ToName} is not in the room any more" : GiftHandler.Give(items, receiver, "backpack screen", out _);
            LastScreenGive = refusal == null ? $"gave {items.Count} {GiftHandler.NameOf(items.FirstOrDefault())} to {s_ToName}" : "not given: " + refusal;
            Debug.Log($"[Gift] Backpack screen: {LastScreenGive}.");
        }
        catch (Exception e)
        {
            LastScreenGive = "failed: " + e.Message;
            Debug.LogError("[Gift] Backpack screen: the gift failed: " + e);
        }
        finally
        {
            screen.CancelTrashing();
        }
    }
}
