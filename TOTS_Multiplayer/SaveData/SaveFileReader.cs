using System;
using System.IO;
using System.Linq;
using System.Text;
using TotS.SaveGame;

namespace Multiplayer;

/// <summary>
/// Reads one save system's block from a save file on disk, without loading the save and without the game's own reader
/// (<c>ISaveFile.AsyncRead</c>), which would make that save the one Continue loads. Used for a joiner's look (G-08) and
/// the item ID check (G-09).
/// </summary>
internal static class SaveFileReader
{
    /// <summary>
    /// A save by its name in the game's save list (its file name without .tots); empty means the save Continue would load.
    /// Null, with the reason, when there is none or it is not a file this mod can read.
    /// </summary>
    public static SaveGameManager.SaveFileSystemWin32.SaveFileWin32 Find(string saveName, out string error)
    {
        error = null;
        SaveGameManager saves = SaveGameManager.Instance;
        if (saves == null || saves.FileSystem == null)
        {
            error = "the game's save manager is not there";
            return null;
        }

        SaveGameManager.ISaveFile file;
        if (string.IsNullOrWhiteSpace(saveName))
        {
            file = saves.FileSystem.GetMostRecentSaveFile();
            if (file == null)
            {
                error = "there is no save Continue would load";
                return null;
            }
        }
        else
        {
            saveName = saveName.Trim();
            if (saveName.EndsWith(".tots", StringComparison.OrdinalIgnoreCase))
            {
                saveName = saveName.Substring(0, saveName.Length - ".tots".Length);
            }

            file = saves.FileSystem.GetFiles().FirstOrDefault(f => string.Equals(f.DisplayName, saveName, StringComparison.OrdinalIgnoreCase));
            if (file == null)
            {
                error = $"no save named '{saveName}' (names are the save files' names without .tots)";
                return null;
            }
        }

        // Only the PC's file system keeps saves as files
        if (!(file is SaveGameManager.SaveFileSystemWin32.SaveFileWin32 win32))
        {
            error = $"saves on this platform ({file.GetType().Name}) are not files this mod can read";
            return null;
        }

        return win32;
    }

    /// <summary>One save system's block (<c>ISaveGameSystem.GetSystemKey</c>), in the layout the game's save writer uses after the file's metadata; null when the save has none.</summary>
    public static byte[] ReadSystemBlock(SaveGameManager.SaveFileSystemWin32.SaveFileWin32 file, string key)
    {
        using (FileStream stream = new FileStream(file.m_FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            file.SkipMetaData(stream);
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    string blockKey = reader.ReadString();
                    int length = reader.ReadInt32();
                    if (blockKey == key)
                    {
                        return reader.ReadBytes(length);
                    }

                    stream.Seek(length, SeekOrigin.Current);
                }
            }
        }

        return null;
    }

    /// <summary>Several save systems' blocks in one read of the file (as <see cref="ReadSystemBlock"/>): those the save has, by key.</summary>
    public static System.Collections.Generic.Dictionary<string, byte[]> ReadSystemBlocks(SaveGameManager.SaveFileSystemWin32.SaveFileWin32 file, params string[] keys)
    {
        System.Collections.Generic.Dictionary<string, byte[]> blocks = new System.Collections.Generic.Dictionary<string, byte[]>();
        using (FileStream stream = new FileStream(file.m_FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            file.SkipMetaData(stream);
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                int count = reader.ReadInt32();
                for (int i = 0; i < count && blocks.Count < keys.Length; i++)
                {
                    string blockKey = reader.ReadString();
                    int length = reader.ReadInt32();
                    if (keys.Contains(blockKey))
                    {
                        blocks[blockKey] = reader.ReadBytes(length);
                    }
                    else
                    {
                        stream.Seek(length, SeekOrigin.Current);
                    }
                }
            }
        }

        return blocks;
    }
}
