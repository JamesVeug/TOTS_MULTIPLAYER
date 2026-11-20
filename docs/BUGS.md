# Bugs

The 41 defects from the original code review (BUG-01 to BUG-41) were fixed on branch `fix/bugs`, one commit each (`git log --grep "Fix BUG-"`). **The fixes compile, and only the paths listed in `TEST-RUNS.md` have been seen working in the game** (first run 2026-11-15: hosting, a bot joining, a remote hobbit, the host's half of the world sync). Treat every other fix as unverified until it has been seen working.

The entries below were found while making those fixes and are still open. Like the originals they come from reading the code: "Confirmed" means the defect is evident from the code alone; "Verified against game code" means it was checked against the decompiled game source in `Decompiled/Assembly-CSharp/`.

Bugs fixed since are removed from this page; the backlog task that fixed each one says what was seen in the game (BUG-42: G-01, BUG-43: G-02, BUG-46, 51, 52, 53 and 56: G-04, BUG-57: G-06, BUG-54: G-07, BUG-44: G-08, BUG-58 and 59: G-06's follow-up, BUG-60: G-08, BUG-61: G-19, BUG-62: G-20, BUG-48, 55 and 64: G-21, BUG-65: G-22). BUG-66 (the pantry stopped opening in G-22's world) was not a defect of this mod or the game but of the test harness's approach, fixed in TOTS_MCP (backlog 4.10, `TEST-RUNS.md` 2026-11-21). The next new bug is BUG-68.

Paths are relative to the repo root. `Example/…` means `TOTS_Multiplayer/Example/…`.

## Summary

| ID | Severity | Area | One-line |
|---|---|---|---|
| BUG-45 | Low | Config | `Multiplayer / Active = false` leaves the save patches on |
| BUG-49 | Low (latent) | Bots | A bot acting as host would send a save with its file header |
| BUG-50 | Unknown | Game / world load | The game's guide-bird code throws after a second save load; cause not established |
| BUG-63 | Medium | Shops / day | Every game restocks the shops at a date change, with its own random draws |
| BUG-67 | Unknown | Game / areas | The host's game, and once a client's, threw "Multiple detector entries attempted" from area triggers as a client joined or walked |

---

## High

None open.

---

## Medium

### BUG-63 — Every game restocks the shops at a date change, with its own random draws
`TotS.BuySell.ShopStockHandler` (`OnNewDay`, the stock's `OnNewDay`) · Verified against game code, seen in game (G-19's run)

At every date change each game's `ShopStockHandler` rolls the next day's stock of every shop (seasonal chances drawn with `UnityEngine.Random`) and makes the stock's items (`Variation.CreateItem`, `ItemManager.CreateItem`), in that game's own ID range (G-09). Shops are global state the host should decide (A-04), but since G-19 every game in a room has its own date change, so each makes its own stock: the shops differ between the games, and a client makes about 240 items a night in its own range that no other game has (they are in no inventory, scene or record; `multiplayer_item_ids` lists them with no place). The host's save never holds a client's (a client writes no save), so nothing is lost or doubled yet; it is a shop that shows different goods to each player, and items a client could buy that the host does not know.

**A sign of it in game (G-19's run, 2026-11-19):** after each shared night B's slot-1 items grew by about 240 (143 → 388 → 628 → 873), A's slot-0 items by about as many, nearly all furniture and decorations held nowhere; the forage spawners agreed (BUG-61 fixed). This is most of what G-17's run counted as BUG-61.

**Fix (A-04):** the host's stock is everyone's: a client skips `ShopStockHandler.OnNewDay` in a room and takes the host's stock (and its items) at a date change and in the join snapshot.

## Low

### BUG-45 — `Multiplayer / Active = false` leaves the save patches on
`Patches/PlayerManager_Patches.cs`, `Patches/InventoryManager_Patches.cs` · Confirmed. The switch turns off the Photon connection, the Multiplayer button and hosting on load, but the transpiler on `PlayerManager.ReadSaveGame` and the extra save system still run, so the mod still takes part in every load and save. **Fix:** return the instructions unchanged from the transpiler, and skip `NetworkPlayerSaveDataManager.Register`, when the switch is off.

### BUG-49 — A bot acting as host would send a save with its file header
`Bot/SimulatedSaveGameManagerService.cs` (`SnapshotWorld`) · Confirmed, latent. It sends the newest save file from disk as is, including the header that `SyncFile` neither writes nor skips, so a client could not read it. Bots only join rooms today.

---

## Unknown

### BUG-50 — The game's guide-bird code throws after a second save load
Game code: `TotS.Navigation.NavigationBird.Initialise` (`NavigationBird.cs:81`), reached from `NavigationIndicator.TurnOn` through a `GeneralPool` · Observed in game on 2026-11-15 (`TEST-RUNS.md`); cause not established

`Animator.SetInteger` throws `NullReferenceException` on a bird taken from the pool, 19 times with the same stack. What is known:

- It appeared only after the second save load of a session (load, quit to the main menu, load again). The first load of the same session logged no errors.
- It started before the bot's hobbit existed, so the remote hobbit is not what triggers it.
- The exception is thrown inside `Animator.SetInteger`, not at the call, which is what Unity does when the `Animator` has been destroyed. That fits pooled birds outliving the world they were made in.

- Seen again on 2026-11-19 (G-08) on instance B's second world load of a session, a forced join from inside a world (`multiplayer_join {force: true}`, the host's world replacing B's): `NullReferenceException` in `NavigationBird.TooFarAwayForFlyIn` (from `TryTurnOn`), and, while the old world unloaded, one in `PinnedTaskTrackerUI.UpdateTrackedVisuals` (from `NPCManager.OnDisable` releasing its NPCs). B's first join of each run logged neither.
- Seen again on 2026-11-19 (G-11), the same kind of forced join on B: 963 `NullReferenceException`s from game code while B's old world was replaced, all before B was synced: `NPCDialogue.IsInDialogue` from `NPCMovement.LateUpdate` 896 times, `Transform.set_position` from `MysteryFishable.MatchFishingTargetToMysteryFish` 26, `MapLocationRequester.Run` 11, `ChickenAvoidanceState.ChickenAvoidance` 8, and a few from `SimpleOperatable`, `BuySellActivator.DeactivateShop`, `GrowthMedium.get_Medium`, `FootStepEffect`. They stopped before the new world finished loading. B's joins from the main menu in the same session logged none. So it is the in-place world swap (objects of the old world still updating after what they point at is gone), not the area claims, which start only once synced.

- Seen again on 2026-11-19 (G-22) on B's **first** world load of a process (a join from the main menu after a restart): one `NullReferenceException` in `NodeNavigationStatus.get_TurnDirection` from `NavigationBird.ChangeStatus`, about 15 minutes into the session as B walked to the bed. So it is not only a second load.

Not known: whether the game does this without the mod. The second load also differed in having `Spawn Test Bot` on, and other content mods were installed.

**To settle it:** start the game fresh and load once with the bot on. No errors means it is the reload; then repeat the load / quit / load sequence with `Multiplayer` / `Active` off to see whether the game does it alone.

### BUG-67 — The host's game threw "Multiple detector entries attempted" as a client joined
Game: `TotS.Areas.AreaDetectorAggregator+VisitorDetectorDetections.EnteredVia` (`AreaDetectorAggregator.cs:121`), from `TriggerAreaDetector.OnTriggerEnter` · Observed in game on 2026-11-19 (G-22); not investigated

Instance A (the host) logged `InvalidOperationException: Multiple detector entries attempted` twice in a row right after B's first join (as B released `World_3_1` and `World_2_1`), and twice again later as B released `World_1_2` on its way home from the orchard. Nothing was seen wrong in either game. An area visitor entered the same detector twice; remote hobbits' own area visitors are off (G-07), so it is either the host's own hobbit with scenes streaming around it or a visitor this mod leaves on. Not seen in the runs before, nor in the last session of the run (A reloaded, B rejoined: no errors in either log).

- Seen again on 2026-11-21 (backlog 4.10's run, a client joining from the main menu, both walking to the orchard and back, three nights): A logged it 6 times, around B's releases of `World_2_1` and `World_1_2`, and **B, the client, twice**, on its way through the world (beside barks about a roofless building). So it is not only the host's game. A remote hobbit's area visitor is off on a client too (G-07), so there the visitor was the client's own hobbit or one of the game's own (an NPC's). Again nothing was seen wrong.
