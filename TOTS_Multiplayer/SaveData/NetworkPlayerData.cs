using System.IO;
using TotS;
using TotS.SaveGame;
using TotS.Units;

namespace Multiplayer;

/// <summary>
/// One player's record in this world (the host's save writes one per player): their hobbit's save data and look, and their
/// own inventories and money (G-14).
/// </summary>
public class NetworkPlayerData
{
    /// <summary>The hobbit in the world for this player. Null when the player has none (not in the room).</summary>
    public Player Player;

    public string UserID;
    public PlayerName PlayerName;
    public PlayerManager.PlayerData PlayerData;

    /// <summary>
    /// This player's own inventories and money (G-14), as the host mirrors them from the player's game. Meaningful only when
    /// <see cref="HasInventory"/>; a host's own record never has one (its inventories are the game's own).
    /// </summary>
    public PlayerInventory Inventory = new PlayerInventory();

    /// <summary>
    /// The record holds the player's inventory: the host has had it from their game, now or in a session this save remembers.
    /// False for a player new to this world (they start from the game's new-game state) and in blocks written before G-14.
    /// </summary>
    public bool HasInventory;

    /// <summary>The counter of the last inventory the host applied from this player (G-14); 0 for none since it loaded.</summary>
    public int InventoryCounter;

    /// <summary>When the host last applied this player's inventory (realtimeSinceStartup); -1 for never since it loaded.</summary>
    public float InventoryAt = -1f;

    /// <summary>How many of the inventory's item IDs the host has no item for (should be 0).</summary>
    public int InventoryMissing;

    /// <summary>
    /// The player's backpack capacity (stacks) as their game last reported it (G-16, for the host's room check of a gift);
    /// -1 when unknown. Not saved.
    /// </summary>
    public int BackpackCapacity = -1;

    /// <summary>
    /// The highest gift number (G-16, <see cref="GiftHandler"/>) the player's game had applied when it sent its last inventory.
    /// Not saved.
    /// </summary>
    public int GiftsSeen;

    /// <summary>
    /// [PlayerManager version: int32][the game's PlayerManager block][inventory: PlayerInventory.Write][has inventory: bool]
    /// (block version 2; version 1 had no flag and never held a real inventory).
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

        // Same layout as version 1 (currency, then the inventories by ID), plus the flag
        (HasInventory ? Inventory : new PlayerInventory()).Write(writer);
        writer.Write(HasInventory);
    }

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

        // Item IDs only: the items are looked up when the inventory is put into a game, after every save system has read
        Inventory = PlayerInventory.Read(reader);
        HasInventory = version >= 2 && reader.ReadBoolean();
        if (!HasInventory)
        {
            Inventory = new PlayerInventory();
        }
    }
}
