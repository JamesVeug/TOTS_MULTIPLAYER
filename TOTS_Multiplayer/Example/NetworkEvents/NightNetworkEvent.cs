using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using System.IO;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// A client's player confirmed the bed and waits for the others, or got up again (backlog G-19,
    /// <see cref="ClockService"/>). From that client to the host only, at each change and every 5 s while waiting.
    /// <c>[waiting: bool]</c>
    /// </summary>
    public readonly struct NightReadyNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.NightReady;

        public readonly Packet Packet;

        public readonly bool Waiting;

        [Preserve]
        public NightReadyNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Waiting = reader.ReadBoolean();
        }

        [Preserve]
        public NightReadyNetworkEvent(Packet packet, bool waiting)
        {
            Packet = packet;
            Waiting = waiting;
        }

        public byte[] Serialize()
        {
            return new[] { Waiting ? (byte)1 : (byte)0 };
        }
    }

    /// <summary>
    /// The shared night starts (backlog G-19, <see cref="ClockService"/>), from the host to everyone: the night's number,
    /// the date and time everyone wakes up at, how the night started and the host's clock-override count at the start.
    /// The body is a <c>Multiplayer.NightPlan</c>. Reliable and unsequenced; a client drops one that arrives during its join.
    /// </summary>
    public readonly struct NightStartNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.NightStart;

        public readonly Packet Packet;

        /// <summary>The plan, as <c>Multiplayer.NightPlan.Serialize</c> writes it.</summary>
        public readonly byte[] Plan;

        [Preserve]
        public NightStartNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Plan = reader.ReadAllBytes();
        }

        [Preserve]
        public NightStartNetworkEvent(Packet packet, byte[] plan)
        {
            Packet = packet;
            Plan = plan;
        }

        public byte[] Serialize()
        {
            return Plan ?? new byte[0];
        }
    }
}
