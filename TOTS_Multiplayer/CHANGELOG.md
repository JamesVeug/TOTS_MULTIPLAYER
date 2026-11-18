# 0.1.0
Unreleased prototype.

- New setting `Multiplayer / Transport`: play over Photon (default) or over Steam. The Steam option is untested.
- You now see the other players walk around: each player's hobbit goes where they go, about a third of a second behind, and appears at once where they teleport to. Everyone in a room needs this version.
- The other players' hobbits now look like their own hobbits, and show the player's name above them. When you join someone else's game you look like the hobbit of one of your own saves (new setting `Multiplayer / Appearance Save`; empty means the save Continue would load), instead of like the host's hobbit. Everyone in a room needs this version.
- The other players' hobbits now animate: they walk, skip, hold their tools (the watering can shows in their hands, and pours), and bend to pick things. Everyone in a room needs this version.
- Another player's hobbit no longer affects your game as if it were you: walking into a place no longer shows you the place's name or unlocks it on your map, and no longer changes your camera, music, sound or the grass around you. Villagers near another player's hobbit no longer chatter in your game, and when another player leaves, the host's own hobbit keeps its lines in quests (they could go missing until the next load).
- Fixed: a joined player's game could log an error as it quit.
- Fixed: the first visit to a wardrobe in a multiplayer game took your hobbit's clothes and hair off.
- Leaving a room while in the world now removes the other players' hobbits.
- The host's game now loads the world around every player, so it has every place a player is in; a joined player's game no longer loads the world around the others. Fixed: when a player left far from the host, the world around the place they left stayed loaded on the host until the next load.
- You are now the same player every time you join (Photon): a `Multiplayer / Player Id` is made for your install the first time you start the game. Don't copy it to another install. A player who leaves and joins the same room again is no longer ignored by the host.
- The host's world now travels compressed and in small pieces: a large save arrives in about a second instead of several, and if part of the world goes missing on the way the join stops (you stay at the main menu and can try again) instead of loading a damaged world. Everyone in a room needs this version.
- Joining is faster and loses nothing: a joining player asks for the host's world at once (it used to wait 5 seconds), and chat sent while they load arrives, in order, once their world is up.
- Joining a room that nobody is hosting now fails in a fraction of a second instead of about 5 seconds, and the room's player count is right after others join.
- Fixed: after leaving a room while in the world, the game's weather could break (errors every frame) until the next load, and could centre on the other player's hobbit.
- For mod development: with the TOTS_Control dev tool installed, an AI agent can read the multiplayer status, host, join and leave rooms, change the room and player names, read and send chat, add, walk or remove test bots, make the host lose part of the world it sends, to test failed joins, look inside the other players' hobbits, see which barks and "player is here" triggers fired, read memory and frame timing, and send a villager walking past a hobbit. Without it nothing changes.
