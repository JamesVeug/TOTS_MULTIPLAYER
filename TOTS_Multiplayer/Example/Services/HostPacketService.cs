using System;
using System.IO;
using Cysharp.Threading.Tasks;
using RealtimeService.Events;

namespace RealtimeService
{
    public class HostPacketService : ANetworkService
    {
        public override ServiceTypes ServiceType => ServiceTypes.HostPacketService;

        protected override void StartListeningForPackets()
        {
            // Without a pre-send callback the dispatcher drops the packet before it is sent
            OnPreSendPacket<KickPlayerNetworkEvent>(OnPreSendKickPlayer);
            OnReceivedPacket<KickPlayerNetworkEvent>(OnKickPlayer);
        }

        private bool OnPreSendKickPlayer(KickPlayerNetworkEvent kickPlayer)
        {
            if (!m_RealtimeLayer.LocalPlayerIsHost)
            {
                m_RealtimeLayer.LogWarning("KickPlayerNetworkEvent: only the host can kick a player.");
                return false;
            }

            return true;
        }

        private void OnKickPlayer(KickPlayerNetworkEvent kickPlayer)
        {
            if (m_RealtimeLayer.LocalPlayerIsHost)
            {
                // Send it to the kicked player
                m_RealtimeLayer.Log(
                    $"KickPlayerNetworkEvent I am the host trying to kick {kickPlayer.KickedActorNumber}!");
                m_RealtimeLayer.SendCustomPacket(kickPlayer.PacketCode, kickPlayer.Serialize(),
                    kickPlayer.KickedActorNumber);
            }
            else
            {
                // We were told that we are kicked by the host
                m_RealtimeLayer.Log($"KickPlayerNetworkEvent: You have been kicked by the host.");
                m_ConnectionController.LeaveRoom(true).Forget();
            }
        }

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            // Nothing to sync
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            return true; // This service does not use sync packets
        }
    }
}