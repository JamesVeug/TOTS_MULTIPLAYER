# Cutscenes

**Status:** since A-01 (2026-11-22) **the story's quest cutscenes are watched together** (`19-quests.md`: every game plays one at once, the others warped beside its spot, a busy player once free, the story going on when everyone has finished); the rest of this page is A-09's and still holds for the other kinds. Decided and built in A-09 (2026-11-21), seen working with two game instances over Photon (`TEST-RUNS.md`): **each player watches their own game's cutscenes and the others carry on**; no cutscene suppresses the villagers or sets the shared clock for the others; a cutscene manager scene hides the villagers and the other players' hobbits on the watcher's game only; the watcher's hobbit stays where it stood on the other games with "watching a cutscene" under its name. Every scene was a replay through the test aid; no story cutscene has been reached in play. Which story cutscenes everyone watches together is A-01's.

## Key files

- `TOTS_Multiplayer/Cutscenes/CutsceneSync.cs` — what this game plays (`Detect`), hiding and showing the villagers and the other hobbits for a manager scene (`HideWorld`, `ShowWorld`), the game's suppression and time changes skipped in a shared world, what every other player watches (`SetPlayer`, `TagLine`).
- `TOTS_Multiplayer/Example/Services/CutsceneService.cs` — runs `CutsceneSync.Tick` every frame, tells the room when this game's cutscene starts or ends (`CutsceneStateNetworkEvent`, packet code `CutsceneState`, Host-sequenced), and carries every player's in the join snapshot; a test bot has `Bot/SimulatedCutsceneService.cs`.
- `TOTS_Multiplayer/Patches/Cutscene_Patches.cs` — the game hooks (below).
- `TOTS_Multiplayer/Hobbits/RemoteHobbitNameTag.cs` — the "watching a cutscene" line, and the tags hidden during this game's own cutscenes.
- `TOTS_Multiplayer/Villagers/NpcSync.cs` — `AnimateAlwaysForCutscene`: a hidden villager's animators keep animating (culling reasons shared with A-02's reach).
- `TOTS_Multiplayer/ControlTools/ControlTools.Cutscenes.cs` — `multiplayer_cutscenes`.

## The game's cutscenes (verified against game code)

| Kind | Played by | Game state | What it does to the world |
|---|---|---|---|
| **Quest cutscene** | `TotS.Quests.QuestCutscene` (a quest node): optionally warps the player first (`m_TeleportPlayerBeforeStartingCutscene`), then `QuestCutSceneGameState.PlayDirector` | `"CutScene"` (priority 200): only the skip input, prompts and barks off, the UI stack destroyed; AI available, AI movement `Frozen` | Plays the node's timeline in the world; its actors are the quest scene's own objects (no runtime binding to the villagers or the player). The player's hobbit stays in the world; a quest may hide it (`QuestShowPlayerCharacter`, which takes the Player layer out of the camera: remote hobbits with it). No time marker. Skippable only where `m_AllowCutsceneToBeSkipped` (none of the 23 in the test save's loaded scenes). |
| **Cutscene manager scene** | `TotS.Cutscenes.CutsceneManager.PlayCutscene` (by name: `QuestTriggerCutscene`), a `CutsceneController` prefab instantiated at the scene's spawn point | `"Cutscene"` (priority 10001): always skippable; **AI `Disabled`** | On that state change `NPCManager.UpdatePrimaryNPCs` suppresses every named villager (`SupressNPCScenario`, value 10000: hidden, its scenario cancelled) and the tertiary spawners stop. Its locations load behind a loading screen (`StreamingTriggerCutscene`), the player's look is copied onto its actor (`LoadPlayerArt`), its markers set the clock (`DateTimeOverrideMarker` → `OverrideTimeWithoutSleepSequence`, also in its segments, which forward to the controller) and the sun (`UniStormOverrideMarker`), and `CutsceneResetDateTimeOverrides` sets the clock back at its end (to the time at its start, or a fixed date-time). The real hobbit stays where it stood. **In this build the manager holds only the two intro scenes** (58.6 s with one time marker; 176.6 s with nine, through a night); no story step plays one after the intro. |
| Quest timeline | `QuestTimeline` | none | A timeline played in the world (none in the test save's loaded scenes). |
| The credits | `CreditsGameState` | `"Credits"` | The story's end. |
| The night's scenes | `DayTransitionGameState` | `"DayTransition"` | G-19's and G-23's (`15-clock-and-weather.md`, The night). |

A quest step can also load cutscene locations outside a cutscene (`QuestCompleteOnStreamingCutsceneTriggersLoadOperation`).

## The decision (A-09, 2026-11-21)

- **Each player watches their own game's cutscenes; the others carry on.** Nothing pauses, waits or warps on their games. Until A-01 each game runs its own story, so pulling a client into the host's story cutscene would show it a moment its own story has not reached and will play again; the night (G-23) stays the one scene everyone watches at the same moment. **A-01 inherits:** once the story is the host's, its story cutscenes should play on every game at once (as the night), a busy player joining once back in the world; `CutsceneState` already tells every game who watches what.
- **The watcher's hobbit** stays where its player left it on the other games (a quest cutscene's warp is shown at once, G-05), with "watching a cutscene" (or "watching the credits") under its name.
- **The villagers are everyone's** (A-02): in a shared world no cutscene suppresses them.
- **No cutscene sets the shared clock** in a shared world: a manager scene plays at the shared time of day; its sun overrides stay its own game's look.
- **The rest:** the areas, the night, skipping and what A-01 inherits are in `BACKLOG.md`, A-09.

## How it works

### What this game plays

Every frame `CutsceneService.LateUpdate` runs `CutsceneSync.Tick`: a manager scene while `CutsceneManager.IsPlayingCutscene` (from the controller's creation, loading included, to its clean-up), a quest cutscene while `QuestCutSceneGameState` has a current handle (named by its director), the credits while their state is on; the night is noted apart (`InNight`). When that changes, the service sends it (`CutsceneState`: version, kind, name) once the game is synced in a room; the host passes a client's on. Every game keeps what each other player watches, drops it when they leave, and shows it on their name tag. The join snapshot carries the host's own and every other player's, with how long each has played.

### A manager scene in a shared world

- **The game's suppression is skipped:** a prefix on `NPCManager.UpdatePrimaryNPCs` (run at every game state change) lifts any suppression instead (`SetSupressNPC(false)` on every villager), so the host's villagers run on for everyone and a client's stay the host's puppets. Entering or leaving a shared world mid-scene runs it again (B joining while A was alone in a scene: A lifted the game's suppression at B's arrival).
- **Hidden on the watcher's game only**, every frame while it plays: every villager through the game's own visibility request (`BaseCharacterRenderers.RequestVisible(false, "Multiplayer.Cutscene", 1000)`, which beats the game's own show requests and leaves its hide requests alone), its animators kept animating meanwhile (a hidden animator culls, and the host's villagers would wait for their generic animations until the scene ends); every remote hobbit's renderers (`Renderer.forceRenderingOff`, apart from the game's own `enabled`), the tool in hand included. At the end, played out or skipped, the requests are removed, the culling goes back and the renderers this game switched off come back.
- **The clock:** a prefix on `CutsceneController.OnNotify` skips its time markers, and one on `CutsceneResetDateTimeOverrides.CutsceneFinished` its reset, on every game (a client's were refused already, G-10). A scene whose markers set the clock before the world was shared (the host alone when it started) lets its reset through, so the time goes back as the game does it.

### Quest cutscenes

Nothing is hidden: they play in the world, where the villagers walk on (A-02 treats `Frozen` as free movement) and the other hobbits stand where their players are. Name tags are hidden on the watcher's game, and its hobbit's tag on the others says it is watching.

### Areas

A cutscene's locations are ordinary loads (`14-authority-and-areas.md`): a client claims them and takes the host's copy (G-11, G-12), and lets them go when they unload. No scene in this build has any (`multiplayer_cutscenes {definitions}`: none for either intro scene), so this has not been seen.

## Not shared, or not seen

- **Left to A-01:** which story cutscenes everyone watches together; a quest's time stop around a cutscene (`QuestStopGameTimeWhileQuestPlaying`: G-10's story-wide stop, the host's stops everyone's clock, a client's is its vote); quest behaviour around a cutscene that moves, hides or versions a villager (a client's does not show on puppets, A-02).
- **Not seen:** a story cutscene reached in play (all were replays through the test aid, which leaves the quest alone and does not run a quest cutscene's warp), a cutscene's locations loaded by a client, the credits, the night starting during a cutscene, two clients, Steam.
- **The game's own:** cancelling the intro scene logs "m_Director destroyed!" twice (`TimedActionMixer`).
