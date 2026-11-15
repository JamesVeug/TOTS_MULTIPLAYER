using System;
using System.Collections.Generic;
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
        private string TemporaryFilePathWrite => Path.Combine(Application.temporaryCachePath, "MultiplayerSaveFile_Write.tots");
        private string TemporaryFilePathRead => Path.Combine(Application.temporaryCachePath, "MultiplayerSaveFile_Read.tots");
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
            await UniTask.WaitUntil(() => manager == null || manager.IsIdle);
            if (manager == null)
            {
                return Array.Empty<byte>();
            }

            SyncFile file = new SyncFile();
            SaveGameManager.SaveOperation saveOperation = new SaveGameManager.SaveOperation(manager, file);
            manager.m_CurrentOperation = saveOperation; // SaveGameManager.Update drives it and clears it when done
            await UniTask.WaitUntil(() => manager == null || saveOperation.IsDone);

            byte[] bytes = file.results;
            if (bytes == null)
            {
                Debug.LogError("SaveGameManagerService: the save operation produced no data");
                return Array.Empty<byte>();
            }

            Debug.Log("SaveGameManagerService saved the world into " + bytes.Length + " bytes");
            return bytes;
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            Debug.Log("SaveGameManagerService syncing data: " + TemporaryFilePathWrite);
            try
            {
                if (!Directory.Exists(Path.GetDirectoryName(TemporaryFilePathRead)))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(TemporaryFilePathRead));
                }

                byte[] bytes = reader.ReadAllBytes();
                Debug.Log("SaveGameManagerService writing temporary file of size " + bytes.Length + " at file: " + TemporaryFilePathWrite);
                File.WriteAllBytes(TemporaryFilePathRead, bytes);

                SyncFile file = new SyncFile();
                file.TryReadMetaData();
                SaveGameManager.Instance.LoadGame(file, false);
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