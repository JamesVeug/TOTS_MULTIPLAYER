using System;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// 6.9 step 5: on a server every player is a client, but a world's save keeps its host's own state in the game's own systems
/// (backpack, coins, wardrobe, tools, recipes, fishing counters, mail, clubs, friendship knowledge...), and that host's record
/// holds almost nothing (21-headless-server.md, section 4). Before a server first hosts a world, that state moves into the
/// record of the world's owner, so when they join the server they find their things:
/// <list type="bullet">
/// <item>The owner is <c>--multiplayer-owner &lt;user ID&gt;</c>, else the user ID the save says wrote it (every game that writes a
/// save that is not a server's records its own, <see cref="NetworkPlayerSaveDataManager.SavedOwner"/>). With neither, or when it
/// is the server's own, nothing moves and the log says so.</item>
/// <item>Their record gets the game's inventories, fishing counters, mail and progress (the captures a client sends the host);
/// where they stood, their look and name come from the game's player block when the record has none. Their home is the world's
/// own homestead (the host's) as before. The server's own inventories and mailbox are then emptied, so no item is in two
/// places.</item>
/// <item>The save remembers it (<see cref="NetworkPlayerSaveDataManager.ServerWorldOwner"/>), so it happens once. A game that is not
/// a server and loads such a world as its owner (offline or hosting) takes its record back into the game's systems
/// (<see cref="GiveBackToOwner"/>), so the owner can play it alone again.</item>
/// </list>
/// </summary>
public static class ServerRecords
{
    public static string LastOutcome { get; private set; }

    public static object Report() => new
    {
        lastOutcome = LastOutcome,
        savedOwner = NetworkPlayerSaveDataManager.Instance?.SavedOwner,
        serverWorldOwner = NetworkPlayerSaveDataManager.Instance?.ServerWorldOwner,
    };

    /// <summary>This game's own user ID, in a room or not: the transport's (a Steam ID on Steam), else <c>Multiplayer</c> / <c>Player Id</c>.</summary>
    public static string OwnIdentity()
    {
        string inRoom = NetworkPlayerSaveDataManager.LocalUserID;
        if (inRoom != null)
        {
            return inRoom;
        }

        if (Plugin.ActiveTransport == Configs.TransportType.Steam)
        {
            try
            {
                return Steamworks.SteamClient.IsValid ? Steamworks.SteamClient.SteamId.ToString() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        string id = Configs.Multiplayer_PlayerId;
        return string.IsNullOrEmpty(id) ? null : id;
    }

    /// <summary>The server, before it first hosts a world: the owner's own state into their record (once per world).</summary>
    public static void TakeOwnersState(string why)
    {
        NetworkPlayerSaveDataManager records = NetworkPlayerSaveDataManager.Instance;
        if (!HeadlessServer.IsServer || records == null)
        {
            return;
        }

        if (records.ServerWorldOwner != null)
        {
            LastOutcome = $"already a server's world: its owner '{records.ServerWorldOwner}' has their own state in their record";
            Debug.Log("[ServerRecords] " + LastOutcome);
            return;
        }

        string owner = HeadlessServer.OwnerArgument ?? records.SavedOwner;
        string own = OwnIdentity();
        if (string.IsNullOrEmpty(owner))
        {
            LastOutcome = "no owner known (the save names none; --multiplayer-owner <user ID> names one): the world's own state stays the server's";
            Debug.LogWarning("[ServerRecords] " + LastOutcome);
            return;
        }

        if (own != null && string.Equals(owner, own, StringComparison.OrdinalIgnoreCase))
        {
            LastOutcome = $"the owner '{owner}' is this server's own user ID: nothing to move (give the server its own Player Id, or --multiplayer-owner)";
            Debug.LogWarning("[ServerRecords] " + LastOutcome);
            return;
        }

        if (!TotS.Inventory.InventoryManager.TryGetInstance(out TotS.Inventory.InventoryManager inventories) || inventories == null)
        {
            LastOutcome = "no InventoryManager: nothing moved";
            Debug.LogError("[ServerRecords] " + LastOutcome);
            return;
        }

        NetworkPlayerData record = records.GetOrCreateRecord(owner);
        record.Inventory = PlayerInventory.FromGame(inventories);
        record.HasInventory = true;
        record.Fishing = FishingCounters.FromGame();
        record.HasFishing = true;
        record.Mail = PlayerMail.FromGame();
        record.HasMail = true;
        record.Progress = PlayerProgress.FromGame();
        record.HasProgress = true;

        TotS.PlayerManager players = TotS.PlayerManager.Instance;
        if (record.PlayerData == null && players != null && players.m_PlayerData != null)
        {
            record.PlayerData = players.m_PlayerData;
            record.PlayerName = players.PlayerName;
        }

        if (!record.PositionKnown && players != null && players.ActivePlayer != null)
        {
            record.RememberHobbit(players.ActivePlayer);
        }

        string moved = record.Inventory.ToString();

        // The server's own copies go: every item is now the owner's alone
        new PlayerInventory().ApplyToGame(inventories);
        PlayerMail.NewToWorld().ApplyToGame();

        records.ServerWorldOwner = owner;
        LastOutcome = $"'{owner}''s own state moved into their record ({why}): {moved}; the server's inventories and mailbox emptied";
        Debug.Log("[ServerRecords] " + LastOutcome);
    }

    /// <summary>
    /// A game that is not a server loaded a server's world (after every save system read): if this game is the world's owner, its
    /// record's state goes back into the game's own systems and the world is the owner's again (offline, or hosting as a player).
    /// </summary>
    public static void GiveBackToOwner(string when)
    {
        NetworkPlayerSaveDataManager records = NetworkPlayerSaveDataManager.Instance;
        if (HeadlessServer.IsServer || records == null || records.ServerWorldOwner == null || RealtimeService.WorldActionService.JoiningAsClient)
        {
            return;
        }

        string own = OwnIdentity();
        if (own == null || !string.Equals(own, records.ServerWorldOwner, StringComparison.OrdinalIgnoreCase))
        {
            return; // another player hosts a server's world: their own state is the game's as usual; the owner's stays in their record
        }

        NetworkPlayerData record = records.FindRecord(own);
        if (record == null || !record.HasInventory || !TotS.Inventory.InventoryManager.TryGetInstance(out TotS.Inventory.InventoryManager inventories) || inventories == null)
        {
            return;
        }

        try
        {
            int missing = record.Inventory.ApplyToGame(inventories);
            if (record.HasFishing)
            {
                record.Fishing.ApplyToGame();
            }

            if (record.HasMail)
            {
                record.Mail.ApplyToGame();
            }

            foreach (string key in PlayerProgress.Keys)
            {
                PlayerProgress.Block block = record.HasProgress ? record.Progress.Get(key) : null;
                if (block != null && PlayerProgress.HasRead(key) && PlayerProgress.CanApply(key))
                {
                    PlayerProgress.Apply(key, block);
                }
            }

            // A host's own record holds no inventory: the game's systems are its state again
            record.HasInventory = false;
            record.HasFishing = false;
            record.HasMail = false;
            record.HasProgress = false;
            records.ServerWorldOwner = null;
            LastOutcome = $"this game is the server world's owner: its record's state is the game's own again ({when}){(missing > 0 ? $", {missing} item(s) not in the world" : "")}";
            Debug.Log("[ServerRecords] " + LastOutcome);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            LastOutcome = "could not take the owner's record back into the game: " + e.Message;
        }
    }
}
