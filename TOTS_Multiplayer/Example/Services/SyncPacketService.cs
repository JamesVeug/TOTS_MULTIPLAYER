using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Cysharp.Threading.Tasks;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using RealtimeService.Events;
using UnityEngine;

namespace RealtimeService
{
    public class SyncPacketService : ANetworkService
    {
        public override ServiceTypes ServiceType => ServiceTypes.SyncPacketService;

        protected override void StartListeningForPackets()
        {
            OnPreSendPacket<RequestSyncNetworkEvent>(OnPreSendRequestSyncPacket);
            OnReceivedPacket<RequestSyncNetworkEvent>(OnRequestSyncPacket);
            OnPreSendPacket<ServiceSyncNetworkEvent>(OnPreSendSyncNetworkEvent);
            OnReceivedPacket<ServiceSyncNetworkEvent>(OnServiceSyncPacket);
        }

        private void OnServiceSyncPacket(ServiceSyncNetworkEvent obj)
        {
            foreach (ANetworkService service in m_NetworkDispatcher.Services)
            {
                if (service.ServiceType == obj.ServiceType)
                {
                    // If the service is using sync packets then we need to send the sync packet to the host
                    if (service.SyncUsingPacket(obj))
                    {
                        service.SetSynced();
                    }

                    return;
                }
            }

            LogError($"No service found for sync packet of type: {obj.ServiceType}");
        }

        private bool OnPreSendSyncNetworkEvent(ServiceSyncNetworkEvent arg)
        {
            return true;
        }

        private bool OnPreSendRequestSyncPacket(RequestSyncNetworkEvent arg)
        {
            return true;
        }

        private void OnRequestSyncPacket(RequestSyncNetworkEvent obj)
        {
            if (obj.Packet.Receiver.IsHost)
            {
                Log($"I am the host and received a sync request from {obj.Packet.OriginalSender.Name}");
                SendSyncToPlayer(obj).Forget();
                // m_NetworkDispatcher.SendSyncToClientToPlayer(obj.Packet.OriginalSender);
            }
            else
            {
                Log($"I am a client and received a sync request from {obj.Packet.OriginalSender.Name}");
                // We are a client, we don't need to do anything here
                // The host will send us the sync data
            }
        }

        private async UniTask SendSyncToPlayer(RequestSyncNetworkEvent obj)
        {
            await UniTask.Delay(1000); // Simulate some delay for sync processing
            int actorID = obj.Packet.OriginalSender.ActorID;
            foreach (ANetworkService service in m_NetworkDispatcher.Services)
            {
                await service.PrepareSyncPacketData();

                using (var memoryStream = new MemoryStream())
                {
                    using (var writer = new BinaryWriter(memoryStream, Encoding.UTF8, true))
                    {
                        writer.Write((byte)service.ServiceType);

                        writer.Write((byte)m_NextSequenceID.Count);
                        foreach (KeyValuePair<int, byte> pair in m_NextSequenceID)
                        {
                            writer.Write((byte)pair.Key);
                            writer.Write(pair.Value);
                        }


                        service.GetSyncPacketData(writer);

                        byte[] array = memoryStream.ToArray();
                        m_RealtimeLayer.SendCustomPacket(PacketCodes.ServiceSync, array, actorID);
                    }
                }
            }
        }

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            // do nothing
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            // do nothing
            return true;
        }

        public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(Room, roomChangeType);
            if (roomChangeType == RoomChangeType.Joined)
            {
                if (!m_RealtimeLayer.LocalPlayerIsHost)
                {
                    Log($"I joined the room. Requesting sync.");
                    SyncAsync().Forget();
                }
            }
        }

        private async UniTask SyncAsync()
        {
            await UniTask.WaitForSeconds(5);

            int actorID = m_RealtimeLayer.GetHostPlayer().ActorID;
            byte[] data = Array.Empty<byte>();
            m_RealtimeLayer.SendCustomPacket(PacketCodes.RequestSyncServices, data, actorID);
        }
    }
}