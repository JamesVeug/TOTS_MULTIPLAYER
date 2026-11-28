using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TotS;
using TotS.Inventory;
using TotS.Items;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// One player's own inventories and money (backlog G-14): the game's backpack, wardrobe, gardening and seed bag, and since
/// A-18b the tools and the recipes known, by item ID, and the coins. Every other inventory of the game (storage, pantry,
/// quest, mailbox, chicken trough) belongs to the household, which is the host's world.
/// <para>
/// Each player acts on their own: a client's game keeps its own in the game's <c>InventoryManager</c> and sends it to the
/// host at every change (<see cref="RealtimeService.PlayerInventoryService"/>, as an <see cref="Update"/>); the host keeps
/// it, with the items' <c>ItemManager</c> records, in that player's record (<see cref="NetworkPlayerData.Inventory"/>),
/// which its save writes. A player's join starts from that record (the host's world save carries it), or, the first time
/// in this world, from the game's own new-game state for these inventories.
/// </para>
/// </summary>
public sealed class PlayerInventory
{
    /// <summary>The game's inventories that belong to each player (the tools and recipes since A-18b, the user's decision 7).</summary>
    public static readonly string[] Keys =
    {
        GameInventoryManager.kBackpackInventoryID,
        GameInventoryManager.kWardrobeInventoryID,
        GameInventoryManager.kGardeningInventoryID,
        GameInventoryManager.kSeedBagInventoryID,
        GameInventoryManager.kToolsInventoryID,
        GameInventoryManager.kRecipesInventoryID,
    };

    public static bool IsPersonal(string inventoryID) =>
        inventoryID != null && Keys.Any(k => string.Equals(k, inventoryID, StringComparison.OrdinalIgnoreCase));

    public int Currency;

    /// <summary>The item IDs in each of <see cref="Keys"/>, in the game's order.</summary>
    public readonly Dictionary<string, List<ulong>> Ids = new Dictionary<string, List<ulong>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The <see cref="Keys"/> a read did not find: a record written before they were each player's (the tools and recipes,
    /// A-18b). Their lists stay empty, they are not written back (so a save keeps them missing, not empty), and a joiner
    /// whose record lacks them is given them (<see cref="OwnToolsAndRecipes"/>).
    /// </summary>
    public readonly HashSet<string> Missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public bool Lacks(string key) => Missing.Contains(key);

    public PlayerInventory()
    {
        foreach (string key in Keys)
        {
            Ids[key] = new List<ulong>();
        }
    }

    public IEnumerable<ulong> AllIds => Ids.Values.SelectMany(ids => ids);

    public int ItemCount => Ids.Values.Sum(ids => ids.Count);

    /// <summary>This game's own, read from the game's <c>InventoryManager</c>.</summary>
    public static PlayerInventory FromGame(GameInventoryManager manager)
    {
        PlayerInventory state = new PlayerInventory { Currency = manager.PlayerCurrency };
        foreach (string key in Keys)
        {
            Inventory inventory = manager.GetInventory(key);
            List<ulong> ids = state.Ids[key];
            foreach (Item item in inventory.Items)
            {
                if (item != null)
                {
                    ids.Add(item.ID);
                }
            }
        }

        return state;
    }

    public bool SameAs(PlayerInventory other)
    {
        if (other == null || other.Currency != Currency)
        {
            return false;
        }

        foreach (string key in Keys)
        {
            if (!Ids[key].SequenceEqual(other.Ids[key]))
            {
                return false;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------ the layout a save and the wire share

    /// <summary>
    /// [currency: int32][count: int32]([inventory ID: string][the game's Inventory layout: version 1, item count, item IDs])...
    /// </summary>
    public void Write(BinaryWriter writer)
    {
        writer.Write(Currency);
        writer.Write(Keys.Count(k => !Missing.Contains(k)));
        foreach (string key in Keys.Where(k => !Missing.Contains(k)))
        {
            writer.Write(key);
            WriteInventory(writer, Ids[key]);
        }
    }

    /// <summary>
    /// Reads <see cref="Write"/>'s layout. An inventory this version does not keep is stepped over; one of <see cref="Keys"/>
    /// it lacks is noted in <see cref="Missing"/>.
    /// </summary>
    public static PlayerInventory Read(BinaryReader reader)
    {
        PlayerInventory state = new PlayerInventory { Currency = reader.ReadInt32() };
        HashSet<string> found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            string key = reader.ReadString();
            List<ulong> ids = ReadInventory(reader);
            if (state.Ids.TryGetValue(key, out List<ulong> list))
            {
                list.AddRange(ids);
                found.Add(key);
            }
        }

        state.Missing.UnionWith(Keys.Where(k => !found.Contains(k)));
        return state;
    }

    /// <summary>As the game's <c>Inventory.WriteSaveGame</c>: [version: int32 = 1][count: int32][item ID: uint64]...</summary>
    public static void WriteInventory(BinaryWriter writer, IReadOnlyCollection<ulong> ids)
    {
        writer.Write(1);
        writer.Write(ids.Count);
        foreach (ulong id in ids)
        {
            writer.Write(id);
        }
    }

    /// <summary>As the game's <c>Inventory.ReadSaveGame</c>, without looking the items up: another version carries no items.</summary>
    public static List<ulong> ReadInventory(BinaryReader reader)
    {
        List<ulong> ids = new List<ulong>();
        if (reader.ReadInt32() != 1)
        {
            return ids;
        }

        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            ids.Add(reader.ReadUInt64());
        }

        return ids;
    }

    // ------------------------------------------------------------------ into the game

    /// <summary>
    /// Makes the game's own inventories of <see cref="Keys"/> this state (one it lacks emptied), and its money, with the game's own
    /// <c>Inventory.ReadSaveGame</c> (by item ID; an item the <c>ItemManager</c> lacks is left out, as a save's read does).
    /// Returns how many items were left out.
    /// </summary>
    public int ApplyToGame(GameInventoryManager manager)
    {
        ItemManager items = Singleton<ItemManager>.Instance;
        int missing = 0;
        manager.m_PlayerCurrency = Currency;
        foreach (string key in Keys)
        {
            List<ulong> ids = Ids[key];
            missing += ids.Count(id => items.GetItem(ItemID.Create(id)) == null);

            Inventory inventory = manager.GetInventory(key);
            using (MemoryStream stream = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    WriteInventory(writer, ids);
                }

                stream.Position = 0;
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
                {
                    inventory.ReadSaveGame(reader);
                }
            }

            manager.InventoryChanged(inventory);
        }

        return missing;
    }

    public override string ToString()
    {
        return $"{Currency} coins, " + string.Join(", ", Keys.Select(k => Missing.Contains(k) ? $"{k} none (an older record)" : $"{k} {Ids[k].Count}"));
    }

    // ------------------------------------------------------------------ what a client sends

    /// <summary>
    /// A client's inventory as it sends it to the host: the whole state, the <c>ItemManager</c> records of the items the
    /// host may not have yet or that changed (all of them when <see cref="Full"/>), and the items the client destroyed since
    /// the last one (sold, eaten, used), which the host destroys too.
    /// <code>
    /// [format: byte = 2][full: bool][gifts seen: int32][backpack capacity: int32][state: PlayerInventory.Write]
    /// [record count: int32]([item ID: uint64][item type: string][length: int32][Item.WriteSaveGame bytes])...
    /// [destroyed count: int32]([item ID: uint64])...[has fishing counters: bool][FishingCounters.Write]
    /// [has mail: bool][PlayerMail.Write][has progress: bool][PlayerProgress.Write]
    /// </code>
    /// Format 1 (G-14) had no gifts seen nor capacity; format 2 (G-16) no fishing counters (A-07); format 3 no mail (A-05);
    /// format 4 no clubs, missions and tutorials (A-11).
    /// </summary>
    public sealed class Update
    {
        private const byte Format = 5;

        public bool Full;

        /// <summary>The highest gift number (G-16) this game had applied when it took the state.</summary>
        public int GiftsSeen;

        /// <summary>This game's backpack capacity in stacks (G-16: the host checks a gift's room against it); -1 unknown.</summary>
        public int BackpackCapacity = -1;

        public PlayerInventory State = new PlayerInventory();
        public readonly List<AreaState.ItemRecord> Items = new List<AreaState.ItemRecord>();
        public readonly List<ulong> Destroyed = new List<ulong>();

        /// <summary>The player's fishing counters (A-07), when they changed since the last message (or in a full one); else null.</summary>
        public FishingCounters Fishing;

        /// <summary>The player's mail (A-05), when it changed since the last message (or in a full one); else null.</summary>
        public PlayerMail Mail;

        /// <summary>The player's clubs, club missions and tutorials (A-11), when they changed (or in a full one); else null.</summary>
        public PlayerProgress Progress;

        public byte[] Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Format);
                writer.Write(Full);
                writer.Write(GiftsSeen);
                writer.Write(BackpackCapacity);
                State.Write(writer);
                writer.Write(Items.Count);
                foreach (AreaState.ItemRecord item in Items)
                {
                    writer.Write(item.ID);
                    writer.Write(item.Type ?? "");
                    writer.Write(item.Data.Length);
                    writer.Write(item.Data);
                }

                writer.Write(Destroyed.Count);
                foreach (ulong id in Destroyed)
                {
                    writer.Write(id);
                }

                writer.Write(Fishing != null);
                Fishing?.Write(writer);
                writer.Write(Mail != null);
                Mail?.Write(writer);
                writer.Write(Progress != null);
                Progress?.Write(writer);
            }

            return stream.ToArray();
        }

        public static Update Deserialize(byte[] bytes)
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(bytes));
            byte format = reader.ReadByte();
            if (format < 1 || format > Format)
            {
                throw new InvalidDataException($"inventory format {format}, this version reads 1 to {Format}");
            }

            Update update = new Update { Full = reader.ReadBoolean() };
            if (format >= 2)
            {
                update.GiftsSeen = reader.ReadInt32();
                update.BackpackCapacity = reader.ReadInt32();
            }

            update.State = PlayerInventory.Read(reader);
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

                update.Items.Add(new AreaState.ItemRecord(id, type, reader.ReadBytes(length)));
            }

            int destroyed = reader.ReadInt32();
            if (destroyed < 0 || destroyed > bytes.Length)
            {
                throw new InvalidDataException($"{destroyed} destroyed items in {bytes.Length} bytes");
            }

            for (int i = 0; i < destroyed; i++)
            {
                update.Destroyed.Add(reader.ReadUInt64());
            }

            if (format >= 3 && reader.ReadBoolean())
            {
                update.Fishing = FishingCounters.Read(reader);
            }

            if (format >= 4 && reader.ReadBoolean())
            {
                update.Mail = PlayerMail.Read(reader);
            }

            if (format >= 5 && reader.ReadBoolean())
            {
                update.Progress = PlayerProgress.Read(reader);
            }

            if (reader.BaseStream.Position != bytes.Length)
            {
                throw new InvalidDataException($"{bytes.Length - reader.BaseStream.Position} bytes left over after the inventory");
            }

            return update;
        }
    }
}
