using System.IO;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// A player asks an area's authority to change it (backlog G-13, <see cref="WorldActionService"/>): to the host, which
    /// does it when it decides the area, or passes it on to the area's owner. Unsequenced, sent by the service itself. The
    /// body is a <c>Multiplayer.WorldAction</c> (stage Request).
    /// </summary>
    public readonly struct WorldActionRequestNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.WorldActionRequest;

        public readonly Packet Packet;

        public readonly byte[] Action;

        [Preserve]
        public WorldActionRequestNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Action = reader.ReadAllBytes();
        }

        [Preserve]
        public WorldActionRequestNetworkEvent(Packet packet, byte[] action)
        {
            Packet = packet;
            Action = action;
        }

        public byte[] Serialize()
        {
            return Action ?? new byte[0];
        }
    }

    /// <summary>
    /// An area's authority changed it (backlog G-13): Host-sequenced, so a client sends it to the host (an owner's own
    /// actions and the requests it decided), and the host stamps it and sends it to everyone. Every game that has the area
    /// applies it; the player who asked also gets its share. A joiner parks it with the rest and replays it once its world
    /// has loaded, skipping those its snapshot contains. The body is a <c>Multiplayer.WorldAction</c> (stage Done).
    /// </summary>
    public readonly struct WorldActionResultNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.WorldActionResult;

        public readonly Packet Packet;

        public readonly byte[] Action;

        [Preserve]
        public WorldActionResultNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Action = reader.ReadAllBytes();
        }

        [Preserve]
        public WorldActionResultNetworkEvent(Packet packet, byte[] action)
        {
            Packet = packet;
            Action = action;
        }

        public static void Broadcast(byte[] action)
        {
            BroadcastNetworkEvent.Broadcast(typeof(WorldActionResultNetworkEvent), action);
        }

        public byte[] Serialize()
        {
            return Action ?? new byte[0];
        }
    }

    /// <summary>
    /// A world action was refused (backlog G-13): from the host to the player who asked, or from an owner to the host
    /// (which passes it on, or asks the area's new authority when the owner no longer decides it). Unsequenced, sent by
    /// the service itself. The body is a <c>Multiplayer.WorldAction</c> (stage Refused, with a reason).
    /// </summary>
    public readonly struct WorldActionRefusedNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.WorldActionRefused;

        public readonly Packet Packet;

        public readonly byte[] Action;

        [Preserve]
        public WorldActionRefusedNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Action = reader.ReadAllBytes();
        }

        [Preserve]
        public WorldActionRefusedNetworkEvent(Packet packet, byte[] action)
        {
            Packet = packet;
            Action = action;
        }

        public byte[] Serialize()
        {
            return Action ?? new byte[0];
        }
    }
}
