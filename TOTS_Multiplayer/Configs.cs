using System;
using System.Linq;
using BepInEx.Configuration;

namespace Multiplayer;

internal static class Configs
{
    // public static string Photon_AppId
    // {
    //     get => m_Photon_AppId.Value;
    //     set
    //     {
    //         m_Photon_AppId.Value = value;
    //         Plugin.Instance.Config.Save();
    //     }
    // }
    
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
        get => m_Photon_RoomName.Value;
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



    public static bool Debug_SpawnTestBot => m_Debug_SpawnTestBot.Value;

    private static ConfigEntry<bool> m_Multiplayer_Active;
    private static ConfigEntry<bool> m_Debug_SpawnTestBot;
    private static ConfigEntry<string> m_Photon_FixedRegion;
    private static ConfigEntry<string> m_Photon_PlayerName;
    private static ConfigEntry<string> m_Photon_RoomName;
    private static ConfigEntry<int> m_Photon_MaxPlayers;
    
    private static ConfigFile m_ConfigFile;
    
    public static void InitializeConfigs(ConfigFile config)
    {
        m_ConfigFile = config;
        
        m_Multiplayer_Active = Bind("Multiplayer", "Active", true, 
            "When turned on You'll be able to play online. When turned off all online functionality will be disabled. Requires reopening your game.");
        
        // The value is a display name from the regions table, not a Photon region code.
        // A default that is not in the list makes BepInEx fall back to the first entry (Asia).
        m_Photon_FixedRegion = Bind("Photon", "Fixed Region", DefaultRegionDisplayName, 
            "Which region to connect to. Regions closer to you get better ping but all players need to be on the same region.Requires reopening your game.",
            regions.Select(a=>a.DisplayName).ToArray());
        
        m_Photon_PlayerName = Bind("Photon", "Player Name", "Player", 
            "Your name when joining a game. Otherwise your name from the save will be used. Requires rejoining the game.");
            
        m_Photon_RoomName = Bind("Photon", "Room Name", "My World", 
            "The name of the room you'll be joining or creating.");
            
        m_Photon_MaxPlayers = Bind("Photon", "Max Players", 10,
            "When you create a new room this is the maximum amount of players that can be in the room at once.");

        m_Debug_SpawnTestBot = Bind("Debug", "Spawn Test Bot", false,
            "For mod development. When turned on, a simulated second player joins your room the first time a world finishes loading. It uses a second connection to the server.");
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