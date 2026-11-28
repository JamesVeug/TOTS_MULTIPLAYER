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
    
    /// <summary>
    /// The multiplayer is on: the setting as it was when the game started (BUG-45). Off, <see cref="Plugin"/> applies none of
    /// the mod's patches, so a change takes effect when the game is next started, as the setting says;
    /// <see cref="Multiplayer_ActiveAfterRestart"/> is the setting now.
    /// </summary>
    public static bool Multiplayer_Active => s_ActiveAtStart;

    /// <summary>The <c>Multiplayer / Active</c> setting now, which the next start uses.</summary>
    public static bool Multiplayer_ActiveAfterRestart => m_Multiplayer_Active.Value;

    private static bool s_ActiveAtStart;



    /// <summary>The network a session runs over. Every player in a session must use the same one.</summary>
    public enum TransportType
    {
        // Listed in the Mods tab's dropdown in this order; stored by name, so the order can change.

        /// <summary>Steam lobbies and Steam's relay network, the default. Every player needs their own Steam account.</summary>
        Steam,
        /// <summary>
        /// Backlog 6.5: the players' games connect straight to the host's (UDP, LiteNetLib), by its address and
        /// <see cref="Direct_Port"/>; no service. On the internet the host forwards the port.
        /// </summary>
        Direct,
        /// <summary>Photon's cloud servers, for testing: two copies of the game on one machine, the test bot.</summary>
        Photon
    }

    /// <summary>
    /// The transport chosen in the config. The network layer is built once, when the plugin starts,
    /// so code that asks "what are we running on" must use <see cref="Plugin.ActiveTransport"/> instead.
    /// </summary>
    public static TransportType Multiplayer_Transport => TransportOverride ?? m_Multiplayer_Transport.Value;

    /// <summary>
    /// TEST AID (6.5): a transport given on the game's command line (<c>--multiplayer-transport Direct</c>), which wins over
    /// the setting for this run without changing it, so a test harness can start a copy on any transport. Null without one.
    /// </summary>
    public static TransportType? TransportOverride
    {
        get
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "--multiplayer-transport", StringComparison.OrdinalIgnoreCase)
                    && Enum.TryParse(args[i + 1], true, out TransportType transport))
                {
                    return transport;
                }
            }

            return null;
        }
    }

    /// <summary>The port a game hosting over the Direct transport listens on (6.5). Read when a room is created.</summary>
    public static int Direct_Port => m_Direct_Port.Value is > 0 and < 65536 ? m_Direct_Port.Value : 7777;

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
    private static ConfigEntry<int> m_Direct_Port;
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

    /// <summary>
    /// A-18d: the host's default on who may change a home made from now on (the host's own in a world new to this mod, and
    /// every player's new or brought home): on, everyone; off (the default), only its owner. The host applies it as it keeps
    /// the home, so a client's own setting does nothing until it hosts. Each owner changes their own at the letterbox.
    /// </summary>
    public static bool Multiplayer_EveryoneMayChangeNewHomes
    {
        get => m_Multiplayer_EveryoneMayChangeNewHomes != null && m_Multiplayer_EveryoneMayChangeNewHomes.Value;
        set
        {
            m_Multiplayer_EveryoneMayChangeNewHomes.Value = value;
            Plugin.Instance.Config.Save();
        }
    }

    private static ConfigEntry<bool> m_Multiplayer_EveryoneMayChangeNewHomes;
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

        // BACKLOG 5.7: ModdingTools' Mods tab (in the game's settings) lists the entries in the order they are bound here,
        // under the mod's name, each labelled with its key alone: it shows neither the section nor the description. So the
        // order is the one a player needs them in (what a session needs first, then preferences, then what is set once,
        // then development aids), and each key must read on its own. The descriptions are for this file and other
        // config managers. Sections and keys are what installs already have, and what the test harness writes
        // (Photon / Room Name, Photon / Player Name, Multiplayer / Transport, Debug / Spawn Test Bot); a renamed key
        // takes its old value over (Migrate).

        m_Multiplayer_Active = Bind("Multiplayer", "Active", true,
            "Turns the multiplayer on or off. Off: the mod takes no part in the game, which plays as it does without the mod: no connection to Photon or Steam, no Host Game or Multiplayer button on the main menu, no Host Multiplayer in the pause menu, no chat or network panel, and nothing of the mod in loading or saving (what the save keeps of other players, from a world played together, stays in it as it was). Requires reopening your game.");
        s_ActiveAtStart = m_Multiplayer_Active.Value;

        m_Photon_PlayerName = Bind("Photon", "Player Name", "Player",
            "Your name in the multiplayer room, on Photon and on Steam: in the room's list of players (the Lorebook's Players tab), the list of open rooms and the logs. The name over your hobbit on the other players' screens is your hobbit's own name (change it at the wardrobe); this one shows there only until your hobbit's look has reached them. The Multiplayer menu's Your name is this setting. A change reaches the room a second after you stop typing.");
        s_PlayerNameTyped = new AfterTyping(() =>
        {
            SendPlayerName();
            RoomListings.Publish();
        });
        m_Photon_PlayerName.SettingChanged += (_, _) => s_PlayerNameTyped.Changed();

        m_Photon_RoomName = Bind("Photon", "Room Name", "",
            "The name of your multiplayer room, on Photon and on Steam. It works like an invitation: Host Game (and the pause menu's Host Multiplayer) hosts a room with this name, and the players you tell it to type it in the Multiplayer menu to join you (the menu's Room name is this setting). Made up at random the first time; change it to any name you like. Leave it empty to have a new one made up.");
        EnsureRoomName();

        m_Photon_RoomPassword = Bind("Photon", "Room Password", "",
            "The password of your multiplayer room, on Photon and on Steam. Leave it empty for none: anyone who knows the room name can join the world you host. With a password, a player who joins your world must type the same one; when you join someone else's world, type theirs here (or in the Multiplayer menu). It is kept in plain text in this settings file, so do not use a password you use anywhere else. Read each time someone joins.");
        s_PasswordTyped = new AfterTyping(RoomListings.Publish);
        m_Photon_RoomPassword.SettingChanged += (_, _) => s_PasswordTyped.Changed();

        m_Photon_PublicRoom = Bind("Photon", "Public Room", false,
            "On Photon and on Steam. On: the room you host is listed in the Multiplayer menu's list of open rooms (of your region, on Photon), with your name and whether it has a password, so players can pick it instead of typing its name. Off: only players you tell the room name can find it. Changes a room you host at once.");
        m_Photon_PublicRoom.SettingChanged += (_, _) => RoomListings.Publish();

        // A list of values: a dropdown in the Mods tab. Not a range: ModdingTools builds a range as a copy of the game's
        // camera sensitivity slider and looks for a child named "Label" to write the key into, which that slider does not
        // have, so the entry would read "Camera Sensitivity" (seen 2026-11-26). At most 10 (decided by Claude, review,
        // 5.7): every hobbit's movement goes to every other game about 10 times a second through the host, so the room's
        // traffic grows with the square of its players, and no more than two have played together yet. BepInEx makes a
        // value not in the list the list's first; a saved value above the most becomes the most instead.
        int? savedMaxPlayers = int.TryParse(Orphaned("Photon", "Max Players"), out int saved) ? saved : null;
        m_Photon_MaxPlayers = m_ConfigFile.Bind("Photon", "Max Players", MaxPlayersLimit, new ConfigDescription(
            $"The most players a room you host takes, you included, on Photon and on Steam: {MinPlayersLimit} to {MaxPlayersLimit}. Applies to the next room you host.",
            new AcceptableValueList<int>(Enumerable.Range(MinPlayersLimit, MaxPlayersLimit - MinPlayersLimit + 1).ToArray())));
        if (savedMaxPlayers > MaxPlayersLimit)
        {
            m_Photon_MaxPlayers.Value = MaxPlayersLimit;
        }
        m_Photon_MaxPlayers.SettingChanged += (_, _) => ApplyMaxPlayers();

        m_Photon_EveryoneToBed = Bind("Photon", "Everyone Goes To Bed", false,
            "On Photon and on Steam, for the world you host. Off: when you (the host) go to bed, the day ends for everyone, and the others sleep beside your bed. On: the day ends when every player has gone to bed, each in a bed of their own choosing; whoever is in bed first waits for the others. Either way, everyone falls asleep where they stand at midnight. Changes a world you host at once; when you join someone else's world, theirs applies.");

        // A-18d: beside the other rule of the host's world
        m_Multiplayer_EveryoneMayChangeNewHomes = Bind("Multiplayer", "Everyone May Change New Homes", false,
            "For the world you host. Off: a home made from now on can be changed (its furniture, garden, storage and walls) only by the player it belongs to. On: by everyone. It counts for the homes other players make or bring to your world, and for your own home in a world you start or host for the first time. Each player can change who may change their own home at any time, at the letterbox's People page.");

        // 5.4: an enum entry, a dropdown in the Mods tab
        m_Multiplayer_ChatKey = Bind("Multiplayer", "Chat Key", UnityEngine.InputSystem.Key.Enter,
            "The key that opens the chat while you walk about in a multiplayer game: type your message, Enter sends it, Esc cancels. Your hobbit stands still while you type. Messages show in the bottom-left corner and in a speech bubble over the hobbit of whoever sent them, if you are close by.");

        // An enum entry: a dropdown in the Mods tab (5.10)
        m_Multiplayer_NetworkMetre = Bind("Multiplayer", "Network Metre", MetreMode.On,
            "What the small multiplayer panel in the top-right corner of the screen shows. Every choice shows your ping: how many milliseconds a message takes to go to the server and back (on Steam, to the host and back); lower is better. Off: only the ping. On: the ping, the room you are in and its number of players (or that you are offline), and who the host is. Full: everything, with every player's ping, for finding out what is wrong. Changes at once.");
        m_Multiplayer_NetworkMetre.SettingChanged += (_, _) => NetworkMetre.Refresh();

        m_Multiplayer_AppearanceSave = Bind("Multiplayer", "Appearance Save", "",
            "Which of your saves your hobbit looks like the first time you join someone else's world: its name in the game's save list (the save file's name without .tots). Leave it empty to look like the hobbit of the save Continue would load. The wardrobe then opens, so you can change your look there; in a world you have played in before, your hobbit looks as you left it. Read each time you join.");

        // An enum entry: ModdingTools shows it as a dropdown in the Mods tab of the game's settings. Steam by default and
        // Photon for testing (the user, 2026-11-26, after the Photon licence check, 6.4: Photon's terms do not clearly allow
        // shipping its SDK in a public mod). Only a fresh settings file takes the default: an install that has the entry
        // keeps its value.
        m_Multiplayer_Transport = Bind("Multiplayer", "Transport", TransportType.Steam,
            "Which network to play over. Steam (the default) uses Steam lobbies and Steam's relay network: every player needs their own Steam account, and nothing else to set up. Direct connects the players' games straight to the host's computer, with no service in between: the others join with the host's address (on the same home network, or over the internet once the host's router passes the Port setting's port to the host's computer). Photon uses Photon's servers and is for testing the mod (two copies of the game on one computer, the test bot). Everyone in a session must pick the same one. Requires reopening your game.");

        // 6.5: a number entry (a text field in the Mods tab: a value range would be a slider ModdingTools mislabels)
        m_Direct_Port = Bind("Direct", "Port", 7777,
            "Direct only. The port a world you host listens on, 1 to 65535 (7777 unless you change it). The others join with your address and this port, like 192.168.1.20:7777 (the port can be left out when it is 7777). To be joined over the internet, your router must forward this port (UDP) to your computer. Applies to the next room you host.");
        m_Direct_Port.SettingChanged += (_, _) => ApplyDirectPort();

        // Photon only, so with the Photon settings below the network's (it was the sixth entry, 5.7, while Photon was the
        // default). The value is a display name from the regions table, not a Photon region code. A default that is not in
        // the list makes BepInEx fall back to the first entry (Asia). Was "Fixed Region" (Photon's own name for it) until 5.7.
        m_Photon_FixedRegion = Bind("Photon", "Region", DefaultRegionDisplayName,
            "Photon only. Which region's server to play through. Rooms are per region, so everyone who plays together must pick the same one; a region close to all of you gives the best ping (the Multiplayer menu's Change region measures each one's). Changes at once when you are in no room; in a room, once you have left it.",
            regions.Select(a=>a.DisplayName).ToArray());
        Migrate(m_Photon_FixedRegion, "Photon", "Fixed Region");
        m_Photon_FixedRegion.SettingChanged += (_, _) => RegionSwitch.ApplyConfigured("the region setting changed").Forget();

        m_Photon_AppId = Bind("Photon", "App Id", "",
            "Photon only. Advanced. Your own Photon Realtime App Id. Leave empty to use the one built into the mod, which every player shares. All players in a session must use the same App Id. Requires reopening your game.");

        m_Multiplayer_PlayerId = Bind("Multiplayer", "Player Id", "",
            "Photon and Direct. Who you are to the worlds you join: the host's save keeps your hobbit under this ID. Made up automatically the first time; leave it alone. Every install needs its own, so never copy it to another copy of the game. Emptying it makes a new one, and you start as a new player in every world. On Steam your Steam account is used instead. Requires reopening your game.");
        EnsurePlayerId();

        m_Debug_TraceLogging = Bind("Debug", "Trace Logging", false,
            "For mod development. When turned on, the log gets detailed traces: every step of loading a save, the patched game code, the parts of each remote hobbit, and stack traces. Requires reopening your game.");

        m_Debug_SpawnTestBot = Bind("Debug", "Spawn Test Bot", false,
            "For mod development. When turned on, a simulated second player joins your room the first time a world finishes loading. It uses a second connection to the Photon server, so it only works with Multiplayer / Transport set to Photon.");

        m_Debug_HostStreamsForRemoteHobbits = Bind("Debug", "Host Streams For Remote Hobbits", true,
            "For mod development; leave it on. On: when you host, your game loads the world around every other player's hobbit, as it does around yours, so it has every place a player is in and decides what happens there. Off: your game loads only the world around your own hobbit (a test of the rules for places the host has not loaded). Applies to hobbits created after the change.");
    }

    /// <summary>The fewest and most players <c>Photon / Max Players</c> takes (5.7).</summary>
    public const int MinPlayersLimit = 2;
    public const int MaxPlayersLimit = 10;

    private static AfterTyping s_PlayerNameTyped;
    private static AfterTyping s_PasswordTyped;

    /// <summary>
    /// ModdingTools' Mods tab sets a text entry at every keystroke (its field's onValueChanged), so what a change sets off
    /// (the name sent to the server, the room's listing) waits until the typing has stopped for a second (5.7).
    /// </summary>
    private sealed class AfterTyping
    {
        private readonly Action m_Apply;
        private int m_Changes;

        public AfterTyping(Action apply)
        {
            m_Apply = apply;
        }

        public void Changed()
        {
            Wait(++m_Changes).Forget();
        }

        private async UniTaskVoid Wait(int change)
        {
            await UniTask.Delay(TimeSpan.FromSeconds(1), ignoreTimeScale: true);
            if (change != m_Changes)
            {
                return;
            }

            try
            {
                m_Apply();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
            }
        }
    }

    /// <summary>
    /// Sends this player's name to the server (and the room, if in one), as the Multiplayer menu does; not connected, it is
    /// used at the next connect.
    /// </summary>
    private static void SendPlayerName()
    {
        RealtimeService.Scripts.RealtimeManager manager = RealtimeService.Scripts.RealtimeManager.Instance;
        if (!Multiplayer_Active || manager == null || manager.Connection == null)
        {
            return;
        }

        manager.Connection.SetPlayerDetails(NetworkManager.GetLocalPlayerProperties());
    }

    /// <summary>
    /// The transport reads the most players from the live <c>RealtimeConfig</c> when it creates a room; it is copied from
    /// this entry at start (<see cref="Plugin"/>), so a change made in game is copied there too.
    /// </summary>
    private static void ApplyMaxPlayers()
    {
        RealtimeService.Scripts.RealtimeManager manager = RealtimeService.Scripts.RealtimeManager.Instance;
        if (manager != null && manager.RealtimeConfig != null)
        {
            manager.RealtimeConfig.MaxPlayers = m_Photon_MaxPlayers.Value;
        }
    }

    /// <summary>As <see cref="ApplyMaxPlayers"/>, for the Direct transport's port (6.5): the next room hosted listens on it.</summary>
    private static void ApplyDirectPort()
    {
        RealtimeService.Scripts.RealtimeManager manager = RealtimeService.Scripts.RealtimeManager.Instance;
        if (manager != null && manager.RealtimeConfig != null)
        {
            manager.RealtimeConfig.Port = Direct_Port;
        }
    }

    /// <summary>
    /// A key renamed: the value an install saved under the old one (still in the file, which BepInEx keeps as an orphaned
    /// entry until something binds it) becomes the new entry's, and the old key leaves the file.
    /// </summary>
    private static void Migrate<T>(ConfigEntry<T> entry, string oldSection, string oldKey)
    {
        try
        {
            var orphans = OrphanedEntries();
            ConfigDefinition old = new ConfigDefinition(oldSection, oldKey);
            if (orphans == null || !orphans.TryGetValue(old, out string saved))
            {
                return;
            }

            orphans.Remove(old);
            entry.SetSerializedValue(saved);
            m_ConfigFile.Save();
            UnityEngine.Debug.Log($"[Configs] {oldSection} / {oldKey} is now {entry.Definition.Section} / {entry.Definition.Key}: kept its value '{entry.GetSerializedValue()}'");
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogWarning($"[Configs] Could not take {oldSection} / {oldKey} over into {entry.Definition.Section} / {entry.Definition.Key}: {e.Message}");
        }
    }

    /// <summary>
    /// The values read from the file that nothing has bound yet (BepInEx's protected <c>ConfigFile.OrphanedEntries</c>):
    /// before an entry is bound, its saved value as written, unchecked.
    /// </summary>
    private static System.Collections.Generic.Dictionary<ConfigDefinition, string> OrphanedEntries()
    {
        return HarmonyLib.AccessTools.Property(typeof(ConfigFile), "OrphanedEntries")?.GetValue(m_ConfigFile)
            as System.Collections.Generic.Dictionary<ConfigDefinition, string>;
    }

    /// <summary>The value saved for an entry not bound yet, as written; null if none.</summary>
    private static string Orphaned(string section, string key)
    {
        try
        {
            var orphans = OrphanedEntries();
            return orphans != null && orphans.TryGetValue(new ConfigDefinition(section, key), out string saved) ? saved : null;
        }
        catch (Exception)
        {
            return null;
        }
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