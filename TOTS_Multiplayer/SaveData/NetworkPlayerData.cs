using System.Collections.Generic;
using System.IO;
using System.Linq;
using TotS;
using TotS.Inventory;
using TotS.SaveGame;
using TotS.Units;

namespace Multiplayer;

public class NetworkPlayerData
{
    public Player Player;
    
    public string UserID;
    public int PlayerCurrency;
    public PlayerName PlayerName;
    public PlayerManager.PlayerData PlayerData;
        
    public Inventory Backpack;
    public Inventory Wardrobe;
    public Inventory Gardening;
    public Inventory SeedBag;
        
    public List<Inventory> Inventories;

    public NetworkPlayerData()
    {
        Backpack = CreateInventory("Backpack");
        Wardrobe = CreateInventory("Wardrobe");
        Gardening = CreateInventory("Gardening");
        SeedBag = CreateInventory("SeedBag");
            
        Inventories = new List<Inventory>();
        Inventories.Add(Backpack);
        Inventories.Add(Wardrobe);
        Inventories.Add(Gardening);
        Inventories.Add(SeedBag);
    }

    private Inventory CreateInventory(string key)
    {
        Capacity capacity;
        TotS.Inventory.InventoryManager.Instance.m_Config.TryGetInventoryCapacity(key, out capacity);
        return new Inventory(key, capacity, key.ToUpperInvariant() + "_PLAYERINVENTORY", (IItemSource) new ItemStore());
    }

    /// <summary>
    /// TODO: Consider local vs remote players
    /// </summary>
    public void WriteSaveGame(SaveGameContext context, BinaryWriter writer)
    {
        // Write Hobbit data
        Player activePlayer = PlayerManager.Instance.m_ActivePlayer;
        PlayerName activePlayerName = PlayerManager.Instance.m_PlayerName;
        PlayerManager.Instance.m_ActivePlayer = Player;
        PlayerManager.Instance.m_PlayerName = PlayerName;
        
        ISaveGameSystem playerManagerSaveSystem = PlayerManager.Instance; 
        writer.Write(playerManagerSaveSystem.GetSystemVersion);
        playerManagerSaveSystem.WriteSaveGame(context, writer);
        
        PlayerManager.Instance.m_ActivePlayer = activePlayer;
        PlayerManager.Instance.m_PlayerName = activePlayerName;
            
        // Other
        writer.Write(PlayerCurrency);
        writer.Write(Inventories.Count);
        foreach (Inventory inventory in Inventories)
        {
            writer.Write(inventory.ID);
            inventory.WriteSaveGame(writer);
        }
    }

    /// <summary>
    /// TODO: Consider local vs remote players
    /// </summary>
    public void ReadSaveGame(SaveGameContext context, BinaryReader reader, int version)
    {
        // Read Hobbit data
        // Player oldActivePlayer = PlayerManager.Instance.m_ActivePlayer;
        // PlayerName oldActivePlayerName = PlayerManager.Instance.m_PlayerName;
        PlayerManager.PlayerData playerData = PlayerManager.Instance.m_PlayerData;
        
        // PlayerManager.Instance.m_ActivePlayer = Player;
        // PlayerManager.Instance.m_PlayerName = PlayerName;
        PlayerManager.Instance.m_PlayerData = PlayerData;
        
        ISaveGameSystem playerManagerSaveSystem = PlayerManager.Instance; 
        int playerVersion = reader.ReadInt32();
        playerManagerSaveSystem.ReadSaveGame(context, reader, playerVersion); // Just creates m_PlayerData
        
        // PlayerManager.Instance.m_ActivePlayer = oldActivePlayer;
        // PlayerManager.Instance.m_PlayerName = oldActivePlayerName;
        PlayerManager.Instance.m_PlayerData = playerData;
        
        // Other
        PlayerCurrency = reader.ReadInt32();
        int inventoryCount = reader.ReadInt32();
        for (int i = 0; i < inventoryCount; i++)
        {
            string key = reader.ReadString();
            Inventory value = Inventories.FirstOrDefault(a=>a.ID == key);
            if (value != null)
            {
                value.ReadSaveGame(reader);
            }
        }
    }
}