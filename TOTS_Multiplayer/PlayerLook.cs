using System;
using System.IO;
using System.Linq;
using System.Text;
using ProtoBuf;
using TotS;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// How a player's hobbit looks (backlog G-08): the three UMA recipes the game saves for its hobbit (body shape, clothes,
/// colours), its personality, and the hobbit's own name. The same strings the game's <c>PlayerManager</c> keeps in its
/// "Player" save block and applies with <c>DynamicCharacterArt.Set*JSON</c>.
/// <para>
/// Each player owns their look. A player who joins someone else's world takes it from one of their own saves
/// (<see cref="ReadFromSave"/>, the <c>Multiplayer / Appearance Save</c> config entry), wears it in the host's world
/// (<c>PlayerManager_Patches</c>) and sends it to the others (<c>PlayerLookService</c>); the host keeps it in that
/// player's record. See docs/systems/10-remote-players.md, Appearance.
/// </para>
/// </summary>
public sealed class PlayerLook
{
    private const byte LayoutVersion = 1;

    /// <summary>The longest look accepted from the network, unpacked (a hobbit's three recipes come to a few KB).</summary>
    private const int MaxRawBytes = 256 * 1024;

    /// <summary>Where it came from, for logs and multiplayer_status: "save &lt;name&gt;", "hobbit", "default".</summary>
    public string Source = "";

    /// <summary>The hobbit's name (the player's name in the game's dialogue). Null: not known.</summary>
    public PlayerName HobbitName;

    public string DNA = "";
    public string Wardrobe = "";
    public string Color = "";
    public string Personality = "";

    /// <summary>Has recipes to apply (a record made for a player before their look arrived has none).</summary>
    public bool HasRecipes => !string.IsNullOrEmpty(DNA) || !string.IsNullOrEmpty(Wardrobe) || !string.IsNullOrEmpty(Color);

    public string HobbitNameText => HobbitName == null ? null : (HobbitName.FirstName?.Value + " " + HobbitName.LastName?.Value).Trim();

    /// <summary>This look with another hobbit name (A-17: a rename).</summary>
    public PlayerLook WithName(PlayerName name) => new PlayerLook
    {
        Source = Source,
        HobbitName = name == null ? null : new PlayerName(name),
        DNA = DNA,
        Wardrobe = Wardrobe,
        Color = Color,
        Personality = Personality,
    };

    /// <summary>The same three recipes and personality (where the look came from and the name aside).</summary>
    public bool SameRecipes(PlayerLook other) =>
        other != null && DNA == other.DNA && Wardrobe == other.Wardrobe && Color == other.Color && Personality == other.Personality;

    /// <summary>
    /// A hobbit's name as the game shows it (<c>PlayerManager.GetPlayerFullNameLocalized</c>'s way: a name picked from the
    /// game's lists is localised, a typed one is shown as typed). With <paramref name="sanitise"/> a typed name is wrapped
    /// so that TextMesh Pro shows it as text, never as markup. Null for no name.
    /// </summary>
    public static string DisplayName(PlayerName name, bool sanitise)
    {
        if (name == null)
        {
            return null;
        }

        string first = name.FirstName != null ? name.FirstName.LocalizedValue("PLAYER_FIRSTNAME_DEFAULT", sanitise) : "";
        string last = name.LastName != null ? name.LastName.LocalizedValue("PLAYER_LASTNAME_DEFAULT", sanitise) : "";
        return (first + " " + last).Trim();
    }

    public override string ToString() =>
        $"{Source} (hobbit '{HobbitNameText}', personality '{Personality}', recipes {DNA?.Length ?? 0}/{Wardrobe?.Length ?? 0}/{Color?.Length ?? 0} chars)";

    // ---- from and to a hobbit ----

    /// <summary>The look a hobbit has now, read the way the game's save writer reads it.</summary>
    public static PlayerLook FromHobbit(Player hobbit, PlayerName hobbitName, string source)
    {
        DynamicCharacterArt art = hobbit.PlayerHub.DynamicCharacterArt;
        return new PlayerLook
        {
            Source = source ?? "hobbit",
            HobbitName = hobbitName == null ? null : new PlayerName(hobbitName),
            DNA = art.GetDNAJSON() ?? "",
            Wardrobe = art.GetWardrobeJSON() ?? "",
            Color = art.GetColorJSON() ?? "",
            Personality = art.GetPersonalityName() ?? "",
        };
    }

    /// <summary>The look in a player record read from a save (null when it has none).</summary>
    public static PlayerLook FromPlayerData(PlayerManager.PlayerData data, string source)
    {
        if (data == null)
        {
            return null;
        }

        PlayerLook look = new PlayerLook
        {
            Source = source,
            HobbitName = data.PlayerName,
            DNA = data.DNAJSON ?? "",
            Wardrobe = data.WardrobeJSON ?? "",
            Color = data.ColorJSON ?? "",
            Personality = data.Personality ?? "",
        };
        return look.HasRecipes ? look : null;
    }

    /// <summary>
    /// The hobbit the game makes when it has no look to give it (<c>Player.LoadDefaultHobbit</c>'s recipe: a red-haired
    /// hobbit in a brown dress). Null if the prefab has no default recipe.
    /// </summary>
    public static PlayerLook Default(Player hobbit)
    {
        string recipe = hobbit != null && hobbit.m_DefaultUmaRecipe != null ? hobbit.m_DefaultUmaRecipe.recipeString : null;
        if (string.IsNullOrEmpty(recipe))
        {
            return null;
        }

        // A whole character recipe: each of the three loads takes its own part of it
        return new PlayerLook { Source = "default", DNA = recipe, Wardrobe = recipe, Color = recipe };
    }

    /// <summary>Writes this look into a player record, as the game's reader would have filled it.</summary>
    public void CopyTo(PlayerManager.PlayerData data)
    {
        data.DNAJSON = DNA;
        data.WardrobeJSON = Wardrobe;
        data.ColorJSON = Color;
        data.Personality = Personality;
        if (HobbitName != null)
        {
            data.PlayerName = new PlayerName(HobbitName);
        }
    }

    /// <summary>
    /// Dresses a hobbit in this look, in the order the game's <c>PlayerManager.UpdatePlayerFromSave</c> uses. A look the
    /// avatar cannot load leaves the default hobbit, as the game does.
    /// </summary>
    public bool ApplyTo(Player hobbit) => ApplyTo(hobbit, OneBuild);

    /// <summary>
    /// TEST AID (BUG-71): false dresses with one UMA build per recipe, as before the fix, to compare. In memory only
    /// (<c>multiplayer_test_look {redress, oneBuild}</c>).
    /// </summary>
    internal static bool OneBuild = true;

    /// <summary>
    /// BUG-71. Each of the three loads builds the avatar, and a UMA build first loads the recipes' assets (Addressables)
    /// and builds once they are in, from what the avatar held when it was asked for: builds asked for together finish in
    /// no set order. The first load (<c>SetColorJSON</c>, the game's own call) passes UMA no load flags, which UMA takes as
    /// "load everything" from the colours recipe; its wardrobe set is empty, so UMA clears the wardrobe and puts the
    /// avatar's default wardrobe on (<c>DynamicCharacterAvatar.ImportSettings</c>, <c>LoadDefaultWardrobe</c>) and builds
    /// that; the DNA load builds it again; only the wardrobe load builds the look. When a default build finished last the
    /// hobbit showed the default hobbit while its avatar held the right look (seen: 15,720 vertices for 14,509). With
    /// <paramref name="oneBuild"/> building is held off for the three loads and the avatar is built once, from all of it.
    /// </summary>
    public bool ApplyTo(Player hobbit, bool oneBuild)
    {
        if (hobbit == null || !HasRecipes)
        {
            return false;
        }

        DynamicCharacterArt art = hobbit.PlayerHub.DynamicCharacterArt;
        UMA.CharacterSystem.DynamicCharacterAvatar avatar = hobbit.PlayerHub.DynamicCharacterAvatar;
        bool holdBuild = oneBuild && avatar != null && avatar.BuildCharacterEnabled;
        try
        {
            if (holdBuild)
            {
                avatar.BuildCharacterEnabled = false;
            }

            art.SetColorJSON(Color);
            art.SetDNAJSON(DNA);
            art.SetWardrobeJSON(Wardrobe);
            if (!string.IsNullOrEmpty(Personality))
            {
                art.SetPersonalityName(Personality);
            }

            return true;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Debug.LogError($"[PlayerLook] Could not dress hobbit {hobbit.name} in look {this}. It gets the default look.");
            hobbit.LoadDefaultHobbit();
            return false;
        }
        finally
        {
            if (holdBuild)
            {
                // Building on again builds the avatar once, from everything loaded above (UMA's own setter)
                avatar.BuildCharacterEnabled = true;
            }

            SettleBuild(hobbit, "dressed in " + Source);
        }
    }

    // ---- the settle build (BUG-71) ----

    /// <summary>TEST AID (BUG-71): false skips the settle build, to compare. In memory only.</summary>
    internal static bool Settle = true;

    /// <summary>Settle builds made since the game started, for multiplayer_look.</summary>
    internal static int SettleBuilds { get; private set; }

    /// <summary>The last settle build, for multiplayer_look.</summary>
    internal static string LastSettle { get; private set; } = "";

    private const float SettleTimeoutSeconds = 15f;

    // The newest settle asked for per avatar: an older one still waiting gives way to it
    private static readonly System.Collections.Generic.Dictionary<int, int> s_SettleVersions = new System.Collections.Generic.Dictionary<int, int>();

    /// <summary>
    /// BUG-71. A UMA build loads the recipes' assets first and builds when they are in, from what the avatar held when the
    /// build was asked for; builds asked for close together finish in no set order, and the last to finish is what shows.
    /// A hobbit is built more than once around a dress: a new hobbit's own first build and the game's default look
    /// (<c>Player.Activate</c>), the game's three loads at a world's read (<c>UpdatePlayerFromSave</c>), a look that
    /// arrives while the last one is still building. Seen: a hobbit left showing the default wardrobe's mesh while its
    /// avatar held its own look, a joiner's own hobbit after its load among them. Once every build UMA has for this avatar is done,
    /// this builds it once more from what it holds, so the last build to finish is the right one.
    /// </summary>
    public static void SettleBuild(Player hobbit, string why)
    {
        UMA.CharacterSystem.DynamicCharacterAvatar avatar = hobbit != null && hobbit.PlayerHub != null ? hobbit.PlayerHub.DynamicCharacterAvatar : null;
        if (!Settle || avatar == null || !Application.isPlaying)
        {
            return;
        }

        int key = avatar.GetInstanceID();
        s_SettleVersions.TryGetValue(key, out int version);
        s_SettleVersions[key] = ++version;
        SettleWhenIdle(avatar, key, version, hobbit.name + ": " + why).Forget();
    }

    /// <summary>Builds still waiting for their assets on this avatar (UMA keeps them in a private queue).</summary>
    internal static int PendingBuilds(UMA.CharacterSystem.DynamicCharacterAvatar avatar)
    {
        try
        {
            return HarmonyLib.Traverse.Create(avatar).Field("LoadQueue").Property("Count").GetValue<int>();
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static async Cysharp.Threading.Tasks.UniTaskVoid SettleWhenIdle(UMA.CharacterSystem.DynamicCharacterAvatar avatar, int key, int version, string why)
    {
        try
        {
            float started = Time.realtimeSinceStartup;

            // Let the builds just asked for start, then wait until UMA has none left for this avatar
            await Cysharp.Threading.Tasks.UniTask.DelayFrame(2);
            while (avatar != null && Time.realtimeSinceStartup - started < SettleTimeoutSeconds &&
                   (PendingBuilds(avatar) > 0 || avatar.UpdatePending() ||
                    avatar.umaData != null && avatar.umaData.umaGenerator != null && avatar.umaData.umaGenerator.updateProcessing(avatar.umaData)))
            {
                await Cysharp.Threading.Tasks.UniTask.DelayFrame(1);
            }

            if (avatar == null || !s_SettleVersions.TryGetValue(key, out int newest) || newest != version)
            {
                return; // gone, or a newer settle will build it
            }

            s_SettleVersions.Remove(key);
            if (!avatar.BuildCharacterEnabled)
            {
                return; // something is holding its builds back: it builds when it lets go
            }

            avatar.BuildCharacter(RestoreDNA: true, !avatar.BundleCheck);
            SettleBuilds++;
            LastSettle = $"{why}, built again {Time.realtimeSinceStartup - started:0.00} s after";
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[PlayerLook] Settle build failed ({why}): {e.Message}");
        }
    }

    // ---- on the network ----

    /// <summary>[raw length: int32][deflated: [layout version: byte][source][has name: bool][first, type, last, type][DNA][wardrobe][colour][personality]]</summary>
    public byte[] Serialize()
    {
        byte[] raw;
        using (MemoryStream stream = new MemoryStream())
        {
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(LayoutVersion);
                writer.Write(Source ?? "");
                writer.Write(HobbitName != null);
                if (HobbitName != null)
                {
                    writer.Write(HobbitName.FirstName?.Value ?? "");
                    writer.Write((int)(HobbitName.FirstName?.AssignedType ?? PlayerNameAssignedType.Manual));
                    writer.Write(HobbitName.LastName?.Value ?? "");
                    writer.Write((int)(HobbitName.LastName?.AssignedType ?? PlayerNameAssignedType.Manual));
                }

                writer.Write(DNA ?? "");
                writer.Write(Wardrobe ?? "");
                writer.Write(Color ?? "");
                writer.Write(Personality ?? "");
            }

            raw = stream.ToArray();
        }

        byte[] packed = RealtimeService.SnapshotTransfer.Compress(raw);
        byte[] result = new byte[4 + packed.Length];
        BitConverter.GetBytes(raw.Length).CopyTo(result, 0);
        packed.CopyTo(result, 4);
        return result;
    }

    public static PlayerLook Deserialize(byte[] data)
    {
        if (data == null || data.Length < 4)
        {
            throw new InvalidDataException("A look needs at least 4 bytes");
        }

        int rawLength = BitConverter.ToInt32(data, 0);
        if (rawLength <= 0 || rawLength > MaxRawBytes)
        {
            throw new InvalidDataException($"A look of {rawLength} bytes is out of range");
        }

        byte[] packed = new byte[data.Length - 4];
        Array.Copy(data, 4, packed, 0, packed.Length);
        byte[] raw = RealtimeService.SnapshotTransfer.Decompress(packed, rawLength);
        using (BinaryReader reader = new BinaryReader(new MemoryStream(raw), Encoding.UTF8))
        {
            byte version = reader.ReadByte();
            if (version != LayoutVersion)
            {
                throw new InvalidDataException($"Look layout version {version} is not known here (this version reads {LayoutVersion})");
            }

            PlayerLook look = new PlayerLook();
            look.Source = reader.ReadString();
            if (reader.ReadBoolean())
            {
                look.HobbitName = new PlayerName
                {
                    FirstName = new Name(reader.ReadString(), (PlayerNameAssignedType)reader.ReadInt32()),
                    LastName = new Name(reader.ReadString(), (PlayerNameAssignedType)reader.ReadInt32()),
                };
            }

            look.DNA = reader.ReadString();
            look.Wardrobe = reader.ReadString();
            look.Color = reader.ReadString();
            look.Personality = reader.ReadString();
            return look;
        }
    }

    // ---- from a save file ----

    /// <summary>
    /// Reads the hobbit of one of this player's saves from disk: the "Player" block the game wrote for it, without loading
    /// the save. <paramref name="saveName"/> is a save's name in the game's save list (its file name without .tots);
    /// empty means the save Continue would load. Nothing is changed: not even which save counts as the most recent.
    /// </summary>
    public static PlayerLook ReadFromSave(string saveName, out string error)
    {
        error = null;
        try
        {
            SaveGameManager.SaveFileSystemWin32.SaveFileWin32 file = SaveFileReader.Find(saveName, out error);
            if (file == null)
            {
                return null;
            }

            byte[] block = SaveFileReader.ReadSystemBlock(file, "Player");
            if (block == null)
            {
                error = $"save '{file.DisplayName}' has no Player block";
                return null;
            }

            PlayerLook look = ReadPlayerBlock(block);
            if (look == null || !look.HasRecipes)
            {
                error = $"the Player block of save '{file.DisplayName}' has no look";
                return null;
            }

            look.Source = "save " + file.DisplayName;
            return look;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            error = $"reading save '{saveName}' failed: {e.GetType().Name}: {e.Message}";
            return null;
        }
    }

    /// <summary>The game's "Player" block: [system version: int32][the game's own record, length-prefixed].</summary>
    private static PlayerLook ReadPlayerBlock(byte[] block)
    {
        using (MemoryStream stream = new MemoryStream(block))
        {
            int version;
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                version = reader.ReadInt32();
            }

            switch (version)
            {
                case 2:
                {
                    PlayerManager.PersistentDataV2 data = Serializer.DeserializeWithLengthPrefix<PlayerManager.PersistentDataV2>(stream, PrefixStyle.Fixed32);
                    return new PlayerLook
                    {
                        HobbitName = data.PlayerName,
                        DNA = data.DNAJSON ?? "",
                        Wardrobe = data.WardrobeJSON ?? "",
                        Color = data.ColorJSON ?? "",
                        Personality = data.Personality ?? "",
                    };
                }
                case 1:
                {
                    PlayerManager.PersistentDataV1 data = Serializer.DeserializeWithLengthPrefix<PlayerManager.PersistentDataV1>(stream, PrefixStyle.Fixed32);
                    return new PlayerLook
                    {
                        HobbitName = new PlayerName
                        {
                            FirstName = new Name(data.FirstName, PlayerNameAssignedType.Manual),
                            LastName = new Name(data.LastName, PlayerNameAssignedType.Manual),
                        },
                        DNA = data.DNAJSON ?? "",
                        Wardrobe = data.WardrobeJSON ?? "",
                        Color = data.ColorJSON ?? "",
                        Personality = data.Personality ?? "",
                    };
                }
                default:
                    throw new InvalidDataException($"Player block version {version} is not known here");
            }
        }
    }
}
