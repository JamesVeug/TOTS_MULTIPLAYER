using System;
using System.Collections.Generic;
using System.IO;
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

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            writer.Write(GetBytes());
        }

        public virtual byte[] GetBytes()
        {
            Debug.Log("SaveGameManagerService make a save to: " + TemporaryFilePathWrite);
            SyncFile file = new SyncFile();
            SaveGameManager.SaveOperation saveOperation = new SaveGameManager.SaveOperation(SaveGameManager.Instance, file);
            while (!saveOperation.IsDone)
            {
                saveOperation.Update();
            }

            if (!File.Exists(TemporaryFilePathWrite))
            {
                Debug.LogError("Could not find file to get save bytes: " + TemporaryFilePathWrite);
                return Array.Empty<byte>();
            }

            Queue<int> v;
            
            byte[] bytes = file.results;
            Debug.Log("SaveGameManagerService Saved bytes of size " + bytes.Length + " from file: " + TemporaryFilePathWrite);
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