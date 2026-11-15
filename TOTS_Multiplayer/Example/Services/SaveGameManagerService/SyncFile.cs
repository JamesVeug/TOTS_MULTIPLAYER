using System;
using System.IO;
using System.Threading.Tasks;
using TotS;
using TotS.Preferences;
using TotS.SaveGame;

public class SyncFile : SaveGameManager.ISaveFile
    {
      public string DisplayName { get; }
      public SaveGameManager.SaveType SaveType { get; }
      public int ManualSaveSlot { get; }
      public DateTime TimeStamp { get; }
      public PlayerName PlayerName { get; }
      public uint SaveVersion { get; }
      public string Tag { get; }
      public ulong PlayTimeSeconds { get; }

      public byte[] results;

      public SyncFile()
      {
      }

      public bool TryReadMetaData()
      {
        return false;
      }

      public void SkipMetaData(Stream reader) {}

      public void WriteMetaData(BinaryWriter writer)
      {
        
      }

      public Task AsyncWrite(MemoryStream stream)
      {
        results = stream.ToArray();
        return Task.CompletedTask;
      }

      public Task AsyncRead(MemoryStream stream)
      {
        stream.Write(results, 0, results.Length);
        return Task.CompletedTask;
      }

      public void Delete()
      {
        
      }
    }