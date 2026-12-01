using System.Collections.Generic;
using RealtimeService.Events;
using RealtimeService.Scripts;
using TOTS_ModdingTools;
using TotS;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Replaces the save/load system for the PlayerManager
/// We save all data for all players
/// 
/// PlayerManager.ReadSaveGame
/// NetworkPlayerSaveDataManager.ReadSaveGame
///
/// The household inventories (Tools, Storage, ChickenTrough, Mailbox, Pantry, Quest, Recipes) belong to the game's
/// InventoryManager, which saves and loads them itself. This class must never hold, clear or read into one of them:
/// doing so wiped them from saves that have no multiplayer block.
/// </summary>
public partial class NetworkPlayerSaveDataManager : MonoBehaviour, ISaveGameSystem
{
    public static NetworkPlayerSaveDataManager Instance { get; private set; }
    
    public List<NetworkPlayerData> AllPlayerData = new List<NetworkPlayerData>();
    
    // 2 (G-14): each record ends with whether it holds the player's inventory; 3 (A-07) then its fishing counters; 4 (A-05)
    // then its mail; ... 9 (A-20); 10 (BUG-97): each record and the later parts with their length (PlayerRecordsBlock)
    public int GetSystemVersion => BlockVersion; // 10 (BUG-97): lengths before the records; a kept block keeps its own
    public string GetSystemKey => "NetworkPlayerSaveData";

    // ModdedSaveManager keeps every system it is given in a list for good, so it gets this one exactly once
    private static bool s_AddedToModdedSaveManager;

    private void Awake()
    {
        Instance = this;
        NetworkEvents<PlayerStatusNetworkEvent>.Listen(OnNetworkPlayerEvent);
        NetworkEvents<PlayerListChangedNetworkEvent>.Listen(OnNetworkPlayerListEvent);
        NetworkEvents<RoomStatusChangedNetworkEvent>.Listen(OnRoomStatusEvent);
    }

    private void OnDestroy()
    {
        NetworkEvents<PlayerStatusNetworkEvent>.Ignore(OnNetworkPlayerEvent);
        NetworkEvents<PlayerListChangedNetworkEvent>.Ignore(OnNetworkPlayerListEvent);
        NetworkEvents<RoomStatusChangedNetworkEvent>.Ignore(OnRoomStatusEvent);
        if (Instance == this)
        {
            Instance = null;
        }
    }

    /// <summary>
    /// Called every time a world's InventoryManager is enabled.
    /// There is one NetworkPlayerSaveDataManager for the life of the plugin; it is created on first use and
    /// (re)registered with the game's SaveGameManager for the new world. If the save has already been read,
    /// the game replays PreRead / Read / PostRead on it straight away, as it does for its own late systems.
    /// </summary>
    public static void Register()
    {
        if (Instance == null)
        {
            Plugin.Instance.gameObject.AddComponent<NetworkPlayerSaveDataManager>(); // Awake sets Instance
        }

        if (!s_AddedToModdedSaveManager)
        {
            s_AddedToModdedSaveManager = true;
            ModdedSaveManager.AddCustomSaveSystem(Instance); // adds it to the SaveGameManager as well
        }
        else if (SaveGameManager.Exists)
        {
            SaveGameManager.Instance.AddSystem(Instance);
        }
    }

    /// <summary>
    /// Called when the world's InventoryManager is disabled. The save block read from the file stays in the
    /// SaveGameManager and is written back untouched while this system is not registered.
    /// </summary>
    public static void Unregister()
    {
        if (Instance == null)
        {
            return;
        }

        // The remote hobbits live under a persistent object, so they have to be taken down with the world
        Instance.RemoveAllRemotePlayers();
        Instance.OwnInventoryApplied = false;
        Instance.OwnInventoryIsNew = false;
        Instance.OwnMailApplied = false;
        Instance.ClearKept(); // BUG-97: the next world's read decides again
        PlayerMail.ResetWorld();
        TaleLetters.ResetWorld();
        PlayerProgress.ResetWorld();
        OwnToolsAndRecipes.ResetWorld();
        HomeLayer.ResetWorld();

        if (SaveGameManager.Exists)
        {
            SaveGameManager.Instance.RemoveSystem(Instance);
        }
    }

    public static void CreateLocalPlayer(PlayerManager.PlayerData playerData)
    {
        Debug.Log("Creating local player");
        Quaternion rotation = Quaternion.Euler(0f, playerData.Rotation, 0f);
        PlayerManager.Instance.InitializePlayer(playerData.Position, rotation);
        PlayerManager.Instance.SetPlayerName(playerData.PlayerName);
    }


    /// <summary>
    /// Makes another player's hobbit. It stands where their record says (G-21, BUG-64: where it stood when they left, or in
    /// the save this world was read from), else at the world's spawn point (a player new to this world). The host's join
    /// snapshot writes the joiner's record from this hobbit, so this is where their own game puts them.
    /// </summary>
    public Player CreateRemotePlayer(NetworkPlayerData data, RealtimeService.Player realtimePlayer = null)
    {
        string dataUserID = data.UserID;
        Location spawnLocation;
        if (data.PositionKnown && data.PlayerData != null)
        {
            spawnLocation = new Location(data.PlayerData.Position, Quaternion.Euler(0f, data.PlayerData.Rotation, 0f));
            Debug.Log($"Creating remote player for user: {dataUserID}, where their record says ({spawnLocation.Position})");
        }
        else
        {
            spawnLocation = PlayerManager.Instance.GetPlayerSpawnLocation();
            Debug.Log($"Creating remote player for user: {dataUserID}, at the spawn point ({spawnLocation.Position}): new to this world");
        }

        // Instantiated under an inactive parent so that nothing on the hobbit wakes up yet.
        // The RemotePlayer marker has to be on it before Player.Awake runs, or the game's Player would
        // see a second hobbit and destroy it (see Player_Patches).
        GameObject temp = new GameObject();
        temp.SetActive(false);

        GameObject instantiate = Instantiate(PlayerManager.Instance.m_PlayerPrefab, spawnLocation.Position, spawnLocation.Rotation, temp.transform);
        Debug.Log("Remote Hobbit created: " + instantiate.name);
        Player player = instantiate.GetComponent<Player>();
        instantiate.AddComponent<RemotePlayer>().SetPlayer(player, dataUserID, realtimePlayer);

        // Wake it up first: this runs Awake and OnEnable, where CharacterBase finds its art and resets its
        // state to Awake. Only then activate it. The other way round, Activate finds no art on the inactive
        // hierarchy and the state it sets is wiped again by OnEnable.
        instantiate.transform.SetParent(RealtimeManager.Instance.transform);
        player.Activate(false);
        Debug.Log("Hobbit initialized: " + instantiate.name);

        Destroy(temp);
        return player;
    }
}