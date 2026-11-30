using System;
using RealtimeService;
using TotS;
using TotS.Areas;
using TotS.Audio;
using TotS.Foraging;
using TotS.Inventory;
using TotS.Items;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Picking a forageable in a shared world (backlog G-13), the first <see cref="IWorldActionHandler"/>. The area's authority
/// decides each pick, the first request wins; the plant goes for everyone with the area loaded; the picked item goes to the
/// picker's backpack (made on the picker's game, in its own ID range, G-09).
/// <list type="bullet">
/// <item>On the authority the game's own <c>ForageableItem.Interact</c> runs as always, and the pick is announced
/// (<c>ForageableItem_Patches</c>).</item>
/// <item>On any other game the Use asks instead (<see cref="RequestPick"/>) and picks nothing; when the authority's result
/// comes back, <see cref="Grant"/> runs the game's own <c>Interact</c> for this player (backpack, "item gained" prompt,
/// foraging club XP, the game's <c>ForageablePicked</c> event and its quests).</item>
/// <item>A refusal is shown as the game shows a Use that does not pick: its failed-pick sound, and its "backpack full"
/// prompt when the reason is no room. The game has no words of its own for "someone else picked it first".</item>
/// </list>
/// Result data: <c>[destroyed: bool]</c> (true: the forageable was destroyed; false: a bush, set not harvestable).
/// </summary>
public sealed class ForagePickHandler : IWorldActionHandler, IWorldActionLateGrant
{
    /// <summary>What the requester's game remembers about its pick until the answer comes.</summary>
    private sealed class PickContext
    {
        public Item Forageable;
        public string Name;
        public Vector3 Position;
        public SFXVariationGroup FailSound;
        public SFXCategoryId FailSoundCategory;
    }

    // While the requester's game runs the game's own Interact for a granted pick
    private static bool s_Granting;

    public WorldActionKind Kind => WorldActionKind.ForagePick;

    /// <summary>True while this mod runs <c>ForageableItem.Interact</c> to give the player a granted pick.</summary>
    public static bool Granting => s_Granting;

    /// <summary>Picks this game asked for, granted, refused, and announced as the authority, since it started.</summary>
    public static int Requested { get; private set; }
    public static int GrantedHere { get; private set; }
    /// <summary>Answers that came after this game had given up on them, acted on late (BUG-89).</summary>
    public static int GrantedLate { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int AnnouncedHere { get; private set; }

    /// <summary>The last refusal shown here, for the status: "Hedge Mustard: gone (refused by Player1)".</summary>
    public static string LastRefusal { get; private set; } = "";

    public static Item FindItem(ulong id)
    {
        return Singleton<ItemManager>.TryGetInstance(out ItemManager items) && items != null && items.TryGetItem(ItemID.Create(id), out Item item) ? item : null;
    }

    /// <summary>The forageable's display name, for logs.</summary>
    public static string NameOf(Item item)
    {
        ItemType harvest = item?.GetAspect<ForageableAspect>()?.HarvestItemType;
        return harvest != null ? harvest.name : item?.ItemType != null ? item.ItemType.name : "?";
    }

    // ------------------------------------------------------------------ the requester (a game that does not decide the area)

    /// <summary>
    /// Prefix half on a game that does not decide the forageable's area: asks the area's authority and picks nothing now.
    /// Returns whether the game's own Interact should run after all (only when it would pick nothing anyway).
    /// </summary>
    public static bool RequestPick(ForageableItem forageable, Item item, string areaKey, string areaName, string home = null)
    {
        ForageableAspect.Instance aspect = item.GetAspect<ForageableAspect.Instance>();
        if (aspect == null || !aspect.IsHarvestable())
        {
            return false; // the game's Use only gets here for a harvestable one; nothing to ask for
        }

        if (!forageable.CheckSpaceInInventory())
        {
            return true; // the game's own Interact refuses it (no room) as it always does
        }

        ulong id = item.ID;
        if (WorldActionService.HasPending(WorldActionKind.ForagePick, id))
        {
            return false; // asked already: the answer is on its way
        }

        InteractableItem interactable = forageable.GetComponentInParent<InteractableItem>();
        PickContext context = new PickContext
        {
            Forageable = item,
            Name = NameOf(item),
            Position = forageable.transform.position,
            FailSound = interactable != null ? interactable.m_HandsFailureInteractSound : null,
            FailSoundCategory = interactable != null && interactable.m_SoundPlayer != null ? interactable.m_SoundPlayer.m_CategoryId : null,
        };

        if (WorldActionService.Request(WorldActionKind.ForagePick, areaKey, areaName, id, Array.Empty<byte>(), context, home))
        {
            Requested++;
        }

        return false;
    }

    // ------------------------------------------------------------------ the authority

    public string Validate(WorldAction action, out string reasonCode)
    {
        Item item = FindItem(action.Target);
        ForageableAspect.Instance aspect = item?.GetAspect<ForageableAspect.Instance>();
        if (item == null || aspect == null)
        {
            reasonCode = WorldAction.Reasons.Gone;
            return "the forageable is gone (picked already)";
        }

        if (!aspect.IsHarvestable())
        {
            reasonCode = WorldAction.Reasons.Gone;
            return $"the {NameOf(item)} has been picked already";
        }

        if (item.ContextGameObject == null)
        {
            reasonCode = WorldAction.Reasons.Gone;
            return $"the {NameOf(item)} is not in the world here";
        }

        reasonCode = null;
        return null;
    }

    public byte[] Apply(WorldAction request)
    {
        Item item = FindItem(request.Target);
        bool destroyed = DoWorldHalf(item, item.GetAspect<ForageableAspect.Instance>().DestroyOnHarvest());
        return new[] { destroyed ? (byte)1 : (byte)0 };
    }

    /// <summary>The plant's half of a pick, as <c>ForageableItem.Interact</c> does it: destroyed, or (a bush) not harvestable.</summary>
    private static bool DoWorldHalf(Item item, bool destroy)
    {
        ForageableAspect.Instance aspect = item.GetAspect<ForageableAspect.Instance>();
        if (destroy)
        {
            ForageableItem forageable = item.ContextGameObject != null ? item.ContextGameObject.GetComponentInChildren<ForageableItem>() : null;
            forageable?.OnInteractSuccessful?.Invoke(); // the beehive shows itself empty
            Singleton<ItemManager>.Instance.DestroyItem(item);
            return true;
        }

        aspect?.SetHarvestable(false);
        return false;
    }

    /// <summary>The authority's own player picked with the game's code (postfix of Interact): tell everyone.</summary>
    public static void AnnounceOwnPick(ulong id, string areaKey, string areaName, bool destroyed, string name, string home = null)
    {
        AnnouncedHere++;
        WorldActionService.Announce(WorldActionKind.ForagePick, areaKey, areaName, id, new[] { destroyed ? (byte)1 : (byte)0 }, home: home);
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        Item item = FindItem(result.Target);
        ForageableAspect.Instance aspect = item?.GetAspect<ForageableAspect.Instance>();
        if (aspect == null)
        {
            return; // done here already, or this game never had it
        }

        bool destroyed = result.Data != null && result.Data.Length > 0 && result.Data[0] != 0;
        if (destroyed)
        {
            DoWorldHalf(item, true);
        }
        else if (aspect.IsHarvestable())
        {
            aspect.SetHarvestable(false);
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        PickContext context = requestContext as PickContext;
        Item item = FindItem(result.Target);
        ForageableAspect.Instance aspect = item?.GetAspect<ForageableAspect.Instance>();
        ForageableItem forageable = item?.ContextGameObject != null ? item.ContextGameObject.GetComponentInChildren<ForageableItem>() : null;
        if (forageable != null && aspect != null && aspect.IsHarvestable())
        {
            // The game's own pick, for this player: the item into its inventory with the "item gained" prompt, the plant
            // destroyed (or the bush emptied), club XP and the ForageablePicked event
            s_Granting = true;
            try
            {
                forageable.Interact(null);
            }
            finally
            {
                s_Granting = false;
            }

            if (FindItem(result.Target) == null || !aspect.IsHarvestable())
            {
                GrantedHere++;
                return;
            }

            // Interact gives nothing when the item no longer fits: the plant is gone for everyone all the same
            RefusedHere++;
            LastRefusal = $"{NameOf(item)}: granted, but the backpack filled up meanwhile";
            ShowBackpackFull();
            Debug.LogWarning($"[ForagePick] {result}: granted, but the item no longer fits this player's inventory; the plant is gone for everyone.");
            return;
        }

        // The plant is no longer shown here (its area unloaded meanwhile): make the item from what the pick saw
        Item source = item ?? context?.Forageable;
        ItemType harvestType = source?.GetAspect<ForageableAspect>()?.HarvestItemType;
        if (harvestType == null)
        {
            Debug.LogWarning($"[ForagePick] {result}: granted, but this game no longer knows what it was; nothing given.");
            return;
        }

        int quality = source.GetAspect<QualityAspect.Instance>()?.Quality ?? 1;
        Variation variation = harvestType.HasAspect(typeof(QualityAspect)) ? new Variation(harvestType, quality) : Variation.Default(harvestType);
        TotS.Inventory.Inventory inventory = Singleton<TotS.Inventory.InventoryManager>.Instance.GetInventory(harvestType.GetAspect<StorageAspect>().DefaultInventory);
        if (inventory == null || !inventory.CanAdd(variation))
        {
            RefusedHere++;
            LastRefusal = $"{harvestType.name}: granted, but the backpack filled up meanwhile";
            ShowBackpackFull();
            return;
        }

        Item picked = variation.CreateItem();
        inventory.Add(picked, showGainedItemPrompt: true);
        Singleton<ForagingManager>.Instance.NewForageablePickedEvent(picked);
        GrantedHere++;
    }

    /// <summary>
    /// BUG-89 (E-6.2): the authority picked it for this player after this game had given up on the answer: the plant is gone
    /// for everyone (ApplyResult), so the item is this player's, as <see cref="Grant"/> gives it.
    /// </summary>
    public void GrantLate(WorldAction result, object requestContext)
    {
        GrantedLate++;
        Debug.LogWarning($"[ForagePick] {result}: the answer came after this game had given up on it; picking now.");
        Grant(result, requestContext);
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        PickContext context = requestContext as PickContext;
        RefusedHere++;
        string name = context?.Name ?? $"item {refusal.Target}";
        LastRefusal = $"{name}: {refusal.ReasonCode} ({refusal.Reason}" + (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        if (refusal.ReasonCode == WorldAction.Reasons.NoRoom)
        {
            ShowBackpackFull();
        }

        // The game's failed-pick sound, where the plant was
        string sound = "this forageable has no failed-pick sound";
        if (context?.FailSound != null && context.FailSoundCategory != null && SFXController.Instance != null)
        {
            Clip clip = context.FailSound.GetRandomClip();
            if (clip != null)
            {
                SFXController.Instance.Play(clip, context.Position, context.FailSoundCategory);
                sound = $"played the game's failed-pick sound {clip.name}";
            }
        }

        LastRefusal += "; " + sound;
        Debug.Log($"[ForagePick] This player's pick of the {name} was refused: {refusal.ReasonCode} ({refusal.Reason}); {sound}.");
    }

    private static void ShowBackpackFull()
    {
        try
        {
            Singleton<GameManager>.Instance?.GameUI?.BackpackCapacityPrompt?.BackpackFull();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ForagePick] Could not show the backpack-full prompt: " + e.Message);
        }
    }
}
