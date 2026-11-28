# Backlog

Planned changes to the game, in order: fixes for the game's own defects first, then changes and additions. Not shipped: the player-facing list of what this mod changes is `UnofficialPatch/README.md`. Task IDs are `U-nn`. A task is done when it has been seen in the running game; it then moves to the README (what it changes) and the changelog, and leaves this page.

| # | Task | Kind |
|---|---|---|
| 1 | U-03 A placed decoration that sticks out of the decorating bounds cannot be selected again | Bug fix |
| 2 | U-01 Fish stack higher (5) | What's changed |
| 3 | U-02 A woodpile or stone store outside (**needs the user**: the game has no wood or stone items) | What's new |

## U-03 — A placed decoration that sticks out of the decorating bounds cannot be selected again

- **Added 2026-11-29 at the user's request** ("players placing decorations then unable to select them since they are outside the bounds"). Not reproduced yet.
- **What the player sees:** a decoration put down near the edge of where decorating is allowed (the homestead's dotted outline outside, a room's inside) cannot be picked up, moved or put away afterwards: decorate mode's pointer does not take it.
- **The cause, read in the game's code (2026-11-29):**
  - Decorate mode points with a ray from the camera and drops every hit whose point lies outside the decorating boundary, before it looks at what was hit (`DecorateInput`'s two hit filters: `Boundary().ContainsWorldPoint(hit.point)`). That holds for picking up a placed item as much as for choosing where to put one.
  - Placing checks only that same point, where the item is set down: nothing checks the item's own extent. So a large or turned item set down near the edge can reach over it.
  - Afterwards only the part of it inside the boundary can be pointed at. When the camera sees only the part outside, or the part inside is behind it, every hit on the item is dropped, and the item cannot be selected.
  - Which boundary applies also depends on where the player stands (`HomeDecorDecorateGameState.Boundary`: the homestead's outline while the player is inside it, else the decorating area they are in), so an item placed under one can lie outside the other.
- **First:** reproduce it in the unmodded game, as the README's rule asks (with the multiplayer mod off: it patches decorating, G-18). Record where the item stood, its turn, where the player and camera were, and which boundary applied.
- **The fix (proposed, to decide once reproduced):** when picking up (not while moving an item), keep a hit on an already placed decoration even if the hit point is outside the boundary, provided the decoration itself stands inside it (its own position, or the bottom of its stack). Only the player's own placed decorations become reachable this way, not the village's. If it turns out items end up standing outside altogether, the fix is at placing instead: refuse a place where the item would reach over the edge, or clamp it in.
- **Done means:** a decoration placed so that it reaches over the edge (outside and in a room) can be picked up, moved and put away from the angles that failed; a decoration outside the homestead that the player never placed still cannot be picked up; placing near the edge works as before. Seen, unmodded but for this mod.
- **Note for the multiplayer mod:** its decorating (G-18) acts on what the game's own pick-up does, so it needs no change; check it in a room once fixed.

## U-01 — Fish stack higher (5)

- **Added 2026-11-29 at the user's request** ("change fish stacksize to be higher. (5?)").
- **Today** (read in the running game, 2026-11-29, `GET /debug/items`): all 31 fish (`Fish_*`, Brown Trout to Stone Loach) stack 1, have a quality, and go in the Backpack or the Pantry. So every fish caught takes a backpack slot of its own.
- **How the game stacks:** an item type's stack size is its `StorageAspect.m_StackSize` (`Item.StackSize`, `ItemTypeExtensions.StackSize`). A stack is items of the same type, quality and flavour (`ItemIndex.CollateByItemVariation`, `ItemVariationComparer`). A fish's weight (`FishableAspect.Instance.m_Weight`) is not part of it: five trout of one quality stack whatever they weigh, each keeping its own weight.
- **The work:**
  - A setting, `Fishing` / `Fish Stack Size` (default 5; 1 is the game's own).
  - At start, after the item types are loaded, the stack size of every item type with a `FishableAspect` is raised to the setting. Check first whether a fish's `StorageAspect` is its own asset or shared with other item types; only fish change.
  - Read before patching: the backpack's room (`StackLimits`, `InventorySizeDatabase`), the catch card when the backpack is full (the swap of a fish for a stack), selling a stack, the pantry, gifts, a quest hand-in of a fish, and what the inventory shows of a stack's weight.
- **Removing the mod:** inventories keep item IDs, not stacks, so nothing is lost: each fish is its own stack again. To check: what the game does with a backpack then over its number of stacks.
- **Done means:** catch five fish of one kind and quality: one backpack slot; a sixth starts a second; sell, cook and store them one at a time and as a stack; the fish journal's heaviest catch is right; a save loaded without the mod keeps every fish. Seen.
- **Note for the multiplayer mod:** it refuses a join with different mods or builds, not different settings. A different stack size on two games would make their backpack-room checks (a gift, a purchase) disagree: the host's game decides those, so a client with a smaller setting could be given more than it thinks fits.

## U-02 — A woodpile or stone store outside

- **Added 2026-11-29 at the user's request** ("new storage item that can be placed outside and stores only wood or stones (if stones exist)").
- **Found (the running game, 2026-11-29, every item type searched for wood, stone, log, rock, pebble, timber, firewood, twig, stick, branch, kindling, slate, flint):** **the game has no wood or stone items** to store. "Wood" and "stone" are only in names of furniture ("Firewood Tray", "Cottage Chest", barrels, crates), of styling styles (Dark Wood, River Stone flooring, Slate fireplace) and of the Stone Loach (a fish). Nothing is gathered, bought or given as wood or stone, and nothing uses them.
- **So the task is bigger than a store.** It needs, in this order:
  1. **New item types**, wood and stone: made at start from an existing item type (a name, an icon, a stack size), as `FoodDecor_Patches` gives ingredients a placeable.
  2. **Where they come from** (**the user to decide**): for example new forage spawners in the woods and by the rivers, a shop's stock, a tool's use, or a reward.
  3. **What they are for** (**the user to decide**): selling, a recipe, decorating, a fire. Without a use a store for them has none either.
  4. **The store:** a placeable (a woodpile, a stone heap) built from an existing prefab, allowed outside in the homestead. Using it opens the game's storage screen on a store of its own that takes only wood and stone, as the Chicken Trough takes only feed (an item's `StorageAspect.ValidInventories`; the storage screen already treats `ChickenTrough` as a one-sided store, `StorageUIScreen.IsChickenTrough`). Several woodpiles share one store, as every storage chest opens the one Storage.
- **Saves:** the game reads its inventories by name and throws on one it does not know (`InventoryManager.GetInventory`, an `ArgumentException`, swallowed with the rest of the block), so a save with this mod's store in the game's inventory block would lose the player's coins and every inventory after it when loaded without the mod. The store's contents go in a save block of this mod's own; the new item types and the placed woodpile need the alias `FoodDecor_Patches` uses so the game skips them; the README's "Removing the mod" says what is lost.
- **Done means** (once the user has decided 2 and 3): get wood and stone the decided way; place a woodpile in the garden; put wood and stone in it and take them out; anything else is refused by the store; save and load; load the save without the mod and the rest of the game is intact. Seen.
- **Note for the multiplayer mod:** a new household store and new item types are world state the multiplayer would have to share (G-15's stores, A-18b's stores per home). Since the two mods stay independent, that would be multiplayer work, after this.
