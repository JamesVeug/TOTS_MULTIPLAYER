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
    /// <summary>The hobbit in the world for this player. Null when the player has none (not in the room).</summary>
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
        // Write Hobbit data with the game's own PlayerManager writer, which serializes "the active player".
        // This hobbit stands in as the active player for the duration of the call. The game's real
        // active player and name are put back whatever happens: leaving them swapped breaks the game.
        PlayerManager playerManager = PlayerManager.Instance;
        Player activePlayer = playerManager.m_ActivePlayer;
        PlayerName activePlayerName = playerManager.m_PlayerName;
        try
        {
            playerManager.m_ActivePlayer = Player;
            playerManager.m_PlayerName = PlayerName ?? activePlayerName;

            ISaveGameSystem playerManagerSaveSystem = playerManager;
            writer.Write(playerManagerSaveSystem.GetSystemVersion);
            playerManagerSaveSystem.WriteSaveGame(context, writer);
        }
        finally
        {
            playerManager.m_ActivePlayer = activePlayer;
            playerManager.m_PlayerName = activePlayerName;
        }
                        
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
        // Read Hobbit data with the game's own PlayerManager reader.
        // It leaves the result in PlayerManager.m_PlayerData (a new object each time), which belongs to the
        // game's own player, so that field is put back afterwards whatever happens.
        PlayerManager.PlayerData gamePlayerData = PlayerManager.Instance.m_PlayerData;
        try
        {
            ISaveGameSystem playerManagerSaveSystem = PlayerManager.Instance;
            int playerVersion = reader.ReadInt32();
            playerManagerSaveSystem.ReadSaveGame(context, reader, playerVersion); // Just creates m_PlayerData

            // Keep what was read before the field is restored
            PlayerData = PlayerManager.Instance.m_PlayerData;
            PlayerName = PlayerData != null ? PlayerData.PlayerName : null;
        }
        finally
        {
            PlayerManager.Instance.m_PlayerData = gamePlayerData;
        }
                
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