# 0.1.0
Unreleased prototype.

- New setting `Multiplayer / Transport`: play over Photon (default) or over Steam. The Steam option is untested.
- Leaving a room while in the world now removes the other players' hobbits.
- You are now the same player every time you join (Photon): a `Multiplayer / Player Id` is made for your install the first time you start the game. Don't copy it to another install. A player who leaves and joins the same room again is no longer ignored by the host.
- For mod development: with the TOTS_Control dev tool installed, an AI agent can read the multiplayer status, host, join and leave rooms, change the room and player names, and add or remove test bots. Without it nothing changes.
