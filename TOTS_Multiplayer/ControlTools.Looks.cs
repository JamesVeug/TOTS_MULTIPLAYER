using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Customisation;
using TotS.Inventory;
using TotS.Items;
using UMA;
using UMA.CharacterSystem;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>
/// Looks in detail (G-08, BUG-71): every hobbit's wardrobe slots and colours as its avatar has them, against the look it
/// was dressed in; and a change of one look field through the game's own wardrobe code.
/// </summary>
internal static partial class ControlTools
{
    private static void RegisterLooks(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "look",
            "Every hobbit's look in detail (G-08, BUG-71): this game's own and each remote hobbit's avatar as it is now (race, each " +
            "wardrobe slot's recipe, each shared colour, the DNA the wardrobe's recipes override, fingerprints), the look this game " +
            "last sent, and for a remote hobbit the look it was dressed in with every slot and colour that differs from what it " +
            "wears. Equal fingerprints on two games = the same look. raw: also the recipe strings. Read only.",
            (Func<string, string>)LookTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"raw\": {\"type\": \"boolean\", \"description\": \"Also the three recipe strings of each look (long).\"}, " +
            "\"options\": {\"type\": \"boolean\", \"description\": \"Also the recipes this player's wardrobe offers per slot, and the colour choices.\"}}}",
            readOnly: true);

        Add(addTool, "test_look",
            "TEST AID (BUG-71, A-17): change this game's hobbit's look through the game's own wardrobe: opens the wardrobe " +
            "(CharacterCustomisationManager.OpenWardrobe, as using a wardrobe does) unless open, makes each change given as the " +
            "wardrobe's screens do (a slot's recipe: EquipRecipe, as the weight and gender sliders and the clothes do; a colour: " +
            "EquipColor or the skin's recipe; the personality; the hobbit's name: PlayerManager.SetPlayerName, as the name screen " +
            "does), waits for the wardrobe to rebuild the hobbit, and with close saves and closes it as the screen's Back does " +
            "(its fade-out's end: autosave, CloseWardrobe). The look then goes out to the others. Answers with this hobbit's look.",
            (Func<string, Task<string>>)TestLookTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"slot\": {\"type\": \"string\", \"description\": \"A wardrobe slot, e.g. Weight, Gender, Hair, Shirt, Pants, Outerwear (see multiplayer_look options).\"}, " +
            "\"recipe\": {\"type\": \"string\", \"description\": \"With slot: a recipe this player's wardrobe has for it (part of its name, e.g. Weight_100), or none to empty the slot.\"}, " +
            "\"weight\": {\"type\": \"string\", \"description\": \"Shorthand for slot Weight with this recipe (part of its name, e.g. 000, 050, 100).\"}, " +
            "\"colour\": {\"type\": \"string\", \"enum\": [\"Hair\", \"Eyes\", \"Skin\"], \"description\": \"A colour to change.\"}, " +
            "\"colourIndex\": {\"type\": \"integer\", \"description\": \"With colour: the choice, from 0 (see multiplayer_look options).\"}, " +
            "\"personality\": {\"type\": \"string\", \"description\": \"A personality's name (part of it), e.g. Wary.\"}, " +
            "\"firstName\": {\"type\": \"string\", \"description\": \"The hobbit's first name (typed, as the name screen's own text).\"}, " +
            "\"lastName\": {\"type\": \"string\", \"description\": \"The hobbit's last name.\"}, " +
            "\"close\": {\"type\": \"boolean\", \"description\": \"Save and close the wardrobe afterwards (default true).\"}, " +
            "\"discard\": {\"type\": \"boolean\", \"description\": \"Close discarding the changes, as the screen's discard does.\"}, " +
            "\"wait\": {\"type\": \"number\", \"description\": \"Seconds to wait after the changes for the rebuild (default 1.5).\"}, " +
            "\"redress\": {\"type\": \"integer\", \"description\": \"Instead of a change: dress every remote hobbit this many times (1-20) in the look it has, as a look packet does, then report each one's mesh (BUG-71).\"}, " +
            "\"oneBuild\": {\"type\": \"boolean\", \"description\": \"With redress: one UMA build per dress (the fix, default true) or one per recipe (as before it). Stays set for every dress after.\"}, " +
            "\"gap\": {\"type\": \"number\", \"description\": \"With redress: seconds between dresses (default 0: all in one frame).\"}, " +
            "\"local\": {\"type\": \"boolean\", \"description\": \"With redress: also dress this game's own hobbit again in what it wears, in the same frame.\"}, " +
            "\"settle\": {\"type\": \"boolean\", \"description\": \"With redress: build once more when UMA is idle after a dress (the fix, default true). Stays set.\"}}}");
    }

    // ---- multiplayer_look ----

    private static string LookTool(string argsJson)
    {
        JObject args = Args(argsJson);
        bool raw = Bool(args, "raw");
        PlayerLookService service = PlayerLookService.Local;
        TotS.Player local = TotS.PlayerManager.TryGetActivePlayer(out TotS.Player hobbit) ? hobbit : null;

        List<object> remotes = new List<object>();
        foreach (RemotePlayer remote in RemotePlayer.All)
        {
            if (remote == null)
            {
                continue;
            }

            TotS.Player remoteHobbit = remote.GetComponent<TotS.Player>();
            DynamicCharacterAvatar avatar = remoteHobbit != null ? remoteHobbit.PlayerHub.DynamicCharacterAvatar : null;
            remotes.Add(new
            {
                name = remote.name,
                userId = remote.UserID,
                nameTag = remote.NameTag?.Text,
                dressedIn = Safe(() => LookDetail(remote.Look, raw)),
                dressedAgoSeconds = remote.LookAppliedAt < 0 ? (double?)null : Math.Round(Time.realtimeSinceStartup - remote.LookAppliedAt, 1),
                wearing = Safe(() => AvatarDetail(remoteHobbit, raw)),
                differs = Safe(() => LookDifferences(remote.Look, avatar)),
            });
        }

        return Json(new
        {
            local = local == null ? null : new
            {
                hobbitName = Safe(() => HobbitNameText(TotS.PlayerManager.Instance.PlayerName)),
                wearing = Safe(() => AvatarDetail(local, raw)),
                lastSent = Safe(() => LookDetail(service?.LastSent, raw)),
                lastSentAgoSeconds = service == null || service.LastSentAt < 0 ? (double?)null : Math.Round(Time.realtimeSinceStartup - service.LastSentAt, 1),
                // What the look this game sent last says against what its hobbit wears now (empty: the same)
                sentDiffers = Safe(() => LookDifferences(service?.LastSent, local.PlayerHub.DynamicCharacterAvatar)),
            },
            remotes,
            // BUG-71: one UMA build per dress, and the settle build once UMA is idle after one (test switches)
            // A-17: renames sent with the look the others have (the wardrobe still open)
            renamesSent = service?.RenamesSent ?? 0,
            oneBuild = PlayerLook.OneBuild,
            settle = PlayerLook.Settle,
            settleBuilds = PlayerLook.SettleBuilds,
            lastSettle = PlayerLook.LastSettle,
            options = Bool(args, "options") ? Safe(LookOptions) : null,
        });
    }

    /// <summary>The hobbit's name as the game shows it (localised keys resolved), or null.</summary>
    private static string HobbitNameText(PlayerName name) => PlayerLook.DisplayName(name, sanitise: false);

    /// <summary>A look's three recipes taken apart: its wardrobe slots, its colours, and their fingerprints.</summary>
    private static object LookDetail(PlayerLook look, bool raw)
    {
        if (look == null)
        {
            return null;
        }

        return new
        {
            source = look.Source,
            hobbitName = look.HobbitNameText,
            personality = look.Personality,
            fingerprints = new { dna = RecipeHash(look.DNA), wardrobe = RecipeHash(look.Wardrobe), color = RecipeHash(look.Color) },
            wardrobe = RecipeSlots(look.Wardrobe),
            colours = RecipeColours(look.Color),
            wardrobeRecipeColours = RecipeColours(look.Wardrobe),
            recipes = raw ? new { look.DNA, look.Wardrobe, look.Color } : null,
        };
    }

    /// <summary>What a hobbit's avatar has now: race, wardrobe slots, shared colours, the DNA its recipes override.</summary>
    private static object AvatarDetail(TotS.Player hobbit, bool raw)
    {
        DynamicCharacterAvatar avatar = hobbit != null ? hobbit.PlayerHub.DynamicCharacterAvatar : null;
        if (avatar == null)
        {
            return null;
        }

        PlayerLook look = PlayerLook.FromHobbit(hobbit, null, "hobbit");
        return new
        {
            race = avatar.activeRace?.name,
            personality = look.Personality,
            fingerprints = new { dna = RecipeHash(look.DNA), wardrobe = RecipeHash(look.Wardrobe), color = RecipeHash(look.Color) },
            wardrobe = AvatarSlots(avatar),
            colours = AvatarColours(avatar),
            // The DNA the worn recipes set at each build (weight, gender: wardrobe recipes with override DNA)
            overrideDna = avatar.WardrobeRecipes.Values.Where(r => r != null && r.OverrideDNA != null && r.OverrideDNA.Count > 0)
                .SelectMany(r => r.OverrideDNA.PreloadValues.Select(v => $"{r.name}: {v.Name}={Math.Round(v.Value, 3)}")).ToList(),
            builtSlots = avatar.umaData?.umaRecipe?.slotDataList?.Count(s => s != null),
            // Whether UMA has made the mesh for what the avatar holds: its builds waiting for assets, its dirty flags, the
            // generator's queue, and each renderer's mesh (a new mesh, and usually a new vertex count, after each build)
            build = avatar.umaData == null ? null : new
            {
                waitingForAssets = Safe(() => Traverse.Create(avatar).Field("LoadQueue").Property("Count").GetValue<int>()),
                updatePending = Safe(() => avatar.UpdatePending()),
                dirty = avatar.umaData.dirty,
                meshDirty = avatar.umaData.isMeshDirty,
                shapeDirty = avatar.umaData.isShapeDirty,
                textureDirty = avatar.umaData.isTextureDirty,
                generatorIdle = Safe(() => (bool?)avatar.umaGenerator?.IsIdle()),
                generatorQueue = Safe(() => (int?)avatar.umaGenerator?.QueueSize()),
                renderers = avatar.umaData.GetRenderers()?.Select(r => r == null
                    ? "null"
                    : $"{r.name}: mesh #{(r.sharedMesh != null ? r.sharedMesh.GetInstanceID() : 0)}, {(r.sharedMesh != null ? r.sharedMesh.vertexCount : 0)} vertices, {(r.enabled ? "on" : "off")}{(r.forceRenderingOff ? ", forced off" : "")}").ToList(),
            },
            // The slots of the mesh UMA built last (what shows), to compare with the wardrobe above
            builtSlotNames = raw ? avatar.umaData?.umaRecipe?.slotDataList?.Where(sd => sd != null).Select(sd => sd.slotName).ToList() : null,
            recipes = raw ? new { look.DNA, look.Wardrobe, look.Color } : null,
        };
    }

    private static SortedDictionary<string, string> AvatarSlots(DynamicCharacterAvatar avatar)
    {
        SortedDictionary<string, string> slots = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, UMATextRecipe> pair in avatar.WardrobeRecipes)
        {
            slots[pair.Key] = pair.Value != null ? pair.Value.name : null;
        }

        return slots;
    }

    private static SortedDictionary<string, string> AvatarColours(DynamicCharacterAvatar avatar)
    {
        SortedDictionary<string, string> colours = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (OverlayColorData colour in avatar.characterColors.Colors)
        {
            if (colour != null && !string.IsNullOrEmpty(colour.name))
            {
                colours[colour.name] = ColourText(colour);
            }
        }

        return colours;
    }

    private static SortedDictionary<string, string> RecipeSlots(string recipe)
    {
        SortedDictionary<string, string> slots = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(recipe))
        {
            return slots;
        }

        UMATextRecipe.DCSUniversalPackRecipe pack = UMATextRecipe.PackedLoadDCS(UMAContextBase.Instance, recipe);
        if (pack?.wardrobeSet != null)
        {
            foreach (WardrobeSettings setting in pack.wardrobeSet)
            {
                slots[setting.slot] = setting.recipe;
            }
        }

        return slots;
    }

    private static SortedDictionary<string, string> RecipeColours(string recipe)
    {
        SortedDictionary<string, string> colours = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(recipe))
        {
            return colours;
        }

        UMATextRecipe.DCSUniversalPackRecipe pack = UMATextRecipe.PackedLoadDCS(UMAContextBase.Instance, recipe);
        if (pack?.sharedColors != null)
        {
            foreach (OverlayColorData colour in pack.sharedColors)
            {
                if (colour != null && !string.IsNullOrEmpty(colour.name))
                {
                    colours[colour.name] = ColourText(colour);
                }
            }
        }

        return colours;
    }

    private static string ColourText(OverlayColorData colour)
    {
        string main = colour.channelMask != null && colour.channelMask.Length > 0 ? ColorUtility.ToHtmlStringRGBA(colour.channelMask[0]) : "-";
        string additive = colour.channelAdditiveMask != null && colour.channelAdditiveMask.Length > 0 ? ColorUtility.ToHtmlStringRGBA(colour.channelAdditiveMask[0]) : "-";
        return main + "/" + additive;
    }

    /// <summary>Each wardrobe slot and colour where a look and what an avatar wears differ (empty: none).</summary>
    private static List<string> LookDifferences(PlayerLook look, DynamicCharacterAvatar avatar)
    {
        List<string> differs = new List<string>();
        if (look == null || avatar == null)
        {
            return differs;
        }

        SortedDictionary<string, string> want = RecipeSlots(look.Wardrobe);
        SortedDictionary<string, string> worn = AvatarSlots(avatar);
        foreach (string slot in want.Keys.Union(worn.Keys).OrderBy(s => s, StringComparer.Ordinal))
        {
            want.TryGetValue(slot, out string a);
            worn.TryGetValue(slot, out string b);
            if (!string.Equals(a, b, StringComparison.Ordinal))
            {
                differs.Add($"slot {slot}: look {a ?? "none"}, wears {b ?? "none"}");
            }
        }

        SortedDictionary<string, string> wantColours = RecipeColours(look.Color);
        foreach (KeyValuePair<string, string> pair in RecipeColours(look.Wardrobe))
        {
            wantColours[pair.Key] = pair.Value; // the wardrobe's colours are applied last
        }

        SortedDictionary<string, string> wornColours = AvatarColours(avatar);
        foreach (string name in wantColours.Keys)
        {
            wornColours.TryGetValue(name, out string b);
            if (!SameColour(wantColours[name], b))
            {
                differs.Add($"colour {name}: look {wantColours[name]}, wears {b ?? "none"}");
            }
        }

        return differs;
    }

    /// <summary>
    /// Two colours as <see cref="ColourText"/> writes them, equal to within 1 of 255 per channel: a recipe stores colours as
    /// bytes, so a colour that went through one can come back one step off.
    /// </summary>
    private static bool SameColour(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return true;
        }

        if (a == null || b == null || a.Length != b.Length)
        {
            return false;
        }

        for (int i = 0; i < a.Length; i += 2)
        {
            if (a[i] == '/' || b[i] == '/')
            {
                if (a[i] != b[i])
                {
                    return false;
                }

                i -= 1; // the separator is one character
                continue;
            }

            if (i + 1 >= a.Length || !int.TryParse(a.Substring(i, 2), System.Globalization.NumberStyles.HexNumber, null, out int x) ||
                !int.TryParse(b.Substring(i, 2), System.Globalization.NumberStyles.HexNumber, null, out int y) || Math.Abs(x - y) > 1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The recipes this player's wardrobe offers per slot, and the colour choices.</summary>
    private static object LookOptions()
    {
        CharacterCustomisationManager customisation = Singleton<CharacterCustomisationManager>.Instance;
        return new
        {
            slots = WardrobeRecipes().GroupBy(r => r.wardrobeSlot).OrderBy(g => g.Key)
                .ToDictionary(g => g.Key, g => g.Select(r => r.name).Distinct().OrderBy(n => n).ToList()),
            hair = customisation.GetHairColours().Select((c, i) => $"{i}: {c.name}").ToList(),
            eyes = customisation.GetEyeColours().Select((c, i) => $"{i}: {c.name}").ToList(),
            skin = customisation.GetSkinColours().Select((c, i) => $"{i}: {c.name}{(c.AssociatedRecipe != null ? " (" + c.AssociatedRecipe.name + ")" : "")}").ToList(),
            personalities = customisation.PersonalityConfigs.Select(p => p.name).ToList(),
        };
    }

    /// <summary>Every wearable recipe in this player's wardrobe inventory (what the wardrobe's screens offer).</summary>
    private static List<UMATextRecipe> WardrobeRecipes()
    {
        List<UMATextRecipe> recipes = new List<UMATextRecipe>();
        foreach (Item item in Singleton<TotS.Inventory.InventoryManager>.Instance.Wardrobe.Items)
        {
            WearableAspect wearable = item?.GetAspect<WearableAspect>();
            if (wearable != null && wearable.WardrobeRecipe != null)
            {
                recipes.Add(wearable.WardrobeRecipe);
            }
        }

        return recipes;
    }

    // ---- multiplayer_test_look ----

    /// <summary>Dresses every remote hobbit again in the look it has, <paramref name="count"/> times, and reports its mesh.</summary>
    private static async Task<string> TestRedress(int count, JObject args)
    {
        if (count < 1 || count > 20)
        {
            throw new ArgumentException("redress is 1 to 20");
        }

        if (args["oneBuild"] != null)
        {
            PlayerLook.OneBuild = Bool(args, "oneBuild");
        }

        if (args["settle"] != null)
        {
            PlayerLook.Settle = Bool(args, "settle");
        }

        float gap = Mathf.Clamp((float)(Number(args, "gap") ?? 0), 0f, 5f);
        bool withLocal = Bool(args, "local");
        TotS.Player local = TotS.PlayerManager.TryGetActivePlayer(out TotS.Player own) ? own : null;
        PlayerLook localLook = withLocal && local != null ? PlayerLook.FromHobbit(local, TotS.PlayerManager.Instance.PlayerName, "hobbit") : null;
        List<RemotePlayer> remotes = RemotePlayer.All.Where(r => r != null && r.Look != null).ToList();
        for (int i = 0; i < count; i++)
        {
            foreach (RemotePlayer remote in remotes)
            {
                remote.Dress(remote.Look, force: true);
            }

            // In the same frame: this game's own hobbit dressed again in what it wears (two avatars building at once)
            localLook?.ApplyTo(local);

            if (gap > 0f && i < count - 1)
            {
                await UniTask.Delay(TimeSpan.FromSeconds(gap), ignoreTimeScale: true);
            }
        }

        await UniTask.Delay(TimeSpan.FromSeconds(4), ignoreTimeScale: true);
        return Json(new
        {
            oneBuild = PlayerLook.OneBuild,
            settle = PlayerLook.Settle,
            dresses = count,
            local = local == null ? null : Safe(() => AvatarDetail(local, false)),
            remotes = remotes.Select(r => new
            {
                name = r.name,
                differs = Safe(() => LookDifferences(r.Look, r.GetComponent<TotS.Player>().PlayerHub.DynamicCharacterAvatar)),
                wearing = Safe(() => AvatarDetail(r.GetComponent<TotS.Player>(), false)),
            }).ToList(),
        });
    }

    private static async Task<string> TestLookTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (!TotS.PlayerManager.TryGetActivePlayer(out TotS.Player hobbit) || hobbit == null)
        {
            throw new InvalidOperationException("no hobbit: load a world first");
        }

        int? redress = Int(args, "redress");
        if (redress != null)
        {
            return await TestRedress(redress.Value, args);
        }

        CharacterCustomisationManager customisation = Singleton<CharacterCustomisationManager>.Instance;
        string slot = Str(args, "slot");
        string recipeName = Str(args, "recipe");
        string weight = Str(args, "weight");
        if (weight != null)
        {
            slot = "Weight";
            recipeName = weight;
        }

        if ((slot == null) != (recipeName == null))
        {
            throw new ArgumentException("slot and recipe go together (or weight alone)");
        }

        // Find everything first: a bad argument changes nothing
        UMATextRecipe recipe = null;
        bool emptySlot = false;
        if (slot != null)
        {
            if (string.Equals(recipeName, "none", StringComparison.OrdinalIgnoreCase))
            {
                emptySlot = true;
            }
            else
            {
                List<UMATextRecipe> forSlot = WardrobeRecipes().Where(r => string.Equals(r.wardrobeSlot, slot, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
                List<UMATextRecipe> matches = forSlot.Where(r => r.name.IndexOf(recipeName, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (matches.Count == 0)
                {
                    throw new ArgumentException($"this player's wardrobe has no recipe '{recipeName}' for slot {slot}; it has: {string.Join(", ", forSlot.Select(r => r.name))}");
                }

                recipe = matches.FirstOrDefault(r => string.Equals(r.name, recipeName, StringComparison.OrdinalIgnoreCase)) ?? matches[0];
            }
        }

        string colourSlot = Str(args, "colour");
        CustomisationColor colour = null;
        if (colourSlot != null)
        {
            CustomisationColor[] choices = colourSlot switch
            {
                "Hair" => customisation.GetHairColours(),
                "Eyes" => customisation.GetEyeColours(),
                "Skin" => customisation.GetSkinColours(),
                _ => throw new ArgumentException("colour is Hair, Eyes or Skin"),
            };
            int index = Int(args, "colourIndex") ?? throw new ArgumentException("colour needs colourIndex");
            if (index < 0 || index >= choices.Length)
            {
                throw new ArgumentException($"colourIndex is 0 to {choices.Length - 1} for {colourSlot}");
            }

            colour = choices[index];
        }

        PersonalityConfig personality = null;
        string personalityName = Str(args, "personality");
        if (personalityName != null)
        {
            personality = customisation.PersonalityConfigs.FirstOrDefault(p => p.name.IndexOf(personalityName, StringComparison.OrdinalIgnoreCase) >= 0)
                          ?? throw new ArgumentException($"no personality '{personalityName}'; there are: {string.Join(", ", customisation.PersonalityConfigs.Select(p => p.name))}");
        }

        string firstName = Str(args, "firstName");
        string lastName = Str(args, "lastName");
        bool close = args["close"] == null || Bool(args, "close");
        bool discard = Bool(args, "discard");
        float wait = Mathf.Clamp((float)(Number(args, "wait") ?? 1.5), 0f, 10f);

        List<string> steps = new List<string>();
        float started = Time.realtimeSinceStartup;
        if (!customisation.IsCustomisingCharacter)
        {
            customisation.OpenWardrobe();
            steps.Add("opened the wardrobe (OpenWardrobe)");
            await UniTask.WaitUntil(() => customisation.IsCustomisingCharacter && Object.FindObjectOfType<BaseCustomisationUIScreen>() != null)
                .Timeout(TimeSpan.FromSeconds(8));
            await UniTask.Delay(TimeSpan.FromSeconds(1), ignoreTimeScale: true);
            steps.Add($"its screen is up after {Time.realtimeSinceStartup - started:0.0} s");
        }

        if (slot != null)
        {
            customisation.EquipRecipe(emptySlot ? slot : recipe.wardrobeSlot, emptySlot ? null : recipe);
            steps.Add(emptySlot ? $"emptied slot {slot}" : $"put {recipe.name} in slot {recipe.wardrobeSlot} (EquipRecipe)");
        }

        if (colour != null)
        {
            if (colour.AssociatedRecipe != null)
            {
                customisation.EquipRecipe(colourSlot, colour.AssociatedRecipe, updateDependencies: true);
                steps.Add($"{colourSlot} colour {colour.name}: its recipe {colour.AssociatedRecipe.name} (EquipRecipe with dependencies)");
            }
            else
            {
                customisation.EquipColor(colourSlot, colour.CustomisationUmaColor);
                steps.Add($"{colourSlot} colour {colour.name} (EquipColor)");
            }
        }

        if (personality != null)
        {
            customisation.ApplyPersonality(personality);
            steps.Add("personality " + personality.name);
        }

        if (firstName != null || lastName != null)
        {
            PlayerName current = TotS.PlayerManager.Instance.PlayerName;
            PlayerName name = new PlayerName(current)
            {
                FirstName = firstName != null ? new Name(firstName, PlayerNameAssignedType.Manual) : current.FirstName,
                LastName = lastName != null ? new Name(lastName, PlayerNameAssignedType.Manual) : current.LastName,
            };
            TotS.PlayerManager.Instance.SetPlayerName(name);
            steps.Add($"named '{HobbitNameText(name)}' (SetPlayerName)");
        }

        await UniTask.Delay(TimeSpan.FromSeconds(wait), ignoreTimeScale: true);

        if (close || discard)
        {
            if (customisation.CharacterCustomisationGameState.m_CurrentMode != CharacterCustomisationGameState.CustomisationMode.Base)
            {
                customisation.CharacterCustomisationGameState.ChangeMode(CharacterCustomisationGameState.CustomisationMode.Base);
                await UniTask.DelayFrame(3);
            }

            BaseCustomisationUIScreen screen = Object.FindObjectOfType<BaseCustomisationUIScreen>();
            if (screen == null)
            {
                steps.Add("no wardrobe screen to close: CloseWardrobe directly");
                if (discard)
                {
                    customisation.DiscardChanges();
                }

                customisation.CloseWardrobe();
            }
            else
            {
                // What the screen's Back does once its fade-out ends (the changes prompt answered Save or Discard)
                screen.m_DiscardChanges = discard;
                screen.OnExitFadeOutComplete(false);
                steps.Add(discard ? "closed discarding the changes (the screen's discard)" : "saved and closed (the screen's Back: autosave, CloseWardrobe)");
            }

            await UniTask.Delay(TimeSpan.FromSeconds(1.5), ignoreTimeScale: true);
        }

        return Json(new
        {
            steps,
            wardrobeOpen = customisation.IsCustomisingCharacter,
            hobbitName = Safe(() => HobbitNameText(TotS.PlayerManager.Instance.PlayerName)),
            wearing = Safe(() => AvatarDetail(hobbit, false)),
            lookSent = PlayerLookService.Local?.Sent,
        });
    }
}
