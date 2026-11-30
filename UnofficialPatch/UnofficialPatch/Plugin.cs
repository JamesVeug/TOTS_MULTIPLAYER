using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace UnofficialPatch;

/// <summary>
/// Improvements to the game itself, each one a Harmony patch class under <c>Patches/</c>, applied in bulk here.
/// </summary>
[BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    private static ConfigEntry<bool> s_MenuBackground;
    private static ConfigEntry<bool> s_SavePictures;

    internal static ManualLogSource Log { get; private set; }

    /// <summary>The whole main-menu background feature (<c>MenuBackground_Patches</c>): off, no pictures are taken and none shown.</summary>
    internal static bool MenuBackgroundEnabled => s_MenuBackground == null || s_MenuBackground.Value;

    /// <summary>Whether each save gets a picture of its own, shown in preference to the shipped ones.</summary>
    internal static bool SavePicturesEnabled => MenuBackgroundEnabled && (s_SavePictures == null || s_SavePictures.Value);

    private void Awake()
    {
        Log = Logger;
        s_MenuBackground = Config.Bind("Main Menu", "Place Background", true,
            "Show a view of the world where the Continue save was made, at its time of day, behind the main menu. Off: the game's own background, and no pictures are taken.");
        s_SavePictures = Config.Bind("Main Menu", "Picture Each Save", true,
            "Take a picture of the view (without hobbits or animals) when the game saves, and show it for that save. Off: only the pictures this mod comes with.");
        Patches.SavePictures.Create(gameObject);
        Patches.FirePitClock.Create(gameObject);
        Harmony.CreateAndPatchAll(typeof(Plugin).Assembly, PluginInfo.PLUGIN_GUID);
        Log.LogInfo($"{PluginInfo.PLUGIN_NAME} {PluginInfo.PLUGIN_VERSION} loaded");
    }

    /// <summary>Called by TOTS_Control (a development tool) when it is installed: see <see cref="ControlTools"/>.</summary>
    private void RegisterControlTools(Action<IDictionary<string, object>> addTool) => ControlTools.Register(addTool);
}
