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
                bool done;
                try
                {
                    done = await WaitUntil(() => manager == null || saveOperation.IsDone, SaveWaitSeconds);
                }
                finally
                {
                    Multiplayer.HostSaves.JoinSnapshotWriting = false;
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

        /// <summary>A client can take the host's world now: the game is not saving or loading.</summary>
        public virtual bool IsReadyToLoadWorld
        {
            get
            {
                SaveGameManager manager = SaveGameManager.Instance;
                return manager != null && manager.IsIdle;
            }
        }

        /// <summary>
        /// On a client, after the snapshot: waits until the world the host sent has finished loading (the game's
        /// LoadingWorldCompletedEvent). True at once if no load was started.
        /// <para>
        /// A join from inside a world (multiplayer_join with force) may reload it without the loading screen, and so
        /// without that event; then the load counts as done when the save manager is free and the game is in its
        /// world. From the main menu that cannot hold early: the game is in its Loading state until the event.
        /// </para>
        /// </summary>
        /// <returns>False if it took longer than <paramref name="timeoutSeconds"/>.</returns>
        public virtual async UniTask<bool> WaitForWorldLoaded(float timeoutSeconds)
        {
            bool loaded = await WaitUntil(() =>
            {
                if (!m_LoadingHostWorld)
                {
                    return true;
                }

                SaveGameManager manager = SaveGameManager.Instance;
                return manager != null && IsWorldReady(manager);
            }, timeoutSeconds);

            m_LoadingHostWorld = false;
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

                // The same two calls as the game's own Load button.
                // reloadWorld must be true: with false the game runs the whole load in a tight loop inside LoadGame,
                // and the streaming tasks it waits on only finish across frames.
                // The load ends with the game's LoadingWorldCompletedEvent, which WaitForWorldLoaded waits for.
                m_LoadingHostWorld = true;
                manager.LoadGame(file, reloadWorld: true);
                Singleton<TotsSystemGameStates>.Instance.LoadWorld();
                return true;
            }
            catch (Exception e)
            {
                m_LoadingHostWorld = false;
                Debug.LogException(e);
                return false;
            }
        }

        public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(Room, roomChangeType);

            // A load already started carries on, but nothing waits for it any more
            if (roomChangeType == RoomChangeType.Left)
            {
                m_LoadingHostWorld = false;
            }
        }
    }
}
