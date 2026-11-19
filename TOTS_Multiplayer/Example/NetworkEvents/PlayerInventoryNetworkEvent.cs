using System.IO;
using System.Text;
using RealtimeService.Scripts;
using RealtimeService.Scenes;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// A client's own inventories and money (backlog G-14, <see cref="PlayerInventoryService"/>), from that client to the
    /// host only, at every change. The body is a <c>Multiplayer.PlayerInventory</c> (the state, the item records that changed
    /// since the last one and the items destroyed since), deflated when that makes it smaller. Unsequenced: each carries the
    /// whole state and a counter, and the host drops one older than the last it applied.
    /// <code>[counter: int32][raw length: int32][compressed: byte][length: int32][body]</code>
    /// </summary>
    public readonly struct PlayerInventoryNetworkEvent : INetworkEvent
    {
        /// <summary>The largest body either side accepts, packed or raw.</summary>
        public const int MaxBytes = 4 * 1024 * 1024;

        public PacketCodes PacketCode => PacketCodes.PlayerInventory;

        public readonly Packet Packet;

        /// <summary>The sender's count of states it has sent; the host keeps the newest.</summary>
        public readonly int Counter;

        public readonly int RawLength;
        public readonly bool Compressed;
        public readonly byte[] Body;

        [Preserve]
        public PlayerInventoryNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Counter = reader.ReadInt32();
            RawLength = reader.ReadInt32();
            Compressed = reader.ReadByte() != 0;
            int length = reader.ReadInt32();
            if (length < 0 || length > MaxBytes || RawLength < 0 || RawLength > MaxBytes)
            {
                throw new InvalidDataException($"An inventory of {length} bytes ({RawLength} raw; at most {MaxBytes})");
            }

            Body = reader.ReadBytes(length);
            if (Body.Length != length)
            {
                throw new EndOfStreamException("An inventory is shorter than its header says");
            }
        }

        [Preserve]
        public PlayerInventoryNetworkEvent(Packet packet, int counter, int rawLength, bool compressed, byte[] body)
        {
            Packet = packet;
            Counter = counter;
            RawLength = rawLength;
            Compressed = compressed;
            Body = body;
        }

        /// <summary>The state, inflated if it was deflated.</summary>
        public byte[] Raw()
        {
            return Compressed ? SnapshotTransfer.Decompress(Body, RawLength) : Body;
        }

        public byte[] Serialize()
        {
            using (var memoryStream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(memoryStream, Encoding.UTF8, true))
                {
                    writer.Write(Counter);
                    writer.Write(RawLength);
                    writer.Write((byte)(Compressed ? 1 : 0));
                    writer.Write(Body.Length);
                    writer.Write(Body);
                }

                return memoryStream.ToArray();
            }
        }
    }
}
