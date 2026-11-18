using System;
using System.IO;
using System.Text;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// Where a player's hobbit is, which way it faces and how fast it is going, from the player who owns it
    /// (<see cref="HobbitMovementService"/>). Sent unreliably and unsequenced about 10 times a second; a newer one
    /// replaces a lost one.
    /// <code>
    /// [layout version: byte = 1][warp count: byte][owner's clock: double, seconds]
    /// [position: 3 x float][yaw: float, degrees][velocity: 3 x float, metres a second]
    /// [animation length: byte][animation: bytes]
    /// </code>
    /// The warp count goes up by one every time the hobbit jumps instead of walking (a warp, a teleport): a receiver
    /// that sees it change puts the hobbit there at once instead of sliding it over. The animation block is the
    /// hobbit's animation state (backlog G-07, <c>Multiplayer.HobbitAnimationState</c>, about 24 bytes; 36 while a
    /// generic animation plays), with a version of its own. A receiver reads its length, so a block it cannot read is
    /// skipped without breaking the rest.
    /// </summary>
    public readonly struct HobbitMoveNetworkEvent : INetworkEvent
    {
        public const byte LayoutVersion = 1;

        /// <summary>The longest animation block the layout allows.</summary>
        public const int MaxAnimationLength = byte.MaxValue;

        // Found by NetworkEventDispatcher.RegisterNetworkEvents like every event struct (no Init method needed)
        public PacketCodes PacketCode => PacketCodes.HobbitMove;

        public readonly Packet Packet;

        /// <summary>Goes up by one at every warp (wraps at 255).</summary>
        public readonly byte WarpCount;

        /// <summary>The owner's own clock (its realtimeSinceStartup) when the hobbit was here.</summary>
        public readonly double Time;

        public readonly Vector3 Position;

        /// <summary>The hobbit's facing: rotation about the vertical axis, in degrees.</summary>
        public readonly float Yaw;

        public readonly Vector3 Velocity;

        /// <summary>The animation state (<c>Multiplayer.HobbitAnimationState</c>, G-07). Never null; empty from an older sender.</summary>
        public readonly byte[] Animation;

        [Preserve]
        public HobbitMoveNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            byte version = reader.ReadByte();
            if (version < LayoutVersion)
            {
                throw new InvalidDataException($"A hobbit movement packet of layout {version} (expected {LayoutVersion} or newer)");
            }

            WarpCount = reader.ReadByte();
            Time = reader.ReadDouble();
            Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            Yaw = reader.ReadSingle();
            Velocity = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            int animationLength = reader.ReadByte();
            Animation = reader.ReadBytes(animationLength);
            if (Animation.Length != animationLength)
            {
                throw new EndOfStreamException("A hobbit movement packet is shorter than its animation length says");
            }
        }

        [Preserve]
        public HobbitMoveNetworkEvent(Packet packet, byte warpCount, double time, Vector3 position, float yaw, Vector3 velocity,
            byte[] animation)
        {
            Packet = packet;
            WarpCount = warpCount;
            Time = time;
            Position = position;
            Yaw = yaw;
            Velocity = velocity;
            Animation = animation ?? Array.Empty<byte>();
            if (Animation.Length > MaxAnimationLength)
            {
                throw new ArgumentException($"An animation block of {Animation.Length} bytes (at most {MaxAnimationLength})", nameof(animation));
            }
        }

        public byte[] Serialize()
        {
            using (var memoryStream = new MemoryStream(48 + Animation.Length))
            {
                using (var writer = new BinaryWriter(memoryStream, Encoding.UTF8, true))
                {
                    writer.Write(LayoutVersion);
                    writer.Write(WarpCount);
                    writer.Write(Time);
                    writer.Write(Position.x);
                    writer.Write(Position.y);
                    writer.Write(Position.z);
                    writer.Write(Yaw);
                    writer.Write(Velocity.x);
                    writer.Write(Velocity.y);
                    writer.Write(Velocity.z);
                    writer.Write((byte)Animation.Length);
                    writer.Write(Animation);
                }

                return memoryStream.ToArray();
            }
        }
    }
}
