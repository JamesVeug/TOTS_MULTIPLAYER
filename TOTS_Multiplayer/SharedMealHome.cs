using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RealtimeService;
using TotS;
using TotS.Character.NPCCharacter;
using TotS.SharedMeals;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A-18e, a shared meal at home with several homes (<c>docs/systems/22-homes.md</c>, section 13): a meal whose venue is at the
/// home (its table inside the homestead) takes place in the home it was planned in, the home the planner's game showed at
/// the letter desk (at their own home, their own). Only a game that shows that home rings its bell and runs it, sees the
/// runner's table and sits at it; on the other games the guests at the table are hidden while they are inside the homestead
/// (as a hobbit in another home is, <see cref="HomeHobbits"/>). The household still has one queued meal (A-08).
/// <list type="bullet">
/// <item>Every game knows the meal's home: told with the invitation (<see cref="MealAction.Home"/>), in the join snapshot
/// (<see cref="HomeRules"/> layout 3), and kept in the host's save (the mod's block, version 8).</item>
/// <item>Keyed by the meal's UUID: a new meal replaces it, an old one's home is never read again.</item>
/// </list>
/// </summary>
internal static class SharedMealHome
{
    private const string VisibilityContext = "Multiplayer.MealHome";
    private const int VisibilityPriority = 900;

    private static string s_Uuid = "";
    private static string s_Home;

    // Venues seen inside the homestead (their scene object is not always loaded where a meal is planned)
    private static readonly HashSet<string> s_HomeVenues = new HashSet<string>(StringComparer.Ordinal);
    private static readonly HashSet<string> s_OtherVenues = new HashSet<string>(StringComparer.Ordinal);

    // Guests hidden here (their renderers), and the shown home last seen
    private static readonly Dictionary<string, BaseCharacterRenderers> s_Hidden = new Dictionary<string, BaseCharacterRenderers>();
    private static string s_LastShown;

    public static int GuestsHidden => s_Hidden.Count;
    public static int Refused { get; private set; }
    public static string LastRefusal { get; private set; } = "";

    /// <summary>The meal's UUID whose home is known, and that home ("" the host's), or null when it is not at a home.</summary>
    public static string Uuid => s_Uuid;

    public static string Home => s_Home;

    /// <summary>The home of the meal with that UUID, or null (not at a home, or another meal).</summary>
    public static string For(string uuid) => !string.IsNullOrEmpty(uuid) && uuid == s_Uuid ? s_Home : null;

    /// <summary>The home of the meal queued on this game now, or null.</summary>
    public static string Queued() => For(SharedMealSync.UuidOf(SharedMealSync.Manager));

    public static void Set(string uuid, string home)
    {
        if (string.IsNullOrEmpty(uuid))
        {
            return;
        }

        bool changed = uuid != s_Uuid || !HomeRules.Same(home ?? "\0", s_Home ?? "\0");
        s_Uuid = uuid;
        s_Home = home;
        if (changed)
        {
            SharedMealSync.Note(home == null
                ? $"Meal {Short(uuid)} is not at a home."
                : $"Meal {Short(uuid)} takes place in {HomeRules.HomeName(home)} (A-18e).");
        }
    }

    private static string Short(string uuid) => uuid != null && uuid.Length > 8 ? uuid.Substring(0, 8) : uuid;

    /// <summary>A new world: the meal's home comes from its save or the join snapshot.</summary>
    public static void ResetWorld()
    {
        s_Uuid = "";
        s_Home = null;
        ShowGuests();
        s_LastShown = null;
    }

    // ------------------------------------------------------------------ venues

    /// <summary>A venue's scene object became active here: whether it is at the home is noted.</summary>
    public static void NoteVenue(SharedMealLocation location)
    {
        string key = location?.Config != null ? location.Config.LocationNameKey : null;
        if (string.IsNullOrEmpty(key) || !HomeLayer.NoteShape())
        {
            return;
        }

        if (HomeLayer.InShape(location.transform.position))
        {
            s_HomeVenues.Add(key);
        }
        else
        {
            s_OtherVenues.Add(key);
        }
    }

    /// <summary>Whether a venue's table is at the home (inside the homestead): by its scene object, else as last seen, else by its name.</summary>
    public static bool IsHomeVenue(string venue)
    {
        if (string.IsNullOrEmpty(venue))
        {
            return false;
        }

        SharedMealLocation location = SharedMealSync.LocationOf(venue);
        if (location != null)
        {
            NoteVenue(location);
        }

        if (s_HomeVenues.Contains(venue))
        {
            return true;
        }

        return !s_OtherVenues.Contains(venue) && venue.IndexOf("home", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>The home a meal planned on this game now takes place in: the home it shows, for a venue at the home.</summary>
    public static string HomeForNewMeal(string venue) => IsHomeVenue(venue) ? HomeRules.ShownKey : null;

    // ------------------------------------------------------------------ the rule

    /// <summary>Whether this game shows the home the meal takes place in (true for a meal not at a home).</summary>
    public static bool ShowsMealHome(string uuid)
    {
        string home = For(uuid);
        return home == null || HomeRules.ShowsHere(home);
    }

    /// <summary>
    /// The actor's game, at the bell and the start prompt: why its player may not run the meal here (it shows another home
    /// than the meal's), or null. The player is told with the game's toast.
    /// </summary>
    public static string Refusal(string uuid)
    {
        string home = For(uuid);
        if (home == null || HomeRules.ShowsHere(home) || !(WorldActionService.InSharedWorld || HomeLayer.ShowsOther))
        {
            return null;
        }

        string why = $"This meal is at {HomeRules.HomeName(home)}. Choose that home at the letterbox, on its People page, to go to it.";
        Refused++;
        LastRefusal = why;
        HomeRules.TellRefused(why);
        return why;
    }

    /// <summary>The host, deciding a start: why that player may not run the meal (their game shows another home), or null.</summary>
    public static string RefusalFor(int actor, string uuid)
    {
        string home = For(uuid);
        if (home == null || HomeRules.Same(HomeRules.HomeOf(actor), home))
        {
            return null;
        }

        return $"the meal is at {HomeRules.HomeName(home)}, and that player's game shows {HomeRules.HomeName(HomeRules.HomeOf(actor))}";
    }

    /// <summary>Whether a remote hobbit's game shows the meal's home (true for a meal not at a home): only those sit at its table.</summary>
    public static bool AtMealHome(RemotePlayer remote, string uuid)
    {
        string home = For(uuid);
        return home == null || HomeRules.Same(HomeHobbits.HomeOf(remote), home);
    }

    // ------------------------------------------------------------------ every frame

    /// <summary>
    /// Every frame: while a meal at a home runs, its guests are hidden on a game that shows another home while they are inside
    /// the homestead; the runner's table is shown or taken away as this game comes to show the meal's home or leaves it.
    /// </summary>
    public static void Tick()
    {
        string shown = HomeRules.ShownKey;
        if (s_LastShown != null && !HomeRules.Same(s_LastShown, shown))
        {
            SharedMealSync.HomeSwitched();
        }

        s_LastShown = shown;
        SharedMealSync.Running running = SharedMealSync.Current;
        string home = running != null ? For(running.Uuid) : null;
        if (home == null || HomeRules.ShowsHere(home) || !WorldActionService.InSharedWorld)
        {
            if (s_Hidden.Count > 0)
            {
                ShowGuests();
            }

            return;
        }

        foreach (string guest in running.Guests)
        {
            NpcSync.Villagers.TryGetValue(guest, out NpcSync.Villager villager);
            NPCHub hub = NpcSync.HubOf(villager);
            BaseCharacterRenderers renderers = hub != null && hub.Art != null ? hub.Art.Renderers : null;
            bool inside = hub != null && HomeLayer.InShape(hub.transform.position);
            if (renderers != null && inside)
            {
                if (!s_Hidden.ContainsKey(guest))
                {
                    renderers.RequestVisible(visible: false, VisibilityContext, VisibilityPriority);
                    s_Hidden[guest] = renderers;
                }
            }
            else if (s_Hidden.TryGetValue(guest, out BaseCharacterRenderers hidden))
            {
                hidden?.RemoveVisibilityRequest(VisibilityContext);
                s_Hidden.Remove(guest);
            }
        }
    }

    private static void ShowGuests()
    {
        foreach (BaseCharacterRenderers renderers in s_Hidden.Values)
        {
            try
            {
                renderers?.RemoveVisibilityRequest(VisibilityContext);
            }
            catch (Exception)
            {
                // the villager is gone with its world
            }
        }

        s_Hidden.Clear();
    }

    // ------------------------------------------------------------------ the save and the join snapshot

    /// <summary>The host's save (the mod's block, version 8): the queued meal's home, if it has one.</summary>
    public static void Write(BinaryWriter writer)
    {
        string uuid = SharedMealSync.UuidOf(SharedMealSync.Manager);
        string home = For(uuid);
        writer.Write(home != null);
        if (home != null)
        {
            writer.Write(uuid);
            writer.Write(home);
        }
    }

    public static void Read(BinaryReader reader)
    {
        if (!reader.ReadBoolean())
        {
            return;
        }

        string uuid = reader.ReadString();
        string home = reader.ReadString();
        Set(uuid, home);
    }

    /// <summary>The join snapshot: the meal's home as this game knows it (any meal, queued or not).</summary>
    public static void WriteSnapshot(BinaryWriter writer)
    {
        writer.Write(s_Home != null && s_Uuid.Length > 0);
        if (s_Home != null && s_Uuid.Length > 0)
        {
            writer.Write(s_Uuid);
            writer.Write(s_Home);
        }
    }

    public static void ReadSnapshot(BinaryReader reader) => Read(reader);

    public static object Report() => new
    {
        meal = s_Uuid.Length > 0 ? s_Uuid : null,
        home = s_Home == null ? null : HomeRules.HomeName(s_Home),
        homeKey = s_Home,
        showsMealHome = s_Uuid.Length == 0 || ShowsMealHome(s_Uuid),
        homeVenues = s_HomeVenues.ToList(),
        otherVenues = s_OtherVenues.ToList(),
        guestsHidden = s_Hidden.Keys.ToList(),
        refused = Refused,
        lastRefusal = LastRefusal,
    };
}
