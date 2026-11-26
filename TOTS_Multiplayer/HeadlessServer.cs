using System;
using Cysharp.Threading.Tasks;
using TotS;
using TotS.Events;
using UnityEngine;
using UnityEngine.Rendering;

namespace Multiplayer;

/// <summary>
/// TEST AID (6.7, the headless server spike): what a copy of the game needs to run as a host nobody plays, started with
/// Unity's <c>-batchmode</c> (no window) and perhaps <c>-nographics</c> (no GPU device). Nothing here acts in a game a player
/// starts normally: every part checks <see cref="Application.isBatchMode"/>, the GPU device, or an argument of its own.
/// <list type="bullet">
/// <item><c>--multiplayer-host</c> on the command line: once the first world of this start has loaded (ModdingTools' Auto
/// Continue loads the latest save with no one at the menu), the configured room is hosted as the pause menu's Host Multiplayer
/// does. A later load stays offline.</item>
/// <item>In batch mode the frame rate is capped (<c>--multiplayer-server-fps N</c>, default 30): with no window there is no
/// vertical sync, and the game ran at about 260 frames a second on five cores.</item>
/// <item>The game's own parts that cannot run there are skipped (<c>Patches/HeadlessServer_Patches.cs</c>).</item>
/// </list>
/// Findings: <c>docs/systems/21-headless-server.md</c>.
/// </summary>
public static class HeadlessServer
{
    /// <summary>The frame cap in batch mode when the command line gives none.</summary>
    public const int DefaultServerFps = 30;

    /// <summary>Started with <c>-batchmode</c>: no window, no keyboard or mouse.</summary>
    public static bool BatchMode => Application.isBatchMode;

    /// <summary>Started with <c>-nographics</c>: no GPU device, so no shader, render texture or compute kernel works.</summary>
    public static bool NoGraphics => SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;

    /// <summary><c>--multiplayer-host</c>: host the configured room once a world has loaded.</summary>
    public static bool HostOnLoad => HasArgument("--multiplayer-host");

    /// <summary>The frame cap in batch mode: <c>--multiplayer-server-fps N</c>, else <see cref="DefaultServerFps"/>.</summary>
    public static int ServerFps
    {
        get
        {
            string value = ArgumentValue("--multiplayer-server-fps");
            return int.TryParse(value, out int fps) && fps is >= 1 and <= 300 ? fps : DefaultServerFps;
        }
    }

    /// <summary>Times <c>--multiplayer-host</c> hosted, and its last outcome, for <c>multiplayer_status</c>.</summary>
    public static int Hosted { get; private set; }
    public static string LastHostOutcome { get; private set; }

    private static bool s_Started;

    /// <summary>From <c>Plugin.Awake</c>.</summary>
    public static void Init()
    {
        if (s_Started)
        {
            return;
        }

        s_Started = true;
        if (BatchMode)
        {
            ApplyFrameCap();
            Debug.Log($"[HeadlessServer] Batch mode{(NoGraphics ? ", no GPU device" : "")}: {ServerFps} frames a second" +
                      (HostOnLoad ? "; hosting the configured room once a world has loaded" : ""));
        }

        if (HostOnLoad && Configs.Multiplayer_Active)
        {
            GameEvents<LoadingWorldCompletedEvent>.Listen(OnWorldLoaded);
        }
    }

    /// <summary>Caps the frame rate in batch mode. Also after each of the game's own changes of it (a load sets its own).</summary>
    public static void ApplyFrameCap()
    {
        if (!BatchMode)
        {
            return;
        }

        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = ServerFps;
    }

    /// <summary>The first world this start loads only: a later load (another save, a return to the menu) stays offline.</summary>
    private static void OnWorldLoaded(LoadingWorldCompletedEvent _)
    {
        GameEvents<LoadingWorldCompletedEvent>.Ignore(OnWorldLoaded);
        HostNow().Forget();
    }

    /// <summary>
    /// Hosts once the game counts itself in the world: the load's completed event comes a frame or more before that, when
    /// <see cref="LorebookHostButton.CanHost"/> still says "not in a world".
    /// </summary>
    private static async UniTaskVoid HostNow()
    {
        string why = null;
        float giveUpAt = Time.realtimeSinceStartup + 60f;
        while (!LorebookHostButton.CanHost(out why))
        {
            if (why != "not in a world" || Time.realtimeSinceStartup > giveUpAt)
            {
                LastHostOutcome = "not hosted: " + why;
                Debug.Log("[HeadlessServer] --multiplayer-host: " + LastHostOutcome);
                return;
            }

            await UniTask.Yield();
        }

        var result = await LorebookHostButton.HostHere("--multiplayer-host on the command line");
        if (result.Successful)
        {
            Hosted++;
        }

        LastHostOutcome = LorebookHostButton.LastOutcome;
    }

    private static bool HasArgument(string name)
    {
        foreach (string arg in Environment.GetCommandLineArgs())
        {
            if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ArgumentValue(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
