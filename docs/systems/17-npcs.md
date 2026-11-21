# Villagers (NPCs)

**Status:** shared since A-02 (2026-11-21), seen working with two game instances over Photon (`TEST-RUNS.md`): **the host runs every named villager** and a client shows the host's, interpolated 0.3 s behind (walkers within about 0.5 m, standing ones equal, smooth); **a player talking to a villager runs it for the dialogue**, so it stops and faces the talker on every game; **one talker per villager** (the host decides, the second player is refused at once, its Talk prompt greyed); the host's dialogues and menus no longer freeze the villagers; the host animates villagers near a client's hobbit, so their routines go on there. Seen through a shared night and a rejoin. Background villagers and animals are each game's own (A-14).

## Key files

- `TOTS_Multiplayer/NpcSync.cs` — the rule: who drives each villager (`DrivesHere`, `DriverActor`), freezing a villager's own AI on a game that does not drive it and waking it again, spawning and releasing a puppet as its driver does, sampling the villagers this game drives (`CollectDue`), receiving the driver's (`Receive`), the talkers table, the host's animation reach for remote hobbits, and the game's freezes left out in a shared world.
- `TOTS_Multiplayer/NpcPuppet.cs` — a villager shown from its driver's packets: interpolated playback (as `RemoteHobbitMotion`), its agent off and a `NavMeshObstacle` on, the game's own animator fed (velocities, the generic animation with its props, the art's offset).
- `TOTS_Multiplayer/NpcState.cs` — what is sent per villager (`NpcEntry`, `NpcAnimationState`), the packet layout (`NpcStatePacket`), the animation recorder, prop prefabs by name (`NpcProps`).
- `TOTS_Multiplayer/NpcTalk.cs` — one talker per villager: the `NpcTalk` world action (`NpcTalkAction`, `NpcTalkHandler`).
- `TOTS_Multiplayer/Example/Services/NpcService.cs` — sends and receives the villager packets (`Example/NetworkEvents/NpcStateNetworkEvent.cs`, packet code `NpcState`), relays a talking client's, carries the talkers in the join snapshot, times the NPC code per frame; a test bot has `Bot/SimulatedNpcService.cs`.
- `TOTS_Multiplayer/Patches/Npc_Patches.cs` — the game hooks (below).
- `TOTS_Multiplayer/ControlTools.Npcs.cs` — `multiplayer_npcs`, `multiplayer_test_talk`, the status's `worldActions.npcTalk`, the `traffic` section of `multiplayer_perf`.

## The game's villagers (verified against game code)

- **The named villagers** (17 in `NPCManagerConfig.NPCs`; 15 out on the test save's day) are `NPCManager`'s: one `NPCData` per villager with its `NPCSchedule`, an `NPCScenarioEvaluator`, mood, cravings and active `NPCVersion` (the story switches versions). `NPCManager.ScriptUpdate` ticks one schedule a frame and every registry that needs it, wherever the player is. The schedule picks the current calendar event from the date, weekday, season and weather (the shared clock, G-10) and registers its `CalendarEventScenario`; the evaluator runs the highest-valued scenario (calendar 1, greeting 2, quest 1000-3000, dialogue 4000, shared meal 5000; despawn 0; suppress, hide during a meal and leave the dialogue's photobomb zone 10000).
- **Spawning:** a scenario that wants the villager takes it out of the primary pool (`NPCData.SpawnNPC`: at a saved place, else its version's spawn map location; under `PlatformManager`, not in a streamed scene). `DespawnScenario` walks it home and puts it back. A date change (`DateTimeChanging`) puts every villager back; the new day's schedule takes them out again.
- **Activities** (`NPCActivityRunner`): travel to map locations and operatables with `NPCMovement` (a `NavMeshAgent`; it warps when the path fails or after long unseen travel), operate them (`SimpleOperatable`: a generic animation on the villager's `CharacterAnimator`, its props instantiated from prefabs as `AnimationProp`s; the operate ends when its end animation stops), play animations and emotes, idle, offset the art (`ApplyArtOffsetActivity`: sitting). **Randomness is everywhere** (which operatable, which seat, map entry offsets, activity order, durations: `UnityEngine.Random` and unseeded `System.Random`): before A-02 the same villager in the same scenario on two games was up to 15 m apart.
- **Animation:** the hobbit's own `CharacterAnimator` (G-07): locomotion from `NPCMovement`'s smoothed velocities (updated only while its agent is on and its renderers are visible), then generic animation > emote > use > hold > bark emote > fidget. **Beyond the animate distance of the local player** (10 m, `NPCPlayerDistanceDriver`'s `NPCAnimatorDistanceDriver`, measured from `Player.Instance` only) `CharacterBase.IsAnimating` goes off, and beyond the draw distance (15 m) the renderers hide; the villagers' animators cull completely when not visible. A generic animation then never starts or ends, so a routine that waits on one (an operate's end animation, `PlayAnimationActivity`) stalls until its scenario changes.
- **Talking:** `NPCDialogue.QuickInteractEnd` (Used) → `StartDialogueWithNPC` → `DialogueManager.StartDialogue` (nothing refuses a dialogue with a villager already in one). The dialogue picks a blocking (a dialogue location, a shop's, else the midpoint between player and villager), warps the player and registers a `DialogueScenario` on each villager in it, **and waits until that scenario has run** (it warps the villager into the blocking); facing comes from the blocking and the look-at speakers. At the end it may warp everyone back (`ReturnToPreviousLocation`) and deregisters the scenario; the calendar scenario restarts its activities.
- **The game's freezes:** while a dialogue is awake (and in the map, photo mode, modal UI, shared meal, customisation and quest cutscene states) the game state's AI movement is `Frozen`: every villager's movement request pauses (`NPCMovement.UpdateMovementRequestState`), and a dialogue's start pauses every villager's operating (`NPC.DialogueEntered`). A cutscene manager scene (`CutsceneGameState`, AI `Disabled`) hides every villager and cancels its scenario (`SupressNPCScenario`); in a shared world that is skipped (A-09).
- **Greeting:** the player prefab's `PlayerGreetScenarioGiver` trigger registers a greeting on villagers it touches (a random roll); on the host a remote hobbit has it too (G-07).
- **Saved:** the `NPCManager` block (version 1): per villager its last position and whether it was out, map location registrations, cravings, mood, active and previous version.

## The decision (A-02, 2026-11-21)

**The named villagers are the host's; the talker's game drives the villager it talks to.** The alternatives were each game running its own villagers (they drift apart within seconds, see above) or seeding every random choice the same (timing, avoidance and each game's own player still change what a villager does). The game's own dialogue needs its villager to run its dialogue scenario, so for a dialogue the talking player's game runs the villager and every other game, the host's included, shows it. Who talks to a villager is the host's to decide: one talker per villager, the first request to reach the host. The rest of the decisions (what a client sees, the frozen states, the night, an area a client decides, what is left to A-01, A-08, A-09, A-10 and A-14) are in `BACKLOG.md`, A-02.

## How it works

### Drivers and puppets

Every game works out, every frame (`NpcSync.Tick`, from `NpcService.LateUpdate`), who drives each villager: this game while a dialogue of this game holds it (its `DialogueScenario` is registered), else the player in the host's talkers table, else the host. Outside a shared world (no room, alone, still joining) every game drives its own, as without the mod.

- **A villager another game drives is frozen here** (`NpcSync.Freeze`): its active scenario is cancelled (with its activities, movement request and operating, as the game's own scenario switch does) and its registry is no longer ticked (a prefix on `NPCData.UpdateRegistry`; the mood still starts once). Its schedule keeps registering calendar scenarios; none runs. Its spawns follow the driver: a packet saying it is out takes it out of the pool with the game's own `SpawnNPC` at the driver's place; one saying it is in the pool releases it (`NPCManager.ReleaseNPC`).
- **The puppet** (`NpcPuppet`) switches the villager's `NavMeshAgent` off (it would hold the root in place) and a child `NavMeshObstacle` on (so the local hobbit and other agents walk round it), and plays the driver's packets back 0.3 s behind its clock, interpolated, carried on at the last velocity for at most 0.3 s; a new warp count (a warp, a spawn) places it at once. It feeds the game's own animator what it reads on the driver's game: `NPCMovement`'s velocities (locomotion), the driver's generic animation through `CharacterAnimator.PlayGenericAnimation` with the same props (`NpcProps`: prop prefabs found in memory by name), and the art's offset (a postfix on `NPCMovement.UpdateArtPosition`). Fidgets, look-at and barks are each game's.
- **A villager this game drives again** (`NpcSync.Unfreeze`): the puppet lets go (agent back on, warped to where the villager stands) and its registry picks its highest scenario afresh, so its schedule goes on from there.

### What is sent

The driver samples every villager it drives each frame (`NpcSync.CollectDue`) and sends those due in one unreliable packet (`NpcState`, several villagers to a packet, kept under 1,000 bytes): at once for the first, a warp (a postfix on `NPCMovement.WarpWrapper`, or a jump of more than 3 m), going out of or back into the pool, or a new generic animation; 5 times a second while it moves or changes, and for half a second after; once a second when it stands. Per villager: its key (FNV-1a of `NPCConfig.ID`), out or not, its version, a warp count, position, yaw, velocity (the agent's own, since `NPCMovement`'s updates only while the villager is drawn), the generic animation (number, logical and start state, layer, blend, props) and the art offset. About 30 bytes for a walker, 45 with a generic animation. The host sends to everyone; a client drives only a villager it talks to and sends it to the host, which applies it and relays it to the other clients. A game takes a villager's entry only from its current driver.

Measured (2026-11-21, host and one client, 15 villagers out): the host sent 623 bytes a second in 6.2 packets (about 100 bytes each); the NPC code's own time is about 0.07 ms a frame on either game (its maximum over 10 s under 0.5 ms; single spikes of 3-7 ms seen on the client, likely a villager spawning).

### Talking: one talker per villager

A global world action the host decides (`WorldActionKind.NpcTalk`, `NpcTalkHandler`, page 16), as A-06's kitchen:

- **A villager another player talks to** is refused at once on this game (the failed sound), and its Talk prompt shows greyed (`Tips[0].Enabled` false, refreshed when the table changes and when the player touches the villager).
- **The host's own Use** runs at once: the host holds the villager from that moment (so a client's request arriving before the host's dialogue has registered its scenario is refused) and announces it. If no dialogue starts within 8 s, the hold is let go.
- **A client's Use** asks the host and changes nothing until the answer; the grant runs the game's own Use. The dialogue then registers its scenario on the villager, which wakes it on the client (its agent on before the scenario's warp) and makes the client its driver; the host has frozen its own copy and shows the client's.
- **A dialogue a game starts by itself** (the story, not the player's Use) takes the villager at once and tells the host (told, not asked); if the host has another talker, it refuses and the game shows its own dialogue regardless (a dialogue is never closed from outside).
- **At the end** of a client's dialogue the client freezes the villager at once (no calendar scenario starts there) and tells the host where it left it; the host puts it there and its schedule goes on. The host frees the villagers of a talker who left the room.

Simultaneous presses: the host's own Use always wins a race within a network round trip (a client's request has to reach the host first); a client a second ahead wins and the host's Use is refused.

### The game's freezes in a shared world

The villagers are everyone's, so no player's dialogue or menu freezes them: a prefix on `NPCMovement.UpdateMovementRequestState` treats the `Frozen` behaviour as free movement, and a prefix on `NPC.DialogueEntered` pauses only the villagers in this game's dialogue. The villagers in a dialogue are the dialogue's (its scenario holds them). Nor does a cutscene suppress them (A-09, `18-cutscenes.md`): the game's suppression of every villager for a cutscene manager scene (`Disabled`) is skipped in a shared world, and the watcher's game only hides them (its own visibility request, their animators kept animating) for the scene's length.

### The host animates villagers near remote hobbits

`NpcSync.TickAnimationReach` (4 times a second, host only): a villager within the game's animate distance of a remote hobbit, and not of the host's own player, gets its animator distance driver switched on (`NPCAnimatorDistanceDriver.ToggleAnimators`) and its animators set to animate always (put back when it leaves; the host does not draw it, and a culled animator does not evaluate); with the game's rate-limited animation on, the host updates those animators itself, by the distance to the nearest remote hobbit. A prefix on the driver's `OnDistanceEnd` keeps it on while a remote hobbit is near. Seen: a villager 138 m from the host's player and beside the client's went from one operatable to the next on the host (before the fix its generic animations stayed "Waiting", so its routine would have stalled).

### Joining, the night, rejoining

- A joiner's villagers come with the host's world (the `NPCManager` block: the host's positions); its own AI may run them for the frames until it is synced, then they freeze and follow the host's packets, which it drops until its world has loaded (`KeepUntilSynced`). The join snapshot carries the talkers.
- The night releases every villager on every game (the game's date change); the host's new day takes them out of the pool and the clients follow, so morning positions are the host's (seen equal after a shared night).
- A rejoin is a join (seen equal after B quit and joined again).

### An area a client decides

With `Host Streams For Remote Hobbits` on (the default since G-06) the host has the ground around every player loaded. Without it the host still runs every villager, but one walking where only a client has the ground has no NavMesh and no registered operatables on the host: the game warps its agent to the nearest NavMesh and its activities there fail, and the client sees the host's villager stand or jump. Not seen.

## Not shared, or not seen

- **Left to other tasks:** quest-driven villager behaviour (A-01: a client's own story still registers quest scenarios, warps villagers and switches versions on its copy, none of which shows on a puppet; a client's quest step waiting on a villager may not complete), shared meals (A-08), festivals (A-10), background villagers and animals (A-14). Cutscenes are A-09's (`18-cutscenes.md`): no cutscene suppresses the villagers in a shared world.
- **Not mirrored:** emotes (a dialogue's gestures, a bark's emote), where the head looks, fidgets (each game's own), rig poses.
- **Version mismatch:** each game's story switches villager versions until A-01; a puppet is shown with its own game's version (logged once per villager).
- **Not seen:** a villager's props on a puppet (no prop was in play during the run), a villager sitting (art offset), a story-started dialogue on a client (told), two clients, a talker leaving mid-dialogue, the Steam transport, an area a client decides.
