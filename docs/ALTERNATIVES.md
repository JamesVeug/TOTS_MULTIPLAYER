# Alternative solutions

Design choices in the current code, what else could be done, and a recommendation for each. Facts about third-party services (limits, pricing) are from general knowledge and should be checked against current documentation before deciding.

## 1. Network provider

**Current:** two transports behind `IRealtimeLayer`, chosen with `Multiplayer` / `Transport`: Photon Realtime cloud (vendored SDK, a built-in AppId that can be overridden; the default) and Steam networking (`SteamServiceLayer`, written but never run). See `systems/02-transport-layer.md`.

| Option | For | Against |
|---|---|---|
| **Photon Realtime (keep)** | Already working; relay handles NAT; rooms and matchmaking built in | One AppId shared by every install; the free plan has a small concurrent-user cap, so public release needs a paid plan or per-user AppIds; message-size and rate limits constrain world transfer; SDK redistribution terms |
| **Steam networking via Facepunch.Steamworks** | The game ships `Facepunch.Steamworks.Win64.dll` and initialises it itself (`TotS/PublishingPlatforms/Steam/SteamManager.cs` calls `SteamClient.Init`); the bundled build includes `SteamMatchmaking` (lobbies), `SteamNetworkingSockets` (relayed connections) and `SteamFriends` (invites, overlay) — see `Decompiled/Facepunch.Steamworks.Win64/Steamworks/`; free relay; no shared quota | Steam copies only; new `IRealtimeLayer` to write; needs a Steam ID ↔ player mapping in place of Photon `UserID` |
| **Direct UDP library (LiteNetLib, ENet)** (a third transport, `BACKLOG.md` 6.5, low priority) | No third-party service or limits; small, fast | Host must port-forward or you run a relay/punch server; no matchmaking |
| **Epic Online Services P2P** | Free relay and lobbies, store-agnostic | Extra SDK and account setup inside a mod; more integration work than Steam |
| **Full netcode framework (Mirror, FishNet, Netcode for GameObjects)** | Mature replication, RPCs, ownership | Built around prefabs and `NetworkBehaviour`s authored in the editor; a poor fit for patching an existing game from a plugin |

**Recommendation:** keep both. Photon stays the default while the Steam transport is unproven, and stays afterwards for the test bot, which cannot have a Steam identity of its own. Once the Steam transport has been seen working between two accounts, make it the default: it removes the shared-quota problem and its player identity is stable. Steam invites (F-57) are the next step on top of it. Keep the AppId configurable either way.

## 2. Getting a joiner into the host's world

**Current (G-03, 2026-11-19):** serialize the whole save, pack it with the other services' join data, deflate it (about 7:1 on a real save) and send it in 16 KB pieces, checked by length and SHA-256 before anything is applied; nothing afterwards.

| Option | For | Against |
|---|---|---|
| **Whole save, single packet (before G-03)** | Reuses the game's save code; very little to write | Will exceed message-size limits on real saves; no progress; snapshot only |
| **Whole save, chunked and compressed (current)** | Same simplicity; works at any size; progress bar | Still a snapshot; join time grows with save size |
| **Per-system snapshots** (each `ISaveGameSystem` blob as its own service payload) | Smaller pieces; systems can resync independently later | Need to enumerate and order systems; more plumbing |
| **Snapshot at join + live replication afterwards** | The only option that gives a shared world | Requires choosing a replication model (§3) and touching each game system |
| **Out-of-band save sharing** (players copy the file) | Zero code | Not multiplayer; drifts immediately |

**Recommendation:** chunked, compressed whole-save transfer for the join step (smallest change that makes M1 real), then per-system live replication added system by system.

## 3. Ordering and authority

**Current:** custom per-service sequence IDs; `Host` mode relays every packet through the host.

| Option | For | Against |
|---|---|---|
| **Custom sequencing (current)** | Transport-independent; explicit host ordering | Half-built (TODOs; see `06-network-services.md`); duplicates what a reliable ordered transport already does; host relay doubles latency |
| **Rely on the transport's reliable ordered delivery; host-relay only where global order matters** | Much less code; per-sender order is free | Global order across senders still needs the host for those specific packets |
| **Host-authoritative requests** (client asks, host applies and broadcasts the result) | Clear ownership; natural place for validation; fits a host-owned save | Every action needs a request and a result message; input feels delayed without prediction |
| **Owner-authoritative objects** (each object has an owner who broadcasts its state) | Good for hobbits and carried items | Conflicts on shared objects need rules |
| **Lock-step / deterministic simulation** | Tiny bandwidth | The game was not built deterministic; impractical from a plugin |
| **Host streams for everyone** (remote hobbits keep their streaming agent, so the host loads every player's surroundings) | One authority for nearly everything; ownership handoffs become rare | The host loads and runs several players' surroundings in a game built for one: measured in G-06 at about 0.1-0.2 GB and no frame rate for three players in far corners |

**Decision (2026-11-19):** host-authoritative, with area owners as the fallback. Full rules in `systems/14-authority-and-areas.md`:

- the host decides global state (clock, items, household inventories, quests, NPCs, …), every area it has loaded, and is the only one that saves;
- an area is one streamed scene (`StreamingScene`); one the host has not loaded is decided by the first player who loaded it, who sends its state to the host;
- each player owns their hobbit (unreliable, unsequenced);
- world changes are requests the authority applies and broadcasts;
- drop `Sender`/`Owned` sequencing unless a concrete need appears.

G-06 (2026-11-19) measured the "host streams for everyone" row and took it on top of the decision: the host loads every player's surroundings, so area owners are needed only where the host has not loaded an area (a paused host, a client's camera or cutscene). See `systems/14-authority-and-areas.md`, Streaming.

## 4. Representing other players in the world

**Current:** instantiate the full player prefab and suppress `Player.Awake`.

| Option | For | Against |
|---|---|---|
| **Full player prefab, Awake skipped (current)** | Correct model, animator and clothing rig for free | Many components assume they are the one local player; each needs finding and disabling; uninitialised state is fragile |
| **Full prefab, selectively disable components after a normal Awake** | Components are in a valid state | Must stop it registering as the active player and grabbing input and camera |
| **Stripped puppet** (copy only the visual hierarchy, animator and avatar) | Nothing game-logic related to misbehave | Must rebuild appearance setup and drive the animator manually |
| **NPC-based proxy** (spawn a villager-style character) | NPC code already tolerates many instances | NPCs bring schedules, dialogue and interaction that must be suppressed; may not match player customisation |

**Recommendation:** try the stripped puppet. The log dump already in `RemotePlayer.SetPlayer` lists the prefab's components, which is the inventory needed to decide.

## 5. Registering network events

**Current:** an assembly scan for `INetworkEvent` structs at plugin start (`NetworkEventDispatcher.RegisterNetworkEvents`), reflection for construction and dispatch. Until BUG-04 was fixed it relied on `[RuntimeInitializeOnLoadMethod]` per event struct.

| Option | For | Against |
|---|---|---|
| **Runtime-initialize attribute (original)** | Self-registering in a normal Unity project | Not invoked for BepInEx-loaded assemblies |
| **Explicit list in `Plugin.Awake`** | Obvious, greppable, no engine dependence | One line to remember per new event |
| **Assembly scan for `INetworkEvent` (current)** | Automatic | Startup reflection cost; static classes must be excluded |
| **Generic registration with typed delegates** (`Register<T>(code, reader => new T(...))`) | No per-packet reflection or boxing; compile-time checked | Larger refactor of dispatcher and services |

**Recommendation:** keep the assembly scan; move to typed delegates when movement packets make per-packet cost matter.

## 6. Storing more than one player in a save

**Current:** a custom `ISaveGameSystem` inside the game's save, plus a transpiler that removes player creation from the vanilla loader.

| Option | For | Against |
|---|---|---|
| **Custom system inside the save (current)** | One file; travels with the world transfer | Vanilla still writes its own single-player block, so the host player is stored twice; transpiler is brittle across game updates |
| **Sidecar file per save** | Vanilla save stays untouched and loadable without the mod | Two files to keep together; must be sent separately on join |
| **Each client keeps its own character; host keeps the world** | Simple ownership; players carry their hobbit between worlds | Opens the door to edited characters; host cannot show offline players |
| **Prefix that fully replaces `PlayerManager.ReadSaveGame`/`WriteSaveGame`** | No IL surgery; explicit | Must track the game's format on every update |

**Recommendation:** keep the in-save system but make ownership explicit — vanilla owns the host player and shared inventories exactly as in single-player; the custom block stores *only additional* players. That removes the transpiler and the risk to existing saves. The inventory half is done (the plugin no longer touches the household inventories); the host player is still stored in both blocks.

## 7. Finding a session

**Current:** unlisted rooms joined by a name taken from the config (`Photon` / `Room Name`), generated per install. Until BUG-37 was fixed: join a random visible room.

| Option | For | Against |
|---|---|---|
| **Random room (original)** | No UI | Strangers; unusable once more than one group plays |
| **Room code** | The 5-character name already exists; tiny UI | Players exchange a code out of band |
| **Named room from config (current)** | `Photon_RoomName` already exists | Editing a config file (or the Mods tab); name clashes |
| **Lobby browser** | Discoverable public games | UI work; needs moderation tools |
| **Steam invites** | Best experience for friends | Requires §1 Steam option |

**Recommendation:** room code first, invisible rooms by default; Steam invites if the Steam transport is adopted. The config-based name is the stopgap: what is missing is showing the code to the host and letting a joiner type it in game.

## 8. Building the component graph

**Current:** `AddComponent` in a fixed order; each `Awake` looks up siblings.

| Option | For | Against |
|---|---|---|
| **Ordered `AddComponent` (current)** | No assets needed | Silent null references if the order changes; duplicated for bots |
| **Build inactive, then activate** | Removes ordering constraints; already used for bots | `Awake` order among siblings is still unspecified, but all lookups succeed |
| **Explicit `Init(dependencies)` after construction** | Dependencies visible and testable | Touches every component |
| **Prefab in an AssetBundle** | Editable in the Unity editor | Needs a Unity project and bundle pipeline |

**Recommendation:** one shared factory that builds the stack inactive and activates it, used for both the main client and bots.

## 9. Testing multiplayer on one machine

**Current (2026-11-19):** two game instances on one machine, seen working on Photon (`TESTING.md`, `TEST-RUNS.md`); the in-process bot for network-only checks.

| Option | For | Against |
|---|---|---|
| **In-process bot on Photon** | Exercises the real transport; cheap | Shares statics and the game's singletons with the host; uses a real connection slot; has no world, so it cannot load one or act in it |
| **In-process bot on `MockRealtimeService`** | No network; deterministic; already in the repo | Mock is incomplete; does not test Photon behaviour |
| **Two game instances (current)** | Real client behaviour: the join, the world load, rendering, every activity through the harness | The game's Steam DRM stub hands a direct launch to Steam, which refuses a second copy: the second copy is started with Steam's launch environment instead. It needs its own BepInEx folder (a Doorstop argument and directory junctions). Both share the save folder and one Steam identity (Photon only); about 9.5 GB of memory |
| **Copy of the game folder, Windows Sandbox, a second Windows user** | Full separation | Not needed; a copy (2.9 GB) does not get around the Steam stub on its own; Sandbox is not in Windows 11 Home |
| **Second machine and Steam account** | The only way to test the Steam transport | Needs the user |
| **Unit tests outside the game** | Fast feedback on sequencing and serialization | Only covers code with no Unity or game types |

**Recommendation:** two game instances for every end-to-end check (each backlog task's "done means" is written for them), the bot for quick network and movement checks (H-02), unit tests for `ANetworkService` sequencing and packet serialization, and a second machine only for the Steam transport.

## 10. Packet serialization

**Current:** hand-written `BinaryWriter`/`BinaryReader` per event.

| Option | For | Against |
|---|---|---|
| **Hand-written binary (current)** | Compact; no dependencies | Easy to mismatch (`ServiceSyncNetworkEvent`'s writer and reader disagreed until G-03, BUG-47); no versioning |
| **protobuf-net** | Already shipped with the game and referenced by the plugin; schema evolution; compact | Attribute or runtime model setup; reflection warm-up |
| **JSON (Newtonsoft, also shipped)** | Trivial to debug | Large and slow; fine for rare messages only |
| **Shared helper layer over `BinaryWriter`** | Keeps the format; removes repetition | Still unversioned |

**Recommendation:** stay hand-written for high-rate packets (movement), use protobuf-net for structured, evolving payloads (player data, world deltas), and add a protocol version to the join handshake.
