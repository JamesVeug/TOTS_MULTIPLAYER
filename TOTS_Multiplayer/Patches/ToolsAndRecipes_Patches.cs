using System.Collections.Generic;
using HarmonyLib;
using TotS;
using TotS.Items;
using WW;

namespace Multiplayer;

/// <summary>
/// Each player's own tools and recipes (backlog A-18b, <see cref="OwnToolsAndRecipes"/>): a story script's reward gives its
/// recipes to the acting player's game (A-01 passes the reward on to it), which shares them with every other player.
/// </summary>
[HarmonyPatch]
public static class ToolsAndRecipes_Patches
{
    [HarmonyPatch(typeof(ArticyScriptManager), nameof(ArticyScriptManager.InternalAwardReward))]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void InternalAwardReward_Prefix(out HashSet<ItemType> __state) => __state = OwnToolsAndRecipes.BeforeStoryReward();

    [HarmonyPatch(typeof(ArticyScriptManager), nameof(ArticyScriptManager.InternalAwardReward))]
    [HarmonyPostfix]
    private static void InternalAwardReward_Postfix(HashSet<ItemType> __state, string rewardKey) => OwnToolsAndRecipes.AfterStoryReward(__state, rewardKey);
}
