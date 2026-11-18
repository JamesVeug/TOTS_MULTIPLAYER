using System.IO;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// How a player's hobbit looks, from the player who owns it (backlog G-08, <see cref="PlayerLookService"/>): sent
    /// once a joiner's world has loaded, and again when the player changes clothes at a wardrobe. Host-sequenced: a client
    /// sends it to the host, which keeps it in that player's record and passes it on. The body is a
    /// <c>Multiplayer.PlayerLook</c> (deflated; a few KB).
    /// </summary>
    public readonly struct PlayerLookNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.PlayerLook;

        public readonly Packet Packet;

        /// <summary>The look, as <c>Multiplayer.PlayerLook.Serialize</c> writes it.</summary>
        public readonly byte[] Look;

        [Preserve]
        public PlayerLookNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Look = reader.ReadAllBytes();
        }

        [Preserve]
        public PlayerLookNetworkEvent(Packet packet, byte[] look)
        {
            Packet = packet;
            Look = look;
        }

        public static void Broadcast(byte[] look)
        {
            BroadcastNetworkEvent.Broadcast(typeof(PlayerLookNetworkEvent), look);
        }

        public byte[] Serialize()
        {
            return Look ?? new byte[0];
        }
    }
}
