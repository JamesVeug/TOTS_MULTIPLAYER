# Photon licence check (backlog 6.4)

Checked 2026-11-26 by Claude, from Exit Games' published terms. **Not legal advice.**

**Decided by the user, 2026-11-26:** options 3 and 4 below (Steam is the default transport, and the direct layer, 6.5, is built: done the same day, `systems/02-transport-layer.md`, Direct), and Photon is kept for testing (two copies on one machine, the test bot). Photon is still in the build and in the package as the testing choice, so a public release that ships it still carries the risk below: before one, either ask Exit Games (option 1) or leave Photon out of the package (option 2).

**Decided by the user, 2026-12-10:** Photon ships in the release package, as the testing choice of Transport, without Exit Games' answer. Both repositories were already public by then (`TOTS_MULTIPLAYER` since 2026-11-28, its history holding the SDK until `b24b5f9`; `UnityRealtimeNetworkService` since 2026-11-29, with the SDK under `Photon/`). `THIRD-PARTY-NOTICES.txt` names Exit Games as the DLLs' maker and points to Photon's terms.

## What the mod uses and ships

- `UnityRealtimeNetworkService/Photon/` (the shared submodule since 2026-12-09; this repository's own `Photon/` until then): the Photon Realtime C# client source (`PhotonRealtime/Code`, Exit Games copyright headers, "Loadbalancing Framework for Photon") and the prebuilt client library `Photon3Unity3D.dll` (Photon C# Client Library 4.1.8.14, March 2025). No licence file came with them. The source is unchanged since it was imported (`git log -- Photon` here, then in the submodule: only the import commits; the submodule left out the SDK's editor scripts, demos and WebGL sockets). **Both this repository and the submodule's (github.com/JamesVeug/UnityRealtimeNetworkService) were public on GitHub on 2026-12-09, with this source in them** (here in the history, there in the tree).
- The release package (`Deploy`, `Multiplayer-<version>.zip`) ships `Photon.dll` (that source, compiled) and `Photon3Unity3D.dll` to every player.
- `Configs.DefaultPhotonAppId`: one Photon Cloud App ID built into the mod, so every player of the mod uses the same Photon app and its allowance. `Photon` / `App Id` lets a group use its own.

## What the terms say

Read: the current **Photon License Terms** (`photonengine.com/terms/licenseterms`; no date on the page, the previous version is marked "Legacy – until 31 January 2026", so the current text has applied since about February 2026) and the legacy text for comparison. The dashboard's copy (`dashboard.photonengine.com/terms`) was behind a bot check and was not read. No separate SDK licence is linked from either.

| Question | Current terms | Reading |
|---|---|---|
| Ship the client DLLs to players in the mod's download | 7.1 grants a licence "to install and use the SDK" with the Software, without sublicense rights (10.1); 10.2 (v) allows "a limited number of copies of SDKs as necessary" for use with an Application | **No express right** to redistribute the DLLs publicly. Whether a fan mod is the customer's "Application" (1.0: an application of the customer used by many CCUs) is unclear. The legacy terms had a separate "Redistribution License" (1.3 (c)) for SDK binaries in a customer application; the current text has none |
| Publish the SDK source (a public repository) | 10.2 (ii) no distributing or sublicensing; 10.2 (iv) no modifications or derivative works of a Photon Service, which includes any SDK; 17.0 the Photon Services are confidential information | **Not licensed.** Keep the SDK source out of any public repository |
| Change the SDK source | 10.2 (iv), above | Not licensed. The project's rule already is not to edit the SDK (`CLAUDE.md`), and it has not been edited |
| Use the SDK with servers other than Photon's | 7.1: the SDK only for use of a Software (Photon Cloud or Server) with an Application | Only with Photon. Irrelevant today (the mod only talks to Photon Cloud) |
| A free plan in a public mod | 6.0: "Trial Software" only for internal, non-commercial development, never in an application made available to end users; **10.2 (xi): no use of a Trial Software "with or for a Mod"**; 1.0 defines a Mod as a variant or modification of a software application, which this mod is | **The biggest risk.** The text does not say whether Photon Cloud's free plan is "Trial Software". If it is, the built-in App ID on a free plan cannot serve a public mod at all |
| Who is bound; the App ID | The customer is whoever registered the Photon account (9.1), responsible for its users and its application's end users (9.3, 10.2); each application gets its own App ID (7.2) | The built-in App ID's account holder answers for every player of the mod. The terms give no CCU or traffic numbers for a plan (2.1, 3.1: per plan, see the dashboard) |

## Options for the user

1. **Ask Exit Games in writing** (their developer contact) whether a free, unofficial mod may ship `Photon3Unity3D.dll` and the compiled Realtime library and use a free or paid Photon Cloud plan, and whether the free plan is "Trial Software"; take a redistribution licence or a paid plan if that is what they say. Cheapest if the answer is yes; it keeps everything that has been seen working.
2. **Make Photon optional and not shipped:** the release package leaves out `Photon.dll` and `Photon3Unity3D.dll`, and Photon is used only by players who supply their own SDK and App ID. Hard for the players 6.6's README is written for.
3. **Steam as the default** (1.13): the Steam layer uses `Facepunch.Steamworks`, which the game itself ships, so the mod ships no third-party network library and needs no service account. Never run yet; needs two Steam accounts on two machines; a Steam room cannot hold a test bot.
4. **6.5, a direct connection layer** with a permissively licensed library (LiteNetLib is MIT): no service, no account, no quota; joining over the internet needs a forwarded port or a rendezvous server.

Whatever is chosen, before the repository is made public: keep the SDK source (`UnityRealtimeNetworkService/Photon/`, and this repository's history) out of it (as `Decompiled/` is), and make the build find the Photon SDK from a download the developer makes, as it finds the game.

## Not checked

- Photon's price list and the dashboard's plan limits (CCU, messages, traffic) for the built-in app.
- Who holds the account behind the built-in App ID, and on which plan.
- `websocket-sharp.dll` and Photon's WebSocket glue were in this repository's old `Photon/PhotonLibs/WebSocket/` (the glue compiled into `Photon.dll`); the submodule's copy leaves them out.
- The mod's own `LICENSE` (MIT, in the user's name since 2026-12-09) covers the mod's code, not Photon's.
