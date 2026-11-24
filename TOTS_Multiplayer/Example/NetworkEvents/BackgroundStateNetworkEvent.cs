using System;
using System.IO;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// The background villagers and animals as the host runs them (backlog A-14, <see cref="BackgroundService"/>): every instance
    /// of the game's tertiary pool the host has in use, and those it put back. Sent unreliably and unsequenced, several to a
    /// packet; a newer one replaces a lost one. The payload is <c>Multiplayer.BackgroundStatePacket</c>'s layout (with its own
    /// version), so this struct only carries the bytes.
    /// </summary>
    public readonly struct BackgroundStateNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.BackgroundState;

        public readonly Packet Packet;

        public readonly byte[] Data;

        [Preserve]
        public BackgroundStateNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Data = reader.ReadAllBytes();
        }

        [Preserve]
        public BackgroundStateNetworkEvent(Packet packet, byte[] data)
        {
            Packet = packet;
            Data = data ?? Array.Empty<byte>();
        }

        public byte[] Serialize() => Data;
    }
}
