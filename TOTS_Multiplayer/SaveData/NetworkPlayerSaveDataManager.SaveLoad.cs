using System;
using System.IO;
using System.Linq;
using TotS;
using TotS.Inventory;
using TotS.Items;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

public partial class NetworkPlayerSaveDataManager
{
    public void WriteSaveGame(SaveGameContext context, BinaryWriter writer)
    {
        Debug.Log("[NetworkPlayerSaveDataManagerDone] WriteSaveGame");

        // Shared inventory count. Always 0: the game's InventoryManager saves the household inventories itself.
        // The field stays so the block keeps its version 1 layout.
        writer.Write(0);

        writer.Write(AllPlayerData.Count);
        foreach (NetworkPlayerData data in AllPlayerData)
        {
            // Meta Data - kinda
            writer.Write(data.UserID);

            data.WriteSaveGame(context, writer);
        }
    }

    public void ReadEmptySaveGame(SaveGameContext context)
    {
        Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadEmptySaveGame");
        try
        {
            // Nothing to do for the household inventories: InventoryManager has already read (or reset) them,
            // and they are its to manage.
            Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadEmptySaveGame A");
            AllPlayerData.Clear();

            Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadEmptySaveGame B");
            // Make player data for since its a new game
            NetworkPlayerData localPlayerData = new NetworkPlayerData();
            localPlayerData.UserID = RealtimeService.PlayerManager.Instance.LocalPlayer.UserID;
            localPlayerData.Player = PlayerManager.Instance.ActivePlayer;

            Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadEmptySaveGame C");
            // Point all the inventories to our list
            foreach (Inventory t in localPlayerData.Inventories)
            {
                t.ClearSaveGame();
            }

            Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadEmptySaveGame C");
            AllPlayerData.Add(localPlayerData);

            Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadEmptySaveGame E");
            if (PlayerManager.Instance.ActivePlayer == null)
            {
                Debug.Log("[NetworkPlayerSaveDataManagerDone] No Active player. Making a local player");

                // A player character was made so this is the first time we are playing a single player save, multiplayer
                CreateLocalPlayer(PlayerManager.Instance.m_PlayerData);
            }
            else
            {
                Debug.Log("[NetworkPlayerSaveDataManagerDone] Active player found. Not making a local player");
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Debug.Log("[NetworkPlayerSaveDataManagerDone] Exception when reading empty save\n" + Environment.StackTrace);
        }

        Debug.Log("ActivePlayer exists: " + (PlayerManager.Instance.ActivePlayer != null));
        Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadEmptySaveGame Done");
    }

    public void ReadSaveGame(SaveGameContext context, BinaryReader reader, int version)
    {
        Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadSaveGame");
        switch (version)
        {
            case 1:
                ReadVersionV1(context, reader, version);
                break;
            default:
                Debug.LogError("Unhandled NetworkPlayerSaveDataManager version " + version);
                break;
        }

        Debug.Log("ActivePlayer exists: " + (PlayerManager.Instance.ActivePlayer != null));
        Debug.Log("Done reading modded network players");
    }

    private void ReadVersionV1(SaveGameContext context, BinaryReader reader, int version)
    {
        // This object outlives the world it was last read for, and the game can replay a read
        AllPlayerData.Clear();

        // Blocks written before the household inventories were left to InventoryManager carry a copy of them.
        // Step over it. It must never be applied: InventoryManager has already loaded the real ones.
        int inventoryCount = reader.ReadInt32();
        for (int i = 0; i < inventoryCount; i++)
        {
            reader.ReadString(); // inventory ID
            SkipInventory(reader);
        }

        string localPlayerUserID = RealtimeService.PlayerManager.Instance.LocalPlayer.UserID;

        int playerDataCount = reader.ReadInt32();
        for (int i = 0; i < playerDataCount; i++)
        {
            NetworkPlayerData data = new NetworkPlayerData();
            data.UserID = reader.ReadString();
            data.ReadSaveGame(context, reader, version);

            bool isLocal = data.UserID.Equals(localPlayerUserID, StringComparison.OrdinalIgnoreCase);
            if (isLocal)
            {
                CreateLocalPlayer(data.PlayerData);
            }
            else
            {
                CreateRemotePlayer(data.UserID);
            }

            AllPlayerData.Add(data);
        }
    }

    /// <summary>
    /// Advances the reader past one inventory as Inventory.WriteSaveGame lays it out
    /// (version, item count, one ItemID per item) without touching any inventory.
    /// </summary>
    private static void SkipInventory(BinaryReader reader)
    {
        int inventoryVersion = reader.ReadInt32();
        if (inventoryVersion != 1)
        {
            return; // same as Inventory.ReadSaveGame: other versions carry no item list
        }

        int itemCount = reader.ReadInt32();
        for (int i = 0; i < itemCount; i++)
        {
            ItemID.Read(reader);
        }
    }

    public void PostReadSaveGame(SaveGameContext context)
    {
    }

    public void PostWriteSaveGame(SaveGameContext context)
    {
    }

    public void PreReadSaveGame(SaveGameContext context)
    {
    }

    public void PreWriteSaveGame(SaveGameContext context)
    {
    }
}