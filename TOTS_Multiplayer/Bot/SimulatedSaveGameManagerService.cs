using System;
using System.IO;
using Cysharp.Threading.Tasks;
using TotS.SaveGame;
using UnityEngine;

namespace RealtimeService
{
    public class SimulatedSaveGameManagerService : SaveGameManagerService
    {
        /// <summary>
        /// A bot never really hosts (BUG-49). If it did, it would send the most recent save file from disk, header
        /// included, rather than save the host's world a second time.
        /// </summary>
        public override UniTask<bool> SnapshotWorld(Action capture)
        {
            SaveGameManager.SaveFileSystemWin32.SaveFileWin32 file = (SaveGameManager.SaveFileSystemWin32.SaveFileWin32)SaveGameManager.Instance.FileSystem.GetFiles()[0];
            m_SyncBytes = File.ReadAllBytes(file.m_FilePath);
            Debug.Log("SimulatedSaveGameManagerService read " + file.m_FilePath + " recent save data of size: " + m_SyncBytes.Length);
            capture();
            return UniTask.FromResult(true);
        }

        /// <summary>The bot loads no world, so it is always ready for one.</summary>
        public override bool IsReadyToLoadWorld => true;

        /// <summary>
        /// A bot runs inside the host's process and shares its SaveGameManager.
        /// Loading the received world here would reload the host's own world, so the data is discarded.
        /// </summary>
        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            Debug.Log("SimulatedSaveGameManagerService ignoring the world sent by the host");
            return true;
        }
    }
}
