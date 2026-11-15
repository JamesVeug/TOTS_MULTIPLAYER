using System.Collections.Generic;
using RealtimeService.Events;
using RealtimeService.Scripts;
using TotS;
using TotS.Inventory;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Replaces the save/load system for the PlayerManager
/// We save all data for all players
/// 
/// PlayerManager.ReadSaveGame
/// NetworkPlayerSaveDataManager.ReadSaveGame
/// </summary>
public partial class NetworkPlayerSaveDataManager : MonoBehaviour, ISaveGameSystem
{
    public static NetworkPlayerSaveDataManager Instance { get; private set; }
    
    public Inventory Tools;
    public Inventory Storage;
    public Inventory ChickenTrough;
    public Inventory Mailbox;
    public Inventory Pantry;
    public Inventory Quest;
    public Inventory Recipes;
    
    public List<Inventory> SharedInventories = new List<Inventory>();
    public List<NetworkPlayerData> AllPlayerData = new List<NetworkPlayerData>();
    
    public int GetSystemVersion => 1;
    public string GetSystemKey => "NetworkPlayerSaveData";

    private void Awake()
    {
        Instance = this;
        NetworkEvents<PlayerStatusNetworkEvent>.Listen(OnNetworkPlayerEvent);
        
        Tools = GetInventory("Tools");
        Storage = GetInventory("Storage");
        ChickenTrough = GetInventory("ChickenTrough");
        Mailbox = GetInventory("Mailbox");
        Pantry = GetInventory("Pantry");
        Quest = GetInventory("Quest");
        Recipes = GetInventory("Recipes");
    }

    private void OnDestroy()
    {
        NetworkEvents<PlayerStatusNetworkEvent>.Ignore(OnNetworkPlayerEvent);
    }

    private Inventory GetInventory(string id)
    {
        Inventory inventory = TotS.Inventory.InventoryManager.Instance.GetInventory(id);
        if (inventory == null)
        {
            Debug.LogError("Inventory doesn't exist: " + id);
            return null;
        }
        
        SharedInventories.Add(inventory);
        return inventory;
    }

    public static void CreateLocalPlayer(PlayerManager.PlayerData playerData)
    {
        Debug.Log("Creating local player");
        Quaternion rotation = Quaternion.Euler(0f, playerData.Rotation, 0f);
        PlayerManager.Instance.InitializePlayer(playerData.Position, rotation);
        PlayerManager.Instance.SetPlayerName(playerData.PlayerName);
    }


    public Player CreateRemotePlayer(string dataUserID, RealtimeService.Player realtimePlayer = null)
    {
        Debug.Log("Creating remote player for user: " + dataUserID);
        
        // Create
        Location spawnLocation = PlayerManager.Instance.GetPlayerSpawnLocation();

        GameObject temp = new GameObject();
        temp.SetActive(false);
        
        GameObject instantiate = Instantiate(PlayerManager.Instance.m_PlayerPrefab, spawnLocation.Position, spawnLocation.Rotation, temp.transform);
        Debug.Log("Remote Hobbit created: " + instantiate.name);
        Player player = instantiate.GetComponent<Player>();
        instantiate.AddComponent<RemotePlayer>().SetPlayer(player, dataUserID, realtimePlayer);

        player.Activate(false);
        instantiate.transform.SetParent(RealtimeManager.Instance.transform);
        Debug.Log("Hobbit initialized: " + instantiate.name);
        
        Destroy(temp);
        return player;
    }
}