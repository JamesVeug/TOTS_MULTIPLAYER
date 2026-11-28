using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Multiplayer;

/// <summary>Homes (A-18b, <see cref="HomeLayer"/>, <see cref="NewHome"/>): the homes this world keeps, made and shown here.</summary>
internal static partial class ControlTools
{
    private static void RegisterHomes(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_home",
            "A-18b's homes, a test aid. Without " +
            "arguments: the home this game shows, the homestead, the base (the game's own, the host's) items switched off, and every " +
            "player record's home. make: a player record's user ID: makes them a new home, the game's starting homestead (the initial " +
            "items of the tiles under the homestead, inside it only, and a new game's stores), kept in their record; stand at the home. " +
            "to: a record's user ID, or 'own' for the game's own home: this game shows that home (its placed items, interiors, stores " +
            "and universal styles); the game's own blocks keep the host's home, so a save writes the host's home and the shown home " +
            "into its record; a client asks the host for its copy first and tells the room; with delay, the switch starts that many seconds later (a race with another game's action). choose: a People tab row's key (own, make, " +
            "home:<user ID>, none:<user ID>), as a click on it. make 'own' (or any value on a client): this player's own new home, " +
            "given to the host. tab: true shows the People tab even offline with no other player (it shows in a room, or with " +
            "other players' records).",
            (Func<string, Task<string>>)HomeTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"to\": {\"type\": \"string\", \"description\": \"A record's user ID, or 'own'.\"}, " +
            "\"make\": {\"type\": \"string\", \"description\": \"A record's user ID: make them a new home.\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"With to: seconds before the switch starts.\"}, " +
            "\"choose\": {\"type\": \"string\", \"description\": \"A People tab row's key, as a click on it.\"}, " +
            "\"tab\": {\"type\": \"boolean\", \"description\": \"Show the People tab even offline with no other player (or false).\"}}}");
    }

    private static async Task<string> HomeTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (args["tab"] != null)
        {
            MailboxPeopleTab.Forced = Bool(args, "tab");
        }

        string make = Str(args, "make");
        if (!string.IsNullOrEmpty(make))
        {
            // A client makes its own home only (as the People tab's Make a new home); the host or offline, any record's
            return Json(make == "own" || (RealtimeService.WorldActionService.InSharedWorld && !RealtimeService.WorldActionService.LocalIsHost)
                ? await NewHome.MakeOwn()
                : await NewHome.Make(make));
        }

        string choose = Str(args, "choose");
        if (!string.IsNullOrEmpty(choose))
        {
            // A row of the People tab, as a click on it (own, make, home:<user ID>, none:<user ID>)
            MailboxPeopleTab.Choose(choose);
            return Json(new { chosen = choose, tab = MailboxPeopleTab.Report() });
        }

        string to = Str(args, "to");
        if (string.IsNullOrEmpty(to))
        {
            return Json(new { home = HomeLayer.Report(), tab = MailboxPeopleTab.Report(), tabEnabled = MailboxPeopleTab.Enabled, rules = HomeRules.Report(), actions = HomeHandler.Report() });
        }

        double delay = Number(args, "delay") ?? 0.0;
        if (delay > 0.0)
        {
            // A test aid: the switch starts this many seconds from now (a race with another game's action)
            await UniTask.Delay(TimeSpan.FromSeconds(Math.Min(delay, 20.0)), ignoreTimeScale: true);
        }

        return Json(await HomeLayer.Show(string.Equals(to, "own", StringComparison.OrdinalIgnoreCase) ? null : to));
    }
}
