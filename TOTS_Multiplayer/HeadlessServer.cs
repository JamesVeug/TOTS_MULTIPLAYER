using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService;
using TotS;
using TotS.Events;
using TotS.SaveGame;
using TotS.UI;
using TotS.DateTime;
using RealtimeService.Scripts;
using UnityEngine;
using UnityEngine.Rendering;

namespace Multiplayer;

/// <summary>
/// A copy of the game that hosts a world nobody plays (BACKLOG 6.9; the 6.7 spike's findings in
/// <c>docs/systems/21-headless-server.md</c>). Nothing here acts in a game a player starts normally: every part checks
/// <see cref="IsServer"/>, <see cref="Application.isBatchMode"/>, the GPU device, or an argument of its own.
/// <list type="bullet">
/// <item><c>--multiplayer-server</c>: server mode. Implies <c>--multiplayer-host</c>; loads the save <c>--multiplayer-save
/// &lt;name&gt;</c> names (else the latest) from the main menu by itself, whatever ModdingTools' Auto Continue says; every notice
/// goes to the log, never a modal (<see cref="SessionNotice"/>); the night's summary page is confirmed at once and tutorials are
/// kept off (<c>Patches/HeadlessServer_Patches.cs</c>); the server is not a player (<see cref="ServerHost"/>); the day ends when
/// every client is in bed or at midnight, and the clock stops while nobody is in the room (<c>ClockService</c>); a client acts
/// for the story's player parts (<c>QuestSync</c>); the world's owner's own state moves into their record
/// (<see cref="ServerRecords"/>); saves every <c>--multiplayer-save-minutes</c> (default 10) and at shutdown; admin chat
/// commands from the user IDs <c>--multiplayer-admins</c> lists (<see cref="ServerAdmin"/>).</item>
/// <item><c>--multiplayer-host</c> alone (the spike's test aid): once the first world of this start has loaded, the configured
/// room is hosted as the pause menu's Host Multiplayer does. A later load stays offline.</item>
/// <item>In batch mode the frame rate is capped (<c>--multiplayer-server-fps N</c>, default 30): with no window there is no
/// vertical sync, and the game ran at about 260 frames a second on five cores.</item>
/// <item>The game's own parts that cannot run there are skipped (<c>Patches/HeadlessServer_Patches.cs</c>).</item>
/// </list>
/// </summary>
public static class HeadlessServer
{
    /// <summary>The frame cap in batch mode when the command line gives none.</summary>
    public const int DefaultServerFps = 30;

    /// <summary>Minutes between the server's saves when the command line gives none.</summary>
    public const float DefaultSaveMinutes = 10f;

    /// <summary>Started with <c>-batchmode</c>: no window, no keyboard or mouse.</summary>
    public static bool BatchMode => Application.isBatchMode;

    /// <summary>Started with <c>-nographics</c>: no GPU device, so no shader, render texture or compute kernel works.</summary>
    public static bool NoGraphics => SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;

    /// <summary><c>--multiplayer-server</c>: this copy is a server, a host nobody plays (6.9).</summary>
    public static bool IsServer { get; } = HasArgument("--multiplayer-server");

    /// <summary><c>--multiplayer-host</c>, or a server: host the configured room once a world has loaded.</summary>
    public static bool HostOnLoad => IsServer || HasArgument("--multiplayer-host");

    /// <summary><c>--multiplayer-save &lt;name&gt;</c>: the save a server loads (its file name without .tots); null: the latest.</summary>
    public static string SaveName => ArgumentValue("--multiplayer-save");

    /// <summary><c>--multiplayer-owner &lt;user ID&gt;</c>: whose state the world's own systems hold (<see cref="ServerRecords"/>); null: the save says.</summary>
    public static string OwnerArgument => ArgumentValue("--multiplayer-owner");

    /// <summary>The frame cap in batch mode: <c>--multiplayer-server-fps N</c>, else <see cref="DefaultServerFps"/>.</summary>
    public static int ServerFps
    {
        get
        {
            string value = ArgumentValue("--multiplayer-server-fps");
            return int.TryParse(value, out int fps) && fps is >= 1 and <= 300 ? fps : DefaultServerFps;
        }
    }

    /// <summary>Minutes between a server's saves: <c>--multiplayer-save-minutes N</c> (0: none), else <see cref="DefaultSaveMinutes"/>.</summary>
    public static float SaveMinutes
    {
        get
        {
            string value = ArgumentValue("--multiplayer-save-minutes");
            return float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float minutes) && minutes >= 0f
                ? minutes
                : DefaultSaveMinutes;
        }
    }

    /// <summary>Times <c>--multiplayer-host</c> hosted, and its last outcome, for <c>multiplayer_status</c>.</summary>
    public static int Hosted { get; private set; }
    public static string LastHostOutcome { get; private set; }

    /// <summary>The server's saves: how many it wrote, why the last one was asked for, and the last that could not start.</summary>
    public static int SavesStarted { get; private set; }
    public static string LastSave { get; private set; }
    public static string LastSaveRefused { get; private set; }

    /// <summary>A shutdown asked for (an admin's <c>!shutdown</c>): saving first, then quitting.</summary>
    public static string ShuttingDown { get; private set; }

    /// <summary>Which save the server asked the game to load at its start.</summary>
    public static string LoadedAtStart { get; private set; }

    private static bool s_Started;
    private static bool s_StartLoadDone;
    private static float s_NextSaveAt = float.MaxValue;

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

        if (IsServer)
        {
            Debug.Log($"[HeadlessServer] Server mode (6.9): loads {(SaveName != null ? $"the save '{SaveName}'" : "the latest save")}, hosts it, " +
                      $"saves every {SaveMinutes:0.#} minute(s); admins: {(ServerAdmin.Admins.Count == 0 ? "none (--multiplayer-admins)" : string.Join(", ", ServerAdmin.Admins))}.");
            Plugin.Instance.gameObject.AddComponent<Runner>();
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

        // 6.9 step 5: the world's owner's own state into their record before anyone can join
        if (IsServer)
        {
            ServerRecords.TakeOwnersState("the server's first load");
        }

        var result = await LorebookHostButton.HostHere(IsServer ? "--multiplayer-server" : "--multiplayer-host on the command line");
        if (result.Successful)
        {
            Hosted++;
            ScheduleSave();
        }

        LastHostOutcome = LorebookHostButton.LastOutcome;
    }

    // ------------------------------------------------------------------ the server's start: which save

    /// <summary>
    /// The main menu came up (<c>FrontEndMainMenuPage.Start</c>): at a server's first, a frame later, the save is loaded unless a
    /// load has started already (ModdingTools' Auto Continue calls the menu's Continue, which <see cref="RedirectContinue"/> sends
    /// to the named save).
    /// </summary>
    internal static void OnMainMenu(FrontEndMainMenuPage page)
    {
        if (!IsServer || s_StartLoadDone || page == null)
        {
            return;
        }

        LoadAtStart(page).Forget();

        static async UniTaskVoid LoadAtStart(FrontEndMainMenuPage page)
        {
            await UniTask.Yield();
            await UniTask.Yield();
            if (s_StartLoadDone || page == null)
            {
                return;
            }

            page.OnContinue(); // RedirectContinue loads the named save
        }
    }

    /// <summary>
    /// Prefix on the main menu's Continue: on a server, the first time, the save <c>--multiplayer-save</c> names is loaded instead
    /// of the latest. False: handled here.
    /// </summary>
    internal static bool RedirectContinue()
    {
        if (!IsServer || s_StartLoadDone)
        {
            return true;
        }

        s_StartLoadDone = true;
        string name = SaveName;
        if (string.IsNullOrWhiteSpace(name))
        {
            LoadedAtStart = "the latest save (Continue)";
            Debug.Log("[HeadlessServer] Loading the latest save.");
            return true;
        }

        SaveGameManager.SaveFileSystemWin32.SaveFileWin32 file = SaveFileReader.Find(name, out string error);
        if (file == null)
        {
            LoadedAtStart = $"the latest save: '{name}' not found ({error})";
            Debug.LogError($"[HeadlessServer] --multiplayer-save '{name}': {error}. Loading the latest save instead.");
            return true;
        }

        LoadedAtStart = $"'{file.DisplayName}' (--multiplayer-save)";
        Debug.Log($"[HeadlessServer] Loading '{file.DisplayName}' (--multiplayer-save).");
        SaveGameManager.Instance.LoadGame(file, reloadWorld: true);
        Singleton<TotsSystemGameStates>.Instance.LoadWorld();
        return false;
    }

    // ------------------------------------------------------------------ saves on a timer, and the shutdown

    private static void ScheduleSave()
    {
        float minutes = SaveMinutes;
        s_NextSaveAt = minutes > 0f ? Time.realtimeSinceStartup + minutes * 60f : float.MaxValue;
    }

    /// <summary>
    /// Writes a save of the world now as the host does (G-20: every client's inventory and areas collected first). False, with
    /// the reason, when the game cannot save now (not in the world, the save manager busy, a night under way).
    /// </summary>
    public static bool SaveNow(string why, out string refused)
    {
        refused = null;
        SaveGameManager manager = SaveGameManager.Instance;
        if (manager == null || !Singleton<TotsSystemGameStates>.Exists ||
            Singleton<TotsSystemGameStates>.Instance.Current != TotsSystemGameStates.RunningState.InWorld)
        {
            refused = "no world is loaded";
        }
        else if (!manager.IsIdle)
        {
            refused = "a save is being written";
        }
        else if (Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager clock) && clock != null && clock.m_ActiveDayTransitionController != null)
        {
            refused = "the night is under way (it saves by itself)";
        }

        string name = refused == null ? TotsSaveUtils.GetSaveName() : null;
        if (refused == null && string.IsNullOrEmpty(name))
        {
            refused = "the game has no save name now";
        }

        if (refused != null)
        {
            LastSaveRefused = $"{why}: {refused}";
            Debug.LogWarning($"[HeadlessServer] Not saving ({why}): {refused}.");
            return false;
        }

        SaveGameManager.ISaveFile file = manager.SaveGame(name, SaveGameManager.SaveType.Manual);
        if (file == null)
        {
            refused = "the game did not start the save";
            LastSaveRefused = $"{why}: {refused}";
            Debug.LogWarning($"[HeadlessServer] Not saving ({why}): {refused}.");
            return false;
        }

        SavesStarted++;
        LastSave = $"'{name}' ({why}, {DateTime.Now:HH:mm:ss})";
        Debug.Log($"[HeadlessServer] Saving '{name}' ({why}).");
        ScheduleSave();
        return true;
    }

    /// <summary>An admin's <c>!shutdown</c>: a save (with every client's state), then the game closes.</summary>
    public static void Shutdown(string why)
    {
        if (ShuttingDown != null)
        {
            return;
        }

        ShuttingDown = why;
        Debug.Log($"[HeadlessServer] Shutting down ({why}): saving first.");
        ShutdownNow().Forget();

        static async UniTaskVoid ShutdownNow()
        {
            float giveUpAt = Time.realtimeSinceStartup + 120f;
            bool saved = false;
            while (!saved && Time.realtimeSinceStartup < giveUpAt)
            {
                saved = SaveNow("the shutdown", out _);
                if (!saved)
                {
                    await UniTask.Delay(2000, ignoreTimeScale: true);
                }
            }

            // The save's write (after the clients' collection) ends with the save manager idle again
            await UniTask.Delay(500, ignoreTimeScale: true);
            while (SaveGameManager.Instance != null && !SaveGameManager.Instance.IsIdle && Time.realtimeSinceStartup < giveUpAt)
            {
                await UniTask.Delay(250, ignoreTimeScale: true);
            }

            Debug.Log($"[HeadlessServer] {(saved ? "Saved" : "Could not save within 2 minutes")}; leaving the room and quitting.");
            RealtimeManager manager = RealtimeManager.Instance;
            if (manager != null && manager.HasJoinedRoom && manager.Connection != null)
            {
                await manager.Connection.LeaveRoom();
            }

            Application.Quit();
        }
    }

    /// <summary>The server's status, for <c>multiplayer_status</c> <c>headless</c>.</summary>
    public static object Report() => new
    {
        server = IsServer,
        saveName = SaveName,
        loadedAtStart = LoadedAtStart,
        saveMinutes = SaveMinutes,
        nextSaveInSeconds = s_NextSaveAt == float.MaxValue ? (double?)null : Math.Round(s_NextSaveAt - Time.realtimeSinceStartup, 1),
        savesStarted = SavesStarted,
        lastSave = LastSave,
        lastSaveRefused = LastSaveRefused,
        shuttingDown = ShuttingDown,
        admins = ServerAdmin.Admins.ToArray(),
        lastAdminCommand = ServerAdmin.LastCommand,
        owner = ServerRecords.Report(),
        hostIsServer = ServerHost.HostIsServer,
        serverUserId = ServerHost.ServerUserId,
        defaultActor = ServerHost.DefaultActor,
        noticesLogged = SessionNotice.LoggedOnServer,
        summaryPagesConfirmed = HeadlessServer_Patches.SummaryPagesConfirmed,
    };

    /// <summary>The server's clock for its timed saves.</summary>
    private sealed class Runner : MonoBehaviour
    {
        private void Update()
        {
            if (ShuttingDown == null && Time.realtimeSinceStartup >= s_NextSaveAt)
            {
                if (!SaveNow("every " + SaveMinutes.ToString("0.#") + " minute(s)", out _))
                {
                    s_NextSaveAt = Time.realtimeSinceStartup + 30f; // try again soon
                }
            }
        }
    }

    internal static bool HasArgument(string name)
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

    internal static string ArgumentValue(string name)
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
