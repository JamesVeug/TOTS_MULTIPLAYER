using System.IO;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// The host is about to write a save (backlog G-20, <c>Multiplayer.HostSaves</c>), from the host to each client: send your
    /// own inventories now. Reliable and unsequenced; a client that is not in the world yet answers at once.
    /// <c>[request: int32]</c>
    /// </summary>
    public readonly struct SaveCollectNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.SaveCollect;

        public readonly Packet Packet;

        /// <summary>The host's count of saves it collected for; the answer carries it back.</summary>
        public readonly int Request;

        [Preserve]
        public SaveCollectNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Request = reader.ReadInt32();
        }

        [Preserve]
        public SaveCollectNetworkEvent(Packet packet, int request)
        {
            Packet = packet;
            Request = request;
        }

        public byte[] Serialize()
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(stream))
                {
                    writer.Write(Request);
                }

                return stream.ToArray();
            }
        }
    }

    /// <summary>
    /// A client's answer to <see cref="SaveCollectNetworkEvent"/> (backlog G-20), to the host only, sent right after its
    /// inventory on the same reliable channel, so the host has applied that inventory when this arrives.
    /// <c>[request: int32][inventory counter: int32][sent: bool]</c>; <c>sent</c> is false when the client had no world to
    /// send an inventory from.
    /// </summary>
    public readonly struct SaveCollectedNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.SaveCollected;

        public readonly Packet Packet;
        public readonly int Request;
        public readonly int InventoryCounter;
        public readonly bool Sent;

        [Preserve]
        public SaveCollectedNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Request = reader.ReadInt32();
            InventoryCounter = reader.ReadInt32();
            Sent = reader.ReadBoolean();
        }

        [Preserve]
        public SaveCollectedNetworkEvent(Packet packet, int request, int inventoryCounter, bool sent)
        {
            Packet = packet;
            Request = request;
            InventoryCounter = inventoryCounter;
            Sent = sent;
        }

        public byte[] Serialize()
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(stream))
                {
                    writer.Write(Request);
                    writer.Write(InventoryCounter);
                    writer.Write(Sent);
                }

                return stream.ToArray();
            }
        }
    }
}
