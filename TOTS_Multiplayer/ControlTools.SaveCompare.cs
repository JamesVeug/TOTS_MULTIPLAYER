using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using TotS.Items;
using TotS.SaveGame;
using SaveGameManagerFile = TotS.SaveGame.SaveGameManager.SaveFileSystemWin32.SaveFileWin32;

namespace Multiplayer;

/// <summary>
/// 4.12's save compatibility test: <c>multiplayer_save_compare</c> reads two save files on disk (never loading them) and says
/// what differs, system block by system block, with the parts a session without this mod could lose looked at closely: this
/// mod's records (each byte for byte, their homes and settings, and whether every item a record names is still in the save's
/// items), the items, the areas' buffers and the household inventories. Run with the mod on, after a session played any way.
/// </summary>
internal static partial class ControlTools
{
    private static void RegisterSaveCompare(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "save_compare",
            "4.12's save compatibility test: compares two save files on disk without loading them. For every save system's block: in " +
            "which save, its size, equal or not. Then this mod's block (NetworkPlayerSaveData): each player record byte for byte, its home " +
            "and who may change it, the host's home's setting, and for each save how many of the items a record names (its inventories " +
            "and its home) are missing from that save's items. The items (ItemManager): counts, IDs only in one save (with their type), " +
            "items whose record changed. The areas (StreamingManager): scenes whose buffer changed or that only one save has. The " +
            "household inventories (InventoryManager): coins and which inventories changed. One save alone (b left out) gives the same " +
            "report of that save without the comparison. Read only.",
            (Func<string, string>)SaveCompare,
            "{\"type\": \"object\", \"properties\": {" +
            "\"a\": {\"type\": \"string\", \"description\": \"The first save's name (list_saves); default: the save Continue would load.\"}, " +
            "\"b\": {\"type\": \"string\", \"description\": \"The second save's name.\"}, " +
            "\"limit\": {\"type\": \"number\", \"description\": \"Most IDs or names listed per difference (default 15).\"}}}",
            readOnly: true);
    }

    private sealed class SaveImage
    {
        public string Name;
        public readonly List<(string key, byte[] bytes)> Blocks = new List<(string, byte[])>();
        public int ModVersion = -1;
        public readonly Dictionary<string, (string hash, NetworkPlayerData data)> Records = new Dictionary<string, (string, NetworkPlayerData)>(StringComparer.OrdinalIgnoreCase);
        public string BaseAccess;
        public string MealHome;
        public string ModError;
        public readonly Dictionary<ulong, (string hash, string type)> Items = new Dictionary<ulong, (string, string)>();
        public string ItemsError;
        public readonly Dictionary<string, string> Scenes = new Dictionary<string, string>(StringComparer.Ordinal);
        public int Currency = int.MinValue;
        public readonly Dictionary<string, string> Inventories = new Dictionary<string, string>(StringComparer.Ordinal);

        public byte[] Block(string key) => Blocks.FirstOrDefault(b => b.key == key).bytes;
    }

    private static string Hash(byte[] bytes, int offset = 0, int count = -1)
    {
        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(bytes, offset, count < 0 ? bytes.Length - offset : count);
        return BitConverter.ToString(hash, 0, 6).Replace("-", "").ToLowerInvariant();
    }

    private static SaveImage ReadSaveImage(SaveGameManagerFile file)
    {
        SaveImage image = new SaveImage { Name = file.DisplayName };
        using (FileStream stream = new FileStream(file.m_FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            file.SkipMetaData(stream);
            using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true);
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string key = reader.ReadString();
                int length = reader.ReadInt32();
                image.Blocks.Add((key, reader.ReadBytes(length)));
            }
        }

        ReadModBlock(image);
        ReadItems(image);
        ReadScenes(image);
        ReadInventories(image);
        return image;
    }

    private static void ReadModBlock(SaveImage image)
    {
        byte[] block = image.Block("NetworkPlayerSaveData");
        if (block == null)
        {
            return;
        }

        if (block.Length == 0)
        {
            // The game writes a block of no bytes for a save system it has seen earlier in the session and this save lacks
            // (SaveGameManager.SystemInfo keeps every key); its read gives the system ReadEmptySaveGame, as for no block
            image.ModError = "an empty block (the game reads it as none)";
            return;
        }

        try
        {
            image.ModVersion = BitConverter.ToInt32(block, 0);
            byte[] body = new byte[block.Length - 4];
            Buffer.BlockCopy(block, 4, body, 0, body.Length);
            PlayerRecordsBlock read = PlayerRecordsBlock.Read(body, image.ModVersion, (reader, version) =>
            {
                if (version >= 7 && reader.ReadBoolean())
                {
                    image.BaseAccess = HomeAccess.Read(reader).ToString();
                }

                if (version >= 8 && reader.ReadBoolean())
                {
                    image.MealHome = reader.ReadString() + " at " + reader.ReadString(); // A-18e
                }

                if (version >= 9 && reader.ReadBoolean())
                {
                    // A-20: the queued meal's invitations, stepped over
                    reader.ReadString();
                    reader.ReadString();
                    reader.ReadString();
                    int invited = reader.ReadInt32();
                    for (int i = 0; i < invited; i++)
                    {
                        reader.ReadString();
                        reader.ReadString();
                        reader.ReadByte();
                    }
                }
            });

            int unreadable = 0;
            foreach (PlayerRecordsBlock.Record record in read.Records)
            {
                // BUG-97: a record this build cannot read (version 10 on) is listed with no data, under its user ID if that could be read
                string key = record.Data != null ? record.Data.UserID : record.UserID ?? $"(unreadable record {++unreadable})";
                image.Records[key] = (Hash(record.Bytes), record.Data);
            }

            if (read.TailError != null)
            {
                image.ModError = "the block's later parts: " + read.TailError;
            }
        }
        catch (Exception e)
        {
            image.ModError = "could not read it all: " + e.Message;
        }
    }

    private static void ReadItems(SaveImage image)
    {
        byte[] block = image.Block("ItemManager");
        if (block == null)
        {
            return;
        }

        try
        {
            using MemoryStream stream = new MemoryStream(block);
            using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8);
            reader.ReadInt32(); // version
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                int start = (int)stream.Position;
                SerialisedID type = SerialisedID.Read(reader);
                ulong id;
                using (SizedStreamData.StartRead(reader))
                {
                    id = reader.ReadUInt64();
                }

                image.Items[id] = (Hash(block, start, (int)stream.Position - start), type?.ToString());
            }
        }
        catch (Exception e)
        {
            image.ItemsError = "could not read it all: " + e.Message;
        }
    }

    private static void ReadScenes(SaveImage image)
    {
        byte[] block = image.Block("StreamingManager");
        if (block == null)
        {
            return;
        }

        try
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(block), Encoding.UTF8);
            reader.ReadInt32(); // version
            int scenes = reader.ReadInt32();
            Dictionary<string, string> names = SceneNamesByKey();
            for (int i = 0; i < scenes; i++)
            {
                string key = reader.ReadString();
                int length = reader.ReadInt32();
                byte[] buffer = length > 0 ? reader.ReadBytes(length) : Array.Empty<byte>();
                image.Scenes[names.TryGetValue(key, out string name) ? name : key] = length == 0 ? "empty" : AreaState.HashOf(buffer);
            }
        }
        catch (Exception e)
        {
            image.Scenes["(error)"] = e.Message;
        }
    }

    private static void ReadInventories(SaveImage image)
    {
        byte[] block = image.Block("InventoryManager");
        if (block == null)
        {
            return;
        }

        try
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(block), Encoding.UTF8);
            reader.ReadInt32(); // version
            image.Currency = reader.ReadInt32();
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string key = reader.ReadString();
                List<ulong> ids = PlayerInventory.ReadInventory(reader);
                image.Inventories[key] = $"{ids.Count}:{Hash(Encoding.UTF8.GetBytes(string.Join(",", ids)))}";
            }
        }
        catch (Exception e)
        {
            image.Inventories["(error)"] = e.Message;
        }
    }

    /// <summary>Every item ID a record names: its own inventories and its home (placed items and stores).</summary>
    private static List<ulong> RecordItems(NetworkPlayerData data)
    {
        List<ulong> ids = new List<ulong>();
        if (data == null)
        {
            return ids; // BUG-97: a record this build cannot read
        }

        if (data.HasInventory)
        {
            ids.AddRange(data.Inventory.AllIds);
        }

        if (data.Home != null)
        {
            ids.AddRange(data.Home.AllItemIds);
        }

        return ids.Distinct().ToList();
    }

    private static object Describe(SaveImage image, int limit)
    {
        return new
        {
            save = image.Name,
            blocks = image.Blocks.Count,
            modBlock = image.ModVersion < 0 ? "none (a single-player save)" : $"version {image.ModVersion}, {image.Records.Count} record(s)",
            modError = image.ModError,
            hostHomeAccess = image.BaseAccess,
            mealHome = image.MealHome,
            records = image.Records.Select(p => new
            {
                userId = p.Key,
                unreadable = p.Value.data == null, // BUG-97
                name = p.Value.data?.PlayerName?.ToString(),
                hash = p.Value.hash,
                home = p.Value.data?.Home?.Summary,
                access = p.Value.data?.HomeAccess?.ToString(),
                itemsNamed = RecordItems(p.Value.data).Count,
                itemsMissing = RecordItems(p.Value.data).Count(id => !image.Items.ContainsKey(id)),
            }).ToList(),
            items = image.Items.Count,
            itemsError = image.ItemsError,
            scenes = image.Scenes.Count,
            currency = image.Currency,
            inventories = image.Inventories,
        };
    }

    private static string SaveCompare(string argsJson)
    {
        JObject args = Args(argsJson);
        int limit = (int)(Number(args, "limit") ?? 15);
        SaveImage a = ReadSaveImage(FindSave(Str(args, "a")));
        string bName = Str(args, "b");
        if (string.IsNullOrEmpty(bName))
        {
            return Json(Describe(a, limit));
        }

        SaveImage b = ReadSaveImage(FindSave(bName));

        // Every system block
        List<string> keys = a.Blocks.Select(x => x.key).Concat(b.Blocks.Select(x => x.key)).Distinct().ToList();
        List<object> blocks = new List<object>();
        List<string> different = new List<string>();
        foreach (string key in keys)
        {
            byte[] x = a.Block(key);
            byte[] y = b.Block(key);
            bool equal = x != null && y != null && x.Length == y.Length && x.SequenceEqual(y);
            if (!equal)
            {
                different.Add(key);
            }

            blocks.Add(new { key, a = x?.Length, b = y?.Length, equal });
        }

        // This mod's records
        List<object> records = new List<object>();
        foreach (string user in a.Records.Keys.Concat(b.Records.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            bool inA = a.Records.TryGetValue(user, out (string hash, NetworkPlayerData data) ra);
            bool inB = b.Records.TryGetValue(user, out (string hash, NetworkPlayerData data) rb);
            records.Add(new
            {
                userId = user,
                name = (rb.data ?? ra.data)?.PlayerName?.ToString(),
                equal = inA && inB && ra.hash == rb.hash,
                only = inA && inB ? null : inA ? "a" : "b",
                homeA = ra.data?.Home?.Summary,
                homeB = rb.data?.Home?.Summary,
                accessA = ra.data?.HomeAccess?.ToString(),
                accessB = rb.data?.HomeAccess?.ToString(),
                itemsMissingInA = inA ? RecordItems(ra.data).Count(id => !a.Items.ContainsKey(id)) : 0,
                itemsMissingInB = inB ? RecordItems(rb.data).Count(id => !b.Items.ContainsKey(id)) : 0,
            });
        }

        // The items
        List<ulong> onlyA = a.Items.Keys.Where(id => !b.Items.ContainsKey(id)).ToList();
        List<ulong> onlyB = b.Items.Keys.Where(id => !a.Items.ContainsKey(id)).ToList();
        int changedItems = a.Items.Count(p => b.Items.TryGetValue(p.Key, out (string hash, string type) other) && other.hash != p.Value.hash);
        object Ids(List<ulong> ids, SaveImage image) => new
        {
            count = ids.Count,
            byType = ids.GroupBy(id => image.Items[id].type ?? "?").OrderByDescending(g => g.Count()).Take(limit).ToDictionary(g => g.Key, g => g.Count()),
            ids = ids.Take(limit).ToList(),
        };

        // The areas
        List<string> scenesChanged = a.Scenes.Where(p => b.Scenes.TryGetValue(p.Key, out string h) && h != p.Value).Select(p => p.Key).ToList();

        return Json(new
        {
            a = a.Name,
            b = b.Name,
            identical = different.Count == 0,
            different,
            blocks,
            multiplayer = new
            {
                versionA = a.ModVersion,
                versionB = b.ModVersion,
                errorA = a.ModError,
                errorB = b.ModError,
                blockEqual = !different.Contains("NetworkPlayerSaveData"),
                hostHomeAccessA = a.BaseAccess,
                hostHomeAccessB = b.BaseAccess,
                mealHomeA = a.MealHome,
                mealHomeB = b.MealHome,
                records,
            },
            items = new
            {
                countA = a.Items.Count,
                countB = b.Items.Count,
                onlyInA = Ids(onlyA, a),
                onlyInB = Ids(onlyB, b),
                changed = changedItems,
                errorA = a.ItemsError,
                errorB = b.ItemsError,
            },
            scenes = new
            {
                changed = scenesChanged.Take(limit).ToList(),
                changedCount = scenesChanged.Count,
                onlyInA = a.Scenes.Keys.Where(k => !b.Scenes.ContainsKey(k)).Take(limit).ToList(),
                onlyInB = b.Scenes.Keys.Where(k => !a.Scenes.ContainsKey(k)).Take(limit).ToList(),
            },
            inventories = new
            {
                currencyA = a.Currency,
                currencyB = b.Currency,
                changed = a.Inventories.Keys.Concat(b.Inventories.Keys).Distinct()
                    .Where(k => !(a.Inventories.TryGetValue(k, out string x) && b.Inventories.TryGetValue(k, out string y) && x == y))
                    .ToDictionary(k => k, k => $"{(a.Inventories.TryGetValue(k, out string x) ? x : "-")} -> {(b.Inventories.TryGetValue(k, out string y) ? y : "-")}"),
            },
        });
    }
}
