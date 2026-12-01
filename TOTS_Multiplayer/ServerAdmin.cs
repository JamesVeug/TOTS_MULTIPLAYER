using System;
using System.Collections.Generic;
using System.Linq;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scripts;
using TotS;
using UnityEngine;
using TotS.DateTime;

namespace Multiplayer;

/// <summary>
/// 6.9 step 6: a server is steered through the chat by its admins, the players whose user IDs its command line lists
/// (<c>--multiplayer-admins id1,id2</c>; their user ID is the Players tab's, or <c>Multiplayer</c> / <c>Player Id</c> on Direct
/// and Photon). A chat message from one of them that starts with <c>!</c> is a command; the server answers in the chat:
/// <list type="bullet">
/// <item><c>!status</c>: the room, the day and time, who is in, the last save.</item>
/// <item><c>!save</c>: a save now (every client's state collected first, G-20).</item>
/// <item><c>!remove &lt;name&gt;</c>, <c>!block &lt;name&gt;</c>: as the Players tab's Remove and Remove and block (5.5); the name as the
/// chat shows it, or the start of it.</item>
/// <item><c>!password &lt;text&gt;</c> (<c>!password</c> alone: none): the room's password for the joins that follow (5.9).</item>
/// <item><c>!shutdown</c>: a save, then the server leaves the room and closes.</item>
/// </list>
/// Anyone else's command is answered with a refusal. Commands on a game that is not a server do nothing here.
/// </summary>
public static class ServerAdmin
{
    private static List<string> s_Admins;

    /// <summary>The admins' user IDs, from <c>--multiplayer-admins</c>.</summary>
    public static IReadOnlyList<string> Admins => s_Admins ??= (HeadlessServer.ArgumentValue("--multiplayer-admins") ?? "")
        .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    public static bool IsAdmin(string userId) => userId != null && Admins.Any(a => string.Equals(a, userId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The last command and its answer, for the status.</summary>
    public static string LastCommand { get; private set; }

    /// <summary>
    /// The server received a chat message (<c>MessagingPacketService</c>). True: it was a command (answered here); the message
    /// itself still shows in everyone's chat as the sender's.
    /// </summary>
    public static bool OnChat(IPlayer sender, string text)
    {
        if (!HeadlessServer.IsServer || sender == null || string.IsNullOrEmpty(text) || !text.StartsWith("!"))
        {
            return false;
        }

        string[] words = text.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
        string command = words[0].ToLowerInvariant();
        string rest = words.Length > 1 ? words[1].Trim() : "";
        if (command == "!name")
        {
            return false; // a player's own command (MessagingPacketService.ProcessLocalCommand)
        }

        string answer;
        if (!IsAdmin(sender.UserID))
        {
            answer = $"{sender.Name}: only the server's admins can use {command}.";
        }
        else
        {
            try
            {
                answer = Run(command, rest, sender);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                answer = $"{command} failed: {e.Message}";
            }
        }

        LastCommand = $"{DateTime.Now:HH:mm:ss} {sender.Name}: {text} -> {answer}";
        Debug.Log("[ServerAdmin] " + LastCommand);
        Say(answer);
        return true;
    }

    private static string Run(string command, string rest, IPlayer sender)
    {
        switch (command)
        {
            case "!status":
                return Status();
            case "!save":
                return HeadlessServer.SaveNow($"{sender.Name}'s !save", out string refused) ? "Saving the world now." : "Cannot save now: " + refused + ".";
            case "!remove":
            case "!block":
                return Remove(rest, block: command == "!block");
            case "!password":
                Configs.Photon_RoomPassword = rest;
                return rest.Length == 0 ? "The room has no password now." : "The room's password is changed for the next joins.";
            case "!shutdown":
                HeadlessServer.Shutdown($"{sender.Name}'s !shutdown");
                return "Saving the world, then the server closes.";
            case "!help":
                return "Commands: !status, !save, !remove <name>, !block <name>, !password <text>, !shutdown.";
            default:
                return $"Unknown command {command}. !help lists them.";
        }
    }

    private static string Status()
    {
        RealtimeManager manager = RealtimeManager.Instance;
        List<IPlayer> players = ServerHost.Players(manager?.Layer?.ActivePlayers ?? Enumerable.Empty<IPlayer>());
        string when = Singleton<DateTimeManager>.TryGetInstance(out DateTimeManager clock) && clock != null
            ? clock.CurrentDateTime.ToString()
            : "no world";
        return $"Room {manager?.CurrentRoom?.Name ?? "none"}; {when}; {players.Count} player(s): " +
               (players.Count == 0 ? "none" : string.Join(", ", players.Select(p => p.Name))) +
               $"; last save {HeadlessServer.LastSave ?? "none yet"}.";
    }

    private static string Remove(string name, bool block)
    {
        if (name.Length == 0)
        {
            return block ? "!block needs a player's name." : "!remove needs a player's name.";
        }

        RealtimeManager manager = RealtimeManager.Instance;
        List<IPlayer> players = ServerHost.Players(manager?.Layer?.ActivePlayers ?? Enumerable.Empty<IPlayer>());
        List<IPlayer> matches = players.Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            matches = players.Where(p => p.Name != null && p.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (matches.Count != 1)
        {
            return matches.Count == 0 ? $"No player named '{name}' is here." : $"'{name}' could be {string.Join(" or ", matches.Select(p => p.Name))}.";
        }

        HostPacketService host = manager.GetComponent<HostPacketService>();
        if (host == null)
        {
            return "The server cannot remove players (no host service).";
        }

        string refused = host.Remove(matches[0].ActorID, block);
        return refused != null ? $"Cannot remove {matches[0].Name}: {refused}." : $"{matches[0].Name} is removed{(block ? " and blocked until the server restarts" : "")}.";
    }

    /// <summary>The server's answer in the chat, under its own name.</summary>
    private static void Say(string text)
    {
        try
        {
            MessageNetworkEvent.Broadcast("[Server] " + text);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ServerAdmin] Could not answer in the chat: " + e.Message);
        }
    }
}
