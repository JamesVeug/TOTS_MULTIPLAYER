using System;
using System.Collections.Generic;
using Photon.Realtime;
using RealtimeService;
using RealtimeService.Scripts;
using RealtimeService.Scripts.PhotonService;
using UnityEngine;

namespace Multiplayer
{
    public class LocalSimulatedPlayerManager : MonoBehaviour
    {
        public static LocalSimulatedPlayerManager Instance;
        
        public List<SimulatedPlayer> SimulatedPlayers = new List<SimulatedPlayer>();

        private void Awake()
        {
            Instance = this;
        }

        public SimulatedPlayer Create()
        {
            GameObject go = new GameObject("SimulatedPlayer");
            go.transform.SetParent(RealtimeManager.Instance.transform);
            go.gameObject.SetActive(false);

            SimulatedPlayer p = go.AddComponent<SimulatedPlayer>();
            p.RealtimeConfig = RealtimeManager.Instance.RealtimeConfig;
        
            SimulatedNetworkEventDispatcher dispatcher = go.AddComponent<SimulatedNetworkEventDispatcher>();
            dispatcher.PacketDatabase = Plugin.PacketDatabase;
        
            SimulatedRealtimeConnectionController controller = go.AddComponent<SimulatedRealtimeConnectionController>();
            SimulatedRoomManager roomManager = go.AddComponent<SimulatedRoomManager>();
            SimulatedPlayerManager playerManager = go.AddComponent<SimulatedPlayerManager>();
            HostPacketService hostPacketService = go.AddComponent<HostPacketService>();
            SimulatedMessagingPacketService messagingPacketService = go.AddComponent<SimulatedMessagingPacketService>();
            SyncPacketService syncPacketService = go.AddComponent<SyncPacketService>();
            SimulatedSaveGameManagerService simulatedSaveGameManagerService = go.AddComponent<SimulatedSaveGameManagerService>();
            SimulatedHobbitMovementService hobbitMovementService = go.AddComponent<SimulatedHobbitMovementService>();
            SimulatedPlayerLookService playerLookService = go.AddComponent<SimulatedPlayerLookService>();
            SimulatedItemIdService itemIdService = go.AddComponent<SimulatedItemIdService>();
            SimulatedClockService clockService = go.AddComponent<SimulatedClockService>();
            SimulatedAreaClaimService areaClaimService = go.AddComponent<SimulatedAreaClaimService>();
            SimulatedAreaStateService areaStateService = go.AddComponent<SimulatedAreaStateService>();
            SimulatedWorldActionService worldActionService = go.AddComponent<SimulatedWorldActionService>();
            SimulatedPlayerInventoryService playerInventoryService = go.AddComponent<SimulatedPlayerInventoryService>();
            SimulatedNpcService npcService = go.AddComponent<SimulatedNpcService>();
            SimulatedCutsceneService cutsceneService = go.AddComponent<SimulatedCutsceneService>();
            SimulatedBackgroundService backgroundService = go.AddComponent<SimulatedBackgroundService>();


            GameObject service = new GameObject("PhotonService");
            service.transform.SetParent(go.transform);
            ConnectionHandler handler = service.AddComponent<ConnectionHandler>();
            PhotonService photonService = service.AddComponent<PhotonService>();
            PhotonPingServer ping = service.AddComponent<PhotonPingServer>();

            p.gameObject.SetActive(true);
            p.RealtimeConfig = RealtimeManager.Instance.RealtimeConfig;
        
            SimulatedPlayers.Add(p);

            return p;
        }
    }
}