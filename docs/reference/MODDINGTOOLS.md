# ModdingTools: what this plugin relies on

ModdingTools (`TOTS.ModdingTools`, installed version 0.4.0) is a separate BepInEx plugin. This plugin references it at compile time and needs it at runtime. Source for reading: `Decompiled/ModdingTools/`.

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

ModdingTools adds a **Mods** tab to the game's settings screen. It walks `Chainloader.PluginInfos` and builds a widget for every BepInEx config entry of every loaded plugin: toggles for `bool`, sliders for `AcceptableValueRange<int|float>`, dropdowns for `AcceptableValueList<>` and enums, text fields for strings.

So this plugin's `Configs.cs` entries should already appear there without extra code (confirm in game). Static methods marked `[ConfigButton("Label")]` become buttons.

## Auto-continue — `TOTS_ModdingTools/AutoContinueSavePatches.cs`

With ModdingTools' `AutoContinueSave` option on, the legal screen is skipped and `FrontEndMainMenuPage.OnContinue()` is called automatically the first time the main menu starts. That call goes through this plugin's `OnContinue` prefix, so the game will try to create a room immediately at boot, possibly before the initial Photon connection has finished.

## Hotkeys — `TOTS_ModdingTools/Hotkeys.cs`

`Hotkeys.RegisterKey(modName, keyName, displayName, List<KeyCode> codes, Action onPress, Action onRelease)` registers a rebindable key. A natural fit for debug actions (spawn bot, toggle overlay) and later for chat.

## Helpers worth knowing — `TOTS_ModdingTools/Helpers/`

`EventBus`, `SafeAction`/`SafeFunc` (exception-isolating delegates), `TextureHelper`, `AssetBundleHelper`, `TMPHelpers`, and extension methods such as `SafeGetComponentInChildren` and `FullName()`. `RemotePlayer.cs` imports the namespace but does not use it yet.

`ModdingToolsPlugin.PostTick` is a one-shot `SafeAction` invoked at the end of each `LateUpdate` — a ready-made "run next frame on the main thread" hook.

## Things to watch

- **No declared dependency.** `Plugin.cs` has no `[BepInDependency("TOTS.ModdingTools")]`, so BepInEx neither orders the two plugins nor reports a clear error when ModdingTools is missing (BUG-40).
- **Content mods change game data.** Two players with different JSON item or shop mods will disagree about items. A join handshake should compare loaded content (F-42).
- **Version drift.** The repo's copied `manifest.json`/`README.md` describe ModdingTools 0.1.2; the installed build is 0.4.0.
