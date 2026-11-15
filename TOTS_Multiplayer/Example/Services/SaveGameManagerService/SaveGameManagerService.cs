using System;
using System.IO;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts.utils;
using TotS;
using TotS.SaveGame;
using UnityEngine;


namespace RealtimeService
{
    public class SaveGameManagerService : ANetworkService
    {
        public override ServiceTypes ServiceType => ServiceTypes.SaveGameManagerService;

        protected override void StartListeningForPackets()
        {
            // I am sending a packet so parse the command
            // OnPreSendPacket<MessageNetworkEvent>(OnPreSendMessage);

            // I am receiving a packet from the network. Nothing to do here 
            // !kick playerName is a separate packet send after this packet
            // OnReceivedPacket<MessageNetworkEvent>(OnReceiveMessage);
        }

        // The world save made by PrepareSyncPacketData for the sync packet that is about to be written
        private byte[] m_SyncBytes = Array.Empty<byte>();

        public override async UniTask PrepareSyncPacketData()
        {
            m_SyncBytes = await GetBytes();
        }

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            // Payload: the host's save format version, then the save
            writer.Write(SyncFile.GameSaveVersion);
            writer.Write(m_SyncBytes);
        }

        /// <summary>
        /// Saves the world into memory and returns the bytes.
        /// The save is handed to the game's SaveGameManager, which advances it one step per frame like any other save.
        /// Some systems (StreamingManager) need several frames to settle before they can write.
        /// </summary>
        public virtual async UniTask<byte[]> GetBytes()
        {
            SaveGameManager manager = SaveGameManager.Instance;
            if (manager == null)
            {
                Debug.LogError("SaveGameManagerService: no SaveGameManager, sending an empty world");
                return Array.Empty<byte>();
            }

            // Never overlap a save or load the game is already running
            if (!await WaitUntil(() => manager == null || manager.IsIdle) || manager == null)
            {
                Debug.LogError("SaveGameManagerService: the game stayed busy saving or loading, sending an empty world");
                return Array.Empty<byte>();
            }

            SyncFile file = new SyncFile();
            SaveGameManager.SaveOperation saveOperation = new SaveGameManager.SaveOperation(manager, file);
            manager.m_CurrentOperation = saveOperation; // SaveGameManager.Update drives it and clears it when done
            if (!await WaitUntil(() => manager == null || saveOperation.IsDone))
            {
                Debug.LogError("SaveGameManagerService: saving the world did not finish, sending an empty world");
                return Array.Empty<byte>();
            }

            byte[] bytes = file.results;
            if (bytes == null)
            {
                Debug.LogError("SaveGameManagerService: the save operation produced no data");
                return Array.Empty<byte>();
            }

            Debug.Log("SaveGameManagerService saved the world into " + bytes.Length + " bytes");
            return bytes;
        }

        // How long the host waits for the game's save manager before giving up on a world save
        private const float SaveWaitSeconds = 60f;

        /// <summary>Polls until the condition holds. Returns false if SaveWaitSeconds passed first.</summary>
        private static async UniTask<bool> WaitUntil(Func<bool> condition)
        {
            float deadline = Time.realtimeSinceStartup + SaveWaitSeconds;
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
                Debug.Log("SaveGameManagerService received a world of " + bytes.Length + " bytes (save version " + hostSaveVersion + ") from the host");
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
                manager.LoadGame(file, reloadWorld: true);
                Singleton<TotsSystemGameStates>.Instance.LoadWorld();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
        }
    }
}