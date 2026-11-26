using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// BACKLOG 4.9 (F-42): what a game is built from, compared at a join. Two different builds in one room desync silently
/// (packet layouts, save blocks, world actions), so the host refuses a joiner whose mod, game or other mods differ, and a
/// joiner refuses a host whose snapshot says the same (or says nothing: an older version of the mod). Decided by the user,
/// 2026-11-22: the same version of the game and of every mod is required.
/// <list type="bullet">
/// <item><b>The mod:</b> its version and a build hash of the module version IDs of its assemblies (this plugin, the
/// RealtimeService contracts, both transports and the Photon SDK). A module version ID changes with any change to an
/// assembly's code and is the same for the same file, so two players with the same release match and two development
/// builds of different code do not, whatever the version number says.</item>
/// <item><b>The game:</b> <c>Application.version</c> and the module version ID of <c>Assembly-CSharp</c> (a patch that
/// keeps the version string).</item>
/// <item><b>Other plugins</b> (BepInEx's loaded plugins but this one, by GUID and version; the TOTS_Control dev tool left
/// out): one a game has that the other lacks, or has in another version, refuses the join too (the user, 2026-11-22).</item>
/// </list>
/// </summary>
public sealed class BuildIdentity
{
    private const byte Format = 1;

    private static readonly string[] ModAssemblies = { "Multiplayer", "RealtimeService", "PhotonServiceLayer", "SteamServiceLayer", "HostRelayLayer", "DirectServiceLayer", "Photon" };

    // Development tools players do not have, so a difference in them means nothing
    private static readonly string[] IgnoredPluginNames = { "TOTS_Control" };

    public string ModVersion = "";
    public string ModBuild = "";
    public string GameVersion = "";
    public string GameBuild = "";
    public List<string> Plugins = new();

    private static BuildIdentity s_Local;

    /// <summary>This game's identity (worked out once).</summary>
    public static BuildIdentity Local => s_Local ??= Make();

    /// <summary>TEST AID (multiplayer_test_build): false makes a host let any joiner through, so the joiner's own check runs.</summary>
    public static bool HostCheckEnabled { get; set; } = true;

    private static string s_TestModBuild;
    private static string s_TestPlugin;

    /// <summary>TEST AID: this game claims another mod build (null: its real one again).</summary>
    public static void TestSetModBuild(string modBuild)
    {
        s_TestModBuild = string.IsNullOrEmpty(modBuild) ? null : modBuild;
        s_Local = Make();
    }

    /// <summary>TEST AID: this game claims one more mod ("GUID@version"; null: its real ones again).</summary>
    public static void TestSetExtraPlugin(string plugin)
    {
        s_TestPlugin = string.IsNullOrEmpty(plugin) ? null : plugin;
        s_Local = Make();
    }

    private static BuildIdentity Make()
    {
        Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
        Assembly Find(string name) => loaded.FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));

        IEnumerable<string> modIds = ModAssemblies.Select(n => n + "=" + (Find(n)?.ManifestModule.ModuleVersionId.ToString("N") ?? "missing"));
        Assembly game = Find("Assembly-CSharp");
        List<string> plugins = new List<string>();
        try
        {
            foreach (BepInEx.PluginInfo info in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
            {
                if (info?.Metadata == null || info.Metadata.GUID == Plugin.PLUGIN_GUID || IgnoredPluginNames.Contains(info.Metadata.Name))
                {
                    continue;
                }

                plugins.Add($"{info.Metadata.GUID}@{info.Metadata.Version}");
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[BuildIdentity] Could not list the plugins: " + e.Message);
        }

        if (s_TestPlugin != null)
        {
            plugins.Add(s_TestPlugin);
        }

        plugins.Sort(StringComparer.Ordinal);
        return new BuildIdentity
        {
            ModVersion = Plugin.PLUGIN_VERSION,
            ModBuild = s_TestModBuild ?? ShortHash(string.Join(";", modIds)),
            GameVersion = Application.version ?? "",
            GameBuild = game != null ? game.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 8) : "missing",
            Plugins = plugins,
        };
    }

    private static string ShortHash(string text)
    {
        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
        return BitConverter.ToString(hash, 0, 4).Replace("-", "").ToLowerInvariant();
    }

    public byte[] ToBytes()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            Write(writer);
        }

        return stream.ToArray();
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(Format);
        writer.Write(ModVersion);
        writer.Write(ModBuild);
        writer.Write(GameVersion);
        writer.Write(GameBuild);
        writer.Write(Plugins.Count);
        foreach (string plugin in Plugins)
        {
            writer.Write(plugin);
        }
    }

    /// <summary>Reads an identity; false (and null) when there is none or it is not one this version reads.</summary>
    public static bool TryRead(BinaryReader reader, out BuildIdentity identity)
    {
        identity = null;
        try
        {
            if (reader.BaseStream.Position >= reader.BaseStream.Length || reader.ReadByte() != Format)
            {
                return false;
            }

            BuildIdentity read = new BuildIdentity
            {
                ModVersion = reader.ReadString(),
                ModBuild = reader.ReadString(),
                GameVersion = reader.ReadString(),
                GameBuild = reader.ReadString(),
            };
            int count = reader.ReadInt32();
            for (int i = 0; i < count && i < 1000; i++)
            {
                read.Plugins.Add(reader.ReadString());
            }

            identity = read;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool TryRead(byte[] data, out BuildIdentity identity)
    {
        identity = null;
        if (data == null || data.Length == 0)
        {
            return false;
        }

        using BinaryReader reader = new BinaryReader(new MemoryStream(data));
        return TryRead(reader, out identity);
    }

    /// <summary>Why two games cannot play together (the mod, the game or another mod differs), or null when they can.</summary>
    public static string Mismatch(BuildIdentity host, BuildIdentity joiner)
    {
        if (host == null || joiner == null)
        {
            return host == null ? "the host runs an older version of the Multiplayer mod" : "the joiner runs an older version of the Multiplayer mod";
        }

        List<string> reasons = new List<string>();
        if (host.ModVersion != joiner.ModVersion || host.ModBuild != joiner.ModBuild)
        {
            reasons.Add($"the Multiplayer mod differs (host {host.ModVersion} build {host.ModBuild}, joiner {joiner.ModVersion} build {joiner.ModBuild})");
        }

        if (host.GameVersion != joiner.GameVersion || host.GameBuild != joiner.GameBuild)
        {
            reasons.Add($"the game differs (host {host.GameVersion} build {host.GameBuild}, joiner {joiner.GameVersion} build {joiner.GameBuild})");
        }

        List<string> onlyHost = host.Plugins.Except(joiner.Plugins).ToList();
        List<string> onlyJoiner = joiner.Plugins.Except(host.Plugins).ToList();
        if (onlyHost.Count > 0 || onlyJoiner.Count > 0)
        {
            reasons.Add("other mods differ (" + string.Join("; ", new[]
            {
                onlyHost.Count > 0 ? "only the host has " + string.Join(", ", onlyHost) : null,
                onlyJoiner.Count > 0 ? "only the joiner has " + string.Join(", ", onlyJoiner) : null,
            }.Where(r => r != null)) + ")");
        }

        return reasons.Count == 0 ? null : string.Join("; ", reasons);
    }

    /// <summary>The other plugins one game has and the other lacks or has in another version ("+x": only the other's), empty when equal.</summary>
    public List<string> PluginDifferences(BuildIdentity other)
    {
        if (other == null)
        {
            return new List<string>();
        }

        return Plugins.Except(other.Plugins).Select(p => "-" + p).Concat(other.Plugins.Except(Plugins).Select(p => "+" + p)).ToList();
    }

    public override string ToString() => $"Multiplayer {ModVersion} build {ModBuild}, game {GameVersion} build {GameBuild}, {Plugins.Count} other plugin(s)";

    public object Report() => new { modVersion = ModVersion, modBuild = ModBuild, gameVersion = GameVersion, gameBuild = GameBuild, plugins = Plugins };
}
