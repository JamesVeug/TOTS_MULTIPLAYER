# Edge and race checks

The awkward moments to check so that a session stays stable and no player is left stuck, robbed or guessing: joins and drops at bad times, two players doing one thing at once, answers that come late or never, and what a player is told when something is refused. Each backlog task's "done means" covered its plain path; this page is what lies around those paths.

Written 2026-12-01 from the system pages, `TEST-RUNS.md` and a read of the code. **Nothing was run for this page.** A state of "Gap" comes from reading the code: it is a suspicion until it has been seen in game. Confirm it in a run first, then give it a `BUG-nn` in `BUGS.md`.

## How to read it

Each check has an ID (`E-<section>.<n>`), the moment, what should happen, a risk and a state.

**Risk**

- **1**: a player loses items, progress or a save, or is stuck until they restart.
- **2**: the games disagree, or a rejoin is needed to put it right.
- **3**: confusing or cosmetic.

**State** (dates are 2026, as in `TEST-RUNS.md`)

- **Seen**: seen in game, with the run or task that saw it.
- **Written**: the code handles it; never seen in game.
- **Gap**: the code does not handle it, or handles it badly (read from the code, not seen in game).
- **Unknown**: neither the pages nor the code settled it.

**What a check needs** beyond two copies on one machine

- `3P`: a third copy (Direct runs three on one machine, `TESTING.md`).
- `Steam`: two Steam accounts on two machines (backlog 1.13).
- `Aid`: a test aid that does not exist yet (next section).

**Keeping it in step:** when a check is seen, set its state to Seen with the date and cite its ID in the run's section of `TEST-RUNS.md`. A new feature adds its rows here.

## Test aids

What there is (`systems/13-control-tools.md`):

- A connection that fails for N seconds: `multiplayer_test_drop`. A crash: kill the process (`game_quit` is a clean quit).
- Answers that come late: `multiplayer_test_delay` on the game that should get them late (world action messages, or every packet, held N seconds each, in order).
- A join piece lost or held back: `multiplayer_test_snapshot_fault`. A gap in the host's packets: `multiplayer_test_resync`.
- Two games acting at the same wall-clock moment: the `at` argument of `multiplayer_test_pick`, `_storage_move`, `_decor_take`, `_buy`, `_cook`, `_fish`, `_talk`, `_bell`, `_style`, `_festival`, `_send_inventory`.
- Areas a client decides: `multiplayer_configure {hostStreamsForRemoteHobbits: false}`, `multiplayer_test_area_race`.
- Another build, a notice, the clock's heartbeat: `multiplayer_test_build`, `_notice`, `_clock_heartbeat`.
- A third player: a bot (Photon, Direct) or a third copy (Direct).

What is missing. Many Gap and Written rows below cannot be reached on one machine without these, so they come before the checks that need them:

1. ~~**A delay aid**~~: since 2026-12-01, `multiplayer_test_delay` (`systems/13-control-tools.md`) holds what one game receives (world actions, or every packet) for N seconds. It reached the 10 s request timeout first (E-6.1, E-6.2); the 8 s hold for an authority and the 20 s home waits are still to be tried with it.
2. **A loss and jitter aid** for the unreliable packets (movement, villagers, background). None has ever been lost on one machine.
3. **A stall aid:** freeze one game's main thread for N seconds (a hitch, a dragged window, a sleeping laptop).
4. ~~**A run without TOTS_Control keeping the game alive in the background**~~ (E-15.1): done 2026-12-01 (its `Run In Background = false` in both copies' `TOTS.Control.cfg`; the game runs in the background by its own setting anyway).

## Do these first

Suspected defects that cost a player something (Gap, risk 1). Confirm each in game, then fix:

1. ~~**E-6.2**~~ An answer that came after the 10 s timeout lost or doubled items and left a villager held: BUG-89, fixed and seen 2026-12-01.
2. ~~**E-12.9**~~ A save from a newer mod, or one unreadable record, silently dropped every other player's record and home at the next save: BUG-97, fixed and seen 2026-12-01 (the user's "complete the 3 biggest tasks": block version 10).
3. ~~**E-1.3**~~ The host's save was skipped without a word when it landed during a join: BUG-91, fixed and seen 2026-12-01.
4. ~~**E-9.2**~~ A client that reloaded the host's world during a night kept the old night: BUG-90, fixed and seen 2026-12-01.
5. ~~**E-9.4**~~ With "Everyone goes to bed" on, one player sitting in a menu stopped the clock for everyone: BUG-92, fixed and seen 2026-12-01.
6. ~~**E-11.1**, **E-11.2**~~ The player who did a story step left: its forced dialogue or reward was nobody's: BUG-93, BUG-94, fixed and seen 2026-12-01.
7. ~~**E-2.5**~~, **E-2.6**, ~~**E-13.1**~~ Nothing was sent on a clean quit: BUG-95, fixed and seen 2026-12-01. A drop still sends nothing (E-2.6, and E-13.1 for a drop).
8. ~~**E-1.16**~~ A rejoin after a drop whose world never arrived had no time limit: BUG-96, fixed and seen 2026-12-01.
9. **E-12.13**, **E-12.12**, **E-3.6** A player's record is tied to the transport and the settings file, and to who hosts.
10. ~~**E-15.1**~~ The game runs in the background by its own setting: a minimised host or client keeps the session going (seen 2026-12-01; a focus switch with the PC unlocked not seen).

Never run at all, and likely in real play:

- **E-1.1** two players joining at once; **E-1.4** a join during the night.
- **E-2.3** a drop in the middle of a world action (backlog 4.4's open "done means").
- **E-12.2** a client that does not answer the save's collection.
- **E-10.2** a talker dropping mid-dialogue; **E-11.3** a story cutscene's 60 s limit.
- **E-4.5**, **E-15.6** anything with real delay or loss: every run was two or three copies on one machine.
- **E-15.3** any Steam client, the default way to play.

## 1. Joining

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-1.1 | Two players join in the same moment, or a second joins while the first is still loading | Each gets the whole world and an item ID slot of their own; the snapshots go one after the other | 1 | Written; never run (G-02, G-03). `3P` |
| E-1.2 | A join while the host writes a save (manual, the night's autosave) | The snapshot waits for the save (120 s at most); the save is whole | 1 | Written; not seen (G-20) |
| E-1.3 | The host's save is asked for while a join snapshot holds the save manager | The save is written, late if need be. Was BUG-91: the game's `SaveGame` returned without saving while the snapshot held the manager, and the autosave had already cleared its flag, so the save was skipped without a word (seen 12-01: no file). Now held and written once the snapshot is done | 1 | Seen fixed 12-01 (BUG-91, `multiplayer_test_save {duringJoinSnapshot}`: held, written 0.6 s later) |
| E-1.4 | A join during the host's night or day summary | The joiner arrives in the new day, clock and date right, with no night left half-run | 1 | Written; never run (G-19) |
| E-1.5 | A join while the host is alone in its pause menu or a pausing modal (game time stopped) | The world still arrives | 2 | Unknown |
| E-1.6 | A join while the host's own world is still loading | The join waits. Both sides give up at 120 s, so either can be first | 2 | Written |
| E-1.7 | A join while the host cooks, talks to a villager or watches a cutscene | The joiner sees the kitchen and the villager as taken and is refused them | 2 | Seen 11-22 (BUG-75), 11-21 (A-09) |
| E-1.8 | A join while a player holds a decorate item, plays an emote, or a shared meal runs | The joiner sees the item as held and the meal as running. A running meal's live state is not in the snapshot; decorating may have BUG-75's pattern (the soak's note) | 2 | Gap (meal); Unknown (decorating, emote) |
| E-1.9 | A join during a festival, at night-time forage switches, on a day with a planned meal | The joiner has the festival, the switches and the meal | 2 | Seen 11-22 (A-10), 11-23 (BUG-70), 11-30 (BUG-88) |
| E-1.10 | A join while a client decides areas | The host asks every owner for a fresh copy first (5 s at most) | 2 | Seen with a bot (G-12); a real joiner loading such an area not seen. `3P` |
| E-1.11 | A join while the host shows another home, or a client decides the host's home | The joiner's home is current. The join snapshot asks no decider (a save does), so it can be 2 s old | 2 | Written |
| E-1.12 | A piece of the world is lost or late | The join fails before anything loads, the menu says why, the next try works | 2 | Seen 11-19 (G-03) |
| E-1.13 | The world arrives damaged (length or hash wrong) | As E-1.12 | 2 | Written (the aid only drops or delays) |
| E-1.14 | The joiner quits or drops during the transfer or the load | The host stops sending; the joiner ends at the menu or offline in the loaded world | 2 | Seen 11-19 (G-03), 11-22 (soak) |
| E-1.15 | The host quits or crashes during the transfer or the joiner's load | The joiner is told, and is not left playing a half-joined world as if it were shared | 2 | Written |
| E-1.16 | A rejoin after a drop whose world never starts to arrive | It gives up and says so. Was BUG-96: nothing timed out; seen 12-01 still in the room at 222 s, the banner gone at 150 s. Now every join gives up 120 s after asking with no piece in, and a player in a world gets "Could not reconnect to the host" with the save choices | 1 | Seen fixed 12-01 (BUG-96, the delay aid holding the snapshot): failed at 120 s, the prompt shown |
| E-1.17 | The host never answers the join | The join gives up (30 s to ask, 120 s for the world) and says so | 2 | Written; not seen (G-02) |
| E-1.18 | The room is full | "The room is full", no retry | 3 | Seen on Direct 11-26; Photon and Steam not |
| E-1.19 | No password, a wrong one, removed and blocked, another build or other mods | Told in the menu in words; the joiner's own world untouched | 3 | Seen with the test aids (4.9, 5.9, 5.5); a real older build or game version, and a build refusal's words in the menu, not seen |
| E-1.20 | A joiner on a mod build from before the build check | Told within seconds. Now: no answer, and the join times out after 120 s | 3 | Gap (4.9's residue) |
| E-1.21 | Two installs with one `Player Id` (a copied BepInEx folder) | Refused in words. On Direct the later one replaces the earlier without a word, and the earlier one's recovery may push it out in turn | 2 | Seen refused on Photon 11-19 (G-01) and for one Steam account 11-30; Unknown on Direct |
| E-1.22 | A very large world (a long save, several homes at about 80 KB each) | Inside the 64 MB cap and the time limits (15 s between pieces, 300 s to load). One 16 KB piece goes a frame, so a slow host is a slow transfer | 2 | Written; largest seen 584 KB raw, 83 KB packed |
| E-1.23 | A join from inside a loaded world (a Steam invite, a resync) | Quits to the menu and loads the host's world, no exceptions | 2 | Seen 11-25 (BUG-80); the menu not up within 120 s not seen |
| E-1.24 | Join pressed twice, during the first connect, or as the menu opens | One join | 3 | Seen (BUG-46, BUG-77) |
| E-1.25 | A join or host started while a recovery is rejoining | The recovery is cancelled and one request runs. Page 03: nothing guards other overlapping requests | 2 | Unknown |
| E-1.26 | A friend joins a new game during its opening (about four minutes) | Told there is no room yet, and why | 3 | Seen 11-25 (1.12) |
| E-1.27 | A new player's wardrobe opening by itself as a night or a story cutscene starts | One of them waits for the other | 3 | Unknown |

## 2. Drops, reconnects and leaving

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-2.1 | A client's connection fails for under 60 s | Banner, rejoin, the host's world reloaded, one hobbit, coins and items as before | 1 | Seen on Photon 11-22, 11-25, 11-29 and Direct 11-26; Steam compiled, never run. `Steam` |
| E-2.2 | It fails for over 60 s | "Could not reconnect" with the three save choices | 2 | Seen on Photon 11-22, 11-29; not on Direct |
| E-2.3 | A drop in the middle of a world action (a storage move, gift, purchase, cooking commit, harvest, letter) | No item lost or doubled on either game (4.4's open "done means") | 1 | Written; only a pantry take seen (soak 11-22) |
| E-2.4 | A client's process is killed | Its hobbit goes within about 10 s, the record stays, its kitchen, villager, fish shadow and decorate hand are freed, a rejoin starts from the record | 1 | Seen on Photon (G-21, soak); the freed holds only for a clean leave (A-06, G-18); on Direct only a simulated drop |
| E-2.5 | A clean quit to the menu | The player's last changes reach the host first. Was BUG-95: nothing was sent on leaving (seen 12-01: a Carrot gained just before the quit missing from the host's record). Now the quit waits (at most 4 s) while the client sends its inventory, a changed home and owned areas | 1 | Seen fixed 12-01 (BUG-95): the quit 0.65 s later, the Carrot in the record and back at the rejoin. An exit (not the menu) and owned areas not run |
| E-2.6 | A pick, catch or harvest, then a drop within a second | The item is in the player's record. Now the world half is the host's at once and the backpack half only comes with the next inventory message (0.3 to 1 s) | 1 | Gap (a known window) |
| E-2.7 | A connection that fails again and again (poor Wi-Fi) | Each time recovers; never two hobbits. A second resync within 120 s is only logged: check the games still agree | 2 | Unknown |
| E-2.8 | A drop during a join, or during the reload that follows a rejoin | It ends in the room or at the prompt, never in between | 2 | Unknown |
| E-2.9 | A gap in the host's packets | "Out of step with the host" banner, one reload, at most once in 120 s | 2 | Seen with a simulated gap 11-22, 11-25; a real one has never been logged; a rejoin failing three times not seen |
| E-2.10 | The save prompt or a notice comes while the player is busy (a dialogue, a cutscene, the night, cooking, an item in hand) | It waits until the player is free, then shows; nothing held is lost | 2 | Written; not seen (4.4 case 5) |
| E-2.11 | The host removes a player (Remove, Remove and block) | Told once free, plays on offline; blocked until the host hosts anew | 3 | Seen 11-26 (5.3, 5.5); a removed game that does not leave is only logged |
| E-2.12 | A game that is connected but frozen (a long hitch, a dragged window) | Its hobbit stands and the others carry on; what it holds (a villager, a kitchen) is let go after a limit. Now there is no limit while the connection lives | 2 | Gap. `Aid` |

## 3. The host leaving or failing

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-3.1 | The host quits to the menu or exits | Every client is told within a second and offered three choices, each saving its copy first | 2 | Seen 11-22, 11-29 |
| E-3.2 | The host's connection fails for under 60 s | Everyone waits and is back in the room. On Direct the host never notices its own drop: it plays on hosting while its clients time out and leave | 2 | Seen on Photon 11-29; Direct as said; Steam's host side not tried |
| E-3.3 | It fails for over 60 s | The clients get the prompt, the host its Save | 2 | Seen on Photon 11-29 |
| E-3.4 | The host's process is killed, or its machine sleeps | Clients wait 60 s, then the prompt | 2 | Written (a quit was seen, a kill not) |
| E-3.5 | The host crashes with no save since the morning | Everything every player did since the host's last save is gone, clients' backpacks, mail and homes included: they are kept only in the host's file. A player's host has no timed save; a server (6.9) saves every 10 minutes (seen 12-01) | 1 | Gap for a player's host (by design) |
| E-3.6 | A client saves its copy and hosts it; the old host joins | The old host has its things. Now it has only its place, look and name: inventories, mail and progress start afresh (4.11: read, not run). 6.9's `ServerRecords` moves a world owner's state into their record only when a server takes the world (seen 12-01) | 1 | Gap for a client's copy |
| E-3.7 | The old host hosts the same room name while a left-alone client already does | Refused with the reason; it can join as a client | 3 | Seen 11-22 (5.8) |
| E-3.8 | The host leaves during the night, during a story cutscene's hold, or with a client's request out | The client's night runs to its morning, the prompt comes after; the request is forgotten with nothing lost | 2 | Written; not seen |
| E-3.9 | On Photon, a leftover room with someone still active in it | The host's re-host is refused with the reason | 3 | Not seen (11-29) |

## 4. Packets and ordering

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-4.1 | Packets arriving during a join | Held, then replayed in order, those in the snapshot skipped | 2 | Seen 11-19 (G-02, G-03: chat across a join, 20 of 20 in order) |
| E-4.2 | A packet that changes the world sent unsequenced (`None`): it is replayed whatever the snapshot holds | Every such packet is `Host`-sequenced and its service writes its state for a joiner. An audit of `PacketDatabase` in `Plugin.cs`, not a game run | 2 | Unknown (not audited for this page) |
| E-4.3 | A change to a streamed scene in the frames between the game's `StreamingScene.PreWrite` and the save's write step (page 06's limit) | It is in the snapshot or in the replay | 2 | Unknown |
| E-4.4 | A world action's result arrives while its area is still loading on a client | Applied once the area is live. From the code: it is dropped, and a plant left this way refuses every Use as gone and is never removed | 2 | Gap |
| E-4.5 | A burst from the host: a night's 240 to 430 forage refreshes leave one packet a frame, and a player's request is answered behind them | The answer comes within the 10 s timeout. At 30 frames a second that queue is 8 to 14 s (worked out, not measured), which leads to E-6.2 | 1 | Unknown |
| E-4.6 | Unreliable packets lost or out of order (movement, villagers, background) | The older one is dropped, a stop is sent again, nothing snaps back | 3 | Written; none has ever been lost on one machine. `Aid` |
| E-4.7 | A chat message lost | Missing with no sign (chat starts no resync, by design) | 3 | Written |
| E-4.8 | A ping above 200 ms, or one that swings | Movement about 0.4 s behind, answers about 0.5 s | 3 | Seen at 210 to 220 ms on every Photon run; higher or swinging not seen. `Aid` |

## 5. Areas and authority

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-5.1 | Two clients claim one area in the same frame | The first to reach the host decides it, the other follows | 2 | Seen with bots (G-11) |
| E-5.2 | The host walks into an area a client decides while that client acts | The client stops deciding at once and its action goes through the host | 2 | Seen 11-19 (G-13), 11-23; a request held during the host's load not seen |
| E-5.3 | The deciding client crashes | The host keeps its last copy; changes since are lost (33.9 s in G-12's run) | 2 | Seen (G-12, G-21): by design |
| E-5.4 | A client that has not yet stopped deciding announces a change while the host decides the same thing | One result. From the code: the host applies the client's with a warning, so both could get the item | 1 | Written; the warning has never been seen |
| E-5.5 | A request passed on to a deciding client who leaves | Sent to the new authority. Now it waits 10 s and counts as unanswered | 2 | Gap. `3P` |
| E-5.6 | A request held while the host loads the area or before a claim is granted | Answered, or refused within 8 s | 2 | Written; never exercised (`heldForAuthority` stayed 0) |
| E-5.7 | A client's load waits for the host's copy past its 20 s limit | It loads its own stale copy with only a log warning | 2 | Written; none has timed out |
| E-5.8 | An area decided by one client and loaded by another | The second takes the host's latest copy and asks the first through the host | 2 | Written. `3P` |
| E-5.9 | A client's camera or a cutscene location loads a tile the host lacks | Claimed and let go like any load | 3 | Written |
| E-5.10 | With the host not loading around the others (a weak host's setting): gardening, decorating, fishing, styling, villagers and the date change in a client-decided area | As in a host-decided area | 2 | Written; only picks and claims seen |
| E-5.11 | The host in its save screen, quitting or in the debug state while a client walks on | The host catches up when it resumes | 3 | Seen 11-19 (a 70 s pause, before G-10) |
| E-5.12 | The area tables read during a take-over | They agree within half a second | 3 | Seen 11-19 (H-03) |

## 6. World actions: the round every action uses

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-6.1 | A request is never answered | After 10 s it counts as refused, the player's hands are free and they are told in words. Now only the action's failed sound plays | 3 | Gap: seen 12-01 with the delay aid (the timeout reached, the failed sound only, no words) |
| E-6.2 | The answer comes after the 10 s | The player still gets their share. Was BUG-89: the requester's `Grant` was skipped once the request was forgotten, so a storage take-out was in no inventory, a pick or harvest gone with nothing given, a decorate take in nobody's hand, a put-in in both places, and a talk left the villager held and driven by nobody (all six seen 12-01). Now a late result gives the share (`IWorldActionLateGrant`); a late talk is ended at once. Gifts, purchases, cooking and meals have their own late path; planting (E-7.17), a home's snapshot and a fishing claim have none | 1 | Seen fixed 12-01 (BUG-89, `multiplayer_test_delay`): the six cases, and a late decorate take after leaving decorate mode handed back |
| E-6.3 | The requester leaves, drops or resyncs with requests out | Each is tidied up. From the code: they are forgotten without the refusal step; only gifts, purchases, cooking, meals and tale letters tidy up | 1 | Seen for a pantry take (soak 11-22); the rest in section 7 |
| E-6.4 | Two players act on one thing in the same frame | The first to reach the authority wins (its own player on a true tie); the other is refused | 2 | Seen for picks, storage, decorating, shops, kitchens, fish, villagers and styling |
| E-6.5 | Giving the requester its share throws | The result is still applied. Now it is skipped for the requester | 2 | Gap |
| E-6.6 | A refusal that says nothing: a harvest gone (log only), a lost unlock or points (log only), a refused invitation (sound), every unanswered request | One line of words | 3 | Gap |

## 7. World actions: each kind

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| | **Foraging** | | | |
| E-7.1 | The backpack fills between the request and the grant | The plant stays, or the item is not lost. Now the plant is gone for everyone and nothing is given | 2 | Gap; not seen (G-13) |
| E-7.2 | The picker leaves between the request and the grant | As E-7.1: now no item exists anywhere | 2 | Gap |
| E-7.3 | The date change replaces the plant, or its area unloads on the picker, with a request out | Refused as gone; or the item is still given | 3 | Written |
| E-7.4 | The authority changes around the date change; a client's clock is behind in the night | The game that comes to decide runs what it skipped | 2 | Seen 11-23 (BUG-70), G-19 |
| E-7.5 | A joiner arrives during the night's refreshes; a season change; a quest-switched spawner | Held and replayed; the authority's switch shows | 2 | Written |
| | **Storage and pantry** | | | |
| E-7.6 | Both take the last item | One gets it, no item in two places | 1 | Seen (G-15, soak) |
| E-7.7 | A take-out, then a drop within about a second (storage has no ledger as gifts have) | The item is in the record | 1 | Written as a known window; the count of items left out was 0 in G-15 |
| E-7.8 | A granted take-out no longer fits the backpack | Sent back with a second request; if that one is refused: unknown | 2 | Written |
| E-7.9 | Storage full; a reward's household items refused for no room | The "full" animation; into the backpack, else they stay on the requester's copy only | 2 | Written |
| E-7.10 | A pick-up or another household change outside the handled paths | Stays on that client only | 2 | Gap (page 16, Not done) |
| | **Gifts** | | | |
| E-7.11 | Receiver's backpack full, giving more than held, an inventory message crossing the gift from either side | Refused; the host's record put right | 1 | Seen (G-16) |
| E-7.12 | The giver leaves 27 ms after asking | The host decides; the giver's offline copy has its item back | 1 | Seen (G-21) |
| E-7.13 | The receiver left or is still joining; a timeout and then a late result; the host's copy of the receiver's backpack behind (item forced in over capacity) | Items back quietly; put back and taken again; the item not lost | 2 | Written |
| E-7.14 | A gift between two clients | As between host and client | 2 | Written. `3P` |
| | **Gardening** | | | |
| E-7.15 | Two players harvest one plant | One gets it; the other is told. Now the refusal is only logged | 3 | Written; not seen (G-17) |
| E-7.16 | The backpack fills before a harvest's grant | No produce lost | 2 | Unknown |
| E-7.17 | A refused planting; a late answer (seed and plant both); leaving with it unanswered (no seed back) | The seed goes back to the bag | 2 | Written (refusal); Gap (late, leaving) |
| E-7.18 | Watering refused | The can keeps its water. Now it is spent either way | 3 | Written |
| E-7.19 | A bed's day when its authority leaves before announcing it | The next authority runs it (as forage does) | 2 | Unknown: no catch-up found |
| | **Decorating** | | | |
| E-7.20 | Same-moment take, both moving one item, a stash of an item another holds | The host's order stands | 2 | Seen (G-18) |
| E-7.21 | A leave, a crash or the host's save with an item in hand | Back to its store within a second; a save writes it into its store | 1 | Seen (G-18, G-20, A-18c) |
| E-7.22 | Two different items placed on one spot | The second is refused. Now placement is not checked again by the authority and both stand | 3 | Gap (page 16, Not done) |
| E-7.23 | A refused placement or stash; a granted take the player can no longer hold | Back to the last decided place, else to storage; handed back | 2 | Written |
| | **Styling** | | | |
| E-7.24 | Two styles on one surface 8 ms, 0.3 s and 1 s apart | Both games end in the host's order | 3 | Seen (A-12) |
| E-7.25 | A refusal or no answer | The requester's surfaces go back | 3 | Written |
| | **Shops** | | | |
| E-7.26 | Both buy the last item; an item in the host's open transaction | One gets it; the other keeps their coins | 1 | Seen (A-04) |
| E-7.27 | The host's restock lands while a client is in the shop or a purchase is out | Refused as gone | 2 | Written |
| E-7.28 | The buyer leaves before the answer | Items and coins are settled in the record | 1 | Written |
| E-7.29 | The buyer's inventory is full at the grant (taken over capacity); fewer coins than the price at the grant (takes what is left: the host never checks coins) | Refused, or settled exactly | 2 | Written |
| | **Cooking** | | | |
| E-7.30 | Both use the kitchen; the last ingredient against a storage move | One cook; the other's slot items put back | 2 | Seen (A-06) |
| E-7.31 | The cook leaves or crashes | The kitchen is free within 1 s of the transport noticing (10 s on Direct) | 2 | Seen for a clean leave (A-06); a crash, and its news to a third player, not seen |
| E-7.32 | The cook leaves after the host took its pantry ingredients | They go back to the pantry. From the code: nothing returns them | 1 | Gap |
| E-7.33 | A commit unanswered (undo and cancel wait up to 10 s); a finished meal refused by a full pantry | The player is never locked in; the meal goes to the backpack | 2 | Written |
| E-7.34 | Seasoning from the pantry | Never seen in game; its late answer and refused give-back are not handled | 2 | Gap |
| | **Fishing** | | | |
| E-7.35 | Both cast at one shadow; both fish at once | One holds it; each gets a shadow of their own | 2 | Seen (A-07) |
| E-7.36 | A claim refused after the fish is hooked (the claim is optimistic) | One fish. Now two players can land one shadow's fish | 2 | Written; not seen |
| E-7.37 | The holder leaves or crashes; a retire or release refused after the authority changed | The shadow is free; a landed shadow is retired | 3 | Written; Gap (the refused retire) |
| | **Shared meals and invitations** | | | |
| E-7.38 | The meal's runner leaves or crashes | The meal ends, guests return, it stays planned | 2 | Seen (A-08); the host as runner leaving not seen |
| E-7.39 | Two invitations at once; Start Meal refused for a dish taken meanwhile | One meal; the taken dishes leave the table | 2 | Written |
| E-7.40 | The day ends during a meal | The meal ends cleanly | 2 | Unknown |
| E-7.41 | An invitation that is out of date; an answer that is lost | No question shown; the planner is not left waiting | 3 | Seen 11-30 (A-20); a lost answer Unknown |
| | **Unlocks, village points, friendship** | | | |
| E-7.42 | A client's unlock, points or friendship gets no answer | Tried again. Now it holds on that game only until its next load, logged only | 2 | Written |
| E-7.43 | Two games unlock one key or earn points in the same moment | Counted once; whether a doubled unlock makes its household items twice is not known | 2 | Unknown |
| | **Letters** | | | |
| E-7.44 | A player's letter with no answer; the sender leaves before the answer | Its items are given back with a toast. A sender who left gets neither | 1 | Written; Gap (the leaver) |
| E-7.45 | A tale's letter copy held for a joiner, laid over a late inventory message, or refused (log only) | Every player gets the letter once | 2 | Written |

## 8. Inventories, items and mail

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-8.1 | An inventory message racing a storage move, gift or purchase | The host lays its own decision over it | 1 | Seen (G-15, G-16, A-04, soak) |
| E-8.2 | An inventory message over 4 MB | Sent in parts. Now it is not sent, only logged, and the save's collection still hears "sent" | 2 | Written; a new player's first is 11 KB |
| E-8.3 | A record names an item the host's item table lacks | Left out and counted; the item is gone without a word | 1 | Written; the count was 0 in every run |
| E-8.4 | A letter claimed, then a drop before the message | Mail and items travel together, so the record keeps the letter unclaimed | 2 | Written |
| E-8.5 | Mail for a player who is away | Tale letters into every record; a player's letter kept through a host save and restart | 2 | Seen 11-27 (A-18a), 11-29 (A-19) |
| E-8.6 | A joiner's own mail or progress cannot be put in place | Not sent this session, so the record keeps what it had | 2 | Written |
| E-8.7 | Item IDs: a rejoin keeps its range, no ID twice in a save; items a client made that never reached the host | Clean | 2 | Seen (G-09, 4.11); `multiplayer_item_ids` clean in every run that checked |

## 9. Clock, night and festivals

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-9.1 | The host is in a menu or dialogue at midnight, or sits on its day summary | The others wake to a stopped clock until the host's own night is over, with no limit | 2 | Seen 11-19 (G-19: 86 s late); the missing limit is a Gap |
| E-9.2 | A client reloads the host's world during a night (a drop and rejoin, a resync) | It joins the new day. Was BUG-90: the night plan was cleared only when a night completed, so after a resync in the night's cutscene the client's clock stayed stopped (moved only by the host's corrections) with the old night held (seen 12-01). Now a night whose world is gone is over | 1 | Seen fixed 12-01 (BUG-90): a resync in the night's cutscene, the clock running in the new day, the next night played with the host. A drop and rejoin (the same reload) not run |
| E-9.3 | A client is in a dialogue, shop, kitchen, cutscene or menu when the night starts | Nothing is closed; it goes into the night once free. If it stays busy until the next night, that one replaces it; what its own day steps (mail) then do is not known | 2 | Written; not seen |
| E-9.4 | "Everyone goes to bed" on, and the one player still up is in a menu or dialogue, or away from the keyboard | The night comes at midnight. Was BUG-92: nobody's game ran the clock, it stopped (seen 12-01 at 23:50 for over a minute, the client in a dialogue), and those in bed could only Cancel. Now waiting in bed runs the clock | 1 | Seen fixed 12-01 (BUG-92): the host in bed, the client in a dialogue: the night at 00:00, the client into it when free, both waking on the same morning. Away from the keyboard roaming runs the clock anyway; a client in bed with the host in a menu not run |
| E-9.5 | "Everyone goes to bed": a player drops, leaves or joins while others wait | Counted out, or counted in once joined | 2 | Written; not seen (A-13) |
| E-9.6 | The host changes the rule while someone waits; a client in bed at midnight with the host up | The rule in force decides | 2 | Seen 11-25 (A-13) |
| E-9.7 | A client uses its bed under the host's rule; the host goes to bed with the client's page up; two at one bed; the bed of a client's own home | Refused with the page's words; everyone sleeps | 2 | Seen (G-23, A-13, A-18e) |
| E-9.8 | More players than bedside spots; no free spot; a player far away or in another home (the late bed) | Everyone is placed | 3 | Written. `3P` |
| E-9.9 | Midnight with players far apart, or with one in a cutscene or loading | Each passes out where they stand; the busy one once free | 2 | Seen far apart (G-23, soak); the busy one Written |
| E-9.10 | A client's date changes before the host's | The client ignores older clocks until the host's date has changed | 2 | Seen (G-19: found and fixed) |
| E-9.11 | The day's refreshes (shops, forage, gardens, mail) racing a join or rejoin at the change of day | Each happens once | 2 | Written; not seen |
| E-9.12 | The host stalls (a hitch, a frozen window) | Clients notice the silence. Now their clocks run on the host's last "running" word, unchecked, and are pulled back after, with the day's events if they crossed midnight | 2 | Gap. `Aid` |
| E-9.13 | The host in its pause menu; drift; a client's own change of time | No menu pauses a session; corrected beyond half a game minute; refused | 3 | Seen (G-10) |
| E-9.14 | A very slow host | Everyone's day slows with it | 3 | Seen once by accident (G-19) |
| E-9.15 | A festival with a client busy at its day period or its end; a festival reached in story order | The client follows within seconds | 2 | Written; only the test aid's festival seen (A-10) |

## 10. Villagers

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-10.1 | Two players talk to one villager 1 ms, 10 ms and 1 s apart | One talks; the other gets a greyed Talk and the failed sound | 2 | Seen (A-02, soak); two clients racing each other not seen. `3P` |
| E-10.2 | The talker drops or leaves in a dialogue or after a shop bell | The villager is free within 1 s of the transport noticing | 2 | Written; never seen |
| E-10.3 | The talker goes idle inside a dialogue (away from the keyboard at a shop) | The villager and its shop are held for everyone, with no limit (by design: a dialogue is never closed from outside) | 2 | Gap |
| E-10.4 | A granted talk whose dialogue never starts; a bell with no dialogue | Let go after 8 s; given up after 20 s, no black screen | 2 | Bell seen 11-21 (BUG-72); the 8 s Written |
| E-10.5 | The story starts a dialogue on a client while another player holds that villager | The story waits. Now the client shows its dialogue anyway and two games run the villager | 2 | Written; not seen |
| E-10.6 | A dialogue that gives or takes items across the day's end | The night waits for the dialogue | 2 | Unknown |
| E-10.7 | The host is far from the villager a client talks to | The host loads the ground there and the villager behaves | 2 | Seen (A-02: 138 m); with the host not loading around the others, not seen |
| E-10.8 | The driving game's packets stop | A named villager stands, with no time limit; a background one goes back after 12 s | 3 | Written |
| E-10.9 | Schedules at the change of day with a client whose date changes later | The host's new day takes the villagers out | 3 | Written |
| E-10.10 | A villager in a cutscene on one game only; old villagers after a world reload | Hidden for the watcher only; none left over | 3 | Seen (A-09, BUG-79) |
| E-10.11 | Animals: a chicken fleeing a client, a client greeting one, the herding quest's chickens | As for the host | 3 | Not seen (A-14) |

## 11. The story and cutscenes

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-11.1 | The player who did a step leaves before its part "to the player" is done (a forced dialogue, a reward, a teleport, a cost) | The host takes it over. Was BUG-93: the departed player stayed the actor and every game skipped the part (seen 12-01: Old Noakes' pond dialogue never came to the host). Now the host takes over a forced dialogue or reward placeholder left to a player who left | 1 | Seen fixed 12-01 (BUG-93): the dialogue on the host 1.4 s after the leave. A teleport, a cost, a cutscene component still not taken over (Gap) |
| E-11.2 | A story reward passed to a client that drops before it arrives | Given at the rejoin. Was BUG-94: the host skipped it and the rejoin did not replay it (seen 12-01: three rewards lost). Now owed on the host until the player's game says it gave it, sent again while they are in the room | 1 | Seen fixed 12-01 (BUG-94): a leave 2 s after the step, the three given once at the rejoin. A rejoin after the host restarted loses them (kept in memory only) |
| E-11.3 | A story cutscene with one player busy or idle | The host holds the story until everyone has watched, at most 60 s after the first to finish | 2 | Hold and deferral seen 11-22; the 60 s limit never |
| E-11.4 | A shared cutscene nobody has finished: the 60 s starts only at the first to finish | The story is not held for good | 2 | Written |
| E-11.5 | A player leaves, drops or joins during the hold | A leaver is not counted; a joiner is, up to the limit; whether the joiner's load plays the cutscene is not known | 2 | Written; Unknown (the joiner) |
| E-11.6 | Two players do one step at once; two hand in one quest item | The first is done, the second refused; one item taken | 2 | Written; not seen |
| E-11.7 | A client drops before the answer to its step | The host did the step; the rejoin takes the host's story | 2 | Written; the rejoin with equal stories seen 11-22 |
| E-11.8 | The stories differ | The client takes the host's whole story without a word | 2 | Seen 11-22 (A-01: 4 in the first build, 0 since) |
| E-11.9 | A step that waits for a day, its starter gone | The host does it | 2 | Seen with the starter there 11-24 (BUG-78); gone, not seen |
| E-11.10 | Step counters after a rejoin; two counters on one step; a client's catch, pick or planting counted | The household's total, each action once | 2 | Unknown; the plain counts seen 11-24 |
| E-11.11 | A quest cutscene reached in play (so far only replayed by the test aid); a player's own cutscene as the night starts | As the replays | 2 | Not seen |

## 12. Saving and player records

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-12.1 | A client tries to save (manual, autosave) | Refused; the Lorebook says why | 2 | Seen (G-20, soak) |
| E-12.2 | A client does not answer the save's collection | The save goes on after 5.5 s with what the host last had | 1 | Written; not seen (G-20) |
| E-12.3 | A client or an area's owner leaves during the collection; the host saves while a client is mid-join (it waits the full 5.5 s) | The save is written | 2 | Written |
| E-12.4 | The host saves with an item in another player's hand, while showing another home, or while a client decides its home | Each is written where it belongs | 1 | Seen (G-20, A-18c, A-18e, 4.12) |
| E-12.5 | A home's decider does not answer the save within 5 s | The host keeps its last copy | 2 | Written |
| E-12.6 | A player record throws while being written | It is left out of that file and kept in memory | 1 | Written |
| E-12.7 | The host quits or crashes during the collection or the file's write | The older save is whole | 1 | Unknown (the write is the game's) |
| E-12.8 | A save or a join snapshot while the host is switching homes | It waits for the switch. No check was found | 1 | Unknown |
| E-12.9 | A save from a newer mod loaded by an older one, or one record that cannot be read | The block is kept as read, or the host is told before any save. Seen 12-01 (BUG-97, open): a copy with the block's version raised to 10 read no record; a copy with its second record damaged kept the first and skipped the rest; each time the host's next save wrote only its own record, with no word to the player | 1 | Seen fixed 12-01 (BUG-97): from block version 10 each record has its length; a newer block (11), a damaged old one (9) and a damaged record (10) are each written back byte for byte, the host told; a whole block kept stops hosting (the room left, Host refused), a single record does not (that player starts afresh, the kept bytes saved beside) |
| E-12.10 | A save with an older block | Upgraded with every field | 1 | Versions 5, 6 and 7 seen 11-29 (4.12); 1 to 4 not run on this build; 8 and 9 saved and loaded with the mod on, not through the mod-off and mod-removed rounds |
| E-12.11 | A multiplayer save played offline, with `Active` off, or with the mod removed, then hosted again | The mod's block byte for byte, no item lost | 1 | Seen 11-26 (4.11), 11-29 (4.12) |
| E-12.12 | Someone else hosts a copy of the host's save | The new host plays the old host's inventories and home; the old host joining has a record with no inventory | 1 | Gap |
| E-12.13 | A player changes transport, or loses the settings file | The same player. Now the ID is the Steam ID on Steam and the `Player Id` setting on Direct and Photon, so they are a new player and their record is orphaned | 1 | Gap |
| E-12.14 | A record for someone who never comes back | Kept and written for good (a home is about 80 KB; tale letters are still copied in); nothing removes one | 3 | Gap (by design) |
| E-12.15 | Leave and rejoin; rejoin after the host saves, quits and reloads | As they left, by item ID | 1 | Seen (G-21, G-22) |
| E-12.16 | More than one client at a save | Every record written | 1 | Homes seen with three copies (11-28, 11-29); two inventories collected together not checked. `3P` |

## 13. Homes

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-13.1 | A store move in a home a client decides, then a drop or quit | The item is in one place. Was BUG-95 for a quit: neither half reached the host (seen 12-01). Now a clean quit sends both | 1 | Seen fixed 12-01 for a quit (BUG-95): the Rhubarb in the client's pantry on the host, not in its backpack. A drop still sends nothing: Gap |
| E-13.2 | The decider leaves the room holding an item | The host keeps its last copy, the item where last placed | 2 | Seen 11-29 (A-18c) |
| E-13.3 | The decider leaves the home with a visitor inside; the decider drops instead | Handed to the next player showing it; a request passed on to a gone decider times out after 10 s with the item put back | 2 | The hand-on seen 11-29; the drop Written |
| E-13.4 | Two editors in one home | The decider decides | 2 | A visitor's placement seen 11-29; a same-moment race, a styling change and a store move by a visitor not seen |
| E-13.5 | The owner takes access away while a visitor decorates | The next placement is refused and the item goes back | 2 | Seen 11-29 (A-18d); a styling commit or harvest refused not seen |
| E-13.6 | Visiting or editing the home of a player who is away | Allowed or refused by that owner's setting | 2 | Unknown |
| E-13.7 | The host takes a home over and the decider never answers | The host uses its older copy after 5 s | 2 | The take-over seen (0.8 s); no answer not seen |
| E-13.8 | A switch of homes failing part-way (the interior not unloading in 30 s, after the old home's items are hidden) | The old home is put back. No rollback was found | 1 | Unknown |
| E-13.9 | A client switches homes while the host edits that home; a resync while showing a home; the host's switch while a client holds an item | No stray item; rights kept; refused | 2 | Seen 11-28 |
| E-13.10 | Making a new home with the host's answer slower than 20 s | The client destroys its items though the host may have kept the home | 2 | Written |
| E-13.11 | Bringing a home from a save that is missing, unreadable or from another game build | Told in plain words. Now the raw error text shows as a toast | 3 | Written |
| E-13.12 | The night, kitchens, eggs and meals per home | Each home has its own | 2 | Seen 11-29 (A-18e); the late bed, several clients at one bed, a client deciding the host's home through a night and the coop tile reloading under another home not seen; an offline night with the feed eaten and no egg seen once, not followed up |

## 14. Other players' hobbits, chat and what the player is told

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-14.1 | A player's connection fails | Their hobbit stands still until the room reports them gone | 3 | Seen on Photon (8 to 10 s); how long on Direct and Steam is not known |
| E-14.2 | A reconnect | One hobbit, not two | 2 | Seen 11-22 (4.4) |
| E-14.3 | Leaving mid-emote, mid-cast, in a cooking pose, with a tool in hand | The hobbit and its tool go | 3 | Written |
| E-14.4 | A hobbit where the viewer has no ground loaded | It does not float, fall or show through the scenery | 3 | Unknown |
| E-14.5 | A look arriving late; a wardrobe closed during another player's join | The right look, soon | 3 | Seen 11-21 (BUG-71); the wardrobe case Written |
| E-14.6 | Two players with one name (`!name` sets any) | Told apart. Now tags, chat names and map labels are the same | 3 | Gap |
| E-14.7 | Another player's hobbit setting off what only your own should | Nothing fires | 2 | Seen for the audited parts (G-07); the greeting, chicken and plant triggers, bumping into one, and the backpack's preview camera not looked at |
| E-14.8 | Hobbits when the world unloads | All removed, no errors | 3 | Written; untested |
| E-14.9 | The chat field open when a night, a modal or the session's end comes | It closes and the game takes input again | 2 | Written; Esc seen 11-25 (5.4) |
| E-14.10 | Chat sent very fast | A limit. Now there is none, and the whole history rides in every join snapshot, never trimmed | 2 | Gap |
| E-14.11 | A message from a player who just left; 150 characters; markup | The name kept (or "Someone"); cut at 150; shown as typed | 3 | Written; markup and length seen 11-25 |
| E-14.12 | Chat on a gamepad or a Steam Deck | A button opens it and Steam's keyboard types | 3 | Gap (no button); Steam's keyboard never seen. `Steam` |

## 15. More players, ways to connect and long sessions

| ID | The moment | What should happen | Risk | State |
|---|---|---|---|---|
| E-15.1 | The host, or any player, switches to another window or minimises the game | The session carries on. The game itself runs in the background: with TOTS_Control's `Run In Background` off on both copies, `Application.runInBackground` was still true (the game's build setting; no mod sets it) | 1 | Seen 12-01: a minimised host (60 s) and a minimised client (30 s) kept 59-60 fps, the clocks in step and the host's packets coming every 1-2 s. A real switch of focus not seen: the PC was locked, so no window had focus |
| E-15.2 | Three or more players: two clients seeing and racing each other, a leaver's kitchen told to a third, the Players tab above six | As with two | 2 | Homes seen with three to five copies on Direct; nearly every other feature lists "more than one client" as not seen. `3P` |
| E-15.3 | Any Steam client: a join, an invite, a drop and recovery, a save | As on Direct | 1 | Never run (1.13, 5.11). `Steam` |
| E-15.4 | A Steam Deck | Menus, Steam's keyboard, a join to a PC's world | 2 | Never run (6.8). `Steam` |
| E-15.5 | Direct between two machines: a real LAN, a forwarded port (there is no NAT punch-through) | The README's steps work | 2 | Never run (6.5) |
| E-15.6 | Real distance: delay, loss, a swinging ping | Sections 4 and 6 hold | 1 | Never run. `Aid` |
| E-15.7 | A full room of ten (the `Max Players` limit) | Join time, the host's frames and traffic stay playable | 2 | Never above five copies, or three far bots (G-06) |
| E-15.8 | A long session (three hours, several nights) | Memory, the chat history and each client's item records stay bounded | 2 | The soak ran 40 minutes (11-22) |
| E-15.9 | A laptop that sleeps and wakes, as host or client | A drop like any other (E-2.1, E-3.2) | 2 | Not seen |
| E-15.10 | Players in different Photon regions | Told to use the same region | 3 | Seen 11-23 (5.9 part 3) |
