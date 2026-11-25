# Tales of the Shire Multiplayer

An unofficial mod that adds online multiplayer to Tales of the Shire.

**This is an early, unfinished prototype. It may not work, and it changes how saves are loaded and written. Back up your saves before using it.**

## Requirements

- [BepInEx 5](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.21) (5.4.21)
- The [ModdingTools mod](https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/3/)

## Install

Extract the zip into the game folder (the one with `TotS.exe` in it), so that `BepInEx/plugins/Multiplayer/Multiplayer.dll` exists.

## Playing together

This is how it is meant to work:

1. Everyone uses the same **Transport** and, on Photon, the same region (the Multiplayer menu's **Change region**, which shows each region's ping). The room name is the invitation: anyone who has it can join, unless the host also sets a **Room Password**, which every player who joins must then type too. A host who ticks **List my room publicly** shows up in everyone's list of open rooms instead. A host who ticks **Everyone goes to bed to end the day** waits for every player to go to bed before the day ends, instead of ending it for everyone with their own bed.
2. The host presses **Host Game** on the main menu, checks the room name (and password), and picks **New Game**, **Continue** or **Load Game** there. A save opens the room as it loads; a new game once its opening (the first cutscenes and making your hobbit) is over. The host is told on screen when the room is open. The main menu's own Continue, New Game and Load Game play offline, as without the mod.
3. Everyone else presses **Multiplayer** on the main menu, types the room name (or picks the room from **Open rooms**) and presses **Join**, and is sent the host's world.

In the world, the pause menu's book has a **Players** tab (after Game Options) while you are in a game together: the room name to give your friends, who is playing and their ping. The host can **Remove** a player there (their game carries on on its own); **Remove and block** also keeps them out until the host hosts again.

If the mod cannot reach its servers, your save still loads and you play offline.

### Photon or Steam

**Transport** picks the network the mod uses. Change it in the Mods tab of the game's settings and restart the game.

- **Photon** (default): uses Photon's servers.
- **Steam**: uses Steam lobbies and Steam's relay network. The game must be started through Steam and every player needs their own Steam account. This one has not been tested yet.

## Settings

In the Mods tab of the game's settings screen (in the main menu, or the pause menu's Settings), under Multiplayer, in this order; or in `BepInEx/config/TOTS.Multiplayer.cfg`, where each has a longer description. The Mods tab shows each setting by its name alone (the part after the slash below).

| Setting | What it does |
|---|---|
| Multiplayer / Active | Turn the mod off: the game then plays as it does without it (what your saves keep of the other players stays in them). Needs a restart |
| Photon / Player Name | Your name in the room (the player list, the logs). The name over your hobbit is your hobbit's own name. Also the Multiplayer menu's Your name |
| Photon / Room Name | The room you host and the room you join. Generated for you; share it with the people you want to play with. Also the Multiplayer menu's Room name |
| Photon / Room Password | Optional. When you host, everyone who joins must type this password; when you join, the host's password. Empty means none. Kept in plain text in the settings file, so do not reuse a real password |
| Photon / Public Room | On: the room you host is listed in the Multiplayer menu's Open rooms. Off (default): only players who know the room name can find it |
| Photon / Region | Photon only: server region. Everyone in a session needs the same one. The Multiplayer menu's Change region shows each one's ping; a change applies at once when you are not in a room (it was called Fixed Region; your choice is kept) |
| Photon / Max Players | The most players the room you host takes, you included: 2 to 10. Applies to the next room you host |
| Photon / Everyone Goes To Bed | Off (default): in the world you host, your bed ends the day for everyone, and the others sleep beside it. On: the day ends when every player has gone to bed, each in a bed of their own; whoever is in bed first waits, and the others are told. Changes at once, and the host's applies to everyone |
| Multiplayer / Chat Key | The key that opens the chat (Enter by default; keyboard only). Type your message, Enter sends it, Esc cancels; your hobbit stands still while you type. Messages show in the bottom-left corner, and in a speech bubble over the sender's hobbit when you are close by. Changes at once |
| Multiplayer / Network Metre | The small panel in the top-right corner. Every choice shows your ping (how many milliseconds a message takes to the server and back; lower is better). Off: the ping only. On (default): the ping, the room and its players, or that you are offline, and who the host is. Full: every player with their ping, for finding out what is wrong. Changes at once |
| Multiplayer / Appearance Save | Which of your saves your hobbit looks like the first time you join someone else's world (its name in the save list); empty means the save Continue would load. The wardrobe then opens so you can change your look |
| Multiplayer / Transport | Photon or Steam. Everyone in a session needs the same one. Needs a restart |
| Photon / App Id | Photon only, advanced: use your own Photon app instead of the shared one. Needs a restart |
| Multiplayer / Player Id | Photon only: who you are to the worlds you join. Made for you on first start; leave it alone, and never copy it to another install |
| Debug / Trace Logging, Spawn Test Bot, Host Streams For Remote Hobbits | For mod development; leave them as they are |

## Known limitations

- Shared so far: the other players' hobbits (movement, looks, name tags), the host's clock and weather, foraging, the pantry and the other household stores, gifts between backpacks, the garden, decorating, the home's styling (walls, floors and the other parts), the shops, cooking (one cook at a time in the kitchen, with the pantry shared), fishing (the same fish in the water for everyone, each fish caught by one player only), mail (each player reads their own letters at the shared mailbox, and furniture from a letter goes into the shared storage), unlocks (what one player unlocks is unlocked for everyone), clubs and tutorials (each player's own: their club XP, levels and missions, and the tutorials they have seen, kept for them by the host's game), friendship (each player's own with each villager, with the rewards a villager keeps for them, kept by the host's game; the village's "Become a Local" points shared by everyone), the night (the host's bed ends the day for everyone: the other players are brought beside the bed and sleep with the host, and a joined player's own bed says that the host ends the day; or, if the host chooses, everyone goes to bed: the day ends when every player is in bed, and the others are told when someone is waiting; at midnight everyone still up falls asleep where they stand; everyone wakes on the same morning), the villagers (everyone sees them where the host's game has them, at their work and on their way; the one you talk to stops and turns to you on every game, and only one player at a time can talk to a villager), shared meals (one meal planned for the household at a time, by anyone; the player who rings the bell hosts it, the others see the guests at the table and the dishes, and everyone standing at the table when the meal starts gets the guests' friendship), cutscenes (each player watches their own while the others carry on; the name over a watching player's hobbit says "watching a cutscene", and a cutscene no longer stops the villagers or changes the time of day for anyone else), the story (one tale for everyone, the host's: a step any player does counts for everyone, the story's cutscenes play for everyone together, the items a tale asks for, such as a lost package, are in everyone's quest pocket, so any player can deliver them, and a tale's "catch three fish" counts everyone's fish), the cookbook and fish journal (each player's own, kept by the host's game), festivals (the host's festival is everyone's), the background villagers and animals (the same ones for everyone, around every player), and saving (only the host's game saves, with every player's things in it). A player who leaves and joins the same world again comes back where they were with what they had.
- Not shared yet: what a quest makes a villager do shows only as the host's game has it. Another player's fishing line and float are not shown. Each player's game does these on its own.
- If the host quits, everyone else is left playing on their own in the world they had; join again once the host has loaded their save.
- Tested with two players over Photon only. The Steam transport has not been tested.
- Most problems are told on screen (a join that fails, the host leaving, a lost connection); the details are in `BepInEx/LogOutput.log`.
