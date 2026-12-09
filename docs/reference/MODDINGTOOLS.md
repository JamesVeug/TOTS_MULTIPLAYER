# ModdingTools: what this plugin relies on

ModdingTools (`TOTS.ModdingTools`, installed version 0.5.0) is a separate BepInEx plugin. This plugin references it at compile time and needs it at runtime. Source for reading: `Decompiled/ModdingTools/`.

Most of ModdingTools is a JSON content pipeline (item types, shop stock, customisation colours, Articy export). Only the parts below matter to multiplayer.

## Save integration — `TOTS_ModdingTools/ModdedSaveManager.cs`

| Member | Behaviour |
|---|---|
| `AddCustomSaveSystem(ISaveGameSystem)` | Appends to a static list, and calls `SaveGameManager.Instance.AddSystem` if the manager exists. |
| Postfix on `AudioManager.EnableSFX` | Re-adds ModdingTools' own system **and every system ever passed to `AddCustomSaveSystem`**. Nothing is ever removed from the list. |
| `GetOrCreate(guid, name)` → `ModdedSaveData` | A per-mod key/value bag (`GetIntValue`, `GetStringValue`, `SetInt`, `SetString`) stored in the save under the key `ModdedSaveSystem`. |

Consequences for this plugin:

- Call `AddCustomSaveSystem` exactly once per system instance for the life of the process; every extra call adds another entry that is re-registered later. `NetworkPlayerSaveDataManager.Register` does this, and uses the game's `SaveGameManager.AddSystem` for later re-registrations.
- Because the game replays a load on any system added after data was read, each re-add re-runs `ReadSaveGame` or `ReadEmptySaveGame` on the system. A custom system's read methods must therefore be safe to run more than once.
- For small values (a flag, a room code, a version stamp), `ModdedSaveData` is simpler than a custom `ISaveGameSystem`.

## Settings UI — `ModsSettingsSection.cs`, `MainMenuPatches.cs`

ModdingTools adds a **Mods** tab to the game's settings screen (the main menu's and the pause menu's). It walks `Chainloader.PluginInfos` and builds a widget for every BepInEx config entry of every loaded plugin: toggles for `bool`, sliders for `AcceptableValueRange<int|float>`, dropdowns for `AcceptableValueList<>` and enums, text fields for strings and other numbers. Static methods marked `[ConfigButton("Label")]` become buttons.

Seen in game (5.7, `TEST-RUNS.md` 2026-11-26), and from its code:

- One heading per plugin (its manifest's name and version, "Multiplayer v0.1.0"), plugins by name; under it **every** entry of the plugin's `Config`, in the order they were bound, with no section headings and nothing hidden.
- Each widget is labelled with the entry's **key alone**; the description is never shown (the game's details panel is taken off the copied widgets). So `Configs.cs` binds in the order a player needs the entries and keys must read on their own (5.7).
- A text field sets the entry at **every keystroke** (`onValueChanged`), so `SettingChanged` fires per character and the file is saved each time; `Configs` waits for the typing to stop for a second before what a change sets off (`AfterTyping`).
- **A range slider's label is wrong:** an `AcceptableValueRange` widget is a copy of the game's camera sensitivity slider, and ModdingTools writes the key into a child named `Label`, which that slider does not have (its text is `Content/Text (TMP)`), so the entry reads "Camera Sensitivity" and shows no value. `Photon / Max Players` is therefore an `AcceptableValueList<int>` (a dropdown, whose label works). A ModdingTools defect.
- The widgets fade in over a moment after the tab is opened; a screenshot taken at once shows the page empty.
- The harness cannot press the tab's dropdowns, toggles or fields (`ui_click` presses `Button`s only); `multiplayer_configure` sets the same entries, so their `SettingChanged` runs as for a change in the tab. Its right stick and d-pad do not scroll the tab either (seen 2026-11-26).
- **Auto Continue Save** (its own setting, on in this install) skips the main menu at the first start: with this mod that load plays offline (1.12), which the players' README tells them how to turn off.

## Auto-continue — `TOTS_ModdingTools/AutoContinueSavePatches.cs`

With ModdingTools' `AutoContinueSave` option on, the legal screen is skipped and `FrontEndMainMenuPage.OnContinue()` is called automatically the first time the main menu starts. That call goes through this plugin's `OnContinue` prefix, so the game will try to create a room immediately at boot, possibly before the initial Photon connection has finished.

## Hotkeys — `TOTS_ModdingTools/Hotkeys.cs`

`Hotkeys.RegisterKey(modName, keyName, displayName, List<KeyCode> codes, Action onPress, Action onRelease)` registers a rebindable key. A natural fit for debug actions (spawn bot, toggle overlay) and later for chat.

## Helpers worth knowing — `TOTS_ModdingTools/Helpers/`

`EventBus`, `SafeAction`/`SafeFunc` (exception-isolating delegates), `TextureHelper`, `AssetBundleHelper`, `TMPHelpers`, and extension methods such as `SafeGetComponentInChildren` and `FullName()`. `RemotePlayer.cs` imports the namespace but does not use it yet.

`ModdingToolsPlugin.PostTick` is a one-shot `SafeAction` invoked at the end of each `LateUpdate` — a ready-made "run next frame on the main thread" hook.

## Things to watch

- **Declared dependency.** `Plugin.cs` carries `[BepInDependency("TOTS.ModdingTools", "0.5.0")]` (6.3; 0.4.0 until 2026-12-10): BepInEx loads ModdingTools first and refuses to load this plugin, naming the dependency, when it is absent or older than 0.5.0, the version the plugin was built and tested against. `manifest.json` lists it too, `JamesVeug-ModdingTools-0.5.0` (as UnofficialPatch does), and the README asks players for 0.5.0 or newer.
- **Content mods change game data.** Two players with different JSON item or shop mods will disagree about items. A join handshake should compare loaded content (F-42).
