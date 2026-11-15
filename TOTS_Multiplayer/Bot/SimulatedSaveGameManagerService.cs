using System.IO;
using Cysharp.Threading.Tasks;
using TotS.SaveGame;
using UnityEngine;

namespace RealtimeService
{
    public class SimulatedSaveGameManagerService : SaveGameManagerService
    {
        public override UniTask<byte[]> GetBytes()
        {
            SaveGameManager.SaveFileSystemWin32.SaveFileWin32 file = (SaveGameManager.SaveFileSystemWin32.SaveFileWin32)SaveGameManager.Instance.FileSystem.GetFiles()[0];
            byte[] readAllBytes = File.ReadAllBytes(file.m_FilePath);
            Debug.Log("SimulatedSaveGameManagerService read " + file.m_FilePath + " recent save data of size: " + readAllBytes.Length);
            return UniTask.FromResult(readAllBytes);
        }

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