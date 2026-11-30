# Unofficial Patch

A BepInEx 5 mod that improves *Tales of the Shire*.

## Changes to the game

Everything this mod changes, compared with the game without any mods.

### What's new

- All food can be placed around the home in decorate mode, not just meals: ingredients, fish, cheeses, jams and seasonings, from the backpack or pantry.
- The main menu shows the place your Continue save was made, at its time of day, slowly zooming, instead of always the mill: a picture of the view taken as the game saved (without hobbits, animals or the guide bird), or, for saves made before, the nearest of 25 places around Bywater and your home recorded at dawn, morning, afternoon, evening and night. Settings, in the Mods tab or the config file: `Main Menu` / `Place Background` turns all of it off; `Picture Each Save` stops the pictures of each save.

### What's changed

- Fish stack up to 5 in the backpack and the pantry, instead of one per slot. Fish of one kind and quality stack together; each keeps its own weight.

### Bug fixes

- Guide birds no longer throw errors, or go missing from signposts, after loading a save a second time in one session.
- Guide birds no longer throw rare errors when a signpost loads early or the path changes mid-flight.
- A letter with a gift no longer gives its village points, friendship, club points and coins twice (once when opened, again when its items are claimed).

## Install

Install BepInEx 5, then copy the `UnofficialPatch` folder into `BepInEx\plugins\`.

## Removing the mod

Put away any food you placed (other than meals) first: without the mod it disappears from the save.

Fish go back to one per slot. Nothing is lost, but a backpack that then holds more than it has room for takes nothing new until you make room.

The pictures of your saves are kept in `AppData\LocalLow\WetaWorkshop\TotS\UnofficialPatch\` in your user folder; delete that folder too.
