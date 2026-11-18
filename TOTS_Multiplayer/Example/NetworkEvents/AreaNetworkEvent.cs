using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using System.IO;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// A client has loaded an area, a streamed scene that holds world state (backlog G-11, <see cref="AreaClaimService"/>).
    /// From that client to the host only, sent by the service itself. The host refuses the claim when it has the area
    /// loaded (or queued) itself, after giving its own load a short time to start; otherwise it grants the first claim
    /// it received and records that player as the area's owner. The answer is the next <see cref="AreaTableNetworkEvent"/>.
    /// <c>[scene key: string][scene name: string]</c>
    /// </summary>
    public readonly struct ClaimAreaNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.ClaimArea;

        public readonly Packet Packet;

        /// <summary>The scene's path, lower-cased: the key of <c>StreamingManager.m_Scenes</c>.</summary>
        public readonly string Key;

        /// <summary>The scene's name, for logs (World_0_2).</summary>
        public readonly string Name;

        [Preserve]
        public ClaimAreaNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Key = reader.ReadString();
            Name = reader.ReadString();
        }

        [Preserve]
        public ClaimAreaNetworkEvent(Packet packet, string key, string name)
        {
            Packet = packet;
            Key = key ?? "";
            Name = name ?? "";
        }

        public byte[] Serialize()
        {
            return AreaPacketText.Write(Key, Name);
        }
    }

    /// <summary>
    /// A client no longer has an area loaded (backlog G-11): it started unloading it. From that client to the host only.
    /// If it owned the area, the host hands it on (or leaves it unowned). <c>[scene key: string][scene name: string]</c>
    /// </summary>
    public readonly struct ReleaseAreaNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.ReleaseArea;

        public readonly Packet Packet;

        public readonly string Key;

        public readonly string Name;

        [Preserve]
        public ReleaseAreaNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Key = reader.ReadString();
            Name = reader.ReadString();
        }

        [Preserve]
        public ReleaseAreaNetworkEvent(Packet packet, string key, string name)
        {
            Packet = packet;
            Key = key ?? "";
            Name = name ?? "";
        }

        public byte[] Serialize()
        {
            return AreaPacketText.Write(Key, Name);
        }
    }

    /// <summary>
    /// The host's area table (backlog G-11): for every area the host or a client has loaded, who decides it and who has
    /// it loaded. From the host to everyone at every change, and in the join snapshot. Reliable and unsequenced: each
    /// carries the whole table with a counter; a newer one replaces an older one, and a client drops those that arrive
    /// before its world has loaded. The body is a <c>Multiplayer.AreaTable</c>.
    /// </summary>
    public readonly struct AreaTableNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.AreaTable;

        public readonly Packet Packet;

        /// <summary>The table, as <c>Multiplayer.AreaTable.Serialize</c> writes it.</summary>
        public readonly byte[] Table;

        [Preserve]
        public AreaTableNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Table = reader.ReadAllBytes();
        }

        [Preserve]
        public AreaTableNetworkEvent(Packet packet, byte[] table)
        {
            Packet = packet;
            Table = table;
        }

        public byte[] Serialize()
        {
            return Table ?? new byte[0];
        }
    }

    internal static class AreaPacketText
    {
        public static byte[] Write(string key, string name)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(stream))
                {
                    writer.Write(key ?? "");
                    writer.Write(name ?? "");
                }

                return stream.ToArray();
            }
        }
    }
}
