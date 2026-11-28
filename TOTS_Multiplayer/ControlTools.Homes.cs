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
            "A-18b's homes, a test aid offline or hosting alone (serving a home to another player's game is the next slice). Without " +
            "arguments: the home this game shows, the homestead, the base (the game's own, the host's) items switched off, and every " +
            "player record's home. make: a player record's user ID: makes them a new home, the game's starting homestead (the initial " +
            "items of the tiles under the homestead, inside it only, and a new game's stores), kept in their record; stand at the home. " +
            "to: a record's user ID, or 'own' for the game's own home: this game shows that home (its placed items, interiors, stores " +
            "and universal styles); the game's own blocks keep the host's home, so a save writes the host's home and the shown home " +
            "into its record. tab: true adds the People tab to the letterbox screen from its next opening (RB from the Letter Archive).",
            (Func<string, Task<string>>)HomeTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"to\": {\"type\": \"string\", \"description\": \"A record's user ID, or 'own'.\"}, " +
            "\"make\": {\"type\": \"string\", \"description\": \"A record's user ID: make them a new home.\"}, " +
            "\"tab\": {\"type\": \"boolean\", \"description\": \"Add the People tab to the letterbox screen (or false: no longer).\"}}}");
    }

    private static async Task<string> HomeTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (args["tab"] != null)
        {
            MailboxPeopleTab.Enabled = Bool(args, "tab");
        }

        string make = Str(args, "make");
        if (!string.IsNullOrEmpty(make))
        {
            return Json(await NewHome.Make(make));
        }

        string to = Str(args, "to");
        if (string.IsNullOrEmpty(to))
        {
            return Json(new { home = HomeLayer.Report(), tab = MailboxPeopleTab.Report(), tabEnabled = MailboxPeopleTab.Enabled });
        }

        return Json(await HomeLayer.Show(string.Equals(to, "own", StringComparison.OrdinalIgnoreCase) ? null : to));
    }
}
