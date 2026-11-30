# Unofficial Patch

A BepInEx 5 mod that improves *Tales of the Shire*.

## Changes

Everything this mod changes, compared with the game without any mods:

- Added a Fire Pit for the garden that burns Windfall Wood and lights the garden at night. Each piece of wood burns for 2 hours, up to a day. You get one in your Storage.
- Added a store to the Peculiarly Stacked Wood Pile for Windfall Wood and flowers, up to 30 slots. You get a wood pile in your Storage if you have none. What is in the store does not count for a quest until you take it out.
- Added all food to decorate mode: ingredients, fish, cheeses, jams and seasonings can be placed around the home, not just meals.
- Added a picture of where your Continue save was made, at its time of day, behind the main menu, instead of always the mill.
- Changed how many fish fit in one backpack or pantry slot from 1 to 5.
- Fixed decorations placed near the edge of the garden that could not be picked up, moved or put away again.
- Fixed errors from guide birds, and birds missing from signposts, after loading a save a second time.
- Fixed rare errors from guide birds when a signpost loads early or the path changes.
- Fixed letters with a gift giving their village points, friendship, club points and coins twice.

## Settings

In the Mods tab or the config file:

- `Main Menu` / `Place Background`: off shows the game's own main menu background.
- `Main Menu` / `Picture Each Save`: off stops the pictures of each save, so only the pictures that come with the mod are shown.

## Install

First install the [BepInEx Pack for Tales of the Shire](https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/6) from Nexus Mods: every Tales of the Shire mod needs it to load. Then copy the `UnofficialPatch` folder into the game folder's `BepInEx\plugins\`.

## Removing the mod

Put away any food you placed (other than meals) first: without the mod it disappears from the save.

Fish go back to one per slot. Nothing is lost, but a backpack that then holds more than it has room for takes nothing new until you make room.

The wood pile is a decoration again. What you put in its store stays in your save, unseen, and is back in the store when you install the mod again.

The Fire Pit is a cold decoration again. A fire's burn time stays in your save and is back when you install the mod again.

The pictures of your saves are kept in `AppData\LocalLow\WetaWorkshop\TotS\UnofficialPatch\` in your user folder; delete that folder too.
