# Backlog

Planned changes to the game, in order: fixes for the game's own defects first, then changes and additions. Not shipped: the player-facing list of what this mod changes is `UnofficialPatch/README.md`. Task IDs are `U-nn`. A task is done when it has been seen in the running game; it then moves to the README (what it changes) and the changelog, and leaves this page.

| # | Task | Kind |
|---|---|---|
| 1 | U-03 A placed decoration that sticks out of the decorating bounds cannot be selected again | Bug fix |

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
