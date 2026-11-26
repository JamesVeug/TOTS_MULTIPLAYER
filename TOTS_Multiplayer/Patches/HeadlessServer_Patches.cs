using HarmonyLib;
using TotS;
using UnityEngine.InputSystem;

namespace Multiplayer;

/// <summary>
/// TEST AID (6.7, the headless server spike): the game's own parts that cannot run in a copy started with <c>-batchmode</c>
/// or <c>-nographics</c>, skipped there only (<see cref="HeadlessServer"/>). A game a player starts has a window, a keyboard
/// and a GPU device, so none of these prefixes changes anything for them.
/// </summary>
[HarmonyPatch]
public static class HeadlessServer_Patches
{
    /// <summary>
    /// The loading screen waits for its shader variants to warm up before it lets the world in. With no GPU device they never
    /// do, and the load waits for ever ("Warming up shaders..." every frame). Nothing to warm: let it through.
    /// </summary>
    [HarmonyPatch(typeof(LoadingWorldGameState), nameof(LoadingWorldGameState.UpdateActive))]
    [HarmonyPrefix]
    public static void SkipShaderWarmUp(LoadingWorldGameState __instance)
    {
        if (HeadlessServer.NoGraphics)
        {
            __instance.m_ShaderVariants = null;
        }
    }

    /// <summary>
    /// A debug shortcut on the main camera reads <c>Keyboard.current</c> every frame, which is null in batch mode: a
    /// NullReferenceException and its stack in the log every frame (about 1 MB a minute).
    /// </summary>
    [HarmonyPatch(typeof(CameraSettings), "Update")]
    [HarmonyPrefix]
    public static bool SkipCameraShortcutsWithoutKeyboard() => !(HeadlessServer.BatchMode && Keyboard.current == null);

    /// <summary>The wind's GPU simulation: with no GPU device its compute kernel is missing and it throws every frame.</summary>
    [HarmonyPatch(typeof(WindGenerator), "LateUpdate")]
    [HarmonyPrefix]
    public static bool SkipWindWithoutGraphics() => !HeadlessServer.NoGraphics;

    /// <summary>The game sets its own frame rate as a load starts and ends; batch mode keeps its cap.</summary>
    [HarmonyPatch(typeof(GraphicsQualityManager), nameof(GraphicsQualityManager.SetTargetFrameRate))]
    [HarmonyPostfix]
    public static void KeepServerFrameCap() => HeadlessServer.ApplyFrameCap();
}
