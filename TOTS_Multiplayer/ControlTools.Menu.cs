using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Multiplayer;

/// <summary>The main menu's multiplayer menu (5.9): open it, fill its fields as typed, press its buttons, read what it says.</summary>
internal static partial class ControlTools
{
    private static void RegisterMenu(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "menu",
            "The main menu's multiplayer menu (5.9): with open, opens it as the main menu's Multiplayer button does (joining), or with open and " +
            "host as its Host Game button does (1.12: the room's options and New Game, Continue, Load Game, hosted); name, room and password put " +
            "text into its fields as the player would type it (password \"\" empties it: no password); press presses one of its buttons (join in " +
            "the Multiplayer menu; newgame, continue, load in Host Game; back). Answers also its mode, whether the Load Game page open now " +
            "hosts the save picked (loadPageHosts) and that page's band (loadPageHint). Answers whether it is open, the fields (the password only as whether it " +
            "has text and whether the cursor is in it), the status line (and whether it is an error) and whether it is busy. A join's " +
            "outcome comes later: call again (or poll) for the status. 5.9 part 3: pickRoom picks an open room from the list as its row " +
            "does (fills the room name and joins, or asks for the password); public sets List my room publicly; page moves the list a " +
            "page (-1, 1); regions opens (true) or closes (false) the region picker, which pings every region; pingRegions pings again; " +
            "region picks a region (name or code) as its button does and moves the connection there. Answers also the open rooms " +
            "(every page) and the rows shown, the list's note, the region line, the picker's buttons and status, and the layer's state " +
            "(browsing, region pings, the region connected and the one configured).",
            (Func<string, string>)MenuTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"open\": {\"type\": \"boolean\", \"description\": \"Open the menu (main menu only).\"}, " +
            "\"host\": {\"type\": \"boolean\", \"description\": \"With open: the Host Game menu instead of the Multiplayer button's (1.12).\"}, " +
            "\"name\": {\"type\": \"string\", \"description\": \"Text for the Your name field.\"}, " +
            "\"room\": {\"type\": \"string\", \"description\": \"Text for the Room name field.\"}, " +
            "\"password\": {\"type\": \"string\", \"description\": \"Text for the Password field (5.9 part 2; empty: none).\"}, " +
            "\"press\": {\"type\": \"string\", \"enum\": [\"join\", \"newgame\", \"continue\", \"load\", \"back\"], \"description\": \"A button to press (join: the Multiplayer menu; newgame, continue, load: Host Game).\"}, " +
            "\"pickRoom\": {\"type\": \"string\", \"description\": \"An open room's name: picks its row in the list (5.9 part 3).\"}, " +
            "\"public\": {\"type\": \"boolean\", \"description\": \"List my room publicly when I host (the Public Room setting).\"}, " +
            "\"everyoneToBed\": {\"type\": \"boolean\", \"description\": \"Everyone goes to bed to end the day, when I host (A-13, the Everyone Goes To Bed setting).\"}, " +
            "\"page\": {\"type\": \"integer\", \"description\": \"Move the room list by this many pages.\"}, " +
            "\"regions\": {\"type\": \"boolean\", \"description\": \"Open (true) or close (false) the region picker (Photon).\"}, " +
            "\"pingRegions\": {\"type\": \"boolean\", \"description\": \"Ping every region again (the picker's Ping again).\"}, " +
            "\"region\": {\"type\": \"string\", \"description\": \"Pick a region by name or code (the picker's button); the connection moves there.\"}}}");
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

            menu = MultiplayerMenu.Open(FrontEndMainMenuPagePatches.MainMenuPage, Bool(args, "host") ? MultiplayerMenu.Mode.Host : MultiplayerMenu.Mode.Join);
        }

        string name = Str(args, "name");
        string room = Str(args, "room");
        string password = args["password"]?.Type == JTokenType.String ? (string)args["password"] : null;
        string press = Str(args, "press");
        string pickRoom = Str(args, "pickRoom");
        bool? listPublic = args["public"]?.Type == JTokenType.Boolean ? (bool)args["public"] : null;
        bool? everyoneToBed = args["everyoneToBed"]?.Type == JTokenType.Boolean ? (bool)args["everyoneToBed"] : null;
        int? page = args["page"]?.Type == JTokenType.Integer ? (int)args["page"] : null;
        bool? regions = args["regions"]?.Type == JTokenType.Boolean ? (bool)args["regions"] : null;
        bool pingRegions = Bool(args, "pingRegions");
        string region = Str(args, "region");
        if ((name != null || room != null || password != null || press != null || pickRoom != null || listPublic != null || everyoneToBed != null || page != null
             || regions != null || pingRegions || region != null) && menu == null)
        {
            throw new InvalidOperationException("the multiplayer menu is not open (open: true)");
        }

        menu?.Fill(name, room, password);
        if (listPublic != null) { menu.PressPublic(listPublic); }
        if (everyoneToBed != null) { menu.PressEveryoneToBed(everyoneToBed); }
        if (page != null) { menu.PressPage(page.Value); }
        if (regions == true) { menu.OpenRegionPicker(); }
        if (regions == false) { menu.CloseRegionPicker(); }
        if (pingRegions) { menu.PressPingAgain(); }
        if (region != null) { menu.PressRegion(region); }
        if (pickRoom != null) { menu.PressRoom(pickRoom); }
        switch (press)
        {
            case null: break;
            case "join": menu.PressJoin(); break;
            case "newgame": menu.PressHostNewGame(); break;
            case "continue": menu.PressHostContinue(); break;
            case "load": menu.PressHostLoad(); break;
            case "back": menu.PressBack(); break;
            default: throw new ArgumentException("press: join, newgame, continue, load or back");
        }

        menu = MultiplayerMenu.Current;
        RealtimeService.Scripts.IRoomBrowser browser = RoomListings.Browser;
        RealtimeService.Scripts.IRegionPinger pinger = RegionSwitch.Pinger;
        return Json(new
        {
            open = menu != null,
            mode = menu?.CurrentMode.ToString(),
            loadPageHosts = FrontEndMainMenuPagePatches.HostingLoadPageOpen,
            loadPageHint = HostLoadPageHint.Text,
            name = menu?.NameText,
            room = menu?.RoomText,
            hasPassword = menu != null && menu.HasPasswordText,
            passwordSelected = menu != null && menu.PasswordSelected,
            status = menu?.StatusText,
            error = menu != null && menu.StatusIsError,
            busy = menu != null && menu.Busy,
            steamKeyboard = SteamTextInput.Report(),
            selected = UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject != null
                ? UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject.name
                : null,
            fieldFocused = menu?.FocusedField,
            publicLabel = menu?.PublicLabel,
            everyoneToBedLabel = menu?.EveryoneToBedLabel,
            list = menu == null ? null : new
            {
                hint = menu.ListHint,
                note = menu.ListNote,
                page = menu.ListPage,
                pageLine = menu.PageLine,
                rooms = menu.Rooms.Select(r => new
                {
                    name = r.Name,
                    host = r.Get(RoomListings.KeyHost),
                    players = r.PlayerCount,
                    maxPlayers = r.MaxPlayers,
                    open = r.IsOpen,
                    password = RoomListings.HasPassword(r),
                    version = r.Get(RoomListings.KeyVersion),
                }).ToList(),
                rows = menu.RowsShown.Select(r => new { r.room, r.name, r.detail, r.enabled }).ToList(),
                regionLine = menu.RegionLine,
            },
            regionPicker = menu == null || !menu.RegionPickerOpen ? null : new
            {
                status = menu.RegionStatus,
                buttons = menu.RegionButtons.Select(b => new { b.region, b.label, b.enabled }).ToList(),
            },
            layer = new
            {
                browsing = browser != null && browser.IsBrowsing,
                listUpdatedUtc = browser == null || browser.ListUpdatedUtc == DateTime.MinValue ? null : browser.ListUpdatedUtc.ToString("o"),
                listedRooms = browser?.GetListedRooms().Count,
                regionConnected = pinger?.ConnectedRegion,
                regionUsed = RegionSwitch.UsedRegion,
                regionConfigured = Plugin.ActiveTransport == Configs.TransportType.Photon ? Configs.Photon_FixedRegion.Code : null,
                regionSwitching = RegionSwitch.Switching,
                pinging = pinger != null && pinger.IsPingingRegions,
                pingError = pinger?.RegionPingError,
                pings = pinger?.GetRegionPings().Select(r => new { code = r.Code, ms = r.PingMs }).ToList(),
            },
            config = new { playerName = Configs.Photon_PlayerName, roomName = Configs.Photon_RoomName, roomPasswordSet = RoomPassword.IsSet, publicRoom = Configs.Photon_PublicRoom, everyoneToBed = Configs.Photon_EveryoneToBed },
            world = WorldState(),
        });
    }
}
