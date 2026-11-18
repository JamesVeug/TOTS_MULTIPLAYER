# Bugs

The 41 defects from the original code review (BUG-01 to BUG-41) were fixed on branch `fix/bugs`, one commit each (`git log --grep "Fix BUG-"`). **The fixes compile, and only the paths listed in `TEST-RUNS.md` have been seen working in the game** (first run 2026-11-15: hosting, a bot joining, a remote hobbit, the host's half of the world sync). Treat every other fix as unverified until it has been seen working.

The entries below were found while making those fixes and are still open. Like the originals they come from reading the code: "Confirmed" means the defect is evident from the code alone; "Verified against game code" means it was checked against the decompiled game source in `Decompiled/Assembly-CSharp/`.

Paths are relative to the repo root. `Example/…` means `TOTS_Multiplayer/Example/…`.

## Summary

| ID | Severity | Area | One-line |
|---|---|---|---|
| BUG-44 | Medium | World sync | A joiner's hobbit is a copy of the host's |
| BUG-45 | Low | Config | `Multiplayer / Active = false` leaves the save patches on |
| BUG-46 | Low | Session | Hosting at boot can start a second, overlapping connection |
| BUG-48 | Low | Players | An inactive player is reported as `Joined` |
| BUG-49 | Low (latent) | Bots | A bot acting as host would send a save with its file header |
| BUG-50 | Unknown | Game / world load | The game's guide-bird code throws after a second save load; cause not established |
| BUG-51 | Low | Rooms | `Room.PlayerCount` stays at its value from the join |
| BUG-52 | Low | Photon | `PhotonService.JoinRoom` tries three times whatever the caller asked, and retries a room that does not exist |
| BUG-53 | Low | Connection | The connection state stays `JoiningRoom` / `CreatingRoom` after a failed join or create |
| BUG-54 | Low | Remote hobbits | A client throws in `CharacterAnimator.RunUpdate` as it quits |
| BUG-55 | High | Save data | A player who is not in the room when the host saves loses their record |
| BUG-56 | Low | Remote hobbits | The game's weather system throws every frame after a remote hobbit is removed in the world |

---

## High

### BUG-55 — A player who is not in the room when the host saves loses their record
`SaveData/NetworkPlayerSaveDataManager.SaveLoad.cs` (`WriteSaveGameCore`, `ReadVersionV1`), `SaveData/NetworkPlayerSaveDataManager.Network.cs` (`SyncRemotePlayersWithRoom`) · Confirmed

`WriteSaveGame` writes only players who have a hobbit in the world, and `SyncRemotePlayersWithRoom` removes the record (not only the hobbit) of anyone who is not in the room. So a player who leaves, or is simply not online when the host saves, is gone from the save, and comes back as a new player with an empty backpack and the default look.

This was deliberate while BUG-42 stood (the Photon user ID changed with every connection, so such a record could never be matched again). BUG-42 was fixed on 2026-11-19 (G-01): user IDs are stable on both transports now, so the records are worth keeping.

**Fix (G-21):** keep the records of absent players. A record is written through the game's `PlayerManager` writer, which serializes a `Player` in the world, so a record without a hobbit has to be carried forward as the bytes it was read from; `SyncRemotePlayersWithRoom` should remove only the hobbit.

---

## Medium

### BUG-44 — A joiner's hobbit is a copy of the host's
`Example/Services/SaveGameManagerService/SaveGameManagerService.cs`; the game's `PlayerManager.PostReadSaveGame` · Verified against game code

A joining client loads the host's save. The game's own `Player` block in it describes the host's hobbit, and `PlayerManager.UpdatePlayerFromSave` applies that block's appearance and unlock strings to the client's local hobbit in post-read. Every joiner therefore looks like the host. Remote hobbits, for their part, all use the default look.

**Fix:** carry each player's appearance in their own record and apply it to their hobbit (F-22); for the local player on a client, apply the client's own appearance after the load.

---

## Low

### BUG-45 — `Multiplayer / Active = false` leaves the save patches on
`Patches/PlayerManager_Patches.cs`, `Patches/InventoryManager_Patches.cs` · Confirmed. The switch turns off the Photon connection, the Multiplayer button and hosting on load, but the transpiler on `PlayerManager.ReadSaveGame` and the extra save system still run, so the mod still takes part in every load and save. **Fix:** return the instructions unchanged from the transpiler, and skip `NetworkPlayerSaveDataManager.Register`, when the switch is off.

### BUG-46 — Hosting at boot can start a second, overlapping connection
`Patches/FrontEndMainMenuPage_Patches.cs`, `Example/RealtimeConnectionController.cs` (`SendRequest`) · Confirmed. ModdingTools' `AutoContinueSave` option calls `OnContinue` as soon as the main menu starts. If `NetworkManager`'s initial connect has not finished, `CreateRoom` finds no connection and `SendRequest` calls `ConnectToServer` itself; each call replaces `PhotonService`'s client, so two connects overlap. **Fix:** make `SendRequest` wait for a connect that is already in flight.

### BUG-48 — An inactive player is reported as `Joined`
`Example/NetworkEvents/PlayerStatusNetworkEvent.cs` · Confirmed. The event has only `Joined` and `Left`, and its constructor maps every other `PlayerChangeType` (`Inactive`) to `Joined`. Listeners cannot tell a disconnecting player from a new one; remote-hobbit handling copes only because it is idempotent.

### BUG-49 — A bot acting as host would send a save with its file header
`Bot/SimulatedSaveGameManagerService.cs` (`SnapshotWorld`) · Confirmed, latent. It sends the newest save file from disk as is, including the header that `SyncFile` neither writes nor skips, so a client could not read it. Bots only join rooms today.

### BUG-51 — `Room.PlayerCount` stays at its value from the join
`Example/RoomManager/RoomManager.cs`, `Example/RoomManager/Room.cs` · Seen in game 2026-11-19. `RoomManager` builds its `Room` snapshot when the room is joined and only updates it from room-property events, which Photon does not raise when a player joins. With a bot in the room `multiplayer_status` showed `playerCount: 1` next to two players; the `NetworkMetre` overlay prints the same number. **Fix:** count `PlayerManager.Players` (or the layer's `ActivePlayers`) instead, or update the snapshot on player events.

### BUG-52 — `PhotonService.JoinRoom` tries three times whatever the caller asked
`PhotonServiceLayer/Photon/PhotonService.cs` (`JoinRoom`) · Seen in game 2026-11-19. The layer has its own loop of three attempts a second apart, so `RealtimeConnectionController.JoinRoom(allowRetrying: false)` still joins three times, and it retries "Game does not exist" too unless `createIfNotExists`. A join of a room nobody hosts takes about 5 s to fail. **Fix:** retry only the errors a retry can cure, and leave the count to the controller.

### BUG-53 — The connection state stays `JoiningRoom` / `CreatingRoom` after a failed request
`Example/RealtimeConnectionController.cs` · Seen in game 2026-11-19 (after a failed join), confirmed in the code. `SetState` moves to `CreatingRoom` / `JoiningRoom` before the request and back only on a connection change or a room event, which a failed request does not produce. The state is informational (the overlay and `multiplayer_status` show it), so nothing acts on the wrong value yet. **Fix:** set `Connected` (or `Disconnected`) again when a request fails.

### BUG-54 — A client throws in `CharacterAnimator.RunUpdate` as it quits
The remote hobbit's teardown (`RemotePlayer`) or the game's · Seen in game 2026-11-19 (`TEST-RUNS.md`, H-01 run), once, on instance B quitting from the world. Right after `RemotePlayer Player: OnDisable` / `OnDestroy` the log has `NullReferenceException` at `TotS.CharacterAnimator.get_RunUpdate ()` (`CharacterAnimator.cs:224`), called from `TotS.ScriptsUpdater.ProcessScriptUpdates`. `RunUpdate` reads `enabled` and `gameObject.activeInHierarchy`, which throw on a destroyed component; `CharacterAnimator` unregisters from `ScriptsUpdater` in its `OnDestroy`, so some animator was destroyed without that running, or was updated in the same frame. Which animator (the remote hobbit's, built under an inactive parent, or the local one) is not established. Only at quit so far; A, which removed B's hobbit when B left, logged nothing. **Look at:** whether a remote hobbit's `CharacterAnimator` registers with `ScriptsUpdater` while its `OnDestroy` never runs (an object that was never active), as part of G-07's component audit.

### BUG-56 — The game's weather system throws every frame after a remote hobbit is removed in the world
`RemotePlayer` / `NetworkPlayerSaveDataManager.SyncRemotePlayersWithRoom` (removing a hobbit), game code `UniStorm.UniStormSystem` · Seen in game 2026-11-19 (`TEST-RUNS.md`, G-03 run), once, on instance B: after `multiplayer_leave` from inside the world, right after `RemotePlayer Player: OnDestroy`, `UniStormSystem.UpdateColors` threw `NullReferenceException` at `Transform.get_position` every frame (about 300 times) until the next join reloaded the world. `UniStormSystem` keeps a `PlayerTransform`, found at runtime with `GameObject.FindWithTag(PlayerTag)` or by name (`Decompiled/Assembly-CSharp-firstpass/UniStorm/UniStormSystem.cs`), and `UpdateColors` reads `PlayerTransform.position`. A remote hobbit is the player prefab, so it carries the same tag and name and can be the object UniStorm found; destroying it leaves UniStorm with a dead transform. Not established which hobbit UniStorm picked, or whether every in-world leave does this (G-02's run left from inside the world too and recorded no error, but may not have looked for game exceptions). **Look at:** with G-07's component audit, change the remote hobbit's tag (and name), or point `UniStormSystem.Instance.PlayerTransform` back at the local player when a remote hobbit goes.

---

## Unknown

### BUG-50 — The game's guide-bird code throws after a second save load
Game code: `TotS.Navigation.NavigationBird.Initialise` (`NavigationBird.cs:81`), reached from `NavigationIndicator.TurnOn` through a `GeneralPool` · Observed in game on 2026-11-15 (`TEST-RUNS.md`); cause not established

`Animator.SetInteger` throws `NullReferenceException` on a bird taken from the pool, 19 times with the same stack. What is known:

- It appeared only after the second save load of a session (load, quit to the main menu, load again). The first load of the same session logged no errors.
- It started before the bot's hobbit existed, so the remote hobbit is not what triggers it.
- The exception is thrown inside `Animator.SetInteger`, not at the call, which is what Unity does when the `Animator` has been destroyed. That fits pooled birds outliving the world they were made in.

Not known: whether the game does this without the mod. The second load also differed in having `Spawn Test Bot` on, and other content mods were installed.

**To settle it:** start the game fresh and load once with the bot on. No errors means it is the reload; then repeat the load / quit / load sequence with `Multiplayer` / `Active` off to see whether the game does it alone.
