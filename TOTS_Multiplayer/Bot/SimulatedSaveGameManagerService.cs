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
        /// A bot never hosts: it only joins its own game's room, and leaves it when the host does (BUG-65). Should it
        /// ever be asked for a world, it sends an empty one, which the joiner refuses (the base class's way when no
        /// world can be saved), rather than a save file from disk, whose header <c>SyncFile</c> cannot read (BUG-49), or
        /// a second save of the world this process's game is playing.
        /// </summary>
        public override UniTask<bool> SnapshotWorld(Action capture)
        {
            LogError("A test bot cannot host a world: sending an empty one, which the joiner refuses.");
            m_SyncBytes = Array.Empty<byte>();
            capture();
            return UniTask.FromResult(false);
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
