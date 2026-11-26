using HarmonyLib;
using RealtimeService;
using TotS.Streaming;

namespace Multiplayer;

/// <summary>
/// Area state transfer (G-12, <see cref="AreaStateService"/>): where a streamed scene's load and unload meet the
/// network. Out of a room, and with no other player in it, every patch here leaves the game alone.
/// <para>
/// A runtime loader goes Unloaded → LoadQueued → Loading (Unity loads the scene) → PostLoading (<c>LoadEnd</c> has read
/// the scene's buffer) → Active, and on the way out UnloadQueued → PreUnloading → Unloading (<c>UnloadStart</c> writes the
/// buffer first). A client asks the host for its copy at LoadQueued and waits at the end of Loading, after Unity has
/// loaded the scene and before <c>LoadEnd</c>, so the answer replaces the buffer the scene reads.
/// </para>
/// </summary>
[HarmonyPatch]
public static class StreamingScene_Patches
{
    [HarmonyPatch(typeof(StreamingSceneLoaderRuntime), nameof(StreamingSceneLoaderRuntime.Update))]
    [HarmonyPrefix]
    public static void BeforeLoaderUpdate(StreamingSceneLoaderRuntime __instance, out StreamingSceneLoaderRuntime.State __state, ref bool forceUnload)
    {
        __state = __instance.m_State;

        // A-18's spike: a home switch holds the home's interior unloaded while it gives it another buffer
        if (HomeSpike.Forcing != null && ReferenceEquals(__instance, HomeSpike.Forcing))
        {
            forceUnload = true;
        }
    }

    /// <summary>A scene queued to load: the client asks for the host's copy at once (the host checks for an owner).</summary>
    [HarmonyPatch(typeof(StreamingSceneLoaderRuntime), nameof(StreamingSceneLoaderRuntime.Update))]
    [HarmonyPostfix]
    public static void AfterLoaderUpdate(StreamingSceneLoaderRuntime __instance, StreamingSceneLoaderRuntime.State __state)
    {
        if (__state == StreamingSceneLoaderRuntime.State.Unloaded && __instance.m_State == StreamingSceneLoaderRuntime.State.LoadQueued)
        {
            AreaStateService.OnLoadQueued(__instance);
        }
    }

    /// <summary>The load holds before <c>LoadEnd</c> while the area's latest copy is still on its way.</summary>
    [HarmonyPatch(typeof(StreamingSceneLoaderRuntime), nameof(StreamingSceneLoaderRuntime.UpdateLoadingState))]
    [HarmonyPrefix]
    public static bool BeforeUpdateLoadingState(StreamingSceneLoaderRuntime __instance)
    {
        return !AreaStateService.HoldLoad(__instance);
    }

    /// <summary>The scene has written its buffer as it unloads: the host keeps it as its copy, an owner sends it.</summary>
    [HarmonyPatch(typeof(StreamingScene), nameof(StreamingScene.UnloadStart))]
    [HarmonyPostfix]
    public static void AfterUnloadStart(StreamingScene __instance)
    {
        AreaStateService.OnUnloadStart(__instance);
    }
}
