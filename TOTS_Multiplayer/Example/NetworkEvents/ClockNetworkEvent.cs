using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using System.IO;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// The shared clock (backlog G-10, <see cref="ClockService"/>), from the host to everyone: sent when anything but the
    /// passing time changes (the clock stops or starts, is set, changes speed; the weather or season changes or is
    /// overridden) and every 2 s otherwise. Reliable and unsequenced: each carries the whole state, with a counter, and
    /// a newer one replaces an older one. The body is a <c>Multiplayer.ClockState</c> (about 50 bytes).
    /// <para>
    /// <see cref="ClockService"/> sends it itself (<c>IRealtimeLayer.BroadcastPacket</c>); a client drops those that
    /// arrive before its world has loaded, since its join snapshot and the next one cover them.
    /// </para>
    /// </summary>
    public readonly struct ClockNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.Clock;

        public readonly Packet Packet;

        /// <summary>The state, as <c>Multiplayer.ClockState.Serialize</c> writes it.</summary>
        public readonly byte[] State;

        [Preserve]
        public ClockNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            State = reader.ReadAllBytes();
        }

        [Preserve]
        public ClockNetworkEvent(Packet packet, byte[] state)
        {
            Packet = packet;
            State = state;
        }

        public byte[] Serialize()
        {
            return State ?? new byte[0];
        }
    }

    /// <summary>
    /// Whether a client's own game would run the clock now (backlog G-10, <see cref="ClockService"/>): its game state
    /// is roaming (the game's <c>DateTimeRunning</c>) and none of its own quests stops time. From that client to the
    /// host only, when it changes and every 10 s. The host runs the shared clock while at least one player's game
    /// would. <c>[runs: bool][the client's game state: string]</c>
    /// </summary>
    public readonly struct ClockVoteNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.ClockVote;

        public readonly Packet Packet;

        public readonly bool Runs;

        /// <summary>The client's active game state, for the host's log and status.</summary>
        public readonly string State;

        [Preserve]
        public ClockVoteNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Runs = reader.ReadBoolean();
            State = reader.ReadString();
        }

        [Preserve]
        public ClockVoteNetworkEvent(Packet packet, bool runs, string state)
        {
            Packet = packet;
            Runs = runs;
            State = state ?? "";
        }

        public byte[] Serialize()
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(stream))
                {
                    writer.Write(Runs);
                    writer.Write(State ?? "");
                }

                return stream.ToArray();
            }
        }
    }
}
