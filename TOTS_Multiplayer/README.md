# Tales of the Shire Multiplayer

Play Tales of the Shire with your friends, in one shared Shire, over the internet.

This is a free, unofficial **mod**: an add-on, made by fans, that changes how the game works. It is not made or supported by the game's makers. It is also **unfinished**: most of the game works together already, but you may meet things that look wrong or don't work, and it has mostly been tried with two players at a time. Please back up your saves before you start: the setup steps show you how.

**Contents**

1. [Before you start](#1-before-you-start)
2. [Setting it up on Windows](#2-setting-it-up-on-windows)
3. [Setting it up on a Steam Deck](#3-setting-it-up-on-a-steam-deck)
4. [Your settings](#4-your-settings)
5. [Playing together](#5-playing-together)
6. [What you can do together](#6-what-you-can-do-together)
7. [Known problems](#7-known-problems)
8. [What is coming](#8-what-is-coming)
9. [Help](#9-help)

A few words this guide uses:

- **Host**: the player whose world everyone plays in. The host's save is the shared world.
- **Joining**: going into the host's world from your own game.
- **Room name**: a name the host makes up and tells their friends, like a password for the game. Anyone who knows it can join.
- **Game folder**: the folder where Steam installed the game.

---

## 1. Before you start

- **Everyone needs their own copy of Tales of the Shire on Steam**, on a Windows PC or a Steam Deck, and their own Steam account. A Steam Deck and a PC can play together. The mod plays together through Steam, so there is nothing else to sign up for.
- **Everyone needs the same version of everything**: the game, this mod and every other mod. The game refuses to let someone join when anything differs. Steam keeps the game up to date by itself, so in practice: everyone installs the same download of this mod, and nobody has an extra mod the others don't have.
- **A way to tell each other the room name** (a message, a call), unless you invite each other through Steam.
- **An internet connection.** You don't need to change anything on your router.

Then follow the steps for your machine: [Windows](#2-setting-it-up-on-windows) or [Steam Deck](#3-setting-it-up-on-a-steam-deck). Each player sets up their own game.

---

## 2. Setting it up on Windows

This takes about 15 minutes. You back up your saves, then download three things and copy each one into the game folder:

1. **BepInEx**: a free tool that lets the game load mods.
2. **ModdingTools**: another mod, which this mod needs. It adds a **Mods** tab to the game's settings.
3. **This mod.**

### Step 1: Back up your saves

This mod changes how the game loads and saves. Make a copy of your saves now, so that whatever happens you can get them back.

1. Quit the game if it is running.
2. On your keyboard, hold the **Windows key** and press **R**. A small box called **Run** opens in the corner of the screen.
3. Copy this line, paste it into the box and press **Enter**:

   ```
   %USERPROFILE%\AppData\LocalLow\WetaWorkshop\TotS
   ```

   A folder opens. It has a folder called **Saves** in it.
4. Right-click **Saves** and choose **Copy**.
5. Open your **Desktop**, right-click an empty space and choose **Paste**.
6. Right-click the copy, choose **Rename**, and call it `Tales of the Shire saves backup`.

To put your saves back later, see [I want my old saves back](#9-help).

### Step 2: Download the three files

1. **BepInEx Pack for Tales of the Shire**: <https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/6>
2. **ModdingTools**: <https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/3>
3. **This mod**: from the page where you found this guide.

The first two are on **Nexus Mods**, a website for game mods. It asks you to make a free account before you can download. On each mod's page, open the **Files** tab, press **Manual download**, then **Slow download** (it is free; it only means a short wait).

Each download is a file ending in **.zip**, saved in your **Downloads** folder.

### Step 3: Open your game folder

1. Open **Steam** and go to your **Library**.
2. Right-click **Tales of the Shire**, choose **Manage**, then **Browse local files**.
3. A folder opens. You should see a file called **TotS** (or **TotS.exe**) and a folder called **TotS_Data**. This is your **game folder**. Keep this window open.

### Step 4: Install BepInEx

1. Open your **Downloads** folder and double-click the BepInEx download (the .zip file). Windows shows what is inside it.
2. Select everything inside: press **Ctrl** and **A** together. Copy it: **Ctrl** and **C**.
3. Click into your game folder window and paste: **Ctrl** and **V**.
4. **Check:** the game folder now has a folder called **BepInEx**, next to **TotS** and **TotS_Data**.
   If you see one folder with the download's name instead, open it, select everything in it, and move it up into the game folder.

### Step 5: Install ModdingTools

1. Double-click the ModdingTools download, select everything inside, and copy it.
2. Paste it into the game folder. If Windows asks whether to merge or replace folders, say **yes**.
3. **Check:** in the game folder, open **BepInEx**, then **plugins**. There is a folder called **ModdingTools**.

### Step 6: Install this mod

1. Double-click this mod's download, select everything inside, and copy it.
2. Paste it into the game folder. If Windows asks whether to replace files, choose **Replace the files in the destination**.
3. **Check:** in **BepInEx**, then **plugins**, there is now a folder called **Multiplayer** with a file called **Multiplayer.dll** in it.

### Step 7: Start the game and check

Start the game from Steam as usual. The first start with mods takes a little longer.

The main menu now has two new buttons, **Host Game** and **Multiplayer**, and a small box in the top-right corner says **Offline: in no room**. You are ready: go on to [Playing together](#5-playing-together).

![The game's main menu with the mod installed: Continue, New Game, Load Game, then the new Host Game and Multiplayer buttons, Settings and Credits. A small box in the top-right corner reads "Offline: in no room".](images/main-menu.jpg)

**If you don't see the new buttons:**

- **The game's Settings have no Mods tab**: BepInEx or ModdingTools is not in the right place. The **BepInEx** folder must be directly in the game folder, next to **TotS**. If it still doesn't work, delete the **BepInEx** folder from the game folder and do steps 4 to 6 again.
- **There is a Mods tab but no Host Game button**: check step 6. Also open **Settings**, then the **Mods** tab, and make sure **Active** under **Multiplayer** is ticked, then restart the game.
- **The game goes straight into your last save without showing the main menu**: ModdingTools' **Auto Continue Save** setting is on. Untick it in **Settings**, **Mods** (in the ModdingTools part, above Multiplayer).

### Updating or removing the mod on Windows

- **To update** to a new version: do step 6 again with the new download, and choose to replace the files. Everyone you play with needs the same new version.
- **To play without it for a while**: untick **Active** in **Settings**, **Mods**, and restart the game.
- **To remove it**: delete the **Multiplayer** folder from **BepInEx**, then **plugins**. Your saves still load without it, and keep what they hold of your friends in case you come back.

---

## 3. Setting it up on a Steam Deck

This takes about 20 minutes. The Steam Deck runs the Windows version of the game, so it uses the same three downloads:

1. **BepInEx**: a free tool that lets the game load mods.
2. **ModdingTools**: another mod, which this mod needs. It adds a **Mods** tab to the game's settings.
3. **This mod.**

You install them in the Deck's **Desktop Mode**, then add one line to the game's properties in Steam so that it loads mods. Nobody has tried the mod on a Steam Deck yet: please tell us how it goes (see [Reporting a problem](#reporting-a-problem)).

**Getting around Desktop Mode.** A mouse and keyboard plugged into the Deck make this much easier, but the Deck's own controls work too: the **right trackpad** moves the pointer, the **right trigger** (R2) clicks and the **left trigger** (L2) right-clicks. Press the **Steam** button and **X** together to bring up the on-screen keyboard.

### Step 1: Switch to Desktop Mode

Press the **Steam** button, choose **Power**, then **Switch to Desktop**.

### Step 2: Back up your saves

This mod changes how the game loads and saves. Make a copy of your saves now, so that whatever happens you can get them back.

1. Open the **Dolphin** file manager (the folder icon on the taskbar at the bottom).
2. Click the address bar at the top of the window, type this line, and press **Enter**:

   ```
   ~/.local/share/Steam/steamapps/compatdata/2016460/pfx/drive_c/users/steamuser/AppData/LocalLow/WetaWorkshop/TotS
   ```

   You see a folder called **Saves**.
   If the game is installed on a memory card, the folder is on the card instead: open the card in Dolphin (on the left), then **steamapps**, and go on from **compatdata** in the line above.
3. Right-click **Saves** and choose **Copy**.
4. Click **Home** on the left, right-click an empty space and choose **Paste**.
5. Right-click the copy, choose **Rename**, and call it `Tales of the Shire saves backup`.

To put your saves back later, see [I want my old saves back](#9-help).

### Step 3: Download the three files

1. **BepInEx Pack for Tales of the Shire**: <https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/6>
2. **ModdingTools**: <https://www.nexusmods.com/talesoftheshirealordoftheringsgame/mods/3>
3. **This mod**: from the page where you found this guide.

Open a web browser on the Deck's desktop. (If there is none, open **Discover**, the shopping-bag icon on the taskbar, and install **Firefox** from it.) The first two are on **Nexus Mods**, a website for game mods. It asks you to make a free account before you can download. On each mod's page, open the **Files** tab, press **Manual download**, then **Slow download**.

Each download is a file ending in **.zip**, saved in your **Downloads** folder.

You can also download the three files on a PC and copy them to the Deck with a USB stick.

### Step 4: Open your game folder

1. Open **Steam** on the desktop and go to your **Library**.
2. Right-click **Tales of the Shire**, choose **Manage**, then **Browse local files**.
3. Dolphin opens on the game folder: a folder with **TotS.exe** and **TotS_Data** in it. Keep this window open.

### Step 5: Install BepInEx

1. In Dolphin, open your **Downloads** folder (on the left).
2. Right-click the BepInEx download (the .zip file), choose **Extract**, then **Extract archive to…**.
3. In the window that opens, go to your game folder (the one from step 4). If you see a tick box called **Automatically create subfolders**, untick it. Press **Extract**.
4. **Check:** the game folder now has a folder called **BepInEx**, next to **TotS.exe**.
   If you see one folder with the download's name instead, open it, select everything in it, and move it up into the game folder.

### Step 6: Install ModdingTools

1. Extract the ModdingTools download into the game folder, just as in step 5. If it asks whether to replace files, choose **Overwrite All**.
2. **Check:** in the game folder, open **BepInEx**, then **plugins**. There is a folder called **ModdingTools**.

### Step 7: Install this mod

1. Extract this mod's download into the game folder, just as in step 5. If it asks whether to replace files, choose **Overwrite All**.
2. **Check:** in **BepInEx**, then **plugins**, there is now a folder called **Multiplayer** with a file called **Multiplayer.dll** in it.

### Step 8: Tell Steam to load the mods

1. In Steam, right-click **Tales of the Shire** and choose **Properties**.
2. On the **General** page, find **Launch Options** and type this line into it, exactly as it is:

   ```
   WINEDLLOVERRIDES="winhttp=n,b" %command%
   ```

3. Close the window.

Without this line, the Deck starts the game without any mods.

### Step 9: Go back to Game Mode and check

1. Double-click **Return to Gaming Mode** on the desktop.
2. Start Tales of the Shire.
3. The main menu now has two new buttons, **Host Game** and **Multiplayer**, and a small box in the top-right corner says **Offline: in no room**. You are ready: go on to [Playing together](#5-playing-together).

**If you don't see the new buttons:** check the line in **Launch Options** first (in Game Mode: the game's page, the cog, then **Properties**), then steps 5 to 7. If the game goes straight into your last save without showing the main menu, ModdingTools' **Auto Continue Save** setting is on: untick it in **Settings**, **Mods** (in the ModdingTools part, above Multiplayer).

### Playing on a Steam Deck

- **Typing.** In the **Host Game** and **Multiplayer** menus, move to a box (your name, the room name, the password) and press **A**, or tap the box: Steam's keyboard opens. Type, then press its **Enter** key. **B** cancels it.
- **Chatting.** The chat opens with a keyboard key (the **Chat Key** setting, Enter unless you change it), so give one of the Deck's back buttons that key: while the game is running, press the **Steam** button, choose **Controller Settings**, then **Edit Layout**, then **Back Grips**, pick one (**L4**, **L5**, **R4** or **R5**) and set it to the keyboard's **Enter** key. That button now opens the chat with Steam's keyboard: type your message and press its **Enter** key to send it.
- **Join rather than host** when you can: the host's game runs the villagers, the animals and the story for everyone, which is more work for the Deck. A PC makes a better host.

### Updating or removing the mod on a Steam Deck

- **To update** to a new version: in Desktop Mode, do step 7 again with the new download, choosing **Overwrite All**. Everyone you play with needs the same new version. Steam keeps your **Launch Options** line when the game updates.
- **To play without it for a while**: untick **Active** in **Settings**, **Mods**, and restart the game.
- **To play without any mods**: empty the **Launch Options** line (step 8). Your saves still load, and keep what they hold of your friends in case you come back.

---

## 4. Your settings

Open **Settings** (on the main menu, or from the pause menu while you play) and choose the **Mods** tab, the last one. Scroll down to the part headed **Multiplayer**.

![The game's Settings screen on the Mods tab: a ModdingTools part with its settings, and below it the Multiplayer part with Active (ticked), Player Name and Room Name.](images/settings-mods-tab.jpg)

You can change your name, the room name and the password in the Host Game and Multiplayer menus too, which is easier. Here is what each setting does, from the top:

| Setting | What it does |
|---|---|
| **Active** | Ticked: the mod is on. Unticked: the game plays exactly as it does without the mod. Restart the game after changing it. |
| **Player Name** | Your name in the room, shown in the list of players. (The name over your hobbit is your hobbit's own name.) |
| **Room Name** | The room you host, or the room you join. One is made up for you; you can change it to anything. |
| **Room Password** | Optional. If you host with a password, everyone who joins must type it. Leave it empty for none. It is kept in a plain text file on your computer, so don't use a password you use anywhere else. |
| **Public Room** | Ticked: the room you host shows in everyone's list of open rooms, so anyone can find it. Unticked (the usual): only people who know the room name can find it. |
| **Max Players** | The most players a room you host can have, you included: 2 to 10. |
| **Everyone Goes To Bed** | Unticked (the usual): in a world you host, your bed ends the day for everyone. Ticked: the day ends when every player has gone to bed. See [The day and the night](#the-day-and-the-night). |
| **Everyone May Change New Homes** | Unticked (the usual): in a world you host, a home made from now on can be changed only by the player it belongs to. Ticked: by everyone. It counts for the homes other players make or bring, and for your own home in a world you host for the first time. Each player can change it for their own home at the letterbox. See [What you can do together](#6-what-you-can-do-together), The home. |
| **Chat Key** | The key that opens the chat while you play. Enter, unless you change it. |
| **Network Metre** | The small box in the top-right corner. **On** (the usual) shows the room, who hosts it, and your **ping** once you have joined someone (how long a message takes to reach the host and come back, in thousandths of a second; lower is better). **Off** shows only the ping, **Full** every player's, for finding out what is wrong. |
| **Appearance Save** | The first time you join a friend's world, your hobbit looks like the hobbit in one of your own saves. Empty means the save the main menu's Continue would load; or type the name of a save as the save list shows it. |
| **Transport** | How the games reach each other. **Steam** (the usual): through Steam, nothing to set up. **Direct**: straight to the host's computer, see [Playing without Steam (Direct)](#playing-without-steam-direct). Everyone in a room must pick the same one. Its third choice is for testing the mod. Restart the game after changing it. |
| **Port** | Only for Direct: the number the host's computer listens on, 7777 unless you change it. |
| Everything below Port | For people making the mod. **Leave them as they are.** **Player Id** is how a host's world recognises you on Direct: never copy it to another computer. |

Changes apply at once, except **Active**, which needs a restart.

---

---

## 5. Playing together

### Ways to connect

The **Transport** setting (in the Mods tab) picks how the games reach each other. Everyone in a room must pick the same one, and the game must be restarted after changing it. In every case **one of the players' games is the host**: there is no separate server program to run, and the world lives in the host's save.

| | **Steam** (the usual) | **Direct** | **Photon** (for testing) |
|---|---|---|---|
| How messages travel | Each player's game to the host's, passed on by Steam's own network | Each player's game straight to the host's computer | Every message through Photon's internet server, then on to the host |
| Ping you can expect | About your internet route to the host, plus a little for Steam's network | The fastest: a few ms on the same home network; over the internet, your route to the host | Your trip to Photon's server **plus** the host's trip to it (seen: 210 ms from New Zealand to the US server, so the other hobbits showed about 0.4 s behind) |
| Same home network, without going out to the internet? | No: Steam must be online, even when you are in the same house | **Yes**: the messages stay inside your home | No: always through Photon's server |
| Friends elsewhere? | Yes, nothing to set up | Yes, but the host must set up their router (below) | Yes |
| Setup | None | On a home network, none; over the internet, a router setting | Everyone picks the same **Region** |
| Finding the room | Its name, or the list of public rooms | The host's address, or the list of rooms on your home network | Its name, or the region's public rooms |
| Tried so far | Hosting only: two players joining over Steam on two computers has not been tried yet | Two copies of the game on one computer: joining, walking, chat, leaving | Everything in this guide |

**Which one?** Playing in the same house: **Direct**, the quickest, with nothing to set up. Friends elsewhere: **Steam**. **Photon** is for the people making the mod: use it only if they ask you to help test.

#### What the ping means for you

**Ping** is the time a message takes to reach the host and come back, in thousandths of a second (ms). It shows in the top-right corner while you play together, and for every player in the pause menu's **Players** tab. On Steam and Direct the host has no ping of their own (the host's game is the one everybody else measures against); on Photon it is the host's trip to Photon's server.

- **Under 100 ms**: it feels instant.
- **100 to 250 ms**: the other hobbits trail a little behind where their players are, and things the host's game confirms (a pick in a place the host decides, a purchase, an item from the pantry) take a moment.
- **Over 300 ms**: slower, but still playable: this is a calm game, and nothing needs quick reactions.

The other hobbits are always shown a sixth of a second behind, on purpose, so that their walking looks smooth; the villagers a third of a second.

#### Good to know

- **Choose the right host.** The host's game runs the villagers, the animals, the clock and the story for everyone, and every message goes through it. The player with the steadiest internet connection (a cable is better than Wi-Fi) and the stronger computer makes the best host.
- **Internet use is small.** The host sends each other player a few kilobytes a second (about 1.5 when the village is quiet, up to about 5 with many animals about); a player who joined sends far less. When someone joins, the host also sends its world once (well under a megabyte).
- **Direct and your firewall.** The first time you host on Direct, Windows may ask whether to let the game use your network. Choose **Allow**, at least for private networks, or the others cannot reach you.
- **Your address on Direct.** Give it only to the people you want to play with, and set a **Room Password** when you host over the internet.
- **Untried, but may help:** a "virtual home network" program (one that puts your friends' computers on a private network with yours over the internet) should let Direct work between houses without a router setting: everyone joins it, then uses the host's address on it. Nobody has tried this with the mod yet.

### Hosting: opening your world to your friends

1. On the main menu, press **Host Game**.

   ![The Host Game menu: Your name, Room name and Password fields, two tick boxes ("List my room publicly when I host" and "Everyone goes to bed to end the day"), the New Game, Continue and Load Game buttons, and on the right an explanation.](images/host-game-menu.jpg)

2. Check **Your name** and the **Room name**. Choose a room name only your friends will guess, or keep the one made up for you. If you like, type a **Password**.
3. Tick **List my room publicly when I host** if you want anyone to be able to find your room, and **Everyone goes to bed to end the day** if you want that rule (see [The day and the night](#the-day-and-the-night)).
4. Press **Continue** to play your latest save, **Load Game** to pick a save, or **New Game** to start a new world.
5. Once you are in the world, a message tells you the room name. Tell it to your friends (and the password, if you set one).

   ![In the game, a message reads: "You are hosting this world. Other players can join it with the room name E9E4B322." with an OK button.](images/hosting-notice.jpg)

With **New Game**, your friends can join only once the game's opening is over (the first scenes and making your hobbit). If they try sooner, they are told there is no room with that name: they can simply try again a few minutes later.

**Already playing on your own?** You don't need to go back to the main menu. Open the pause menu, go to the **Game Options** tab (the cog) and press **Host Multiplayer**. The same message tells you the room name.

![The pause menu's Game Options page: Resume, Settings, Save Game, Host Multiplayer, Exit to Menu and Exit.](images/pause-host-multiplayer.jpg)

The main menu's own **Continue**, **New Game** and **Load Game** play on your own, as without the mod.

### Joining a friend's world

1. Wait until your friend says they are in their world and gives you the room name.
2. On the main menu, press **Multiplayer**.

   ![The Multiplayer menu: Your name, Room name and Password fields and a Join button; on the right, a list of open rooms (empty here: "No public rooms on Steam right now").](images/multiplayer-menu.jpg)

3. Type **Your name** and the host's **Room name** exactly as they gave it. If they set a password, type it in **Password**. (On a Steam Deck, move to a box and press **A** to type on Steam's keyboard.)
4. Press **Join**. The menu says "Joined. Waiting for the host's world…" and then the host's world loads, as when you load a save. A big world can take a little while.

Instead of typing a room name, you can pick a room from **Open rooms** on the right, if its host made it public.

### Joining through Steam

When your friend is playing together on Steam (the **Transport** setting's usual choice), you don't need the room name:

- **From Steam's friends list.** Right-click your friend in Steam's friends list and choose **Join Game**. It works whether your game is running or not: Steam starts it if needed.
- **From an invite.** Your friend can invite you from the pause menu's **Players** tab with **Invite Steam friends**. The invite comes in Steam's chat: accept it.

Either way, the game takes you to your friend's world. On the main menu it opens **Multiplayer** with their room filled in and joins it. If you are already playing, it first asks whether to save your world and join them (**Save and join**), or **Not now**; if you are in someone else's world it asks whether to leave it (your things stay there for when you come back). If your friend's room has a password, the menu asks you for it.

This is new and has not been tried yet with two Steam accounts: if it does not work for you, join with the room name as above, and please tell us (see [Reporting a problem](#reporting-a-problem)).

**The first time you join a world**, the wardrobe opens once you are in, so you can choose how your hobbit looks in this world: change clothes, looks or name, or press **Close** to keep the look of your own save. Next time you come back to this world you are not asked again.

If the join does not work, the menu says why, and you can try again at once. See [Help](#9-help) for what each message means.

### In the world

- **Seeing each other.** The other players' hobbits walk, run and work in the world with their own looks, and their hobbit's name floats above them. The map shows where they are.
- **Chat.** Press **Enter** (or your **Chat Key**), type a message and press **Enter** to send it (**Esc** cancels). Messages show in the bottom-left corner, and in a speech bubble over the hobbit of whoever sent it when you are close by. Your hobbit stands still while you type. On a Steam Deck, see [Playing on a Steam Deck](#playing-on-a-steam-deck).
- **Who is playing.** The pause menu has a **Players** tab (after Game Options) while you play together. It shows the room name to give your friends, everyone who is playing, and how fast each joined player's connection to the host is (their ping).

  ![The pause menu's Players tab: on the left the list of players, on the right the room name (E9E4B322, 1 of 10 players) and the player picked: their hobbit's name, name in the room, ping ("not known" for the host, who has no one to measure it against), and "Host · you". Below them, the Invite Steam friends button.](images/players-tab.jpg)

- **Inviting Steam friends.** In the Players tab, press **Invite Steam friends**: Steam's own window opens, where you pick the friends to invite. Your Steam friends can also join you at any time from Steam's friends list (**Join Game**), while you are playing together. See [Joining through Steam](#joining-through-steam).

- **Removing a player (the host only).** In the Players tab, pick the player and press **Remove**. You can choose **Remove** (they can join again) or **Remove and block** (they can't join again until you host again). Their game tells them and carries on on its own.

The pictures in this guide show a controller's buttons. With a mouse and keyboard you click the same things.

### Saving

**Only the host saves the world.** When you have joined someone, **Save Game** in the pause menu is greyed out, and your game never saves on its own while you are there. Your own saves are never touched while you play in someone else's world.

The host's save keeps everything that is yours in their world: your backpack, coins, clothes, seeds and gardening things, letters, clubs, cookbook and fish journal, and where you were standing. When you join that world again, even days later, you come back where you left with what you had.

**If the host's save was made with a newer version of this mod** (or part of it is damaged), the host is told when the world loads. The other players' things are kept in the save exactly as they were, nothing is thrown away, and the world can be played on your own but not hosted until everyone updates the mod. If only one player's things could not be read, the world can still be hosted; that player starts afresh in it, and their old things stay kept in the save.

### Leaving and coming back

- **To leave**, use **Exit to Menu** or **Exit** in the pause menu, as usual. In someone else's world it takes a moment longer: your game first passes on what you just did, so it is there when you come back.
- **To come back**, join again with the same room name once the host is playing.
- **Your things wait for you in the host's world**, where you left them: your backpack, coins, letters, clubs and the rest. That stays true if the host plays the world on their own in between, saves it, or even plays it without this mod.
- **When the host leaves** (or their game closes), or you can't get back in, or the host removes you, you are told why and given three choices. Each one first keeps your copy of the world as a new save of your own (it never replaces one of your saves):
  - **Save and play offline**: carry on in your copy, on your own.
  - **Save and quit to menu**: go back to the main menu.
  - **Save and exit game**: close the game.

  Your saved copy is separate from the host's world: what you do in it does not reach them. To play together again, join once the host is back. If you are busy (talking, in a cutscene, asleep), the question waits until you are free.
- **If someone's internet drops, everyone waits a minute for them.** For the one who dropped, "Connection lost. Reconnecting…" shows at the top of the screen and the game tries to get them back for a minute; if it does, the host's world loads again and they carry on. If they get back in but the host's world does not start to come within two minutes, they get the three choices above. When it's the host who dropped, the others wait that minute too and join again by themselves once the host is back. If the minute runs out, the others get the three choices above, and the host is told "Could not reconnect. The other players can no longer reach your world." with **Save**, which saves the world and carries on with it on your own (you can host it again from the pause menu). On **Direct** the host's game doesn't notice its own connection going: it just sees the others leave.

### A world nobody has to host (a server)

If someone has a spare computer, it can keep a world open on its own, so friends drop in and out whenever they like and nobody has to be playing for the others to get in. This is for people comfortable with starting a program with extra words after its name; most players will never need it.

- The spare computer needs its own copy of the game and this mod, set up as in the steps above, and **its own Steam account** that owns the game (one account cannot play and run a server at the same time).
- In Steam, right-click the game, **Properties**, and under **Launch options** type: `-batchmode -nographics --multiplayer-transport Direct --multiplayer-server`. The game then starts with no window, loads its newest save and opens it to others. Friends join it with **Direct** and the computer's address, as in [Playing without Steam](#playing-without-steam-direct).
- Add `--multiplayer-save "the save's name"` to choose the save, `--multiplayer-admins` followed by the **Player Id** of each friend who may run it (from their Mods tab, separated by commas), and `--multiplayer-owner` followed by your own **Player Id** if the world is yours: then your things move from the world into your own place in it, and you find them when you join.
- While nobody is in the world, its time stands still. The day ends when everyone in it has gone to bed, or at midnight. It saves every 10 minutes.
- The friends you named can type in the chat: `!status` (who is in and the time), `!save`, `!remove` or `!block` and a name, `!password` and a new password, and `!shutdown` (it saves first, then closes).

### Playing without Steam (Direct)

Instead of going through Steam, the games can connect straight to the host's computer (see [Ways to connect](#ways-to-connect)). This works best when everyone is **on the same home network** (the same Wi-Fi or router). It needs nothing from Steam except the game.

1. Everyone sets **Transport** to **Direct** in the Mods settings and restarts the game.
2. The host hosts as usual (Host Game, or Host Multiplayer in the pause menu). The message then shows the host's **address**, something like `192.168.1.20:7777`. The Players tab shows it too.
3. On the same home network: the others press **Multiplayer** and pick the host's room from **Open rooms** (if the host ticked **List my room publicly**), or type the address in **Host address** and press **Join**.

Over the internet it takes two more things from the host, and some knowledge of their router:

- The router must pass **port 7777** (the **Port** setting) to the host's computer, for the kind called **UDP**. Routers call this **port forwarding**; the router's manual or its maker's website explains how.
- The host's address on the internet is not the one the message shows. The host can find it by searching "what is my IP" on the web, and give it with the port, like `203.0.113.5:7777`.

If you are not sure about any of this, use Steam: it needs none of it.

### The day and the night

The host's clock is everyone's clock: the time, the date, the weather and the season are the same for everyone. Time runs while at least one player is out and about, and stops when everyone is busy (in a menu, a shop, a conversation). In a game with others, the pause menu does not pause the game.

The host picks how the day ends:

- **The host's bed ends the day** (the usual). When the host goes to bed, everyone else is brought beside that bed and sleeps too. If you are in another home than the host's (your own, say), you are brought beside a bed of that home instead, and wake there. A joined player's own bed says that the host ends the day.
- **Everyone goes to bed** (the host's **Everyone Goes To Bed** setting, or the tick box in the Host Game menu). Each player goes to a bed of their own, and the day ends when the last one does. Whoever is in bed first waits, and the players still up are told who is in bed. Time runs on while someone waits in bed, even when everyone else is in a menu or a conversation, so midnight still comes.

Either way, at midnight everyone still up falls asleep where they stand, and everyone wakes up on the same morning.

---

## 6. What you can do together

Almost everything in the game works together. Here is what you will notice, and the one or two rules for each.

**Being together**

- See each other walk around, with your own looks and names. A change at the wardrobe shows for everyone within a second or two.
- Emotes: when you wave, sit or laugh, the others see it.
- The map shows the other players.
- Chat, with speech bubbles over your hobbits.

**Foraging, gardening, cooking and fishing**

- **Foraging**: when one player picks a mushroom, herb or berry, it is gone for everyone. If two players pick the same one at once, only the first gets it. New ones grow back the same for everyone after a night.
- **Gardening**: planting, watering and harvesting show for everyone, and plants grow the same for everyone. Seeds come from your own seed bag, and your watering can holds its own water.
- **Cooking**: **one player at a time** in each home's kitchen, so two players in their own homes can cook at the same time. The pantry is the home's: ingredients you take are gone for everyone in that home, and meals you store there are there for them.
- **Fishing**: everyone sees the same fish in the water. A fish that has noticed one player's float is theirs; the others' floats don't draw it. Your catch goes into your own backpack.

**Things and coins**

- **Your backpack, clothes, seeds, gardening things, tools, recipes and coins are your own.** The first time you join a world you start with what a new game gives, and with every tool the household has unlocked so far (a better watering can or rod unlocked by anyone is everyone's) and the recipes the story has given. A recipe the story gives one player is given to every player.
- **Each home's storage and pantry are shared by everyone in it**: what one player puts in or takes out, everyone sees. Each home has its own.
- **Gifts**: stand next to another player, open your backpack and choose an item: the hint reads "Give to" and their name. Only backpack items can be given (not coins).
- **Shops**: everyone sees the same goods, and what one player buys is gone for everyone. Furniture you buy goes into the storage of your own home (the host's, if you have none yet). The shops restock once a night, for everyone. The tailor offers each player the clothes they do not have yet: clothes you already own are not shown to you.
- **Inviting friends to a shared meal**: when you plan a meal at the writing desk, the last page (the letter with the place and the guests) has a button beside **Send Invites**: press it to choose which players to invite, here now or away (everyone here now is invited unless you change it). Each one gets a letter from you on the morning of the meal, and a player who is away finds it when they come back. While they read it they can answer **I'll come** or **I can't come**, and you are told. On the day they are reminded, and when the meal starts the players you invited who are by the table get the free chairs first (at home there are none, so they stand beside it). Anyone by the table still joins in, invited or not.
- **Letters to each other**: at the writing desk in the home, choose **Write a letter**. Press **To** until it shows the player you are writing to (it says whether they are here now or away), press the page and write (Enter starts a new line; Esc stops writing), and if you like press **Add items from your backpack** and press an item once for each one to send. **Send** puts it in their letterbox: it arrives the next morning, as the game's letters do, and a player who is away finds it when they come back. They read it like any letter, with your name at the bottom, and take the items out of it. The items leave your backpack when you send. On a Steam Deck the page opens Steam's keyboard. Coins can't be sent, and you can only add to or delete from the end of what you have written.
- **Mail**: your letters are your own; furniture from a letter goes into the storage of your own home (the host's, if you have none yet). The letters the story sends (a villager asking you to come and see them, a friend's thank-you) reach every player's letterbox, also the letterbox of a player who is away when it is sent, who finds it there when they come back. When such a letter brings a gift, every player gets their own; furniture in it goes into the shared storage once, from the letter of the player who brought it about.

**The home**

- **A home of your own.** Each player can have their own home in the same world: the house inside and out, the garden, the storage, the pantry and the chicken trough. At the letterbox, open the **People** tab (after Letter Archive): it lists the homes and who is in each. Choose a home to see it; you stay where you are.
  - When you first join a world you have no home yet and live in the host's. Choose **Make a new home** on the People tab for a fresh starting home of your own, or **Bring my home from a save** to take the home of one of your own saves into this world. When you come back to that world later, your own home shows at once.
  - **Bring my home from a save** lists your saves, newest first, four at a time (**More saves** for the next four, **Back to the homes** to go back). Choose one and its home comes as that save had it: the furniture where it stood, the walls and floors as you styled them, the garden with its plants (they carry on growing from where they were), and the storage, pantry and chicken trough with what was in them. The save itself is only read, never changed. Furniture that stood in a room or a part of the garden this world has not opened yet goes into your storage instead. You can have one home in a world: once you have one, these choices are gone.
  - Inside the homestead you only see the players who are in the same home as you. At the letterbox and outside the homestead everyone sees everyone, and the map says whose home a player is in.
  - **You can change your own home whenever you are in it**, wherever the host is: decorating, styling, the garden and its storage, pantry and chicken trough. Everyone in it sees the changes. The host's game keeps your changes even if you leave the game a moment after making them (at most the last two seconds are lost, and a piece of furniture you were holding stays where it was last put down). The same goes for the host's home: the players in it can change it while the host is somewhere else.
  - **Who may change your home is up to you.** On the People tab, press **Who may change your home** under your home. Each press of the choice gives the next one: **Only you**, **Everyone**, or **Chosen players**, which lists the players who have been in this world, three at a time (**More players** for the next ones): press a name to let that player change your home, or press it again to take it back. Everyone may still visit and look. A visitor who may not change your home cannot start decorating there, plant, water, harvest, pick its eggs, move things in or out of its storage, pantry or chicken trough, or cook with its pantry's food; a note at the top of the screen says whose home it is. A new home starts as the host chose in the **Everyone May Change New Homes** setting (only its owner, unless the host ticked it). If you have no home yet, you live in the host's, and the host's choice counts for you.
  - A home the host has chosen can be changed only while the host is close by. Otherwise the change is refused, and a note at the top of the screen says why.
  - A home's garden keeps growing while nobody is looking at it.
  - **Each home has its own eggs.** The chickens are the same in every home, but each home's chickens eat from that home's chicken trough and lay that home's eggs: the eggs you find at the coop are your home's. A home nobody is in lays no eggs; when someone comes back to it, its chickens lay once, as they do in the game when you have been away from home.
  - The host cannot choose another home while someone is holding a piece of furniture: put it down first.
- **Decorating**: furniture one player takes out of storage, places, moves or puts away shows for everyone in that home.
- **Styling** walls, floors and the rest of the home shows for everyone.
- **Unlocks**: a room, a garden area, a tool or anything else one player unlocks is unlocked for everyone. A new or better tool goes into every player's own tools.

**The village and the story**

- **Villagers**: everyone sees them in the same places, going about their day. **One player at a time can talk to a villager**: while someone else talks to them, their Talk prompt is greyed out. Shopkeepers come to the counter when you ring the bell.
- **The background hobbits and the animals** (ducks, swans, sheep, pigs, ponies, chickens) are the same for everyone.
- **Friendship is shared by the household**: how well you know each villager is the same for every player, and grows for everyone when anyone makes friends. What a villager offers (their trades, the shops' goods) follows it. When the household becomes better friends with a villager, every player gets that friendship's reward from them ("I heard you have something for me?"); its "Become a Local" point counts once, for the player who made the friendship. A player who joins later finds the rewards of the friendships already made waiting with the villagers. What you have learned about the villagers and the rewards they are keeping for you are your own. The village's opinion of the household ("Become a Local") is shared: points anyone earns count for everyone.
- **Clubs are your own**: your club experience, levels and missions. So are the tutorials you have seen, your cookbook and your fish journal.
- **The story is shared**: one tale for everyone, the host's. When any player does a step, the tale moves on for everyone. Quest items, such as a lost package, are in everyone's quest pocket, so anyone can deliver them. A step like "catch three fish" counts everyone's fish.
- **Story scenes play for everyone together**: you are brought beside the player who started it (or it plays once you are free, if you are busy). Other scenes play only for the player who started them, and the name over their hobbit says "watching a cutscene" meanwhile.
- **Shared meals**: one meal is planned for the household at a time, by anyone. The player who rings the bell hosts it, and every player standing at the table when it starts sits with them; the friendship the guests give is the household's. A meal at home takes place in the home it was planned in (at the letter desk of that home): only players in that home can ring its bell and sit at its table, and the guests are seen at the table only there. A player in another home hears that the meal is in that home and can go there at the letterbox.
- **Festivals**: the host's festival is everyone's.

---

## 7. Known problems

None of these should harm your saves, but you may notice them.

- **It has mostly been tried with two players.** Three or more players should work, but may show problems nobody has seen yet.
- **There is no new host when the host leaves.** Everyone else saves their copy of the world and chooses whether to play on in it alone, go to the main menu or close the game. Join again once the host is back.
- **A friend can join a new game only after its opening** (the first scenes and making your hobbit). Until then they are told there is no room with that name.
- **Things lying on the ground** that you pick up (not plants: those are shared) may still show for the other players.
- **Another player's fishing line and float are not shown**, only their rod. Only tools show in other players' hands, not other things they carry.
- **What a tale makes a villager do** (walking somewhere for a scene, for example) shows on every player's game as the host's game has it, which may not match what your own game shows.
- **A player who joins during a shared meal** does not see the meal.
- **Gifts are backpack items only**: no coins.
- **On a very slow connection** (the host's game taking more than 10 seconds to answer), you hear the failed sound when you pick, harvest, take something from a store or talk to a villager, but what you took still comes a moment later. The conversation does not start; talk to the villager again.
- **Anyone who knows your room name can join**, unless you set a password. Two hosts can't use the same room name at the same time: the second one plays on their own.
- **Without internet**, Host Game's Continue and Load Game seem to do nothing for up to 10 seconds, then load your save to play on your own.
- **On Direct, anyone who can reach your computer and knows your address can try to join.** Set a **Room Password** when you host over the internet.
- **Nobody has tried the mod on a Steam Deck yet.** It should work (see [Setting it up on a Steam Deck](#3-setting-it-up-on-a-steam-deck)); if it doesn't, please tell us.
- **Playing together over Steam is new.** Hosting has been tried, and the room shows up for others, but two players on two computers joining each other over Steam has not been tried yet, nor have Steam invites and **Join Game** with two Steam accounts. If joining does not work for you, please tell us (see [Reporting a problem](#reporting-a-problem)).
- **Invite Steam friends needs Steam's overlay.** If the overlay is off for the game (in Steam's settings), the button cannot open Steam's window; your friends can still use **Join Game** in Steam's friends list.

---

## 8. What is coming

There are no dates: this is made in spare time. Ideas being worked on or looked into:

- **Trying Steam play** with real players on different computers.
- **More shared**: things picked up from the ground, the other players' fishing lines, and what tales make villagers do.
- **Direct play without a forwarded port**: today a host on Direct must set up their router to be joined over the internet.

---

## 9. Help

### Something went wrong

**The join failed.** The Multiplayer menu says why:

| The menu says | What to do |
|---|---|
| No room named "…" was found | Check the room name with the host, letter by letter (capitals count). Check that they have pressed Host Game (or Host Multiplayer) and are in their world. With a new game, wait until the host's opening is over. |
| The room "…" needs a password / Wrong password | Ask the host for the password, type it in **Password** and press **Join** again. |
| The room "…" is full | The host can raise **Max Players** in the Mods settings and host again. |
| … runs version … of the mod and you have … / the Multiplayer mod differs | You and the host have different versions of this mod. Both install the same download. |
| the game differs | One of you has an older version of the game. Let Steam update it (restart Steam if needed). |
| other mods differ | One of you has a mod the other doesn't have, or another version of it. Everyone needs exactly the same mods. |
| The host has removed you from "…" | The host blocked you. You can join again once they host anew. |
| Not connected to Steam | Check that Steam is running and online (not in offline mode), then try again. |
| no answer from that address (Direct) | Check the address with the host, that they are hosting, and that you both chose Direct. Over the internet, the host's router must forward the port (see [Playing without Steam (Direct)](#playing-without-steam-direct)). |
| Could not open port 7777 (Direct, when hosting) | Another program, or another copy of the game, uses that port. Close it, or change **Port**. |

**It is slow or jumpy.** Look at the **ping** in the top-right corner of each joined player's screen: it is how long their messages take to reach the host and back. The host's internet connection matters most, since every message goes through the host's game: the player with the steadiest connection makes the best host. Closing downloads and video streams on the host's computer helps.

**My hobbit looks wrong in a friend's world.** Change it at the wardrobe in their world, or set **Appearance Save** to the save whose hobbit you want, before joining a world for the first time.

**I want my old saves back.** Quit the game. Open the folder where your saves are (step 1 of [the Windows setup](#step-1-back-up-your-saves), or step 2 of [the Steam Deck setup](#step-2-back-up-your-saves)), rename the **Saves** folder there to `Saves old`, copy your backup into that folder, and rename the copy to `Saves`. Steam keeps a copy of your saves online too: if, the next time you start the game, Steam says your saves differ from the ones it has online, choose the files **on this computer** (the local ones).

**I want to play without the mod for a while.** Untick **Active** in the Mods settings and restart the game. Your saves keep what they hold of your friends, for when you turn it back on.

### Reporting a problem

Please tell us on the page you downloaded this mod from (its **Bugs** or **Posts** tab). It helps a lot to include:

1. What you were doing, and what happened.
2. Whether you were the host or had joined, and how many players there were.
3. The file **LogOutput.log**: a text file the game writes as it runs. It is in your game folder, in the **BepInEx** folder. Send it right after the problem, before you start the game again (each start writes a new one). If you can, ask the other players for theirs too.
