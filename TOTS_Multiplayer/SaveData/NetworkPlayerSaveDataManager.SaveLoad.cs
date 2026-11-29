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
    internal static string LocalUserID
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

    /// <summary>This game hosts the room it is in.</summary>
    private static bool LocalIsHost => LocalUserID != null && RealtimeManager.Instance.Layer != null && RealtimeManager.Instance.Layer.LocalPlayerIsHost;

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
    /// A client's world was read from the host's save, so the game's backpack, wardrobe, gardening, seed bag, tools, recipes
    /// and coins are the host's. They are replaced with this player's own (G-14): their record in that save, which the host keeps from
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
        OwnToolsAndRecipes.NoteHostsBeforeOwn(inventories, data != null && data.HasInventory ? data.Inventory : null); // A-18b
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

        // The fishing counters (A-07): the save's are the host's; this player's own are in their record, else the new-game zeros
        if (data != null && data.HasFishing)
        {
            data.Fishing.ApplyToGame();
            Debug.Log($"[NetworkPlayerSaveDataManager] This player's fishing counters from the host's record ({when}): {data.Fishing}.");
        }
        else
        {
            FishingCounters.ResetGame();
            Debug.Log($"[NetworkPlayerSaveDataManager] This player has no fishing counters in this world ({when}): the new-game zeros.");
        }

        // The mail (A-05), once the game's MailManager and RewardsManager have read the save too (they may register later)
        TryApplyOwnMail(when);

        // The clubs, club missions and tutorials (A-11), each once its game system has read the save
        foreach (string key in PlayerProgress.Keys)
        {
            TryApplyOwnProgress(key, when);
        }
    }

    /// <summary>
    /// A client's world was read from the host's save, so the game's clubs, club missions and tutorials (A-11), friendship,
    /// what it knows of the villagers and the rewards waiting in dialogue (A-03) are the host's.
    /// Each is replaced with this player's own, from their record (the game's own block, read with the game's own reader),
    /// or for a player new to this world the new-game clubs and no claimed mission (<see cref="PlayerProgress.Apply"/>). Runs
    /// once the records (<see cref="OwnInventoryApplied"/>) and that game system have both read this world's save, whichever
    /// is last (<c>Progress_Patches</c> calls this after each system's read).
    /// </summary>
    public void TryApplyOwnProgress(string key, string when)
    {
        if (PlayerProgress.IsApplied(key) || !OwnInventoryApplied || !PlayerProgress.HasRead(key) || !PlayerProgress.CanApply(key))
        {
            return;
        }

        string localUserID = LocalUserID;
        if (localUserID == null || LocalIsHost)
        {
            return;
        }

        NetworkPlayerData data = GetPlayerData(localUserID);
        PlayerProgress.Block block = data != null && data.HasProgress ? data.Progress.Get(key) : null;
        try
        {
            string applied = PlayerProgress.Apply(key, block);
            PlayerProgress.MarkApplied(key);
            Debug.Log(block != null
                ? $"[NetworkPlayerSaveDataManager] This player's {key} from the host's record ({when}): {applied}."
                : $"[NetworkPlayerSaveDataManager] This player has no {key} in this world ({when}): {applied}.");
            // A block that waits for this one goes in now if its system has read: the rewards waiting in dialogue after the
            // friendship, whose read may have queued the host's (A-03); the day's baselines after the clubs and friendship (BUG-84)
            foreach (string next in PlayerProgress.Keys)
            {
                TryApplyOwnProgress(next, when);
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[NetworkPlayerSaveDataManager] Could not put this player's {key} in place of the host's ({when}): {e}. " +
                           "Its progress is not sent to the host this session, so its record keeps what it had.");
        }
    }



    /// <summary>
    /// A client's world was read from the host's save, so the game's mail is the host's (A-05). It is replaced with this
    /// player's own: their record's, or an empty mailbox for a player new to this world (<see cref="PlayerMail.ApplyToGame"/>).
    /// Runs once the records (<see cref="OwnInventoryApplied"/>), the game's <c>MailManager</c> and its <c>RewardsManager</c>
    /// have all read this world's save, whichever is last: the game registers some systems after the world's read, and
    /// each reads its block as it registers (<c>Mail_Patches</c> calls this after the two game systems' reads).
    /// </summary>
    public void TryApplyOwnMail(string when)
    {
        if (OwnMailApplied || !OwnInventoryApplied || !PlayerMail.MailRead || !PlayerMail.RewardsRead)
        {
            return;
        }

        string localUserID = LocalUserID;
        if (localUserID == null || LocalIsHost)
        {
            return;
        }

        NetworkPlayerData data = GetPlayerData(localUserID);
        try
        {
            PlayerMail mail = data != null && data.HasMail ? data.Mail : PlayerMail.NewToWorld();
            string applied = mail.ApplyToGame();
            OwnMailApplied = true;
            Debug.Log(data != null && data.HasMail
                ? $"[NetworkPlayerSaveDataManager] This player's mail from the host's record ({when}): {applied}."
                : $"[NetworkPlayerSaveDataManager] This player has no mail in this world ({when}): an empty mailbox; {applied}.");
            TaleLetters.OnOwnMailApplied(); // A-18a: tale letters that came meanwhile
        }
        catch (Exception e)
        {
            Debug.LogError($"[NetworkPlayerSaveDataManager] Could not put this player's mail in place of the host's ({when}): {e}. " +
                           "Its mail is not sent to the host this session, so its record keeps what it had.");
        }
    }

    /// <summary>
    /// The game's <c>MailManager</c> or <c>RewardsManager</c> has read this world's save (A-05): on a client that has put its
    /// own mail in place already, the read brought the host's back, so it is put in again.
    /// </summary>
    public void OnMailSystemRead(string what)
    {
        OwnMailApplied = false;
        TryApplyOwnMail($"after the {what} read");
    }

    /// <summary>
    /// This game, a client, has put its own mail (A-05) in place of the host's for the world it has loaded; until then its
    /// <c>MailManager</c> holds the host's letters, which must never be sent as this player's.
    /// </summary>
    public bool OwnMailApplied { get; set; }

    /// <summary>
    /// This player's record in the world loaded (its look, name and place there), when it has one: a client's comes from
    /// the host's join snapshot. Null for none (BUG-71).
    /// </summary>
    public PlayerManager.PlayerData OwnRecordPlayerData()
    {
        string userID = LocalUserID;
        return userID == null ? null : GetPlayerData(userID)?.PlayerData;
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

        // The game's post-read ran before the hobbit existed: it is dressed now, as the game would have (BUG-71). On a join
        // the record already holds this player's own look (the post-read's prefix swapped it in, BUG-44, G-08).
        bool dressed = PlayerManager_Patches.ApplyRecordIfMissed(playerManager, "this mod made the hobbit");

        // Joined someone else's world: this player's hobbit wears its own look and name, not the host's (BUG-44, G-08)
        PlayerManager_Patches.WearJoinerLook(playerManager, "this mod made the hobbit", dressNow: !dressed);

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

        // A-18b: the home this game shows over the game's own goes into its owner's record as it is now
        HomeLayer.RefreshShown();

        // Shared inventory count. Always 0: the game's InventoryManager saves the household inventories itself.
        // The field stays so the block keeps its version 1 layout.
        writer.Write(0);

        // Each player is serialized on its own first. A player that fails to write is left out,
        // instead of leaving half a record behind or (by throwing) emptying the whole block.
        // A player with no hobbit here (not in the room) keeps their record (BUG-55, G-21): it is written from what it holds,
        // their look, where they last stood and their inventory, so they find all of it when they next join this world.
        List<byte[]> records = new List<byte[]>();
        int away = 0;
        foreach (NetworkPlayerData data in AllPlayerData)
        {
            if (string.IsNullOrEmpty(data.UserID))
            {
                continue;
            }

            if (data.Player == null)
            {
                away++;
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

        // Version 7 (A-18d): who may change the host's own home (the game's own blocks)
        writer.Write(HomeAccess.Base != null);
        HomeAccess.Base?.Write(writer);

        // Version 8 (A-18e): the home the household's queued shared meal takes place in
        SharedMealHome.Write(writer);

        // Version 9 (A-20): the players invited to the household's queued shared meal, with their answers
        MealInvites.Write(writer);

        LastWriteRecords = records.Count;
        LastWriteAway = away;
        Debug.Log($"[NetworkPlayerSaveDataManager] Wrote {records.Count} player record(s), {away} of them for players who are not here");
    }

    /// <summary>The records the last write held, and how many of them were players with no hobbit here (G-21). For the status.</summary>
    public int LastWriteRecords { get; private set; } = -1;

    public int LastWriteAway { get; private set; } = -1;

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

            // A world new to this mod: the host's own home takes the host's default on who may change it (A-18d)
            HomeAccess.Base = null;
            HomeAccess.ApplyDefaults(AllPlayerData, host: !RealtimeService.WorldActionService.JoiningAsClient);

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
                case 3:
                case 4:
                case 5:
                case 6:
                case 7:
                case 8:
                case 9:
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

    /// <summary>
    /// Versions 1 to 6: the same layout, except that each version 2 record ends with its inventory flag, each version 3
    /// record then with its fishing counters (A-07), each version 4 record then with its mail (A-05), each version 5
    /// record then with its clubs, missions and tutorials (A-11), each version 6 record then with its home (A-18b), and
    /// version 7 records then with who may change that home, and the block then with who may change the host's (A-18d), and
    /// version 8 the block then with the home the queued shared meal takes place in (A-18e).
    /// </summary>
    private void ReadRecords(SaveGameContext context, BinaryReader reader, int version)
    {
        HomeAccess.Base = null;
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
                // A client's hobbit is the one in its record, which the host keeps (G-21: where it last stood). The host's
                // own is the game's "Player" block, which it wrote with the same hobbit; and that block is the fresher of
                // the two when the save was written offline, where this game's record was one more absent player.
                if (PlayerManager.Instance.ActivePlayer == null && data.PlayerData != null && !LocalIsHost)
                {
                    CreateLocalPlayer(data.PlayerData);
                }

                // The host's hobbit does not exist yet here: EnsureLocalPlayer makes it and files it under this record
                data.Player = PlayerManager.Instance.ActivePlayer;
            }
            else if (IsInRoom(data.UserID))
            {
                data.Player = CreateRemotePlayer(data);
                DressRemoteHobbit(data);
            }
            // Otherwise the player is not here: no hobbit; the record stays for their next join and is saved again (G-21).
        }

        if (version >= 7 && reader.ReadBoolean())
        {
            HomeAccess.Base = HomeAccess.Read(reader);
        }

        if (version >= 8)
        {
            SharedMealHome.Read(reader); // A-18e
        }

        if (version >= 9)
        {
            MealInvites.Read(reader); // A-20
        }

        // The host (or offline): homes with no say yet on who may change them take its default (A-18d); a joiner reads the host's
        HomeAccess.ApplyDefaults(AllPlayerData, host: !RealtimeService.WorldActionService.JoiningAsClient);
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

        // A-18b: the hidden homes' items placed again (the item save keeps no context)
        try
        {
            HomeLayer.RestoreHiddenHomes();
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