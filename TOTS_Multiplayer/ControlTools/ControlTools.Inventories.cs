using System;
using System.Collections.Generic;
using System.Linq;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using TotS.Items;
using UnityEngine;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>Personal inventories and money (G-14): the status's <c>inventories</c>.</summary>
internal static partial class ControlTools
{
    /// <summary>
    /// Each player's own inventories and money: this game's own (the game's inventories), and on the host every other
    /// player's as mirrored from their game; with the service's counts and log.
    /// </summary>
    private static object InventoryReport()
    {
        PlayerInventoryService service = PlayerInventoryService.Local;
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        IRealtimeLayer layer = RealtimeManager.Instance != null ? RealtimeManager.Instance.Layer : null;
        string localUserID = Safe(() => layer?.GetLocalPlayer()?.UserID);
        float now = Time.realtimeSinceStartup;

        List<object> entries = new List<object>();
        if (GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) && inventories != null)
        {
            entries.Add(new
            {
                userId = localUserID,
                name = Safe(() => layer?.GetLocalPlayer()?.Name) ?? Configs.Photon_PlayerName,
                local = true,
                inRoom = layer != null && layer.HasJoinedRoom,
                // This game's own: what the game's inventories hold now
                source = "game",
                inventory = DescribeInventory(PlayerInventory.FromGame(inventories)),
                // A-07: this game's fishing "times not caught" counters
                fishingCounters = FishingCounters.FromGame()?.ToString(),
                fishingCountersTotal = FishingCounters.FromGame()?.Total,
                // A-05: this game's own mail (the game's MailManager; on a client its own once put in place of the host's)
                mail = PlayerMail.FromGame()?.Describe(),
            });
        }

        if (players != null)
        {
            foreach (NetworkPlayerData data in players.AllPlayerData.Where(d => d != null))
            {
                if (localUserID != null && string.Equals(data.UserID, localUserID, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                IPlayer player = Safe(() => layer?.ActivePlayers?.Find(p => p != null && string.Equals(p.UserID, data.UserID, StringComparison.OrdinalIgnoreCase)));
                entries.Add(new
                {
                    userId = data.UserID,
                    // The room name; for a player who has left, the one the host knew them by (a record's hobbit name may be a localisation key)
                    name = player?.Name ?? ItemIdService.Local?.NameOf(data.UserID) ?? data.UserID,
                    local = false,
                    inRoom = player != null,
                    hasHobbit = data.Player != null,
                    // Where the record puts their hobbit (G-21): where it stood when they left, or in the save this world came
                    // from; null when the record knows no place yet (they would start at the spawn point)
                    recordPosition = data.PositionKnown && data.PlayerData != null
                        ? new { x = Math.Round(data.PlayerData.Position.x, 2), y = Math.Round(data.PlayerData.Position.y, 2), z = Math.Round(data.PlayerData.Position.z, 2) }
                        : null,
                    // mirror: as the player's game last sent it (the host's copy, which its save writes); none: no inventory known
                    source = data.HasInventory ? "mirror" : "none",
                    counter = data.InventoryCounter,
                    secondsAgo = data.InventoryAt < 0f ? (double?)null : Math.Round(now - data.InventoryAt, 2),
                    missing = data.InventoryMissing,
                    inventory = data.HasInventory ? DescribeInventory(data.Inventory) : null,
                    // A-07: the player's own fishing "times not caught" counters, as their game last sent them
                    fishingCounters = data.HasFishing ? data.Fishing.ToString() : null,
                    fishingCountersTotal = data.HasFishing ? data.Fishing.Total : (int?)null,
                    // A-05: the player's own mail, as their game last sent it (its fingerprint matches theirs when in step)
                    mail = data.HasMail ? data.Mail.Describe() : null,
                });
            }
        }

        return new
        {
            players = entries,
            ownApplied = players?.OwnInventoryApplied,
            ownWasNew = players?.OwnInventoryIsNew,
            ownMailApplied = players?.OwnMailApplied,
            mailChanges = PlayerMail.Changes,
            startingInventory = service?.StartingInventory,
            newGameCurrency = InventoryManager_Patches.NewGameCurrency,
            service = service == null ? null : new
            {
                sent = service.Sent,
                sentFull = service.SentFull,
                counter = service.Counter,
                lastSentBytes = service.LastSentBytes,
                lastSentRecords = service.LastSentRecords,
                lastSentSecondsAgo = service.LastSentAt < 0f ? (double?)null : Math.Round(now - service.LastSentAt, 2),
                received = service.Received,
                receivedOld = service.ReceivedOld,
                destroyedHere = service.DestroyedHere,
            },
            log = service == null ? null : service.EventLog.Skip(Math.Max(0, service.EventLog.Count - 12))
                .Select(d => $"{Math.Round(now - d.At, 1)} s ago: {d.Text}").ToList(),
        };
    }

    /// <summary>An inventory by item name and count; the wardrobe (clothes, many) as a count only.</summary>
    private static object DescribeInventory(PlayerInventory state)
    {
        ItemManager items = Singleton<ItemManager>.Instance;
        object Describe(string key, bool listItems)
        {
            List<ulong> ids = state.Ids[key];
            if (!listItems)
            {
                return new { count = ids.Count };
            }

            Dictionary<string, int> byName = new Dictionary<string, int>();
            int unknown = 0;
            foreach (ulong id in ids)
            {
                Item item = items != null ? items.GetItem(ItemID.Create(id)) : null;
                if (item?.ItemType == null)
                {
                    unknown++;
                    continue;
                }

                string name = TypeName(item.ItemType);
                byName[name] = byName.TryGetValue(name, out int n) ? n + 1 : 1;
            }

            return new
            {
                count = ids.Count,
                items = byName.OrderBy(p => p.Key).ToDictionary(p => p.Key, p => p.Value),
                unknown,
                // The newest few item IDs (each game makes them in its own range, G-09)
                newestIds = ids.OrderByDescending(id => id).Take(5).ToList(),
            };
        }

        return new
        {
            currency = state.Currency,
            backpack = Describe(GameInventoryManager.kBackpackInventoryID, true),
            wardrobe = Describe(GameInventoryManager.kWardrobeInventoryID, false),
            gardening = Describe(GameInventoryManager.kGardeningInventoryID, true),
            seedBag = Describe(GameInventoryManager.kSeedBagInventoryID, true),
            // A-18b: each player's own; an older record lacks them
            tools = state.Lacks(GameInventoryManager.kToolsInventoryID) ? null : Describe(GameInventoryManager.kToolsInventoryID, true),
            recipes = state.Lacks(GameInventoryManager.kRecipesInventoryID) ? null : Describe(GameInventoryManager.kRecipesInventoryID, false),
        };
    }
}
