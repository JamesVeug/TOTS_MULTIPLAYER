# Bugs

The 41 defects from the original code review (BUG-01 to BUG-41) were fixed on branch `fix/bugs`, one commit each (`git log --grep "Fix BUG-"`). **The fixes compile, and only the paths listed in `TEST-RUNS.md` have been seen working in the game** (first run 2026-11-15: hosting, a bot joining, a remote hobbit, the host's half of the world sync). Treat every other fix as unverified until it has been seen working.

The entries below were found while making those fixes and are still open. Like the originals they come from reading the code: "Confirmed" means the defect is evident from the code alone; "Verified against game code" means it was checked against the decompiled game source in `Decompiled/Assembly-CSharp/`.

Bugs fixed since are removed from this page; the backlog task that fixed each one says what was seen in the game (BUG-42: G-01, BUG-43: G-02, BUG-46, 51, 52, 53 and 56: G-04, BUG-57: G-06, BUG-54: G-07, BUG-44: G-08, BUG-58 and 59: G-06's follow-up, BUG-60: G-08, BUG-61: G-19, BUG-62: G-20, BUG-48, 55 and 64: G-21, BUG-65: G-22, BUG-63: A-04, BUG-69: A-05). BUG-69: a joiner's wait for the host's world (`FrontEndMainMenuPage_Patches.WaitForHostWorld`) polled the game's save operation every 100 ms, which a load from received bytes holds for a frame or two only, so it could miss the load and, 120 s after the join, leave the room in the middle of play (seen at A-05's first night, `TEST-RUNS.md` 2026-11-21, mail); it now also ends when the join handshake reaches its world-loading phase. BUG-66 (the pantry stopped opening in G-22's world) was not a defect of this mod or the game but of the test harness's approach, fixed in TOTS_MCP (backlog 4.10, `TEST-RUNS.md` 2026-11-21). BUG-67 ("Multiple detector entries attempted" from area triggers) is the game's own, seen with the multiplayer off: a trigger area detector in the home's interior (`HouseInterior/Areas/LocationArea/Colliders/room/sphere`, the location music and audio occlusion areas) has two overlapping trigger boxes, the game counts an entry per box, and a hobbit stepping into the second while in the first throws (`TEST-RUNS.md` 2026-11-21, BUG-67). BUG-68 (`Animator.GotoState: State could not be found` and `Invalid Layer Index '-1'` at every cast) is the game's own, seen on the fisher's own game: as a cast lands (WaitingForBite) `FishingController.StartIdlePullSpectrum` cross-fades the hobbit to "Fishing Action.FishingIdle", a state its animator does not have; the fishing poses carry on through the controller's triggers, so it is harmless. A remote hobbit no longer repeats it: A-07 plays only the cross-fades its animator has (`RemoteHobbitAnimation.CrossFadesSkipped`, `TEST-RUNS.md` 2026-11-21, fishing). The next new bug is BUG-73.

Paths are relative to the repo root. `Example/…` means `TOTS_Multiplayer/Example/…`.

## Summary

| ID | Severity | Area | One-line |
|---|---|---|---|
| BUG-71 | High | Looks | Changing a hobbit's look in game turns hobbits back into the default hobbit on the other game |
| BUG-72 | High | Villagers / dialogue | A client's screen stays black after talking to a villager |
| BUG-45 | Low | Config | `Multiplayer / Active = false` leaves the save patches on |
| BUG-49 | Low (latent) | Bots | A bot acting as host would send a save with its file header |
| BUG-50 | Unknown | Game / world load | The game's guide-bird code throws after a second save load; cause not established |
| BUG-70 | Low | Areas / forage | A client that reloads an area from the host's copy can leave a forageable hidden that the host shows |

---

## High

### BUG-71 — Changing a hobbit's look in game turns hobbits back into the default hobbit on the other game
`TOTS_Multiplayer/PlayerLook.cs`, `Example/Services/PlayerLookService.cs`, `RemoteHobbitAnimation` / the remote hobbit's UMA rebuild · Observed in game on 2026-11-21 (the user's manual run, `TEST-RUNS.md`); cause not established

The user changed Player2's (B's) weight to the highest in the game's appearance screen: B's hobbit then showed as the default hobbit (white hair) at the highest weight, and on B's screen the host's hobbit went back to the default hobbit too. Changing the host's (A's) weight to the highest then did the same to A's hobbit. At the time each game had sent 6 looks and received 6 (`multiplayer_status` `look`), and both players' looks carried the same DNA fingerprint (`dd64ba3d`) though their weights differ: the weight (a UMA DNA value) may be missing from what is sent, and applying a received look seems to rebuild a hobbit from the default recipe. A-08's run saw the host's hobbit unclothed on the client during a meal, likely the same defect. Evidence: `%LOCALAPPDATA%\TOTS_MCP\manual-test-20261121\` (both logs, both `multiplayer_status` dumps). **To check:** change one look field at a time (weight, hair, an outfit) on each game and compare the three recipe strings and the DNA on both games before and after.

### BUG-72 — A client's screen stays black after talking to a villager
`Example/Services/NpcService.cs` and A-02's one-talker rule (`NpcTalk`), the game's `ServiceBell` · Observed in game on 2026-11-21 (the user's manual run, `TEST-RUNS.md`); cause not established

Player2 (B) talked to a villager in the town centre; the screen went black and stayed black. Afterwards B's game was `InWorld` / `Default`, its player able to move, no cutscene, but the frame was black except the mod's network metre (`B-black-screen.jpg` in the evidence folder). Around it B's log has a run of `NullReferenceException` in `ServiceBell.IsNPCAvailableForServiceBellScenario` (`ServiceBell.cs:259`, from `CanInteractWithServiceBell` in the touch and quick-interact updates: a shop counter's service bell), and the host was talking to Young Tom Cotton, who keeps a shop with such a bell (B's log: "Young Tom Cotton: Player is talking to them", then "stopped talking"). Which villager B used is not recorded. **Then the user quit A to the main menu: B left the room (no host migration, BUG-65's rule), its screen came back at once and the dialogue with the villager it had used started.** B's log has no `NpcTalk` request at all (A's two `NpcTalk` rounds were the host's own talk with Young Tom Cotton), so B's interaction never reached A-02's talk lock or its hand-over of the villager to the talker's game. Likely cause: B came in through a path A-02 does not cover (a shop counter's service bell: the `ServiceBell` exceptions on B), the game faded out and waited for the villager to come to the counter or be free for the bell's scenario, and on B that villager was the host's puppet (A-02), which never does; leaving the room gave B its villagers back, and the wait ended. Evidence: `%LOCALAPPDATA%\TOTS_MCP\manual-test-20261121\` (`B-client-LogOutput.log` lines 25 760-29 520). **To check:** B rings a shop's service bell (Young Tom Cotton's, the town centre) with nobody talking, and while the host talks to that villager; then every other way the game starts a dialogue (bark prompts, quest triggers, a villager calling the player over) on a client.

---

## Medium

None open.

---

## Low

### BUG-45 — `Multiplayer / Active = false` leaves the save patches on
`Patches/PlayerManager_Patches.cs`, `Patches/InventoryManager_Patches.cs` · Confirmed. The switch turns off the Photon connection, the Multiplayer button and hosting on load, but the transpiler on `PlayerManager.ReadSaveGame` and the extra save system still run, so the mod still takes part in every load and save. **Fix:** return the instructions unchanged from the transpiler, and skip `NetworkPlayerSaveDataManager.Register`, when the switch is off.

### BUG-49 — A bot acting as host would send a save with its file header
`Bot/SimulatedSaveGameManagerService.cs` (`SnapshotWorld`) · Confirmed, latent. It sends the newest save file from disk as is, including the header that `SyncFile` neither writes nor skips, so a client could not read it. Bots only join rooms today.

### BUG-70 — A client that reloads an area from the host's copy can leave a forageable hidden that the host shows
`TOTS_Multiplayer/AreaState.cs` (`ApplyItemRecords`), `Example/Services/AreaStateService.cs` · Observed in game on 2026-11-21 (G-23, `TEST-RUNS.md`); cause not established

After G-23's fourth night (B warped from the orchard into the home, so it loaded World_3_1 and World_3_2 from the host's live copy mid-night), `multiplayer_forage` differed in those two areas, in one spawner each, both `Forageable_Butterfly_Cups` (World_3_1 static 247, item 1127; World_3_2 static 408): the same item ID on both games, shown and harvestable on A (the host, the areas' authority), in the Null context (not shown, so not pickable) on B. Every other spawner of the four areas both had loaded matched, item by item. It is not the night: B warped away and back by day, reloading both areas from the host's copy, and they still differed. After nights 1-3 (B in those areas at the date change, or loading them by the pass-out's wake-up teleport) they matched.

A lead, not checked: `AreaState.ApplyItemRecords` updates an item this game already has only by `ReadAspects` (its context is left as it is), and the area's own streamed data may not put a forageable back into the world when the item exists; B had item 1127 from before it last unloaded the area. Why only Butterfly Cups (each spawner holds one) is not known.

**To settle it:** with B away from the home, compare `multiplayer_forage {scene: World_3_1}` on both games, warp B into the home by day, compare again; then the same with B new to the area (a fresh join). Log the item's context on B before and after `ApplyItemRecords` and after the scene's `LoadEnd`.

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
