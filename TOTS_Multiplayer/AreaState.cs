using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using TotS;
using TotS.Items;
using TotS.Streaming;

namespace Multiplayer;

/// <summary>
/// One copy of one area's state (backlog G-12, <see cref="RealtimeService.AreaStateService"/>): the scene's buffer, as
/// <c>StreamingScene.Write</c> makes it (what <c>StreamingScene.LoadEnd</c> reads), and the <c>ItemManager</c> records of
/// the items it refers to. A buffer names its items by ID only; a game that lacks an item's record drops the item when
/// it reads the buffer, so the records travel with it.
/// <code>
/// [format: byte = 1][key: string][name: string][kind: byte][version: int32][request ID: int32][from: string]
/// [has state: bool][has buffer: bool]([length: int32][buffer])
/// [item count: int32]([item ID: uint64][item type: string][length: int32][Item.WriteSaveGame bytes])...
/// </code>
/// </summary>
public sealed class AreaState
{
    private const byte Format = 1;

    public enum StateKind : byte
    {
        /// <summary>The host wrote it from its live scene for a loading player.</summary>
        HostLive = 1,
        /// <summary>The host's stored buffer (it does not have the area loaded) for a loading player.</summary>
        HostStored = 2,
        /// <summary>The scene holds no world state: load it as it is.</summary>
        Stateless = 3,
        /// <summary>An owner's copy, asked for by the host.</summary>
        OwnerAnswer = 4,
        /// <summary>An owner's copy, sent every few seconds while it changes.</summary>
        OwnerPeriodic = 5,
        /// <summary>An owner's last copy, written as it unloaded the area.</summary>
        OwnerFinal = 6,
        /// <summary>An owner asked for a copy has none (it no longer has the area).</summary>
        OwnerNone = 7,
    }

    public string Key = "";
    public string Name = "";
    public StateKind Kind;

    /// <summary>The host's version of its copy, when the host sends it; 0 from an owner.</summary>
    public int Version;

    /// <summary>The request this answers (the loader's or the host's number), or 0.</summary>
    public int RequestID;

    /// <summary>Who wrote it and how, for logs ("Player1 live").</summary>
    public string From = "";

    /// <summary>False when the scene holds no world state (<see cref="StateKind.Stateless"/>, <see cref="StateKind.OwnerNone"/>).</summary>
    public bool HasState;

    /// <summary>The buffer; null when the area has never been loaded anywhere (its first load makes its initial items).</summary>
    public byte[] Buffer;

    public readonly List<ItemRecord> Items = new List<ItemRecord>();

    public readonly struct ItemRecord
    {
        public readonly ulong ID;
        public readonly string Type;
        public readonly byte[] Data;

        public ItemRecord(ulong id, string type, byte[] data)
        {
            ID = id;
            Type = type;
            Data = data;
        }
    }

    public bool IsFromOwner => Kind == StateKind.OwnerAnswer || Kind == StateKind.OwnerPeriodic || Kind == StateKind.OwnerFinal;

    public int BufferLength => Buffer?.Length ?? 0;

    // ------------------------------------------------------------------ wire format

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(Key ?? "");
            writer.Write(Name ?? "");
            writer.Write((byte)Kind);
            writer.Write(Version);
            writer.Write(RequestID);
            writer.Write(From ?? "");
            writer.Write(HasState);
            writer.Write(Buffer != null);
            if (Buffer != null)
            {
                writer.Write(Buffer.Length);
                writer.Write(Buffer);
            }

            writer.Write(Items.Count);
            foreach (ItemRecord item in Items)
            {
                writer.Write(item.ID);
                writer.Write(item.Type ?? "");
                writer.Write(item.Data.Length);
                writer.Write(item.Data);
            }
        }

        return stream.ToArray();
    }

    public static AreaState Deserialize(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes));
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"area state format {format}, this version reads {Format}");
        }

        AreaState state = new AreaState
        {
            Key = reader.ReadString(),
            Name = reader.ReadString(),
            Kind = (StateKind)reader.ReadByte(),
            Version = reader.ReadInt32(),
            RequestID = reader.ReadInt32(),
            From = reader.ReadString(),
            HasState = reader.ReadBoolean(),
        };

        if (reader.ReadBoolean())
        {
            int length = reader.ReadInt32();
            if (length < 0 || length > bytes.Length)
            {
                throw new InvalidDataException($"a buffer of {length} bytes in {bytes.Length}");
            }

            state.Buffer = reader.ReadBytes(length);
        }

        int count = reader.ReadInt32();
        if (count < 0 || count > bytes.Length)
        {
            throw new InvalidDataException($"{count} item records in {bytes.Length} bytes");
        }

        for (int i = 0; i < count; i++)
        {
            ulong id = reader.ReadUInt64();
            string type = reader.ReadString();
            int length = reader.ReadInt32();
            if (length < 0 || length > bytes.Length)
            {
                throw new InvalidDataException($"item record {id} of {length} bytes");
            }

            state.Items.Add(new ItemRecord(id, type, reader.ReadBytes(length)));
        }

        if (reader.BaseStream.Position != bytes.Length)
        {
            throw new InvalidDataException($"{bytes.Length - reader.BaseStream.Position} bytes left over after the area state");
        }

        return state;
    }

    // ------------------------------------------------------------------ hashes

    /// <summary>
    /// The first 8 bytes of the SHA-256 of a buffer's content, as hex; "none" for no buffer. Trailing zero bytes are left
    /// out: a buffer written at an unload is the writer's whole array (<c>MemoryStream.GetBuffer</c>, padded with zeros),
    /// one written for sending is exact, and a buffer ends with a non-zero sentinel.
    /// </summary>
    public static string HashOf(byte[] buffer)
    {
        if (buffer == null)
        {
            return "none";
        }

        int length = buffer.Length;
        while (length > 0 && buffer[length - 1] == 0)
        {
            length--;
        }

        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(buffer, 0, length);
        StringBuilder text = new StringBuilder(16);
        for (int i = 0; i < 8; i++)
        {
            text.Append(hash[i].ToString("x2"));
        }

        return text.ToString();
    }

    // ------------------------------------------------------------------ which items a scene refers to

    private static readonly Dictionary<Type, FieldInfo> s_TargetItemFields = new Dictionary<Type, FieldInfo>();

    /// <summary>
    /// The items a loaded scene refers to: its dynamic items (placed, dropped and grown objects, forageables showing),
    /// the items its forage spawners keep (<c>ItemSpawner.m_CurrentItems</c>, shown or hidden) and its item finders'
    /// targets (the only streamed behaviours that store item IDs), and the bed of every planted plant among them.
    /// </summary>
    public static HashSet<ulong> CollectItemIds(StreamingScene scene)
    {
        HashSet<ulong> ids = new HashSet<ulong>();
        if (scene == null)
        {
            return ids;
        }

        foreach (DynamicStreamedItem dynamicItem in scene.m_DynamicItems)
        {
            if (dynamicItem == null)
            {
                continue;
            }

            if (dynamicItem.IsAttachedToItem)
            {
                ids.Add(dynamicItem.ItemInstanceId);
            }

            AddBehaviourItems(dynamicItem, ids);
        }

        if (scene.StreamedScene != null)
        {
            foreach (StaticStreamedItem staticItem in scene.StreamedScene.GetStaticItems())
            {
                if (staticItem != null)
                {
                    AddBehaviourItems(staticItem, ids);
                }
            }
        }

        ItemManager items = Singleton<ItemManager>.Instance;
        foreach (ulong id in ids.ToList())
        {
            Item item = items.GetItem(ItemID.Create(id));
            if (item != null && item.TryGetAspect(out GardenableAspect.Instance plant) && plant.m_WasPlanted)
            {
                ids.Add(plant.m_GrowthMediumItemID);
            }
        }

        return ids;
    }

    private static void AddBehaviourItems(StreamedItem streamedItem, HashSet<ulong> ids)
    {
        if (streamedItem.m_Behaviours == null)
        {
            return;
        }

        foreach (StreamedBehaviour behaviour in streamedItem.m_Behaviours.Values)
        {
            if (behaviour == null)
            {
                continue;
            }

            if (behaviour is TotS.Foraging.ItemSpawner spawner)
            {
                if (spawner.m_CurrentItems != null)
                {
                    foreach (Item item in spawner.m_CurrentItems)
                    {
                        if (item != null)
                        {
                            ids.Add(item.ID);
                        }
                    }
                }

                continue;
            }

            FieldInfo target = TargetItemField(behaviour.GetType());
            if (target?.GetValue(behaviour) is Item targetItem)
            {
                ids.Add(targetItem.ID);
            }
        }
    }

    /// <summary><c>ItemFinder&lt;A&gt;.TargetItem</c> for a behaviour deriving from it, else null.</summary>
    private static FieldInfo TargetItemField(Type type)
    {
        if (s_TargetItemFields.TryGetValue(type, out FieldInfo field))
        {
            return field;
        }

        for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
        {
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ItemFinder<>))
            {
                field = t.GetField("TargetItem", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                break;
            }
        }

        s_TargetItemFields[type] = field;
        return field;
    }

    /// <summary>
    /// The item IDs of a buffer's dynamic items, read from its layout (<c>StreamingScene.Write</c>) without game code:
    /// for a stored buffer whose scene is not loaded here. Throws if the buffer is not in that layout.
    /// </summary>
    public static HashSet<ulong> DynamicItemIds(byte[] buffer)
    {
        HashSet<ulong> ids = new HashSet<ulong>();
        if (buffer == null || buffer.Length < 12)
        {
            return ids;
        }

        using BinaryReader reader = new BinaryReader(new MemoryStream(buffer));
        if (reader.ReadInt32() != 1)
        {
            return ids; // a version this does not know: no items read
        }

        reader.ReadUInt32(); // the dynamic items' start sentinel
        int count = reader.ReadInt32();
        Stream stream = reader.BaseStream;
        for (int i = 0; i < count; i++)
        {
            long start = stream.Position;
            int size = reader.ReadInt32();
            reader.ReadInt32(); // save ID
            ulong id = reader.ReadUInt64();
            if (id != ulong.MaxValue)
            {
                ids.Add(id);
            }

            stream.Seek(start + size + 4, SeekOrigin.Begin);
        }

        return ids;
    }

    // ------------------------------------------------------------------ item records

    /// <summary>Adds the <c>ItemManager</c> record of each item that exists here; returns how many did not.</summary>
    public int AddItemRecords(IEnumerable<ulong> ids)
    {
        int missing = 0;
        foreach (ulong id in ids)
        {
            if (TryMakeItemRecord(id, out ItemRecord record))
            {
                Items.Add(record);
            }
            else
            {
                missing++;
            }
        }

        return missing;
    }

    /// <summary>The <c>ItemManager</c> record of an item, as a save's ItemManager block holds it; false if it does not exist here.</summary>
    public static bool TryMakeItemRecord(ulong id, out ItemRecord record)
    {
        record = default;
        Item item = Singleton<ItemManager>.Instance.GetItem(ItemID.Create(id));
        if (item == null || item.ItemType == null)
        {
            return false;
        }

        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            item.WriteSaveGame(writer);
        }

        record = new ItemRecord(id, item.ItemType.SerialisedID.ToString(), stream.ToArray());
        return true;
    }

    /// <summary>What applying a state's item records did.</summary>
    public struct ApplyResult
    {
        public int Created;
        public int Updated;
        public int SkippedLive;
        public int UnknownType;
        public int Failed;

        public override string ToString() =>
            $"{Created} item(s) made, {Updated} updated" +
            (SkippedLive > 0 ? $", {SkippedLive} left alone (shown in a loaded scene here)" : "") +
            (UnknownType > 0 ? $", {UnknownType} of an unknown type" : "") +
            (Failed > 0 ? $", {Failed} failed" : "");
    }

    /// <summary>
    /// Puts the item records into this game's <c>ItemManager</c>, as a save's ItemManager block is read: an item it
    /// lacks is made with the sender's ID (each game makes IDs in its own range, G-09, so this never clashes with one
    /// this game made); an item it has gets the sender's aspect data, unless the item is shown in a scene loaded here
    /// (then it is not part of the area being loaded, and this game's live copy stays as it is).
    /// </summary>
    public ApplyResult ApplyItemRecords() => ApplyItemRecords(Items);

    /// <summary>Puts item records into this game's <c>ItemManager</c> (see the instance overload).</summary>
    public static ApplyResult ApplyItemRecords(IEnumerable<ItemRecord> records)
    {
        ApplyResult result = default;
        ItemManager manager = Singleton<ItemManager>.Instance;
        List<ItemManager.ManagerOwnedItem> created = new List<ItemManager.ManagerOwnedItem>();
        foreach (ItemRecord record in records)
        {
            try
            {
                if (!manager.TryGetItemType(SerialisedID.Create(record.Type), out ItemType type))
                {
                    result.UnknownType++;
                    continue;
                }

                using BinaryReader reader = new BinaryReader(new MemoryStream(record.Data));
                ItemID id = ItemID.Create(record.ID);
                if (manager.m_ItemInstances.TryGetValue(id, out ItemManager.ManagerOwnedItem existing))
                {
                    if (existing.ContextGameObject != null)
                    {
                        result.SkippedLive++;
                        continue;
                    }

                    if (existing.ItemType != type)
                    {
                        result.Failed++;
                        continue;
                    }

                    ItemID.Read(reader);
                    existing.ReadAspects(reader);
                    result.Updated++;
                }
                else
                {
                    ItemManager.ManagerOwnedItem item = ItemManager.ManagerOwnedItem.Read(reader, type);
                    manager.m_ItemInstances.Add(item.ID, item);
                    created.Add(item);
                    result.Created++;
                }
            }
            catch (Exception)
            {
                result.Failed++;
            }
        }

        // As the game's read ends, once every record is in: a plant finds its bed whatever the records' order
        foreach (ItemManager.ManagerOwnedItem item in created)
        {
            try
            {
                item.PostReadSaveGame();
            }
            catch (Exception)
            {
                result.Failed++;
            }
        }

        return result;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The scene's loader state, or "none".</summary>
    public static string StateOf(StreamingScene scene)
    {
        return scene?.m_Loader is StreamingSceneLoaderRuntime runtime ? runtime.m_State.ToString() : scene?.m_Loader != null ? "static" : "none";
    }

    public override string ToString()
    {
        return $"{Name} {Kind}" + (Version > 0 ? $" v{Version}" : "") +
               (HasState ? Buffer != null ? $" ({Buffer.Length:N0} bytes, hash {HashOf(Buffer)}, {Items.Count} item record(s))" : " (no buffer yet)" : " (no state)") +
               (string.IsNullOrEmpty(From) ? "" : $" from {From}");
    }
}
