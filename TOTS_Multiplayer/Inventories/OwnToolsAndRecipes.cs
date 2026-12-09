using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Clubs;
using TotS.Data;
using TotS.Inventory;
using TotS.Items;
using TotS.Unlock;
using UnityEngine;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// Each player's own tools and recipes (backlog A-18b, the user's decision 7, 2026-11-27: "each player's own, like the
/// backpack"). The game's Tools and Recipes inventories are two more of G-14's personal inventories
/// (<see cref="PlayerInventory.Keys"/>): kept in each player's record, sent in the inventory message. What else that takes,
/// so that a world the host has played far does not leave a joiner without them (<c>docs/systems/22-homes.md</c>, section 6):
/// <list type="bullet">
/// <item><b>Tools come only through unlocks</b> (<c>ToolUpgrades</c>: the watering can at three levels, the rod at five, the
/// shovel, the lantern), which are the household's (A-11). An unlock on any game is repeated on every game, whose
/// <c>ToolUpgrades</c> upgrades its own player's tool, in its own ID range (<see cref="UnlockSync"/> no longer gives those
/// items the unlocking game's IDs). A joiner arrives with the world's keys already unlocked. The game's own
/// <c>ToolUpgrades.Start</c> runs every unlocked key again as a world loads (after this player's own Tools went in, seen
/// 2026-11-28; <c>Inventory.Add</c> refuses a second tool of a type, so only a missing tool lands, the others left as stray
/// items no inventory holds, as in the game alone). In case it ran before, at every join this game also makes the tool of
/// each tool key the world holds that its player has neither that tool nor a later one of, with the game's own
/// <c>ToolUpgrades.DoUnlocked</c> (<see cref="CatchUp"/>). A player new to the world thus starts with every upgrade the
/// household has.</item>
/// <item><b>Recipes come from rewards.</b> Friendship's (113) are each level's reward for every player (A-21), the
/// Foraging club's each player's club. The story's five (the opening tale's four, the Bywater Dish) are a story reward's on
/// the acting player's game (A-01): that game shares each recipe the story gave it (<see cref="WorldActionKind.StoryRecipe"/>,
/// told, not asked) and every game gives it to its own player if they lack it. A joiner gets each story recipe the
/// host's Recipes holds that it lacks: the host always gets them, so they are the ones the world's story has given, offline
/// too. A record written before A-18b (no Recipes in it: the player used the household's) gets a copy of every recipe the
/// host knows instead.</item>
/// <item>The tool wheel (the game's <c>PlayerHands</c> block, which names tool items) is each player's too
/// (<see cref="PlayerPersonal.PlayerHandsKey"/>).</item>
/// </list>
/// <code>[format: byte = 1][count: int32]([item type: serialised ID])...</code>
/// </summary>
public static class OwnToolsAndRecipes
{
    private const byte Format = 1;

    // What the save's (the host's) Recipes held when this joiner's own went in, and whether its record lacked Recipes
    private static List<ItemType> s_HostsRecipes;
    private static bool s_RecordLackedRecipes;
    private static bool s_Pending;

    private static ulong s_NextTarget;

    // ---- counts and log for the status
    public static int ToolsMade { get; private set; }
    public static int RecipesCopied { get; private set; }
    public static int StoryRecipesShared { get; private set; }
    public static int StoryRecipesTaken { get; private set; }
    public static int StoryRecipesAlreadyKnown { get; private set; }
    public static string LastCatchUp { get; private set; } = "";

    private static readonly List<string> s_Log = new List<string>();

    public static IReadOnlyList<string> Log => s_Log;

    // ------------------------------------------------------------------ a joiner

    /// <summary>
    /// From <c>ApplyOwnInventory</c>, before this player's own inventories go in: the save's Recipes are the host's. Notes
    /// them for <see cref="CatchUp"/>, and whether this player's record lacks Recipes (null: no record).
    /// </summary>
    public static void NoteHostsBeforeOwn(GameInventoryManager inventories, PlayerInventory own)
    {
        s_HostsRecipes = TypesIn(inventories?.Recipes);
        s_RecordLackedRecipes = own != null && own.Lacks(GameInventoryManager.kRecipesInventoryID);
        s_Pending = true;
    }

    /// <summary>
    /// The first frame after a join with the world loaded, after a new player's new-game inventories: the tools of the
    /// world's tool keys and the story's recipes this player lacks (or every recipe the host knows, for a record from before
    /// A-18b).
    /// </summary>
    public static void CatchUp(GameInventoryManager inventories)
    {
        if (!s_Pending || inventories == null)
        {
            return;
        }

        s_Pending = false;
        try
        {
            string tools = GiveTools(inventories);
            string recipes = GiveRecipes(inventories);
            LastCatchUp = $"{DateTime.Now:HH:mm:ss} tools: {tools}; recipes: {recipes}";
            Note($"Joined: tools {tools}; recipes {recipes}.");
        }
        catch (Exception e)
        {
            Debug.LogError("[ToolsAndRecipes] Could not give this player the world's tools and recipes: " + e);
        }
    }

    /// <summary>The world is going: nothing waits for the next one.</summary>
    public static void ResetWorld()
    {
        s_Pending = false;
        s_HostsRecipes = null;
    }

    /// <summary>Makes, with the game's <c>ToolUpgrades.DoUnlocked</c>, the tool of every unlocked tool key this player lacks.</summary>
    private static string GiveTools(GameInventoryManager inventories)
    {
        ToolUpgrades upgrades = inventories.ToolUpgrades;
        if (upgrades == null || upgrades.Upgrades == null || !Singleton<UnlockManager>.TryGetInstance(out UnlockManager unlocks) || unlocks == null)
        {
            return "no tool upgrades here";
        }

        List<ToolUpgrade> all = upgrades.Upgrades.Where(u => u != null && u.NewToolItem != null && !string.IsNullOrEmpty(u.UnlockKey)).ToList();
        List<string> made = new List<string>();
        int had = 0;
        foreach (ToolUpgrade upgrade in all.OrderBy(u => Depth(u, all)))
        {
            if (!unlocks.ContainsUnlockString(upgrade.UnlockKey))
            {
                continue;
            }

            if (HasToolOrLater(inventories.Tools, upgrade, all))
            {
                had++;
                continue;
            }

            upgrades.DoUnlocked(upgrade); // the game's: replaces the tool before it, fills the wheel's slot
            made.Add(upgrade.NewToolItem.name);
        }

        ToolsMade += made.Count;
        return made.Count == 0 ? $"none to make ({had} had)" : $"made {string.Join(", ", made)} ({had} had)";
    }

    /// <summary>How many upgrades come before this one in its chain (the one making its old tool, and so on).</summary>
    private static int Depth(ToolUpgrade upgrade, List<ToolUpgrade> all)
    {
        int depth = 0;
        ItemType old = upgrade.OldToolItem;
        while (old != null && depth < all.Count)
        {
            ToolUpgrade before = all.FirstOrDefault(u => u.NewToolItem == old);
            if (before == null)
            {
                break;
            }

            depth++;
            old = before.OldToolItem;
        }

        return depth;
    }

    /// <summary>Whether the Tools hold this upgrade's tool or any tool a later upgrade of its chain makes.</summary>
    private static bool HasToolOrLater(Inventory tools, ToolUpgrade upgrade, List<ToolUpgrade> all)
    {
        if (tools == null)
        {
            return false;
        }

        HashSet<ItemType> chain = new HashSet<ItemType>();
        ItemType current = upgrade.NewToolItem;
        while (current != null && chain.Add(current))
        {
            current = all.FirstOrDefault(u => u.OldToolItem == current)?.NewToolItem;
        }

        return tools.Items.Any(i => i?.ItemType != null && chain.Contains(i.ItemType));
    }

    private static string GiveRecipes(GameInventoryManager inventories)
    {
        if (s_HostsRecipes == null || inventories.Recipes == null)
        {
            return "the host's not seen";
        }

        HashSet<ItemType> story = StoryRecipeTypes();
        List<ItemType> wanted = s_RecordLackedRecipes ? s_HostsRecipes : s_HostsRecipes.Where(story.Contains).ToList();
        HashSet<ItemType> own = new HashSet<ItemType>(TypesIn(inventories.Recipes));
        List<ItemType> give = wanted.Where(t => !own.Contains(t)).ToList();
        foreach (ItemType type in give)
        {
            inventories.Recipes.Add(Singleton<ItemManager>.Instance.CreateItem(type), showGainedItemPrompt: false);
        }

        RecipesCopied += give.Count;
        string which = s_RecordLackedRecipes
            ? $"a record from before they were each player's: {give.Count} of the host's {s_HostsRecipes.Count} copied"
            : $"{give.Count} of the story's (the host knows {wanted.Count} of {story.Count}) given";
        return which + (give.Count > 0 && give.Count <= 8 ? " (" + string.Join(", ", give.Select(t => t.name)) + ")" : "");
    }

    private static List<ItemType> TypesIn(Inventory inventory) =>
        inventory == null ? new List<ItemType>() : inventory.Items.Where(i => i?.ItemType != null).Select(i => i.ItemType).Distinct().ToList();

    private static HashSet<ItemType> s_StoryRecipeTypes;

    /// <summary>
    /// The recipes only the story gives: those of a reward that is neither a friendship level's (the game's
    /// <c>RelationshipRewardsDatabase</c>, A-21) nor a club level's (<c>ClubLevelsDatabase</c>, each player's clubs), and of
    /// no such reward (five in this build).
    /// </summary>
    public static HashSet<ItemType> StoryRecipeTypes()
    {
        if (s_StoryRecipeTypes != null && s_StoryRecipeTypes.Count > 0)
        {
            return s_StoryRecipeTypes;
        }

        HashSet<ItemType> story = new HashSet<ItemType>();
        if (!Singleton<RewardsManager>.TryGetInstance(out RewardsManager rewards) || rewards == null || rewards.m_Database == null)
        {
            return story;
        }

        HashSet<string> levelRewards = new HashSet<string>();
        if (Singleton<RelationshipManager>.TryGetInstance(out RelationshipManager relationships) && relationships != null &&
            relationships.m_RelationshipRewardsDatabase != null)
        {
            foreach (RelationshipRewardsDatabase.RelationshipRewardsDatabaseEntry entry in relationships.m_RelationshipRewardsDatabase.Entries)
            {
                foreach (RelationshipRewardsDatabase.RelationshipRewardsDatabaseEntry.NPCRelationshipRewards level in entry?.m_NPCRelationshipRewards ??
                         Array.Empty<RelationshipRewardsDatabase.RelationshipRewardsDatabaseEntry.NPCRelationshipRewards>())
                {
                    levelRewards.Add(level.RelationshipRewardKey);
                }
            }
        }

        if (Singleton<ClubManager>.TryGetInstance(out ClubManager clubs) && clubs != null && clubs.ClubDatabase != null)
        {
            foreach (ClubLevelsDatabase.ClubLevelsDatabaseEntry entry in clubs.ClubDatabase.Entries)
            {
                levelRewards.UnionWith(entry?.Level_Reward_ID ?? Array.Empty<string>());
            }
        }

        HashSet<ItemType> fromLevels = new HashSet<ItemType>();
        foreach (RewardsDatabase.RewardsLevel reward in rewards.m_Database.Entries)
        {
            if (reward?.RewardItems == null)
            {
                continue;
            }

            foreach (RewardsDatabase.ItemReward item in reward.RewardItems)
            {
                if (item?.ItemType == null || RewardsDatabase.RewardsLevel.GetTargetInventory(item.ItemType) != GameInventoryManager.kRecipesInventoryID)
                {
                    continue;
                }

                (levelRewards.Contains(reward.m_RewardID) ? fromLevels : story).Add(item.ItemType);
            }
        }

        story.ExceptWith(fromLevels);
        s_StoryRecipeTypes = story;
        return story;
    }

    // ------------------------------------------------------------------ a story reward's recipes, shared

    /// <summary>Prefix of the game's <c>ArticyScriptManager.InternalAwardReward</c> (a story script's reward): the recipes known before.</summary>
    public static HashSet<ItemType> BeforeStoryReward()
    {
        return WorldActionService.InSharedWorld && !WorldActionService.ApplyingOthers &&
               GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) && inventories != null
            ? new HashSet<ItemType>(TypesIn(inventories.Recipes))
            : null;
    }

    /// <summary>
    /// Postfix: the recipes the story's reward gave this player (on the acting player's game: A-01 passes a reward on to it)
    /// are told to everyone; every game gives each to its own player if they lack it.
    /// </summary>
    public static void AfterStoryReward(HashSet<ItemType> before, string rewardKey)
    {
        if (before == null || !WorldActionService.InSharedWorld || !GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) || inventories == null)
        {
            return;
        }

        List<ItemType> given = TypesIn(inventories.Recipes).Where(t => !before.Contains(t)).ToList();
        if (given.Count == 0)
        {
            return;
        }

        StoryRecipesShared += given.Count;
        byte[] data = Serialize(given);
        string names = string.Join(", ", given.Select(t => t.name));
        if (WorldActionService.LocalIsHost)
        {
            StoryRecipeHandler.AnnouncedHere++;
            WorldActionService.Announce(WorldActionKind.StoryRecipe, "", "recipes", ++s_NextTarget, data);
            Note($"The story's {rewardKey} gave this player {names}: told everyone.");
        }
        else if (WorldActionService.Request(WorldActionKind.StoryRecipe, "", "recipes", ++s_NextTarget, data, names))
        {
            Note($"The story's {rewardKey} gave this player {names}: told the host.");
        }
        else
        {
            Note($"The story's {rewardKey} gave this player {names}: could not tell the host.");
        }
    }

    /// <summary>Gives this game's player each recipe they lack. Returns a line for the log.</summary>
    public static string GiveHere(byte[] data, string who)
    {
        List<ItemType> types = Deserialize(data, out int unknown);
        if (!GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) || inventories?.Recipes == null)
        {
            return $"{who}'s story recipes ({types.Count}): no world here.";
        }

        HashSet<ItemType> own = new HashSet<ItemType>(TypesIn(inventories.Recipes));
        List<ItemType> give = types.Where(t => !own.Contains(t)).ToList();
        foreach (ItemType type in give)
        {
            inventories.Recipes.Add(Singleton<ItemManager>.Instance.CreateItem(type), showGainedItemPrompt: true);
        }

        StoryRecipesTaken += give.Count;
        StoryRecipesAlreadyKnown += types.Count - give.Count;
        return $"{who}'s story reward: {(give.Count > 0 ? "given " + string.Join(", ", give.Select(t => t.name)) : "nothing new")}" +
               (types.Count > give.Count ? $", {types.Count - give.Count} known already" : "") + (unknown > 0 ? $", {unknown} unknown here" : "") + ".";
    }

    private static byte[] Serialize(List<ItemType> types)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(types.Count);
            foreach (ItemType type in types)
            {
                writer.Write(GardenSync.IdOf(type));
            }
        }

        return stream.ToArray();
    }

    private static List<ItemType> Deserialize(byte[] data, out int unknown)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(data));
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"story recipe format {format}, this version reads {Format}");
        }

        int count = reader.ReadInt32();
        List<ItemType> types = new List<ItemType>();
        unknown = 0;
        for (int i = 0; i < count; i++)
        {
            ItemType type = GardenSync.TypeOf(reader.ReadString());
            if (type != null)
            {
                types.Add(type);
            }
            else
            {
                unknown++;
            }
        }

        return types;
    }

    internal static void Note(string line)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        if (s_Log.Count > 30)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[ToolsAndRecipes] " + line);
    }
}

/// <summary>A story reward's recipes (A-18b, <see cref="OwnToolsAndRecipes"/>): the host gives them to its player and tells everyone.</summary>
public sealed class StoryRecipeHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.StoryRecipe;

    public static int AnnouncedHere { get; internal set; }
    public static int Answered { get; private set; }
    public static int RefusedHere { get; private set; }

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = null;
        return null; // never refused: the story gave them on the acting player's game
    }

    public byte[] Apply(WorldAction request)
    {
        OwnToolsAndRecipes.Note(OwnToolsAndRecipes.GiveHere(request.Data, request.RequesterName) + " Told everyone.");
        return request.Data;
    }

    public void ApplyResult(WorldAction result)
    {
        int local = WorldActionService.LocalActorNumber;
        if (result.DoneByActor == local || result.RequesterActor == local)
        {
            return; // the host gave its player them in Apply; the acting player has them
        }

        OwnToolsAndRecipes.Note(OwnToolsAndRecipes.GiveHere(result.Data, result.IsAuthorityOwn ? result.DoneByName : result.RequesterName));
    }

    public void Grant(WorldAction result, object requestContext)
    {
        Answered++;
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        RefusedHere++;
        OwnToolsAndRecipes.Note($"The host did not take this player's story recipes ({requestContext}): {refusal.ReasonCode} ({refusal.Reason}).");
    }
}
