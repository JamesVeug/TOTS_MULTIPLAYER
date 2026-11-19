using System.IO;
using System.Text;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// A client is about to load an area (backlog G-12, <see cref="AreaStateService"/>): the host sends back its latest
    /// copy of it, and the client's load waits for that copy before the scene reads its state. From that client to the
    /// host only, sent by the service itself. <c>[scene key: string][scene name: string][request ID: int32]</c>
    /// </summary>
    public readonly struct AreaStateRequestNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.AreaStateRequest;

        public readonly Packet Packet;

        /// <summary>The scene's path, lower-cased: the key of <c>StreamingManager.m_Scenes</c>.</summary>
        public readonly string Key;

        /// <summary>The scene's name, for logs (World_0_2).</summary>
        public readonly string Name;

        /// <summary>The client's number for this request; the answer carries it back.</summary>
        public readonly int RequestID;

        [Preserve]
        public AreaStateRequestNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Key = reader.ReadString();
            Name = reader.ReadString();
            RequestID = reader.ReadInt32();
        }

        [Preserve]
        public AreaStateRequestNetworkEvent(Packet packet, string key, string name, int requestID)
        {
            Packet = packet;
            Key = key ?? "";
            Name = name ?? "";
            RequestID = requestID;
        }

        public byte[] Serialize()
        {
            return AreaStatePacketText.Write(Key, Name, RequestID, null);
        }
    }

    /// <summary>
    /// The host asks an area's owner for a fresh snapshot of it (backlog G-12): another player is about to load it, the
    /// host is about to load it itself (it arrives in the area), or a player is joining. The owner answers with its
    /// copy (<see cref="AreaStateChunkNetworkEvent"/>), or says it has none. From the host to that owner only.
    /// <c>[scene key: string][scene name: string][request ID: int32][reason: string]</c>
    /// </summary>
    public readonly struct AreaSnapshotRequestNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.AreaSnapshotRequest;

        public readonly Packet Packet;

        public readonly string Key;

        public readonly string Name;

        public readonly int RequestID;

        /// <summary>Why the host asks, for logs.</summary>
        public readonly string Reason;

        [Preserve]
        public AreaSnapshotRequestNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Key = reader.ReadString();
            Name = reader.ReadString();
            RequestID = reader.ReadInt32();
            Reason = reader.ReadString();
        }

        [Preserve]
        public AreaSnapshotRequestNetworkEvent(Packet packet, string key, string name, int requestID, string reason)
        {
            Packet = packet;
            Key = key ?? "";
            Name = name ?? "";
            RequestID = requestID;
            Reason = reason ?? "";
        }

        public byte[] Serialize()
        {
            return AreaStatePacketText.Write(Key, Name, RequestID, Reason);
        }
    }

    /// <summary>
    /// One piece of one area's state (backlog G-12; the body is a <c>Multiplayer.AreaState</c>, compressed and cut up as
    /// a join snapshot is, <see cref="SnapshotTransfer"/>). From the host to a loading client, or from an area's owner to
    /// the host. Reliable and in order on the transports, so a piece arriving after a gap means the gap is lost.
    /// <code>
    /// [transfer ID: int32][index: int32][count: int32]
    /// [packed length: int32][raw length: int32][compressed: byte][SHA-256 of the raw state: 32 bytes]
    /// [piece length: int32][piece]
    /// </code>
    /// </summary>
    public readonly struct AreaStateChunkNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.AreaStateChunk;

        public readonly Packet Packet;

        public readonly int TransferID;
        public readonly int Index;
        public readonly int Count;
        public readonly int PackedLength;
        public readonly int RawLength;
        public readonly bool Compressed;
        public readonly byte[] Hash;
        public readonly byte[] Data;

        [Preserve]
        public AreaStateChunkNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            TransferID = reader.ReadInt32();
            Index = reader.ReadInt32();
            Count = reader.ReadInt32();
            PackedLength = reader.ReadInt32();
            RawLength = reader.ReadInt32();
            Compressed = reader.ReadByte() != 0;
            Hash = reader.ReadBytes(SnapshotTransfer.HashLength);
            int length = reader.ReadInt32();
            if (length < 0 || length > SnapshotTransfer.ChunkSize)
            {
                throw new InvalidDataException($"An area state piece of {length} bytes (at most {SnapshotTransfer.ChunkSize})");
            }

            Data = reader.ReadBytes(length);
            if (Hash.Length != SnapshotTransfer.HashLength || Data.Length != length)
            {
                throw new EndOfStreamException("An area state piece is shorter than its header says");
            }
        }

        [Preserve]
        public AreaStateChunkNetworkEvent(Packet packet, int transferID, int index, int count, int packedLength, int rawLength,
            bool compressed, byte[] hash, byte[] data)
        {
            Packet = packet;
            TransferID = transferID;
            Index = index;
            Count = count;
            PackedLength = packedLength;
            RawLength = rawLength;
            Compressed = compressed;
            Hash = hash;
            Data = data;
        }

        /// <summary>The same piece as a join snapshot's, so <see cref="SnapshotTransfer.Receiver"/> can collect it.</summary>
        public SnapshotChunkNetworkEvent AsSnapshotChunk()
        {
            return new SnapshotChunkNetworkEvent(Packet, TransferID, Index, Count, PackedLength, RawLength, Compressed, Hash, Data);
        }

        public byte[] Serialize()
        {
            using (var memoryStream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(memoryStream, Encoding.UTF8, true))
                {
                    writer.Write(TransferID);
                    writer.Write(Index);
                    writer.Write(Count);
                    writer.Write(PackedLength);
                    writer.Write(RawLength);
                    writer.Write((byte)(Compressed ? 1 : 0));
                    writer.Write(Hash);
                    writer.Write(Data.Length);
                    writer.Write(Data);
                }

                return memoryStream.ToArray();
            }
        }
    }

    internal static class AreaStatePacketText
    {
        public static byte[] Write(string key, string name, int requestID, string reason)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(stream))
                {
                    writer.Write(key ?? "");
                    writer.Write(name ?? "");
                    writer.Write(requestID);
                    if (reason != null)
                    {
                        writer.Write(reason);
                    }
                }

                return stream.ToArray();
            }
        }
    }
}
