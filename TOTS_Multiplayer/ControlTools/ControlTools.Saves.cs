using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Items;
using TotS.SaveGame;
using TotS.Streaming;
using UnityEngine;
using SaveGameManagerFile = TotS.SaveGame.SaveGameManager.SaveFileSystemWin32.SaveFileWin32;

namespace Multiplayer;

/// <summary>
/// Saving in a room (G-20, <see cref="HostSaves"/>): the status's <c>saves</c>; <c>multiplayer_test_save</c>, the game's own
/// <c>SaveGameManager.SaveGame</c> called directly; <c>multiplayer_save_contents</c>, what a save file on disk holds.
/// </summary>
internal static partial class ControlTools
{
    private static void RegisterSaves(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_save",
            "Test aid (G-20): calls the game's SaveGameManager.SaveGame directly, where the Lorebook's save, every autosave and /saves/save " +
            "end, without the menu's checks. On a client in a room it must be refused: answers whether a save started and the save folder's " +
            "files before and after. Anywhere else it writes a real save file (Continue then loads it), so it is refused unless allowHost.",
            (Func<string, string>)TestSave,
            "{\"type\": \"object\", \"properties\": {" +
            "\"type\": {\"type\": \"string\", \"enum\": [\"manual\", \"auto\"], \"description\": \"The save type (default manual).\"}, " +
            "\"allowHost\": {\"type\": \"boolean\", \"description\": \"Write a real save when this game is not a client in a room.\"}, " +
            "\"duringJoinSnapshot\": {\"type\": \"boolean\", \"description\": \"E-1.3, the host: ask for the save inside the next join snapshot, the moment its save operation holds the save manager (with allowHost). Answers at once; the status's saves.testInJoinSnapshot says what happened.\"}}}");

        Add(addTool, "save_contents",
            "What a save file on disk holds (G-20), read without loading it: the multiplayer block's player records (user ID, name, where " +
            "the hobbit stands, their own inventories and coins), the household inventories (item counts), and the areas' stored state " +
            "(a hash per streamed scene with a buffer, the same hash as multiplayer_status areas' copies). items: also where each of these " +
            "item IDs is (which inventory or record lists it, and whether the ItemManager block has it). Read only.",
            (Func<string, string>)SaveContents,
            "{\"type\": \"object\", \"properties\": {" +
            "\"save\": {\"type\": \"string\", \"description\": \"The save's name (its file name without .tots, as list_saves shows it); default: the save Continue would load.\"}, " +
            "\"area\": {\"type\": \"string\", \"description\": \"Only this area's hash (a scene name such as World_1_3, or part of one).\"}, " +
            "\"items\": {\"type\": \"array\", \"items\": {\"type\": \"number\"}, \"description\": \"Item IDs to look for.\"}}}",
            readOnly: true);

        Add(addTool, "test_save_tamper",
            "Test aid (BUG-97): writes a copy of a save file next to it (the name given in 'as') with this mod's players' block changed, the " +
            "original untouched. op 'version': the block's version set to 'version' (default one more than this build reads), as a newer " +
            "mod would write it. op 'damage': player record 'record' (1-based, default 2) made unreadable, its first 4 bytes after the user " +
            "ID set to 0xFF (a PlayerManager version of -1). Answers the copy's name; load it with save_load. Refused for a name in use.",
            (Func<string, string>)TestSaveTamper,
            "{\"type\": \"object\", \"properties\": {" +
            "\"save\": {\"type\": \"string\", \"description\": \"The save to copy (its file name without .tots); default: the save Continue would load.\"}, " +
            "\"as\": {\"type\": \"string\", \"description\": \"The copy's name (file name without .tots).\"}, " +
            "\"op\": {\"type\": \"string\", \"enum\": [\"version\", \"damage\"]}, " +
            "\"version\": {\"type\": \"number\"}, " +
            "\"record\": {\"type\": \"number\"}}, \"required\": [\"as\", \"op\"]}");

        RegisterSaveCompare(addTool); // 4.12
    }

    // ------------------------------------------------------------------ BUG-97's test aid: a copy of a save with the players' block changed

    private static string TestSaveTamper(string argsJson)
    {
        JObject args = Args(argsJson);
        SaveGameManagerFile file = FindSave(Str(args, "save"));
        string name = Str(args, "as");
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("'as' must be a file name (without .tots)");
        }

        string target = Path.Combine(Path.GetDirectoryName(file.m_FilePath), name.Trim() + ".tots");
        if (File.Exists(target))
        {
            throw new InvalidOperationException($"a save named '{name}' exists already");
        }

        string op = Str(args, "op");
        byte[] bytes = File.ReadAllBytes(file.m_FilePath);
        int position = (int)file.m_ReadPointer; // past the file's metadata
        using MemoryStream output = new MemoryStream();
        output.Write(bytes, 0, position);
        string changed = null;
        using (BinaryReader reader = new BinaryReader(new MemoryStream(bytes, position, bytes.Length - position), Encoding.UTF8))
        using (BinaryWriter writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
        {
            int count = reader.ReadInt32();
            writer.Write(count);
            for (int i = 0; i < count; i++)
            {
                string key = reader.ReadString();
                byte[] block = reader.ReadBytes(reader.ReadInt32());
                if (key == "NetworkPlayerSaveData" && block.Length >= 4)
                {
                    int version = BitConverter.ToInt32(block, 0);
                    if (op == "version")
                    {
                        int to = args["version"] != null ? args.Value<int>("version") : PlayerRecordsBlock.CurrentVersion + 1;
                        Buffer.BlockCopy(BitConverter.GetBytes(to), 0, block, 0, 4);
                        changed = $"the players' block's version {version} set to {to}";
                    }
                    else if (op == "damage")
                    {
                        int index = args["record"] != null ? args.Value<int>("record") : 2;
                        byte[] body = new byte[block.Length - 4];
                        Buffer.BlockCopy(block, 4, body, 0, body.Length);
                        PlayerRecordsBlock read = PlayerRecordsBlock.Read(body, version, null);
                        if (index < 1 || index > read.Records.Count)
                        {
                            throw new ArgumentException($"the block has {read.Records.Count} record(s); 'record' is 1-based");
                        }

                        PlayerRecordsBlock.Record record = read.Records[index - 1];
                        int at = 4 + record.Offset + PlayerRecordsBlock.UserIdLength(record.Bytes);
                        for (int b = 0; b < 4; b++)
                        {
                            block[at + b] = 0xFF;
                        }

                        changed = $"record {index} of {read.Records.Count} ('{record.UserID}', block version {version}) made unreadable at byte {at}";
                    }
                    else
                    {
                        throw new ArgumentException("op is 'version' or 'damage'");
                    }
                }

                writer.Write(key);
                writer.Write(block.Length);
                writer.Write(block);
            }

            byte[] rest = reader.ReadBytes(bytes.Length);
            writer.Write(rest);
        }

        if (changed == null)
        {
            throw new InvalidOperationException($"'{file.DisplayName}' has no players' block (a single-player save)");
        }

        File.WriteAllBytes(target, output.ToArray());
        File.SetLastWriteTime(target, File.GetLastWriteTime(file.m_FilePath).AddSeconds(-60)); // not the save Continue loads
        Debug.Log($"Control tool (BUG-97 test aid): wrote '{name}', a copy of '{file.DisplayName}' with {changed}");
        return Json(new { written = name, from = file.DisplayName, changed });
    }

    /// <summary>Saving in a room (G-20), for multiplayer_status.</summary>
    private static object SavesReport()
    {
        SaveGameManager manager = SaveGameManager.Instance;
        CollectReportView(HostSaves.LastCollect, out object lastCollect);
        return new
        {
            role = HostSaves.Role,
            canManualSave = manager != null && Singleton<GameStateManager>.TryGetInstance(out _) ? manager.CanManualSave() : (bool?)null,
            idle = manager != null ? manager.IsIdle : (bool?)null,
            // A client: saves refused (menu, autosaves, /saves/save, test_save) and the Lorebook's warning text
            refused = HostSaves.Refused,
            lastRefused = HostSaves.LastRefused,
            autosavesRefused = ClockService.AutosavesRefused,
            saveWarning = HostSaves.SaveWarningText,
            inventoryAsksAnswered = PlayerInventoryService.Local?.SaveCollectsAnswered,
            // The host: saves collected for and written, the last collection, items from other players' hands written into inventories
            collecting = HostSaves.Collecting,
            collected = HostSaves.SavesCollected,
            written = HostSaves.SavesWritten,
            lastSave = HostSaves.LastSave,
            // BUG-97: the players' block, or records in it, that this build could not read and keeps as they were read
            kept = NetworkPlayerSaveDataManager.Instance?.KeptReport(),
            hostingBlocked = NetworkPlayerSaveDataManager.HostingBlocked,
            // E-1.3's test aid: a save armed for the next join snapshot, and what it did
            testInJoinSnapshot = new { armed = HostSaves.TestSaveInJoinSnapshot?.ToString(), outcome = HostSaves.TestSaveInJoinSnapshotOutcome },
            // BUG-91: saves asked for while a join snapshot held the save manager, and how many of them were written after it
            heldForJoinSnapshot = HostSaves.SavesHeldForSnapshot,
            // BUG-95: a client's clean quits that sent the host their last changes first, and the last one
            cleanQuits = CleanLeave.Sent,
            lastCleanQuit = CleanLeave.Last,
            heldSavesWritten = HostSaves.HeldSavesWritten,
            lastCollect,
            handItemsWritten = HostSaves.HandItemsWritten,
            handItems = HostSaves.LastHandItems,
            log = HostSaves.Log.Reverse().Take(12).ToList(),
        };
    }

    private static void CollectReportView(HostSaves.CollectReport report, out object view)
    {
        view = report == null ? null : new
        {
            save = report.Request,
            seconds = Math.Round(report.Seconds, 2),
            timedOut = report.TimedOut,
            inventories = report.Inventories,
            noAnswer = report.NoAnswer,
            areas = report.Areas,
        };
    }

    private static string TestSave(string argsJson)
    {
        JObject args = Args(argsJson);
        SaveGameManager manager = SaveGameManager.Instance;
        if (manager == null || manager.FileSystem == null)
        {
            throw new InvalidOperationException("the game's save manager is not there");
        }

        if (!HostSaves.ClientInRoom && !Bool(args, "allowHost"))
        {
            throw new InvalidOperationException($"this game is {HostSaves.Role}, not a client in a room: a save here writes a real file (pass allowHost: true)");
        }

        if (Bool(args, "duringJoinSnapshot"))
        {
            // E-1.3: armed now, asked for by the next join snapshot inside its save operation
            HostSaves.TestSaveInJoinSnapshot = string.Equals(Str(args, "type"), "auto", StringComparison.OrdinalIgnoreCase)
                ? SaveGameManager.SaveType.Automatic
                : SaveGameManager.SaveType.Manual;
            return Json(new { armed = $"{HostSaves.TestSaveInJoinSnapshot} save, asked for inside the next join snapshot", role = HostSaves.Role });
        }

        if (!manager.IsIdle)
        {
            throw new InvalidOperationException("the save manager is busy");
        }

        string name = TotsSaveUtils.GetSaveName();
        if (string.IsNullOrEmpty(name))
        {
            throw new InvalidOperationException("the game has no save name now (no world?)");
        }

        SaveGameManager.SaveType type = string.Equals(Str(args, "type"), "auto", StringComparison.OrdinalIgnoreCase)
            ? SaveGameManager.SaveType.Automatic
            : SaveGameManager.SaveType.Manual;
        string folder = Path.Combine(Application.persistentDataPath, "Saves");
        string[] before = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.tots").Select(Path.GetFileNameWithoutExtension).ToArray() : Array.Empty<string>();
        int refusedBefore = HostSaves.Refused;
        SaveGameManager.ISaveFile file = manager.SaveGame(name, type);
        string[] after = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.tots").Select(Path.GetFileNameWithoutExtension).ToArray() : Array.Empty<string>();
        return Json(new
        {
            role = HostSaves.Role,
            asked = $"{type} save '{name}'",
            started = file != null,
            refused = HostSaves.Refused > refusedBefore,
            file = file?.DisplayName,
            managerIdle = manager.IsIdle,
            filesBefore = before.Length,
            filesNow = after.Length,
            newFiles = after.Except(before).ToList(),
            note = file != null ? "a save is being written; poll multiplayer_status saves or list_saves" : "no save started: nothing is written",
        });
    }

    // ------------------------------------------------------------------ a save file's contents

    private static string SaveContents(string argsJson)
    {
        JObject args = Args(argsJson);
        SaveGameManagerFile file = FindSave(Str(args, "save"));
        string areaFilter = Str(args, "area");
        HashSet<ulong> wanted = new HashSet<ulong>((args["items"] as JArray)?.Select(t => (ulong)t.Value<double>()) ?? Enumerable.Empty<ulong>());
        Dictionary<ulong, List<string>> where = wanted.ToDictionary(id => id, _ => new List<string>());

        // The players' records (this mod's block)
        List<object> players = new List<object>();
        string playersError = null;
        string hostHomeAccess = null;
        string mealHome = null;
        string mealInvites = null;
        int? blockVersion = null;
        string tailError = null;
        byte[] block = SaveFileReader.ReadSystemBlock(file, "NetworkPlayerSaveData");
        if (block == null)
        {
            playersError = "the save has no multiplayer block (a single-player save)";
        }
        else
        {
            try
            {
                int version = BitConverter.ToInt32(block, 0);
                blockVersion = version;
                byte[] body = new byte[block.Length - 4];
                Buffer.BlockCopy(block, 4, body, 0, body.Length);
                PlayerRecordsBlock read = PlayerRecordsBlock.Read(body, version, (reader, v) =>
                {
                    if (v >= 7 && reader.ReadBoolean())
                    {
                        hostHomeAccess = HomeAccess.Read(reader).ToString();
                    }

                    if (v >= 8 && reader.ReadBoolean())
                    {
                        // A-18e: the home the queued shared meal takes place in
                        string uuid = reader.ReadString();
                        string home = reader.ReadString();
                        mealHome = $"meal {uuid}: {(home.Length == 0 ? "the host's home" : home)}";
                    }

                    if (v >= 9 && reader.ReadBoolean())
                    {
                        // A-20: the players invited to the queued shared meal, with their answers
                        string uuid = reader.ReadString();
                        reader.ReadString(); // the planner's user ID
                        string planner = reader.ReadString();
                        int invited = reader.ReadInt32();
                        List<string> names = new List<string>();
                        for (int i = 0; i < invited; i++)
                        {
                            reader.ReadString();
                            string name = reader.ReadString();
                            names.Add($"{name} {MealInvites.Words((MealInvites.Reply)reader.ReadByte())}");
                        }

                        mealInvites = $"meal {uuid}, planned by {planner}: {string.Join(", ", names)}";
                    }
                });

                tailError = read.TailError;
                foreach (PlayerRecordsBlock.Record record in read.Records)
                {
                    NetworkPlayerData data = record.Data;
                    if (data == null)
                    {
                        // BUG-97: a record this build cannot read (version 10 on), kept as it was
                        players.Add(new { userId = record.UserID, unreadable = record.Error, bytes = record.Bytes.Length });
                        continue;
                    }

                    foreach (ulong id in data.Inventory.AllIds.Where(wanted.Contains))
                    {
                        where[id].Add($"{data.UserID}'s own inventories");
                    }

                    players.Add(new
                    {
                        userId = data.UserID,
                        local = NetworkPlayerSaveDataManager.IsLocalUser(data.UserID),
                        name = Safe(() => data.PlayerName?.ToString()),
                        position = data.PlayerData == null ? null : new { x = Math.Round(data.PlayerData.Position.x, 2), y = Math.Round(data.PlayerData.Position.y, 2), z = Math.Round(data.PlayerData.Position.z, 2) },
                        hasInventory = data.HasInventory,
                        inventory = data.HasInventory ? data.Inventory.ToString() : null,
                        // A-07: the player's own fishing "times not caught" counters (block version 3)
                        fishingCounters = data.HasFishing ? data.Fishing.ToString() : null,
                        // A-05: the player's own mail (block version 4); the host's own is the save's MailManager block
                        mail = data.HasMail ? data.Mail.Describe() : null,
                        // A-11: the player's own clubs, missions and tutorials (block version 5); the host's own are the save's blocks
                        progress = data.HasProgress ? data.Progress.Describe() : null,
                        // A-18b: the player's own home (block version 6); the host's own is the save's tiles, interior and stores
                        home = data.Home?.Summary,
                        // A-18d: who may change it (block version 7)
                        homeAccess = data.HomeAccess?.ToString(),
                    });
                }
            }
            catch (Exception e)
            {
                playersError = "could not read it all: " + e.Message;
            }
        }

        // The household inventories and coins (the game's InventoryManager block)
        object household = null;
        block = SaveFileReader.ReadSystemBlock(file, "InventoryManager");
        if (block != null)
        {
            try
            {
                using BinaryReader reader = new BinaryReader(new MemoryStream(block), Encoding.UTF8);
                reader.ReadInt32(); // version
                int currency = reader.ReadInt32();
                int count = reader.ReadInt32();
                Dictionary<string, int> inventories = new Dictionary<string, int>();
                for (int i = 0; i < count; i++)
                {
                    string key = reader.ReadString();
                    List<ulong> ids = PlayerInventory.ReadInventory(reader);
                    inventories[key] = ids.Count;
                    foreach (ulong id in ids.Where(wanted.Contains))
                    {
                        where[id].Add($"the {key} (InventoryManager)");
                    }
                }

                household = new { currency, inventories };
            }
            catch (Exception e)
            {
                household = "could not read it: " + e.Message;
            }
        }

        // The items' records
        block = SaveFileReader.ReadSystemBlock(file, "ItemManager");
        int itemRecords = -1;
        if (block != null)
        {
            try
            {
                using BinaryReader reader = new BinaryReader(new MemoryStream(block), Encoding.UTF8);
                reader.ReadInt32();
                itemRecords = reader.ReadInt32();
                for (int i = 0; i < itemRecords; i++)
                {
                    SerialisedID.Read(reader);
                    using (SizedStreamData.StartRead(reader))
                    {
                        ulong id = reader.ReadUInt64();
                        if (wanted.Contains(id))
                        {
                            where[id].Add("ItemManager");
                        }
                    }
                }
            }
            catch (Exception)
            {
                // the counts above are enough
            }
        }

        // The areas' stored state (StreamingManager block: [count][(key, length, buffer)...])
        Dictionary<string, object> areas = new Dictionary<string, object>();
        int scenes = 0;
        block = SaveFileReader.ReadSystemBlock(file, "StreamingManager");
        if (block != null)
        {
            try
            {
                using BinaryReader reader = new BinaryReader(new MemoryStream(block), Encoding.UTF8);
                reader.ReadInt32(); // version
                scenes = reader.ReadInt32();
                Dictionary<string, string> names = SceneNamesByKey();
                for (int i = 0; i < scenes; i++)
                {
                    string key = reader.ReadString();
                    int length = reader.ReadInt32();
                    byte[] buffer = length > 0 ? reader.ReadBytes(length) : Array.Empty<byte>();
                    string name = names.TryGetValue(key, out string n) ? n : key;
                    if (length == 0 || (areaFilter != null && name.IndexOf(areaFilter, StringComparison.OrdinalIgnoreCase) < 0))
                    {
                        continue;
                    }

                    areas[name] = new { hash = AreaState.HashOf(buffer), bytes = length };
                }
            }
            catch (Exception e)
            {
                areas["error"] = "could not read it all: " + e.Message;
            }
        }

        return Json(new
        {
            save = file.DisplayName,
            written = File.GetLastWriteTime(file.m_FilePath).ToString("yyyy-MM-dd HH:mm:ss"),
            blockVersion, // BUG-97: 10 has a length before each record
            players,
            playersError,
            tailError,
            hostHomeAccess,
            mealHome,
            mealInvites,
            household,
            itemRecords,
            scenes,
            areas,
            items = wanted.Count == 0 ? null : where.ToDictionary(p => p.Key.ToString(), p => p.Value),
        });
    }

    /// <summary>The streamed scenes' names by their key in the StreamingManager (empty without a world).</summary>
    private static Dictionary<string, string> SceneNamesByKey()
    {
        Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) && streaming?.m_Scenes != null)
        {
            foreach (KeyValuePair<string, StreamingScene> pair in streaming.m_Scenes)
            {
                names[pair.Key] = AreaClaimService.SceneName(pair.Value, pair.Key);
            }
        }

        return names;
    }
}
