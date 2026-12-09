using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RealtimeService;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Who may change a home (A-18d, <c>docs/systems/22-homes.md</c>, section 12): its owner's choice, "Only me", "Everyone" or
/// "Chosen players" (the players this world knows, ticked one by one), set at the letterbox's People tab.
/// <list type="bullet">
/// <item><b>Kept</b> with the home: a player's in their record (<see cref="NetworkPlayerData.HomeAccess"/>), the host's own
/// home's (the game's own blocks) in the mod's save block (<see cref="Base"/>), so a save and a join snapshot carry them.
/// A change is a world action the host decides (<see cref="HomeHandler.Op.Access"/>: only the owner), told to every game.</item>
/// <item><b>The host's default</b> (<see cref="Configs.Multiplayer_EveryoneMayChangeNewHomes"/>) is applied when a home is
/// made: the host's own in a world new to this mod, and every player's new or brought home (the host keeps them). A home
/// from before A-18d takes it when the host first reads it. The host applies it, so it does not travel.</item>
/// <item><b>Checked</b> by the game that acts (<see cref="HomeRules.EditRefusal"/>: decorate mode, the styling screen,
/// planting, watering, harvesting, the home's stores and a meal's pantry ingredients refused with a toast) and by the game
/// that decides a request (<see cref="HomeRules.RefusalForDecider"/>, refusal code <see cref="RefusedCode"/>): the
/// requester's game puts its item back as for any refusal.</item>
/// </list>
/// </summary>
public sealed class HomeAccess
{
    private const byte Format = 1;

    /// <summary>A refusal's code when the home's owner has not let the requester change it.</summary>
    public const string RefusedCode = "access";

    public enum Choice : byte
    {
        OnlyMe = 0,
        Everyone = 1,
        Chosen = 2,
    }

    public Choice Who;

    /// <summary>With <see cref="Choice.Chosen"/>: the user IDs of the players who may change the home.</summary>
    public List<string> Chosen = new List<string>();

    public HomeAccess Clone() => new HomeAccess { Who = Who, Chosen = Chosen.ToList() };

    public void Write(BinaryWriter writer)
    {
        writer.Write(Format);
        writer.Write((byte)Who);
        writer.Write(Chosen.Count);
        foreach (string id in Chosen)
        {
            writer.Write(id ?? "");
        }
    }

    public static HomeAccess Read(BinaryReader reader)
    {
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"home access format {format}, this version reads {Format}");
        }

        HomeAccess access = new HomeAccess { Who = (Choice)reader.ReadByte() };
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            access.Chosen.Add(reader.ReadString());
        }

        return access;
    }

    public byte[] ToBytes()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream))
        {
            Write(writer);
        }

        return stream.ToArray();
    }

    public static HomeAccess FromBytes(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()));
        return Read(reader);
    }

    /// <summary>The choice in the People tab's words.</summary>
    public string Words => Who switch
    {
        Choice.Everyone => "Everyone",
        Choice.Chosen => Chosen.Count == 0 ? "Chosen players (none yet)" : $"Chosen players ({Chosen.Count})",
        _ => "Only you",
    };

    public override string ToString() =>
        Who == Choice.Chosen ? $"chosen players: {string.Join(", ", Chosen.Select(HomeRules.PlayerName))}" : Who == Choice.Everyone ? "everyone" : "only the owner";

    // ------------------------------------------------------------------ the homes' settings on this game

    /// <summary>The host's own home's setting (the game's own blocks), kept in the mod's save block; null: not set.</summary>
    public static HomeAccess Base { get; set; }

    // A client: settings told for homes whose owner has no record here (a player who joined after this game)
    private static readonly Dictionary<string, HomeAccess> s_Told = new Dictionary<string, HomeAccess>(StringComparer.OrdinalIgnoreCase);

    public static int Changes { get; private set; }
    public static int RefusedByAccess;
    public static string LastChange { get; private set; }

    /// <summary>The host's default for a home made now: everyone, or only its owner.</summary>
    public static HomeAccess HostDefault() => new HomeAccess { Who = Configs.Multiplayer_EveryoneMayChangeNewHomes ? Choice.Everyone : Choice.OnlyMe };

    /// <summary>A home's setting as this game knows it ("" the host's). Never null: unset is "Only me".</summary>
    public static HomeAccess Of(string home)
    {
        HomeAccess access = string.IsNullOrEmpty(home)
            ? Base
            : HomeLayer.RecordOf(home)?.HomeAccess ?? (s_Told.TryGetValue(home, out HomeAccess told) ? told : null);
        return access ?? new HomeAccess();
    }

    /// <summary>The user ID of a home's owner: the player's own, or for the host's home the host's (this game's own offline).</summary>
    public static string OwnerOf(string home)
    {
        if (!string.IsNullOrEmpty(home))
        {
            return home;
        }

        return WorldActionService.InSharedWorld ? WorldActionService.UserIdOf(WorldActionService.HostActorNumber) : NetworkPlayerSaveDataManager.LocalUserID;
    }

    /// <summary>Whether a player may change a home: always outside a shared world and for its owner, else as its owner chose.</summary>
    public static bool MayEdit(string home, string userId)
    {
        if (home == null || !WorldActionService.InSharedWorld)
        {
            return true;
        }

        string owner = OwnerOf(home);
        if (owner == null || (userId != null && string.Equals(owner, userId, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        HomeAccess access = Of(home);
        return access.Who == Choice.Everyone ||
               (access.Who == Choice.Chosen && userId != null && access.Chosen.Any(c => string.Equals(c, userId, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Why a player may not change a home, in the toast's words, or null.</summary>
    public static string Refusal(string home, string userId)
    {
        if (MayEdit(home, userId))
        {
            return null;
        }

        string owner = HomeRules.PlayerName(OwnerOf(home));
        return Of(home).Who == Choice.Chosen
            ? $"{owner} has not chosen you to change this home. They can at the letterbox, on its People page."
            : $"Only {owner} may change this home. They can let others at the letterbox, on its People page.";
    }

    /// <summary>
    /// Whether a request's change counts as editing its home (A-18d): every home action but the told ones and the kitchen's
    /// Use (a meal from the backpack changes nothing of the home; its pantry ingredients do).
    /// </summary>
    public static bool Counts(WorldAction request)
    {
        if (request == null || !request.IsHomeAction || HomeRules.IsExempt(request))
        {
            return false;
        }

        if (request.Kind != WorldActionKind.Cooking)
        {
            return true;
        }

        try
        {
            return CookAction.Deserialize(request.Data).Kind == CookAction.Op.Take;
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>The home this game's player owns ("" the host's own, a client's user ID), or null for a client with no home.</summary>
    public static string OwnHome()
    {
        if (!WorldActionService.InSharedWorld || WorldActionService.LocalIsHost)
        {
            return "";
        }

        string local = NetworkPlayerSaveDataManager.LocalUserID;
        return local != null && HomeRules.HasHome(local) ? local : null;
    }

    // ------------------------------------------------------------------ changes

    /// <summary>
    /// The owner's game: this player's home's setting from now. The host (or offline) keeps it and tells everyone; a client
    /// asks the host, which keeps it in the record and tells everyone. False: this player has no home.
    /// </summary>
    public static bool SetOwn(HomeAccess access)
    {
        string home = OwnHome();
        if (home == null || access == null)
        {
            return false;
        }

        access = access.Clone();
        access.Chosen = access.Chosen.Where(id => !string.IsNullOrEmpty(id) && !string.Equals(id, OwnerOf(home), StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!WorldActionService.InSharedWorld)
        {
            Apply(home, access, "this game, offline");
            return true;
        }

        HomeHandler.TellAccess(home, access);
        return true;
    }

    /// <summary>Every game: a home's setting from now (the host's result, the host's own change, a join's read).</summary>
    public static void Apply(string home, HomeAccess access, string by)
    {
        home ??= "";
        if (home.Length == 0)
        {
            Base = access;
        }
        else
        {
            NetworkPlayerData record = HomeLayer.RecordOf(home);
            if (record != null)
            {
                record.HomeAccess = access;
            }

            s_Told[home] = access;
        }

        Changes++;
        LastChange = $"{HomeRules.HomeName(home)}: {access} ({by})";
        Debug.Log($"[Homes] Who may change {HomeRules.HomeName(home)}: {access} ({by}).");
        MailboxPeopleTab.Refresh();
    }

    /// <summary>
    /// The host (or offline), after its save's records are read: the host's own home and every record's home with no setting
    /// yet (a world new to this mod, a home from before A-18d) take the host's default.
    /// </summary>
    public static void ApplyDefaults(IEnumerable<NetworkPlayerData> records, bool host)
    {
        if (!host)
        {
            return;
        }

        int set = 0;
        if (Base == null)
        {
            Base = HostDefault();
            set++;
        }

        foreach (NetworkPlayerData record in records)
        {
            if (record?.Home != null && record.HomeAccess == null)
            {
                record.HomeAccess = HostDefault();
                set++;
            }
        }

        if (set > 0)
        {
            Debug.Log($"[Homes] {set} home(s) with no say yet on who may change them take the host's default: {HostDefault()}.");
        }
    }

    /// <summary>The host: a home just made for a record (made or brought) takes the host's default, told to every game.</summary>
    public static void ForNewHome(NetworkPlayerData record)
    {
        if (record == null || record.HomeAccess != null)
        {
            return;
        }

        record.HomeAccess = HostDefault();
        if (WorldActionService.InSharedWorld && WorldActionService.LocalIsHost)
        {
            HomeHandler.TellAccess(record.UserID, record.HomeAccess);
        }
    }

    /// <summary>A new world: the told settings go (the records and the save block hold the rest).</summary>
    public static void ResetWorld() => s_Told.Clear();

    public static object Report()
    {
        Dictionary<string, string> homes = new Dictionary<string, string> { ["(the host's)"] = Of("").ToString() };
        foreach (NetworkPlayerData record in NetworkPlayerSaveDataManager.Instance?.AllPlayerData ?? new List<NetworkPlayerData>())
        {
            if (record?.UserID != null && (record.Home != null || record.HomeAccess != null))
            {
                homes[record.UserID] = (record.HomeAccess ?? new HomeAccess()).ToString() + (record.HomeAccess == null ? " (not set)" : "");
            }
        }

        foreach (KeyValuePair<string, HomeAccess> pair in s_Told.Where(p => !homes.ContainsKey(p.Key)))
        {
            homes[pair.Key] = pair.Value + " (told)";
        }

        string local = NetworkPlayerSaveDataManager.LocalUserID;
        return new
        {
            homes,
            ownHome = OwnHome(),
            mayEditShown = MayEdit(HomeRules.ShownKey, local),
            refusalHere = Refusal(HomeRules.ShownKey, local),
            hostDefault = HostDefault().ToString(),
            changes = Changes,
            refusedByAccess = RefusedByAccess,
            lastChange = LastChange,
        };
    }
}
