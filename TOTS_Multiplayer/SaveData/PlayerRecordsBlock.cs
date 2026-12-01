using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TotS.Items;
using TotS.SaveGame;

namespace Multiplayer;

/// <summary>
/// The layout of this mod's save block (<c>NetworkPlayerSaveData</c>), read in one place for the game's load, the join
/// snapshot and the save tools (BUG-97).
/// <para>
/// The body (after the block's version): [shared inventories: int32, always 0 since G-14, each an ID and an inventory]
/// [record count: int32] then each record, then the block's later parts (version 7 on: who may change the host's home, A-18d;
/// version 8: the queued meal's home, A-18e; version 9: its invitations, A-20).
/// </para>
/// <para>
/// From version 10 each record and the later parts as a whole have their length (int32) before them, so a record that cannot
/// be read is stepped over and kept as its bytes while the others are read. Before 10 a record has no length: one that cannot
/// be read ends the read (<see cref="Read"/> throws), and the caller keeps the whole block unread.
/// </para>
/// </summary>
internal sealed class PlayerRecordsBlock
{
    /// <summary>The version this build writes; it reads 1 to this.</summary>
    public const int CurrentVersion = 10;

    // More records than any world has: a count past this is a damaged block
    private const int MaxRecords = 100000;

    public static bool CanRead(int version) => version >= 1 && version <= CurrentVersion;

    /// <summary>One player's record as the block holds it.</summary>
    public sealed class Record
    {
        /// <summary>The user ID it is filed under; null when not even that could be read.</summary>
        public string UserID;

        /// <summary>What was read; null when it could not be (<see cref="Error"/>).</summary>
        public NetworkPlayerData Data;

        /// <summary>Its bytes as written: the user ID, then the record (<see cref="NetworkPlayerData.WriteSaveGame"/>).</summary>
        public byte[] Bytes;

        /// <summary>Where <see cref="Bytes"/> start in the block's body.</summary>
        public int Offset;

        /// <summary>Why it could not be read, or null.</summary>
        public string Error;
    }

    public int Version;

    public readonly List<Record> Records = new List<Record>();

    /// <summary>Version 10: why the block's later parts could not be read (they then take their defaults), or null.</summary>
    public string TailError;

    /// <summary>
    /// Reads a block's body (the bytes after its version). Every record that can be read gets its data; in version 10 one that
    /// cannot is listed with its <see cref="Record.Error"/>. A failure that leaves the rest of the block unreadable throws: an
    /// unknown version, a record before version 10, a count or length that does not fit. The block's later parts (version 7 on)
    /// are given to <paramref name="readTail"/> (null: skipped); in version 10 from their own bytes, a failure there being
    /// <see cref="TailError"/> rather than a throw.
    /// </summary>
    public static PlayerRecordsBlock Read(byte[] body, int version, Action<BinaryReader, int> readTail)
    {
        if (!CanRead(version))
        {
            throw new InvalidDataException($"block version {version}: this build of the mod reads versions 1 to {CurrentVersion}");
        }

        PlayerRecordsBlock block = new PlayerRecordsBlock { Version = version };
        SaveGameContext context = new SaveGameContext(reloadWorld: false, newGame: false);
        using MemoryStream stream = new MemoryStream(body, writable: false);
        using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8);

        // Blocks written before the household inventories were left to InventoryManager carry a copy of them. Stepped over:
        // they must never be applied, InventoryManager has already loaded the real ones.
        int shared = reader.ReadInt32();
        if (shared < 0 || shared > MaxRecords)
        {
            throw new InvalidDataException($"a count of {shared} shared inventories");
        }

        for (int i = 0; i < shared; i++)
        {
            reader.ReadString(); // inventory ID
            SkipInventory(reader);
        }

        int count = reader.ReadInt32();
        if (count < 0 || count > MaxRecords)
        {
            throw new InvalidDataException($"a count of {count} player records");
        }

        for (int i = 0; i < count; i++)
        {
            if (version >= 10)
            {
                int length = reader.ReadInt32();
                if (length < 0 || length > stream.Length - stream.Position)
                {
                    throw new InvalidDataException($"player record {i + 1} of {count}: a length of {length} with {stream.Length - stream.Position} byte(s) left");
                }

                int offset = (int)stream.Position;
                block.Records.Add(ReadRecord(reader.ReadBytes(length), offset, version, context));
                continue;
            }

            // Before version 10 a record that cannot be read leaves no way to find the next: the throw ends the read
            int start = (int)stream.Position;
            NetworkPlayerData data = new NetworkPlayerData { UserID = reader.ReadString() };
            data.ReadSaveGame(context, reader, version);
            block.Records.Add(new Record { UserID = data.UserID, Data = data, Offset = start, Bytes = Slice(body, start, (int)stream.Position - start) });
        }

        if (version >= 10)
        {
            int length = reader.ReadInt32();
            if (length < 0 || length > stream.Length - stream.Position)
            {
                throw new InvalidDataException($"the block's later parts: a length of {length} with {stream.Length - stream.Position} byte(s) left");
            }

            byte[] tail = reader.ReadBytes(length);
            if (readTail != null)
            {
                try
                {
                    using MemoryStream tailStream = new MemoryStream(tail, writable: false);
                    using BinaryReader tailReader = new BinaryReader(tailStream, Encoding.UTF8);
                    readTail(tailReader, version);
                    if (tailStream.Position != tailStream.Length)
                    {
                        throw new InvalidDataException($"{tailStream.Length - tailStream.Position} byte(s) left over");
                    }
                }
                catch (Exception e)
                {
                    block.TailError = $"{e.GetType().Name}: {e.Message}";
                }
            }
        }
        else
        {
            readTail?.Invoke(reader, version);
        }

        return block;
    }

    private static Record ReadRecord(byte[] bytes, int offset, int version, SaveGameContext context)
    {
        Record record = new Record { Bytes = bytes, Offset = offset };
        try
        {
            using MemoryStream stream = new MemoryStream(bytes, writable: false);
            using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8);
            record.UserID = reader.ReadString();
            NetworkPlayerData data = new NetworkPlayerData { UserID = record.UserID };
            data.ReadSaveGame(context, reader, version);
            if (stream.Position != stream.Length)
            {
                throw new InvalidDataException($"{stream.Length - stream.Position} byte(s) left over after the record");
            }

            record.Data = data;
        }
        catch (Exception e)
        {
            record.Error = $"{e.GetType().Name}: {e.Message}";
        }

        return record;
    }

    /// <summary>
    /// Writes a version <see cref="CurrentVersion"/> body: each record's bytes (a user ID, then the record) with its length,
    /// then the later parts that <paramref name="writeTail"/> writes, with their length.
    /// </summary>
    public static void Write(BinaryWriter writer, IReadOnlyList<byte[]> records, Action<BinaryWriter> writeTail)
    {
        // Shared inventory count. Always 0: the game's InventoryManager saves the household inventories itself. The field stays
        // so every version keeps the version 1 layout's start.
        writer.Write(0);
        writer.Write(records.Count);
        foreach (byte[] record in records)
        {
            writer.Write(record.Length);
            writer.Write(record);
        }

        byte[] tail;
        using (MemoryStream stream = new MemoryStream())
        {
            using (BinaryWriter tailWriter = new BinaryWriter(stream, new UTF8Encoding(), leaveOpen: true))
            {
                writeTail?.Invoke(tailWriter);
            }

            tail = stream.ToArray();
        }

        writer.Write(tail.Length);
        writer.Write(tail);
    }

    /// <summary>Where a record's own data starts in its bytes: past the user ID.</summary>
    public static int UserIdLength(byte[] recordBytes)
    {
        using MemoryStream stream = new MemoryStream(recordBytes, writable: false);
        using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8);
        reader.ReadString();
        return (int)stream.Position;
    }

    private static byte[] Slice(byte[] bytes, int start, int count)
    {
        byte[] slice = new byte[count];
        Buffer.BlockCopy(bytes, start, slice, 0, count);
        return slice;
    }

    /// <summary>
    /// Advances the reader past one inventory as Inventory.WriteSaveGame lays it out (version, item count, one ItemID per item)
    /// without touching any inventory.
    /// </summary>
    private static void SkipInventory(BinaryReader reader)
    {
        int inventoryVersion = reader.ReadInt32();
        if (inventoryVersion != 1)
        {
            return; // same as Inventory.ReadSaveGame: other versions carry no item list
        }

        int itemCount = reader.ReadInt32();
        for (int i = 0; i < itemCount; i++)
        {
            ItemID.Read(reader);
        }
    }
}
