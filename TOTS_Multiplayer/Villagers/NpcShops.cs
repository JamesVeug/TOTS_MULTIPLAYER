using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TotS.BuySell;
using TotS.Character.NPCCharacter;
using TotS.Character.NPCCharacter.Scheduling;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A puppet works a shop as its driver does (BUG-72). The game makes a villager a shop's shopkeeper while it operates the shop's
/// counter (<c>BuySellActivator.ActivateShop</c>: <c>BuySellController.RegisterShopkeep</c>, and the counter's
/// <c>ServiceBell.RegisterNPC</c>, which turns the bell into the villager's Talk). A puppet runs no activity, so without this a
/// client never has a shopkeeper: its bells only call the villager over, and a talk to a shopkeeper offers no shop (the
/// dialogue's shop option needs <c>NPCHub.IsShopkeep</c>). The driver sends which shop the villager keeps (<see cref="NpcEntry.Shop"/>);
/// a game showing it registers it with that shop and bell, and takes it off again when the driver's does, the villager goes
/// back to the pool, or this game drives it again.
/// </summary>
public static class NpcShops
{
    private static readonly Dictionary<BuySellController, uint> s_KeyOf = new Dictionary<BuySellController, uint>();
    private static readonly Dictionary<uint, BuySellController> s_ByKey = new Dictionary<uint, BuySellController>();

    // The shops and counters enabled now, kept by their own OnEnable and OnDisable (BuySellController_Patches): a villager
    // packet names a shop at least once a second, and a FindObjectsOfType for one not loaded here took about 52 ms each time
    private static readonly HashSet<BuySellController> s_Live = new HashSet<BuySellController>();
    private static readonly HashSet<BuySellActivator> s_Counters = new HashSet<BuySellActivator>();
    private static bool s_Seeded;

    /// <summary>Shopkeepers registered on puppets so far, and taken off again.</summary>
    public static int Registered { get; private set; }

    public static int Deregistered { get; private set; }

    /// <summary>Shops and shop counters enabled on this game now.</summary>
    public static int LiveShops => s_Live.Count;

    public static int LiveCounters => s_Counters.Count;

    /// <summary>A shop or a counter enabled or disabled (the game's <c>OnEnable</c> and <c>OnDisable</c>).</summary>
    public static void NoteShop(BuySellController controller, bool enabled)
    {
        if (controller == null)
        {
            return;
        }

        if (enabled)
        {
            s_Live.Add(controller);
        }
        else
        {
            s_Live.Remove(controller);
        }
    }

    public static void NoteCounter(BuySellActivator counter, bool enabled)
    {
        if (counter == null)
        {
            return;
        }

        if (enabled)
        {
            s_Counters.Add(counter);
        }
        else
        {
            s_Counters.Remove(counter);
        }
    }

    /// <summary>Once: any shop or counter enabled before the patches were applied.</summary>
    private static void Seed()
    {
        if (s_Seeded)
        {
            return;
        }

        s_Seeded = true;
        s_Live.UnionWith(UnityEngine.Object.FindObjectsOfType<BuySellController>());
        s_Counters.UnionWith(UnityEngine.Object.FindObjectsOfType<BuySellActivator>());
    }

    /// <summary>A shop's key in the villager packets: FNV-1a of its controller's place in the scene hierarchy, the same on every game.</summary>
    public static uint KeyOf(BuySellController controller)
    {
        if (controller == null)
        {
            return 0;
        }

        if (!s_KeyOf.TryGetValue(controller, out uint key))
        {
            key = NpcProps.Hash(PathOf(controller.transform));
            if (key == 0)
            {
                key = 1;
            }

            s_KeyOf[controller] = key;
            s_ByKey[key] = controller;
        }

        return key;
    }

    /// <summary>The shop the villager keeps now on this game (0: none).</summary>
    public static uint ShopOf(NPCHub hub)
    {
        NPCDialogue dialogue = hub != null ? hub.Dialogue : null;
        return dialogue != null ? KeyOf(dialogue.ShopController) : 0;
    }

    /// <summary>The loaded shop with this key, or null (its scene is not loaded here).</summary>
    public static BuySellController Find(uint key)
    {
        if (key == 0)
        {
            return null;
        }

        if (s_ByKey.TryGetValue(key, out BuySellController controller) && controller != null)
        {
            return controller;
        }

        Seed();
        s_Live.RemoveWhere(c => c == null);
        foreach (BuySellController gone in s_KeyOf.Keys.Where(c => c == null).ToList())
        {
            s_KeyOf.Remove(gone);
        }

        foreach (BuySellController live in s_Live)
        {
            KeyOf(live);
        }

        return s_ByKey.TryGetValue(key, out controller) && controller != null ? controller : null;
    }

    /// <summary>The service bell on the counter of a shop (its <c>BuySellActivator</c>'s), or null.</summary>
    public static ServiceBell BellOf(BuySellController controller)
    {
        if (controller == null)
        {
            return null;
        }

        Seed();
        s_Counters.RemoveWhere(c => c == null);
        foreach (BuySellActivator activator in s_Counters)
        {
            if (activator.m_BuySellController == controller)
            {
                return activator.m_ServiceBell;
            }
        }

        return null;
    }

    public static string NameOf(uint key)
    {
        BuySellController controller = Find(key);
        return controller != null ? controller.name : key == 0 ? "none" : $"shop {key:x8} (not loaded here)";
    }

    /// <summary>
    /// A puppet's driver keeps this shop (0: none): the villager is registered with it and its bell here, as the game's
    /// <c>ActivateShop</c> does, or taken off. Called for every packet, so a registration the game dropped (a date change resets
    /// the bell) comes back.
    /// </summary>
    public static void Mirror(NpcSync.Villager villager, NPCHub hub, uint shop)
    {
        if (hub == null)
        {
            return;
        }

        if (villager.MirroredShop != null && (shop == 0 || villager.MirroredShopKey != shop || villager.MirroredHub != hub))
        {
            Drop(villager, "its driver's does not keep it");
        }

        if (shop == 0)
        {
            return;
        }

        BuySellController controller = Find(shop);
        if (controller == null)
        {
            return; // the shop's scene is not loaded here: a later packet registers it
        }

        try
        {
            bool registered = controller.m_Shopkeepers != null && controller.m_Shopkeepers.Contains(hub);
            ServiceBell bell = villager.MirroredBell != null && villager.MirroredShop == controller ? villager.MirroredBell : BellOf(controller);
            bool bellRegistered = bell == null || bell.m_IsNPCRegistered;
            if (registered && bellRegistered && villager.MirroredShop == controller)
            {
                return;
            }

            controller.RegisterShopkeep(hub);
            if (bell != null && hub.NPCInfo != null && hub.NPCInfo.Version != null)
            {
                bell.RegisterNPC(hub.NPCInfo.Version.ID);
            }

            if (villager.MirroredShop != controller)
            {
                Registered++;
                NpcSync.Note($"{villager.Id} keeps {controller.name} on its driver's game: its shopkeeper here too{(bell != null ? " (its bell is its Talk)" : "")}.");
            }

            villager.MirroredShop = controller;
            villager.MirroredShopKey = shop;
            villager.MirroredBell = bell;
            villager.MirroredHub = hub;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[NPCs] {villager.Id}: could not make it {controller.name}'s shopkeeper for its driver: {e.Message}");
        }
    }

    /// <summary>Takes a mirrored shopkeeper off its shop and bell (the game's <c>DeactivateShop</c>).</summary>
    public static void Drop(NpcSync.Villager villager, string why)
    {
        BuySellController controller = villager.MirroredShop;
        ServiceBell bell = villager.MirroredBell;
        NPCHub hub = villager.MirroredHub;
        villager.MirroredShop = null;
        villager.MirroredShopKey = 0;
        villager.MirroredBell = null;
        villager.MirroredHub = null;
        if (controller == null && bell == null)
        {
            return;
        }

        try
        {
            if (controller != null && hub != null)
            {
                controller.DeregisterShopkeep(hub);
            }

            if (bell != null && hub != null && hub.NPCInfo != null && hub.NPCInfo.Version != null)
            {
                bell.DeregisterNPC(hub.NPCInfo.Version.ID);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[NPCs] {villager.Id}: could not take it off its shop: {e.Message}");
        }

        Deregistered++;
        NpcSync.Note($"{villager.Id} is not {(controller != null ? controller.name : "a shop")}'s shopkeeper here any more ({why}).");
    }

    private static string PathOf(Transform transform)
    {
        StringBuilder path = new StringBuilder(transform.name);
        for (Transform parent = transform.parent; parent != null; parent = parent.parent)
        {
            path.Insert(0, parent.name + "/");
        }

        return path.ToString();
    }
}
