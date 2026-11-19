using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService.Scripts;
using TotS;
using TotS.Items;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

public partial class NetworkPlayerSaveDataManager
{
    /// <summary>
    /// The local player's network user ID, or null when not in a room (offline, New Game, multiplayer turned off).
    /// </summary>
    private static string LocalUserID
    {
        get
        {
            if (RealtimeManager.Instance == null || !RealtimeManager.Instance.HasJoinedRoom)
            {
                return null;
            }

            RealtimeService.PlayerManager networkPlayers = RealtimeService.PlayerManager.Instance;
            if (networkPlayers == null || networkPlayers.LocalPlayer == null)
            {
                return null;
            }

            return networkPlayers.LocalPlayer.UserID;
        }
    }

    /// <summary>Whether a user ID is this game's own player in the room.</summary>
    internal static bool IsLocalUser(string userID)
    {
        string localUserID = LocalUserID;
        return localUserID != null && userID != null && userID.Equals(localUserID, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Is this user in the room right now?</summary>
    private static bool IsInRoom(string userID)
    {
        if (string.IsNullOrEmpty(userID) || RealtimeManager.Instance == null || !RealtimeManager.Instance.HasJoinedRoom)
        {
            return false;
        }

        RealtimeService.PlayerManager networkPlayers = RealtimeService.PlayerManager.Instance;
        return networkPlayers != null && networkPlayers.GetPlayerByUserID(userID) != null;
    }

    private NetworkPlayerData GetPlayerData(string userID)
    {
        return AllPlayerData.FirstOrDefault(a => a.UserID != null && a.UserID.Equals(userID, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A player's record, made (with no hobbit yet) if there is none.</summary>
    public NetworkPlayerData GetOrCreateRecord(string userID)
    {
        NetworkPlayerData data = GetPlayerData(userID);
        if (data == null)
        {
            data = new NetworkPlayerData { UserID = userID };
            AllPlayerData.Add(data);
        }

        return data;
    }

    /// <summary>A player's record, or null.</summary>
    public NetworkPlayerData FindRecord(string userID) => string.IsNullOrEmpty(userID) ? null : GetPlayerData(userID);

    // ------------------------------------------------------------------ a joiner's own inventory (G-14)

    /// <summary>This game, a client, has set its own inventories for the world it has loaded (from its record, or emptied).</summary>
    public bool OwnInventoryApplied { get; set; }

    /// <summary>The world's save had no inventory for this client: it starts from the game's new-game state (PlayerInventoryService).</summary>
    public bool OwnInventoryIsNew { get; set; }

    /// <summary>
    /// A client's world was read from the host's save, so the game's backpack, wardrobe, gardening, seed bag and coins are
    /// the host's. They are replaced with this player's own (G-14): their record in that save, which the host keeps from
    /// their game; or, for a player new to this world, emptied (PlayerInventoryService then gives the new-game state once
    /// the world has loaded). Runs after every save system has read (the items are in the save's ItemManager block). The
    /// host's and an offline game's inventories are the game's own and are left alone.
    /// </summary>
    public void ApplyOwnInventory(string when)
    {
        if (OwnInventoryApplied)
        {
            return;
        }

        string localUserID = LocalUserID;
        if (localUserID == null || RealtimeManager.Instance.Layer == null || RealtimeManager.Instance.Layer.LocalPlayerIsHost)
        {
            return;
        }

        if (!TotS.Inventory.InventoryManager.TryGetInstance(out TotS.Inventory.InventoryManager inventories) || inventories == null)
        {
            Debug.LogError("[NetworkPlayerSaveDataManager] No InventoryManager to put this player's inventory into (" + when + ")");
            return;
        }

        OwnInventoryApplied = true;
        PlayerInventory hosts = PlayerInventory.FromGame(inventories);
        NetworkPlayerData data = GetPlayerData(localUserID);
        if (data != null && data.HasInventory)
        {
            int missing = data.Inventory.ApplyToGame(inventories);
            OwnInventoryIsNew = false;
            Debug.Log($"[NetworkPlayerSaveDataManager] This player's inventory from the host's record ({when}): {data.Inventory}" +
                      (missing > 0 ? $"; {missing} item(s) not in the world, left out" : "") + $". (The save's own, the host's, was {hosts}.)");
        }
        else
        {
            new PlayerInventory().ApplyToGame(inventories);
            OwnInventoryIsNew = true;
            Debug.Log($"[NetworkPlayerSaveDataManager] This player has no inventory in this world ({when}): emptied the host's ({hosts}); " +
                      "the new-game inventories follow once the world has loaded.");
        }
    }

    /// <summary>
    /// Makes sure the game has its own hobbit, and records it in AllPlayerData when we are in a room.
    ///
    /// The transpiler on PlayerManager.ReadSaveGame stops the game creating its hobbit when it reads its own
    /// "Player" block, so every read of this system has to end here. Without it a load that finds no record
    /// for the local user (a save from another session, playing offline) would leave the game with no player.
    /// </summary>
    private void EnsureLocalPlayer()
    {
        PlayerManager playerManager = PlayerManager.Instance;
        if (playerManager.ActivePlayer == null)
        {
            if (playerManager.m_PlayerData == null)
            {
                Debug.LogError("[NetworkPlayerSaveDataManager] No active player and no player data to create one from");
                return;
            }

            Debug.Log("[NetworkPlayerSaveDataManager] No active player. Making the local player from the game's own save data");
            CreateLocalPlayer(playerManager.m_PlayerData);
        }

        // Joined someone else's world: this player's hobbit wears its own look, not the host's (BUG-44, G-08)
        PlayerManager_Patches.WearJoinerLook(playerManager, "this mod made the hobbit", dressNow: true);

        string localUserID = LocalUserID;
        if (localUserID == null)
        {
            // Not in a room, so there is no user ID to file the data under.
            // Nothing is lost: the game's own "Player" block saves this hobbit.
            return;
        }

        NetworkPlayerData data = GetPlayerData(localUserID);
        if (data == null)
        {
            data = new NetworkPlayerData();
            data.UserID = localUserID;
            AllPlayerData.Add(data);
        }

        data.Player = playerManager.ActivePlayer;
        data.PlayerName = playerManager.PlayerName;
        if (data.PlayerData == null)
        {
            data.PlayerData = playerManager.m_PlayerData;
        }
    }

    // The game calls every save system inside an empty catch, so an exception from one of these three
    // methods would vanish without a trace. Each logs what it throws and then passes it on, so the game
    // still does its own clean-up (for a failed write: an empty block rather than half of one).

    public void WriteSaveGame(SaveGameContext context, BinaryWriter writer)
    {
        try
        {
            WriteSaveGameCore(context, writer);
        }
        catch (Exception e)
        {
            LogSaveSystemException(nameof(WriteSaveGame), e);
            throw;
        }
    }

    public void ReadEmptySaveGame(SaveGameContext context)
    {
        try
        {
            ReadEmptySaveGameCore(context);
        }
        catch (Exception e)
        {
            LogSaveSystemException(nameof(ReadEmptySaveGame), e);
            throw;
        }
    }

    public void ReadSaveGame(SaveGameContext context, BinaryReader reader, int version)
    {
        try
        {
            ReadSaveGameCore(context, reader, version);
        }
        catch (Exception e)
        {
            LogSaveSystemException(nameof(ReadSaveGame), e);
            throw;
        }
    }

    private static void LogSaveSystemException(string method, Exception e)
    {
        Debug.LogException(e);
        Debug.LogError("[NetworkPlayerSaveDataManager] " + method + " failed. The game ignores this silently; the exception is above.");
    }

    private void WriteSaveGameCore(SaveGameContext context, BinaryWriter writer)
    {
        Debug.Log("[NetworkPlayerSaveDataManagerDone] WriteSaveGame");

        // Shared inventory count. Always 0: the game's InventoryManager saves the household inventories itself.
        // The field stays so the block keeps its version 1 layout.
        writer.Write(0);

        // Each player is serialized on its own first. A player that fails to write is left out,
        // instead of leaving half a record behind or (by throwing) emptying the whole block.
        List<byte[]> records = new List<byte[]>();
        foreach (NetworkPlayerData data in AllPlayerData)
        {
            if (data.Player == null || string.IsNullOrEmpty(data.UserID))
            {
                // No hobbit in the world: the player is not here. Their record is not carried forward yet (BUG-55, G-21);
                // the host keeps it in memory while it hosts, so a rejoin finds their inventory (G-14).
                continue;
            }

            try
            {
                using (MemoryStream stream = new MemoryStream())
                {
                    using (BinaryWriter recordWriter = new BinaryWriter(stream, new UTF8Encoding(), leaveOpen: true))
                    {
                        // Meta Data - kinda
                        recordWriter.Write(data.UserID);

                        data.WriteSaveGame(context, recordWriter);
                    }

                    records.Add(stream.ToArray());
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Debug.LogError("[NetworkPlayerSaveDataManager] Could not save the data of player " + data.UserID + ". Leaving it out of this save.");
            }
        }

        writer.Write(records.Count);
        foreach (byte[] record in records)
        {
            writer.Write(record);
        }
    }

    private void ReadEmptySaveGameCore(SaveGameContext context)
    {
        Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadEmptySaveGame");
        try
        {
            // Nothing to do for the household inventories: InventoryManager has already read (or reset) them,
            // and they are its to manage.
            AllPlayerData.Clear();

            // No multiplayer data in this save: a single player save, or a new game.
            // The only stored player is the local one.
            EnsureLocalPlayer();

            m_WorldReady = true;
            SyncRemotePlayersWithRoom();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Debug.LogError("[NetworkPlayerSaveDataManager] Exception when reading empty save");
        }

        Debug.Log("ActivePlayer exists: " + (PlayerManager.Exists && PlayerManager.Instance.ActivePlayer != null));
        Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadEmptySaveGame Done");
    }

    private void ReadSaveGameCore(SaveGameContext context, BinaryReader reader, int version)
    {
        Debug.Log("[NetworkPlayerSaveDataManagerDone] ReadSaveGame");

        // This object outlives the world it was last read for, and the game can replay a read
        AllPlayerData.Clear();

        try
        {
            switch (version)
            {
                case 1:
                case 2:
                    ReadRecords(context, reader, version);
                    break;
                default:
                    Debug.LogError("Unhandled NetworkPlayerSaveDataManager version " + version);
                    break;
            }
        }
        catch (Exception e)
        {
            // A block that cannot be read must not cost the player their hobbit
            Debug.LogException(e);
            Debug.LogError("[NetworkPlayerSaveDataManager] Could not read the multiplayer save data. Carrying on with what was read.");
        }

        try
        {
            EnsureLocalPlayer();

            m_WorldReady = true;
            SyncRemotePlayersWithRoom();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }

        Debug.Log("ActivePlayer exists: " + (PlayerManager.Exists && PlayerManager.Instance.ActivePlayer != null));
        Debug.Log("Done reading modded network players");
    }

    /// <summary>Versions 1 and 2: the same layout, except that each version 2 record ends with its inventory flag.</summary>
    private void ReadRecords(SaveGameContext context, BinaryReader reader, int version)
    {
        // Blocks written before the household inventories were left to InventoryManager carry a copy of them.
        // Step over it. It must never be applied: InventoryManager has already loaded the real ones.
        int inventoryCount = reader.ReadInt32();
        for (int i = 0; i < inventoryCount; i++)
        {
            reader.ReadString(); // inventory ID
            SkipInventory(reader);
        }

        int playerDataCount = reader.ReadInt32();
        for (int i = 0; i < playerDataCount; i++)
        {
            NetworkPlayerData data = new NetworkPlayerData();
            data.UserID = reader.ReadString();
            data.ReadSaveGame(context, reader, version);
            AllPlayerData.Add(data);

            if (IsLocalUser(data.UserID))
            {
                if (PlayerManager.Instance.ActivePlayer == null && data.PlayerData != null)
                {
                    CreateLocalPlayer(data.PlayerData);
                }

                data.Player = PlayerManager.Instance.ActivePlayer;
            }
            else if (IsInRoom(data.UserID))
            {
                data.Player = CreateRemotePlayer(data.UserID);
                DressRemoteHobbit(data);
            }
            // Otherwise the player is not here: no hobbit, and SyncRemotePlayersWithRoom drops the record.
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
        // Every save system has read by now, the ItemManager among them: a joiner's own inventory can go in (G-14)
        try
        {
            ApplyOwnInventory("after the save read");
        }
        catch (Exception e)
        {
            LogSaveSystemException(nameof(PostReadSaveGame), e);
        }
    }

    public void PostWriteSaveGame(SaveGameContext context)
    {
        try
        {
            HostSaves.OnPostWrite();
        }
        catch (Exception e)
        {
            LogSaveSystemException(nameof(PostWriteSaveGame), e);
        }
    }

    public void PreReadSaveGame(SaveGameContext context)
    {
    }

    public void PreWriteSaveGame(SaveGameContext context)
    {
        // The host of a room collects the clients' inventories and owned areas before the write (G-20)
        try
        {
            HostSaves.OnPreWrite(context);
        }
        catch (Exception e)
        {
            LogSaveSystemException(nameof(PreWriteSaveGame), e);
        }
    }
}