using System;
using System.IO;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using RealtimeService.Service;
using TotS;
using TotS.Events;
using TotS.SaveGame;
using UnityEngine;


namespace RealtimeService
{
    /// <summary>
    /// The world: the host's whole save is this service's sync payload. It also sets the moment of a join's
    /// snapshot (<see cref="SnapshotWorld"/>) and tells the client when the world it sent has loaded
    /// (<see cref="WaitForWorldLoaded"/>).
    /// </summary>
    public class SaveGameManagerService : ANetworkService
    {
        public override ServiceTypes ServiceType => ServiceTypes.SaveGameManagerService;

        // How long the host waits for its own world to be loaded and its save manager free before a snapshot
        private const float ReadyWaitSeconds = 120f;

        // How long the host waits for the game to finish the snapshot's save
        private const float SaveWaitSeconds = 60f;

        // The world save taken at the snapshot, written by GetSyncPacketData
        protected byte[] m_SyncBytes = Array.Empty<byte>();

        // A client has started loading the world the host sent and the game has not finished it yet
        private bool m_LoadingHostWorld;

        // BUG-80: how long a client waits for the main menu after quitting its own world, before giving the join up
        private const float FrontEndWaitSeconds = 120f;

        // A client is on its way to the main menu to load the host's world from there (BUG-80); the number of the trip
        private bool m_ThroughFrontEnd;
        private int m_Trip;

        // The trip did not reach the main menu: the load counts as failed
        private bool m_TripFailed;

        protected override void StartListeningForPackets()
        {
            // No packets of its own: the world arrives in the service's sync packet
        }

        protected override void Awake()
        {
            base.Awake();
            GameEvents<LoadingWorldCompletedEvent>.Listen(OnLoadingWorldCompleted);
        }

        private void OnDestroy()
        {
            GameEvents<LoadingWorldCompletedEvent>.Ignore(OnLoadingWorldCompleted);
        }

        private void OnLoadingWorldCompleted(LoadingWorldCompletedEvent _)
        {
            if (m_LoadingHostWorld)
            {
                m_LoadingHostWorld = false;
                Log("The world sent by the host has finished loading.");
            }
        }

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            // Payload: the host's save format version, then the save
            writer.Write(SyncFile.GameSaveVersion);
            writer.Write(m_SyncBytes);
        }

        /// <summary>
        /// Takes the snapshot for a joining client. Waits until this game has a world loaded and its save manager is
        /// free (a host can be in its room while its own save is still loading), then saves the world into memory
        /// through the game's SaveGameManager, which advances the save one step per frame like any other.
        /// <para>
        /// <paramref name="capture"/> runs inside the save's write step, in the same call in which the game writes
        /// every system, with this service's bytes already set: whatever it records (every service's sync data and
        /// sequence table) describes the same instant as the world save. No packet can be handled in between.
        /// If the save cannot be made it still runs once, afterwards, with an empty world (which the client refuses).
        /// </para>
        /// </summary>
        /// <returns>Whether the world was saved.</returns>
        public virtual async UniTask<bool> SnapshotWorld(Action capture)
        {
            bool captured = false;
            void CaptureOnce(byte[] bytes)
            {
                if (captured)
                {
                    return;
                }

                captured = true;
                m_SyncBytes = bytes ?? Array.Empty<byte>();
                capture();
            }

            try
            {
                SaveGameManager manager = SaveGameManager.Instance;
                if (manager == null)
                {
                    LogError("No SaveGameManager: sending an empty world.");
                    return false;
                }

                if (!await WaitUntil(() => manager == null || IsWorldReady(manager), ReadyWaitSeconds) || manager == null)
                {
                    LogError($"No world was loaded, or the game stayed busy saving or loading, for {ReadyWaitSeconds} s: sending an empty world.");
                    return false;
                }

                SyncFile file = new SyncFile();
                file.Written = CaptureOnce;

                // Not a save (G-20): the host's pre-write collection and the items in players' hands are left out
                Multiplayer.HostSaves.JoinSnapshotWriting = true;
                SaveGameManager.SaveOperation saveOperation = new SaveGameManager.SaveOperation(manager, file);
                manager.m_CurrentOperation = saveOperation; // SaveGameManager.Update drives it and clears it when done
                Multiplayer.HostSaves.FireTestSaveInJoinSnapshot(manager); // test aid (E-1.3): a save asked for in this moment
                bool done;
                try
                {
                    done = await WaitUntil(() => manager == null || saveOperation.IsDone, SaveWaitSeconds);
                }
                finally
                {
                    Multiplayer.HostSaves.JoinSnapshotWriting = false;
                    Multiplayer.HostSaves.SaveHeldSaves().Forget(); // BUG-91: saves asked for meanwhile, written now
                }

                if (!done)
                {
                    LogError("Saving the world did not finish: sending an empty world.");
                    return false;
                }

                if (!captured || file.results == null)
                {
                    LogError("The save operation produced no data: sending an empty world.");
                    return false;
                }

                Log("Saved the world into " + file.results.Length + " bytes for the snapshot.");
                return true;
            }
            finally
            {
                CaptureOnce(Array.Empty<byte>());
            }
        }

        /// <summary>A world is loaded (not loading) and the save manager is free.</summary>
        private static bool IsWorldReady(SaveGameManager manager)
        {
            return manager.IsIdle &&
                   Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates states) &&
                   states.Current == TotsSystemGameStates.RunningState.InWorld;
        }

        /// <summary>
        /// A client can take the host's world now: the game is not saving or loading, and is in the main menu or in a
        /// world (not loading one).
        /// </summary>
        public virtual bool IsReadyToLoadWorld
        {
            get
            {
                SaveGameManager manager = SaveGameManager.Instance;
                return manager != null && manager.IsIdle &&
                       Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates states) &&
                       states.Current is TotsSystemGameStates.RunningState.FrontEnd or TotsSystemGameStates.RunningState.InWorld;
            }
        }

        /// <summary>
        /// On a client, after the snapshot: waits until the world the host sent has finished loading (the game's
        /// LoadingWorldCompletedEvent). True at once if no load was started.
        /// <para>
        /// The load always starts from the main menu (a client in a world goes there first, <see cref="LoadThroughFrontEnd"/>),
        /// where the game is in its Loading state until the event; the game in its world with the save manager free
        /// also counts, as a fallback.
        /// </para>
        /// </summary>
        /// <returns>False if it took longer than <paramref name="timeoutSeconds"/>, or the main menu never came.</returns>
        public virtual async UniTask<bool> WaitForWorldLoaded(float timeoutSeconds)
        {
            bool loaded = await WaitUntil(() =>
            {
                if (!m_LoadingHostWorld || m_TripFailed)
                {
                    return true;
                }

                SaveGameManager manager = SaveGameManager.Instance;
                return !m_ThroughFrontEnd && manager != null && IsWorldReady(manager);
            }, timeoutSeconds);

            loaded &= !m_TripFailed;
            m_LoadingHostWorld = false;
            m_TripFailed = false;
            return loaded;
        }

        /// <summary>Polls once a frame until the condition holds. Returns false if the time ran out first.</summary>
        private static async UniTask<bool> WaitUntil(Func<bool> condition, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    return false;
                }

                await UniTask.Yield();
            }

            return true;
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            try
            {
                uint hostSaveVersion = reader.ReadUInt32();
                byte[] bytes = reader.ReadAllBytes();
                Log("Received a world of " + bytes.Length + " bytes (save version " + hostSaveVersion + ") from the host");
                if (hostSaveVersion != SyncFile.GameSaveVersion)
                {
                    LogError($"The host's game writes save version {hostSaveVersion} but this game reads version {SyncFile.GameSaveVersion}. Not loading its world.");
                    return false;
                }

                if (bytes.Length == 0)
                {
                    LogError("The host sent an empty world. Not loading it.");
                    return false;
                }

                SaveGameManager manager = SaveGameManager.Instance;
                if (!manager.IsIdle)
                {
                    // LoadGame silently does nothing while another save or load is running
                    LogError("The game is busy saving or loading. Not loading the world sent by the host.");
                    return false;
                }

                SyncFile file = new SyncFile();
                file.results = bytes;
                file.SaveVersion = hostSaveVersion;

                m_LoadingHostWorld = true;
                m_TripFailed = false;
                m_Trip++;
                if (Singleton<TotsSystemGameStates>.Instance.Current != TotsSystemGameStates.RunningState.FrontEnd)
                {
                    // BUG-80: the game loads a world only from the main menu; replacing one in place leaves the old
                    // world's objects updating while it is torn down (about a thousand exceptions)
                    m_ThroughFrontEnd = true;
                    LoadThroughFrontEnd(file, m_Trip).Forget();
                    return true;
                }

                StartLoad(file);
                return true;
            }
            catch (Exception e)
            {
                m_LoadingHostWorld = false;
                m_ThroughFrontEnd = false;
                Debug.LogException(e);
                return false;
            }
        }

        /// <summary>
        /// The same two calls as the game's own Load button, from the main menu.
        /// reloadWorld must be true: with false the game runs the whole load in a tight loop inside LoadGame,
        /// and the streaming tasks it waits on only finish across frames.
        /// The load ends with the game's LoadingWorldCompletedEvent, which WaitForWorldLoaded waits for.
        /// </summary>
        private static void StartLoad(SyncFile file)
        {
            SaveGameManager.Instance.LoadGame(file, reloadWorld: true);
            Singleton<TotsSystemGameStates>.Instance.LoadWorld();
        }

        /// <summary>
        /// BUG-80: a client in a world of its own (a 4.2 resync, a 4.4 reconnect, a join from inside a world) quits to
        /// the main menu first, as the Lorebook's quit does (the room kept), and loads the host's world once the main
        /// menu is up, as a load from it does. A trip ended by leaving the room stays in the main menu.
        /// </summary>
        private async UniTaskVoid LoadThroughFrontEnd(SyncFile file, int trip)
        {
            bool StillWanted() => trip == m_Trip && m_LoadingHostWorld;
            float started = Time.realtimeSinceStartup;
            float deadline = started + FrontEndWaitSeconds;
            try
            {
                TotsSystemGameStates states = Singleton<TotsSystemGameStates>.Instance;

                // A world of its own still loading is let finish (it cannot be quit before it has its game states)
                while (states.Current == TotsSystemGameStates.RunningState.Loading && Time.realtimeSinceStartup < deadline)
                {
                    await UniTask.Yield();
                    if (!StillWanted())
                    {
                        return;
                    }
                }

                if (states.Current == TotsSystemGameStates.RunningState.InWorld)
                {
                    Log("This game is in a world: quitting to the main menu, as the game does before a load, to load the host's world from there (BUG-80).");
                    Multiplayer.TotsGameStates_Patches.KeepRoom = true;
                    try
                    {
                        Singleton<TotsGameStates>.Instance.RestartGame();
                    }
                    finally
                    {
                        Multiplayer.TotsGameStates_Patches.KeepRoom = false;
                    }
                }

                // Ten frames in a row, as the game's front-end loading screen waits for streaming to settle
                int readyFrames = 0;
                while ((readyFrames = FrontEndReady(states) ? readyFrames + 1 : 0) < 10)
                {
                    if (Time.realtimeSinceStartup > deadline)
                    {
                        LogError($"The main menu did not come up within {FrontEndWaitSeconds} s of quitting this game's world. Not loading the host's world.");
                        m_TripFailed = true;
                        return;
                    }

                    // "Press any key" (shown once a process, normally gone by now)
                    if (yapmTotsInitialFlow.IsReady())
                    {
                        yapmTotsInitialFlow.Proceed();
                    }

                    await UniTask.Yield();
                    if (!StillWanted())
                    {
                        Log("Left the room on the way to the main menu: the host's world is not loaded; this game stays in the main menu.");
                        return;
                    }
                }

                Log($"The main menu is up {Time.realtimeSinceStartup - started:0.0} s after quitting this game's world; loading the host's world from it.");
                m_ThroughFrontEnd = false;
                StartLoad(file);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                m_TripFailed = true;
            }
            finally
            {
                if (trip == m_Trip)
                {
                    m_ThroughFrontEnd = false;
                }
            }
        }

        /// <summary>
        /// The main menu is up as a player would use it: the old world unloaded (the menu's page shows at once, before
        /// the world has started to unload), the front end's loading screen gone, streaming and the save manager idle,
        /// the main menu page showing.
        /// </summary>
        private static bool FrontEndReady(TotsSystemGameStates states)
        {
            if (states.Current != TotsSystemGameStates.RunningState.FrontEnd || states.m_FrontEndGameState.m_LoadingState.IsAwake)
            {
                return false;
            }

            TotS.Streaming.StreamingScene world = states.m_InWorldGameState.m_WorldScene;
            if ((world != null && !world.IsUnloaded) || UnityEngine.SceneManagement.SceneManager.GetSceneByName("StreamingWorld").isLoaded)
            {
                return false;
            }

            if (SaveGameManager.Instance == null || !SaveGameManager.Instance.IsIdle ||
                !Singleton<TotS.Streaming.StreamingManager>.TryGetInstance(out TotS.Streaming.StreamingManager streaming) || !streaming.IsIdle)
            {
                return false;
            }

            TotS.UI.FrontEndMainMenuPage menu = Multiplayer.FrontEndMainMenuPagePatches.MainMenuPage;
            return menu != null && menu.isActiveAndEnabled;
        }

        public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(Room, roomChangeType);

            // A load already started carries on, but nothing waits for it any more
            if (roomChangeType == RoomChangeType.Left)
            {
                m_LoadingHostWorld = false;
                m_ThroughFrontEnd = false;
            }
        }
    }
}
