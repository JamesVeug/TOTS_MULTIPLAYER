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
internal static class ControlTools
{
    private const float DefaultWaitSeconds = 20f;
    private const float MaxWaitSeconds = 25f;

    private const string TimeoutProperty = "\"timeout\": {\"type\": \"number\", \"description\": \"Seconds to wait for the network (default 20, max 25). On a timeout the attempt carries on; poll multiplayer_status.\"}";

    public static void Register(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "status",
            "The Multiplayer mod's state: transport (Photon or Steam), connection, the room (name, players, whether this player hosts), " +
            "every player in it with their user and actor ids, the join handshake (sync: phase, timings, parked packets), the test bots, " +
            "the remote hobbits in the world, and the config (room name, player name, max players).",
            (Func<string, string>)Status, null, readOnly: true);

        Add(addTool, "host",
            "Host a room now, from inside a world loaded without one (menu_load_save loads without hosting). Other players join it by its name. " +
            "Loading a save with menu_continue or save_load {host: true} hosts a room by itself, so this is for the other cases. Refused in the main menu " +
            "unless force: there is no world to share yet.",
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
            "{\"type\": \"object\", \"properties\": {" + TimeoutProperty + "}}");

        Add(addTool, "configure",
            "Change the mod's settings (saved in its config file, as the Mods tab of the game's settings does): the room name that hosting and " +
            "the Multiplayer button use, this player's name (sent to the room at once when connected), and the most players a new room takes.",
            (Func<string, string>)Configure,
            "{\"type\": \"object\", \"properties\": {" +
            "\"roomName\": {\"type\": \"string\", \"description\": \"Photon / Room Name. Does not rename a room already hosted.\"}, " +
            "\"playerName\": {\"type\": \"string\", \"description\": \"Photon / Player Name.\"}, " +
            "\"maxPlayers\": {\"type\": \"integer\", \"description\": \"Photon / Max Players (1-250), for rooms created from now on.\"}}}");

        Add(addTool, "chat",
            "Read or send chat in the room (the mod's chat service; the game has no chat window yet). Without send: this player's chat " +
            "history, oldest first, and the join handshake's state. With send: sends the text. With count > 1 it sends '<send> 1' to " +
            "'<send> <count>', the first at once and then one every interval seconds in the background, and answers at once. " +
            "Refused while this player is still joining (its world has not loaded yet).",
            (Func<string, string>)Chat,
            "{\"type\": \"object\", \"properties\": {" +
            "\"send\": {\"type\": \"string\", \"description\": \"Text to send. Text starting with ! is a chat command (!name <new name>).\"}, " +
            "\"count\": {\"type\": \"integer\", \"description\": \"Send a numbered series of this many messages (1-200, default 1).\"}, " +
            "\"interval\": {\"type\": \"number\", \"description\": \"Seconds between the messages of a series (0.05-60, default 1).\"}, " +
            "\"last\": {\"type\": \"integer\", \"description\": \"Return only the last this many messages of the history (default: all).\"}}}");

        Add(addTool, "bot_spawn",
            "TEST AID: add a simulated second player (a bot with its own Photon connection, in this game process) and have it join the room. " +
            "The host then makes a hobbit for it. Photon transport only. Answers once the bot has joined.",
            (Func<string, Task<string>>)BotSpawn,
            "{\"type\": \"object\", \"properties\": {" +
            "\"room\": {\"type\": \"string\", \"description\": \"Room to join (default: the room this player is in).\"}, " +
            TimeoutProperty + "}}");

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

        Add(addTool, "bot_remove",
            "TEST AID: take test bots out: each leaves the room, disconnects and is deleted. Its hobbit goes with it.",
            (Func<string, Task<string>>)BotRemove,
            "{\"type\": \"object\", \"properties\": {" +
            "\"name\": {\"type\": \"string\", \"description\": \"The bot's name, e.g. Bot_1 (default: every bot).\"}}}");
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
                isVisible = room.IsVisible,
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
            }).ToList(),
            remoteHobbits = RemoteHobbits(),
            config = new
            {
                roomName = Configs.Photon_RoomName,
                playerName = Configs.Photon_PlayerName,
                // The user ID Photon connects with (Steam uses the Steam ID instead)
                playerId = Configs.Multiplayer_PlayerId,
                maxPlayers = Configs.Photon_MaxPlayers,
                spawnTestBotOnLoad = Configs.Debug_SpawnTestBot,
            },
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

            Vector3 position = data.Player.transform.position;
            hobbits.Add(new
            {
                name = data.Player.gameObject.name,
                userId = data.UserID,
                active = data.Player.gameObject.activeInHierarchy,
                position = new { x = Math.Round(position.x, 2), y = Math.Round(position.y, 2), z = Math.Round(position.z, 2) },
            });
        }

        return hobbits;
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
            throw new InvalidOperationException($"no world is loaded ({WorldState()}). Load a save first: menu_continue or save_load {{host: true}} host a room " +
                                                "as the save loads; this tool is for a world loaded without one (menu_load_save). {force: true} hosts anyway");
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
        return Json(new { left = roomName, status = Report() });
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
                from = m.Sender?.Name,
                userId = m.Sender?.UserID,
                text = m.MessageText,
            }).ToList(),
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
        if (roomName == null && playerName == null && maxPlayers == null)
        {
            throw new ArgumentException("give roomName, playerName and/or maxPlayers");
        }

        if (roomName != null && roomName.Length == 0 || playerName != null && playerName.Length == 0)
        {
            throw new ArgumentException("names cannot be empty");
        }

        if (maxPlayers != null && (maxPlayers < 1 || maxPlayers > 250))
        {
            throw new ArgumentException("maxPlayers must be 1-250");
        }

        List<string> notes = new List<string>();
        if (roomName != null)
        {
            Configs.Photon_RoomName = roomName;
            if (RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom)
            {
                notes.Add($"the room already hosted keeps its name ({RealtimeManager.Instance.CurrentRoom?.Name})");
            }
        }

        if (maxPlayers != null)
        {
            Configs.Photon_MaxPlayers = maxPlayers.Value;
            if (RealtimeManager.Instance != null && RealtimeManager.Instance.RealtimeConfig != null)
            {
                // The transport reads this object when it creates a room; it was copied from the config at startup
                RealtimeManager.Instance.RealtimeConfig.MaxPlayers = maxPlayers.Value;
            }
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

        Debug.Log($"Control tool: config changed: room name '{Configs.Photon_RoomName}', player name '{Configs.Photon_PlayerName}', max players {Configs.Photon_MaxPlayers}");
        return Json(new { notes, status = Report() });
    }

    // ---- test aids ----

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
        if (Plugin.ActiveTransport != Configs.TransportType.Photon)
        {
            throw new InvalidOperationException($"the test bot needs the Photon transport (this session runs on {Plugin.ActiveTransport}): " +
                                                "a process has one Steam identity. Set Multiplayer / Transport to Photon and restart the game");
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
