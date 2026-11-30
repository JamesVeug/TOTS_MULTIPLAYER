# Backlog

Planned changes to the game, in order: fixes for the game's own defects first, then changes and additions. Not shipped: the player-facing list of what this mod changes is `UnofficialPatch/README.md`. Task IDs are `U-nn`. A task is done when it has been seen in the running game; it then moves to the README (what it changes) and the changelog, and leaves this page.

| # | Task | Kind |
|---|---|---|
| 1 | U-03 A placed decoration that sticks out of the decorating bounds cannot be selected again | Bug fix |
| 2 | U-02 A woodpile outside that stores Windfall Wood and flowers | What's new |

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

## U-02 — A woodpile outside that stores Windfall Wood and flowers

- **Added 2026-11-29 at the user's request**; **decided by the user 2026-11-30:** the store takes **Windfall Wood** (`Wood_Windfall`, found around the world, used mainly for quests) and **flowers**; no stones (the game has none).
- **The items (the running game, 2026-11-30):** Windfall Wood, `Wood_Windfall`: backpack only, stack 9, with quality, picked from `Forageable_Wood_Windfall`. Flowers: the picked `Flower_*` types (Crocus, Daffodils, Delphiniums, Foxgloves, Gerberas, Harebells, Hellebores, Hollyhocks, King's Cup, Lupins, Marigolds, Pansies, Phlox, Primroses...), backpack only, stack 9 (Harebells 99), with quality. Their `Flower_*_Vase` namesakes are furniture (Storage) and are not stored.
- **How the game makes a store (read 2026-11-30):** a world object with an `Interactable` and a `PhysicalStorage` (`TotS/PhysicalStorage.cs`), whose Use opens `PhysicalStorageInspectionGameState` with the storage screen prefab it holds (`m_UIPrefab`); that `StorageUIScreen` works on one inventory, named in its own `m_StorageInventoryName` (the pantry's, the chicken trough's: one-sided, `IsChickenTrough`). What may go in is each item type's `StorageAspect.ValidInventories`.
- **The work:**
  1. **The store's inventory**, of this mod's own name, made as the game makes its inventories, with a capacity (30 stacks, to decide in the build), and kept out of the game's inventory block: the game reads its inventories by name and throws on one it does not know (`InventoryManager.GetInventory`), losing the rest of its block when loaded without the mod. Its contents go in a save block of this mod's own (an `ISaveGameSystem` registered with the game's `SaveGameManager`, no ModdingTools); the game keeps a block it has no system for, so the contents come back when the mod is back.
  2. **The items allowed in:** `Wood_Windfall` and every picked `Flower_*` get the store's name in their `ValidInventories` (after the backpack's, so new ones still go to the backpack); a storage aspect another kind of item uses is copied first, as U-01 does.
  3. **The woodpile:** a new furniture item type, placeable outside in the homestead (and inside), its prefab built from an existing placeable (a log or firewood look) with an `Interactable` and a `PhysicalStorage` added, holding a copy of the pantry's storage screen prefab set to the store's inventory and name. Several woodpiles open the one store, as every pantry opens the one Pantry. How the player gets one: in the starting Storage, or a shop's stock (to decide in the build: the simplest first).
  4. **Saves without the mod:** the woodpile item type and a placed woodpile get the alias `FoodDecor_Patches` uses, so the game skips them; the README's "Removing the mod" says the woodpile is lost and its contents wait in the save for the mod.
- **Done means:** place a woodpile in the garden; put Windfall Wood and flowers in it and take them out; anything else stays out; two woodpiles show the same store; save and load; load the save without the mod and the rest of the game is intact, then with the mod again the contents are back. Seen.
- **Note for the multiplayer mod:** a new household store is world state the multiplayer would have to share (G-15's stores, A-18b's per home). The two mods stay independent, so that is multiplayer work, after this.
