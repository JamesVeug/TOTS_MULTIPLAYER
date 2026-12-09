using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RealtimeService;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Which home each player's game shows, and who may change a home (A-18b, <c>docs/systems/22-homes.md</c>, section 9).
/// <list type="bullet">
/// <item>Every game knows every player's shown home: told with <see cref="WorldActionKind.Home"/> op Shown (in order with
/// every other world action) and carried in the join snapshot. A home is a key: "" for the host's (the game's own), a
/// player's user ID for theirs.</item>
/// <item><b>The edit rule</b>: a home the host does not show is changed through its decider (A-18c, <see cref="HomeDeciders"/>,
/// the host's own too), a player's home the host shows only where the host has the place loaded, and only by a player its
/// owner lets (A-18d, <see cref="HomeAccess"/>). An action that changes a home carries it (<see cref="WorldAction.Home"/>):
/// the actor's game checks the rule before it acts (<see cref="EditRefusal"/>), the game that decides checks it again
/// (<see cref="RefusalForDecider"/>), and a game that shows another home does not apply the result (<see cref="ShowsHere"/>).</item>
/// </list>
/// </summary>
internal static class HomeRules
{
    /// <summary>A refusal's code when the edit rule does not hold.</summary>
    public const string RefusedCode = "home";

    private static readonly Dictionary<int, string> s_Shown = new Dictionary<int, string>();
    private static readonly HashSet<string> s_HomesMade = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private static readonly List<Func<WorldAction, bool>> s_Exempt = new List<Func<WorldAction, bool>>();
    private static float s_LastToldAt = float.NegativeInfinity;
    private static string s_LastTold;

    public static int SkippedResults;
    public static int RefusedHere;
    public static int RefusedByDecider;
    public static string LastRefusal;

    /// <summary>This game's shown home: "" for the host's (the game's own), else the owner's user ID.</summary>
    public static string ShownKey => HomeLayer.ShownOwner ?? "";

    public static bool Same(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether this game shows that home now (not one a switch under way is taking out of the world).</summary>
    public static bool ShowsHere(string home) => Same(home, ShownKey) && !(HomeLayer.Leaving != null && Same(home, HomeLayer.Leaving));

    /// <summary>The home a player's game shows ("" until it says otherwise).</summary>
    public static string HomeOf(int actor)
    {
        if (actor != 0 && actor == WorldActionService.LocalActorNumber)
        {
            return ShownKey;
        }

        return s_Shown.TryGetValue(actor, out string home) ? home : "";
    }

    /// <summary>The home the host's game shows ("" outside a room: this game's own rule is then its own).</summary>
    public static string HostHome => WorldActionService.InSharedWorld ? HomeOf(WorldActionService.HostActorNumber) : ShownKey;

    /// <summary>A home a player's game shows (told, or this game's own switch).</summary>
    public static void SetShown(int actor, string home)
    {
        if (actor == 0)
        {
            return;
        }

        string before = HomeOf(actor);
        s_Shown[actor] = home ?? "";
        if (!Same(before, home))
        {
            Debug.Log($"[Homes] Actor {actor} now shows {HomeName(home)}.");
        }

        HomeDeciders.NoteShown(actor, before, home ?? ""); // A-18c: the host names the homes' deciders again
    }

    /// <summary>Every player's shown home as this game knows it (this game's own included, in a room).</summary>
    public static Dictionary<int, string> ShownByActor()
    {
        Dictionary<int, string> shown = new Dictionary<int, string>(s_Shown);
        int local = WorldActionService.LocalActorNumber;
        if (local != 0)
        {
            shown[local] = ShownKey;
        }

        return shown;
    }

    private static float s_NextPrune;

    /// <summary>About once a second: players who left the room are forgotten (a later player may get their actor number).</summary>
    public static void PruneLeavers()
    {
        if (s_Shown.Count == 0 || Time.realtimeSinceStartup < s_NextPrune)
        {
            return;
        }

        s_NextPrune = Time.realtimeSinceStartup + 1f;
        HashSet<int> inRoom = new HashSet<int>(WorldActionService.PlayersInRoom().Select(p => p.ActorID));
        List<int> gone = s_Shown.Keys.Where(a => !inRoom.Contains(a)).ToList();
        foreach (int actor in gone)
        {
            s_Shown.Remove(actor);
        }

        if (gone.Count > 0)
        {
            HomeDeciders.Forget(gone); // A-18c: a leaver's home handed on, or left to the host's record
        }
    }

    private static float s_MapQuietUntil;

    /// <summary>A refused decorate mode: the same press's release does not open the map (the game takes it as a tap).</summary>
    public static void QuietMap()
    {
        s_MapQuietUntil = Time.unscaledTime + 1f;
        LastDecorRefusal = Time.unscaledTime;
    }

    /// <summary>When decorate mode was last refused (unscaled time), or -1.</summary>
    public static float LastDecorRefusal { get; private set; } = -1f;

    /// <summary>
    /// While quiet, and for half a second after the Select button is let go: the game may take a long press it refused as a
    /// tap once the button is up.
    /// </summary>
    public static bool MapQuiet
    {
        get
        {
            if (Time.unscaledTime >= s_MapQuietUntil)
            {
                return false;
            }

            try
            {
                if (SelectHeld())
                {
                    s_MapQuietUntil = Mathf.Max(s_MapQuietUntil, Time.unscaledTime + 0.5f);
                }
            }
            catch (Exception)
            {
                // No input yet: the time alone
            }

            return true;
        }
    }

    /// <summary>
    /// The Select button (decorate mode's long press) is down. BUG-87: read from the button itself, not the action: after a
    /// long press the game resets the action (<c>InputManager.InputButtonDownOrHeld</c>), which then reads as not pressed
    /// while the button is still held, and the game takes its release for a tap (its start time is reset to the largest value
    /// while the action is up), which opens the map.
    /// </summary>
    private static bool SelectHeld()
    {
        UnityEngine.InputSystem.InputAction action = TotS.Input.InputManager.Instance?.Interaction?.m_InteractionActions.GamePadOpenDecorationMode;
        if (action == null)
        {
            return false;
        }

        if (action.IsPressed())
        {
            return true;
        }

        foreach (UnityEngine.InputSystem.InputControl control in action.controls)
        {
            if (control is UnityEngine.InputSystem.Controls.ButtonControl button && button.isPressed)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Every frame: keeps the map quiet while the refused press's button is still held.</summary>
    public static void TickMapQuiet() => _ = MapQuiet;

    /// <summary>A player of this world has a home (told when one is made; a record's own home counts too).</summary>
    public static void NoteHomeMade(string owner)
    {
        if (!string.IsNullOrEmpty(owner))
        {
            s_HomesMade.Add(owner);
        }
    }

    public static bool HasHome(string owner)
    {
        if (string.IsNullOrEmpty(owner))
        {
            return true; // the host's
        }

        return s_HomesMade.Contains(owner) || HomeLayer.RecordOf(owner)?.Home != null;
    }

    /// <summary>A player's own home's key: their user ID once they have a home, else "" (they live in the host's).</summary>
    public static string OwnHomeOf(string userId) => !string.IsNullOrEmpty(userId) && !IsHostUser(userId) && HasHome(userId) ? userId : "";

    private static bool IsHostUser(string userId)
    {
        if (!WorldActionService.InSharedWorld)
        {
            return NetworkPlayerSaveDataManager.IsLocalUser(userId);
        }

        string host = WorldActionService.UserIdOf(WorldActionService.HostActorNumber);
        return string.Equals(host, userId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Kinds (and ops) that carry a home but are told, not decided against live objects: the rule does not refuse them.</summary>
    public static void ExemptFromRule(Func<WorldAction, bool> exempt) => s_Exempt.Add(exempt);

    /// <summary>Whether an action is told, not decided (<see cref="ExemptFromRule"/>): the host takes it, whoever decides the home.</summary>
    public static bool IsExempt(WorldAction action) => s_Exempt.Any(e => e(action));

    /// <summary>A room joined or left: the other players' homes are forgotten (the join snapshot tells them again).</summary>
    public static void RoomChanged()
    {
        s_Shown.Clear();
        s_HomesMade.Clear();
        s_JoinTries = 0;
        s_JoinShownFor = -1;
        HomeDeciders.RoomChanged();
    }

    /// <summary>
    /// A new world. In a room the table of who shows which home stays (a client's world reloaded by a resync or reconnect
    /// read it from the join snapshot just before): only this game shows the host's home again, and says so, or shows its own
    /// again, once free (<see cref="TickJoin"/>).
    /// </summary>
    public static void ResetWorld()
    {
        s_Shown.Remove(WorldActionService.LocalActorNumber);
        s_JoinShownFor = -1;
        s_JoinTries = 0;
        s_JoinNextTry = 0f;
        HomeDeciders.ResetWorld();
        HomeAccess.ResetWorld();
    }

    // ------------------------------------------------------------------ names

    /// <summary>A home's name for the player: "your home", "the host's home", "Balbo Smallburrow's home".</summary>
    public static string HomeName(string home)
    {
        string local = LocalUserId();
        if (string.IsNullOrEmpty(home))
        {
            return WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost ? "the host's home" : "your home";
        }

        if (string.Equals(home, local, StringComparison.OrdinalIgnoreCase))
        {
            return "your home";
        }

        return PlayerName(home) + "'s home";
    }

    /// <summary>A player's name by user ID: their hobbit's name (record or room), else the ID.</summary>
    public static string PlayerName(string userId)
    {
        NetworkPlayerData record = HomeLayer.RecordOf(userId);
        if (record?.PlayerName != null)
        {
            return PlayerLook.DisplayName(record.PlayerName, sanitise: false);
        }

        string name = WorldActionService.PlayerByUserId(userId)?.Name;
        return string.IsNullOrEmpty(name) ? userId : name;
    }

    private static string LocalUserId() => NetworkPlayerSaveDataManager.LocalUserID;

    // ------------------------------------------------------------------ the rule

    /// <summary>
    /// The actor's game, before it acts on a home (or asks to): why it may not change the home it shows, or null. In a shared
    /// world only. <paramref name="areaKey"/> is the place's area for an action an area decides (empty: the host decides).
    /// A-18c: a home the host does not show, the host's own included, is changed through its decider (<see cref="HomeDeciders"/>).
    /// A-18d: and only by a player its owner lets (<see cref="HomeAccess"/>), unless <paramref name="access"/> is false.
    /// </summary>
    public static string EditRefusal(string areaKey, bool access = true)
    {
        if (!WorldActionService.InSharedWorld)
        {
            return null;
        }

        string mine = ShownKey;
        string host = HostHome;
        string rule = null;
        if (!Same(mine, host))
        {
            if (!WorldActionService.LocalIsHost && HomeDeciders.DeciderOf(mine) == 0)
            {
                rule = $"{Capital(HomeName(mine))} cannot be changed for a moment: try again.";
            }
        }
        else if (mine.Length > 0 && (!WorldActionService.HostDecidesArea(areaKey) || !WorldActionService.HostHasArea(areaKey)))
        {
            rule = $"{Capital(HomeName(mine))} can be changed only while the host is close by.";
        }

        return rule ?? (access ? HomeAccess.Refusal(mine, LocalUserId()) : null);
    }

    /// <summary>The actor's game: true (and the player told why) when the home's owner has not let this player change it (A-18d).</summary>
    public static bool BlocksAccess(string home)
    {
        string why = home != null && WorldActionService.InSharedWorld ? HomeAccess.Refusal(home, LocalUserId()) : null;
        if (why == null)
        {
            return false;
        }

        TellRefused(why);
        return true;
    }

    /// <summary>
    /// The game that decides a request that changes a home (the host, or an area's owner): why it refuses it, or null. The host
    /// decides only a change to the home it shows; an owner (a client) decides only a change to the host's home, which it
    /// shows (a client showing another home owns none of the homestead's areas, <see cref="HomeLayer.IsHomesteadArea"/>).
    /// </summary>
    public static string RefusalForDecider(WorldAction request, bool isHost, out string code)
    {
        code = null;
        if (request == null || !request.IsHomeAction || s_Exempt.Any(e => e(request)))
        {
            return null;
        }

        string refusal = null;
        if (HomeLayer.Busy && isHost)
        {
            refusal = "the host is switching homes";
        }
        else if (!isHost && HomeDeciders.RoutedHome(request) != null)
        {
            // A-18c: a client decides a home it shows (the host's too, while the host shows another), when the host passes a
            // request on to it
            if (HomeLayer.Busy || !ShowsHere(request.Home))
            {
                refusal = $"this game no longer shows {HomeName(request.Home)}";
            }
            else if (request.Kind == WorldActionKind.Styling && !HomeLayer.InteriorLive())
            {
                refusal = $"this game does not have {HomeName(request.Home)}'s house loaded";
            }
        }
        else if (isHost)
        {
            if (!ShowsHere(request.Home))
            {
                refusal = $"the host shows {HomeName(ShownKey)}, not {HomeName(request.Home)}";
            }
            else if (request.Home.Length > 0 && request.Kind == WorldActionKind.Styling && !HomeLayer.InteriorLive())
            {
                refusal = $"the host does not have {HomeName(request.Home)}'s house loaded";
            }
        }
        else if (ShownKey.Length > 0)
        {
            refusal = "this game shows another home";
        }
        else if (!Same(HostHome, ""))
        {
            refusal = "the host has chosen another home";
        }

        if (refusal != null)
        {
            code = RefusedCode;
            RefusedByDecider++;
            LastRefusal = refusal;
            return refusal;
        }

        // A-18d: the home's owner lets the requester change it
        string user = WorldActionService.UserIdOf(request.RequesterActor);
        if (HomeAccess.Counts(request) && !HomeAccess.MayEdit(request.Home, user))
        {
            refusal = $"{(user != null ? PlayerName(user) : "that player")} may not change {HomeName(request.Home)} ({HomeAccess.Of(request.Home)})";
            code = HomeAccess.RefusedCode;
            HomeAccess.RefusedByAccess++;
            RefusedByDecider++;
            LastRefusal = refusal;
        }

        return refusal;
    }

    /// <summary>The home an action on this item changes (its place inside the homestead; else by its area), or null. In a room only.</summary>
    public static string TagFor(TotS.Items.Item item, string areaKey)
    {
        if (!WorldActionService.InSharedWorld)
        {
            return null;
        }

        GameObject shown = item?.ContextGameObject;
        if (shown != null)
        {
            if (!HomeLayer.InShape(shown.transform.position))
            {
                return null;
            }

            // Switched off: an item of the host's home while this game shows another (its day still runs here)
            return shown.activeInHierarchy ? ShownKey : "";
        }

        return HomeLayer.IsHomesteadArea(areaKey) ? ShownKey : null;
    }

    /// <summary>The home an action at this place changes (inside the homestead), or null. In a room only.</summary>
    public static string TagAt(Vector3 position) => WorldActionService.InSharedWorld && HomeLayer.InShape(position) ? ShownKey : null;

    /// <summary>The home a change to this inventory changes (one of a home's stores), or null. In a room only.</summary>
    public static string TagStore(string inventoryId) =>
        WorldActionService.InSharedWorld && inventoryId != null && HomeLayer.StoreIds.Contains(inventoryId) ? ShownKey : null;

    /// <summary>The home a change to the house's styling changes (always this game's shown home). In a room only.</summary>
    public static string TagHouse() => WorldActionService.InSharedWorld ? ShownKey : null;

    /// <summary>The actor's game: true (and the player told why) when the edit rule refuses a change where its player stands.</summary>
    public static bool BlocksHere()
    {
        if (!WorldActionService.InSharedWorld)
        {
            return false;
        }

        string key = "";
        TotS.Player player = Singleton<TotS.PlayerManager>.TryGetInstance(out TotS.PlayerManager players) ? players?.ActivePlayer : null;
        if (player != null && Singleton<TotS.Streaming.StreamingManager>.TryGetInstance(out TotS.Streaming.StreamingManager streaming) && streaming != null)
        {
            key = streaming.GetStreamingScene(player.transform.position)?.m_Key ?? "";
        }

        // A-18d: who may change the home counts inside it (the homestead or the house)
        bool atHome = player != null && (HomeLayer.InShape(player.transform.position) || key.StartsWith(HomeLayer.InteriorPrefix, StringComparison.OrdinalIgnoreCase));
        string why = EditRefusal(key, access: atHome);
        if (why == null)
        {
            return false;
        }

        TellRefused(why);
        return true;
    }

    /// <summary>The actor's game: true (and the player told why) when the edit rule refuses a change here.</summary>
    public static bool Blocks(string areaKey)
    {
        string why = EditRefusal(areaKey);
        if (why == null)
        {
            return false;
        }

        TellRefused(why);
        return true;
    }

    /// <summary>
    /// The kitchen's Use (A-06): true (and the player told why) when it is refused here. A-18e: every home has its own kitchen
    /// (one cook each, <see cref="CookingSync.KitchenKey"/>) and pantry, decided by the home's decider, so the kitchen works
    /// in any home whose pantry someone decides; who may change the home does not count for the Use (A-18d: its pantry
    /// ingredients are checked as they are taken).
    /// </summary>
    public static bool BlocksKitchen()
    {
        string why = EditRefusal("", access: false);
        if (why == null)
        {
            return false;
        }

        TellRefused(why);
        return true;
    }

    /// <summary>Tells the player why a change was refused, with the game's toast (at most once every few seconds for the same words).</summary>
    public static void TellRefused(string why)
    {
        if (string.IsNullOrEmpty(why))
        {
            return;
        }

        RefusedHere++;
        LastRefusal = why;
        Debug.Log("[Homes] Refused here: " + why);
        float now = Time.realtimeSinceStartup;
        if (why == s_LastTold && now - s_LastToldAt < 4f)
        {
            return;
        }

        s_LastTold = why;
        s_LastToldAt = now;
        NightToast.Show("Not your choice", why);
    }

    /// <summary>The words for a decider's refusal (code <see cref="RefusedCode"/>) on the requester's game.</summary>
    public static void TellDeciderRefused(WorldAction refusal)
    {
        if (refusal?.ReasonCode == RefusedCode)
        {
            TellRefused(EditRefusal(refusal.AreaKey, access: false) ?? "That home cannot be changed now: try again in a moment.");
        }
        else if (refusal?.ReasonCode == HomeAccess.RefusedCode)
        {
            TellRefused(HomeAccess.Refusal(refusal.Home, LocalUserId()) ?? "The home's owner has not let you change it.");
        }
    }

    private static string Capital(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    // ------------------------------------------------------------------ a joiner with a home

    private static int s_JoinShownFor = -1;
    private static float s_JoinNextTry;
    private static int s_JoinTries;

    /// <summary>
    /// Every frame: a client with a home of its own shows it once it is free in the host's world after a join (the user's
    /// decision: each game shows its player's home from the join). Once per join (actor number).
    /// </summary>
    public static void TickJoin()
    {
        if (!WorldActionService.InSharedWorld || WorldActionService.LocalIsHost)
        {
            return;
        }

        int actor = WorldActionService.LocalActorNumber;
        if (actor == s_JoinShownFor || HomeLayer.Busy || Time.realtimeSinceStartup < s_JoinNextTry || !SessionNotice.PlayerIsFree())
        {
            return;
        }

        s_JoinShownFor = actor;
        string local = NetworkPlayerSaveDataManager.LocalUserID;
        if (local == null || !HasHome(local) || ShowsHere(local))
        {
            HomeHandler.TellShown(); // the room may think this game shows another home (from before a reload)
            return;
        }

        ShowOwnAfterJoin(local, actor).Forget();
    }

    private static async Cysharp.Threading.Tasks.UniTaskVoid ShowOwnAfterJoin(string local, int actor)
    {
        try
        {
            await HomeLayer.Show(local);
            s_JoinTries = 0;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Homes] Could not show this player's own home after the join: {e.Message}");
            if (++s_JoinTries < 4 && WorldActionService.LocalActorNumber == actor)
            {
                s_JoinShownFor = -1;
                s_JoinNextTry = Time.realtimeSinceStartup + 10f;
            }
        }
    }

    // ------------------------------------------------------------------ the join snapshot

    public static void WriteSnapshot(BinaryWriter writer)
    {
        Dictionary<int, string> shown = new Dictionary<int, string>(s_Shown);
        int local = WorldActionService.LocalActorNumber;
        if (local != 0)
        {
            shown[local] = ShownKey;
        }

        writer.Write(2);
        writer.Write(shown.Count);
        foreach (KeyValuePair<int, string> pair in shown)
        {
            writer.Write(pair.Key);
            writer.Write(pair.Value ?? "");
        }

        List<string> made = s_HomesMade.ToList();
        writer.Write(made.Count);
        foreach (string owner in made)
        {
            writer.Write(owner);
        }

        HomeDeciders.Write(writer); // layout 2 (A-18c)
    }

    public static void ReadSnapshot(BinaryReader reader)
    {
        s_Shown.Clear();
        s_HomesMade.Clear();
        int layout = reader.ReadInt32();
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            int actor = reader.ReadInt32();
            string home = reader.ReadString();
            if (actor != WorldActionService.LocalActorNumber)
            {
                s_Shown[actor] = home;
            }
        }

        if (layout >= 1)
        {
            int made = reader.ReadInt32();
            for (int i = 0; i < made; i++)
            {
                s_HomesMade.Add(reader.ReadString());
            }
        }

        if (layout >= 2)
        {
            HomeDeciders.Read(reader);
        }
    }

    public static object Report() => new
    {
        shownHere = HomeName(ShownKey),
        shownKey = ShownKey,
        hostHome = HostHome,
        players = s_Shown.ToDictionary(p => p.Key.ToString(), p => p.Value),
        homesMade = s_HomesMade.ToList(),
        editRefusalHere = EditRefusal(""),
        skippedResults = SkippedResults,
        refusedHere = RefusedHere,
        refusedByDecider = RefusedByDecider,
        lastRefusal = LastRefusal,
        deciders = HomeDeciders.Report(),
        access = HomeAccess.Report(),
    };
}
