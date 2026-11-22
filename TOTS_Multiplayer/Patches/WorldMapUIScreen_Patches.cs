using HarmonyLib;
using TotS.Map;

namespace Multiplayer;

/// <summary>
/// The map screen shows every other player's hobbit (A-16): as the screen makes its own player's marker
/// (<c>WorldMapUIScreen.CreatePlayerElement</c>, the last element <c>InitMap</c> makes before it focuses on it),
/// <see cref="RemotePlayerMapMarkers"/> is added beside it. Out of a room there are no remote hobbits and it adds nothing.
/// </summary>
[HarmonyPatch]
public static class WorldMapUIScreen_Patches
{
    [HarmonyPatch(typeof(WorldMapUIScreen), nameof(WorldMapUIScreen.CreatePlayerElement))]
    [HarmonyPostfix]
    private static void CreatePlayerElement_Postfix(WorldMapUIScreen __instance)
    {
        try
        {
            RemotePlayerMapMarkers.Attach(__instance);
        }
        catch (System.Exception e)
        {
            UnityEngine.Debug.LogError($"Map: could not show the other players: {e}");
        }
    }
}
