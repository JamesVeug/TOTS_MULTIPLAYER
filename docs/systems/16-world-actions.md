# World actions: request, apply, broadcast

**Status:** built in G-13 (2026-11-19) and seen in game with two instances on Photon (`TEST-RUNS.md`, G-13): picking forageables, the first world action. The helper is meant for every later world task (gardening G-17, decorating G-18, storage G-15 where it touches an area). This page is how to use it; the rule it follows is `14-authority-and-areas.md` ("How a player acts on an area it does not own").

## Key files

- `TOTS_Multiplayer/Example/Services/WorldActionService.cs` — the routing: requests, the host's decision where each goes, results, refusals, the owner's freeze. A test bot has `Bot/SimulatedWorldActionService.cs` (decides and applies nothing).
- `TOTS_Multiplayer/WorldAction.cs` — the message (`WorldAction`, `WorldActionKind`, `WorldActionStage`, refusal codes `WorldAction.Reasons`) and the game half each kind supplies (`IWorldActionHandler`).
- `TOTS_Multiplayer/Example/NetworkEvents/WorldActionNetworkEvent.cs` — the three packets.
- `TOTS_Multiplayer/ForagingActions.cs` (`ForagePickHandler`) and `Patches/ForageableItem_Patches.cs` — foraging, the first user.
- `TOTS_Multiplayer/ControlTools.WorldActions.cs` — the status's `worldActions` and `multiplayer_test_pick`.

## The round

Every change to an area is decided by that area's authority (`14-authority-and-areas.md`: the host for every area no client owns; the owner in the fallback).

```
the authority's own player             any other player
  game code runs as always               Use → patch → WorldActionService.Request
  patch → WorldActionService.Announce      (nothing changes here)      │
        │                                                               ▼  WorldActionRequest
        │                                                         the host routes it:
        │                                     owns it? ─ a client ─► WorldActionRequest to the owner
        │                                     live here? ─ yes ────► decide here
        │                                     loading / not granted yet ─► hold (8 s at most)
        ▼                                                               │
  WorldActionResult (Host-sequenced) ◄── handler.Validate + Apply ◄─────┘   or WorldActionRefused
        │                                                                     back to the requester
        ▼
  every game: handler.ApplyResult (the world half, idempotent)
  the requester first: handler.Grant (its own half: the picked item)
```

- **Packets** (`PacketCodes`, entries in `Plugin.cs`):
  - `WorldActionRequest` (70), unsequenced: requester → host, host → owner.
  - `WorldActionResult` (71), **Host-sequenced**: the host stamps and sends it to everyone (an owner's goes to the host first, which applies it to its own copy and passes it on). A joiner parks results with the rest of its packets and replays those its snapshot lacks once its world has loaded (`06-network-services.md`, Join handshake).
  - `WorldActionRefused` (72), unsequenced: back to the requester, always through the host. An owner that no longer decides the area answers `notAuthority`; the host then routes the request again (at most `MaxHops`, 6 times).
- **First wins**: the authority decides requests in the order they reach it, with the game's live objects; a later request for the same thing fails `Validate`. The authority's own player acts at once, so in a true tie the authority wins (seen: both games picking within 1 ms, the host won; B firing 0.3 s earlier, B won).
- **No prediction**: a player who asks changes nothing until the answer (over Photon US East: 0.46-0.50 s). The game's own animation for the action plays at once.
- **Time limits**: a requester counts a request as refused (`noAnswer`) after `RequestTimeoutSeconds` (10 s); the host holds a request at most `RouteWaitSeconds` (8 s) while nobody can decide it (its own load of the area under way, or a client's claim not granted yet), then refuses it (`noAuthority`).
- **The owner's freeze** (the handoff "the host arrives in an area another player owns"): when the host loads an area a client owns, it asks the owner for a last snapshot (`AreaStateService.TakeOverReason`). From that moment the owner does not decide the area any more (`WorldActionService.FreezeForTakeOver`): its own player's actions there go through the host like anyone's, and the host holds them until its own load has read that snapshot. A later area table that names the game as owner again lifts the freeze. Actions the owner did before it got the request are in the snapshot, and their results reach the host too (applied twice, harmlessly).
- **Outside a shared world** (offline, alone in a room, not yet synced) nothing is sent and the game acts as always: `WorldActionService.InSharedWorld` is false and `IsAuthorityFor` is true.

## Adding a world action (G-14 onwards)

1. Add a `WorldActionKind` value.
2. Write an `IWorldActionHandler` (see `ForagePickHandler`):
   - `Validate(action, out reasonCode)` — on the authority, against its live objects. Return null to go ahead, or a text and a code from `WorldAction.Reasons` (`gone`, `notReady`, `noRoom`, ...).
   - `Apply(request)` — on the authority: the **world half** only, with the game's own code; return what the others need to repeat it (`WorldAction.Data`, the handler's own format).
   - `ApplyResult(result)` — on every game that gets a result, the authority included: repeat the world half if this game has the target and has not done it. Must be safe to run twice and on a game that does not have the area loaded (the host applies owners' results to its item records).
   - `Grant(result, context)` — on the requester only, before `ApplyResult`: its own half (an item into its inventory). Prefer running the game's own method for the action (set a flag so the patch lets it through), with a fallback for when the target is no longer shown.
   - `OnRefused(refusal, context)` — on the requester: show it the way the game shows a failed action.
3. Register it once at start: `WorldActionService.RegisterHandler(new MyHandler())` in `Plugin.Awake`.
4. Patch the game method the action runs through (`Patches/<GameType>_Patches.cs`):
   - not `InSharedWorld`, or the object is in no streamed area (`WorldActionService.TryGetArea`) → let it run;
   - `IsAuthorityFor(area)` → let it run, and in a postfix `Announce` it if it happened;
   - otherwise `Request(kind, area, name, target, data, context)` and skip the original. `context` is any object the handler needs later (what the player saw when it asked).
5. Add a line to the status (`ControlTools.WorldActions.cs`) and a check to the backlog task.

An action that also touches global state (shared storage, a player's money) runs on the area's authority; when that is an owner it first needs the host's half (`14-authority-and-areas.md`, "Who decides what"). The helper does not do that two-step yet: G-15 / G-18 add it.

## Foraging (G-13)

`ForageableItem.Interact` is what the game's Use runs once its `InteractableItem` has allowed the pick (tool and room checked). In a shared world:

- **The authority** (host, or the owner) picks with the game's code; the postfix announces it with `[destroyed: bool]` (a plant is destroyed; a bush is set not harvestable).
- **Anyone else** asks (`ForagePickHandler.RequestPick`): skipped when the plant is not harvestable or a request for it is out, and left to the game when the item would not fit (the game refuses that itself). The authority checks the plant is there, harvestable and shown, destroys it (invoking `OnInteractSuccessful` first, which empties a beehive's art) or empties the bush, and broadcasts. The requester's `Grant` runs the game's own `Interact` for its player: the item goes to its backpack (made in its own ID range, G-09) with the "item gained" prompt, foraging club XP and the game's `ForageablePicked` event (quests that count picks). If the plant is no longer shown there, the item is made from what the pick saw.
- **A refusal** plays the game's failed-pick sound (`InteractableItem.m_HandsFailureInteractSound`, which the game wires but never reaches in practice) and, for `noRoom`, its "backpack full" prompt. The game has no words for "someone else picked it first": in the base game a plant that vanishes as you press Use just does nothing. Whether a forageable has that sound was not seen yet (the line is logged since after the run).
- **The harness** (TOTS_Control's `gather`) records a Use that added nothing although the item would fit as `pending`, and waits up to 12 s for the pick, the plant to go (someone else got it: skipped), or the backpack-full prompt.

## Not done

- **Pick-ups** (`CollectibleInteractionHandler.Interact`: an item lying in the world put into an inventory) are not world actions yet: on a replica they stay local, as picks did before G-13.
- **A replica's spawner refresh**: a forage spawner refreshes on its own game when the date changes (`ItemSpawnerLocation.OnDateChanged`). Since G-10 a client's clock jumps to the host's morning after the host's night, so each client would refresh its loaded spawners with its own random draws (G-19 must stop that on replicas and send the authority's refresh).
- **A request held during the host's own load** was not seen: in the take-over run the host's load had finished before B's request arrived (0.4 s after the freeze).
- **A request passed on to an owner** was not seen: with two players the owner's own picks are its own (announced), and the host's player stands only in areas the host decides. It needs a third player, as does an owner that is not the requester. Not run on the Steam transport either.
