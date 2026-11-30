# Backlog

Planned changes to the game, in order: fixes for the game's own defects first, then changes and additions. Not shipped: the player-facing list of what this mod changes is `UnofficialPatch/README.md`. Task IDs are `U-nn`. A task is done when it has been seen in the running game; it then moves to the README (what it changes) and the changelog, and leaves this page.

| # | Task | Kind |
|---|---|---|
| 1 | U-03 A placed decoration that sticks out of the decorating bounds cannot be selected again | Bug fix |
| 2 | U-04 A fire pit that lights the garden at night, burning Windfall Wood | What's new |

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

## U-04 — A fire pit that lights the garden at night, burning Windfall Wood

- **Added 2026-11-30 at the user's request:** a fire pit decoration players can put down to light the garden at night; it needs wood to burn: each piece of wood adds a set time to its burn time, and when the burn time runs out the flame goes out.
- **Found (the running game and its code, 2026-11-30): the game has no fire pit, brazier or campfire a player can place.** Every item type searched for fire, pit, brazier and camp: only indoor decorations (Fire Guard, Fireplace Tools, Firewood Tray), the fireplace's styles, and `Campfire_Spit_Noakes`: furniture with no name in any language, in no shop's stock and no known reward. Placed (a test, not saved), it is a cold ring of stones with a spit: no light, no flame, no particles (its prefab holds `Placeable`, `InteractableHub`, its art and `PlaceableCollider`s only). The game lights things by the time of day with `LightController` and `LightIntensityTimeOfDayDriver` (a light's intensity over the hour, as a curve).
- **The work (proposed, decided by Claude, review):**
  1. **The fire pit:** `Campfire_Spit_Noakes`, the model already in the game, made a "Fire Pit" (its name, the prompts and the words shown passed as text keys, as U-02 does), placeable in the garden. Like U-02's wood pile, it is the game's own item, so a save loads without this mod (a cold decoration then). One is put in the household Storage the first time a world loads with this mod, as the wood pile is; whether a shop should sell more is for the user.
  2. **The flame and its light:** a warm point light that flickers, and flames, copied from a fire the game already has (the home's fireplace, or a fire in the village: to find in the build), added to the fire pit's placeable prefab (a copy, as U-02 does) and switched on only while it burns.
  3. **Wood as fuel:** using the fire pit offers **Add wood** while the backpack holds Windfall Wood (one piece per press, or the game's quantity picker). Each piece adds **2 in-game hours** of burn time (about 2 real minutes at the game's speed), up to **24 hours**. The burn time counts down with the game's clock (`DateTimeManager`), so sleeping and passing time burn it too; at 0 the flame and the light go out. The prompt shows the time left ("Burning: 3 h 20 m").
  4. **Night:** the light is on whenever the fire burns; it shows at night, when the garden is dark. Whether its brightness should also follow the time of day (dimmer by day, as `LightIntensityTimeOfDayDriver` does) is to decide in the build, by eye.
  5. **Saves:** each placed fire pit's burn time and when it was last counted, by item ID, in this mod's save block (U-02's, made a block with a version for both); the game alone skips the block, and the fire pit is a cold decoration. A fire pit put away into storage keeps its burn time and stays out until placed again.
- **Done means:** a fire pit placed in the garden is cold; add three Windfall Wood: the flame and light come on and the prompt says 6 h; let time pass (the debug clock): the burn time falls and at 0 the fire goes out; at night a burning fire pit lights the garden around it; save and load: the burn time is kept; load without the mod: the save loads, the fire pit a cold decoration. Seen.
- **For the user to decide:** the burn time per piece of wood (2 h proposed) and the cap (24 h); whether a shop sells fire pits; whether other wood counts (only Windfall Wood exists).
- **Note for the multiplayer mod:** a fire pit's burn time is world state the multiplayer would have to share (its area's authority, G-11), and its wood a household action; not shared until that work, after this.
