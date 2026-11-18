# 0.1.0
Unreleased prototype.

- New setting `Multiplayer / Transport`: play over Photon (default) or over Steam. The Steam option is untested.
- Leaving a room while in the world now removes the other players' hobbits.
- You are now the same player every time you join (Photon): a `Multiplayer / Player Id` is made for your install the first time you start the game. Don't copy it to another install. A player who leaves and joins the same room again is no longer ignored by the host.
- The host's world now travels compressed and in small pieces: a large save arrives in about a second instead of several, and if part of the world goes missing on the way the join stops (you stay at the main menu and can try again) instead of loading a damaged world. Everyone in a room needs this version.
- Joining is faster and loses nothing: a joining player asks for the host's world at once (it used to wait 5 seconds), and chat sent while they load arrives, in order, once their world is up.
- For mod development: with the TOTS_Control dev tool installed, an AI agent can read the multiplayer status, host, join and leave rooms, change the room and player names, read and send chat, add or remove test bots, and make the host lose part of the world it sends, to test failed joins. Without it nothing changes.
