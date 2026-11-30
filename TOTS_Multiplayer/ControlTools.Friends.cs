using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using RealtimeService.Scripts;
using RealtimeService.Scripts.SteamLayer;

namespace Multiplayer;

/// <summary>F-57, Steam friends: what the layer offers friends, a friend's request made as Steam would make it, the invite dialog, the world's question answered.</summary>
internal static partial class ControlTools
{
    private static void RegisterFriends(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "friends",
            "Steam friends (F-57): answers whether friends can be invited now, the room's lobby and the rich presence that offers Join Game, and " +
            "what this game did with friends' requests (waiting for the main menu, asked in the world, the log). request makes a friend's " +
            "request to join a lobby as Steam's invite, Join Game or launch would (a lobby id, or \"own\" for this game's room's lobby: refused " +
            "as this Steam account's, which a second account would not be); source names the way (invite, join, launch). invite presses the " +
            "Players tab's Invite Steam friends when that page exists, else opens Steam's invite dialog directly. answer answers the world's " +
            "question: join (Save and join, or Leave and join) or notnow.",
            (Func<string, string>)FriendsTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"request\": {\"type\": \"string\", \"description\": \"A Steam lobby id, or own: a friend's request to join it.\"}, " +
            "\"source\": {\"type\": \"string\", \"enum\": [\"invite\", \"join\", \"launch\"], \"description\": \"How the request came (default invite).\"}, " +
            "\"allowOwn\": {\"type\": \"boolean\", \"description\": \"With request: do not refuse a room of this Steam account while resolving it (two copies on one machine share one account), so the path runs until the join refuses it.\"}, " +
            "\"invite\": {\"type\": \"boolean\", \"description\": \"Open Steam's invite dialog (the Players tab's button).\"}, " +
            "\"answer\": {\"type\": \"string\", \"enum\": [\"join\", \"notnow\"], \"description\": \"Answer the world's question about a friend's invite.\"}}}");
    }

    private static string FriendsTool(string argsJson)
    {
        JObject args = Args(argsJson);
        SteamService steam = RealtimeManager.Instance != null ? RealtimeManager.Instance.GetComponentInChildren<SteamService>() : null;
        string request = Str(args, "request");
        string invite = null;
        bool? answered = null;
        if (request != null)
        {
            if (steam == null)
            {
                throw new InvalidOperationException("the transport is not Steam");
            }

            ulong lobby = request == "own" ? steam.CurrentLobbyId : ulong.TryParse(request, out ulong id) ? id : throw new ArgumentException("request: a lobby id or own");
            if (lobby == 0)
            {
                throw new InvalidOperationException("this game is in no Steam room");
            }

            steam.RequestFriendJoin(lobby, Str(args, "source") ?? "invite", Bool(args, "allowOwn"));
        }

        if (Bool(args, "invite"))
        {
            LorebookPlayersPage page = LorebookPlayersPage.Current;
            invite = page != null ? page.PressInvite() : FriendInvites.Layer == null ? "no friends on this transport" : FriendInvites.Layer.OpenInviteDialog() ? "opened" : "could not open";
        }

        string answer = Str(args, "answer");
        if (answer != null)
        {
            answered = answer switch
            {
                "join" => SessionNotice.Answer(SessionNotice.Choice.SaveAndJoin) || SessionNotice.Answer(SessionNotice.Choice.LeaveAndJoin),
                "notnow" => SessionNotice.Answer(SessionNotice.Choice.NotNow),
                _ => throw new ArgumentException("answer: join or notnow"),
            };
        }

        return Json(new
        {
            requested = request,
            invite,
            answered,
            steam = steam == null ? null : new
            {
                lobby = steam.CurrentLobbyId.ToString(),
                presenceConnect = steam.PresenceConnectValue,
                canInvite = steam.CanInviteFriends,
            },
            friends = FriendInvites.Report(),
            notices = SessionNotice.Report(),
            menu = MultiplayerMenu.Current == null ? null : new { room = MultiplayerMenu.Current.RoomText, status = MultiplayerMenu.Current.StatusText, busy = MultiplayerMenu.Current.Busy },
        });
    }
}
