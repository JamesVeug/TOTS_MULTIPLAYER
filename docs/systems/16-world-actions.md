# World actions: request, apply, broadcast

**Status:** built in G-13 (2026-11-19) and seen in game with two instances on Photon (`TEST-RUNS.md`, G-13): picking forageables, the first world action. G-15 (2026-11-19, seen the same way) added global actions, which have no area and which the host decides: moves into, out of and within the household's inventories. G-16 (2026-11-19, seen the same way) added gifts between players, a second global action. G-17 (2026-11-19, seen the same way) added gardening: planting, watering, harvesting and a bed's day. G-18 (2026-11-19, seen the same way) added decorating: taking a placeable out of storage, placing or moving it, and putting it away. G-19 (2026-11-19, seen the same way) added forage spawners' refreshes at a date change, announced by the area's authority (BUG-61). A-04 (2026-11-21, seen the same way) added the shops: purchases, a global action the host decides, and the stock after the host's restock, announced (BUG-63). A-12 (2026-11-21, seen the same way) added the home's styling: a styling screen's commit, a global action the host orders. This page is how to use it; the rule it follows is `14-authority-and-areas.md` ("How a player acts on an area it does not own").

## Key files

- `TOTS_Multiplayer/Example/Services/WorldActionService.cs` — the routing: requests, the host's decision where each goes, results, refusals, the owner's freeze. A test bot has `Bot/SimulatedWorldActionService.cs` (decides and applies nothing).
- `TOTS_Multiplayer/WorldAction.cs` — the message (`WorldAction`, `WorldActionKind`, `WorldActionStage`, refusal codes `WorldAction.Reasons`) and the game half each kind supplies (`IWorldActionHandler`).
- `TOTS_Multiplayer/Example/NetworkEvents/WorldActionNetworkEvent.cs` — the three packets.
- `TOTS_Multiplayer/ForagingActions.cs` (`ForagePickHandler`) and `Patches/ForageableItem_Patches.cs` — foraging, the first user.
- `TOTS_Multiplayer/StorageActions.cs` (`StorageMove`, `StorageMoveHandler`), `Patches/InventoryManager_Patches.cs` (`Transfer`), `Patches/StorageUIScreen_Patches.cs` and `Patches/Inventory_Patches.cs` (the storage screen's trash) — the household's inventories (G-15), the first global action.
- `TOTS_Multiplayer/GiftActions.cs` (`Gift`, `GiftHandler`) and `Patches/BackpackInventoryScreen_Patches.cs` (the backpack screen's give) — gifts between players (G-16); `PlayerInventoryService` carries each game's last gift seen (G-14's message).
- `TOTS_Multiplayer/GardenActions.cs` (`GardenSync`, `GardenPlantHandler`, `GardenWaterHandler`, `GardenHarvestHandler`, `GardenDayHandler`) and `Patches/Garden_Patches.cs` — gardening (G-17).
- `TOTS_Multiplayer/DecorActions.cs` (`DecorSync`, `DecorTakeHandler`, `DecorPlaceHandler`, `DecorStashHandler`) and `Patches/Decorate_Patches.cs` — decorating (G-18).
- `TOTS_Multiplayer/ForageRefresh.cs` (`ForageRefreshHandler`) and `Patches/ItemSpawner_Patches.cs` — forage spawners' refreshes (G-19); `ControlTools.Night.cs` — `multiplayer_forage`.
- `TOTS_Multiplayer/ShopActions.cs` (`ShopBuy`, `ShopStockState`, `ShopSync`, `ShopBuyHandler`, `ShopRestockHandler`) and `Patches/BuySell_Patches.cs` — the shops (A-04); `ControlTools.Shops.cs` — `multiplayer_shops`, `multiplayer_test_buy` and the status's `worldActions.shops`.
- `TOTS_Multiplayer/StylingActions.cs` (`StyleChange`, `StylingSync`, `StylingHandler`) and `Patches/Styling_Patches.cs` — the home's styling (A-12); `ControlTools.Styling.cs` — `multiplayer_styling`, `multiplayer_test_style` and the status's `worldActions.styling`.
- `TOTS_Multiplayer/ControlTools.WorldActions.cs` — the status's `worldActions` (`worldActions.garden` since G-17) and `multiplayer_test_pick`; `ControlTools.Storage.cs` — `worldActions.storage` and `multiplayer_test_storage_move`; `ControlTools.Gifts.cs` — `worldActions.gifts`, `multiplayer_give` and `multiplayer_test_send_inventory`; `ControlTools.Decor.cs` — `worldActions.decor` and `multiplayer_test_decor_take`.

## The round

Every change to an area is decided by that area's authority (`14-authority-and-areas.md`: the host for every area no client owns; the owner in the fallback).

```
the authority's own player             any other player
  game code runs as always               Use → patch → WorldActionService.Request
  patch → WorldActionService.Announce      (nothing changes here)      │
        │                                                               ▼  WorldActionRequest
        │                                                         the host routes it:
        │                                     owns it? ─ a client ─► WorldActionRequest to the owner
        │                                     live here? ─ yes ────► decide here
        │                                     loading / not granted yet ─► hold (8 s at most)
        ▼                                                               │
  WorldActionResult (Host-sequenced) ◄── handler.Validate + Apply ◄─────┘   or WorldActionRefused
        │                                                                     back to the requester
        ▼
  every game: handler.ApplyResult (the world half, idempotent)
  the requester first: handler.Grant (its own half: the picked item)
```

- **Packets** (`PacketCodes`, entries in `Plugin.cs`):
  - `WorldActionRequest` (70), unsequenced: requester → host, host → owner.
  - `WorldActionResult` (71), **Host-sequenced**: the host stamps and sends it to everyone (an owner's goes to the host first, which applies it to its own copy and passes it on). A joiner parks results with the rest of its packets and replays those its snapshot lacks once its world has loaded (`06-network-services.md`, Join handshake).
  - `WorldActionRefused` (72), unsequenced: back to the requester, always through the host. An owner that no longer decides the area answers `notAuthority`; the host then routes the request again (at most `MaxHops`, 6 times).
- **First wins**: the authority decides requests in the order they reach it, with the game's live objects; a later request for the same thing fails `Validate`. The authority's own player acts at once, so in a true tie the authority wins (seen: both games picking within 1 ms, the host won; B firing 0.3 s earlier, B won).
- **No prediction**: a player who asks changes nothing until the answer (over Photon US East: 0.46-0.50 s). The game's own animation for the action plays at once.
- **Time limits**: a requester counts a request as refused (`noAnswer`) after `RequestTimeoutSeconds` (10 s); the host holds a request at most `RouteWaitSeconds` (8 s) while nobody can decide it (its own load of the area under way, or a client's claim not granted yet), then refuses it (`noAuthority`).
- **The owner's freeze** (the handoff "the host arrives in an area another player owns"): when the host loads an area a client owns, it asks the owner for a last snapshot (`AreaStateService.TakeOverReason`). From that moment the owner does not decide the area any more (`WorldActionService.FreezeForTakeOver`): its own player's actions there go through the host like anyone's, and the host holds them until its own load has read that snapshot. A later area table that names the game as owner again lifts the freeze. Actions the owner did before it got the request are in the snapshot, and their results reach the host too (applied twice, harmlessly).
- **Outside a shared world** (offline, alone in a room, not yet synced) nothing is sent and the game acts as always: `WorldActionService.InSharedWorld` is false and `IsAuthorityFor` is true.

## Adding a world action (G-14 onwards)

1. Add a `WorldActionKind` value.
2. Write an `IWorldActionHandler` (see `ForagePickHandler`):
   - `Validate(action, out reasonCode)` — on the authority, against its live objects. Return null to go ahead, or a text and a code from `WorldAction.Reasons` (`gone`, `notReady`, `noRoom`, ...).
   - `Apply(request)` — on the authority: the **world half** only, with the game's own code; return what the others need to repeat it (`WorldAction.Data`, the handler's own format).
   - `ApplyResult(result)` — on every game that gets a result, the authority included: repeat the world half if this game has the target and has not done it. Must be safe to run twice and on a game that does not have the area loaded (the host applies owners' results to its item records).
   - `Grant(result, context)` — on the requester only, before `ApplyResult`: its own half (an item into its inventory). Prefer running the game's own method for the action (set a flag so the patch lets it through), with a fallback for when the target is no longer shown.
   - `OnRefused(refusal, context)` — on the requester: show it the way the game shows a failed action.
3. Register it once at start: `WorldActionService.RegisterHandler(new MyHandler())` in `Plugin.Awake`.
4. Patch the game method the action runs through (`Patches/<GameType>_Patches.cs`):
   - not `InSharedWorld`, or the object is in no streamed area (`WorldActionService.TryGetArea`) → let it run;
   - `IsAuthorityFor(area)` → let it run, and in a postfix `Announce` it if it happened;
   - otherwise `Request(kind, area, name, target, data, context)` and skip the original. `context` is any object the handler needs later (what the player saw when it asked).
5. Add a line to the status (`ControlTools.WorldActions.cs`) and a check to the backlog task.

An action that also touches global state (shared storage, a player's money) runs on the area's authority; when that is an owner it first needs the host's half (`14-authority-and-areas.md`, "Who decides what"). Decorating (G-18) splits it into two actions rather than one with two steps: the global half (taking the item out of storage, putting it back) is a global action the host decides, and the area half (where it stands) is decided by the area's authority once the item is in the player's hand.

## Global actions (G-15)

An action on state no area holds (the household's inventories) has an empty area key (`WorldAction.IsGlobal`): the host decides it, always against its live objects, and nobody else ever does.

- `IsAuthorityFor("")` is true on the host only (and outside a shared world). The host's own player acts with the game's code and announces it; a client requests it.
- The host routes a global request straight to its handler (`Validate`, `Apply`): no owner, no hold, no area to be live. The result is Host-sequenced like any other, so a joiner parks and replays it.
- The handler's `AreaName` is only for logs ("in the household").

## Storage (G-15)

**Whose:** every inventory of the game's `InventoryManager` that is not a player's own (`PlayerInventory.Keys`, G-14) belongs to the household, the host's world: `Storage`, `Pantry`, `ChickenTrough`, `Tools`, `Recipes`, `Quest`, `Mailbox` (`StorageMoveHandler.IsHousehold`). A shop's inventory or any other is neither.

**The game's side:** the storage screen (`StorageUIScreen`: the pantry, the chicken trough) moves stacks with `InventoryManager.Transfer` (after its own check, `CanTransfer`: `StorageAspect.ValidInventories` and room), and throws them away with `Inventory.Remove(items, destroyItem: true)` in `ConfirmStorageTrash`. `Transfer` is the only caller of `AddFromTransfer`, and only the storage screen calls `Transfer`.

- **On the host** both run as always (items in no inventory any more, taken by a client a moment ago, are left out of a `Transfer` so the game's code does not throw), and a postfix announces what moved, with the items' records.
- **On a client** a `Transfer` that touches a household inventory (from it or into it) is asked of the host, one request per inventory the items come from, and nothing moves; likewise the screen's trash of household items. A request for a stack already asked about is not sent again.
- **The host decides** (`StorageMoveHandler.Validate` / `Apply`): a take-out moves the items still in its inventory (none: refused `gone`, the first request wins); a put-in needs each item to be in none of the host's inventories nor another player's record, to belong in that inventory (`notAllowed`) and to fit (`noRoom`). The request carries the records of items leaving the player's own inventory, which the host applies first (its mirror can be a moment behind). The host moves the items with the inventories' own `Remove` / `AddFromTransfer`, and **keeps the requester's mirror (G-14) in step**: the IDs leave the record's inventory they came from or enter the one they go to. The result carries the item IDs moved and their records.
- **The requester** (`Grant`) runs the game's own `Transfer` (or `Remove` for trash) for the items it shows where they were; an item it lacks is made from the result's record and put straight in. Items taken out that no longer fit its inventory are sent back with another request.
- **Every game** (`ApplyResult`, idempotent) makes or updates the items from the records, takes them out of the household inventory they left and puts them into the one they went to; a move into a player's own inventory changes nothing on the other games (they do not hold other players' inventories; the item record stays, unattached). An open storage screen follows by itself (its grids watch the inventories); its stack count is set again.
- **A stale mirror message:** a client message sent before the host's answer may still list an item the household now holds; the host leaves it out of the player's record (`mirrorItemsLeftOut`). The reverse (a take-out the message does not show yet) leaves the item out of the record until the client's next message, about a second.
- **A refusal** plays the storage screen's own failed-transfer sound, and for `noRoom` its "full" animation.

Seen (`TEST-RUNS.md`, G-15): B's put-in on A 0.69 s after B's request, a take-out on A gone from B's open screen, both taking the last item in one millisecond (the host won, B refused `gone` in 0.45 s) and B 0.3 s first (B won); never an ID in two places; trash both ways.

## Gifts (G-16)

**What:** a player gives items from their backpack to another player in the room. The game has no player-to-player exchange; a gift is a global world action (`WorldActionKind.Gift`, `GiftHandler`): the host decides it, against its own backpack and its mirrors of the clients' (G-14, `09-world-sync-and-save-data.md` section 4). The items keep their IDs and records (G-09): the same carrot changes hands.

**The in-game way: the game's own backpack screen.** With another player's hobbit within 3.5 m (`GiftHandler.GiveRange`, the nearest one), selecting an item in the Backpack tab shows the screen's use hint as "Give to *name*", and choosing it (the grid's pick: click or the confirm button, which in the base game does something only for a seed) opens the screen's own quantity picker, as its trash does, with the transfer look, up to the stack's count. Confirming gives that many; closing the picker gives nothing (`Patches/BackpackInventoryScreen_Patches.cs`). Seeds, the Tale Items and Seed Bag tabs, the fishing screen, and items the game does not let the player throw away (`ItemManager.CanTrash`) keep the game's behaviour. Decided against: the game's mail (`MailManager.QueueGenericMail`) and rewards (`RewardsManager.QueueReward`) both give new items made from the game's databases (a mail ID, a reward key), not the given items with their IDs, and mail arrives on the next morning; the NPC gifting screen is tied to dialogue, quests and relationships. `multiplayer_give` does the same give from a control tool.

**The round:**

- **The host's own player gives:** the host checks and does it at once (its backpack's `Remove`; the receiver's record gains the IDs) and announces it (`Announce`, Host-sequenced).
- **A client gives:** it first sends its inventory now (`PlayerInventoryService.SendNow`, on the same reliable channel, so the host's mirror of it is current when the request arrives), then takes the items out of its backpack and holds them (`EscrowIds`: its inventory messages still list them as its own) and asks the host (`Request`). Until the answer the player cannot use them.
- **The host decides** (`Validate`, `Apply`): the receiver is in the room, is not the giver, and its record has an inventory (it has finished joining); every item is in the giver's backpack (the host's own, or the giver's record, after applying the request's records) and in no household inventory or other player's record; the items fit the receiver's backpack by the game's stack rules (`Inventory.CanAdd`: the host's own backpack, or a scratch inventory holding the receiver's mirror at the capacity its game reports in its inventory messages). Refusals: `notOwned` (not all held), `noRoom`, `gone` (receiver left), `notReady`. Then it moves the IDs: out of the giver (its own backpack with the game's `Remove`, or the giver's record), into the receiver (its own backpack with the game's `AddRange(items, showGainedItemPrompt: true)`, or the receiver's record), numbers the gift (`Gift.Number`, in the order it decides them) and broadcasts the result with every item's record.
- **The giver's game** (`Grant`, then `ApplyResult`) lets go of the held items and plays the game's gift sound (`ConfirmGift`); a refusal puts them back into its backpack (quietly, no toast) and plays the failed-transfer sound. A result that comes after the request timed out (`noAnswer`, 10 s, items put back) takes them out again: the host's decision stands.
- **The receiver's game** (`ApplyResult`) makes the items from the result's records and puts them into its backpack with the game's own `Inventory.AddRange(items, showGainedItemPrompt: true)`: the "item gained" toast, the game's item-added event (quests that count items gained), the new-item badge. An item that no longer fits (the receiver's backpack filled in the moment the host's mirror was behind) goes in over the capacity, logged, so nothing is lost (`forcedIn`).
- **Other games** do nothing (they do not hold other players' inventories).

**Late inventory messages** (G-14's mirror; "nothing doubles or goes missing"): an inventory message a player's game sent before it applied a gift arrives after the host moved the items: the giver's would still list them, the receiver's would lack them. Each message carries the last gift number its game had applied (`GiftsSeen`, `PlayerInventory.Update` format 2), and the host keeps the gifts it decided for clients in a ledger until both players' messages show them (`GiftHandler.OverlayUnseenGifts`, `PruneLedger`): every gift a message does not show yet is laid over it before it becomes the player's record (the giver's loses the items, the receiver's gains them). Seen both ways (`TEST-RUNS.md`, G-16).

**Leaving:** a client that leaves the room with a gift unanswered puts the held items back into its own game (`OnLeftRoom`); the host's records keep what the host decided, and a rejoin takes the host's record. Not seen yet (G-21).

Seen (`TEST-RUNS.md`, G-16): A gave B 2 Carrots with the tool and with the screen, B gave back (0.50-0.51 s a round), the same IDs on both; the toast on the receiver; more than held refused (on the giver's game, and by the host with `unchecked`); a full backpack refused both ways; both late-message cases put right; never an ID in two places.

## Gardening (G-17)

**Who decides:** the bed's area authority (the area of the bed's streamed scene: the home garden's beds are dynamic items of `World_3_2`). A bed shown in no streamed scene would be a global action the host decides (`GardenSync.TryGetArea`; not seen). Each kind's patch runs the game's code on the authority and announces it; any other game asks and changes nothing until the answer. Item IDs: a plant is made in the authority's range; produce and seeds in the harvester's (G-09).

**Planting** (`GardenPlant`, `GardenPlantHandler`, patch on `GrowthMediumAspect.Instance.Plant(ItemType, Vector3, Quaternion)`): the game runs it when a seed is placed in planting mode (`PlacedSeedPlantSpawner.OnMoveEnd`, after `Placeable.CheckPlantValidity`) and when a planting quest is skipped; `PlantingDecorationMode.PlacedSeed` destroys the seed, which came out of the planter's own seed bag (G-14).
- A requester asks with the plant type, place, rotation and bed (the request's target is a number of its own, so one bed can take several plantings at once). Nothing grows yet; the seed is spent.
- The authority checks the bed is there and shown, the season (`PlantableSeasons`), and the game's distance rule against the plants in the bed now (`Placeable.IsTooCloseToOtherPlants`, with 5 cm of allowance: the first request wins a spot); plants with the game's `Plant`, without raising the game's planted event (`GardenManager.NewPlaceableSeedPlantedEvent`: the planter's quests, not the authority's); and broadcasts the plant's ID, type, place, bed and state (`GardenableAspect.Instance.WriteSaveGame`).
- Every game that shows the bed makes the same plant with the game's own `Plant` (prefab, parent kinetic, streamed scene), with the item counter set to the authority's ID for that one call, and gives it the authority's state. A game that does not show the bed makes nothing: its area's copy brings the plant at its next load (G-12).
- The planter (`Grant`) raises the game's planted event. A refusal gives it a seed of that kind back (`SeedBag.Add`, quietly) and plays the game's failed-planting sound (`PlantSeedsFail`).

**Watering** (`GardenWater`, `GardenWaterHandler`, patches on `GrowthMedium.AddWater` and `WateringStopped`): the can pours every frame it is held over soil and adds each frame's water to every bed under its splash.
- A requester adds nothing: it collects the pour per bed and asks for it once 0.15 s have been collected, one request per bed at a time (`HasPending`); what it pours meanwhile goes with the next request as the answer comes, and the rest when the pour stops. Seen: a 3-second pour went as 8 requests, each answered in 0.45-0.60 s.
- The authority adds the amount (`GrowthMediumAspect.Instance.AddWater`) and broadcasts the bed's level; its own pour is announced as the level every 0.25 s and when it stops.
- Every other game sets the bed's level (the authority keeps its own). The game's watered event (`GardenManager.PlantWateredEvent`: quests that ask for watered plants) is raised by the game whose pour made the bed watered: the authority's own by the game, a requester's by its `Grant`.
- **The can's water is each player's:** every game empties only its own copy of the can (the can item is in the household's Tools inventory, G-15, but its water level is never sent). Seen: after both watered, A's can 9.5, B's 9.05.

**Harvesting and digging up** (`GardenHarvest`, `GardenHarvestHandler`, patch on `Gardenable.Interact`): what Use runs on a plant once the game allows it (ripe and the produce fits the backpack, or the removal tool in hand).
- The authority checks the plant is there and ripe (`gone` otherwise: the first request wins), then does the plant's half: `GardenableAspect.Instance.Harvest` (back to growing its crop, or destroyed after its last harvest, as `Interact` does), or destroys a dug-up plant. The result carries the plant's state, or that it went, and the produce type, quality and yield.
- The harvester's `Grant` runs the game's own `Interact` for its player (produce into its backpack and any seeds into its seed bag with the "item gained" prompts, gardening club XP, the game's harvested event); its plant's half is then put right by the result. If the plant is no longer shown or ripe there, the produce is made from the result.
- Every game then gives the plant the authority's state, or removes it. A refusal is only logged (the game has no words for it).

**A bed's day** (`GardenDay`, `GardenDayHandler`, patch on `GrowthMediumAspect.Instance.DateChanged`): at a date change every placed bed takes the day's rain, grows its plants (`UpdatePlantGrowth`: by season and whether the bed is watered, with a random draw for quality) and loses a day of water.
- The authority runs it with the game's code and announces the bed's state (water, rain day) with every plant's.
- A game that shows the bed but does not decide its area **skips the game's own day for it** and takes the authority's state when it comes (whichever arrives first, the clock's date change or the state, the bed is grown once). So stage, growth and quality match; a plant that becomes ripe raises the game's `GardenableFullGrown` there too.
- A bed a game does not show grows by the game's own day there; its area's copy (G-12) replaces it at the next load.
- Seen: two `debug_next_day`s on A, both games CropGrowth, then Harvestable, quality 1; B skipped and applied 6 beds each time.

**Not done / not seen:** a refused planting (seed back), two players harvesting one plant at once, digging up, the global fallback for an unstreamed bed, a garden area a client owns (its periodic snapshots carry the beds too), the Steam transport. The game's gardening debug panel (water all, grow a day, stop drying) changes the game it runs on only. From the code, not seen: a planting refused while the planter is still in planting mode gives the seed back to the bag, but the mode's seed carousel shows one fewer until the mode restarts.

## Decorating (G-18)

**What:** decorate mode's furniture and decorations (placeables: `Placeable`, an item shown in `PlaceableAspect`'s context). An item is in one of three places: a household inventory (the storage, the pantry: G-15, the host's), a player's hand (decorate mode's Moving state), or placed in the world (a dynamic item of the streamed scene at its place, or standing on another placeable). Seeds and plants are G-17's planting; a shared meal's dishes are left to each game. The game's own code does every change: these actions say who decides and repeat it on the other games.

**The three actions** (`DecorActions.cs`; the patches in `Patches/Decorate_Patches.cs`):

| Action | Kind | Decided by | The game's call it hooks |
|---|---|---|---|
| Take: out of a household inventory into the hand | `DecorTake` | the host (global) | `DecorationUtils.UnstashAndDecorate` (the storage page's pick, duplicate, the chain after a placement) |
| Place: from the hand, or a placed item moved, to a place | `DecorPlace` | the authority of the area the place is in | `Placeable.InternalMoveEnd` (every move ends there, placed or put back) |
| Stash: from the world or the hand into a household inventory | `DecorStash` | the host (global) | `Placeable.InternalStashed` (the stash button) and `Placeable.Stash` (a move from storage cancelled) |

- **Take is asked, not predicted.** The first player to ask gets the item: with two players taking the top chair of a stack in the same millisecond, the host won and the other was refused `gone` (the storage screen's failed-transfer sound). A client's pick changes nothing; the host takes the item out of its storage and notes it in that player's hand (`DecorSync.Hands`, on every game from the results); the client's `Grant` runs the game's own `UnstashAndDecorate` (the item comes into the hand about 0.5 s after the pick, as from the storage page). If the client can no longer hold it (left decorate mode, holding something else), it hands it back with a stash. Every other game takes the item out of its copy of the inventory, so its storage page no longer offers it. After a placement from storage the game takes the next item of the kind out (the chain); a client skips that for a household inventory (`DecorateInput.Moving.CanDecorateAgain`) and picks the next one from the storage page.
- **Place and stash are the player's own game first.** An item in the hand is that player's alone, so its placement cannot clash with anyone's: the player's game puts it down with the game's code at once, and tells the area's authority (place) or the host (stash). The authority checks the item is in no other player's hand and not put away meanwhile, and does the same with the game's calls; a refusal puts the item back where the last decided action left it (`DecorSync.LastKnown`). A placed item can be picked up by two players at once (nothing marks it taken): both moves happen, in the order the authority decides them, so the last decided place stands on every game (seen: A's move then B's, B's place on both). A game whose own player is moving an item when another player's place for it arrives leaves it in the hand and notes the place; a stash of an item a player is moving ends that move first (the game's own cancel, quietly) and puts it away.
- **Every game** (`ApplyResult`) puts a placed item where the result says, with the game's calls as its placement leaves a placeable (`DecorSync.Show`: the placeable context, the root's position and rotation under the item it stands on with `Kinetic.SetPosition`, the stack heights, the home's styling areas, the display state), or takes it out of its world when it does not show that place (its area's copy brings it, G-12); and puts a stashed item away with `InventoryManager.Stash`. An item already at the place, or already put away, is left as it is.
- **A client-owned area:** the storage half is the host's (take and stash are global) and the world half the owner's (place), so an owner places in its own area at once and announces it, and its result reaches the host like any other. The owner's game applies a stash's world half from the result. Not seen in game (the host decided every area B loaded).
- **A player who leaves the room** with an item in hand: the host puts it back into the inventory it came from and announces it (seen). An item in a client's hand when the host saves is written into the inventory it came from (BUG-62, fixed in G-20; `09-world-sync-and-save-data.md` section 5).
- **The area of a place:** the streamed scene at the item's position, or that of the item it stands on (as `Kinetic` assigns it). A place in no streamed scene is decided by the host and shown by every game.

Seen (`TEST-RUNS.md`, G-18): B placed a chair from storage (take 0.55 s, place 0.50 s), the same position and yaw on A, the storage 3 → 2 on both; A moved it and B followed; B stashed it, gone from A's world and back in storage on both; both in decorate mode: a same-millisecond take, two placements at once, one chair moved by both at once, a stash of a chair the other player held, a leaver's chair put back; never an item in two places.

**Not done / not seen:** the placement's validity is not checked again on the authority (two different items placed at the same spot at once both stand); items standing on others (a lantern on a table) and wall decorations were not tried; a refused placement; a client-owned decorated area; shared meals' dishes (A-08); the Steam transport. Another player's item in hand is not shown while they hold it (it appears where they put it down).

## Shops (A-04, BUG-63)

**Whose:** the shops' stock is the host's (global state: `ShopStockHandler`, a save system the join snapshot carries): its items under the host's IDs, their prices, each shop's refresh date and days. The coins are each player's (G-14). Bought items go where the game puts them, the item's `StorageAspect.DefaultInventory`: food into the backpack, clothes into the wardrobe, seeds into the seed bag (each player's own), furniture and decorations into the Storage (the household's, G-15). Seven shops on the test save, about 250 items.

**Purchases** (`ShopBuy`, a global action, `ShopBuyHandler`; the patch on `BuyUIPanel.CompletePurchase`, what the buy page's confirm runs):
- **The host's own purchase** runs the game's code for the items of the stack still in its stock and held by nobody, and is announced. A transaction opened before another player bought part of the stack (the game's open transaction keeps the items it was opened with) buys the part left (the game's purchase for that part) or nothing (the failed sound). The shop screen's preview of the selected stack's first item does not count as held.
- **A client's purchase** is asked of the host with the stock items it picked; nothing changes until the answer (seen: about 0.5 s). Its game holds the price back from its coins meanwhile (a second purchase it cannot afford with what is left shows the game's "can't afford" warning), and does not ask twice for the same items.
- **The host decides** (`Validate`, `Apply`): each item still in that shop's stock and in no inventory or player's record here (the first request wins; a part still there is sold), at the price asked, and room in a household inventory it goes into (`noRoom`). It takes them out of its stock and puts them in: into its own household inventory, or, for the buyer's own inventory, into the buyer's mirror (G-14) with the price off its coins. The result carries the items sold and their records.
- **The buyer** (`Grant`) runs the game's own `CompletePurchase` for exactly those items on its open shop screen (the coins, the items into their inventory with the "item gained" prompt, the game's records of what it bought, the stock); without the screen (closed meanwhile, or the test aid) it does the same with the game's calls. A refusal costs nothing and plays the storage screen's failed sound (the shops have none), with the "backpack full" warning for `noRoom`. A late answer, after the request timed out, is still carried out.
- **Every other game** takes the items out of its copy of the stock and repeats a household inventory's half.
- **Selling** stays each player's: the game destroys the sold items and adds the coins, G-14's message tells the host; the stock never changes.

**The stock** (`ShopStock`, `ShopRestockHandler`, announced only; patches on `ShopStockHandler.OnNewDay`, `ShopStock.RefreshStock`, `ResetAllShopStockDebug`):
- A client in a shared world skips the game's `ShopStockHandler.OnNewDay` (and its debug restock): it never rolls a stock.
- The host restocks with the game's code and, at the end of its date change, announces every shop whose stock, days or refresh date changed since it last told everyone (`ShopStockState`: date, days, the items in order with their records, the prices). A night raises the date change more than once; the repeats change nothing and send nothing.
- Every other game makes its copy of the shop match: makes the items it lacks with the host's IDs, sets the store (in the host's order, so an open screen follows), prices, days and date, and the game's "new goods" badges after a restock.
- **The old stock:** the game clears a restocked shop's items from its store but never destroys them (about 240 items a night, in every save, single player too). In a shared world the host and every copy destroy the old items nothing holds (no inventory, no record, not shown, in no shop), so restocks no longer grow the save and the join snapshot.
- The game's removal of bought stock (at once, or after the sold-out animation) skips an item no longer in the store instead of throwing.

Seen (`TEST-RUNS.md`, A-04): B's screen purchase (545 ms), furniture into the Storage on both games, the last item bought by both at once (the host won, B refused and kept its coins), B first, a stale transaction on the host buying the part left, B's sale; after two shared nights every shop's stock equal on both games, B's own-range items not growing and the host's restocks replacing the old stock.

**Not seen:** purchases into the wardrobe or seed bag, `noRoom`, a timed-out purchase answered late, the debug restock, a client in a shop when the host's restock arrives, more than one client, Steam. **Not done:** NPC trades (`TradingHandler`) stay each player's (G-14's mirror follows); each player's "new goods" badges and records of what they bought are their own.

## Home styling (A-12)

**What the game has:** a styled surface (a room's walls, floor, ceiling, beams, a door, window or frame, the exterior's walls) is a `StylingFeatureValueSwapper` on a static streamed item of the home's scene (`HouseInterior`: 173 surfaces, 16 style categories), in a decoration area (`DecorationAreaContents`: a room or a passage, in one of the story's unlock areas). Per style category it has a saved and an applied **shape** (prefab style: swaps the surface's prefab) and **colour** (a material); the saved ones are its streamed data, so they are in the scene's buffer (G-12). `StylingManager` keeps the screen's state and the **universal styles** (per category, the style applied everywhere; its own save block). In decorate mode the player touches a surface and presses Style: the page previews each option (applied, not saved) and commits with **Apply here** (`ApplyStyleLocally`: the surface, or every surface of that category in its `DecorationAreaContents`; the universal style removed) or **Apply everywhere** (`ApplyStyleEverywhere`: then every surface of that category in every unlocked room, and the universal style set). Styling costs nothing: the options are fixed in the assets (`StyleValues.Available`, never changed by the game), the rooms are the story's.

**A change** (`Styling`, a global action, `StylingHandler`; data `StyleChange`: the category, the shape and colour, each surface it saved by area key and static item ID with the state the commit left it in, "everywhere", and the universal style set, removed or unchanged):
- **The player's own game commits at once** with the game's code (the patches on `StylingManager.ApplyStyleLocally` and `ApplyStyleEverywhere` note each surface's style before, then send the change; the `ApplyStyleLocally` that `ApplyStyleEverywhere` runs first is part of its change). A style takes nothing from anyone, so there is nothing to wait for (as G-18's placement). The host announces its own; a client asks the host.
- **The host decides** (`Validate`): the category, shape and colour exist in its assets and are available, the room is unlocked in its world. It makes the change in its world (`Apply`) and broadcasts it. A refusal (or no answer) puts the requester's surfaces back to their style before the change if they still have the change's, and the universal style with them.
- **Every game** (`ApplyResult`, the host's and the requester's own included) repeats it on the surfaces it has loaded, as the commit styles the room's other surfaces: `ApplyPrefabStyle`, `ApplyColourStyle`, `SavePrefabChanges`, `SetColourChanges`, with `StylingManager`'s current category set to the change's for the calls. A surface whose saved style is already the change's is skipped (the player's own change coming back; a preview of this game's player on it stays). "Everywhere" also styles every surface of the category in this game's loaded unlocked rooms. Then the universal style. Linked parts follow through the game's own calls (a window's shape changes the shapes of the wall parts around it and the linked exterior wall). Applied in the host's order on every game, the change decided last is what everyone shows.
- **A player on the styling screen** for a surface another player's change touches: the page is rebuilt with the game's own refresh (`DecorationStylingPage.SetupOptions`) and shows the new style as the applied one.
- **Opening the screen** runs the game's set-up for the room (`SetupPrefabAndColourStyles`: the category's surfaces in the room get the universal style, or the touched surface's, saved). It usually changes nothing; when it does, the surfaces it re-saved are sent as a change too.
- **Saving and joining:** nothing extra. A surface's saved style is in its scene: the host's live scene, the owner's snapshot or the host's stored buffer (G-12), so the join snapshot, an area copy and the host's save (G-20) carry it; the universal styles are in the `StylingManager` block of the host's save.

Seen (`TEST-RUNS.md`, A-12): B's change of a room's walls on A in 0.48 s, a floor, A's change back on B; three races on one surface (8 ms apart, B 0.3 s first, B 1 s first), each ending the same on both games with the change decided last; Apply everywhere with the universal style; the styling screen itself on B, and B's open page shown A's change; a window's shape with its linked parts; a save, a rejoin and a reload with the same styling.

**Not seen:** a refusal and its putting back, a set-up re-save, a client-owned home scene, more than one client, Steam.

## Forage refresh (G-19, BUG-61)

**What:** a forage spawner (`ItemSpawnerLocation` with its `ItemSpawner`, a static item of a world tile) refreshes at a date or season change when its days are up, and as its scene loads if they were up meanwhile: new forageables (items made in that game's range), their spawn points and counts, and the next interval, all drawn at random. Two games doing it would disagree (BUG-61).

- **Only the area's authority refreshes at a date or season change.** Every other game skips the game's own refresh there (`ItemSpawnerLocation.OnDateChanged` and `OnSeasonChanged`, keeping the date and season the handler records). The refresh as a scene loads (the season event's new-listener call inside `LoadEnded`) is left to the game: a replica's copy comes from the host (G-12), so it is due only when the authority's is.
- **The authority announces each spawner** once the spawner has made its items (`ItemSpawner.DoItemsRefresh`, Refresh or RemoveAll; the game makes one item a frame): `ForageRefresh`, target = the spawner's static item ID in its scene, data = its refresh date and days, its counts and each of its items (the item record, shown or not, place, harvestable, destroyed when picked, quality).
- **Every game with the area loaded makes the spawner match:** makes the items it lacks with the authority's IDs (as an area copy does, `AreaState.ApplyItemRecords`), shows, hides or moves them (`Item.SwitchContext` to the forageable's context, as the spawner's own refresh does), sets harvestable and quality, destroys the spawner's items the authority does not have (a refresh of its own from before, or gone there), takes a refresh of its own still queued off the game's queue, and raises the spawner's `ItemsRefreshed` (bee hives' art, item finders, quest conditions). A game without the area loaded takes nothing (its next load reads the host's copy); the host takes an owner's item records.
- **Volume:** a night's date change announced about 240-430 spawners on the host (about 115 bytes each without new items), one or a few a frame as the game refreshes them; the host also announces the refreshes as tiles load.

Seen (`TEST-RUNS.md`, G-19): after each of four shared nights, every area both games had loaded had the same spawner fingerprint on both (`multiplayer_forage`); B skipped its own refreshes and made the authority's new forageables with A's IDs.

**Not seen:** a client-owned area's spawners (the owner announces, the host keeps the records), a season change, `SetSpawnedItemsEnabled` (quests switching a spawner on or off: each game still does its own), the Steam transport.

## Foraging (G-13)

`ForageableItem.Interact` is what the game's Use runs once its `InteractableItem` has allowed the pick (tool and room checked). In a shared world:

- **The authority** (host, or the owner) picks with the game's code; the postfix announces it with `[destroyed: bool]` (a plant is destroyed; a bush is set not harvestable).
- **Anyone else** asks (`ForagePickHandler.RequestPick`): skipped when the plant is not harvestable or a request for it is out, and left to the game when the item would not fit (the game refuses that itself). The authority checks the plant is there, harvestable and shown, destroys it (invoking `OnInteractSuccessful` first, which empties a beehive's art) or empties the bush, and broadcasts. The requester's `Grant` runs the game's own `Interact` for its player: the item goes to its backpack (made in its own ID range, G-09) with the "item gained" prompt, foraging club XP and the game's `ForageablePicked` event (quests that count picks). If the plant is no longer shown there, the item is made from what the pick saw.
- **A refusal** plays the game's failed-pick sound (`InteractableItem.m_HandsFailureInteractSound`, which the game wires but never reaches in practice) and, for `noRoom`, its "backpack full" prompt. The game has no words for "someone else picked it first": in the base game a plant that vanishes as you press Use just does nothing. Whether a forageable has that sound was not seen yet (the line is logged since after the run).
- **The harness** (TOTS_Control's `gather`) records a Use that added nothing although the item would fit as `pending`, and waits up to 12 s for the pick, the plant to go (someone else got it: skipped), or the backpack-full prompt.

## Not done

- **Gardening** (G-17): see its section; quests are each player's for planting, watering and harvesting (the game's events are raised on the game of the player who did it), whose quests count is A-01's.
- **Gifts** (G-16): only the backpack's items; no coins, no wardrobe or seed bag items, no two-sided trade (a gift each way does it). A gift between two clients (it needs a third player), a timed-out request with its late result, and leaving with a gift unanswered were not seen.

- **Other household changes on a client** stay local: cooking with pantry ingredients (A-06), rewards and mail into household inventories (A-01, A-05), a shared meal's dishes (A-08). Furniture bought into storage is shared since A-04. A client's moves do not raise the game's `TransferredItem` event on the host (quests that count it are the host's, A-01).

- **Pick-ups** (`CollectibleInteractionHandler.Interact`: an item lying in the world put into an inventory) are not world actions yet: on a replica they stay local, as picks did before G-13.
- **A request held during the host's own load** was not seen: in the take-over run the host's load had finished before B's request arrived (0.4 s after the freeze).
- **A request passed on to an owner** was not seen: with two players the owner's own picks are its own (announced), and the host's player stands only in areas the host decides. It needs a third player, as does an owner that is not the requester. Not run on the Steam transport either.
