# Bugs

The 41 defects from the original code review (BUG-01 to BUG-41) were fixed on branch `fix/bugs`, one commit each (`git log --grep "Fix BUG-"`). **The fixes compile but none has been run in the game**, so treat every one as unverified until it has been seen working.

The entries below were found while making those fixes and are still open. Like the originals they come from reading the code: "Confirmed" means the defect is evident from the code alone; "Verified against game code" means it was checked against the decompiled game source in `Decompiled/Assembly-CSharp/`.

Paths are relative to the repo root. `Example/…` means `TOTS_Multiplayer/Example/…`.

## Summary

| ID | Severity | Area | One-line |
|---|---|---|---|
| BUG-42 | High | Save data | A player's identity changes on every connection |
| BUG-43 | Medium | Services | Packets parked during sync are mostly never replayed |
| BUG-44 | Medium | World sync | A joiner's hobbit is a copy of the host's |
| BUG-45 | Low | Config | `Multiplayer / Active = false` leaves the save patches on |
| BUG-46 | Low | Session | Hosting at boot can start a second, overlapping connection |
| BUG-47 | Low (latent) | Events | `ServiceSyncNetworkEvent.Serialize` does not match its reader |
| BUG-48 | Low | Players | An inactive player is reported as `Joined` |
| BUG-49 | Low (latent) | Bots | A bot acting as host would send a save with its file header |

---

## High

### BUG-42 — A player's identity changes on every connection
`PhotonServiceLayer/Photon/PhotonService.cs` (`ConnectToServer`), `SaveData/NetworkPlayerSaveDataManager.*` · Confirmed against the vendored SDK

The plugin never sets `AuthValues.UserId`, so Photon's server issues a new `UserID` each time a client connects (`LoadBalancingClient` logs "Received your UserID from server"). Per-player save data is keyed on that ID, so a returning player never matches their record and is treated as new. Because such records can never be matched, `WriteSaveGame` drops the records of players who are not present instead of letting one orphan per session pile up in the save.

**Fix:** generate an ID once per install, keep it in the config, and set `AuthValues.UserId` before `ConnectUsingSettings`. Then stop dropping the records of absent players.

---

## Medium

### BUG-43 — Packets parked during sync are mostly never replayed
`Example/Services/ANetworkService.cs` (`Update`, `OnReceivePacket`, `SyncUsingPacket`) · Confirmed

While a service is un-synced every incoming packet is parked. After the sync, `Update` replays a parked packet only when its sequence ID equals the expected ID for its sender. For `Host` and `None` packets nothing advances that expected ID on a client, so at most one parked packet per sender is ever replayed; `None` packets carry ID 0 while the expected ID starts at 1, so they never match. In addition, `SyncUsingPacket` drops parked packets with an ID `<=` the synced *next* ID, which includes the first packet sent after the host's snapshot.

Effect: chat sent while a client is still in its sync window (five seconds or more after joining) can be lost for that client.

**Fix:** once synced, replay parked `Host` and `None` packets in arrival order and prune with `<`; or drop the custom sequencing in favour of the transport's ordering (`ALTERNATIVES.md` §3).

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

### BUG-47 — `ServiceSyncNetworkEvent.Serialize` does not match its reader
`Example/NetworkEvents/ServiceSyncNetworkEvent.cs` · Confirmed, latent. `Serialize` writes a length before the data; the `(Packet, BinaryReader)` constructor reads the data without one. Nothing calls `Serialize` today (`SyncPacketService` builds the bytes itself).

### BUG-48 — An inactive player is reported as `Joined`
`Example/NetworkEvents/PlayerStatusNetworkEvent.cs` · Confirmed. The event has only `Joined` and `Left`, and its constructor maps every other `PlayerChangeType` (`Inactive`) to `Joined`. Listeners cannot tell a disconnecting player from a new one; remote-hobbit handling copes only because it is idempotent.

### BUG-49 — A bot acting as host would send a save with its file header
`Bot/SimulatedSaveGameManagerService.cs` (`GetBytes`) · Confirmed, latent. It sends the newest save file from disk as is, including the header that `SyncFile` neither writes nor skips, so a client could not read it. Bots only join rooms today.
