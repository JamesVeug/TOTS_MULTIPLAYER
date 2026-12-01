using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scripts;
using RealtimeService.Scripts.DirectLayer;
using TotS;
using UnityEngine;
using Object = UnityEngine.Object;
using Room = RealtimeService.Room;

namespace Multiplayer;

/// <summary>
/// Tools for TOTS_Control, the localhost control server through which an AI agent drives the game (a development tool
/// in the TOTS_MCP repository, not part of this mod). TOTS_Control finds <c>Plugin.RegisterControlTools</c> by name and
/// calls it once at startup; it serves each tool at <c>/mods/multiplayer/{name}</c> and the agent sees it as
/// <c>multiplayer_{name}</c>. Nothing here references TOTS_Control: without it this class is never used.
/// <para>
/// Handlers run on Unity's main thread. They take the arguments as a JSON object and return JSON. An
/// <see cref="ArgumentException"/> becomes a 400 for the agent, an <see cref="InvalidOperationException"/> a 409.
/// Every handler answers within <see cref="MaxWaitSeconds"/>: TOTS_Control gives a request 30 seconds.
/// </para>
/// </summary>
internal static partial class ControlTools
{
    private const float DefaultWaitSeconds = 20f;
    private const float MaxWaitSeconds = 25f;

    private const string PointSchema = "{\"type\": \"object\", \"properties\": {\"x\": {\"type\": \"number\"}, \"y\": {\"type\": \"number\", " +
                                       "\"description\": \"Default: this game's hobbit's height (0 when relative).\"}, \"z\": {\"type\": \"number\"}}, \"required\": [\"x\", \"z\"]}";

    private const string TimeoutProperty = "\"timeout\": {\"type\": \"number\", \"description\": \"Seconds to wait for the network (default 20, max 25). On a timeout the attempt carries on; poll multiplayer_status.\"}";

    public static void Register(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "status",
            "The Multiplayer mod's state: transport (Photon or Steam), connection, the room (name, players, whether this player hosts), " +
            "every player in it with their user and actor ids, the join handshake (sync: phase, timings, parked packets), the test bots, " +
            "the remote hobbits in the world, the shared clock (G-10: who runs it, votes, corrections, refused changes), the area table (G-11: for every area the host or a client has loaded, " +
            "who decides it, its owner and replicas, and the host's decision log), world actions (G-13: picks asked of an area's authority, granted or refused, and the round's log), and the config (room name, player name, max players).",
            (Func<string, string>)Status, null, readOnly: true);

        Add(addTool, "host",
            "Host a room now, from inside a world loaded without one. Other players join it by its name. Since 1.12 the main menu's own Continue, " +
            "New Game and Load Game load offline; the Host Game menu (multiplayer_menu {open: true, host: true}, or save_load {host: true}) hosts as " +
            "it loads, so this is for a world already loaded. Refused in the main menu unless force: there is no world to share yet.",
            (Func<string, Task<string>>)Host,
            "{\"type\": \"object\", \"properties\": {" +
            "\"room\": {\"type\": \"string\", \"description\": \"Room name (default: the config's room name, see multiplayer_status). Rooms are unlisted: the name is how others find it.\"}, " +
            "\"force\": {\"type\": \"boolean\", \"description\": \"Host even when no world is loaded.\"}, " +
            TimeoutProperty + "}}");

        Add(addTool, "join",
            "Join another player's room by name, as the main menu's Multiplayer button does: from the main menu, then the host's world is sent " +
            "over and loads in place of any save (the mod waits up to 120 s for it, then leaves the room). Answers once the room is joined; " +
            "poll game_status for the load. Refused inside a world unless force.",
            (Func<string, Task<string>>)Join,
            "{\"type\": \"object\", \"properties\": {" +
            "\"room\": {\"type\": \"string\", \"description\": \"Room name (default: the config's room name).\"}, " +
            "\"force\": {\"type\": \"boolean\", \"description\": \"Join even though a world is loaded (the host's world replaces it).\"}, " +
            TimeoutProperty + "}}");

        Add(addTool, "leave",
            "Leave the room. The world stays loaded; the other players' hobbits go. Hosting again: multiplayer_host.",
            (Func<string, Task<string>>)Leave,
            "{\"type\": \"object\", \"properties\": {" + TimeoutProperty + ", " +
            "\"at\": {\"type\": \"number\", \"description\": \"Test aid: leave at this Unix time in milliseconds (UTC), at most 15 s ahead, e.g. right after a gift was asked for (G-21).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Test aid: seconds from now to leave (when at is not given).\"}}}");

        Add(addTool, "test_notice",
            "TEST AID (4.3a, 4.4): the messages a player is shown when the session changes. queue: as if it had happened (kind: " +
            "hostLeft, gaveUp, hostGaveUp, roomOpenAgain; it shows once the player is free in the world, as the real one does); dismiss: " +
            "close the one showing as its OK button does; offline / menu / exit: press a client's prompt's Save and play offline, Save " +
            "and quit to menu or Save and exit game (each the game's manual save first); save: the host's prompt's Save; banner / " +
            "hideBanner: the 'Connection lost. Reconnecting...' banner. Answers the notices' state (also in multiplayer_status notices).",
            (Func<string, string>)TestNotice,
            "{\"type\": \"object\", \"properties\": {" +
            "\"action\": {\"type\": \"string\", \"enum\": [\"queue\", \"dismiss\", \"offline\", \"menu\", \"exit\", \"save\", \"banner\", \"hideBanner\"], \"description\": \"What to do (default: only report).\"}, " +
            "\"kind\": {\"type\": \"string\", \"enum\": [\"hostLeft\", \"gaveUp\", \"hostGaveUp\", \"roomOpenAgain\"], \"description\": \"For queue (default hostLeft).\"}}}");

        Add(addTool, "test_drop",
            "TEST AID (4.4, Photon and Direct): drop this game's connection as a network failure would. On Photon every packet of the " +
            "connection is lost (Photon's SimulateConnectionLoss), so Photon times the client out (about 10 s); on Direct a client's socket " +
            "closes without a word, so the host times it out (10 s) and this game notices after the same time. Then the automatic recovery " +
            "starts; every connect or join fails until 'seconds' have passed from now, as with no network. The status's 'recovery' shows how it goes.",
            (Func<string, string>)TestDrop,
            "{\"type\": \"object\", \"properties\": {" +
            "\"seconds\": {\"type\": \"number\", \"description\": \"How long the network stays away, from now (0-300; the drop itself takes about 10 s to be noticed).\"}, " +
            "\"noticeSeconds\": {\"type\": \"number\", \"description\": \"Direct only: when this game notices its drop (0-60; default the 10 s timeout). Less lets it come back before the host has noticed, as after a socket error.\"}}, " +
            "\"required\": [\"seconds\"]}");

        Add(addTool, "test_build",
            "TEST AID (4.9): this game claims another build of the mod (modBuild: any text) for the join check, so a join between two " +
            "copies of one install is refused as one between different builds would be; hostCheck false makes this game, as host, let " +
            "any joiner through (the joiner's own check of the host's snapshot then runs); plugin makes this game claim one more mod " +
            "(\"GUID@version\"), as a player with another mod installed would (a mod difference refuses the join too, the user, 2026-11-22). " +
            "reset: the real build, no extra mod and the check on. Answers " +
            "this game's identity; the status's sync shows build, hostBuild, joinsRefused and lastRefusal.",
            (Func<string, string>)TestBuild,
            "{\"type\": \"object\", \"properties\": {" +
            "\"modBuild\": {\"type\": \"string\", \"description\": \"The mod build to claim.\"}, " +
            "\"plugin\": {\"type\": \"string\", \"description\": \"One more mod to claim, as GUID@version (empty: none).\"}, " +
            "\"hostCheck\": {\"type\": \"boolean\", \"description\": \"As host, refuse a joiner of another build (default true).\"}, " +
            "\"reset\": {\"type\": \"boolean\", \"description\": \"The real build again and the host's check on.\"}}}");

        Add(addTool, "test_resync",
            "TEST AID (4.2): a client's reload of the host's world after a gap in the host's packets. mode 'gap' (default): the next " +
            "Host-sequenced packet from the host for 'service' (default WorldActionService) is taken as one after a lost packet, which " +
            "starts the reload as a real gap would (the next world action anyone does, a chat message does not count); 'now': start the " +
            "reload at once. On a client in a room; the status's 'resync' shows how it goes.",
            (Func<string, string>)TestResync,
            "{\"type\": \"object\", \"properties\": {" +
            "\"mode\": {\"type\": \"string\", \"enum\": [\"gap\", \"now\"], \"description\": \"gap (default) or now.\"}, " +
            "\"service\": {\"type\": \"string\", \"description\": \"For gap: the service whose next packet from the host looks like a gap (default WorldActionService; also PlayerLookService, CutsceneService).\"}}}");

        Add(addTool, "configure",
            "Change the mod's settings (saved in its config file, as the Mods tab of the game's settings does): the room name that hosting and " +
            "the Multiplayer button use, this player's name (sent to the room at once when connected), the most players a new room takes, " +
            "the save whose hobbit this player looks like in someone else's world, the room's password (5.9 part 2: the one a hosted room asks for " +
            "and the one offered when joining; \"\" for none), and (test aid) whether the host loads the world around remote hobbits.",
            (Func<string, string>)Configure,
            "{\"type\": \"object\", \"properties\": {" +
            "\"roomName\": {\"type\": \"string\", \"description\": \"Photon / Room Name. Does not rename a room already hosted.\"}, " +
            "\"playerName\": {\"type\": \"string\", \"description\": \"Photon / Player Name.\"}, " +
            "\"roomPassword\": {\"type\": \"string\", \"description\": \"Photon / Room Password (\\\"\\\" = none). Read at each join: a host " +
            "checks the next joiner against it, a joiner offers it at its next join.\"}, " +
            "\"publicRoom\": {\"type\": \"boolean\", \"description\": \"Photon / Public Room (5.9 part 3): hosted rooms listed in the room list; a room hosted now changes at once.\"}, " +
            "\"everyoneToBed\": {\"type\": \"boolean\", \"description\": \"Photon / Everyone Goes To Bed (A-13): in a room this game hosts, the day ends when every player is in bed (true) or when the host goes to bed (false); a room hosted now changes at once.\"}, " +
            "\"everyoneMayChangeNewHomes\": {\"type\": \"boolean\", \"description\": \"Multiplayer / Everyone May Change New Homes (A-18d): the host's default on who may change a home made from now on (true: everyone, false: only its owner).\"}, " +
            "\"region\": {\"type\": \"string\", \"description\": \"Photon / Region by name or code (5.9 part 3): the connection moves there now when in no room, else once out of it.\"}, " +
            "\"networkMetre\": {\"type\": \"string\", \"enum\": [\"Off\", \"On\", \"Full\"], \"description\": \"Multiplayer / Network Metre (5.10): what the top-right panel shows (every mode the ping); applies at once. multiplayer_status metre reads it back.\"}, " +
            "\"maxPlayers\": {\"type\": \"integer\", \"description\": \"Photon / Max Players (2-10), for rooms created from now on.\"}, " +
            "\"appearanceSave\": {\"type\": \"string\", \"description\": \"Multiplayer / Appearance Save (G-08): the save (its name in " +
            "list_saves, without .tots) whose hobbit this player looks like when joining someone else's world; empty = the save Continue " +
            "would load. Read at each join. Refused if no such save can be read (empty is always taken).\"}, " +
            "\"hostStreamsForRemoteHobbits\": {\"type\": \"boolean\", \"description\": \"TEST AID, Debug / Host Streams For Remote Hobbits (default true): " +
            "when hosting, load the world around other players' hobbits. false makes areas the host has not loaded, for testing their rules. " +
            "Applies to hobbits created from now on (a player joining, a bot spawned).\"}}}");

        Add(addTool, "chat",
            "Read or send chat in the room (the mod's chat service). Without send: this player's chat " +
            "history, oldest first, the join handshake's state, the chat window (5.4: the field, the log as shown, whether the game's " +
            "input is cut off) and the speech bubbles (over which hobbit, shown or why not, time left). With send: sends the text " +
            "(as the chat field does, without the typing; test_chat_keys types it). With count > 1 it sends '<send> 1' to " +
            "'<send> <count>', the first at once and then one every interval seconds in the background, and answers at once. " +
            "Refused while this player is still joining (its world has not loaded yet).",
            (Func<string, string>)Chat,
            "{\"type\": \"object\", \"properties\": {" +
            "\"send\": {\"type\": \"string\", \"description\": \"Text to send. Text starting with ! is a chat command (!name <new name>).\"}, " +
            "\"count\": {\"type\": \"integer\", \"description\": \"Send a numbered series of this many messages (1-200, default 1).\"}, " +
            "\"interval\": {\"type\": \"number\", \"description\": \"Seconds between the messages of a series (0.05-60, default 1).\"}, " +
            "\"last\": {\"type\": \"integer\", \"description\": \"Return only the last this many messages of the history (default: all).\"}}}");

        Add(addTool, "bot_spawn",
            "TEST AID: add a simulated second player (a bot with its own connection, in this game process) and have it join the room. " +
            "The host then makes a hobbit for it. Photon and Direct transports (on Direct it connects to the room's address), not Steam. " +
            "Answers once the bot has joined.",
            (Func<string, Task<string>>)BotSpawn,
            "{\"type\": \"object\", \"properties\": {" +
            "\"room\": {\"type\": \"string\", \"description\": \"Room to join (default: the room this player is in).\"}, " +
            TimeoutProperty + "}}");

        Add(addTool, "bot_move",
            "TEST AID: make test bots walk, so this game sees a moving remote hobbit without a second game (H-02). A bot sends the " +
            "movement packets a player's game sends (G-05), from where its hobbit is. points = walk through them in order (one far " +
            "point: straight there); circle = walk round a centre (default: this game's hobbit, radius 10 m); warp = a point to jump " +
            "to at once (the others show the hobbit there without sliding); stop = stand still. A standing bot still sends its place " +
            "once a second, as a player's game does. Heights follow the ground where its navigation mesh is loaded. Answers at once; " +
            "multiplayer_status shows each bot's movement and this game's remoteHobbits.",
            (Func<string, string>)BotMove,
            "{\"type\": \"object\", \"properties\": {" +
            "\"name\": {\"type\": \"string\", \"description\": \"The bot, e.g. Bot_1 (default: every bot).\"}, " +
            "\"points\": {\"type\": \"array\", \"items\": " + PointSchema + ", \"description\": \"Walk through these points in order, " +
            "from where the bot is, then stand (1-1000 points).\"}, " +
            "\"circle\": {\"type\": \"object\", \"properties\": {" +
            "\"center\": " + PointSchema + ", " +
            "\"radius\": {\"type\": \"number\", \"description\": \"Metres (0.5-1000, default 10).\"}, " +
            "\"laps\": {\"type\": \"number\", \"description\": \"Laps to walk, then stand (default 0: until stopped).\"}, " +
            "\"clockwise\": {\"type\": \"boolean\", \"description\": \"Clockwise seen from above (default false).\"}}, " +
            "\"description\": \"Walk to the nearest point of a circle, then round it. Centre default: this game's hobbit, where it is now.\"}, " +
            "\"warp\": {\"description\": \"A point {x, y, z}: jump there at once and stand. Or true with points or circle: jump to the start " +
            "instead of walking to it.\"}, " +
            "\"stop\": {\"type\": \"boolean\", \"description\": \"Stand still where the bot is.\"}, " +
            "\"speed\": {\"type\": \"number\", \"description\": \"Metres a second along the path (0.1-100, default 3: the game's walking speed).\"}, " +
            "\"loop\": {\"type\": \"boolean\", \"description\": \"With points: after the last, walk back to the first and round again until stopped.\"}, " +
            "\"relative\": {\"type\": \"boolean\", \"description\": \"The points, the circle's centre and the warp point are offsets from this " +
            "game's hobbit (y default 0).\"}, " +
            "\"ground\": {\"type\": \"boolean\", \"description\": \"Follow the ground's height where its navigation mesh is loaded (default true); " +
            "elsewhere the path's own height.\"}}}");

        Add(addTool, "test_snapshot_fault",
            "TEST AID, on the host: spoil the join snapshots this game sends, to check that a joiner fails cleanly (leaves the room, loads " +
            "no world). drop = one piece is never sent (the joiner sees the gap at the next piece); delay = the host waits before sending " +
            "one piece and the rest (the joiner gives up after 15 s without a piece). Applies to the next snapshot only unless count says " +
            "otherwise; kept in memory, never in the config. Without mode: shows the current setting.",
            (Func<string, string>)TestSnapshotFault,
            "{\"type\": \"object\", \"properties\": {" +
            "\"mode\": {\"type\": \"string\", \"enum\": [\"off\", \"drop\", \"delay\"], \"description\": \"What to do to one piece (off: nothing).\"}, " +
            "\"piece\": {\"type\": \"integer\", \"description\": \"The piece, from 1 (default: the middle one; past the last = the last).\"}, " +
            "\"delaySeconds\": {\"type\": \"number\", \"description\": \"For delay: how long to hold the piece back (0-300, default 30).\"}, " +
            "\"count\": {\"type\": \"integer\", \"description\": \"How many snapshots to spoil (default 1; 0 = every one until mode off).\"}}}");

        Add(addTool, "test_remote_hobbit",
            "TEST AID: look inside the remote hobbits (every other player's hobbit in this game), and switch their components on or off " +
            "to find what a remote hobbit should run (G-05, G-07). Lists each hobbit's components (on the hobbit and its children) with " +
            "whether they are on, its art (where the character model is) and its renderers, and the same for the local hobbit to compare. " +
            "With component and enabled: sets every component of that type name on every remote hobbit first. In memory only.",
            (Func<string, string>)TestRemoteHobbit,
            "{\"type\": \"object\", \"properties\": {" +
            "\"component\": {\"type\": \"string\", \"description\": \"A component type name, e.g. PlayerMovement, NavMeshAgent, Animator.\"}, " +
            "\"enabled\": {\"type\": \"boolean\", \"description\": \"Switch it on (true) or off (false).\"}, " +
            "\"components\": {\"type\": \"boolean\", \"description\": \"List the components (default true).\"}}}");

        Add(addTool, "bot_remove",
            "TEST AID: take test bots out: each leaves the room, disconnects and is deleted. Its hobbit goes with it.",
            (Func<string, Task<string>>)BotRemove,
            "{\"type\": \"object\", \"properties\": {" +
            "\"name\": {\"type\": \"string\", \"description\": \"The bot's name, e.g. Bot_1 (default: every bot).\"}}}");

        RegisterInspection(addTool);
        RegisterItems(addTool);
        RegisterAreas(addTool);
        RegisterWorldActions(addTool);
        RegisterNight(addTool);
        RegisterSaves(addTool);
        RegisterCutscenes(addTool);
        RegisterLooks(addTool);
        RegisterEmotes(addTool);
        RegisterMap(addTool);
        RegisterChat(addTool);
        RegisterBackground(addTool);
        RegisterMenu(addTool);
        RegisterPlayers(addTool);
        RegisterFriends(addTool);
        RegisterUiTree(addTool);
        RegisterHomes(addTool);
        RegisterLetters(addTool);
        RegisterDelay(addTool);
    }

    private static void Add(Action<IDictionary<string, object>> addTool, string name, string description, Delegate handler, string inputSchema, bool readOnly = false)
    {
        addTool(new Dictionary<string, object>
        {
            ["name"] = name,
            ["description"] = description,
            ["handler"] = handler,
            ["inputSchema"] = inputSchema,
            ["readOnly"] = readOnly,
        });
    }

    // ---- status ----

    private static string Status(string _) => Json(Report());

    private static object Report()
    {
        RealtimeManager manager = RealtimeManager.Instance;
        IRealtimeLayer layer = manager != null ? manager.Layer : null;
        bool inRoom = manager != null && manager.HasJoinedRoom;
        Room room = inRoom ? manager.CurrentRoom : null;
        List<SimulatedPlayer> bots = LocalSimulatedPlayerManager.Instance != null ? LocalSimulatedPlayerManager.Instance.SimulatedPlayers : new List<SimulatedPlayer>();
        HashSet<string> botUserIds = new HashSet<string>(bots.Select(b => Safe(() => b.RealtimeLayer.GetLocalPlayer()?.UserID)).Where(id => id != null));
        IPlayer local = Safe(() => layer?.GetLocalPlayer());

        return new
        {
            version = Plugin.PLUGIN_VERSION,
            active = Configs.Multiplayer_Active,
            activeAfterRestart = Configs.Multiplayer_ActiveAfterRestart != Configs.Multiplayer_Active ? Configs.Multiplayer_ActiveAfterRestart : (bool?)null, // BUG-45: Active is read at start
            transport = Plugin.ActiveTransport.ToString(),
            // The config names another transport: it takes over at the next game start
            transportAfterRestart = Configs.Multiplayer_Transport != Plugin.ActiveTransport ? Configs.Multiplayer_Transport.ToString() : null,
            region = Plugin.ActiveTransport == Configs.TransportType.Photon ? Configs.Photon_FixedRegion.DisplayName : null,
            connection = manager == null ? null : new
            {
                state = manager.Connection.CurrentState.ToString(),
                connected = manager.Connection.IsConnected,
            },
            world = WorldState(),
            joining = FrontEndMainMenuPagePatches.IsJoining,
            inRoom,
            room = room == null ? null : new
            {
                name = room.Name,
                playerCount = room.PlayerCount,
                maxPlayers = room.MaxPlayers,
                isOpen = room.IsOpen,
                isVisible = RoomListings.Browser?.CurrentRoomListed ?? room.IsVisible, // live: 5.9 part 3 changes it in a room
                localIsHost = layer != null && layer.LocalPlayerIsHost,
            },
            localPlayer = local == null ? null : new
            {
                name = local.Name,
                userId = local.UserID,
                actorId = local.ActorID,
                isHost = local.IsHost,
            },
            sync = SyncReport(),
            players = !inRoom || RealtimeService.PlayerManager.Instance == null
                ? new List<object>()
                : RealtimeService.PlayerManager.Instance.Players.Select(p => (object)new
                {
                    name = p.Name,
                    userId = p.UserID,
                    actorId = p.ActorID,
                    isHost = p.IsHost,
                    isLocal = p.IsLocal,
                    isActive = p.IsActive,
                    ping = p.Ping,
                    bot = p.UserID != null && botUserIds.Contains(p.UserID),
                }).ToList(),
            bots = bots.Where(b => b != null).Select(b => new
            {
                name = b.PlayerName,
                userId = Safe(() => b.RealtimeLayer.GetLocalPlayer()?.UserID),
                state = b.Connection.CurrentState.ToString(),
                connected = b.RealtimeLayer.IsConnected,
                room = b.RealtimeLayer.HasJoinedRoom ? b.RealtimeLayer.CurrentRoom?.Name : null,
                // Movement packets the bot received, by whose hobbit they move (it moves no hobbits here)
                hobbitMovesReceived = Safe(() => b.GetComponent<HobbitMovementService>()?.ReceivedByOwner),
                // Its own hobbit's path and the packets it sends for it (multiplayer_bot_move, H-02); null until told to move
                movement = Safe(() => BotMovementReport(b.GetComponent<SimulatedHobbitMovementService>())),
            }).ToList(),
            remoteHobbits = RemoteHobbits(),
            movement = MovementReport(),
            look = Safe(LookReport),
            // Item IDs per player (G-09): the slot this game makes new item IDs in, and the slot table
            itemIds = Safe(ItemIdReport),
            // The shared clock (G-10): role, the host's rule and votes, a client's corrections and refused changes
            clock = Safe(ClockReport),
            // The shared night (G-19): waiting in bed, who waits (host), the night's plan and how it went here
            night = Safe(NightReport),
            // Saving in a room (G-20): a client's refused saves; the host's collection before it writes, items from hands written
            saves = Safe(SavesReport),
            // The host leaving (4.3a) and drops (4.4): rooms that ended under this client, the message pending / shown, the banner, the log
            notices = Safe(SessionNotice.Report),
            // Host Game's New Game, hosted once the game's opening is over (1.12): waiting, hosted, given up, and why
            newGame = Safe(NewGameHosting.Report),
            // A joiner new to the world gets the game's wardrobe once free (1.12): waiting, open, closed, given up, and why
            joinerWardrobe = Safe(JoinerWardrobe.Report),
            // The network metre (5.10): its mode, whether it shows, its text, this game's ping as the transport measures it
            metre = Safe(NetworkMetre.Report),
            // The headless server spike (6.7): batch mode, a GPU device or none, the frame cap, --multiplayer-host's outcome
            headless = Safe(() => new
            {
                batchMode = HeadlessServer.BatchMode,
                // E-15.1: whether the game keeps updating while its window is not focused, and whether it has focus now
                runInBackground = Application.runInBackground,
                focused = Application.isFocused,
                noGraphics = HeadlessServer.NoGraphics,
                graphicsDevice = SystemInfo.graphicsDeviceType.ToString(),
                targetFrameRate = Application.targetFrameRate,
                vSyncCount = QualitySettings.vSyncCount,
                hostOnLoad = HeadlessServer.HostOnLoad,
                hosted = HeadlessServer.Hosted,
                lastHostOutcome = HeadlessServer.LastHostOutcome,
                // 6.9: server mode (--multiplayer-server), its saves, admins, the owner's record, and on a client whether the host is one
                server = HeadlessServer.Report(),
            }),
            // Recovery after a dropped connection (4.4): how the last one went, a test drop's outage left
            recovery = Safe(RecoveryReport),
            // A client's reload of the host's world after a gap in the host's packets (4.2)
            resync = Safe(HostResync.Status),
            // Who decides each area (G-11): the host's table of areas the host or a client has loaded, owners, replicas, the decision log
            areas = Safe(AreaReport),
            // World actions (G-13): requests to an area's authority, results, refusals, freezes; foraging's counts and the round's log
            worldActions = Safe(WorldActionReport),
            // Each player's own inventories and money (G-14): this game's own; on the host every other player's mirror
            inventories = Safe(InventoryReport),
            config = new
            {
                roomName = Configs.Photon_RoomName,
                playerName = Configs.Photon_PlayerName,
                // The user ID Photon connects with (Steam uses the Steam ID instead)
                playerId = Configs.Multiplayer_PlayerId,
                maxPlayers = Configs.Photon_MaxPlayers,
                appearanceSave = Configs.Multiplayer_AppearanceSave,
                hostStreamsForRemoteHobbits = Configs.Debug_HostStreamsForRemoteHobbits,
                spawnTestBotOnLoad = Configs.Debug_SpawnTestBot,
            },
        };
    }

    private static string TestNotice(string argsJson)
    {
        JObject args = Args(argsJson);
        string action = Str(args, "action");
        string kindName = Str(args, "kind") ?? "hostLeft";
        if (!Enum.TryParse(kindName, true, out SessionNotice.Kind kind))
        {
            throw new ArgumentException("kind: hostLeft, gaveUp, hostGaveUp or roomOpenAgain");
        }

        bool done = action switch
        {
            null => true,
            "queue" => SessionNotice.TestQueue(kind),
            "dismiss" => SessionNotice.Dismiss(),
            "offline" => SessionNotice.Answer(SessionNotice.Choice.PlayOffline),
            "menu" => SessionNotice.Answer(SessionNotice.Choice.QuitToMenu),
            "exit" => SessionNotice.Answer(SessionNotice.Choice.ExitGame),
            "save" => SessionNotice.Answer(SessionNotice.Choice.Save),
            "banner" => SessionNotice.TestBanner(true),
            "hideBanner" => SessionNotice.TestBanner(false),
            _ => throw new ArgumentException("action: queue, dismiss, offline, menu, exit, save, banner or hideBanner"),
        };
        return Json(new { action, kind = action == "queue" ? kind.ToString() : null, done, notices = SessionNotice.Report() });
    }

    private static string TestBuild(string argsJson)
    {
        JObject args = Args(argsJson);
        if (Bool(args, "reset"))
        {
            Multiplayer.BuildIdentity.TestSetModBuild(null);
            Multiplayer.BuildIdentity.TestSetExtraPlugin(null);
            Multiplayer.BuildIdentity.HostCheckEnabled = true;
        }
        else
        {
            if (Str(args, "modBuild") is string build)
            {
                Multiplayer.BuildIdentity.TestSetModBuild(build);
            }

            if (args["plugin"] != null)
            {
                Multiplayer.BuildIdentity.TestSetExtraPlugin(Str(args, "plugin"));
            }

            if (args["hostCheck"]?.Type == JTokenType.Boolean)
            {
                Multiplayer.BuildIdentity.HostCheckEnabled = (bool)args["hostCheck"];
            }
        }

        Debug.Log($"[BuildIdentity] Test aid (4.9): this game is now {Multiplayer.BuildIdentity.Local}; host check {(Multiplayer.BuildIdentity.HostCheckEnabled ? "on" : "off")}.");
        return Json(new { build = Multiplayer.BuildIdentity.Local.Report(), hostCheck = Multiplayer.BuildIdentity.HostCheckEnabled });
    }

    private static string TestResync(string argsJson)
    {
        JObject args = Args(argsJson);
        string mode = Str(args, "mode") ?? "gap";
        RealtimeManager manager = RealtimeManager.Instance ?? throw new InvalidOperationException("no RealtimeManager");
        if (mode == "now")
        {
            string refusal = HostResync.Request("the test aid");
            return Json(new { started = refusal == null, refusal, resync = HostResync.Status() });
        }

        if (mode != "gap")
        {
            throw new ArgumentException("'mode' is 'gap' or 'now'");
        }

        string name = Str(args, "service") ?? nameof(RealtimeService.WorldActionService);
        RealtimeService.ANetworkService service = manager.GetComponents<RealtimeService.ANetworkService>()
            .FirstOrDefault(s => string.Equals(s.GetType().Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"no service named '{name}'");
        service.TestLoseNextFromHost();
        return Json(new { armed = service.GetType().Name, note = "the next Host-sequenced packet from the host for this service looks like one after a lost packet", resync = HostResync.Status() });
    }

    private static string TestDrop(string argsJson)
    {
        JObject args = Args(argsJson);
        double seconds = Number(args, "seconds") ?? throw new ArgumentException("give 'seconds' (0-300)");
        if (seconds < 0 || seconds > 300)
        {
            throw new ArgumentException("'seconds' must be 0-300");
        }

        RealtimeManager manager = RealtimeManager.Instance ?? throw new InvalidOperationException("no RealtimeManager");
        RealtimeService.Scripts.PhotonService.PhotonService photon = manager.GetComponentInChildren<RealtimeService.Scripts.PhotonService.PhotonService>();
        if (photon != null)
        {
            bool dropped = photon.SimulateDrop((float)seconds);
            return Json(new
            {
                dropped,
                note = dropped ? "every packet is lost now; Photon notices in about 10 s and the recovery starts (status recovery)" : "not connected: only the outage is set (connects fail until it ends)",
                outageSecondsLeft = Math.Round(photon.SimulatedOutageSecondsLeft, 1),
                recovery = RecoveryReport(),
            });
        }

        DirectService direct = manager.GetComponentInChildren<DirectService>();
        if (direct != null)
        {
            double? notice = Number(args, "noticeSeconds");
            if (notice != null && (notice < 0 || notice > 60))
            {
                throw new ArgumentException("'noticeSeconds' must be 0-60");
            }

            bool dropped = direct.SimulateDrop((float)seconds, notice != null ? (float)notice.Value : -1f);
            return Json(new
            {
                dropped,
                note = dropped ? "the connection's socket closed without a word: the host times this player out in about 10 s, this game notices then and the recovery starts (status recovery)"
                    : "no client in a room: only the outage is set (joins get no answer until it ends)",
                outageSecondsLeft = Math.Round(direct.SimulatedOutageSecondsLeft, 1),
                recovery = RecoveryReport(),
            });
        }

        throw new InvalidOperationException($"the drop test aid needs the Photon or Direct transport (this session runs on {Plugin.ActiveTransport})");
    }

    private static object RecoveryReport()
    {
        RealtimeConnectionController connection = RealtimeManager.Instance != null ? RealtimeManager.Instance.Connection : null;
        if (connection == null)
        {
            return null;
        }

        RealtimeService.Scripts.PhotonService.PhotonService photon = RealtimeManager.Instance.GetComponentInChildren<RealtimeService.Scripts.PhotonService.PhotonService>();
        DirectService direct = RealtimeManager.Instance.GetComponentInChildren<DirectService>();
        return new
        {
            recovering = connection.IsRecovering,
            last = connection.LastRecovery.ToString(),
            inRoom = connection.RecoveryInRoom,
            hosted = connection.RecoveryHosted,
            tries = connection.RecoveryTries,
            lastError = connection.RecoveryLastError,
            startedUtc = connection.RecoveryStartedUtc == default ? null : connection.RecoveryStartedUtc.ToString("HH:mm:ss.fff"),
            endedUtc = connection.RecoveryEndedUtc == default ? null : connection.RecoveryEndedUtc.ToString("HH:mm:ss.fff"),
            seconds = connection.RecoveryStartedUtc == default ? 0 :
                Math.Round(((connection.IsRecovering ? DateTime.UtcNow : connection.RecoveryEndedUtc) - connection.RecoveryStartedUtc).TotalSeconds, 1),
            windowSeconds = RealtimeConnectionController.RecoveryWindowSeconds,
            rejoiningAsClient = connection.RejoiningAsClient,
            roomName = connection.RoomName,
            previousRoomName = connection.PreviousRoomName,
            simulatedOutageSecondsLeft = photon != null ? Math.Round(photon.SimulatedOutageSecondsLeft, 1) : direct != null ? Math.Round(direct.SimulatedOutageSecondsLeft, 1) : 0,
        };
    }

    /// <summary>The join handshake (SyncPacketService) and each service's state.</summary>
    private static object SyncReport()
    {
        RealtimeManager manager = RealtimeManager.Instance;
        SyncPacketService sync = manager != null ? manager.GetComponent<SyncPacketService>() : null;
        if (sync == null)
        {
            return null;
        }

        ANetworkService[] services = manager.GetComponents<ANetworkService>();
        SnapshotTransfer.Receiver transfer = sync.Transfer;
        return new
        {
            phase = sync.Phase.ToString(),
            failReason = sync.FailReason,
            // BUG-96: joins given up because the host's world never started to arrive (120 s after asking)
            worldNeverCame = sync.WorldNeverCame,
            // 4.9: this game's build, the host's (a joiner, from the snapshot), joins refused, other plugins not shared
            build = Multiplayer.BuildIdentity.Local.Report(),
            hostBuild = sync.HostBuild?.Report(),
            joinsRefused = sync.JoinsRefused,
            lastRefusal = sync.LastRefusal,
            refusalKind = sync.RefusalKind.ToString(),
            // 5.9 part 2: this game's room password (set or not; a host checks joiners against it) and the joins it refused for it
            password = new
            {
                set = RoomPassword.IsSet,
                refusedMissing = RoomPassword.RefusedMissing,
                refusedWrong = RoomPassword.RefusedWrong,
            },
            pluginDifferences = sync.PluginDifferences,
            // The snapshot's pieces as they arrive (a joiner; null before the first piece)
            transfer = transfer == null || !transfer.Started ? null : new
            {
                id = transfer.TransferID,
                pieces = transfer.Received,
                pieceCount = transfer.Count,
                bytes = transfer.ReceivedBytes,
                packedBytes = transfer.PackedLength,
                rawBytes = transfer.RawLength,
                compressed = transfer.Compressed,
                percent = transfer.PackedLength <= 0 ? 100 : (int)((long)transfer.ReceivedBytes * 100 / transfer.PackedLength),
                complete = transfer.Complete,
                seconds = Seconds(sync.FirstChunkAt, sync.LastChunkAt),
            },
            // On the host: a test fault waiting for the next snapshot (multiplayer_test_snapshot_fault)
            testFault = SnapshotTransfer.Fault.Mode == SnapshotTransfer.FaultMode.None ? null : FaultReport(),
            // Seconds from joining the room to asking the host for the snapshot, and so on
            requestAfterJoinSeconds = Seconds(sync.JoinedAt, sync.RequestedAt),
            snapshotAfterRequestSeconds = Seconds(sync.RequestedAt, sync.SnapshotAt),
            syncedAfterJoinSeconds = Seconds(sync.JoinedAt, sync.SyncedAt),
            parked = services.Sum(s => s.ParkedCount),
            replayed = sync.Replayed,
            alreadyApplied = sync.AlreadyApplied,
            services = services.Select(s => new { service = s.ServiceType.ToString(), synced = s.IsSynced, parked = s.ParkedCount }).ToList(),
        };
    }

    private static double? Seconds(float from, float to) => from < 0 || to < 0 ? null : Math.Round(to - from, 3);

    private static List<object> RemoteHobbits()
    {
        List<object> hobbits = new List<object>();
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        if (players == null)
        {
            return hobbits;
        }

        foreach (NetworkPlayerData data in players.AllPlayerData)
        {
            if (data?.Player == null || data.Player.GetComponent<RemotePlayer>() == null)
            {
                continue;
            }

            Transform hobbit = data.Player.transform;
            RemoteHobbitMotion motion = data.Player.GetComponent<RemoteHobbitMotion>();
            RemoteHobbitStreaming streaming = data.Player.GetComponent<RemotePlayer>().Streaming;
            double now = Time.realtimeSinceStartupAsDouble;
            hobbits.Add(new
            {
                name = data.Player.gameObject.name,
                userId = data.UserID,
                active = data.Player.gameObject.activeInHierarchy,
                // Where the hobbit is shown now (its root transform, as player_info reports a local hobbit)
                position = Vector(hobbit.position),
                rotationY = Math.Round(hobbit.eulerAngles.y, 1),
                // Whether this game loads the areas around the hobbit (G-06: on the host yes, on a client no), and how
                // many of the game's streaming zones count it now
                streaming = streaming == null ? null : new
                {
                    streams = streaming.Streams,
                    zonesInside = streaming.ZonesInside,
                },
                // Its owner's movement packets (G-05)
                motion = motion == null ? null : new
                {
                    packets = motion.Packets,
                    // Seconds since the last packet arrived (null: none yet). Over 1 s: the owner stopped sending.
                    lastPacketAgeSeconds = motion.LastPacketAt > 0 ? Math.Round(now - motion.LastPacketAt, 3) : (double?)null,
                    // What the owner sent last
                    latestPosition = Vector(motion.LatestPosition),
                    latestRotationY = Math.Round(motion.LatestYaw, 1),
                    latestSpeed = Math.Round(motion.LatestVelocity.magnitude, 2),
                    // Owner's seconds buffered beyond the moment shown; negative while carried on past the newest packet
                    bufferedSeconds = Math.Round(motion.Buffered, 3),
                    extrapolating = motion.Extrapolating,
                    interpolationDelaySeconds = RemoteHobbitMotion.InterpolationDelay,
                    warps = motion.Warps,
                    lastWarpAgeSeconds = motion.LastWarpAt > 0 ? Math.Round(now - motion.LastWarpAt, 3) : (double?)null,
                    late = motion.Late,
                },
                // Its owner's animation state as shown now, and what the hobbit's animator does with it (G-07)
                animation = AnimationReport(data.Player),
                // The look it was dressed in, and what its avatar wears now (G-08). The same hashes as the owner's
                // look.localHobbit.wearing mean the same look.
                look = Safe(() => RemoteLookReport(data.Player.GetComponent<RemotePlayer>())),
                nameTag = Safe(() => NameTagReport(data.Player.GetComponent<RemotePlayer>()?.NameTag)),
            });
        }

        return hobbits;
    }

    // ---- look and name tags (G-08) ----

    /// <summary>This game's look, where it came from, and the looks it has of the others.</summary>
    private static object LookReport()
    {
        PlayerLookService service = PlayerLookService.Local;
        TotS.Player local = TotS.PlayerManager.TryGetActivePlayer(out TotS.Player hobbit) ? hobbit : null;
        return new
        {
            appearanceSave = Configs.Multiplayer_AppearanceSave,
            // What this game's own hobbit wears now
            localHobbit = local == null ? null : new
            {
                hobbitName = Safe(() => TotS.PlayerManager.Instance.PlayerName?.ToString()),
                wearing = Safe(() => LookSummary(PlayerLook.FromHobbit(local, TotS.PlayerManager.Instance.PlayerName, "hobbit"))),
            },
            // The look taken from this player's own save when it last joined someone else's world (null: not since the game started)
            joinerLook = LookSummary(PlayerManager_Patches.JoinerLook),
            joinerLookError = PlayerManager_Patches.JoinerLookError,
            // The wardrobe's slots against what this game's hobbit wears (BUG-60): opening the wardrobe puts the slots on the hobbit
            wardrobeSlots = Safe(CharacterCustomisationManager_Patches.SlotsReport),
            sent = service?.Sent ?? 0,
            lastSent = LookSummary(service?.LastSent),
            lastSentAgoSeconds = service == null || service.LastSentAt < 0 ? (double?)null : Math.Round(Time.realtimeSinceStartup - service.LastSentAt, 1),
            received = service?.Received ?? 0,
            // Every other player's look as their owner sent it (a joiner has them from the host's snapshot first)
            known = service == null ? null : service.Looks.Select(pair => (object)new { userId = pair.Key, look = LookSummary(pair.Value) }).ToList(),
            // Where name tags are drawn: the screen, the main camera, and every screen-space canvas by draw order
            screen = new { width = Screen.width, height = Screen.height },
            mainCamera = Camera.main == null ? null : new
            {
                name = Camera.main.name,
                pixelRect = Camera.main.pixelRect.ToString(),
                targetTexture = Camera.main.targetTexture != null ? Camera.main.targetTexture.name : null,
                orthographic = Camera.main.orthographic,
                fieldOfView = Math.Round(Camera.main.fieldOfView, 1),
            },
            canvases = Object.FindObjectsOfType<Canvas>().Where(c => c.isRootCanvas && c.renderMode != RenderMode.WorldSpace)
                .OrderBy(c => c.sortingOrder)
                .Select(c => $"{c.name} ({c.renderMode}, order {c.sortingOrder}, layer {c.sortingLayerName}, {(c.isActiveAndEnabled ? "on" : "off")})").ToList(),
        };
    }

    private static object RemoteLookReport(RemotePlayer remote)
    {
        if (remote == null)
        {
            return null;
        }

        TotS.Player hobbit = remote.GetComponent<TotS.Player>();
        return new
        {
            // null: never dressed, so it has the prefab's default look (red hair, brown dress)
            dressedIn = LookSummary(remote.Look),
            dressedAgoSeconds = remote.LookAppliedAt < 0 ? (double?)null : Math.Round(Time.realtimeSinceStartup - remote.LookAppliedAt, 1),
            wearing = hobbit == null ? null : Safe(() => LookSummary(PlayerLook.FromHobbit(hobbit, null, "hobbit"))),
        };
    }

    private static object NameTagReport(RemoteHobbitNameTag tag)
    {
        if (tag == null)
        {
            return null;
        }

        return new
        {
            text = tag.Text,
            visible = tag.Visible,
            hiddenBecause = tag.HiddenBecause,
            // Pixels from the bottom left of the screen where the name sits, when visible
            screen = tag.Visible ? new { x = Math.Round(tag.ScreenPosition.x), y = Math.Round(tag.ScreenPosition.y) } : null,
            heightMetres = Math.Round(tag.Height, 2),
            label = tag.Describe(),
        };
    }

    /// <summary>A look without its recipes: where it came from, the hobbit's name, and a short hash of each recipe to compare.</summary>
    private static object LookSummary(PlayerLook look)
    {
        if (look == null)
        {
            return null;
        }

        return new
        {
            source = look.Source,
            hobbitName = look.HobbitNameText,
            personality = look.Personality,
            dna = RecipeHash(look.DNA),
            wardrobe = RecipeHash(look.Wardrobe),
            color = RecipeHash(look.Color),
            chars = (look.DNA?.Length ?? 0) + (look.Wardrobe?.Length ?? 0) + (look.Color?.Length ?? 0),
        };
    }

    /// <summary>FNV-1a of a recipe as 8 hex digits ("" for none).</summary>
    private static string RecipeHash(string recipe)
    {
        if (string.IsNullOrEmpty(recipe))
        {
            return "";
        }

        uint hash = 2166136261;
        foreach (char c in recipe)
        {
            hash = (hash ^ c) * 16777619;
        }

        return hash.ToString("x8");
    }

    private static object Vector(Vector3 v) => new { x = Math.Round(v.x, 3), y = Math.Round(v.y, 3), z = Math.Round(v.z, 3) };

    // ---- animation (G-07) ----

    /// <summary>A remote hobbit's animation: the owner's state shown now, and what its animator plays.</summary>
    private static object AnimationReport(TotS.Player hobbit)
    {
        RemoteHobbitAnimation animation = hobbit.GetComponent<RemoteHobbitAnimation>();
        if (animation == null)
        {
            return null;
        }

        return new
        {
            state = StateReport(animation.State),
            // The speed given to the animator (the owner's, at the moment shown)
            speed = Math.Round(animation.Speed, 2),
            toolShown = animation.ToolShown,
            genericsStarted = animation.GenericsStarted,
            // A-15: emotes started here, and what the animator plays now
            emotesStarted = animation.EmotesStarted,
            emotePlaying = animation.EmotePlaying,
            // A-06: the owner's cooking animator parameters set here, and triggers fired
            parametersApplied = animation.ParametersApplied,
            triggersFired = animation.TriggersFired,
            // A-07: the fisher's cross-fades played (or skipped: a state the animator lacks) and the rod's own animator values
            crossFadesPlayed = animation.CrossFadesPlayed,
            crossFadesSkipped = animation.CrossFadesSkipped,
            toolParametersApplied = animation.ToolParametersApplied,
            animator = AnimatorReport(hobbit, false),
        };
    }

    private static object StateReport(HobbitAnimationState state)
    {
        return new
        {
            moveMode = state.MoveMode.ToString(),
            desiredSpeed = Math.Round(state.DesiredVelocity.magnitude, 2),
            hold = AnimationName(state.HoldAnim),
            use = AnimationName(state.UseAnim),
            tool = state.Tool == 0 ? null : (HobbitAnimationState.FindToolType(state.Tool)?.name ?? state.Tool.ToString("x8")),
            toolBlend = state.ToolBlendParameter == 0 ? (double?)null : Math.Round(state.ToolBlend, 2),
            pouring = state.Pouring,
            generic = !state.HasGeneric ? null : new
            {
                number = state.GenericNumber,
                start = AnimationName(state.GenericStartState),
                layer = state.GenericLayer,
                canMove = state.GenericCanMove,
            },
            parameters = state.HasParameters ? state.Parameters.Select(p => $"{p.Kind} {AnimationName(p.Hash)}={p.Value}").ToList() : null,
            emote = !state.HasEmote ? null : new
            {
                number = state.EmoteNumber,
                name = HobbitAnimationState.FindEmote(state.Emote, null)?.name ?? state.Emote.ToString("x8"),
                canMove = state.EmoteCanMove,
            },
        };
    }

    /// <summary>
    /// What a hobbit's animator plays: the CharacterAnimator's inputs, the Animator's parameters and, per layer with
    /// any weight, the clips playing. With <paramref name="allLayers"/>, every layer.
    /// </summary>
    private static object AnimatorReport(TotS.Player hobbit, bool allLayers)
    {
        CharacterAnimator characterAnimator = hobbit.PlayerHub != null ? hobbit.PlayerHub.Animator : null;
        Animator animator = characterAnimator != null ? characterAnimator.Animator : null;
        if (animator == null || !animator.isInitialized)
        {
            return null;
        }

        return new
        {
            activated = characterAnimator.m_activated,
            locomotion = characterAnimator.m_LocomotionState.ToString(),
            hold = AnimationName(characterAnimator.m_HoldAnim),
            use = AnimationName(characterAnimator.m_UseAnim),
            generic = characterAnimator.m_GenericAnimations.Count,
            canMove = characterAnimator.CanMove,
            parameters = new
            {
                groundVelocity = Math.Round(animator.GetFloat("GroundVelocity"), 2),
                desiredVelocity = Math.Round(animator.GetFloat("DesiredVelocity"), 2),
                velocityDirection = Math.Round(animator.GetFloat("VelocityDirection"), 1),
                slopeX = Math.Round(animator.GetFloat("SlopeX"), 1),
                slopeZ = Math.Round(animator.GetFloat("SlopeZ"), 1),
                locomotionState = animator.GetInteger("LocomotionState"),
                use = animator.GetBool("Use"),
                toolActive = Math.Round(animator.GetFloat("ToolActive"), 2),
            },
            layers = Enumerable.Range(0, animator.layerCount)
                .Where(i => allLayers || i == 0 || animator.GetLayerWeight(i) > 0.01f)
                .Select(i =>
                {
                    AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(i);
                    return new
                    {
                        index = i,
                        name = animator.GetLayerName(i),
                        weight = Math.Round(animator.GetLayerWeight(i), 2),
                        state = AnimationName(info.shortNameHash),
                        time = Math.Round(info.normalizedTime, 2),
                        inTransition = animator.IsInTransition(i),
                        clips = animator.GetCurrentAnimatorClipInfo(i).Where(c => c.clip != null && c.weight > 0.01f)
                            .Select(c => c.clip.name + (c.weight < 0.99f ? " (" + c.weight.ToString("0.##") + ")" : "")).ToList(),
                    };
                }).ToList(),
        };
    }

    private static Dictionary<int, string> s_AnimationNames;

    /// <summary>The name of an animator state or animation hash, where the game's configs name it; else the number. Null for 0.</summary>
    private static string AnimationName(int hash)
    {
        if (hash == 0)
        {
            return null;
        }

        if (s_AnimationNames == null)
        {
            s_AnimationNames = new Dictionary<int, string>();
            void Add(string name)
            {
                if (!string.IsNullOrEmpty(name))
                {
                    s_AnimationNames[Animator.StringToHash(name)] = name;
                }
            }

            foreach (string name in new[] { "Idle", "Locomotion", "Skip", "Strafe", "HoldUnequip" })
            {
                Add(name);
            }

            if (TotS.PlayerManager.TryGetActivePlayer(out TotS.Player local) && local.PlayerHub != null && local.PlayerHub.Animator != null &&
                local.PlayerHub.Animator.m_Config != null)
            {
                CharacterAnimatorConfig config = local.PlayerHub.Animator.m_Config;
                foreach (CharacterAnimatorConfig.HoldAnimConfig hold in config.HoldAnims ?? Enumerable.Empty<CharacterAnimatorConfig.HoldAnimConfig>())
                {
                    Add(hold.Name);
                    Add(hold.EquipStateName);
                    Add(hold.UnequipStateName);
                }

                foreach (CharacterAnimatorConfig.AnimOverrideConfig over in config.AnimOverrides ?? Enumerable.Empty<CharacterAnimatorConfig.AnimOverrideConfig>())
                {
                    Add(over.Name);
                    Add(over.StartStateName);
                }
            }

            if (Singleton<TotS.Items.ItemManager>.Exists)
            {
                foreach (TotS.Items.ItemType toolType in Singleton<TotS.Items.ItemManager>.Instance.FindItemsWithAspect<ToolAspect>())
                {
                    ToolAspect aspect = toolType.GetAspect<ToolAspect>();
                    Tool tool = aspect != null && aspect.m_ToolPrefab != null ? aspect.m_ToolPrefab.GetComponentInChildren<Tool>(true) : null;
                    if (tool != null)
                    {
                        Add(tool.m_HoldAnimationName);
                        Add(tool.m_UseAnimationName);
                        Add(tool.m_FailedUseAnimationName);
                        Add(tool.m_AnimationActionsStateName);
                    }
                }
            }
        }

        return s_AnimationNames.TryGetValue(hash, out string found) ? found : hash.ToString();
    }

    /// <summary>The local hobbit's movement packets (HobbitMovementService, G-05).</summary>
    private static object MovementReport()
    {
        HobbitMovementService service = HobbitMovementService.Local;
        if (service == null)
        {
            return null;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        return new
        {
            sent = service.Sent,
            lastSentAgeSeconds = service.LastSentAt > 0 ? Math.Round(now - service.LastSentAt, 3) : (double?)null,
            received = service.Received,
            receivedByOwner = service.ReceivedByOwner,
            relayed = service.Relayed,
            withoutHobbit = service.WithoutHobbit,
            droppedWhileJoining = service.DroppedUntilSynced,
            warps = service.Warps,
            // The local hobbit's animation state as sent last (G-07)
            animation = StateReport(service.SentAnimation),
            // This game's clock, the one its packets carry (seconds since it started)
            clockSeconds = Math.Round(now, 3),
        };
    }

    // ---- room ----

    private static async Task<string> Host(string argsJson)
    {
        JObject args = Args(argsJson);
        RealtimeManager manager = Network();
        if (manager.HasJoinedRoom)
        {
            throw new InvalidOperationException($"already in room '{manager.CurrentRoom?.Name}': multiplayer_leave first");
        }

        if (FrontEndMainMenuPagePatches.IsJoining)
        {
            throw new InvalidOperationException("a join is in progress");
        }

        if (WorldState() != nameof(TotsSystemGameStates.RunningState.InWorld) && !Bool(args, "force"))
        {
            throw new InvalidOperationException($"no world is loaded ({WorldState()}). Load a save first: the Host Game menu or save_load {{host: true}} host a room " +
                                                "as the save loads; this tool is for a world loaded without one (menu_load_save). {force: true} hosts anyway");
        }

        if (NetworkPlayerSaveDataManager.HostingBlocked is string blocked)
        {
            throw new InvalidOperationException($"this world cannot be hosted (BUG-97): {blocked}");
        }

        string roomName = RoomName(args);
        (bool done, Result result) = await WithTimeout(manager.Connection.CreateRoom(roomName, allowRetrying: false), Wait(args));
        if (!done)
        {
            return Pending($"still creating room '{roomName}'");
        }

        if (!result.Successful)
        {
            throw new InvalidOperationException($"couldn't create room '{roomName}': {result.ErrorCode}: {result.Message}");
        }

        Debug.Log($"Control tool: hosting room '{manager.CurrentRoom?.Name}'");
        return Json(new { hosted = manager.CurrentRoom?.Name, status = Report() });
    }

    private static async Task<string> Join(string argsJson)
    {
        JObject args = Args(argsJson);
        RealtimeManager manager = Network();
        if (manager.HasJoinedRoom)
        {
            throw new InvalidOperationException($"already in room '{manager.CurrentRoom?.Name}': multiplayer_leave first");
        }

        if (FrontEndMainMenuPagePatches.IsJoining)
        {
            throw new InvalidOperationException("a join is already in progress");
        }

        if (WorldState() != nameof(TotsSystemGameStates.RunningState.FrontEnd) && !Bool(args, "force"))
        {
            throw new InvalidOperationException($"joining loads the host's world in place of this one ({WorldState()}): go to the main menu first, or {{force: true}}");
        }

        string roomName = RoomName(args);
        (bool done, Result result) = await WithTimeout(FrontEndMainMenuPagePatches.JoinRoom(roomName), Wait(args));
        if (!done)
        {
            return Pending($"still joining room '{roomName}'");
        }

        if (!result.Successful)
        {
            throw new InvalidOperationException($"couldn't join room '{roomName}': {result.ErrorCode}: {result.Message}. The host must have a save loaded and use the same " +
                                                "transport and room name" + (Plugin.ActiveTransport == Configs.TransportType.Photon ? ", and the same region" : ""));
        }

        return Json(new
        {
            joined = manager.CurrentRoom?.Name,
            note = "waiting for the host's world, which loads when it arrives (the mod gives up and leaves after 120 s); poll game_status",
            status = Report(),
        });
    }

    private static async Task<string> Leave(string argsJson)
    {
        JObject args = Args(argsJson);
        RealtimeManager manager = Network();
        if (!manager.HasJoinedRoom)
        {
            throw new InvalidOperationException("not in a room");
        }

        string roomName = manager.CurrentRoom?.Name;
        long firesAt = FiresAt(args, 15);
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= firesAt);
        long leftAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!manager.HasJoinedRoom)
        {
            throw new InvalidOperationException("not in a room any more");
        }

        (bool done, Result result) = await WithTimeout(manager.Connection.LeaveRoom(), Wait(args));
        if (!done)
        {
            return Pending($"still leaving room '{roomName}'");
        }

        if (!result.Successful)
        {
            throw new InvalidOperationException($"couldn't leave room '{roomName}': {result.ErrorCode}: {result.Message}");
        }

        Debug.Log($"Control tool: left room '{roomName}'");
        return Json(new { left = roomName, leftAtMs = leftAt, status = Report() });
    }

    // ---- chat ----

    private static string Chat(string argsJson)
    {
        JObject args = Args(argsJson);
        RealtimeManager manager = Network();
        MessagingPacketService chat = manager.GetComponent<MessagingPacketService>() ?? throw new InvalidOperationException("the chat service is missing");
        string text = Str(args, "send");
        int count = Int(args, "count") ?? 1;
        double interval = Number(args, "interval") ?? 1;
        int? last = Int(args, "last");
        if (last is < 0)
        {
            throw new ArgumentException("'last' cannot be negative");
        }

        object sending = null;
        if (text != null)
        {
            if (text.Trim().Length == 0)
            {
                throw new ArgumentException("'send' cannot be empty");
            }

            if (count < 1 || count > 200)
            {
                throw new ArgumentException("'count' must be 1-200");
            }

            if (interval < 0.05 || interval > 60)
            {
                throw new ArgumentException("'interval' must be 0.05-60 seconds");
            }

            if (!manager.HasJoinedRoom)
            {
                throw new InvalidOperationException("not in a room");
            }

            if (!chat.IsSynced)
            {
                throw new InvalidOperationException("still joining: chat can be sent once this player's world has loaded (multiplayer_status sync.phase)");
            }

            if (count == 1)
            {
                MessageNetworkEvent.Broadcast(text);
                sending = new { sent = text };
            }
            else
            {
                SendChatSeries(chat, text, count, (float)interval).Forget();
                sending = new { series = count, first = $"{text} 1", last = $"{text} {count}", intervalSeconds = interval };
            }
        }

        IReadOnlyList<MessagingPacketService.Message> history = chat.History;
        int skip = last == null ? 0 : Math.Max(0, history.Count - last.Value);
        return Json(new
        {
            sending,
            sync = SyncReport(),
            count = history.Count,
            history = history.Skip(skip).Select((m, i) => new
            {
                index = skip + i + 1,
                from = m.Sender?.Name ?? m.SenderName,
                userId = m.Sender?.UserID ?? m.SenderUserID,
                shownAs = m.IsCommand ? null : ChatWindow.SenderLabel(m.SenderUserID, m.SenderName),
                text = m.MessageText,
                live = m.Live,
                command = m.IsCommand,
            }).ToList(),
            window = Safe(ChatWindow.Report),
            bubbles = Safe(ChatBubbles.Report),
        });
    }

    private static async UniTaskVoid SendChatSeries(MessagingPacketService chat, string text, int count, float interval)
    {
        try
        {
            for (int i = 1; i <= count; i++)
            {
                RealtimeManager manager = RealtimeManager.Instance;
                if (chat == null || manager == null || !manager.HasJoinedRoom || !chat.IsSynced)
                {
                    Debug.LogWarning($"Control tool: chat series '{text}' stopped after {i - 1} of {count}: not in a room, or not synced");
                    return;
                }

                MessageNetworkEvent.Broadcast($"{text} {i}");
                Debug.Log($"Control tool: chat series sent '{text} {i}' ({i}/{count})");
                if (i < count)
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(interval), ignoreTimeScale: true);
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    private static string Configure(string argsJson)
    {
        JObject args = Args(argsJson);
        string roomName = Str(args, "roomName")?.Trim();
        string playerName = Str(args, "playerName")?.Trim();
        int? maxPlayers = Int(args, "maxPlayers");
        bool? hostStreams = args.Value<bool?>("hostStreamsForRemoteHobbits");
        string appearanceSave = args["appearanceSave"]?.Type == JTokenType.String ? ((string)args["appearanceSave"]).Trim() : null;
        string roomPassword = args["roomPassword"]?.Type == JTokenType.String ? ((string)args["roomPassword"]).Trim() : null;
        bool? publicRoom = args.Value<bool?>("publicRoom");
        bool? everyoneToBed = args.Value<bool?>("everyoneToBed");
        bool? newHomes = args.Value<bool?>("everyoneMayChangeNewHomes");
        string region = Str(args, "region")?.Trim();
        string metre = Str(args, "networkMetre")?.Trim();
        if (roomName == null && playerName == null && maxPlayers == null && hostStreams == null && appearanceSave == null && roomPassword == null
            && publicRoom == null && everyoneToBed == null && newHomes == null && region == null && metre == null)
        {
            throw new ArgumentException("give roomName, playerName, maxPlayers, appearanceSave, roomPassword, publicRoom, everyoneToBed, everyoneMayChangeNewHomes, region, networkMetre and/or hostStreamsForRemoteHobbits");
        }

        Configs.MetreMode? metreMode = null;
        if (metre != null)
        {
            if (!Enum.TryParse(metre, true, out Configs.MetreMode parsed))
            {
                throw new ArgumentException("networkMetre: Off, On or Full");
            }

            metreMode = parsed;
        }

        Configs.PhotonRegion regionChosen = null;
        if (region != null)
        {
            regionChosen = Configs.PhotonRegions.FirstOrDefault(r => string.Equals(r.DisplayName, region, StringComparison.OrdinalIgnoreCase)
                || string.Equals(r.Code, region, StringComparison.OrdinalIgnoreCase));
            if (regionChosen == null)
            {
                throw new ArgumentException($"region: one of {string.Join(", ", Configs.PhotonRegions.Select(r => r.DisplayName))}");
            }
        }

        PlayerLook appearanceLook = null;
        if (!string.IsNullOrEmpty(appearanceSave))
        {
            // Read now, so that a wrong name is refused here instead of found at the next join
            appearanceLook = PlayerLook.ReadFromSave(appearanceSave, out string lookError);
            if (appearanceLook == null)
            {
                throw new ArgumentException("appearanceSave: " + lookError);
            }
        }

        if (roomName != null && roomName.Length == 0 || playerName != null && playerName.Length == 0)
        {
            throw new ArgumentException("names cannot be empty");
        }

        if (maxPlayers != null && (maxPlayers < Configs.MinPlayersLimit || maxPlayers > Configs.MaxPlayersLimit))
        {
            throw new ArgumentException($"maxPlayers must be {Configs.MinPlayersLimit}-{Configs.MaxPlayersLimit}");
        }

        List<string> notes = new List<string>();
        if (appearanceSave != null)
        {
            Configs.Multiplayer_AppearanceSave = appearanceSave;
            notes.Add(appearanceLook != null
                ? $"in someone else's world this player looks like the hobbit of save '{appearanceSave}': {appearanceLook}"
                : "in someone else's world this player looks like the hobbit of the save Continue would load");
            if (RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom)
            {
                notes.Add("the look is taken at the next join");
            }
        }

        if (roomName != null)
        {
            Configs.Photon_RoomName = roomName;
            if (RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom)
            {
                notes.Add($"the room already hosted keeps its name ({RealtimeManager.Instance.CurrentRoom?.Name})");
            }
        }

        if (roomPassword != null)
        {
            Configs.Photon_RoomPassword = roomPassword;
            notes.Add(roomPassword.Length == 0 ? "no room password: anyone with the room name can join" : "room password set; checked at each join");
        }

        if (publicRoom != null)
        {
            // Its SettingChanged tells the layer, and a room hosted now is listed or unlisted at once (5.9 part 3)
            Configs.Photon_PublicRoom = publicRoom.Value;
            notes.Add(publicRoom.Value ? "hosted rooms are public (listed)" : "hosted rooms are private (found by name only)");
        }

        if (metreMode != null)
        {
            // Its SettingChanged redraws the metre at once (5.10)
            Configs.Multiplayer_NetworkMetre = metreMode.Value;
            notes.Add("the network metre shows: " + metreMode.Value);
        }

        if (newHomes != null)
        {
            Configs.Multiplayer_EveryoneMayChangeNewHomes = newHomes.Value;
            notes.Add(newHomes.Value ? "a home made from now on may be changed by everyone" : "a home made from now on may be changed only by its owner");
        }

        if (everyoneToBed != null)
        {
            // The host's clock carries it to every game at its next send, at once (A-13)
            Configs.Photon_EveryoneToBed = everyoneToBed.Value;
            notes.Add(everyoneToBed.Value ? "in a room this game hosts, the day ends when everyone is in bed" : "in a room this game hosts, the host's bed ends the day");
        }

        if (regionChosen != null)
        {
            // Its SettingChanged moves the connection when in no room (5.9 part 3)
            Configs.Photon_FixedRegion = regionChosen;
            notes.Add(RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom
                ? $"region {regionChosen.DisplayName} saved; the connection moves there once out of the room"
                : $"region {regionChosen.DisplayName}: the connection moves there now");
        }

        if (maxPlayers != null)
        {
            // Its SettingChanged copies it into the live RealtimeConfig, which the transport reads when it creates a room (5.7)
            Configs.Photon_MaxPlayers = maxPlayers.Value;
        }

        if (hostStreams != null)
        {
            Configs.Debug_HostStreamsForRemoteHobbits = hostStreams.Value;
            notes.Add("remote hobbits already in the world keep how they stream; the setting applies to those created from now on");
        }

        if (playerName != null)
        {
            Configs.Photon_PlayerName = playerName;
            if (RealtimeManager.Instance != null && Configs.Multiplayer_Active)
            {
                // Connected: the transport sends it to the room now. Not connected: it is used at the next connect.
                RealtimeManager.Instance.Connection.SetPlayerDetails(NetworkManager.GetLocalPlayerProperties());
                notes.Add(RealtimeManager.Instance.Connection.IsConnected ? "player name sent to the server" : "player name used at the next connect");
            }
        }

        Debug.Log($"Control tool: config changed: room name '{Configs.Photon_RoomName}', player name '{Configs.Photon_PlayerName}', max players {Configs.Photon_MaxPlayers}, host streams for remote hobbits {Configs.Debug_HostStreamsForRemoteHobbits}");
        return Json(new { notes, status = Report() });
    }

    // ---- test aids ----

    private static string TestRemoteHobbit(string argsJson)
    {
        JObject args = Args(argsJson);
        string component = Str(args, "component");
        bool? enabled = args["enabled"]?.Type == JTokenType.Boolean ? (bool)args["enabled"] : null;
        bool list = args["components"]?.Type != JTokenType.Boolean || (bool)args["components"];
        if ((component == null) != (enabled == null))
        {
            throw new ArgumentException("give both 'component' and 'enabled', or neither");
        }

        List<TotS.Player> remotes = Object.FindObjectsOfType<RemotePlayer>(true).Select(r => r.GetComponent<TotS.Player>()).Where(p => p != null).ToList();
        int changed = 0;
        if (component != null)
        {
            foreach (TotS.Player hobbit in remotes)
            {
                foreach (Component c in hobbit.GetComponentsInChildren<Component>(true))
                {
                    if (!string.Equals(c.GetType().Name, component, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (c is Behaviour behaviour) { behaviour.enabled = enabled.Value; changed++; }
                    else if (c is Renderer renderer) { renderer.enabled = enabled.Value; changed++; }
                    else if (c is Collider collider) { collider.enabled = enabled.Value; changed++; }
                }
            }

            Debug.Log($"Control tool: set {changed} {component} component(s) on remote hobbits to enabled = {enabled}");
        }

        TotS.PlayerManager.TryGetActivePlayer(out TotS.Player local);
        return Json(new
        {
            changed = component == null ? (int?)null : changed,
            remote = remotes.Select(h => HobbitInside(h, list)).ToList(),
            local = local == null ? null : HobbitInside(local, list),
        });
    }

    /// <summary>A hobbit's art, renderers and (optionally) components, for comparing a remote hobbit with the local one.</summary>
    private static object HobbitInside(TotS.Player hobbit, bool components)
    {
        CharacterArt art = hobbit.GetComponentInChildren<CharacterArt>(true);
        Renderer[] renderers = hobbit.GetComponentsInChildren<Renderer>(true);
        Transform root = hobbit.transform;
        return new
        {
            name = hobbit.name,
            position = Vector(root.position),
            active = hobbit.gameObject.activeInHierarchy,
            layer = LayerMask.LayerToName(hobbit.gameObject.layer),
            parent = root.parent != null ? root.parent.name : null,
            art = art == null ? null : new
            {
                path = PathFrom(root, art.transform),
                position = Vector(art.transform.position),
                localPosition = Vector(art.transform.localPosition),
                localRotation = Vector(art.transform.localEulerAngles),
                active = art.gameObject.activeInHierarchy,
                layer = LayerMask.LayerToName(art.gameObject.layer),
            },
            renderers = new
            {
                total = renderers.Length,
                enabled = renderers.Count(r => r.enabled && r.gameObject.activeInHierarchy),
                visible = renderers.Count(r => r.isVisible),
                forcedOff = renderers.Count(r => r.forceRenderingOff),
                skinned = renderers.OfType<SkinnedMeshRenderer>().Select(r => new
                {
                    path = PathFrom(root, r.transform),
                    enabled = r.enabled && r.gameObject.activeInHierarchy,
                    visible = r.isVisible,
                    mesh = r.sharedMesh != null ? r.sharedMesh.name : null,
                    vertices = r.sharedMesh != null ? r.sharedMesh.vertexCount : 0,
                    boundsCenter = Vector(r.bounds.center),
                    boundsSize = Vector(r.bounds.size),
                    rootBone = r.rootBone != null ? PathFrom(root, r.rootBone) : null,
                    updateWhenOffscreen = r.updateWhenOffscreen,
                    shadows = r.shadowCastingMode.ToString(),
                    renderingLayerMask = r.renderingLayerMask,
                    bones = BonesReport(root, r.bones),
                    materials = r.sharedMaterials.Select(m => m == null ? null : new
                    {
                        name = m.name,
                        shader = m.shader != null ? m.shader.name : null,
                        renderQueue = m.renderQueue,
                        keywords = m.shaderKeywords,
                        floats = m.shader == null ? null : Enumerable.Range(0, m.shader.GetPropertyCount())
                            .Where(i => m.shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Float || m.shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Range)
                            .Select(i => m.shader.GetPropertyName(i))
                            .ToDictionary(n => n, n => Math.Round(m.GetFloat(n), 3)),
                    }).ToList(),
                    blockFloats = BlockFloats(r),
                }).ToList(),
            },
            animators = hobbit.GetComponentsInChildren<Animator>(true).Select(a => new
            {
                path = PathFrom(root, a.transform),
                enabled = a.enabled,
                initialized = a.isInitialized,
                controller = a.runtimeAnimatorController != null ? a.runtimeAnimatorController.name : null,
                avatar = a.avatar != null ? a.avatar.name : null,
                culling = a.cullingMode.ToString(),
                rootMotion = a.applyRootMotion,
                speed = a.speed,
                updateMode = a.updateMode.ToString(),
            }).ToList(),
            // The CharacterAnimator's inputs, the animator's parameters and every layer's clips (G-07)
            animation = AnimatorReport(hobbit, true),
            heldTool = hobbit.GetComponent<RemoteHobbitAnimation>()?.ToolShown,
            bodies = hobbit.GetComponentsInChildren<Rigidbody>(true).Select(b => new
            {
                path = PathFrom(root, b.transform),
                kinematic = b.isKinematic,
                gravity = b.useGravity,
                interpolation = b.interpolation.ToString(),
                position = Vector(b.position),
            }).ToList(),
            mainCamera = Camera.main == null ? null : new
            {
                name = Camera.main.name,
                seesLayer = (Camera.main.cullingMask & (1 << hobbit.gameObject.layer)) != 0,
                position = Vector(Camera.main.transform.position),
                viewport = Vector(Camera.main.WorldToViewportPoint(root.position + Vector3.up * 0.5f)),
            },
            components = !components ? null : hobbit.GetComponentsInChildren<Component>(true)
                .Where(c => c is Behaviour || c is Renderer || c is Collider || c is Rigidbody)
                .Select(c => new
                {
                    path = PathFrom(root, c.transform),
                    type = c.GetType().Name,
                    enabled = c is Behaviour b ? b.enabled : c is Renderer r ? r.enabled : c is Collider col ? col.enabled : (bool?)null,
                    kinematic = c is Rigidbody body ? body.isKinematic : (bool?)null,
                }).ToList(),
        };
    }

    private static object BonesReport(Transform root, Transform[] bones)
    {
        if (bones == null || bones.Length == 0)
        {
            return new { count = 0 };
        }

        List<Transform> present = bones.Where(b => b != null).ToList();
        if (present.Count == 0)
        {
            return new { count = bones.Length, missing = bones.Length };
        }

        Vector3 mean = present.Aggregate(Vector3.zero, (sum, b) => sum + b.position) / present.Count;
        return new
        {
            count = bones.Length,
            missing = bones.Length - present.Count,
            first = present[0].name,
            firstPath = PathFrom(root, present[0]),
            firstPosition = Vector(present[0].position),
            firstScale = Vector(present[0].lossyScale),
            mean = Vector(mean),
            meanFromRoot = Math.Round(Vector3.Distance(mean, root.position), 3),
            farthestFromRoot = Math.Round(present.Max(b => Vector3.Distance(b.position, root.position)), 3),
            smallestScale = Math.Round(present.Min(b => b.lossyScale.magnitude), 4),
        };
    }

    private static object BlockFloats(Renderer r)
    {
        if (!r.HasPropertyBlock())
        {
            return null;
        }

        MaterialPropertyBlock block = new MaterialPropertyBlock();
        r.GetPropertyBlock(block);
        Material m = r.sharedMaterial;
        if (m == null || m.shader == null)
        {
            return "has a property block";
        }

        return Enumerable.Range(0, m.shader.GetPropertyCount())
            .Where(i => m.shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Float || m.shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Range)
            .Select(i => m.shader.GetPropertyName(i))
            .ToDictionary(n => n, n => Math.Round(block.GetFloat(n), 3));
    }

    private static string PathFrom(Transform root, Transform t)
    {
        List<string> names = new List<string>();
        for (Transform x = t; x != null && x != root; x = x.parent)
        {
            names.Add(x.name);
        }

        if (t != root && (t == null || !t.IsChildOf(root)))
        {
            return "(not under the hobbit) " + string.Join("/", Enumerable.Reverse(names));
        }

        names.Reverse();
        return names.Count == 0 ? "." : string.Join("/", names);
    }

    private static string TestSnapshotFault(string argsJson)
    {
        JObject args = Args(argsJson);
        string mode = Str(args, "mode")?.Trim().ToLowerInvariant();
        if (mode != null)
        {
            SnapshotTransfer.FaultMode parsed = mode switch
            {
                "off" or "none" => SnapshotTransfer.FaultMode.None,
                "drop" => SnapshotTransfer.FaultMode.Drop,
                "delay" => SnapshotTransfer.FaultMode.Delay,
                _ => throw new ArgumentException("'mode' must be off, drop or delay"),
            };

            int? piece = Int(args, "piece");
            if (piece != null && piece < 1)
            {
                throw new ArgumentException("'piece' counts from 1");
            }

            double? delay = Number(args, "delaySeconds");
            if (delay != null && (delay < 0 || delay > 300))
            {
                throw new ArgumentException("'delaySeconds' must be 0-300");
            }

            int? count = Int(args, "count");
            if (count != null && count < 0)
            {
                throw new ArgumentException("'count' cannot be negative");
            }

            SnapshotTransfer.Fault.Mode = parsed;
            SnapshotTransfer.Fault.Piece = piece != null ? piece.Value - 1 : -1;
            SnapshotTransfer.Fault.DelaySeconds = (float)(delay ?? 30);
            SnapshotTransfer.Fault.Remaining = count ?? 1;
            Debug.Log($"Control tool: snapshot fault set to {parsed}" + (parsed == SnapshotTransfer.FaultMode.None ? "" :
                $", piece {(piece?.ToString() ?? "middle")}, {SnapshotTransfer.Fault.DelaySeconds} s, for {(SnapshotTransfer.Fault.Remaining == 0 ? "every" : SnapshotTransfer.Fault.Remaining.ToString())} snapshot(s)"));
        }

        return Json(FaultReport());
    }

    private static object FaultReport() => new
    {
        mode = SnapshotTransfer.Fault.Mode.ToString(),
        piece = SnapshotTransfer.Fault.Piece < 0 ? "middle" : (SnapshotTransfer.Fault.Piece + 1).ToString(),
        delaySeconds = SnapshotTransfer.Fault.DelaySeconds,
        snapshots = SnapshotTransfer.Fault.Mode == SnapshotTransfer.FaultMode.None ? null
            : SnapshotTransfer.Fault.Remaining == 0 ? "every" : SnapshotTransfer.Fault.Remaining.ToString(),
    };

    // ---- bots ----

    private static async Task<string> BotSpawn(string argsJson)
    {
        JObject args = Args(argsJson);
        RealtimeManager manager = Network();
        if (!Plugin.TestBotPossible)
        {
            throw new InvalidOperationException($"the test bot needs the Photon or Direct transport (this session runs on {Plugin.ActiveTransport}): " +
                                                "a process has one Steam identity. Set Multiplayer / Transport to Direct or Photon and restart the game");
        }

        string roomName = Str(args, "room")?.Trim();
        if (string.IsNullOrEmpty(roomName))
        {
            roomName = manager.HasJoinedRoom ? manager.CurrentRoom?.Name : null;
        }

        if (string.IsNullOrEmpty(roomName))
        {
            throw new InvalidOperationException("not in a room: host one first (multiplayer_host), or name the room");
        }

        SimulatedPlayer bot = LocalSimulatedPlayerManager.Instance.Create();
        Debug.Log($"Control tool: spawned {bot.PlayerName} to join room '{roomName}'");
        (bool done, bool joined) = await WithTimeout(bot.JoinRoomAsync(roomName), Wait(args));
        return Json(new
        {
            bot = bot.PlayerName,
            room = roomName,
            joined = done ? joined : (bool?)null,
            note = !done ? "still joining; poll multiplayer_status" : joined ? null : "the bot could not join (read_log has why); multiplayer_bot_remove takes it out",
            status = Report(),
        });
    }

    private static string BotMove(string argsJson)
    {
        JObject args = Args(argsJson);
        string name = Str(args, "name")?.Trim();
        List<SimulatedPlayer> all = LocalSimulatedPlayerManager.Instance != null ? LocalSimulatedPlayerManager.Instance.SimulatedPlayers : new List<SimulatedPlayer>();
        List<SimulatedPlayer> bots = all.Where(b => b != null && (string.IsNullOrEmpty(name) || string.Equals(b.PlayerName, name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (bots.Count == 0)
        {
            throw new InvalidOperationException(all.Count == 0 ? "there are no bots (multiplayer_bot_spawn adds one)" : $"no bot named '{name}' (bots: {string.Join(", ", all.Select(b => b.PlayerName))})");
        }

        JToken points = args["points"];
        JToken circle = args["circle"];
        JToken warp = args["warp"];
        bool stop = Bool(args, "stop");
        bool hasPoints = points != null && points.Type != JTokenType.Null;
        bool hasCircle = circle != null && circle.Type != JTokenType.Null;
        bool warpToPoint = warp != null && (warp.Type == JTokenType.Object || warp.Type == JTokenType.Array);
        bool warpToStart = !warpToPoint && Bool(args, "warp");
        if (warpToStart && !hasPoints && !hasCircle)
        {
            throw new ArgumentException("warp: true needs points or circle (or give warp a point)");
        }

        int given = (hasPoints ? 1 : 0) + (hasCircle ? 1 : 0) + (warpToPoint ? 1 : 0) + (stop ? 1 : 0);
        if (given != 1)
        {
            throw new ArgumentException("give exactly one of points, circle, warp (a point) or stop");
        }

        float speed = (float)(Number(args, "speed") ?? SimulatedHobbitMovementService.DefaultSpeed);
        if (speed < 0.1f || speed > 100f)
        {
            throw new ArgumentException("speed must be 0.1-100 metres a second (warp for faster)");
        }

        bool relative = Bool(args, "relative");
        bool ground = args["ground"] == null || args["ground"].Type == JTokenType.Null || Bool(args, "ground");

        // Points are absolute, or offsets from this game's hobbit; a missing height is the hobbit's (or 0 as an offset)
        bool hasHobbit = TotS.PlayerManager.TryGetActivePlayer(out TotS.Player hobbit) && hobbit != null;
        Vector3 origin = hasHobbit ? hobbit.transform.position : Vector3.zero;
        if (relative && !hasHobbit)
        {
            throw new InvalidOperationException("relative needs this game's hobbit, and no world is loaded");
        }

        Vector3 ToWorld(JToken token, string what)
        {
            Vector3 point = Point(token, what, relative ? 0f : origin.y);
            return relative ? origin + point : point;
        }

        List<Vector3> path = null;
        if (hasPoints)
        {
            if (points.Type != JTokenType.Array || !points.Any() || points.Count() > 1000)
            {
                throw new ArgumentException("points must be a list of 1-1000 points");
            }

            path = points.Select((p, i) => ToWorld(p, $"points[{i}]")).ToList();
        }

        Vector3 center = origin;
        float radius = 10f, laps = 0f;
        bool clockwise = false;
        if (hasCircle)
        {
            if (circle.Type != JTokenType.Object)
            {
                throw new ArgumentException("circle must be an object {center?, radius?, laps?, clockwise?}");
            }

            var circleArgs = (JObject)circle;
            JToken centerToken = circleArgs["center"];
            if (centerToken != null && centerToken.Type != JTokenType.Null)
            {
                center = ToWorld(centerToken, "circle.center");
            }
            else if (!hasHobbit)
            {
                throw new InvalidOperationException("no world loaded: give the circle a center");
            }

            radius = (float)(Number(circleArgs, "radius") ?? 10.0);
            laps = (float)(Number(circleArgs, "laps") ?? 0.0);
            clockwise = Bool(circleArgs, "clockwise");
            if (radius < 0.5f || radius > 1000f)
            {
                throw new ArgumentException("circle.radius must be 0.5-1000 metres");
            }

            if (laps < 0f)
            {
                throw new ArgumentException("circle.laps must be 0 (until stopped) or more");
            }
        }

        bool loop = Bool(args, "loop");
        Vector3 warpPoint = warpToPoint ? ToWorld(warp, "warp") : default;
        foreach (SimulatedPlayer bot in bots)
        {
            if (bot.GetComponent<SimulatedHobbitMovementService>() == null || !bot.RealtimeLayer.HasJoinedRoom)
            {
                throw new InvalidOperationException($"{bot.PlayerName} is not in a room");
            }
        }

        foreach (SimulatedPlayer bot in bots)
        {
            SimulatedHobbitMovementService movement = bot.GetComponent<SimulatedHobbitMovementService>();
            if (stop)
            {
                movement.Stop();
            }
            else if (warpToPoint)
            {
                movement.WarpTo(warpPoint, ground);
            }
            else if (hasPoints)
            {
                movement.WalkThrough(path, speed, loop, warpToStart, ground);
            }
            else
            {
                movement.WalkCircle(center, radius, speed, laps, clockwise, warpToStart, ground);
            }

            Debug.Log($"Control tool: {bot.PlayerName} {movement.Mode} from {movement.Position}" +
                      (hasPoints ? $" through {path.Count} point(s) at {speed} m/s" : hasCircle ? $" round {center} r {radius} m at {speed} m/s" : ""));
        }

        return Json(new { moved = bots.Select(b => b.PlayerName).ToList(), status = Report() });
    }

    /// <summary>A point as {x, y?, z}, [x, y, z] or [x, z]; a missing y is <paramref name="defaultY"/>.</summary>
    private static Vector3 Point(JToken token, string what, float defaultY)
    {
        double? Coordinate(JToken value) =>
            value == null || value.Type == JTokenType.Null ? null :
            value.Type == JTokenType.Integer || value.Type == JTokenType.Float ? (double)value :
            throw new ArgumentException($"{what}: coordinates must be numbers");

        double? x, y, z;
        if (token is JObject point)
        {
            (x, y, z) = (Coordinate(point["x"]), Coordinate(point["y"]), Coordinate(point["z"]));
        }
        else if (token is JArray array && (array.Count == 2 || array.Count == 3))
        {
            (x, y, z) = array.Count == 3 ? (Coordinate(array[0]), Coordinate(array[1]), Coordinate(array[2])) : (Coordinate(array[0]), null, Coordinate(array[1]));
        }
        else
        {
            throw new ArgumentException($"{what} must be a point {{x, y, z}} or [x, y, z]");
        }

        if (x == null || z == null)
        {
            throw new ArgumentException($"{what} needs x and z");
        }

        return new Vector3((float)x.Value, (float)(y ?? defaultY), (float)z.Value);
    }

    /// <summary>A bot's own hobbit: its path and the packets sent for it (null: it has never been told to move).</summary>
    private static object BotMovementReport(SimulatedHobbitMovementService movement)
    {
        if (movement == null || !movement.HasPosition)
        {
            return null;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        bool points = movement.Mode == SimulatedHobbitMovementService.PathMode.Points;
        bool circle = movement.Mode == SimulatedHobbitMovementService.PathMode.Circle;
        return new
        {
            mode = movement.Mode.ToString().ToLowerInvariant(),
            position = Vector(movement.Position),
            rotationY = Math.Round(movement.Yaw, 1),
            onGround = movement.OnGround,
            speed = movement.Speed,
            target = points ? new
            {
                point = movement.NextPoint + 1,
                of = movement.Points.Count,
                at = Vector(movement.Points[movement.NextPoint]),
                loop = movement.Loop,
            } : null,
            circle = circle ? new
            {
                center = Vector(movement.Center),
                radius = movement.Radius,
                clockwise = movement.Clockwise,
                onCircle = movement.OnCircle,
                laps = movement.Laps > 0 ? movement.Laps : (float?)null,
                lapsDone = Math.Round(movement.LapsDone, 2),
            } : null,
            travelledMetres = Math.Round(movement.Travelled, 1),
            sent = movement.Sent,
            lastSentAgeSeconds = movement.LastSentAt > 0 ? Math.Round(now - movement.LastSentAt, 3) : (double?)null,
            warps = movement.Warps,
        };
    }

    private static async Task<string> BotRemove(string argsJson)
    {
        JObject args = Args(argsJson);
        string name = Str(args, "name")?.Trim();
        List<SimulatedPlayer> all = LocalSimulatedPlayerManager.Instance.SimulatedPlayers;
        List<SimulatedPlayer> bots = all.Where(b => b != null && (string.IsNullOrEmpty(name) || string.Equals(b.PlayerName, name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (bots.Count == 0)
        {
            throw new InvalidOperationException(all.Count == 0 ? "there are no bots" : $"no bot named '{name}' (bots: {string.Join(", ", all.Select(b => b.PlayerName))})");
        }

        foreach (SimulatedPlayer bot in bots)
        {
            all.Remove(bot);
        }

        // In parallel, each with its own time limit, so several bots still answer in time
        await UniTask.WhenAll(bots.Select(TakeDown));
        return Json(new { removed = bots.Select(b => b.PlayerName).ToList(), status = Report() });
    }

    private static async UniTask TakeDown(SimulatedPlayer bot)
    {
        try
        {
            if (bot.RealtimeLayer.HasJoinedRoom)
            {
                await WithTimeout(bot.Connection.LeaveRoom(), 8f);
            }

            if (bot.RealtimeLayer.IsConnected)
            {
                // A disconnect the client asks for is not recovered from (RealtimeConnectionController.OnConnectionChanged)
                await WithTimeout(bot.Connection.DisconnectFromServer(), 8f);
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
        finally
        {
            Debug.Log($"Control tool: removed {bot.PlayerName}");
            Object.Destroy(bot.gameObject);
        }
    }

    // ---- helpers ----

    private static RealtimeManager Network()
    {
        if (!Configs.Multiplayer_Active)
        {
            throw new InvalidOperationException("Multiplayer / Active is off in the config (it takes a game restart to turn on)");
        }

        return RealtimeManager.Instance != null ? RealtimeManager.Instance : throw new InvalidOperationException("the network layer is not up");
    }

    /// <summary>FrontEnd, Loading, InWorld, or Undefined while booting.</summary>
    private static string WorldState() =>
        Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates states) ? states.Current.ToString() : "Booting";

    private static string RoomName(JObject args)
    {
        string roomName = Str(args, "room")?.Trim();
        roomName = string.IsNullOrEmpty(roomName) ? Configs.Photon_RoomName : roomName;
        return string.IsNullOrEmpty(roomName) ? throw new ArgumentException("no room name given and none in the config") : roomName;
    }

    private static float Wait(JObject args)
    {
        float seconds = (float)(Number(args, "timeout") ?? DefaultWaitSeconds);
        return Mathf.Clamp(seconds, 1f, MaxWaitSeconds);
    }

    /// <summary>The task's result, or done = false after <paramref name="seconds"/> of real time (the task carries on).</summary>
    private static async UniTask<(bool done, T result)> WithTimeout<T>(UniTask<T> task, float seconds)
    {
        (bool hasResultLeft, T result) = await UniTask.WhenAny(task, UniTask.Delay(TimeSpan.FromSeconds(seconds), ignoreTimeScale: true));
        return (hasResultLeft, result);
    }

    private static string Pending(string what) => Json(new { pending = true, note = what + "; it carries on. Poll multiplayer_status", status = Report() });

    private static JObject Args(string json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? new JObject() : JObject.Parse(json);
        }
        catch (JsonException e)
        {
            throw new ArgumentException("arguments are not a JSON object: " + e.Message);
        }
    }

    private static string Str(JObject args, string key)
    {
        JToken token = args[key];
        if (token == null || token.Type == JTokenType.Null)
        {
            return null;
        }

        return token.Type == JTokenType.String ? (string)token : throw new ArgumentException($"'{key}' must be a string");
    }

    private static bool Bool(JObject args, string key)
    {
        JToken token = args[key];
        if (token == null || token.Type == JTokenType.Null)
        {
            return false;
        }

        if (token.Type == JTokenType.Boolean)
        {
            return (bool)token;
        }

        return token.Type == JTokenType.String && bool.TryParse((string)token, out bool value) ? value : throw new ArgumentException($"'{key}' must be true or false");
    }

    private static double? Number(JObject args, string key)
    {
        JToken token = args[key];
        if (token == null || token.Type == JTokenType.Null)
        {
            return null;
        }

        if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
        {
            return (double)token;
        }

        return token.Type == JTokenType.String && double.TryParse((string)token, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)
            ? value
            : throw new ArgumentException($"'{key}' must be a number");
    }

    private static int? Int(JObject args, string key)
    {
        double? number = Number(args, key);
        if (number == null)
        {
            return null;
        }

        return Math.Abs(number.Value - Math.Round(number.Value)) < 1e-9 ? (int)Math.Round(number.Value) : throw new ArgumentException($"'{key}' must be a whole number");
    }

    private static string Json(object value) => JsonConvert.SerializeObject(value, new JsonSerializerSettings { ReferenceLoopHandling = ReferenceLoopHandling.Ignore });

    private static T Safe<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return default;
        }
    }
}
