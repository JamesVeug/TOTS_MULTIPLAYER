using System.IO;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// A player's game started or ended a cutscene (backlog A-09, <see cref="CutsceneService"/>), from that player:
    /// Host-sequenced, so a client sends it to the host, which passes it on. The body is a <c>Multiplayer.CutsceneSync.Watching</c>
    /// (<c>Write</c>): the kind (none when it ended) and the cutscene's name.
    /// </summary>
    public readonly struct CutsceneStateNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.CutsceneState;

        public readonly Packet Packet;

        public readonly byte[] State;

        [Preserve]
        public CutsceneStateNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            State = reader.ReadAllBytes();
        }

        [Preserve]
        public CutsceneStateNetworkEvent(Packet packet, byte[] state)
        {
            Packet = packet;
            State = state;
        }

        public static void Broadcast(byte[] state)
        {
            BroadcastNetworkEvent.Broadcast(typeof(CutsceneStateNetworkEvent), state);
        }

        public byte[] Serialize()
        {
            return State ?? new byte[0];
        }
    }
}
