# Bugs

All entries come from reading the code. **None has been reproduced in the running game.** "Confirmed" means the defect is evident from the code alone; "Check at runtime" means it depends on engine or game behaviour that was not observed. "Verified against game code" means the claim was checked against the decompiled game source in `Decompiled/Assembly-CSharp/` (and, for save-system registration, ModdingTools' `ModdedSaveManager`).

Paths are relative to the repo root. `Example/…` means `TOTS_Multiplayer/Example/…`.

## Summary

| ID | Severity | Area | One-line |
|---|---|---|---|
| BUG-40 | Low | Build | No `BepInDependency` on ModdingTools |

---

## Critical

---

## High

---

## Medium

---

## Low

### BUG-40 — No `BepInDependency` on ModdingTools
`Plugin.cs:19-21` · Confirmed

The plugin uses ModdingTools types (`ModdedSaveManager`) but declares no `[BepInDependency("TOTS.ModdingTools")]`. BepInEx therefore does not guarantee load order, and a missing ModdingTools shows up as a type-load exception from a patch instead of a clear "missing dependency" message.

**Fix:** add `[BepInDependency("TOTS.ModdingTools")]` to `Plugin`.
