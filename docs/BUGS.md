# Bugs

The 41 defects from the original code review (BUG-01 to BUG-41) were fixed on branch `fix/bugs`, one commit each (`git log --grep "Fix BUG-"`). **The fixes compile, and only the paths listed in `TEST-RUNS.md` have been seen working in the game** (first run 2026-11-15: hosting, a bot joining, a remote hobbit, the host's half of the world sync). Treat every other fix as unverified until it has been seen working.

The entries below were found while making those fixes and are still open. Like the originals they come from reading the code: "Confirmed" means the defect is evident from the code alone; "Verified against game code" means it was checked against the decompiled game source in `Decompiled/Assembly-CSharp/`.

Bugs fixed since are removed from this page; the backlog task that fixed each one says what was seen in the game (BUG-42: G-01, BUG-43: G-02, BUG-46, 51, 52, 53 and 56: G-04, BUG-57: G-06, BUG-54: G-07, BUG-44: G-08, BUG-58 and 59: G-06's follow-up). The next new bug is BUG-61.

Paths are relative to the repo root. `Example/…` means `TOTS_Multiplayer/Example/…`.

## Summary

| ID | Severity | Area | One-line |
|---|---|---|---|
| BUG-45 | Low | Config | `Multiplayer / Active = false` leaves the save patches on |
| BUG-48 | Low | Players | An inactive player is reported as `Joined` |
| BUG-49 | Low (latent) | Bots | A bot acting as host would send a save with its file header |
| BUG-50 | Unknown | Game / world load | The game's guide-bird code throws after a second save load; cause not established |
| BUG-55 | High | Save data | A player who is not in the room when the host saves loses their record |
| BUG-60 | Medium | Appearance | A joiner who uses a wardrobe loses their hobbit's hair |

---

## High

### BUG-55 — A player who is not in the room when the host saves loses their record
`SaveData/NetworkPlayerSaveDataManager.SaveLoad.cs` (`WriteSaveGameCore`, `ReadVersionV1`), `SaveData/NetworkPlayerSaveDataManager.Network.cs` (`SyncRemotePlayersWithRoom`) · Confirmed

`WriteSaveGame` writes only players who have a hobbit in the world, and `SyncRemotePlayersWithRoom` removes the record (not only the hobbit) of anyone who is not in the room. So a player who leaves, or is simply not online when the host saves, is gone from the save, and comes back as a new player with an empty backpack and the default look.

This was deliberate while BUG-42 stood (the Photon user ID changed with every connection, so such a record could never be matched again). BUG-42 was fixed on 2026-11-19 (G-01): user IDs are stable on both transports now, so the records are worth keeping.

**Fix (G-21):** keep the records of absent players. A record is written through the game's `PlayerManager` writer, which serializes a `Player` in the world, so a record without a hobbit has to be carried forward as the bytes it was read from; `SyncRemotePlayersWithRoom` should remove only the hobbit.

---

## Medium

### BUG-60 — A joiner who uses a wardrobe loses their hobbit's hair
`Patches/PlayerManager_Patches.cs` (`WearJoinerLook`), the game's `CharacterCustomisationManager` / `CharacterCustomisationRebuilder` · Seen in game 2026-11-19 (`TEST-RUNS.md`), cause not established.

B joined A's world wearing the look of its own save (G-08; its hobbit had hair), opened the home's wardrobe, changed clothes and saved: from then on B's hobbit had no hair, on B's screen and (through the look sent again) on A's. The wardrobe's preview was bald before anything was changed, and the look's recipes got shorter (7841 to 5910 characters).

**Likely cause (not checked):** the wardrobe works on the rebuilder's slots, which `CharacterCustomisationRebuilder.InitialiseRecipes` fills once (`m_RecipesInitialised`) from the avatar's worn recipes (`DynamicCharacterAvatar.WardrobeRecipes`): from `PlayerManager.UpdatePlayerFromSave`, or at its first use. On a join the look is swapped in by this mod (`WearJoinerLook`, from two places because of the order G-08 found), so the slots may have been filled from the host's or the default look, or from the joiner's before UMA had built it, and a hairstyle the slots do not hold is dropped at the first rebuild. **Fix:** find which (log the rebuilder's slots when the wardrobe opens); likely, after `WearJoinerLook` and once the avatar is built, have the rebuilder read the worn recipes again (clear `m_RecipesInitialised`, call `InitialiseSavedRecipes`); then check in game that hair, colours and clothes survive a wardrobe visit. The hairstyle may also have to be in the host's `Wardrobe` inventory for the wardrobe to keep it; a joiner's own unlocks are G-14's question.

---

## Low

### BUG-45 — `Multiplayer / Active = false` leaves the save patches on
`Patches/PlayerManager_Patches.cs`, `Patches/InventoryManager_Patches.cs` · Confirmed. The switch turns off the Photon connection, the Multiplayer button and hosting on load, but the transpiler on `PlayerManager.ReadSaveGame` and the extra save system still run, so the mod still takes part in every load and save. **Fix:** return the instructions unchanged from the transpiler, and skip `NetworkPlayerSaveDataManager.Register`, when the switch is off.

### BUG-48 — An inactive player is reported as `Joined`
`Example/NetworkEvents/PlayerStatusNetworkEvent.cs` · Confirmed. The event has only `Joined` and `Left`, and its constructor maps every other `PlayerChangeType` (`Inactive`) to `Joined`. Listeners cannot tell a disconnecting player from a new one; remote-hobbit handling copes only because it is idempotent.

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

Not known: whether the game does this without the mod. The second load also differed in having `Spawn Test Bot` on, and other content mods were installed.

**To settle it:** start the game fresh and load once with the bot on. No errors means it is the reload; then repeat the load / quit / load sequence with `Multiplayer` / `Active` off to see whether the game does it alone.
