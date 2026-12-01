using System;
using System.Collections.Generic;
using System.Linq;
using RealtimeService;
using RealtimeService.Scripts;
using RealtimeService.Scripts;

namespace Multiplayer;

/// <summary>
/// 6.9 step 2: a host that is a server (<see cref="HeadlessServer.IsServer"/>) is not a player. It says so in its part of the
/// join snapshot (<c>SyncPacketService</c>), so a client knows before the world's records are read; on the server itself its
/// own switch says it. Then:
/// <list type="bullet">
/// <item>no client makes a hobbit, name tag, map marker or Players-tab row for it (<see cref="IsServerUser"/>, used by
/// <c>NetworkPlayerSaveDataManager</c> and the lists of players), and it sends no movement or look;</item>
/// <item>it is left out of the lists that mean players: a story cutscene's watchers, a meal's invitations, a letter's
/// recipients, the homes' visitors (<see cref="Players"/>);</item>
/// <item>the story's player parts fall to a client (<see cref="DefaultActor"/>) rather than to the host.</item>
/// </list>
/// </summary>
public static class ServerHost
{
    private static bool s_HostIsServer;

    /// <summary>A client: the host's join snapshot said whether it is a server (an older host says nothing: false).</summary>
    internal static void FromSnapshot(bool isServer)
    {
        s_HostIsServer = isServer;
        if (isServer)
        {
            UnityEngine.Debug.Log($"[ServerHost] The host '{ServerUserId}' is a server: it is not a player here (no hobbit, tag, marker or Players-tab row).");
        }
    }

    private static bool InRoom => RealtimeManager.Instance != null && RealtimeManager.Instance.HasJoinedRoom && RealtimeManager.Instance.Layer != null;

    /// <summary>The host of the room this game is in is a server: this game itself with <c>--multiplayer-server</c>, or a host whose snapshot said so.</summary>
    public static bool HostIsServer => InRoom && (RealtimeManager.Instance.Layer.LocalPlayerIsHost ? HeadlessServer.IsServer : s_HostIsServer);

    /// <summary>The server's user ID while <see cref="HostIsServer"/>, else null.</summary>
    public static string ServerUserId => HostIsServer ? Host()?.UserID : null;

    /// <summary>The server's actor number while <see cref="HostIsServer"/>, else -1.</summary>
    public static int ServerActor => HostIsServer ? Host()?.ActorID ?? -1 : -1;

    private static IPlayer Host()
    {
        IRealtimeLayer layer = RealtimeManager.Instance?.Layer;
        if (layer == null)
        {
            return null;
        }

        return layer.LocalPlayerIsHost ? layer.GetLocalPlayer() : layer.ActivePlayers?.FirstOrDefault(p => p != null && p.IsHost);
    }

    /// <summary>Whether a user ID is the server's (a player nobody plays).</summary>
    public static bool IsServerUser(string userId)
    {
        string server = ServerUserId;
        return server != null && userId != null && string.Equals(server, userId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether an actor number is the server's.</summary>
    public static bool IsServerActor(int actor) => actor > 0 && actor == ServerActor;

    /// <summary>The players among a room's members: all of them, but the server.</summary>
    public static List<T> Players<T>(IEnumerable<T> members) where T : IPlayer =>
        members.Where(p => p != null && !IsServerActor(p.ActorID) && !IsServerUser(p.UserID)).ToList();

    /// <summary>
    /// On a server's world, the player the story's "to the player" parts fall to when the player who caused a step is not known
    /// or has left (6.9 step 4): the client with the lowest actor number in the room, the same on every game. -1: no client.
    /// Not on a server's world: -1 (the host acts, A-01).
    /// </summary>
    public static int DefaultActor
    {
        get
        {
            if (!HostIsServer)
            {
                return -1;
            }

            IRealtimeLayer layer = RealtimeManager.Instance.Layer;
            IEnumerable<IPlayer> members = layer.ActivePlayers ?? Enumerable.Empty<IPlayer>();
            List<IPlayer> clients = Players(members);
            return clients.Count == 0 ? -1 : clients.Min(p => p.ActorID);
        }
    }
}
