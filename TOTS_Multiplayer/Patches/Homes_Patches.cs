using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using TotS.Streaming;
using TotS.Styling;

namespace Multiplayer;

/// <summary>
/// Homes (A-18b, <see cref="HomeLayer"/>): while this game shows another player's home over the game's own, the game's writes
/// keep the game's own (the host's) and the loads show the other.
/// </summary>
[HarmonyPatch]
public static class Homes_Patches
{
    /// <summary>A scene's write (an unload, a save, an area copy): the base home's items and interior only.</summary>
    [HarmonyPatch(typeof(StreamingScene), nameof(StreamingScene.Write))]
    [HarmonyPrefix]
    public static bool BeforeWrite(StreamingScene __instance, MemoryStream stream, out List<DynamicStreamedItem> __state)
    {
        __state = null;
        return HomeLayer.BeforeSceneWrite(__instance, stream, ref __state);
    }

    [HarmonyPatch(typeof(StreamingScene), nameof(StreamingScene.Write))]
    [HarmonyFinalizer]
    public static void AfterWrite(StreamingScene __instance, List<DynamicStreamedItem> __state)
    {
        if (__state != null)
        {
            __instance.m_DynamicItems = __state;
        }
    }

    /// <summary>An interior unloading while another home shows: that home's live state into its record first.</summary>
    [HarmonyPatch(typeof(StreamingScene), nameof(StreamingScene.UnloadStart))]
    [HarmonyPrefix]
    public static void BeforeUnloadStart(StreamingScene __instance) => HomeLayer.BeforeUnload(__instance);

    /// <summary>After an interior's unload or save wrote its buffer: the base's (before the area copy takes it, G-12).</summary>
    [HarmonyPatch(typeof(StreamingScene), nameof(StreamingScene.UnloadStart))]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.High)]
    public static void AfterUnloadStart(StreamingScene __instance) => HomeLayer.KeepBaseBuffer(__instance);

    [HarmonyPatch(typeof(StreamingScene), nameof(StreamingScene.WriteSaveGame))]
    [HarmonyPostfix]
    public static void AfterWriteSaveGame(StreamingScene __instance) => HomeLayer.KeepBaseBuffer(__instance);

    /// <summary>An interior's load reads the shown home's buffer.</summary>
    [HarmonyPatch(typeof(StreamingScene), nameof(StreamingScene.LoadEnd))]
    [HarmonyPrefix]
    public static void BeforeLoadEnd(StreamingScene __instance) => HomeLayer.BeforeLoadEnd(__instance);

    [HarmonyPatch(typeof(StreamingScene), nameof(StreamingScene.LoadEnd))]
    [HarmonyFinalizer]
    public static void AfterLoadEnd(StreamingScene __instance) => HomeLayer.AfterLoadEnd(__instance);

    /// <summary>A tile's items have been read: the shown home's laid over the base's.</summary>
    [HarmonyPatch(typeof(StreamingScene), nameof(StreamingScene.PostLoad))]
    [HarmonyPostfix]
    public static void AfterPostLoad(StreamingScene __instance) => HomeLayer.AfterSceneLoaded(__instance);

    /// <summary>The universal styles' save: the base home's.</summary>
    [HarmonyPatch(typeof(StylingManager), "TotS.SaveGame.ISaveGameSystem.WriteSaveGame")]
    [HarmonyPrefix]
    public static bool BeforeStylesWrite(BinaryWriter writer) => !HomeLayer.WriteBaseStyles(writer);
}
