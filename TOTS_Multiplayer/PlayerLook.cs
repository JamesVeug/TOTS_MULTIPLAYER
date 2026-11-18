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
    public bool ApplyTo(Player hobbit)
    {
        if (hobbit == null || !HasRecipes)
        {
            return false;
        }

        DynamicCharacterArt art = hobbit.PlayerHub.DynamicCharacterArt;
        try
        {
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
            SaveGameManager saves = SaveGameManager.Instance;
            if (saves == null || saves.FileSystem == null)
            {
                error = "the game's save manager is not there";
                return null;
            }

            SaveGameManager.ISaveFile file;
            if (string.IsNullOrWhiteSpace(saveName))
            {
                file = saves.FileSystem.GetMostRecentSaveFile();
                if (file == null)
                {
                    error = "there is no save Continue would load";
                    return null;
                }
            }
            else
            {
                saveName = saveName.Trim();
                if (saveName.EndsWith(".tots", StringComparison.OrdinalIgnoreCase))
                {
                    saveName = saveName.Substring(0, saveName.Length - ".tots".Length);
                }

                file = saves.FileSystem.GetFiles().FirstOrDefault(f => string.Equals(f.DisplayName, saveName, StringComparison.OrdinalIgnoreCase));
                if (file == null)
                {
                    error = $"no save named '{saveName}' (names are the save files' names without .tots)";
                    return null;
                }
            }

            // Only the PC's file system keeps saves as files. The game's own reader (ISaveFile.AsyncRead) is not used:
            // it would make this save the one Continue loads.
            if (!(file is SaveGameManager.SaveFileSystemWin32.SaveFileWin32 win32))
            {
                error = $"saves on this platform ({file.GetType().Name}) are not files this mod can read";
                return null;
            }

            byte[] block = ReadSystemBlock(file, win32.m_FilePath, "Player");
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

    /// <summary>One save system's block, in the layout the game's save writer uses after the file's metadata.</summary>
    private static byte[] ReadSystemBlock(SaveGameManager.ISaveFile file, string path, string key)
    {
        using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            file.SkipMetaData(stream);
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    string blockKey = reader.ReadString();
                    int length = reader.ReadInt32();
                    if (blockKey == key)
                    {
                        return reader.ReadBytes(length);
                    }

                    stream.Seek(length, SeekOrigin.Current);
                }
            }
        }

        return null;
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
