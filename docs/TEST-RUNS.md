# In-game test runs

What has actually been seen working in the running game, newest first. Everything else in these docs is from reading code. "Seen" means a line in `BepInEx\LogOutput.log` or something on screen; it does not mean the feature is finished.

## 2026-11-15 — host and one bot, Photon, one machine

The first time the mod was run after the 41 review fixes and the Steam transport were written.

**Setup:** Multiplayer 0.1.0 (this date's build, `SteamServiceLayer.dll` deployed), `Multiplayer` / `Transport` = `Photon`, ModdingTools 0.4.0, a few JSON content mods, a save that had never been written by this mod.

**What was done:** start the game → load the save (bot off) → quit to the main menu → open Settings → Mods and turn on `Spawn Test Bot` → load the save again.

### Seen working

| What | Evidence |
|---|---|
| Deploy target, and the game loading all five DLLs | `Loading [Multiplayer 0.1.0]`, `Loaded TOTS Multiplayer!` |
| Connect to Photon at startup (F-01) | `Connected to Photon server successfully.` |
| Hosting a room when a save is loaded, twice in one session (F-02) | `Created room: E9E4B322`, then the world loaded |
| Leaving the room on quit to the main menu (F-04) | `Leaving room...` / `Left room successfully.` |
| The save system registering on world load, and the local player being made from the game's own data on a save without mod data | `ReadEmptySaveGame`, `Making the local player from the game's own save data`, `TotS.Player changed from  to Player(Clone)` |
| The settings in the Mods tab, with `Transport` as a dropdown | `Config entry: Transport (Multiplayer.Configs+TransportType)`, `Setting dropdown value for Transport to 0` |
| The bot: second Photon connection, join by room name (F-90) | `[Bot_1] [Bot] Joined room: E9E4B322` |
| Player list and unique ID for a joiner (F-06) | `Setting unique ID 1 for player Bot_1`, `Player status changed: Bot_1 status: Joined` |
| A hobbit spawned for a remote player (F-14) | `Remote Hobbit created: Player(Clone)`, `Hobbit initialized: Bot_1`; on screen next to the local hobbit, default look, standing still |
| The late-join sync handshake, all four services (F-09) | `RequestSyncServices` received by the host; `Service is now synced with the host.` four times on the bot |
| The host serialising the whole world and sending it (host half of F-12) | `SaveGameManagerService saved the world into 484882 bytes`; the `ServiceSync` carrying it arrived at the bot as one Photon event |
| The on-screen overlay (F-91) | visible, listing `Player` and `Bot_1` |

### Not exercised

- A real second client: the Multiplayer button, receiving and **loading** the host's world (the bot discards it by design), the joiner's own hobbit.
- The Steam transport. Nothing of it has run.
- Chat, kick, reconnect, playing offline when the network is unreachable.
- The remote hobbit being removed when its player leaves.
- A save written with the mod's data in it being read back.

### Problems seen

- **19 `NullReferenceException`s from the game's guide-bird code** (`TotS.Navigation.NavigationBird.Initialise` → `Animator.SetInteger`), all with the same stack. Recorded as BUG-50; the cause is not established.
- **The overlay covers the quest tracker** in the top-left corner. It is always on (`BACKLOG.md` 0.5).

### Numbers

- This save serialises to 484,882 bytes. That went through Photon as a single event here. It is just under Steam's 512 KB per-message limit, which the Steam layer does not depend on (it splits frames over 256 KB).
