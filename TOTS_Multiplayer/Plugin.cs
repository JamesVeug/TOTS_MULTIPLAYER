using System;
using System.Collections.Generic;
using BepInEx;
using HarmonyLib;
using Photon.Realtime;
using RealtimeService;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.PhotonService;
using RealtimeService.Scripts.SteamLayer;
using RealtimeService.Scripts.DirectLayer;
using TOTS_ModdingTools;
using TotS;
using TotS.Events;
using UnityEngine;
using Player = TotS.Player;
using PlayerManager = RealtimeService.PlayerManager;
using RoomManager = RealtimeService.RoomManager;

namespace Multiplayer;

[HarmonyPatch]
[BepInPlugin(PLUGIN_GUID, PLUGIN_NAME, PLUGIN_VERSION)]
// The save system is registered through ModdingTools' ModdedSaveManager. Declaring it makes BepInEx load
// ModdingTools first and report a missing dependency by name, instead of a type-load error from a patch.
// The version is the one this mod was built and tested against (6.3): an older ModdingTools is refused by name too.
[BepInDependency(MODDING_TOOLS_GUID, MODDING_TOOLS_MIN_VERSION)]
internal class Plugin : BaseUnityPlugin
{
    private const string MODDING_TOOLS_GUID = "TOTS.ModdingTools";
    private const string MODDING_TOOLS_MIN_VERSION = "0.4.0";

    public const string PLUGIN_GUID = "TOTS.Multiplayer";
    public const string PLUGIN_NAME = "Multiplayer";
    // Generated at build time from <Version> in TOTS_Multiplayer.csproj (BepInEx.PluginInfoProps)
    public const string PLUGIN_VERSION = TOTS_Multiplayer.PluginInfo.PLUGIN_VERSION;
        
    public static Plugin Instance;
    public static PacketDatabase PacketDatabase;

    /// <summary>
    /// The transport the network layer was built with. Fixed for the life of the process: changing the
    /// config entry (the dropdown in the settings menu) takes effect the next time the game starts.
    /// </summary>
    public static Configs.TransportType ActiveTransport { get; private set; }

    /// <summary>A test bot (a second client in this process) can join on Photon and Direct, not on Steam (one Steam identity a process).</summary>
    public static bool TestBotPossible => ActiveTransport != Configs.TransportType.Steam;

    private Harmony harmony;


    private void Awake()
    {
        Instance = this;
        Logger.LogInfo("Loading TOTS Multiplayer...");
        
        Configs.InitializeConfigs(Config);

        // BUG-45: with the multiplayer off the mod takes no part in the game. Its patches are what put it into the game
        // (the player made by its save system, its save block, its buttons, the item ID ranges...), so none is applied: the
        // game loads and saves as without the mod, and keeps the mod's save block as it read it (a block no system claims
        // is written back unchanged). The rest below stays: it is idle offline (NetworkManager does not connect).
        if (Configs.Multiplayer_Active)
        {
            harmony = Harmony.CreateAndPatchAll(typeof(Plugin).Assembly, PLUGIN_GUID);
        }
        else
        {
            Logger.LogInfo("Multiplayer / Active is off: no patch applied, so the game plays as it does without this mod. Turn it on and reopen the game to play together.");
        }

        // Must happen before the NetworkEventDispatcher is added: its Awake builds the NetworkEvents<T> fan-out from this list
        NetworkEventDispatcher.RegisterNetworkEvents(typeof(NetworkEventDispatcher).Assembly);

        // Movement goes 10 times a second per player: its per-packet log lines only with trace logging
        FrequentPackets.Add(PacketCodes.HobbitMove);
        // The host's clock goes every 2 s (G-10): logged by the clock service when it changes, per packet only with trace logging
        FrequentPackets.Add(PacketCodes.Clock);
        // A client repeats its vote every 10 s; the clock service logs when it changes
        FrequentPackets.Add(PacketCodes.ClockVote);
        // The villagers go about 5 times a second while they move (A-02): per-packet log lines only with trace logging
        FrequentPackets.Add(PacketCodes.NpcState);
        // The background villagers and animals too (A-14)
        FrequentPackets.Add(PacketCodes.BackgroundState);
        FrequentPackets.Verbose = () => Configs.Debug_TraceLogging;

        // The game halves of the world actions (G-13): every game registers the same ones
        WorldActionService.RegisterHandler(new ForagePickHandler());
        WorldActionService.RegisterHandler(new StorageMoveHandler());
        WorldActionService.RegisterHandler(new GiftHandler());
        WorldActionService.RegisterHandler(new GardenPlantHandler());
        WorldActionService.RegisterHandler(new GardenWaterHandler());
        WorldActionService.RegisterHandler(new GardenHarvestHandler());
        WorldActionService.RegisterHandler(new GardenDayHandler());
        WorldActionService.RegisterHandler(new DecorTakeHandler());
        WorldActionService.RegisterHandler(new DecorPlaceHandler());
        WorldActionService.RegisterHandler(new DecorStashHandler());
        WorldActionService.RegisterHandler(new ForageRefreshHandler());
        WorldActionService.RegisterHandler(new ShopBuyHandler());
        WorldActionService.RegisterHandler(new ShopRestockHandler());
        WorldActionService.RegisterHandler(new StylingHandler());
        WorldActionService.RegisterHandler(new CookingHandler());
        WorldActionService.RegisterHandler(new FishingSpotsHandler());
        WorldActionService.RegisterHandler(new FishingHandler());
        WorldActionService.RegisterHandler(new UnlockHandler());
        WorldActionService.RegisterHandler(new VillagePointsHandler());
        WorldActionService.RegisterHandler(new FriendshipHandler());
        WorldActionService.RegisterHandler(new NpcTalkHandler());
        WorldActionService.RegisterHandler(new SharedMealHandler());
        WorldActionService.RegisterHandler(new QuestHandler());
        WorldActionService.RegisterHandler(new TaleLetterHandler());
        WorldActionService.RegisterHandler(new PlayerLetterHandler());
        WorldActionService.RegisterHandler(new StoryRecipeHandler());
        WorldActionService.RegisterHandler(new HomeHandler());
        HomeRules.ExemptFromRule(StorageMoveHandler.IsTold);
        WorldActionService.EveryFrame += DecorSync.Tick;
        WorldActionService.EveryFrame += HomeHobbits.Tick;
        WorldActionService.EveryFrame += HomeRules.TickJoin;
        WorldActionService.EveryFrame += HomeDeciders.Tick; // A-18c: a home's decider sends the host its snapshots
        WorldActionService.EveryFrame += CookingSync.Tick;
        WorldActionService.EveryFrame += FishingSync.Tick;
        WorldActionService.EveryFrame += SharedMealSync.Tick;
        WorldActionService.EveryFrame += QuestSync.Tick;
        WorldActionService.EveryFrame += QuestItems.Tick; // A-01: the household's quest items

        CreateRealtimeManager();
        RoomListings.Publish(); // 5.9 part 3: public or private, before the first room is created
        
        gameObject.AddComponent<NetworkManager>();
        gameObject.AddComponent<LocalSimulatedPlayerManager>();
        gameObject.AddComponent<SessionNotice>(); // 4.3a, 4.4: tells the player on screen that the host left or the connection dropped
        gameObject.AddComponent<FriendInvites>(); // F-57: a Steam friend's invite or Join Game, taken wherever the player is
        gameObject.AddComponent<NewGameHosting>(); // 1.12: Host Game's New Game is hosted once the game's opening is over
        gameObject.AddComponent<JoinerWardrobe>(); // 1.12: a player new to the world they joined gets the wardrobe
        HostResync.Init(); // 4.2: a client that misses some of the host's packets reloads the host's world
        HeadlessServer.Init(); // 6.7 spike: batch mode's frame cap, and --multiplayer-host

        GameObject networkMetre = new GameObject("NetworkMetre");
        networkMetre.transform.SetParent(transform);
        networkMetre.AddComponent<NetworkMetre>();

        // 5.4: the chat's log and field, and its speech bubbles over the hobbits
        GameObject chat = new GameObject("Chat");
        chat.transform.SetParent(transform);
        chat.AddComponent<ChatWindow>();
        GameObject chatBubbles = new GameObject("ChatBubbles");
        chatBubbles.transform.SetParent(transform);
        chatBubbles.AddComponent<ChatBubbles>();
        
        TotS.PlayerManager.PlayerChanged += PlayerManagerOnPlayerChanged;
        
        GameEvents<LoadingWorldCompletedEvent>.Listen(OnWorldLoaded);
        if (Configs.Multiplayer_Active)
        {
            GameEvents<TotS.Events.TutorialViewedEvent>.Listen(PlayerProgress.OnTutorialViewed); // A-11: tutorials are each player's
        }
        
        Logger.LogInfo("Loaded TOTS Multiplayer!");
    }

    private void OnWorldLoaded(LoadingWorldCompletedEvent obj)
    {
        Logger.LogInfo($"World loaded");

        // The test bot is a debugging aid for trying multiplayer on one machine. Off unless asked for in the config.
        if (!Configs.Debug_SpawnTestBot)
        {
            return;
        }

        // The bot is a second client in this process with its own connection (Photon, or Direct's to the host's address).
        // It cannot join a Steam room: a process has one Steam identity, and a Steam room needs one per player.
        if (!TestBotPossible)
        {
            Logger.LogWarning($"Not spawning the test bot: it works on the Photon and Direct transports, and this session runs on {ActiveTransport}. " +
                              "Set Multiplayer / Transport to Direct or Photon and restart the game to use it.");
            return;
        }

        // A world can load without a room: New Game, multiplayer turned off, or the network unreachable
        if (!RealtimeManager.Instance.HasJoinedRoom || RealtimeManager.Instance.CurrentRoom == null)
        {
            Logger.LogInfo("Not in a room, so not spawning the test bot");
            return;
        }

        // One bot for the whole session, not one more per world load
        if (LocalSimulatedPlayerManager.Instance.SimulatedPlayers.Count > 0)
        {
            return;
        }

        SimulatedPlayer simulatedPlayer = LocalSimulatedPlayerManager.Instance.Create();
        simulatedPlayer.JoinRoom(RealtimeManager.Instance.CurrentRoom.Name);
    }

    /// <summary>
    /// Called by TOTS_Control, the localhost control server an AI agent drives the game through (a development tool, not part
    /// of this mod), when it is installed. It finds this method by name; the signature uses BCL types only, so this mod
    /// needs no reference to it and nothing calls this without it. The tools are in <see cref="ControlTools"/>.
    /// </summary>
    private void RegisterControlTools(Action<IDictionary<string, object>> addTool) => ControlTools.Register(addTool);

    private void PlayerManagerOnPlayerChanged(Player oldPlayer, Player newPlayer)
    {
        Logger.LogInfo($"TotS.Player changed from {oldPlayer} to {newPlayer}");
        if (Configs.Debug_TraceLogging)
        {
            Logger.LogInfo(Environment.StackTrace);
        }
    }

    private void CreateRealtimeManager()
    {
        GameObject realtimeManager =  new GameObject();
        realtimeManager.name = "RealtimeManager";
        realtimeManager.transform.SetParent(transform);

        // The transport: one child object holding the IRealtimeLayer everything else looks up.
        // Chosen once, here. Nothing above this object knows which one it is talking to.
        ActiveTransport = Configs.Multiplayer_Transport;
        Logger.LogInfo($"Multiplayer transport: {ActiveTransport}");

        GameObject layer = new GameObject();
        layer.transform.SetParent(realtimeManager.transform);
        if (ActiveTransport == Configs.TransportType.Steam)
        {
            layer.name = "SteamService";
            layer.AddComponent<SteamService>();
        }
        else if (ActiveTransport == Configs.TransportType.Direct)
        {
            // 6.5: no service; the host listens on Direct / Port, the others connect to its address
            layer.name = "DirectService";
            layer.AddComponent<DirectService>();
        }
        else
        {
            layer.name = "PhotonService";
            layer.AddComponent<ConnectionHandler>();
            layer.AddComponent<PhotonService>();
            layer.AddComponent<PhotonPingServer>();
        }

        // Depends on IRealtimeLayer
        RealtimeConnectionController connectionController = realtimeManager.AddComponent<RealtimeConnectionController>();
        

        PlayerManager playerManager = realtimeManager.AddComponent<PlayerManager>();
        RoomManager roomManager = realtimeManager.AddComponent<RoomManager>();
        NetworkObjectCollection objectCollection = realtimeManager.AddComponent<NetworkObjectCollection>();
        
        // Depends on IRealtimeLayer, PlayerManager, RoomManager, NetworkObjectCollection
        RealtimeManager manager = realtimeManager.AddComponent<RealtimeManager>();

        RealtimeConfig config = ScriptableObject.CreateInstance<RealtimeConfig>();
        config.AppId = Configs.Photon_AppId;
        config.FixedRegion = Configs.Photon_FixedRegion.Code;
        // A dropped player is kept 60 s (the user, 2026-11-29: 60 s on every transport): Photon keeps their actor that long
        // so they can rejoin, and the others wait that long for a host that dropped. The room with no active player kept as
        // long (Photon removes a room with only inactive players after EmptyRoomTTL, seen 2026-11-29); a host hosting again
        // under the same name meanwhile takes the room left over (PhotonService.CreateRoom)
        config.EmptyRoomTTL = 60;
        config.PlayerTTL = 60;
        config.MaxPlayers = Configs.Photon_MaxPlayers;
        config.Port = Configs.Direct_Port;
        manager.SetRealtimeConfig(config);
        
        
        NetworkEventDispatcher dispatcher = realtimeManager.AddComponent<NetworkEventDispatcher>();
        
        PacketDatabase = ScriptableObject.CreateInstance<PacketDatabase>();
        PacketDatabase.Packets = new PacketDatabase.PacketTypeData[]
        {
            new (PacketCodes.ChatMessage, Authority.Everyone, SequencedType.Host),
            new (PacketCodes.ChatMessagesSynced, Authority.OnlyHost, SequencedType.Host),
            new (PacketCodes.RequestSyncServices, Authority.Everyone, SequencedType.None),
            new (PacketCodes.SnapshotChunk, Authority.OnlyHost, SequencedType.None),
            // Only sent by versions before G-03; a joiner refuses it by name
            new (PacketCodes.ServiceSync, Authority.OnlyHost, SequencedType.None),
            new (PacketCodes.KickPlayer, Authority.OnlyHost, SequencedType.None),
            // Each player sends their own hobbit; unreliable, and a newer one replaces a lost one
            new (PacketCodes.HobbitMove, Authority.Everyone, SequencedType.None),
            // Each player sends their own look (G-08); the host keeps it and passes it on
            new (PacketCodes.PlayerLook, Authority.Everyone, SequencedType.Host),
            // The host's clock (G-10): the whole state each time, with a counter; sent by ClockService itself
            new (PacketCodes.Clock, Authority.OnlyHost, SequencedType.None),
            // Whether a client's game would run the clock (G-10), to the host only; sent by ClockService itself
            new (PacketCodes.ClockVote, Authority.Everyone, SequencedType.None),
            // A client loaded or unloaded an area (G-11), to the host only; sent by AreaClaimService itself, in order on
            // one reliable channel
            new (PacketCodes.ClaimArea, Authority.Everyone, SequencedType.None),
            new (PacketCodes.ReleaseArea, Authority.Everyone, SequencedType.None),
            // The host's area table (G-11): the whole table each time, with a counter; sent by AreaClaimService itself
            new (PacketCodes.AreaTable, Authority.OnlyHost, SequencedType.None),
            // Area state (G-12): a loading client asks the host for an area's copy; the host asks an owner for a snapshot;
            // the copies themselves travel in pieces, host to loader or owner to host. All sent by AreaStateService itself.
            new (PacketCodes.AreaStateRequest, Authority.Everyone, SequencedType.None),
            new (PacketCodes.AreaStateChunk, Authority.Everyone, SequencedType.None),
            new (PacketCodes.AreaSnapshotRequest, Authority.OnlyHost, SequencedType.None),
            // World actions (G-13): a request goes to the host, which decides it or passes it on to the area's owner (sent
            // by WorldActionService itself); a result is Host-sequenced, so a joiner replays those its snapshot lacks (an
            // owner's goes through the host); a refusal goes back to the requester through the host
            new (PacketCodes.WorldActionRequest, Authority.Everyone, SequencedType.None),
            new (PacketCodes.WorldActionResult, Authority.Everyone, SequencedType.Host),
            new (PacketCodes.WorldActionRefused, Authority.Everyone, SequencedType.None),
            // A client's own inventories and money (G-14), to the host only, at every change: the whole state with a counter;
            // sent by PlayerInventoryService itself
            new (PacketCodes.PlayerInventory, Authority.Everyone, SequencedType.None),
            // The shared night (G-19): a client waits in bed or got up (to the host only), and the host starts the night for
            // everyone with one wake-up date and time. Both sent by ClockService itself
            new (PacketCodes.NightReady, Authority.Everyone, SequencedType.None),
            new (PacketCodes.NightStart, Authority.OnlyHost, SequencedType.None),
            // The host's save (G-20): it asks each client for its inventory before writing, and each answers once it has
            // sent it. Both sent by PlayerInventoryService itself
            new (PacketCodes.SaveCollect, Authority.OnlyHost, SequencedType.None),
            new (PacketCodes.SaveCollected, Authority.Everyone, SequencedType.None),
            // The villagers as their driver runs them (A-02): the host's to everyone, a talking client's to the host, which
            // passes them on. Unreliable, unsequenced, several villagers to a packet; sent by NpcService itself
            new (PacketCodes.NpcState, Authority.Everyone, SequencedType.None),
            // What a player's game plays (A-09): each player sends their own as a cutscene starts and ends; the host passes it on
            new (PacketCodes.CutsceneState, Authority.Everyone, SequencedType.Host),
            // The host refuses a joiner whose mod or game build differs (4.9); sent by SyncPacketService itself
            new (PacketCodes.JoinRefused, Authority.OnlyHost, SequencedType.None),
            // The background villagers and animals as the host runs them (A-14), to everyone. Unreliable, unsequenced, several
            // to a packet; sent by BackgroundService itself
            new (PacketCodes.BackgroundState, Authority.OnlyHost, SequencedType.None),
        };
        dispatcher.PacketDatabase = PacketDatabase;
        
        HostPacketService hostPacketService = realtimeManager.AddComponent<HostPacketService>();
        MessagingPacketService messagingPacketService = realtimeManager.AddComponent<MessagingPacketService>();
        SaveGameManagerService saveGameManagerService = realtimeManager.AddComponent<SaveGameManagerService>();
        SyncPacketService syncPacketService = realtimeManager.AddComponent<SyncPacketService>();
        HobbitMovementService hobbitMovementService = realtimeManager.AddComponent<HobbitMovementService>();
        PlayerLookService playerLookService = realtimeManager.AddComponent<PlayerLookService>();
        ItemIdService itemIdService = realtimeManager.AddComponent<ItemIdService>();
        ClockService clockService = realtimeManager.AddComponent<ClockService>();
        AreaClaimService areaClaimService = realtimeManager.AddComponent<AreaClaimService>();
        AreaStateService areaStateService = realtimeManager.AddComponent<AreaStateService>();
        WorldActionService worldActionService = realtimeManager.AddComponent<WorldActionService>();
        PlayerInventoryService playerInventoryService = realtimeManager.AddComponent<PlayerInventoryService>();
        NpcService npcService = realtimeManager.AddComponent<NpcService>();
        CutsceneService cutsceneService = realtimeManager.AddComponent<CutsceneService>();
        BackgroundService backgroundService = realtimeManager.AddComponent<BackgroundService>();
    }
}