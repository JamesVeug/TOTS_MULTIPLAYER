using System;
using HarmonyLib;
using TotS;

namespace Multiplayer;

/// <summary>
/// BUG-71. The host writes another player's record with the game's own <c>PlayerManager</c> writer, which reads the look
/// off the hobbit's avatar (<c>DynamicCharacterArt.Get*JSON</c>). A remote hobbit's avatar is not that look: it is what
/// this game rebuilt from the look its owner sent (colours a step off after UMA's round trip), and until the owner's look
/// arrives it is the game's default hobbit, which a joiner new to the world would then have taken for its own. While such
/// a record is written, the look written is the one in the record: what its owner last sent, or none yet.
/// </summary>
[HarmonyPatch]
public static class DynamicCharacterArt_Patches
{
    private static DynamicCharacterArt s_Art;
    private static PlayerManager.PlayerData s_Record;

    /// <summary>Until disposed, <paramref name="art"/> reads back the look in <paramref name="record"/> (none: empty).</summary>
    public static IDisposable ReadRecordLook(DynamicCharacterArt art, PlayerManager.PlayerData record)
    {
        s_Art = art;
        s_Record = record ?? new PlayerManager.PlayerData();
        return new Restore();
    }

    private sealed class Restore : IDisposable
    {
        public void Dispose()
        {
            s_Art = null;
            s_Record = null;
        }
    }

    private static bool Overridden(DynamicCharacterArt art) => s_Art != null && ReferenceEquals(art, s_Art);

    [HarmonyPatch(typeof(DynamicCharacterArt), nameof(DynamicCharacterArt.GetDNAJSON))]
    [HarmonyPrefix]
    public static bool GetDNAJSON_Prefix(DynamicCharacterArt __instance, ref string __result)
    {
        if (!Overridden(__instance))
        {
            return true;
        }

        __result = s_Record.DNAJSON ?? "";
        return false;
    }

    [HarmonyPatch(typeof(DynamicCharacterArt), nameof(DynamicCharacterArt.GetWardrobeJSON))]
    [HarmonyPrefix]
    public static bool GetWardrobeJSON_Prefix(DynamicCharacterArt __instance, ref string __result)
    {
        if (!Overridden(__instance))
        {
            return true;
        }

        __result = s_Record.WardrobeJSON ?? "";
        return false;
    }

    [HarmonyPatch(typeof(DynamicCharacterArt), nameof(DynamicCharacterArt.GetColorJSON))]
    [HarmonyPrefix]
    public static bool GetColorJSON_Prefix(DynamicCharacterArt __instance, ref string __result)
    {
        if (!Overridden(__instance))
        {
            return true;
        }

        __result = s_Record.ColorJSON ?? "";
        return false;
    }

    [HarmonyPatch(typeof(DynamicCharacterArt), nameof(DynamicCharacterArt.GetPersonalityName))]
    [HarmonyPrefix]
    public static bool GetPersonalityName_Prefix(DynamicCharacterArt __instance, ref string __result)
    {
        if (!Overridden(__instance))
        {
            return true;
        }

        __result = s_Record.Personality ?? "";
        return false;
    }
}
