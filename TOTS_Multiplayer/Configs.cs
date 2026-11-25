using System;
using System.Linq;
using BepInEx.Configuration;
using Cysharp.Threading.Tasks;

namespace Multiplayer;

internal static class Configs
{
    // The Photon application every install uses unless the player sets their own
    private const string DefaultPhotonAppId = "fb102f09-dafd-439a-8690-8857e64c7f9f";

    public static string Photon_AppId
    {
        get
        {
            string configured = m_Photon_AppId.Value;
            return string.IsNullOrWhiteSpace(configured) ? DefaultPhotonAppId : configured.Trim();
        }
    }
    
    public static PhotonRegion Photon_FixedRegion
    {
        get => regions.FirstOrDefault(a=>a.DisplayName.Equals(m_Photon_FixedRegion.Value)) ?? regions[0];
        set
        {
            m_Photon_FixedRegion.Value = value.DisplayName;
            Plugin.Instance.Config.Save();
        }
    }

    // public static string Photon_EmptyRoomTTL
    // {
    //     get => m_Photon_EmptyRoomTTL.Value;
    //     set
    //     {
    //         m_Photon_EmptyRoomTTL.Value = value;
    //         Plugin.Instance.Config.Save();
    //     }
    // }
    //
    // public static string Photon_PlayerTTL
    // {
    //     get => m_Photon_PlayerTTL.Value;
    //     set
    //     {
    //         m_Photon_PlayerTTL.Value = value;
    //         Plugin.Instance.Config.Save();
    //     }
    // }

    public static int Photon_MaxPlayers
    {
        get => m_Photon_MaxPlayers.Value;
        set
        {
            m_Photon_MaxPlayers.Value = value;
            Plugin.Instance.Config.Save();
        }
    }
    
    public static string Photon_PlayerName
    {
        get => m_Photon_PlayerName.Value;
        set
        {
            m_Photon_PlayerName.Value = value;
            Plugin.Instance.Config.Save();
        }
    }
    
    public static string Photon_RoomName
    {
        get => (m_Photon_RoomName.Value ?? "").Trim();
        set
        {
            m_Photon_RoomName.Value = value;
            Plugin.Instance.Config.Save();
        }
    }
    
    public static bool Multiplayer_Active
    {
        get => m_Multiplayer_Active.Value;
        set
        {
            m_Multiplayer_Active.Value = value;
            Plugin.Instance.Config.Save();
        }
    }



    /// <summary>The network a session runs over. Every player in a session must use the same one.</summary>
    public enum TransportType
    {
        /// <summary>Photon's cloud servers. Works without Steam, and is what the test bot uses.</summary>
        Photon,
        /// <summary>Steam lobbies and Steam's relay network. Every player needs their own Steam account.</summary>
        Steam
    }

    /// <summary>
    /// The transport chosen in the config. The network layer is built once, when the plugin starts,
    /// so code that asks "what are we running on" must use <see cref="Plugin.ActiveTransport"/> instead.
    /// </summary>
    public static TransportType Multiplayer_Transport => m_Multiplayer_Transport.Value;

    /// <summary>
    /// This install's player ID: the user ID it connects to Photon with, generated once and kept in the config,
    /// so a player is the same player in every session and every room (per-player save data is filed under it).
    /// Not used on Steam, where the user ID is the Steam ID.
    /// </summary>
    public static string Multiplayer_PlayerId => (m_Multiplayer_PlayerId.Value ?? "").Trim();

    /// <summary>
    /// The save whose hobbit this player looks like in someone else's world (G-08): a name from the game's save list (the
    /// file name without .tots). Empty: the save Continue would load.
    /// </summary>
    public static string Multiplayer_AppearanceSave
    {
        get => (m_Multiplayer_AppearanceSave?.Value ?? "").Trim();
        set
        {
            m_Multiplayer_AppearanceSave.Value = value ?? "";
            Plugin.Instance.Config.Save();
        }
    }

    /// <summary>How much the network metre in the top-right corner shows (BACKLOG 5.10). Every mode shows this game's ping.</summary>
    public enum MetreMode
    {
        /// <summary>The ping, one small line.</summary>
        Off,
        /// <summary>The ping, the room (name, players) or "offline", and the host.</summary>
        On,
        /// <summary>Everything: the connection's state, every player with their ping, the test bots.</summary>
        Full
    }

    /// <summary>5.10: read every time the metre draws; a change applies at once.</summary>
    public static MetreMode Multiplayer_NetworkMetre
    {
        get => m_Multiplayer_NetworkMetre != null ? m_Multiplayer_NetworkMetre.Value : MetreMode.On;
        set
        {
            m_Multiplayer_NetworkMetre.Value = value;
            Plugin.Instance.Config.Save();
        }
    }

    /// <summary>5.4: the key that opens the chat field (keyboard only); read every frame, so a change applies at once.</summary>
    public static UnityEngine.InputSystem.Key Multiplayer_ChatKey =>
        m_Multiplayer_ChatKey != null && m_Multiplayer_ChatKey.Value != UnityEngine.InputSystem.Key.None ? m_Multiplayer_ChatKey.Value : UnityEngine.InputSystem.Key.Enter;

    public static bool Debug_SpawnTestBot => m_Debug_SpawnTestBot.Value;

    /// <summary>Detailed traces for mod development: save loading step by step, patched IL, remote hobbit components, stack traces.</summary>
    public static bool Debug_TraceLogging => m_Debug_TraceLogging != null && m_Debug_TraceLogging.Value;

    /// <summary>
    /// The host loads the world's areas around each remote hobbit, as around its own, so every area a player stands in
    /// is one the host has loaded and decides for (G-06). Off is a test aid for the rules of areas the host has not
    /// loaded. Read when a remote hobbit is created; clients never stream for remote hobbits.
    /// </summary>
    public static bool Debug_HostStreamsForRemoteHobbits
    {
        get => m_Debug_HostStreamsForRemoteHobbits == null || m_Debug_HostStreamsForRemoteHobbits.Value;
        set => m_Debug_HostStreamsForRemoteHobbits.Value = value;
    }

    private static ConfigEntry<bool> m_Multiplayer_Active;
    private static ConfigEntry<TransportType> m_Multiplayer_Transport;
    private static ConfigEntry<string> m_Multiplayer_PlayerId;
    private static ConfigEntry<string> m_Multiplayer_AppearanceSave;
    private static ConfigEntry<MetreMode> m_Multiplayer_NetworkMetre;
    private static ConfigEntry<UnityEngine.InputSystem.Key> m_Multiplayer_ChatKey;
    private static ConfigEntry<bool> m_Debug_SpawnTestBot;
    /// <summary>5.9 part 2: the password of the room this game hosts or joins (trimmed); empty for none.</summary>
    public static string Photon_RoomPassword
    {
        get => (m_Photon_RoomPassword?.Value ?? "").Trim();
        set
        {
            m_Photon_RoomPassword.Value = value ?? "";
            Plugin.Instance.Config.Save();
        }
    }

    /// <summary>
    /// 5.9 part 3: the room this game hosts is listed in every room list of its region (public), or found by its name only
    /// (private, the default). <see cref="RoomListings"/>.
    /// </summary>
    public static bool Photon_PublicRoom
    {
        get => m_Photon_PublicRoom != null && m_Photon_PublicRoom.Value;
        set
        {
            m_Photon_PublicRoom.Value = value;
            Plugin.Instance.Config.Save();
        }
    }

    /// <summary>
    /// A-13: in the room this game hosts, the day ends when every player is in bed (G-19's rule), instead of when the host
    /// goes to bed (G-23's, the default). The host's setting is the room's: it goes to every game in the host's clock
    /// (<c>ClockState.EveryoneToBed</c>), so a client's own setting does nothing until it hosts. Changes a room hosted now at once.
    /// </summary>
    public static bool Photon_EveryoneToBed
    {
        get => m_Photon_EveryoneToBed != null && m_Photon_EveryoneToBed.Value;
        set
        {
            m_Photon_EveryoneToBed.Value = value;
            Plugin.Instance.Config.Save();
        }
    }

    /// <summary>Photon's regions: what the config entry offers, by display name.</summary>
    public static System.Collections.Generic.IReadOnlyList<PhotonRegion> PhotonRegions => regions;

    private static ConfigEntry<bool> m_Photon_EveryoneToBed;
    private static ConfigEntry<bool> m_Photon_PublicRoom;
    private static ConfigEntry<bool> m_Debug_TraceLogging;
    private static ConfigEntry<bool> m_Debug_HostStreamsForRemoteHobbits;
    private static ConfigEntry<string> m_Photon_RoomPassword;
    private static ConfigEntry<string> m_Photon_FixedRegion;
    private static ConfigEntry<string> m_Photon_PlayerName;
    private static ConfigEntry<string> m_Photon_RoomName;
    private static ConfigEntry<string> m_Photon_AppId;
    private static ConfigEntry<int> m_Photon_MaxPlayers;
    
    private static ConfigFile m_ConfigFile;
    
    public static void InitializeConfigs(ConfigFile config)
    {
        m_ConfigFile = config;
        
        m_Multiplayer_Active = Bind("Multiplayer", "Active", true, 
            "When turned on You'll be able to play online. When turned off all online functionality will be disabled. Requires reopening your game.");

        // An enum entry: ModdingTools shows it as a dropdown in the Mods tab of the game's settings
        m_Multiplayer_Transport = Bind("Multiplayer", "Transport", TransportType.Photon,
            "Which network to play over. Photon uses Photon's servers and is the one the test bot works with. Steam uses Steam lobbies and Steam's relay network, and needs every player to have their own Steam account. Everyone in a session must pick the same one. Requires reopening your game.");

        m_Multiplayer_PlayerId = Bind("Multiplayer", "Player Id", "",
            "Photon only. Who you are to the worlds you join: the host's save keeps your hobbit under this ID. Made up automatically the first time; leave it alone. Every install needs its own, so never copy it to another copy of the game. Emptying it makes a new one, and you start as a new player in every world. On Steam your Steam account is used instead. Requires reopening your game.");
        EnsurePlayerId();

        m_Multiplayer_AppearanceSave = Bind("Multiplayer", "Appearance Save", "",
            "Which of your saves your hobbit looks like when you join someone else's game: its name in the game's save list (the save file's name without .tots). Leave it empty to look like the hobbit of the save Continue would load. Read each time you join.");

        // An enum entry: a dropdown in the Mods tab (5.10)
        m_Multiplayer_NetworkMetre = Bind("Multiplayer", "Network Metre", MetreMode.On,
            "What the small multiplayer panel in the top-right corner of the screen shows. Every choice shows your ping: how many milliseconds a message takes to go to the server and back (on Steam, to the host and back); lower is better. Off: only the ping. On: the ping, the room you are in and its number of players (or that you are offline), and who the host is. Full: everything, with every player's ping, for finding out what is wrong. Changes at once.");
        m_Multiplayer_NetworkMetre.SettingChanged += (_, _) => NetworkMetre.Refresh();

        // 5.4: an enum entry, a dropdown in the Mods tab
        m_Multiplayer_ChatKey = Bind("Multiplayer", "Chat Key", UnityEngine.InputSystem.Key.Enter,
            "The key that opens the chat while you walk about in a multiplayer game: type your message, Enter sends it, Esc cancels. Your hobbit stands still while you type. Messages show in the bottom-left corner and in a speech bubble over the hobbit of whoever sent them, if you are close by.");

        // The settings below are in the Photon section for historical reasons. Player Name, Room Name and
        // Max Players apply to both transports; renaming the section would throw away every player's values.

        // The value is a display name from the regions table, not a Photon region code.
        // A default that is not in the list makes BepInEx fall back to the first entry (Asia).
        m_Photon_FixedRegion = Bind("Photon", "Fixed Region", DefaultRegionDisplayName,
            "Photon only. Which region's server to play through. Rooms are per region, so everyone who plays together must pick the same one; a region close to all of you gives the best ping (the Multiplayer menu measures each region's ping). Takes effect at once when you are not in a room; in a room, once you have left it.",
            regions.Select(a=>a.DisplayName).ToArray());
        m_Photon_FixedRegion.SettingChanged += (_, _) => RegionSwitch.ApplyConfigured("the region setting changed").Forget();

        m_Photon_PlayerName = Bind("Photon", "Player Name", "Player",
            "Your name in the room, on Photon and on Steam: the room's player list and the logs. The name over your hobbit on the other players' screens is your hobbit's own name (change it at the wardrobe); this one shows there only until your hobbit's look has reached them.");

        m_Photon_RoomName = Bind("Photon", "Room Name", "",
            "The name of your multiplayer room, on Photon and on Steam. It works like an invitation: loading a save hosts a room with this name, and the Multiplayer button joins the room with this name. Everyone who wants to play together must use the same name (and, on Photon, the same region). Leave it empty to have a random name generated.");
        EnsureRoomName();

        m_Photon_RoomPassword = Bind("Photon", "Room Password", "",
            "The password of your multiplayer room, on Photon and on Steam. Leave it empty for none: anyone who knows the room name can join the world you host. With a password, a player who joins your world must type the same one; when you join someone else's world, type theirs here (or in the Multiplayer menu). It is kept in plain text in this settings file, so do not use a password you use anywhere else. Read each time someone joins.");

        m_Photon_PublicRoom = Bind("Photon", "Public Room", false,
            "On Photon and on Steam. On: the room you host is listed in the Multiplayer menu's list of open rooms (of your region, on Photon), with your name and whether it has a password, so players can pick it instead of typing its name. Off: only players you tell the room name can find it. Changes a room you host at once.");
        m_Photon_PublicRoom.SettingChanged += (_, _) => RoomListings.Publish();
        m_Photon_RoomPassword.SettingChanged += (_, _) => RoomListings.Publish();
        m_Photon_PlayerName.SettingChanged += (_, _) => RoomListings.Publish();

        m_Photon_EveryoneToBed = Bind("Photon", "Everyone Goes To Bed", false,
            "On Photon and on Steam, for the world you host. Off: when you (the host) go to bed, the day ends for everyone, and the others sleep beside your bed. On: the day ends when every player has gone to bed, each in a bed of their own choosing; whoever is in bed first waits for the others. Either way, everyone falls asleep where they stand at midnight. Changes a world you host at once; when you join someone else's world, theirs applies.");

        m_Photon_AppId = Bind("Photon", "App Id", "",
            "Photon only. Advanced. Your own Photon Realtime App Id. Leave empty to use the one built into the mod, which every player shares. All players in a session must use the same App Id. Requires reopening your game.");

        m_Photon_MaxPlayers = Bind("Photon", "Max Players", 10,
            "When you create a new room this is the maximum amount of players that can be in the room at once, on Photon and on Steam.");

        m_Debug_TraceLogging = Bind("Debug", "Trace Logging", false,
            "For mod development. When turned on, the log gets detailed traces: every step of loading a save, the patched game code, the parts of each remote hobbit, and stack traces. Requires reopening your game.");

        m_Debug_SpawnTestBot = Bind("Debug", "Spawn Test Bot", false,
            "For mod development. When turned on, a simulated second player joins your room the first time a world finishes loading. It uses a second connection to the Photon server, so it only works with Multiplayer / Transport set to Photon.");

        m_Debug_HostStreamsForRemoteHobbits = Bind("Debug", "Host Streams For Remote Hobbits", true,
            "For mod development; leave it on. On: when you host, your game loads the world around every other player's hobbit, as it does around yours, so it has every place a player is in and decides what happens there. Off: your game loads only the world around your own hobbit (a test of the rules for places the host has not loaded). Applies to hobbits created after the change.");
    }

    // The default this entry had while it was unused. Every install had it, so it must not be used as a room name.
    private const string LegacyDefaultRoomName = "My World";

    /// <summary>
    /// Gives this install its own room name if it does not have one yet.
    /// Rooms are joined by name only, so a name shared by every install would put strangers in one room.
    /// </summary>
    private static void EnsureRoomName()
    {
        string roomName = m_Photon_RoomName.Value;
        if (string.IsNullOrWhiteSpace(roomName) || roomName == LegacyDefaultRoomName)
        {
            m_Photon_RoomName.Value = Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();
        }
    }

    /// <summary>
    /// Gives this install its own player ID if it does not have one yet. Without one, Photon's server would make up
    /// a new user ID at every connection, and a returning player would never be matched to their saved record.
    /// </summary>
    private static void EnsurePlayerId()
    {
        if (string.IsNullOrWhiteSpace(m_Multiplayer_PlayerId.Value))
        {
            m_Multiplayer_PlayerId.Value = Guid.NewGuid().ToString("N");
        }
    }

    private static ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description)
	{
		return m_ConfigFile.Bind(section, key, defaultValue, new ConfigDescription(description, null, Array.Empty<object>()));
	}

    private static ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description, T[] choices) where T : IEquatable<T>
    {
        return m_ConfigFile.Bind(section, key, defaultValue, new ConfigDescription(description, new AcceptableValueList<T>(choices)));
    }

    private const string DefaultRegionDisplayName = "USA, East";

    private readonly static PhotonRegion[] regions = new PhotonRegion[]
    {
        new PhotonRegion("Asia", "asia"),
        new PhotonRegion("Australia", "au"),
        new PhotonRegion("Canada, East", "cae"),
        new PhotonRegion("Chinese Mainland", "cn"),
        new PhotonRegion("Europe", "eu"),
        new PhotonRegion("Hong Kong", "hk"),
        new PhotonRegion("India", "in"),
        new PhotonRegion("Russia", "ru"),
        new PhotonRegion("Russia, East", "rue"),
        new PhotonRegion("Japan", "jp"),
        new PhotonRegion("South Africa", "za"),
        new PhotonRegion("South America", "sa"),
        new PhotonRegion("South Korea", "kr"),
        new PhotonRegion("Turkey", "tr"),
        new PhotonRegion("United Arab Emirates", "uae"),
        new PhotonRegion("USA, East", "us"),
        new PhotonRegion("USA, West", "usw"),
        new PhotonRegion("USA, South Central", "ussc"),

    };
    public class PhotonRegion
    {
        public string DisplayName;
        public string Code;

        public PhotonRegion(string displayName, string code)
        {
            DisplayName = displayName;
            Code = code;
        }
    }
}