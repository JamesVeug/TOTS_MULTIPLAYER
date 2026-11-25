# Changelog

## 0.1.0

- Guide birds: no more `NullReferenceException`s in `NavigationBird` after loading a save a second time in one session (a Lorebook load, or quitting to the main menu and continuing). The game's bird pool kept birds destroyed with the earlier world; it is now made again. Also guarded: a signpost before its path is known, and a bird flying in for a turn the path no longer takes.
