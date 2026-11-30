using HarmonyLib;
using TotS.UI;

namespace UnofficialPatch.Patches;

/// <summary>
/// This mod's button prompts (the wood pile's "Open woodpile", the fire pit's) are passed to the game as text keys, which
/// it shows as they are when it has no translation. But the game looks a prompt up with the controls' suffix added
/// (<c>ToolTipManager.LocalizeToolTip</c>: <c>_PC</c> or <c>_GAMEPAD</c>), so an untranslated one showed as
/// "Open woodpile_PC". Here a prompt the game has no translation for (the lookup gave back its own key) is shown without
/// the suffix. The game's own prompts all have translations and are untouched.
/// </summary>
[HarmonyPatch]
public static class Tooltip_Patches
{
    [HarmonyPatch(typeof(ToolTipManager), nameof(ToolTipManager.LocalizeToolTip))]
    [HarmonyPostfix]
    private static void LocalizeToolTip_Postfix(ToolTipManager __instance, string key, ref string __result)
    {
        string suffix = __instance.m_ControlSuffix;
        if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(suffix) && __result == key + suffix)
        {
            __result = key;
        }
    }
}
