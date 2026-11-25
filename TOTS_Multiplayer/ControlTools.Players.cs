using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;

namespace Multiplayer;

/// <summary>The pause menu's Players panel (5.3) and the host's Remove (5.5): open it, press its buttons, read what it shows.</summary>
internal static partial class ControlTools
{
    private static void RegisterPlayers(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "players",
            "The pause menu's Players panel (5.3) and the host's Remove (5.5). With no arguments: whether the panel is open, its room " +
            "and detail lines, its rows (each player's actor, user ID, name in the room, the row's name, its marks: host, you, away, " +
            "leaving, watching a cutscene, in bed; ping; whether the host can remove them), the question being asked, the status " +
            "line; the pause menu's button (shown, and whether it reads Host Multiplayer or Players); the host's removals (sent, " +
            "pending, the blocked user IDs) and this game's own removal (times removed, the room). open: presses the pause menu's " +
            "button as the player would (the pause menu's Game Options must be showing; in a room it reads Players). remove: a row's " +
            "Remove (an actor number, or a player's name in the room), which asks first; answer: remove, block or cancel, as the " +
            "question's buttons. close: the panel's Close. unblock: lets a blocked user ID join again (the host; no button for it).",
            (Func<string, string>)PlayersTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"open\": {\"type\": \"boolean\", \"description\": \"Press the pause menu's Players button (Game Options must be showing).\"}, " +
            "\"remove\": {\"type\": \"string\", \"description\": \"A row's Remove: the player's actor number or name in the room.\"}, " +
            "\"answer\": {\"type\": \"string\", \"enum\": [\"remove\", \"block\", \"cancel\"], \"description\": \"The question's answer: Remove, Remove and block, Cancel.\"}, " +
            "\"close\": {\"type\": \"boolean\", \"description\": \"The panel's Close.\"}, " +
            "\"unblock\": {\"type\": \"string\", \"description\": \"Host: a blocked user ID to let join again.\"}}}");
    }

    private static string PlayersTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string result = null;
        if (Bool(args, "open") && PlayersPanel.Current == null)
        {
            LorebookHostButton button = LorebookHostButton.Current;
            if (button == null || !button.Shown)
            {
                throw new InvalidOperationException("the pause menu's Game Options page with the Players button is not showing");
            }

            if (button.ShownLabel != LorebookHostButton.PlayersLabel)
            {
                throw new InvalidOperationException($"the pause menu's button reads {button.ShownLabel} (in no room)");
            }

            button.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        }

        PlayersPanel panel = PlayersPanel.Current;
        string remove = Str(args, "remove");
        string answer = Str(args, "answer");
        if ((remove != null || answer != null || Bool(args, "close")) && panel == null)
        {
            throw new InvalidOperationException("the Players panel is not open (open: true)");
        }

        if (remove != null)
        {
            PlayersPanel.Row row = int.TryParse(remove, out int actor)
                ? panel.Rows.FirstOrDefault(r => r.ActorID == actor)
                : panel.Rows.FirstOrDefault(r => string.Equals(r.RoomName, remove, StringComparison.OrdinalIgnoreCase));
            if (row == null)
            {
                throw new ArgumentException($"no row for '{remove}'");
            }

            result = panel.PressRemove(row.ActorID);
        }

        switch (answer)
        {
            case null: break;
            case "remove": result = panel.Answer(remove: true, block: false); break;
            case "block": result = panel.Answer(remove: true, block: true); break;
            case "cancel": result = panel.Answer(remove: false, block: false); break;
            default: throw new ArgumentException("answer: remove, block or cancel");
        }

        if (Bool(args, "close"))
        {
            panel.Close("the control tool");
        }

        string unblock = Str(args, "unblock");
        bool? unblocked = unblock != null ? HostPacketService.Unblock(unblock) : null;

        panel = PlayersPanel.Current;
        HostPacketService service = RealtimeManager.Instance != null ? RealtimeManager.Instance.GetComponent<HostPacketService>() : null;
        LorebookHostButton pauseButton = LorebookHostButton.Current;
        List<PlayersPanel.Row> rows = panel != null ? panel.Rows.ToList() : PlayersPanel.CurrentRows();
        return Json(new
        {
            result,
            unblocked,
            open = panel != null,
            opened = PlayersPanel.Opened,
            roomLine = panel?.RoomLine,
            detailLine = panel?.DetailLine,
            status = panel?.StatusText,
            error = panel != null && panel.StatusIsError,
            question = panel?.ConfirmText,
            askingAbout = panel?.Asking?.ActorID,
            rows = rows.Select(r => new
            {
                actor = r.ActorID,
                userId = r.UserID,
                roomName = r.RoomName,
                name = r.PlainName,
                label = r.Label,
                marks = r.Marks,
                pingMs = r.PingMs,
                canRemove = r.CanRemove,
            }).ToList(),
            pauseButton = pauseButton == null ? null : new { shown = pauseButton.Shown, label = pauseButton.ShownLabel },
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
