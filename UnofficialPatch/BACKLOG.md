# Backlog

Planned changes to the game, in order: fixes for the game's own defects first, then changes and additions. Not shipped: the player-facing list of what this mod changes is `UnofficialPatch/README.md`. Task IDs are `U-nn`; the next new one is U-05. A task is done when it has been seen in the running game; it then moves to the README (what it changes) and the changelog, and leaves this page.

Nothing planned.

## Left for the user to decide

- **The Fire Pit (U-04, done 2026-11-30)**, built with the proposed values: each Windfall Wood burns for 2 game hours (2 real minutes at the game's speed), up to 24 hours; one fire pit is given in Storage, none is sold. To decide: those two values; whether a shop sells fire pits; whether its light should also dim by day (it is the same all day; at night it lights the ground around it softly, the game's world materials taking little light).
- **Decorations standing wholly outside the garden (seen with U-03, 2026-11-30):** the test save has six decorations (a barrel, a large garden bed, a scarecrow, two rubble piles, a couch, a sack) standing in garden expansions 4 and 5, which that save has not unlocked. The game keeps them out of reach, and so does U-03's fix (it only reaches decorations whose base is inside the unlocked outline). How they got there is not known (a test that unlocked the expansions, or another player's home in a multiplayer game); not the game's defect until seen in an unmodded game.
- **The game's homestead outline is never set** (seen 2026-11-30): with only the first garden area unlocked, `DecorationManager.HomesteadBoundary` stays empty (apparently because the outlines are turned off from the largest down, the last one clearing it, and the first, already on, never registers again). Decorate mode then falls back to the area's outline, which is the same one, so nothing seen goes wrong; left alone.
