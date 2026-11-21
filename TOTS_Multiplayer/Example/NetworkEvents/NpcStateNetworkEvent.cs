using System;
using System.IO;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// The named villagers as their driver runs them (backlog A-02, <see cref="NpcService"/>): the host for every villager
    /// no client is talking to, the talking player's game for the one it talks to. Sent unreliably and unsequenced, several
    /// villagers to a packet; a newer one replaces a lost one. The payload is <c>Multiplayer.NpcStatePacket</c>'s layout
    /// (with its own version), so this struct only carries the bytes.
    /// </summary>
    public readonly struct NpcStateNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.NpcState;

        public readonly Packet Packet;

        public readonly byte[] Data;

        [Preserve]
        public NpcStateNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Data = reader.ReadAllBytes();
        }

        [Preserve]
        public NpcStateNetworkEvent(Packet packet, byte[] data)
        {
            Packet = packet;
            Data = data ?? Array.Empty<byte>();
        }

        public byte[] Serialize() => Data;
    }
}
