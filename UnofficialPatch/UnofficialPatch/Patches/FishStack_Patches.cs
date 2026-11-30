using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TotS;
using TotS.Items;
using UnityEngine;

namespace UnofficialPatch.Patches;

/// <summary>
/// U-01: fish stack up to 5 instead of 1. Every fish the game has (31, Brown Trout to Stone Loach) stacks 1, so each catch
/// takes a backpack slot of its own. An item type's stack size is its <see cref="StorageAspect"/>'s (a ScriptableObject
/// shared by reference); as the game registers its item types, every type with a <see cref="FishableAspect"/> gets a stack
/// size of 5. A storage aspect another kind of item also uses is copied for the fish first, so only fish change.
/// A stack is items of one type, quality and flavour; a fish's weight is its own and is not part of it, so five trout of
/// one quality stack whatever they weigh, each keeping its weight. Saves hold items, not stacks: without this mod each fish
/// is a stack of its own again and nothing is lost.
/// </summary>
[HarmonyPatch]
public static class FishStack_Patches
{
    public const int FishStackSize = 5;

    private static readonly Dictionary<StorageAspect, StorageAspect> s_Copies = new();
    private static int s_Changed;

    /// <summary>For the control tool: the fish types changed, and the storage aspects copied for them.</summary>
    public static (int changed, int copies) Report() => (s_Changed, s_Copies.Count);

    [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.RegisterItemTypes))]
    [HarmonyPostfix]
    private static void RegisterItemTypes_Postfix(ItemManager __instance)
    {
        List<ItemType> types = __instance.m_ItemTypes.Values.Where(t => t != null).ToList();

        // Which storage aspects something other than a fish uses: those are copied before they change
        HashSet<StorageAspect> usedByOthers = new();
        foreach (ItemType type in types)
        {
            if (!type.HasAspect<FishableAspect>() && type.TryGetAspect(out StorageAspect storage) && storage != null)
            {
                usedByOthers.Add(storage);
            }
        }

        int changed = 0;
        foreach (ItemType type in types)
        {
            if (!type.HasAspect<FishableAspect>())
            {
                continue;
            }

            int index = type.m_Aspects.FindIndex(a => a is StorageAspect);
            if (index < 0)
            {
                continue;
            }

            StorageAspect storage = (StorageAspect)type.m_Aspects[index];
            if (usedByOthers.Contains(storage))
            {
                if (!s_Copies.TryGetValue(storage, out StorageAspect copy))
                {
                    copy = Object.Instantiate(storage);
                    copy.name = storage.name + " (fish)";
                    s_Copies[storage] = copy;
                }

                type.m_Aspects[index] = copy;
                storage = copy;
            }

            if (storage.m_InfiniteStackSize || storage.m_StackSize == FishStackSize)
            {
                continue;
            }

            storage.m_StackSize = FishStackSize;
            changed++;
        }

        if (changed > 0)
        {
            s_Changed += changed;
            Plugin.Log.LogInfo($"[FishStack] {changed} fish now stack up to {FishStackSize}{(s_Copies.Count > 0 ? $" ({s_Copies.Count} storage setting(s) shared with other items copied for the fish)" : "")}.");
        }
    }
}
