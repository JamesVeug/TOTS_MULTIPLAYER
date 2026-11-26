using System;
using System.Collections.Generic;
using Photon.Realtime;
using RealtimeService;
using RealtimeService.Scripts;
using RealtimeService.Scripts.PhotonService;
using RealtimeService.Scripts.DirectLayer;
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


            // The bot's own transport, the same kind as this game's: a Photon connection of its own, or on Direct (6.5) a
            // connection to the host's address like any joiner's. Never Steam: a process has one Steam identity.
            GameObject service = new GameObject();
            service.transform.SetParent(go.transform);
            if (Plugin.ActiveTransport == Configs.TransportType.Direct)
            {
                service.name = "DirectService";
                service.AddComponent<DirectService>();
            }
            else
            {
                service.name = "PhotonService";
                service.AddComponent<ConnectionHandler>();
                service.AddComponent<PhotonService>();
                service.AddComponent<PhotonPingServer>();
            }

            p.gameObject.SetActive(true);
            p.RealtimeConfig = RealtimeManager.Instance.RealtimeConfig;
        
            SimulatedPlayers.Add(p);

            return p;
        }
    }
}