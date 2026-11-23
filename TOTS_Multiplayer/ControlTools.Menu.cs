using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Multiplayer;

/// <summary>The main menu's multiplayer menu (5.9): open it, fill its fields as typed, press its buttons, read what it says.</summary>
internal static partial class ControlTools
{
    private static void RegisterMenu(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "menu",
            "The main menu's multiplayer menu (5.9): with open, opens it as the main menu's Multiplayer button does; name, room and password put " +
            "text into its fields as the player would type it (password \"\" empties it: no password); press presses one of its buttons (join, " +
            "continue = Host: Continue, load = Host: Load Game, back). Answers whether it is open, the fields (the password only as whether it " +
            "has text and whether the cursor is in it), the status line (and whether it is an error) and whether it is busy. A join's " +
            "outcome comes later: call again (or poll) for the status.",
            (Func<string, string>)MenuTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"open\": {\"type\": \"boolean\", \"description\": \"Open the menu (main menu only).\"}, " +
            "\"name\": {\"type\": \"string\", \"description\": \"Text for the Your name field.\"}, " +
            "\"room\": {\"type\": \"string\", \"description\": \"Text for the Room name field.\"}, " +
            "\"password\": {\"type\": \"string\", \"description\": \"Text for the Password field (5.9 part 2; empty: none).\"}, " +
            "\"press\": {\"type\": \"string\", \"enum\": [\"join\", \"continue\", \"load\", \"back\"], \"description\": \"A button to press.\"}}}");
    }

    private static string MenuTool(string argsJson)
    {
        JObject args = Args(argsJson);
        MultiplayerMenu menu = MultiplayerMenu.Current;
        if (Bool(args, "open") && menu == null)
        {
            if (FrontEndMainMenuPagePatches.MainMenuPage == null || WorldState() != "FrontEnd")
            {
                throw new InvalidOperationException($"not in the main menu ({WorldState()})");
            }

            menu = MultiplayerMenu.Open(FrontEndMainMenuPagePatches.MainMenuPage);
        }

        string name = Str(args, "name");
        string room = Str(args, "room");
        string password = args["password"]?.Type == JTokenType.String ? (string)args["password"] : null;
        string press = Str(args, "press");
        if ((name != null || room != null || password != null || press != null) && menu == null)
        {
            throw new InvalidOperationException("the multiplayer menu is not open (open: true)");
        }

        menu?.Fill(name, room, password);
        switch (press)
        {
            case null: break;
            case "join": menu.PressJoin(); break;
            case "continue": menu.PressHostContinue(); break;
            case "load": menu.PressHostLoad(); break;
            case "back": menu.PressBack(); break;
            default: throw new ArgumentException("press: join, continue, load or back");
        }

        menu = MultiplayerMenu.Current;
        return Json(new
        {
            open = menu != null,
            name = menu?.NameText,
            room = menu?.RoomText,
            hasPassword = menu != null && menu.HasPasswordText,
            passwordSelected = menu != null && menu.PasswordSelected,
            status = menu?.StatusText,
            error = menu != null && menu.StatusIsError,
            busy = menu != null && menu.Busy,
            config = new { playerName = Configs.Photon_PlayerName, roomName = Configs.Photon_RoomName, roomPasswordSet = RoomPassword.IsSet },
            world = WorldState(),
        });
    }
}
