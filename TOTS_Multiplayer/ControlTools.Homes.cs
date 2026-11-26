using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Multiplayer;

/// <summary>A-18's spike (<see cref="HomeSpike"/>): switch the home this game shows for another kept in memory.</summary>
internal static partial class ControlTools
{
    private static void RegisterHomes(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_home",
            "A-18's spike, a test aid offline or hosting alone: with to, this game shows another home, kept in memory (any name; " +
            "'own' is the home the world loaded with; a name not seen before is the game's new-game home). The home's furniture (placed " +
            "items inside its rooms, kept in the world tile under them) is taken out of the world and the other home's shown, with " +
            "decorating's calls; its styling (the HouseInterior scene's buffer) by unloading HouseInterior and loading it with the other " +
            "buffer. keepFurniture: switch the styling only. Without to: the homes kept, the one shown and the furniture counted in it. " +
            "Switch back to 'own' before saving: nothing of this is saved. tab: true adds a People tab to the letterbox screen from its " +
            "next opening (RB from the Letter Archive), listing this player's home and every other player's record; choosing one switches.",
            (Func<string, Task<string>>)HomeTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"to\": {\"type\": \"string\", \"description\": \"The home to show ('own', or any name).\"}, " +
            "\"tab\": {\"type\": \"boolean\", \"description\": \"Add the People tab to the letterbox screen (or false: no longer).\"}, " +
            "\"keepFurniture\": {\"type\": \"boolean\", \"description\": \"Switch the styling only.\"}}}");
    }

    private static async Task<string> HomeTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (args["tab"] != null)
        {
            MailboxPeopleTab.Enabled = Bool(args, "tab");
        }

        string to = Str(args, "to");
        if (string.IsNullOrEmpty(to))
        {
            return Json(new { home = HomeSpike.Report(), tab = MailboxPeopleTab.Report(), tabEnabled = MailboxPeopleTab.Enabled });
        }

        return Json(await HomeSpike.Switch(to, Bool(args, "keepFurniture")));
    }
}
