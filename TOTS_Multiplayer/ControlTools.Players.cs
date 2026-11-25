using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using TotS.Lorebook;

namespace Multiplayer;

/// <summary>The Lorebook's Players tab (5.3) and the host's Remove (5.5): open it, press its buttons, read what it shows.</summary>
internal static partial class ControlTools
{
    private static void RegisterPlayers(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "players",
            "The Lorebook's Players tab (5.3) and the host's Remove (5.5). With no arguments: whether the open Lorebook has the tab, whether " +
            "its page shows, the room card's text, the rows (each player's actor, user ID, name in the room, hobbit name, marks: host, " +
            "you, away, leaving, watching a cutscene, in bed; ping; whether the host can remove them; the rows the page would show when " +
            "no Lorebook is open), the player picked and the player card's text, whether Remove shows, the prompt's question, the " +
            "status; the host's removals (sent, pending, the blocked user IDs) and this game's own removal. open: selects the tab in the " +
            "open Lorebook (the pause menu must be open, in a room) as clicking it does; pick: picks a player's row (actor number or name " +
            "in the room); remove: presses Remove for a player (actor or name), which asks; answer: remove, block or cancel, as the " +
            "prompt's buttons; back: the Lorebook's Back on the page (the prompt's Cancel, else the pause menu closes). unblock lets " +
            "a blocked user ID join again (the host; no button for it).",
            (Func<string, string>)PlayersTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"open\": {\"type\": \"boolean\", \"description\": \"Select the Players tab in the open Lorebook.\"}, " +
            "\"pick\": {\"type\": \"string\", \"description\": \"Pick a player's row: actor number or name in the room.\"}, " +
            "\"remove\": {\"type\": \"string\", \"description\": \"Press Remove for a player: actor number or name in the room.\"}, " +
            "\"answer\": {\"type\": \"string\", \"enum\": [\"remove\", \"block\", \"cancel\"], \"description\": \"The prompt's answer: Remove, Remove and block, Cancel.\"}, " +
            "\"back\": {\"type\": \"boolean\", \"description\": \"The Lorebook's Back on the page.\"}, " +
            "\"unblock\": {\"type\": \"string\", \"description\": \"Host: a blocked user ID to let join again.\"}}}");
    }

    private static string PlayersTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string result = null;
        LorebookPlayersPage page = LorebookPlayersPage.Current;
        if (Bool(args, "open"))
        {
            if (page == null || page.Tab == null)
            {
                throw new InvalidOperationException("the open Lorebook has no Players tab (open the pause menu while in a room)");
            }

            LorebookTabNavbar navbar = page.Tab.m_NavBar;
            navbar.ClickChangeTab(page.Tab);
        }

        string pick = Str(args, "pick");
        string remove = Str(args, "remove");
        string answer = Str(args, "answer");
        bool back = Bool(args, "back");
        if ((pick != null || remove != null || answer != null || back) && (page == null || !page.IsShown))
        {
            throw new InvalidOperationException("the Players page is not showing (open: true)");
        }

        int ActorOf(string who)
        {
            LorebookPlayersPage.Row row = int.TryParse(who, out int actor)
                ? page.Rows.FirstOrDefault(r => r.ActorID == actor)
                : page.Rows.FirstOrDefault(r => string.Equals(r.RoomName, who, StringComparison.OrdinalIgnoreCase));
            return row != null ? row.ActorID : throw new ArgumentException($"no row for '{who}'");
        }

        if (pick != null)
        {
            page.SelectRowFor(ActorOf(pick));
        }

        if (remove != null)
        {
            result = page.PressRemove(ActorOf(remove));
        }

        switch (answer)
        {
            case null: break;
            case "remove": result = page.Answer(remove: true, block: false); break;
            case "block": result = page.Answer(remove: true, block: true); break;
            case "cancel": result = page.Answer(remove: false, block: false); break;
            default: throw new ArgumentException("answer: remove, block or cancel");
        }

        if (back)
        {
            page.OnBack();
        }

        string unblock = Str(args, "unblock");
        bool? unblocked = unblock != null ? HostPacketService.Unblock(unblock) : null;

        page = LorebookPlayersPage.Current;
        HostPacketService service = RealtimeManager.Instance != null ? RealtimeManager.Instance.GetComponent<HostPacketService>() : null;
        List<LorebookPlayersPage.Row> rows = page != null && page.IsShown ? page.Rows.ToList() : LorebookPlayersPage.CurrentRows();
        return Json(new
        {
            result,
            unblocked,
            tab = page != null && page.Tab != null,
            tabSelected = page != null && page.Tab != null && page.Tab.m_NavBar != null && page.Tab.m_NavBar.CurrentTab() == page.Tab,
            shown = page != null && page.IsShown,
            tabsAdded = LorebookPlayersPage.TabsAdded,
            timesShown = LorebookPlayersPage.Shown,
            lastProblem = LorebookPlayersPage.LastProblem,
            room = page?.RoomText,
            selected = page?.SelectedActor,
            player = page?.PlayerText,
            removeShown = page != null && page.RemoveShown,
            prompt = page?.PromptHeadingText,
            askingAbout = page?.Asking?.ActorID,
            status = page?.Status,
            rows = rows.Select(r => new
            {
                actor = r.ActorID,
                userId = r.UserID,
                roomName = r.RoomName,
                name = r.PlainName,
                marks = r.Marks,
                pingMs = r.PingMs,
                canRemove = r.CanRemove,
            }).ToList(),
            paused = Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates game) && game != null && game.PauseGameState.Enabled,
            removals = new
            {
                sent = HostPacketService.RemovalsSent,
                last = HostPacketService.LastRemoval,
                pending = service?.PendingRemovals.Select(r => new { actor = r.ActorID, r.Name, r.Block, waited = UnityEngine.Time.realtimeSinceStartup - r.SentAt, r.Warned }).ToList(),
                blocked = HostPacketService.Blocked.ToList(),
                removedFromRooms = HostPacketService.RemovedFromRooms,
                lastRemovedFrom = HostPacketService.LastRemovedFrom,
            },
        });
    }
}
