# Unofficial Patch

A BepInEx 5 mod for *Tales of the Shire* that fixes defects in the game itself. It adds nothing and changes no game rules: each fix makes the game do what it was evidently meant to.

## Fixes

Every change this mod makes to the game is listed here.

| Area | Defect | Fix |
|---|---|---|
| Guide birds | After a second world load in one session (a Lorebook load, or quit to the main menu and Continue), the game logs up to 20 `NullReferenceException`s in `NavigationBird.Initialise`, and the signposts get no bird until they stop: the birds' pool outlives the world its birds were moved into. | The pool is made again when its birds have been destroyed. Two rarer guide-bird exceptions (a signpost before its path is known, a bird flying in for a turn the path no longer takes) are guarded. |

## Install

Install BepInEx 5, then copy the `UnofficialPatch` folder into `BepInEx\plugins\`.
