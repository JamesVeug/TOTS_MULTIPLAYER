using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Cysharp.Threading.Tasks;
using ProtoBuf;
using RealtimeService;
using TotS;
using TotS.Decoration;
using TotS.Items;
using TotS.SaveGame;
using TotS.Streaming;
using TotS.Styling;
using UnityEngine;
using DateTimeManager = TotS.DateTime.DateTimeManager;
using GameInventoryManager = TotS.Inventory.InventoryManager;
using SaveFile = TotS.SaveGame.SaveGameManager.SaveFileSystemWin32.SaveFileWin32;

namespace Multiplayer;

/// <summary>
/// Bring my home from a save (A-18f; the user's decision 1, 2026-11-27; <c>docs/systems/22-homes.md</c>, section 10): a
/// player with no home takes the homestead of one of their own saves into the host's world. The save is read from disk
/// without loading it (<see cref="SaveFileReader"/>): the homestead tiles' buffers (every placed item and plant whose stack
/// stands inside the homestead, as <c>StreamingScene.Write</c> lays them out), the interiors' buffers, the Storage, Pantry and
/// ChickenTrough, the universal styles, and each of those items' records from the save's <c>ItemManager</c> block. Every item
/// is made anew with an ID in this game's range (the save's IDs are another world's); the only reference between items in
/// their records, a plant's bed, is written with the new ID, and the beds' and plants' days are moved to this world's date so
/// they grow on as they were. An item in a room or a part of the garden this world has not unlocked goes into the home's
/// Storage (a plant there is left behind). The result is a <see cref="HomeRecord"/> whose items are placed with no object, as
/// a new home's (<see cref="NewHome"/>), given to the host the same way (<see cref="HomeHandler"/> op Made).
/// </summary>
internal static class BroughtHome
{
    private static bool s_Busy;

    public static int Brought { get; private set; }
    public static string Last { get; private set; } = "";

    /// <summary>One save the player may bring a home from: the game's Load Game list on this disk, newest first.</summary>
    public sealed class SaveChoice
    {
        public string Name;
        public string Label;
        public DateTime Written;
    }

    public static List<SaveChoice> Saves()
    {
        List<SaveChoice> saves = new List<SaveChoice>();
        SaveGameManager manager = SaveGameManager.Instance;
        if (manager?.FileSystem == null)
        {
            return saves;
        }

        foreach (SaveGameManager.ISaveFile file in manager.FileSystem.GetFiles())
        {
            if (!(file is SaveFile))
            {
                continue;
            }

            string hobbit = null;
            try
            {
                hobbit = file.PlayerName != null ? PlayerLook.DisplayName(file.PlayerName, sanitise: false) : null;
            }
            catch (Exception)
            {
                // a save with no readable name: its file name is enough
            }

            // The game keeps the time a save was written in UTC
            DateTime written = file.TimeStamp.Kind == DateTimeKind.Local ? file.TimeStamp : DateTime.SpecifyKind(file.TimeStamp, DateTimeKind.Utc).ToLocalTime();
            saves.Add(new SaveChoice
            {
                Name = file.DisplayName,
                Written = written,
                Label = (string.IsNullOrWhiteSpace(hobbit) ? file.DisplayName : $"{hobbit.Trim()}, {written:d MMM HH:mm}") +
                        (file.SaveType == SaveGameManager.SaveType.Automatic ? " (autosave)" : ""),
            });
        }

        return saves.OrderByDescending(s => s.Written).ToList();
    }

    /// <summary>The host or offline (a test aid): a player record brings the home of a save on this disk, kept in their record.</summary>
    public static object BringFor(string owner, string saveName)
    {
        if (WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost)
        {
            throw new InvalidOperationException("A client brings its own home only (BringOwn)");
        }

        NetworkPlayerData record = HomeLayer.RecordOf(owner) ?? throw new ArgumentException($"No player record '{owner}' in this world");
        if (record.Home != null)
        {
            throw new InvalidOperationException("That player has a home already (one home per player)");
        }

        float start = Time.realtimeSinceStartup;
        List<string> log = new List<string>();
        HomeRecord home = Build(saveName, log);
        record.Home = home;
        HomeRules.NoteHomeMade(record.UserID);
        HomeAccess.ForNewHome(record); // A-18d: the host's default
        return Done(owner, saveName, home, log, start);
    }

    /// <summary>A client at the letterbox: brings its player's home from one of its saves, gives it to the host, keeps a copy here.</summary>
    public static async UniTask<object> BringOwn(string saveName)
    {
        string local = NetworkPlayerSaveDataManager.LocalUserID;
        if (!WorldActionService.InSharedWorld || WorldActionService.LocalIsHost || local == null)
        {
            throw new InvalidOperationException("Only a player who joined a host's world brings a home of their own (the host's home is the game's own)");
        }

        if (HomeRules.HasHome(local))
        {
            throw new InvalidOperationException("You have a home already (one home per player)");
        }

        float start = Time.realtimeSinceStartup;
        List<string> log = new List<string>();
        HomeRecord home = Build(saveName, log);
        HomeCopy made = new HomeCopy { Owner = local, Home = home };
        made.AddRecords();
        try
        {
            await HomeHandler.SendNewHome(made);
        }
        catch (Exception)
        {
            // The host did not keep it: its items go
            Discard(home);
            throw;
        }

        HomeLayer.KeepCopy(local, home);
        HomeRules.NoteHomeMade(local);
        return Done("this player", saveName, home, log, start);
    }

    private static object Done(string who, string saveName, HomeRecord home, List<string> log, float start)
    {
        float seconds = Time.realtimeSinceStartup - start;
        Brought++;
        Last = $"{who} from '{saveName}': {home.Summary} ({seconds:0.00} s)";
        Debug.Log($"[Homes] Brought a home for {who} from the save '{saveName}' ({seconds:0.00} s): {home.Summary}; {string.Join("; ", log)}");
        return new { brought = true, save = saveName, seconds = Math.Round(seconds, 2), home = home.Summary, log };
    }

    private static void Discard(HomeRecord home)
    {
        foreach (ulong id in home.AllItemIds.ToList())
        {
            Item item = DecorSync.FindItem(id);
            if (item != null)
            {
                Singleton<ItemManager>.Instance.DestroyItem(item);
            }
        }
    }

    // ------------------------------------------------------------------ the save's homestead

    /// <summary>One dynamic item of a scene's buffer, as <c>StreamingScene.Write</c> lays it out.</summary>
    private sealed class Placed
    {
        public string Tile;
        public int SaveId;
        public ulong ItemId;
        public string Context;
        public Vector3 Position;
        public Quaternion Rotation;
        public int ParentSaveId;
        public int Display = -1;
        public string Room;
        public Placed Parent;

        /// <summary>The bottom of its stack (what decides the homestead).</summary>
        public Placed Root
        {
            get
            {
                Placed root = this;
                for (int depth = 0; root.Parent != null && depth < 16; depth++)
                {
                    root = root.Parent;
                }

                return root;
            }
        }
    }

    private static HomeRecord Build(string saveName, List<string> log)
    {
        if (s_Busy)
        {
            throw new InvalidOperationException("A home is being brought");
        }

        if (!HomeLayer.NoteShape() || !Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) || streaming == null)
        {
            throw new InvalidOperationException("The homestead is not loaded here: stand at the home");
        }

        SaveFile file = SaveFileReader.Find(saveName, out string error) ?? throw new ArgumentException(error);
        s_Busy = true;
        try
        {
            Dictionary<string, byte[]> blocks = SaveFileReader.ReadSystemBlocks(file, "StreamingManager", "ItemManager", "InventoryManager", "StylingManager", "UnlockManager");
            if (!blocks.TryGetValue("StreamingManager", out byte[] scenesBlock) || !blocks.TryGetValue("ItemManager", out byte[] itemsBlock))
            {
                throw new InvalidOperationException($"The save '{file.DisplayName}' has no world to take a home from");
            }

            Dictionary<string, byte[]> buffers = ReadSceneBuffers(scenesBlock);

            // The save's own homestead: the game's outline for the garden parts that save has unlocked (it may have more of the
            // garden than this world, or less); without it, this world's
            Vector2[] saveOutline = SaveOutline(blocks.TryGetValue("UnlockManager", out byte[] unlocks) ? unlocks : null, log);
            bool InSave(Vector3 point) => saveOutline != null ? Inside(saveOutline, point) : HomeLayer.InShape(point);
            HashSet<string> tiles = new HashSet<string>(HomeLayer.HomesteadTiles(streaming).Select(t => t.m_Key));
            if (saveOutline != null)
            {
                foreach (string key in TilesUnder(streaming, saveOutline))
                {
                    tiles.Add(key);
                }
            }

            HomeRecord home = new HomeRecord();
            List<Placed> candidates = new List<Placed>();
            foreach (KeyValuePair<string, byte[]> scene in buffers)
            {
                bool interior = scene.Key.StartsWith(HomeLayer.InteriorPrefix, StringComparison.OrdinalIgnoreCase);
                if (!interior && !tiles.Contains(scene.Key))
                {
                    continue;
                }

                List<Placed> items = ReadDynamicItems(scene.Key, scene.Value, out int dynamicEnd);
                candidates.AddRange(items.Where(i => IsHomeContext(i.Context) && InSave(i.Root.Position)));
                if (interior)
                {
                    // Its styling as the save had it; its own dynamic items (none in the game's saves) left out, as their IDs are the save's
                    home.Interiors[scene.Key] = scene.Value == null ? null : items.Count == 0 ? scene.Value : StripDynamicItems(scene.Value, dynamicEnd);
                }
                else if (scene.Value == null)
                {
                    log.Add($"{Path.GetFileNameWithoutExtension(scene.Key)}: never loaded in that save, nothing taken");
                }
            }

            if (home.Interiors.Count == 0)
            {
                log.Add("no interior in that save: the new-game styling");
            }

            // Where each placed item goes: in place, or the Storage (a room or garden part this world has not unlocked)
            HashSet<ulong> toStorage = new HashSet<ulong>();
            int lockedRooms = 0, lockedGarden = 0;
            foreach (Placed placed in candidates)
            {
                bool outside = !HomeLayer.InShape(placed.Root.Position);
                bool locked = RoomLocked(placed) || RoomLocked(placed.Root);
                if (outside || locked)
                {
                    toStorage.Add(placed.ItemId);
                    if (outside)
                    {
                        lockedGarden++;
                    }
                    else
                    {
                        lockedRooms++;
                    }
                }
            }

            List<string> rooms = candidates.Where(c => !string.IsNullOrEmpty(c.Room)).GroupBy(c => c.Room)
                .Select(g => $"{g.Key} {g.Count()}{(RoomLocked(g.First()) ? " (locked here)" : "")}").ToList();
            if (rooms.Count > 0)
            {
                log.Add("rooms: " + string.Join(", ", rooms));
            }

            // A child of an item going to the Storage goes with it
            foreach (Placed placed in candidates)
            {
                for (Placed up = placed.Parent; up != null; up = up.Parent)
                {
                    if (toStorage.Contains(up.ItemId))
                    {
                        toStorage.Add(placed.ItemId);
                        break;
                    }
                }
            }

            // The stores
            Dictionary<string, List<ulong>> stores = ReadStores(blocks.TryGetValue("InventoryManager", out byte[] inventories) ? inventories : null, log);

            // The items' records, then each made anew in this game's range
            HashSet<ulong> wanted = new HashSet<ulong>(candidates.Select(c => c.ItemId).Concat(stores.Values.SelectMany(s => s)));
            Dictionary<ulong, (SerialisedID type, byte[] data)> records = ReadItemRecords(itemsBlock, wanted);
            Dictionary<ulong, Item> made = MakeItems(records, candidates.Where(c => !toStorage.Contains(c.ItemId)).Select(c => c.ItemId), log);
            int missing = wanted.Count(id => !records.ContainsKey(id));
            if (missing > 0)
            {
                log.Add($"{missing} item(s) with no record in that save, left out");
            }

            foreach (string id in HomeLayer.StoreIds)
            {
                home.Stores[id] = new List<ulong>();
            }

            foreach (KeyValuePair<string, List<ulong>> store in stores)
            {
                home.Stores[store.Key].AddRange(store.Value.Where(made.ContainsKey).Select(id => (ulong)made[id].ID));
            }

            int stored = 0, plantsLeft = 0;
            foreach (Placed placed in candidates)
            {
                if (!made.TryGetValue(placed.ItemId, out Item item))
                {
                    continue;
                }

                if (toStorage.Contains(placed.ItemId))
                {
                    if (placed.Context == GardenableAspect.ContextId.ToString())
                    {
                        plantsLeft++;
                        Singleton<ItemManager>.Instance.DestroyItem(item);
                        continue;
                    }

                    home.Stores[GameInventoryManager.kStorageInventoryID].Add((ulong)item.ID);
                    stored++;
                    continue;
                }

                HomeItem entry = new HomeItem
                {
                    Id = (ulong)item.ID,
                    Context = placed.Context,
                    Position = placed.Position,
                    Rotation = placed.Rotation,
                    ParentId = placed.Parent != null && made.TryGetValue(placed.Parent.ItemId, out Item parent) ? (ulong)parent.ID : 0UL,
                    Display = placed.Display,
                };

                if (!HomeLayer.RestoreContext(item, entry))
                {
                    log.Add($"{DecorSync.NameOf(item)}: could not be placed, into the Storage");
                    home.Stores[GameInventoryManager.kStorageInventoryID].Add((ulong)item.ID);
                    stored++;
                    continue;
                }

                home.Items.Add(entry);
            }

            if (stored > 0 || plantsLeft > 0)
            {
                log.Add($"{stored} item(s) into the Storage ({lockedRooms} in a room this world has not unlocked, {lockedGarden} in a part of the garden it has not)" +
                        (plantsLeft > 0 ? $", {plantsLeft} plant(s) left behind" : ""));
            }

            home.Styles = StylesFrom(blocks.TryGetValue("StylingManager", out byte[] styles) ? styles : null, log);
            log.Add($"from '{file.DisplayName}': {home.Items.Count} placed, stores {string.Join(", ", home.Stores.Select(s => $"{s.Key} {s.Value.Count}"))}");
            return home;
        }
        finally
        {
            s_Busy = false;
        }
    }

    private static bool IsHomeContext(string context) =>
        context == PlaceableAspect.ContextId.ToString() || context == GardenableAspect.ContextId.ToString();

    /// <summary>A placed item's room, by the name its <c>Placeable</c> saved, is one this world has not unlocked.</summary>
    private static bool RoomLocked(Placed placed)
    {
        if (string.IsNullOrEmpty(placed?.Room) || !Singleton<DecorationAreaManager>.TryGetInstance(out DecorationAreaManager rooms) || rooms?.AreaProgressionData == null)
        {
            return false;
        }

        DecorationAreaProgressionData room = rooms.AreaProgressionData.FirstOrDefault(r => r?.AreaAttributes != null && r.AreaAttributes.name == placed.Room);
        return room != null && !room.Unlocked;
    }

    // ------------------------------------------------------------------ outlines and tiles

    /// <summary>
    /// The save's homestead outline, chosen as the game's <c>HomeDecorationHomesteadBoundaryController</c> chooses one (the last
    /// boundary whose garden part is unlocked, else the first) from the save's unlocks (the <c>UnlockManager</c> block: a garden
    /// part is unlocked by "GARDEN_AREA_" and its unlock ID). Null when the boundaries or the save's unlocks cannot be read.
    /// </summary>
    private static Vector2[] SaveOutline(byte[] block, List<string> log)
    {
        HomeDecorationHomesteadBoundaryController controller = UnityEngine.Object.FindObjectsOfType<HomeDecorationHomesteadBoundaryController>(true).FirstOrDefault();
        HomeDecorationHomesteadBoundary[] boundaries = controller != null ? controller.m_Boundaries : null;
        if (boundaries == null || boundaries.Length == 0 || block == null || block.Length <= 4 ||
            !Singleton<TotS.Garden.GardenManager>.TryGetInstance(out TotS.Garden.GardenManager garden) || garden?.GardenAreaUnlockController?.AreaData == null)
        {
            log.Add("the save's garden parts could not be read: this world's homestead taken");
            return null;
        }

        HashSet<string> unlocked;
        try
        {
            using MemoryStream stream = new MemoryStream(block, 4, block.Length - 4);
            unlocked = new HashSet<string>(Serializer.DeserializeWithLengthPrefix<TotS.Unlock.UnlockManager.PersistentDataUnprocesed>(stream, PrefixStyle.Fixed32)?.UnlockedStrings
                                           ?? new List<string>());
        }
        catch (Exception e)
        {
            log.Add($"the save's unlocks could not be read ({e.Message}): this world's homestead taken");
            return null;
        }

        for (int i = boundaries.Length - 1; i >= 0; i--)
        {
            HomeDecorationHomesteadBoundary boundary = boundaries[i];
            bool open = i == 0 || garden.GardenAreaUnlockController.AreaData.Any(a => a.AreaID == boundary.AreaID && unlocked.Contains("GARDEN_AREA_" + a.UnlockID));
            if (open && boundary != null && boundary.Points != null && boundary.Points.Count > 2)
            {
                Transform transform = boundary.Transform != null ? boundary.Transform : boundary.transform;
                log.Add($"the save's homestead: up to garden part {boundary.AreaID} (this world's: {CurrentPart(controller)})");
                return boundary.Points.Select(p => transform.TransformPoint(new Vector3(p.x, 0f, p.y))).Select(w => new Vector2(w.x, w.z)).ToArray();
            }
        }

        return null;
    }

    private static string CurrentPart(HomeDecorationHomesteadBoundaryController controller) =>
        controller.m_Boundaries.LastOrDefault(b => b != null && b.gameObject.activeSelf)?.AreaID.ToString() ?? "?";

    private static bool Inside(Vector2[] outline, Vector3 point)
    {
        bool inside = false;
        for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
        {
            Vector2 a = outline[i];
            Vector2 b = outline[j];
            if ((a.y > point.z) != (b.y > point.z) && point.x < (b.x - a.x) * (point.z - a.y) / (b.y - a.y) + a.x)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static IEnumerable<string> TilesUnder(StreamingManager streaming, Vector2[] outline)
    {
        HashSet<string> keys = new HashSet<string>();
        void Add(float x, float z)
        {
            StreamingScene scene = streaming.GetStreamingScene(new Vector3(x, 0f, z));
            if (scene?.m_Key != null)
            {
                keys.Add(scene.m_Key);
            }
        }

        foreach (Vector2 corner in outline)
        {
            Add(corner.x, corner.y);
        }

        float minX = outline.Min(p => p.x), maxX = outline.Max(p => p.x), minZ = outline.Min(p => p.y), maxZ = outline.Max(p => p.y);
        for (float x = minX; x <= maxX; x += 8f)
        {
            for (float z = minZ; z <= maxZ; z += 8f)
            {
                if (Inside(outline, new Vector3(x, 0f, z)))
                {
                    Add(x, z);
                }
            }
        }

        return keys;
    }

    // ------------------------------------------------------------------ the save's blocks

    /// <summary>The <c>StreamingManager</c> block: every scene's buffer by key (null for one never loaded).</summary>
    private static Dictionary<string, byte[]> ReadSceneBuffers(byte[] block)
    {
        Dictionary<string, byte[]> buffers = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using BinaryReader reader = new BinaryReader(new MemoryStream(block), Encoding.UTF8);
        reader.ReadInt32(); // the system's version
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            string key = reader.ReadString();
            int length = reader.ReadInt32();
            buffers[key] = length > 0 ? Trim(reader.ReadBytes(length)) : null;
        }

        return buffers;
    }

    /// <summary>A buffer written at an unload is the writer's whole array, padded with zeros; a buffer ends with a non-zero sentinel.</summary>
    private static byte[] Trim(byte[] buffer)
    {
        int length = buffer.Length;
        while (length > 0 && buffer[length - 1] == 0)
        {
            length--;
        }

        if (length == buffer.Length)
        {
            return buffer;
        }

        byte[] trimmed = new byte[length];
        Array.Copy(buffer, trimmed, length);
        return trimmed;
    }

    private static Dictionary<int, Type> s_Behaviours;

    /// <summary>The game's streamed behaviours by the ID a buffer names them with (<c>StreamedBehaviour.GetID</c>: its type's full name's hash).</summary>
    private static Dictionary<int, Type> Behaviours()
    {
        if (s_Behaviours != null)
        {
            return s_Behaviours;
        }

        s_Behaviours = new Dictionary<int, Type>();
        foreach (Type type in typeof(Kinetic).Assembly.GetTypes())
        {
            if (!type.IsAbstract && typeof(StreamedBehaviour).IsAssignableFrom(type))
            {
                s_Behaviours[type.FullName.GetHashCode()] = type;
            }
        }

        return s_Behaviours;
    }

    private const uint DynamicStartSentinel = 1146703483u;
    private const uint ItemStartSentinel = 1230261627u;
    private const uint BehaviourStartSentinel = 1112036987u;

    /// <summary>
    /// A buffer's dynamic items (<c>StreamingScene.Write</c>): their item, context, place, and from their behaviours what they
    /// stand on (<c>Kinetic</c>), their display state (<c>PlaceableDisplayState</c>) and room (<c>Placeable</c>).
    /// <paramref name="dynamicEnd"/>: where the dynamic items end (their end sentinel), or 0 for a buffer this cannot read.
    /// </summary>
    private static List<Placed> ReadDynamicItems(string tile, byte[] buffer, out int dynamicEnd)
    {
        dynamicEnd = 0;
        List<Placed> items = new List<Placed>();
        if (buffer == null || buffer.Length < 12)
        {
            return items;
        }

        using BinaryReader reader = new BinaryReader(new MemoryStream(buffer), Encoding.UTF8);
        if (reader.ReadInt32() != 1 || reader.ReadUInt32() != DynamicStartSentinel)
        {
            return items;
        }

        Stream stream = reader.BaseStream;
        int count = reader.ReadInt32();
        Dictionary<int, Placed> bySaveId = new Dictionary<int, Placed>();
        for (int i = 0; i < count; i++)
        {
            long start = stream.Position;
            int size = reader.ReadInt32();
            long next = start + size + 4;
            try
            {
                int saveId = reader.ReadInt32();
                ulong itemId = reader.ReadUInt64();
                if (itemId == ulong.MaxValue)
                {
                    continue;
                }

                reader.ReadInt32(); // the item's sized data
                Placed placed = new Placed
                {
                    Tile = tile,
                    SaveId = saveId,
                    ItemId = itemId,
                    Context = reader.ReadString(),
                    Position = reader.ReadVector3(),
                    Rotation = reader.ReadQuaternion(),
                };

                if (reader.ReadUInt32() == ItemStartSentinel)
                {
                    ReadBehaviours(reader, placed);
                }

                items.Add(placed);
                bySaveId[saveId] = placed;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homes] A save's {Path.GetFileNameWithoutExtension(tile)}: dynamic item {i} could not be read ({e.Message})");
            }
            finally
            {
                stream.Seek(next, SeekOrigin.Begin);
            }
        }

        dynamicEnd = (int)stream.Position;
        foreach (Placed placed in items)
        {
            if (placed.ParentSaveId != 0 && bySaveId.TryGetValue(placed.ParentSaveId, out Placed parent) && parent != placed)
            {
                placed.Parent = parent;
            }
        }

        return items;
    }

    /// <summary>A dynamic item's behaviours (<c>StreamedItem.Write</c>): [version 1][count]([ID][size][sentinel][data][sentinel])...</summary>
    private static void ReadBehaviours(BinaryReader reader, Placed placed)
    {
        if (reader.ReadInt32() != 1)
        {
            return;
        }

        Stream stream = reader.BaseStream;
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            int id = reader.ReadInt32();
            int size = reader.ReadInt32();
            long next = stream.Position + size;
            try
            {
                if (!Behaviours().TryGetValue(id, out Type type) || reader.ReadUInt32() != BehaviourStartSentinel)
                {
                    continue;
                }

                if (type == typeof(Kinetic))
                {
                    Kinetic.PersistentData data = Serializer.DeserializeWithLengthPrefix<Kinetic.PersistentData>(stream, PrefixStyle.Fixed32);
                    placed.ParentSaveId = data?.Parent.ItemSaveID ?? 0;
                }
                else if (typeof(PlaceableDisplayState).IsAssignableFrom(type))
                {
                    PlaceableDisplayState.PersistentData data = Serializer.DeserializeWithLengthPrefix<PlaceableDisplayState.PersistentData>(stream, PrefixStyle.Fixed32);
                    placed.Display = data?.stateIndex ?? -1;
                }
                else if (type == typeof(Placeable))
                {
                    Placeable.PersistentData data = Serializer.DeserializeWithLengthPrefix<Placeable.PersistentData>(stream, PrefixStyle.Fixed32);
                    placed.Room = data?.homeDecorAreaAttributes;
                }
            }
            finally
            {
                stream.Seek(next, SeekOrigin.Begin);
            }
        }
    }

    /// <summary>An interior's buffer with no dynamic items (the save's would name its own IDs): its header, a count of 0, the rest as it was.</summary>
    private static byte[] StripDynamicItems(byte[] buffer, int dynamicEnd)
    {
        if (dynamicEnd <= 12 || dynamicEnd > buffer.Length)
        {
            return buffer;
        }

        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(buffer, 0, 8); // the version and the dynamic items' start sentinel
            writer.Write(0);
            writer.Write(buffer, dynamicEnd, buffer.Length - dynamicEnd);
        }

        return stream.ToArray();
    }

    /// <summary>The save's Storage, Pantry and ChickenTrough (the <c>InventoryManager</c> block).</summary>
    private static Dictionary<string, List<ulong>> ReadStores(byte[] block, List<string> log)
    {
        Dictionary<string, List<ulong>> stores = new Dictionary<string, List<ulong>>();
        if (block == null)
        {
            log.Add("no inventories in that save: the stores start empty");
            return stores;
        }

        using BinaryReader reader = new BinaryReader(new MemoryStream(block), Encoding.UTF8);
        reader.ReadInt32(); // the system's version
        reader.ReadInt32(); // the coins
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            string key = reader.ReadString();
            List<ulong> ids = PlayerInventory.ReadInventory(reader);
            if (HomeLayer.IsHomeStore(key))
            {
                stores[key] = ids;
            }
        }

        return stores;
    }

    /// <summary>The records of the wanted items in the save's <c>ItemManager</c> block: [version][count]([type][sized: Item.WriteSaveGame])...</summary>
    private static Dictionary<ulong, (SerialisedID, byte[])> ReadItemRecords(byte[] block, HashSet<ulong> wanted)
    {
        Dictionary<ulong, (SerialisedID, byte[])> records = new Dictionary<ulong, (SerialisedID, byte[])>();
        using BinaryReader reader = new BinaryReader(new MemoryStream(block), Encoding.UTF8);
        reader.ReadInt32(); // the system's version
        int count = reader.ReadInt32();
        for (int i = 0; i < count && records.Count < wanted.Count; i++)
        {
            SerialisedID type = SerialisedID.Read(reader);
            int size = reader.ReadInt32();
            long start = reader.BaseStream.Position;
            ulong id = reader.ReadUInt64();
            if (wanted.Contains(id))
            {
                reader.BaseStream.Seek(start, SeekOrigin.Begin);
                records[id] = (type, reader.ReadBytes(size));
            }

            reader.BaseStream.Seek(start + size, SeekOrigin.Begin);
        }

        return records;
    }

    /// <summary>
    /// Makes every recorded item anew in this game's range: its record read as the game's <c>ItemManager</c> reads one, with the
    /// new ID. A plant's bed is the new one (a plant whose bed is not placed here is not made); the beds' and plants' days are
    /// moved by the days between the save's date and this world's. Returns the new items by the save's IDs.
    /// </summary>
    private static Dictionary<ulong, Item> MakeItems(Dictionary<ulong, (SerialisedID type, byte[] data)> records, IEnumerable<ulong> placedIds, List<string> log)
    {
        ItemManager manager = Singleton<ItemManager>.Instance;
        HashSet<ulong> placed = new HashSet<ulong>(placedIds);
        Dictionary<ulong, ItemManager.ManagerOwnedItem> read = new Dictionary<ulong, ItemManager.ManagerOwnedItem>();
        int unknown = 0, failed = 0;
        foreach (KeyValuePair<ulong, (SerialisedID type, byte[] data)> record in records)
        {
            if (!manager.TryGetItemType(record.Value.type, out ItemType type) || type == null)
            {
                unknown++;
                continue;
            }

            try
            {
                byte[] data = (byte[])record.Value.data.Clone();
                BitConverter.GetBytes((ulong)manager.NextItemId()).CopyTo(data, 0);
                using BinaryReader reader = new BinaryReader(new MemoryStream(data));
                read[record.Key] = ItemManager.ManagerOwnedItem.Read(reader, type);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogWarning($"[Homes] A save's item {record.Key} could not be read: {e.Message}");
            }
        }

        // A plant's bed, by its new ID; a plant with no bed placed here is not made
        int plantsLeft = 0;
        foreach (ulong id in read.Keys.ToList())
        {
            if (read[id].TryGetAspect(out GardenableAspect.Instance plant) && plant.m_WasPlanted)
            {
                ulong bed = (ulong)plant.m_GrowthMediumItemID;
                if (placed.Contains(id) && placed.Contains(bed) && read.TryGetValue(bed, out ItemManager.ManagerOwnedItem newBed))
                {
                    plant.m_GrowthMediumItemID = newBed.ID;
                }
                else
                {
                    read.Remove(id);
                    plantsLeft++;
                }
            }
        }

        // The garden's days: the save's date (its latest day a bed or plant was grown) is this world's today
        long today = Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager clock) && clock != null ? clock.CurrentDateTime.Date.GetTotalDays() : 0L;
        long saved = 0L;
        foreach (ItemManager.ManagerOwnedItem item in read.Values)
        {
            if (item.TryGetAspect(out GardenableAspect.Instance plant))
            {
                saved = Math.Max(saved, plant.m_DayLastUpdated);
            }

            if (item.TryGetAspect(out GrowthMediumAspect.Instance bed))
            {
                saved = Math.Max(saved, bed.m_DayLastUpdated);
            }
        }

        long shift = saved > 0 && today > 0 ? today - saved : 0L;
        if (shift != 0)
        {
            foreach (ItemManager.ManagerOwnedItem item in read.Values)
            {
                if (item.TryGetAspect(out GardenableAspect.Instance plant))
                {
                    plant.m_DayPlanted += shift;
                    if (plant.m_DayLastUpdated != 0)
                    {
                        plant.m_DayLastUpdated += shift;
                    }
                }

                if (item.TryGetAspect(out GrowthMediumAspect.Instance bed) && bed.m_DayLastUpdated != 0)
                {
                    bed.m_DayLastUpdated += shift;
                }
            }

            log.Add($"the garden's days moved by {shift} (the save's day {saved}, this world's {today})");
        }

        Dictionary<ulong, Item> made = new Dictionary<ulong, Item>();
        foreach (KeyValuePair<ulong, ItemManager.ManagerOwnedItem> item in read)
        {
            manager.m_ItemInstances.Add(item.Value.ID, item.Value);
            made[item.Key] = item.Value;
        }

        // As the game's read ends: a plant goes back into its bed
        foreach (ItemManager.ManagerOwnedItem item in read.Values)
        {
            item.PostReadSaveGame();
        }

        log.Add($"{made.Count} item(s) made in this game's range" +
                (unknown > 0 ? $", {unknown} of a type this game does not have" : "") +
                (failed > 0 ? $", {failed} unreadable" : "") +
                (plantsLeft > 0 ? $", {plantsLeft} plant(s) whose bed stays behind" : ""));
        return made;
    }

    /// <summary>The save's universal styles (the <c>StylingManager</c> block without its version), if this game reads that version.</summary>
    private static byte[] StylesFrom(byte[] block, List<string> log)
    {
        if (block == null || block.Length <= 4)
        {
            return null;
        }

        int version = BitConverter.ToInt32(block, 0);
        if (Singleton<StylingManager>.TryGetInstance(out StylingManager styling) && styling != null && version != ((ISaveGameSystem)styling).GetSystemVersion)
        {
            log.Add($"the save's universal styles are of version {version}, not read");
            return null;
        }

        byte[] styles = new byte[block.Length - 4];
        Array.Copy(block, 4, styles, 0, styles.Length);
        return styles;
    }

    public static object Report() => new { brought = Brought, last = Last, busy = s_Busy };
}
