using HarmonyLib;
using RealtimeService;
using TotS.Customisation;

namespace Multiplayer;

[HarmonyPatch]
public static class CharacterCustomisationManager_Patches
{
    /// <summary>
    /// The player closed a wardrobe, where they may have changed clothes, colours or personality (G-08): their look goes
    /// out to the others again (<see cref="PlayerLookService"/>). Discarded changes are put back before this runs, so what
    /// is sent is what the hobbit wears.
    /// </summary>
    [HarmonyPatch(typeof(CharacterCustomisationManager), nameof(CharacterCustomisationManager.CloseWardrobe))]
    [HarmonyPostfix]
    public static void CloseWardrobe_Postfix()
    {
        PlayerLookService.OnLocalLookChanged();
    }
}
