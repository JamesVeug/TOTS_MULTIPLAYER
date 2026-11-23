using System;
using System.Collections.Generic;
using System.Linq;
using RealtimeService;
using TotS.Items;
using TotS.UI;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// The household's quest items (backlog A-01, second slice): the game's Quest inventory (the packages, Nefi's tongs, the
/// spiky sticks, Old Noakes' trousers, the bowls, the Mathom, Hobson's fork) belongs to the story, which is the household's,
/// so it is one inventory for every player, the host's like every household inventory (G-15).
/// <list type="bullet">
/// <item>The game changes it in many places, each on the game of the player who acts: a quest forageable picked (G-13: the
/// picker's game makes the item), a pick-up quest activity, a reward (A-05), a hand-in at a villager (the gift screen takes the
/// item out), a quest's cost taken (a dialogue's script, <c>QuestTakeQuestCostsItemsOnActivate</c>), the story's swaps of a
/// quest item for a decoration (on the host's quest flow).</item>
/// <item>So this watches the inventory itself rather than each of those: whenever it changes on a game in a shared world
/// (<c>Inventory.DoChanged</c>), what came in and what went out since the room last agreed is told, not asked
/// (<see cref="StorageMove.Op.Add"/> with the items' records, <see cref="StorageMove.Op.Taken"/>): the host announces its own,
/// a client tells the host, which repeats it and tells everyone.</item>
/// <item>The room's own changes (<see cref="StorageMoveHandler"/> applying a result) are applied quietly
/// (<see cref="Quiet"/>); a hand-in screen holds what it picks until the gift is confirmed or the screen closes (a pick can be
/// undone), so only the items handed over are told.</item>
/// </list>
/// </summary>
public static class QuestItems
{
    private static GameInventoryManager s_Manager;
    private static HashSet<ulong> s_Known;

    // The type of each item last seen in the inventory (a taken item may be destroyed before it is told)
    private static readonly Dictionary<ulong, string> s_Names = new Dictionary<ulong, string>();
    private static int s_Quiet;
    private static CostSelectionUI s_HandIn;

    // ---- counts for the status
    public static int AddsTold { get; private set; }
    public static int ItemsAddedTold { get; private set; }
    public static int TakesTold { get; private set; }
    public static int ItemsTakenTold { get; private set; }
    public static int HandIns { get; private set; }
    public static int Rebased { get; private set; }
    public static string Last { get; private set; } = "";

    public static bool IsQuestInventory(string inventoryId) => string.Equals(inventoryId, GameInventoryManager.kQuestInventoryID, StringComparison.OrdinalIgnoreCase);

    private static bool TryGetQuest(out GameInventoryManager manager, out GameInventory quest)
    {
        quest = null;
        if (!GameInventoryManager.TryGetInstance(out manager) || manager == null)
        {
            return false;
        }

        quest = manager.Quest;
        return quest != null;
    }

    private static HashSet<ulong> IdsOf(GameInventory quest)
    {
        HashSet<ulong> ids = new HashSet<ulong>();
        foreach (Item item in quest.Items)
        {
            if (item != null)
            {
                ids.Add(item.ID);
                if (item.ItemType != null)
                {
                    s_Names[item.ID] = item.ItemType.name;
                }
            }
        }

        return ids;
    }

    /// <summary>The room's change being applied here: what it does to the Quest inventory is the room's already.</summary>
    public static IDisposable Quiet()
    {
        s_Quiet++;
        return new QuietScope();
    }

    private sealed class QuietScope : IDisposable
    {
        private bool m_Done;

        public void Dispose()
        {
            if (m_Done)
            {
                return;
            }

            m_Done = true;
            s_Quiet = Math.Max(0, s_Quiet - 1);
            if (s_Quiet == 0 && s_Known != null && TryGetQuest(out GameInventoryManager manager, out GameInventory quest) && manager == s_Manager)
            {
                s_Known = IdsOf(quest);
            }
        }
    }

    /// <summary>Every frame: the baseline when the world becomes shared (or is another world), nothing kept outside one.</summary>
    public static void Tick()
    {
        if (!WorldActionService.InSharedWorld || !TryGetQuest(out GameInventoryManager manager, out GameInventory quest))
        {
            s_Known = null;
            s_Manager = null;
            s_HandIn = null;
            s_Names.Clear();
            return;
        }

        if (s_Known == null || s_Manager != manager)
        {
            s_Manager = manager;
            s_Known = IdsOf(quest);
            s_HandIn = null;
            Rebased++;
            return;
        }

        if (s_HandIn != null && !s_HandIn.isActiveAndEnabled)
        {
            EndHandIn(s_HandIn, "the hand-in screen closed");
        }
    }

    /// <summary>Postfix of <c>Inventory.DoChanged</c>: the Quest inventory changed here.</summary>
    public static void OnChanged(GameInventory inventory)
    {
        if (s_Known == null || inventory == null || !IsQuestInventory(inventory.ID) || !WorldActionService.InSharedWorld ||
            !TryGetQuest(out GameInventoryManager manager, out GameInventory quest) || inventory != quest || manager != s_Manager)
        {
            return;
        }

        if (s_Quiet > 0 || s_HandIn != null)
        {
            return; // the room's own change (the baseline follows it), or a hand-in still choosing
        }

        TellChanges(quest, "changed here");
    }

    /// <summary>A hand-in screen opens (<c>CostSelectionUI.InitialiseCostSelection</c>): its picks are held until it ends.</summary>
    public static void BeginHandIn(CostSelectionUI screen)
    {
        if (s_Known == null || screen == null || !TryGetQuest(out _, out GameInventory quest))
        {
            return;
        }

        TellChanges(quest, "before a hand-in");
        s_HandIn = screen;
    }

    /// <summary>The hand-in is confirmed or its screen closes: what left the Quest inventory was handed over.</summary>
    public static void EndHandIn(CostSelectionUI screen, string why)
    {
        if (s_HandIn == null || screen != null && screen != s_HandIn)
        {
            return;
        }

        s_HandIn = null;
        if (s_Known != null && TryGetQuest(out _, out GameInventory quest))
        {
            HandIns++;
            TellChanges(quest, why);
        }
    }

    private static void TellChanges(GameInventory quest, string why)
    {
        HashSet<ulong> now = IdsOf(quest);
        List<ulong> added = now.Where(id => !s_Known.Contains(id)).OrderBy(id => id).ToList();
        List<ulong> taken = s_Known.Where(id => !now.Contains(id)).OrderBy(id => id).ToList();
        s_Known = now;
        if (added.Count == 0 && taken.Count == 0)
        {
            return;
        }

        if (added.Count > 0)
        {
            StorageMove move = new StorageMove { Kind = StorageMove.Op.Add, To = quest.ID, Name = NameOf(added[0]) };
            move.Ids.AddRange(added);
            foreach (ulong id in added)
            {
                if (AreaState.TryMakeItemRecord(id, out AreaState.ItemRecord record))
                {
                    move.Records.Add(record);
                }
            }

            AddsTold++;
            ItemsAddedTold += added.Count;
            StorageMoveHandler.Tell(move);
            Note($"{move} ({why}): told.");
        }

        if (taken.Count > 0)
        {
            StorageMove move = new StorageMove { Kind = StorageMove.Op.Taken, From = quest.ID, Name = NameOf(taken[0]) };
            move.Ids.AddRange(taken);
            foreach (ulong id in taken)
            {
                s_Names.Remove(id);
            }

            TakesTold++;
            ItemsTakenTold += taken.Count;
            StorageMoveHandler.Tell(move);
            Note($"{move} ({why}): told.");
        }
    }

    private static string NameOf(ulong id)
    {
        Item item = ForagePickHandler.FindItem(id);
        return item?.ItemType != null ? item.ItemType.name : s_Names.TryGetValue(id, out string name) ? name : "quest item";
    }

    private static void Note(string line)
    {
        Last = $"{DateTime.Now:HH:mm:ss} {line}";
        Debug.Log("[QuestItems] " + line);
    }

    /// <summary>For multiplayer_quests and the status.</summary>
    public static object Report() => new
    {
        watching = s_Known != null,
        known = s_Known?.Count,
        handInOpen = s_HandIn != null,
        addsTold = AddsTold,
        itemsAddedTold = ItemsAddedTold,
        takesTold = TakesTold,
        itemsTakenTold = ItemsTakenTold,
        handIns = HandIns,
        rebased = Rebased,
        last = Last,
    };
}
