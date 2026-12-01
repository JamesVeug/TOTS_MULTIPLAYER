using Cysharp.Threading.Tasks;
using HarmonyLib;
using TotS;
using TotS.DateTime;
using TotS.Tutorialisation;
using TotS.UI;
using UnityEngine.InputSystem;

namespace Multiplayer;

/// <summary>
/// A copy of the game that hosts a world nobody plays (<see cref="HeadlessServer"/>; 6.7's spike, 6.9's server mode). The game's
/// own parts that cannot run without a window, a keyboard or a GPU device are skipped there; a server also gets past what waits
/// for a player's input. A game a player starts has a window, a keyboard and a GPU device and no <c>--multiplayer-server</c>, so
/// none of these changes anything for them.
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

    /// <summary>An on-screen prompt's icon reads the mouse every frame while a prompt shows: with none, an exception each frame.</summary>
    [HarmonyPatch(typeof(ToolTipImage), "Update")]
    [HarmonyPrefix]
    public static bool SkipToolTipWithoutMouse() => !(HeadlessServer.BatchMode && Mouse.current == null);

    /// <summary>
    /// The lightmaps' blend through the day (<c>LightmapSeason.Update</c>) renders with a material that has no pass without a GPU
    /// device: "Invalid pass number (0) for Graphics.Blit" about 13 times a second. Nothing to light on a server.
    /// </summary>
    [HarmonyPatch(typeof(LightmapSeason), "Update")]
    [HarmonyPrefix]
    public static bool SkipLightmapBlendWithoutGraphics() => !HeadlessServer.NoGraphics;

    /// <summary>
    /// An on-screen prompt finds its key's picture through <c>InputManager.RemapInternationalKeyboardKey</c>, which reads
    /// <c>Keyboard.current</c>: null in batch mode, a NullReferenceException each time a prompt shows near the server's hobbit
    /// (about 1,300 in an hour). With no keyboard there is nothing to remap.
    /// </summary>
    [HarmonyPatch(typeof(TotS.Input.InputManager), nameof(TotS.Input.InputManager.RemapInternationalKeyboardKey))]
    [HarmonyPrefix]
    public static bool SkipKeyRemapWithoutKeyboard(string inputControlPath, ref string __result)
    {
        if (!HeadlessServer.BatchMode || Keyboard.current != null)
        {
            return true;
        }

        __result = inputControlPath;
        return false;
    }

    // ------------------------------------------------------------------ 6.9: a server waits for nobody

    /// <summary>The night's summary pages a server confirmed (6.9), for the status.</summary>
    public static int SummaryPagesConfirmed { get; private set; }

    private static DayTransitionSummaryPageUI s_OpenSummary;

    /// <summary>
    /// The night's last page, the day's summary, waits for its Continue (<c>DayTransitionSummaryPageUI.Confirm</c>, a button). A
    /// server would sit on it after every night with its clock stopped and every client following: it goes on by itself.
    /// </summary>
    [HarmonyPatch(typeof(DayTransitionSummaryPageUI), nameof(DayTransitionSummaryPageUI.Open))]
    [HarmonyPostfix]
    public static void ConfirmSummaryOnServer(DayTransitionSummaryPageUI __instance)
    {
        if (!HeadlessServer.IsServer || __instance == null)
        {
            return;
        }

        s_OpenSummary = __instance;
        ConfirmLater(__instance).Forget();

        static async UniTaskVoid ConfirmLater(DayTransitionSummaryPageUI page)
        {
            await UniTask.Delay(1500, ignoreTimeScale: true);
            if (page == null || s_OpenSummary != page || page.m_Owner == null)
            {
                return;
            }

            s_OpenSummary = null;
            SummaryPagesConfirmed++;
            UnityEngine.Debug.Log("[HeadlessServer] The night's summary page: going on (a server waits for nobody).");
            page.m_Owner.AdvanceDayTransitionSequence();
        }
    }

    [HarmonyPatch(typeof(DayTransitionSummaryPageUI), nameof(DayTransitionSummaryPageUI.Close))]
    [HarmonyPostfix]
    public static void SummaryClosed(DayTransitionSummaryPageUI __instance)
    {
        if (s_OpenSummary == __instance)
        {
            s_OpenSummary = null;
        }
    }

    /// <summary>A server shows no tutorial: each would wait for a player to read it, holding the server's state.</summary>
    [HarmonyPatch(typeof(TutorialRunner), "AllowedToShowTutorials")]
    [HarmonyPrefix]
    public static bool NoTutorialsOnServer(ref bool __result)
    {
        if (!HeadlessServer.IsServer)
        {
            return true;
        }

        __result = false;
        return false;
    }

    /// <summary>A server skips the studio and legal screens at its start, as ModdingTools' Auto Continue does.</summary>
    [HarmonyPatch(typeof(SimpleLegalScreen), nameof(SimpleLegalScreen.UpdateScreen))]
    [HarmonyPostfix]
    public static void SkipLegalScreensOnServer(ref LegalScreen.ScreenState __result)
    {
        if (HeadlessServer.IsServer)
        {
            __result = LegalScreen.ScreenState.Done;
        }
    }

    /// <summary>A server's first main menu: it loads its save by itself (<see cref="HeadlessServer.OnMainMenu"/>).</summary>
    [HarmonyPatch(typeof(FrontEndMainMenuPage), "Start")]
    [HarmonyPostfix]
    public static void ServerStartsItsSave(FrontEndMainMenuPage __instance) => HeadlessServer.OnMainMenu(__instance);

    /// <summary>The main menu's Continue, on a server's first: the save <c>--multiplayer-save</c> names instead of the latest.</summary>
    [HarmonyPatch(typeof(FrontEndMainMenuPage), nameof(FrontEndMainMenuPage.OnContinue))]
    [HarmonyPrefix]
    public static bool ServerContinue() => HeadlessServer.RedirectContinue();
}
