using System.Collections.Generic;
using System.IO;
using System.Linq;
using TotS.Items;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// One placed item of a home kept by this mod (A-18b): an item of the homestead (furniture, a garden bed, a plant, an
/// outdoor decoration) with where it stands. The item itself stays in the game's <c>ItemManager</c> in its placed (or a
/// plant's gardenable) context; while its home is not shown it has no object.
/// </summary>
public sealed class HomeItem
{
    public ulong Id;
    public string Context = "";
    public Vector3 Position;
    public Quaternion Rotation = Quaternion.identity;

    /// <summary>The item it stands on (its <c>Kinetic</c> parent), or 0.</summary>
    public ulong ParentId;

    /// <summary>A placeable's display state (a painting on a wall or on the ground), or -1.</summary>
    public int Display = -1;

    public void Write(BinaryWriter writer)
    {
        writer.Write(Id);
        writer.Write(Context ?? "");
        writer.Write(Position.x);
        writer.Write(Position.y);
        writer.Write(Position.z);
        writer.Write(Rotation.x);
        writer.Write(Rotation.y);
        writer.Write(Rotation.z);
        writer.Write(Rotation.w);
        writer.Write(ParentId);
        writer.Write(Display);
    }

    public static HomeItem Read(BinaryReader reader) => new HomeItem
    {
        Id = reader.ReadUInt64(),
        Context = reader.ReadString(),
        Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
        Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
        ParentId = reader.ReadUInt64(),
        Display = reader.ReadInt32(),
    };

    public DecorWhere ToWhere() => new DecorWhere
    {
        Kind = DecorWhere.Place.World,
        Position = Position,
        Rotation = Rotation,
        ParentId = ParentId,
        Display = Display,
    };
}

/// <summary>
/// A player's home (A-18b, <c>docs/systems/22-homes.md</c>): the whole homestead, house inside and out and garden, kept in
/// its owner's record on the host (<see cref="NetworkPlayerData.Home"/>, save block version 6). The host's own home is never
/// one of these: it is the game's own blocks (the tiles, <c>HouseInterior</c>'s buffer, the household inventories,
/// <c>StylingManager</c>), so a save loaded without the mod shows the host's home. <see cref="HomeLayer"/> shows a record's
/// home over it.
/// </summary>
public sealed class HomeRecord
{
    // 2: the eggs (A-18e)
    private const int Version = 2;

    /// <summary>The home's interior scenes' buffers by scene key (<c>HouseInterior</c>, later its rooms); a key with null: the game's new-game styling.</summary>
    public Dictionary<string, byte[]> Interiors = new Dictionary<string, byte[]>();

    /// <summary>Every placed item of the homestead.</summary>
    public List<HomeItem> Items = new List<HomeItem>();

    /// <summary>Its stores (Storage, Pantry, ChickenTrough) by the game's inventory ID: item IDs.</summary>
    public Dictionary<string, List<ulong>> Stores = new Dictionary<string, List<ulong>>();

    /// <summary>Its "apply everywhere" styles: the game's <c>StylingManager</c> block, or null for none.</summary>
    public byte[] Styles;

    /// <summary>
    /// Its egg spawners' state (A-18e, <see cref="HomeEggs"/>), or null when none was kept yet (a new home, or one from
    /// before A-18e): its spawners then start as the game's with no saved data. Its eggs are among <see cref="Items"/>.
    /// </summary>
    public List<EggSpawnerState> Eggs;

    public IEnumerable<ulong> AllItemIds =>
        Items.Select(i => i.Id).Concat(Stores.Values.SelectMany(s => s)).Concat(Eggs?.SelectMany(e => e.Items) ?? Enumerable.Empty<ulong>());

    public string Summary =>
        $"{Items.Count} placed item(s), stores {string.Join(", ", Stores.Select(s => $"{s.Key} {s.Value.Count}"))}, " +
        $"interiors {string.Join(", ", Interiors.Select(p => $"{System.IO.Path.GetFileNameWithoutExtension(p.Key)} {(p.Value == null ? "new" : p.Value.Length + " bytes")}"))}" +
        (Styles != null ? ", universal styles" : "") +
        (Eggs != null ? $", {Eggs.Count} egg spawner(s) with {Eggs.Sum(e => e.Items.Count)} egg(s)" : "");

    public void Write(BinaryWriter writer)
    {
        writer.Write(Version);
        writer.Write(Interiors.Count);
        foreach (KeyValuePair<string, byte[]> interior in Interiors)
        {
            writer.Write(interior.Key);
            WriteBytes(writer, interior.Value);
        }

        writer.Write(Items.Count);
        foreach (HomeItem item in Items)
        {
            item.Write(writer);
        }

        writer.Write(Stores.Count);
        foreach (KeyValuePair<string, List<ulong>> store in Stores)
        {
            writer.Write(store.Key);
            writer.Write(store.Value.Count);
            foreach (ulong id in store.Value)
            {
                writer.Write(id);
            }
        }

        WriteBytes(writer, Styles);

        writer.Write(Eggs != null);
        if (Eggs != null)
        {
            writer.Write(Eggs.Count);
            foreach (EggSpawnerState state in Eggs)
            {
                state.Write(writer);
            }
        }
    }

    public static HomeRecord Read(BinaryReader reader)
    {
        int version = reader.ReadInt32();
        if (version < 1 || version > Version)
        {
            throw new InvalidDataException($"a home of version {version}, which this mod cannot read");
        }

        HomeRecord home = new HomeRecord();
        int interiors = reader.ReadInt32();
        for (int i = 0; i < interiors; i++)
        {
            string key = reader.ReadString();
            home.Interiors[key] = ReadBytes(reader);
        }

        int items = reader.ReadInt32();
        for (int i = 0; i < items; i++)
        {
            home.Items.Add(HomeItem.Read(reader));
        }

        int stores = reader.ReadInt32();
        for (int i = 0; i < stores; i++)
        {
            string key = reader.ReadString();
            int count = reader.ReadInt32();
            List<ulong> ids = new List<ulong>(count);
            for (int j = 0; j < count; j++)
            {
                ids.Add(reader.ReadUInt64());
            }

            home.Stores[key] = ids;
        }

        home.Styles = ReadBytes(reader);
        if (version >= 2 && reader.ReadBoolean())
        {
            int spawners = reader.ReadInt32();
            home.Eggs = new List<EggSpawnerState>(spawners);
            for (int i = 0; i < spawners; i++)
            {
                home.Eggs.Add(EggSpawnerState.Read(reader));
            }
        }

        return home;
    }

    private static void WriteBytes(BinaryWriter writer, byte[] bytes)
    {
        writer.Write(bytes != null);
        if (bytes != null)
        {
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
    }

    private static byte[] ReadBytes(BinaryReader reader) => reader.ReadBoolean() ? reader.ReadBytes(reader.ReadInt32()) : null;
}
