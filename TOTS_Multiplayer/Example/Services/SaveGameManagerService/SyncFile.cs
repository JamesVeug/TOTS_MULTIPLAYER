using System;
using System.IO;
using System.Reflection;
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
      // LoadOperation.Read only reads the systems when this is a version the game knows (2-5); 0 makes it skip everything
      public uint SaveVersion { get; set; } = GameSaveVersion;
      public string Tag { get; }
      public ulong PlayTimeSeconds { get; }

      public byte[] results;

      public SyncFile()
      {
      }

      /// <summary>
      /// The save format version of the running game (SaveGameManager.kSaveGameVersion).
      /// Read from the loaded game assembly so that two different game builds report different numbers;
      /// the constant compiled into this plugin is only the fallback.
      /// </summary>
      public static uint GameSaveVersion
      {
        get
        {
          FieldInfo constant = typeof(SaveGameManager).GetField("kSaveGameVersion", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
          if (constant != null && constant.IsLiteral && constant.GetRawConstantValue() is uint version)
          {
            return version;
          }

          return SaveGameManager.kSaveGameVersion;
        }
      }

      public bool TryReadMetaData()
      {
        return false;
      }

      public void SkipMetaData(Stream reader) {}

      public void WriteMetaData(BinaryWriter writer)
      {
        
      }

      /// <summary>
      /// Called with the save's bytes from <see cref="AsyncWrite"/>, which the game's SaveOperation calls in the same
      /// step in which it has just written every system: the moment the save describes.
      /// </summary>
      public Action<byte[]> Written;

      public Task AsyncWrite(MemoryStream stream)
      {
        results = stream.ToArray();
        try
        {
          Written?.Invoke(results);
        }
        catch (Exception e)
        {
          // Thrown into the game's save operation it would stop the save from finishing
          UnityEngine.Debug.LogException(e);
        }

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