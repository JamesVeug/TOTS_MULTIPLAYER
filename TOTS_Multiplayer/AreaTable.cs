using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Multiplayer;

/// <summary>
/// The host's area table (backlog G-11, <see cref="RealtimeService.AreaClaimService"/>): for every area (a streamed scene
/// that holds world state) the host or a client has loaded, who decides it and who has it loaded. The host builds it;
/// every client gets a copy (<see cref="RealtimeService.Events.AreaTableNetworkEvent"/>, the join snapshot).
/// <para>
/// An area's authority is the host while the host has it loaded or queued (its own <c>LoadCount</c> above zero);
/// otherwise its owner, the client the host granted it to; otherwise nobody yet (a claim is waiting for the host's own
/// load to start). Every other player who has it loaded is a replica.
/// </para>
/// </summary>
public sealed class AreaTable
{
    public const string Owner = "owner";
    public const string Replica = "replica";
    public const string Pending = "pending";

    /// <summary>Counts up with every table the host sends.</summary>
    public int Version;

    public int HostActor;
    public string HostName = "";

    public List<Entry> Entries = new List<Entry>();

    public sealed class Entry
    {
        /// <summary>The scene's path, lower-cased: the key of <c>StreamingManager.m_Scenes</c>.</summary>
        public string Key = "";

        /// <summary>The scene's name (World_0_2).</summary>
        public string Name = "";

        /// <summary>The host has it loaded or queued: its own <c>LoadCount</c> is above zero.</summary>
        public bool HostHas;

        /// <summary>The host's <c>LoadCount</c> for it when the table was made.</summary>
        public int HostLoadCount;

        /// <summary>The client the host granted it to, while the host has not loaded it; 0 = none.</summary>
        public int OwnerActor;

        public string OwnerName = "";

        /// <summary>The clients that have it loaded, in the order their claims reached the host.</summary>
        public List<Holder> Holders = new List<Holder>();

        /// <summary>Who decides it: "host", "owner" or "none".</summary>
        public string Authority => HostHas ? "host" : OwnerActor != 0 ? Owner : "none";
    }

    public sealed class Holder
    {
        public int Actor;
        public string Name = "";

        /// <summary>The host's count of claims, so the order two claims arrived in can be read back.</summary>
        public int ClaimNumber;

        /// <summary><see cref="Owner"/>, <see cref="Replica"/> or <see cref="Pending"/>.</summary>
        public string Role = Pending;
    }

    public Entry Find(string key) => Entries.FirstOrDefault(e => e.Key == key);

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream))
        {
            Write(writer);
        }

        return stream.ToArray();
    }

    /// <summary>[version][host actor][host name][count][(key, name, host has, host load count, owner actor, owner name, holders...)...]</summary>
    public void Write(BinaryWriter writer)
    {
        writer.Write(Version);
        writer.Write(HostActor);
        writer.Write(HostName ?? "");
        writer.Write(Entries.Count);
        foreach (Entry entry in Entries)
        {
            writer.Write(entry.Key ?? "");
            writer.Write(entry.Name ?? "");
            writer.Write(entry.HostHas);
            writer.Write(entry.HostLoadCount);
            writer.Write(entry.OwnerActor);
            writer.Write(entry.OwnerName ?? "");
            writer.Write(entry.Holders.Count);
            foreach (Holder holder in entry.Holders)
            {
                writer.Write(holder.Actor);
                writer.Write(holder.Name ?? "");
                writer.Write(holder.ClaimNumber);
                writer.Write(holder.Role ?? Pending);
            }
        }
    }

    public static AreaTable Deserialize(byte[] data)
    {
        using MemoryStream stream = new MemoryStream(data ?? Array.Empty<byte>());
        using BinaryReader reader = new BinaryReader(stream);
        return ReadFrom(reader);
    }

    public static AreaTable ReadFrom(BinaryReader reader)
    {
        AreaTable table = new AreaTable
        {
            Version = reader.ReadInt32(),
            HostActor = reader.ReadInt32(),
            HostName = reader.ReadString(),
        };

        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            Entry entry = new Entry
            {
                Key = reader.ReadString(),
                Name = reader.ReadString(),
                HostHas = reader.ReadBoolean(),
                HostLoadCount = reader.ReadInt32(),
                OwnerActor = reader.ReadInt32(),
                OwnerName = reader.ReadString(),
            };

            int holders = reader.ReadInt32();
            for (int j = 0; j < holders; j++)
            {
                entry.Holders.Add(new Holder
                {
                    Actor = reader.ReadInt32(),
                    Name = reader.ReadString(),
                    ClaimNumber = reader.ReadInt32(),
                    Role = reader.ReadString(),
                });
            }

            table.Entries.Add(entry);
        }

        return table;
    }

    /// <summary>The table's content without its version and load counts: equal when nothing a player acts on has changed.</summary>
    public string Signature()
    {
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        text.Append(HostActor).Append('|');
        foreach (Entry entry in Entries)
        {
            text.Append(entry.Key).Append(':').Append(entry.HostHas ? 'H' : '-').Append(entry.OwnerActor);
            foreach (Holder holder in entry.Holders)
            {
                text.Append(',').Append(holder.Actor).Append('#').Append(holder.ClaimNumber).Append(holder.Role);
            }

            text.Append(';');
        }

        return text.ToString();
    }
}
