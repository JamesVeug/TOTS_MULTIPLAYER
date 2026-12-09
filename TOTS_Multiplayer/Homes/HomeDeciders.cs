using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Cysharp.Threading.Tasks;
using RealtimeService;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Who decides a change to each home (A-18c, <c>docs/systems/22-homes.md</c>, section 11): a home the host does not show is
/// an area of its own in G-11's sense.
/// <list type="bullet">
/// <item><b>The host</b> decides the home its game shows (A-18b).</item>
/// <item><b>Any other home</b>, the host's own ("") included (the user, 2026-11-29: the host's home has no special rule), is
/// decided by the first client showing it, handed on to the next one showing it when that client leaves it or the room, and
/// taken over by the host when the host comes to show it. The host keeps the table and
/// tells every game (<see cref="HomeHandler.Op.Decider"/>, in order with every world action, and in the join snapshot).</item>
/// <item><b>The decider's game</b> acts in that home with the game's own code and announces it, as an area's owner does; any
/// other game showing it asks, and the host passes the request on to the decider (<see cref="RoutedHome"/>). It sends the host
/// snapshots of the home (<see cref="HomeHandler.Op.Snapshot"/>): 2 s after a change, when asked (the host's save), and a
/// last one as it leaves the home or loses it. The host keeps the last one in the owner's record, or for its own home in the
/// game's own blocks it keeps hidden while it shows another (<see cref="HomeLayer.KeepBaseSnapshot"/>): the truth for a save
/// and for a game that shows the home next.</item>
/// </list>
/// </summary>
internal static class HomeDeciders
{
    /// <summary>A change to a decided home is sent to the host this long after it (more changes meanwhile go with it).</summary>
    public const float SnapshotDelaySeconds = 2f;

    /// <summary>The host waits at most this long for a decider's snapshot before taking its home over or saving.</summary>
    public const float WaitSeconds = 5f;

    // The host's table, told to every game: home → the client deciding it (the host's actor while it takes the home over)
    private static readonly Dictionary<string, int> s_Deciders = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    // The host: when each player's game started showing the home it shows (the first one showing a home decides it)
    private static readonly Dictionary<int, long> s_ShownSince = new Dictionary<int, long>();
    private static long s_ShownCounter;
    private static string s_TakingOver;

    // The decider: a change not sent yet, a snapshot on its way, the homes it gave up with a last snapshot
    private static float s_DirtyAt = -1f;
    private static bool s_SnapshotOut;
    private static float s_SnapshotOutSince;
    private static readonly HashSet<string> s_GaveUp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private static float s_NextStoreCheck;
    private static string s_StoreFingerprint;
    private static ulong s_NextTarget;

    // The host: waiting for snapshots (an ask's ID; a last snapshot answers every wait)
    private sealed class Waiter
    {
        public string Home;
        public int Ask;
        public UniTaskCompletionSource<string> Done;
    }

    private static readonly List<Waiter> s_Waiters = new List<Waiter>();
    private static int s_NextAsk;

    public static int SnapshotsSent { get; private set; }
    public static int SnapshotsKept { get; private set; }
    public static int Handovers { get; private set; }
    public static int TakeOvers { get; private set; }
    public static string LastSnapshot { get; private set; }

    /// <summary>A snapshot's ask ID for a last one (the decider leaves the home or loses it): it answers every wait for that home.</summary>
    public const int LastAsk = -1;

    // ------------------------------------------------------------------ who decides

    private static int HostActor => WorldActionService.HostActorNumber;

    private static int LocalActor => WorldActionService.LocalActorNumber;

    /// <summary>Whether the host's game shows the home now (on the host: not one its switch is taking out).</summary>
    private static bool HostShows(string home) =>
        WorldActionService.LocalIsHost ? HomeRules.ShowsHere(home) : HomeRules.Same(HomeRules.HomeOf(HostActor), home);

    /// <summary>
    /// The game deciding a change to a home in a shared world: the host for the home its game shows (or takes over), else the
    /// client the host named; 0 when nobody does (no game shows it). Null (no home): the host.
    /// </summary>
    public static int DeciderOf(string home)
    {
        if (home == null || HostShows(home))
        {
            return HostActor;
        }

        return s_Deciders.TryGetValue(home, out int actor) ? actor : 0;
    }

    /// <summary>
    /// Whether a home is decided by a client (or nobody) rather than the host, with that client (0: nobody). False for no
    /// home, outside a shared world, and for a home the host decides.
    /// </summary>
    public static bool ClientDecides(string home, out int decider)
    {
        decider = 0;
        if (home == null || !WorldActionService.InSharedWorld)
        {
            return false;
        }

        decider = DeciderOf(home);
        return decider != HostActor;
    }

    /// <summary>Whether this game (a client) decides that home now: it shows it and the host named it.</summary>
    public static bool DecidesHere(string home) =>
        home != null && WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost && HomeRules.ShowsHere(home) &&
        s_Deciders.TryGetValue(home, out int actor) && actor == LocalActor && LocalActor != 0;

    /// <summary>Whether this game (a client) decides the home it shows.</summary>
    public static bool DecidesShownHome => DecidesHere(HomeRules.ShownKey);

    /// <summary>The decider changed the home it shows since its last snapshot (sent 2 s after a change).</summary>
    public static bool ChangeWaiting => s_DirtyAt >= 0f;

    /// <summary>
    /// The home a request is routed by (the host passes it on to that home's decider): a home action's home that is not told
    /// (<see cref="HomeRules.ExemptFromRule"/>), or the home a copy is asked of. Null: routed as before (A-18b). The host's
    /// home only while a client decides it: while the host shows it, its areas' rule (G-11) holds as before.
    /// </summary>
    public static string RoutedHome(WorldAction request)
    {
        if (request == null)
        {
            return null;
        }

        string home = request.Kind == WorldActionKind.Home
            ? HomeHandler.CopyOf(request)
            : request.IsHomeAction && !HomeRules.IsExempt(request) ? request.Home : null;
        return home != null && home.Length == 0 && !ClientDecides(home, out _) ? null : home;
    }

    /// <summary>Whether the host is taking that home over now (its switch waits for the decider's last snapshot).</summary>
    public static bool TakingOver(string home) => s_TakingOver != null && HomeRules.Same(home, s_TakingOver);

    // ------------------------------------------------------------------ the host's table

    /// <summary>A player's game shows a home from now (every game; the host names the deciders again).</summary>
    public static void NoteShown(int actor, string before, string home)
    {
        if (!HomeRules.Same(before, home) || !s_ShownSince.ContainsKey(actor))
        {
            s_ShownSince[actor] = ++s_ShownCounter;
        }

        Recompute();
    }

    /// <summary>Players who left: forgotten, and their homes handed on.</summary>
    public static void Forget(IEnumerable<int> actors)
    {
        foreach (int actor in actors)
        {
            s_ShownSince.Remove(actor);
        }

        Recompute();
    }

    /// <summary>
    /// The host: every home a client shows and the host does not has one decider, the first client showing it; one that left
    /// it or the room hands it on to the next. Every change is told to every game.
    /// </summary>
    public static void Recompute()
    {
        // Also alone in the room: the last other player's leave must not leave them named (a joiner reads the table)
        if (!WorldActionService.LocalIsHost)
        {
            return;
        }

        int host = HostActor;
        Dictionary<string, List<int>> showing = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<int, string> pair in HomeRules.ShownByActor())
        {
            if (pair.Key == host || pair.Value == null)
            {
                continue;
            }

            if (!showing.TryGetValue(pair.Value, out List<int> actors))
            {
                showing[pair.Value] = actors = new List<int>();
            }

            actors.Add(pair.Key);
        }

        foreach (string home in s_Deciders.Keys.Concat(showing.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            s_Deciders.TryGetValue(home, out int now);
            showing.TryGetValue(home, out List<int> clients);
            int want;
            if (HomeRules.ShowsHere(home) || TakingOver(home))
            {
                want = host;
            }
            else if (now != 0 && now != host && clients != null && clients.Contains(now))
            {
                want = now;
            }
            else
            {
                want = clients?.OrderBy(a => s_ShownSince.TryGetValue(a, out long since) ? since : long.MaxValue).FirstOrDefault() ?? 0;
            }

            if (want == now)
            {
                continue;
            }

            if (now != 0 && now != host && want != 0)
            {
                Handovers++;
            }

            Set(home, want);
            HomeHandler.TellDecider(home, want);
        }
    }

    private static void Set(string home, int actor)
    {
        if (actor == 0)
        {
            s_Deciders.Remove(home);
        }
        else
        {
            s_Deciders[home] = actor;
        }

        Debug.Log($"[Homes] {Capital(HomeRules.HomeName(home))} is now decided by {(actor == 0 ? "nobody (no game shows it)" : actor == HostActor ? "the host" : "actor " + actor)}.");
    }

    /// <summary>
    /// Every game: the host named a home's decider (<see cref="HomeHandler.Op.Decider"/>). A client that decided it and still
    /// shows it sends its last snapshot; one that decides it from now sends one soon.
    /// </summary>
    public static void OnDecider(string home, int actor)
    {
        if (WorldActionService.LocalIsHost)
        {
            return; // the host's own table
        }

        s_Deciders.TryGetValue(home, out int before);
        Set(home, actor);
        int local = LocalActor;
        if (before == local && actor != local && HomeRules.ShowsHere(home) && !s_GaveUp.Contains(home))
        {
            SendSnapshot(home, LastAsk).Forget();
        }
        else if (actor == local && before != local)
        {
            s_GaveUp.Remove(home);
            s_DirtyAt = Time.realtimeSinceStartup;
            if (HomeRules.ShowsHere(home))
            {
                HomeEggs.CatchUp("this game now decides " + HomeRules.HomeName(home)); // A-18e: its eggs laid as the game would after a load
            }
        }
    }

    // ------------------------------------------------------------------ the decider's snapshots

    /// <summary>A change to a home was applied here: the decider sends the home to the host soon.</summary>
    public static void NoteChange(string home)
    {
        if (s_DirtyAt < 0f && DecidesHere(home))
        {
            s_DirtyAt = Time.realtimeSinceStartup;
        }
    }

    /// <summary>
    /// Every frame: a decider sends a changed home 2 s after the change, not while its player holds an item (the item would
    /// be written mid-move); its stores are checked every 5 s for changes no world action told (a purchase, a reward).
    /// </summary>
    public static void Tick()
    {
        if (!DecidesShownHome)
        {
            s_DirtyAt = -1f;
            s_StoreFingerprint = null;
            return;
        }

        float now = Time.realtimeSinceStartup;
        if (now >= s_NextStoreCheck)
        {
            s_NextStoreCheck = now + 5f;
            string stores = HomeLayer.StoresFingerprint();
            if (s_StoreFingerprint != null && stores != s_StoreFingerprint)
            {
                NoteChange(HomeRules.ShownKey);
            }

            s_StoreFingerprint = stores;
        }

        if (s_SnapshotOut && now - s_SnapshotOutSince > 25f)
        {
            s_SnapshotOut = false; // its answer never came
        }

        if (s_DirtyAt < 0f || now - s_DirtyAt < SnapshotDelaySeconds || s_SnapshotOut || HomeLayer.Busy || DecorSync.LocalMoving() != null)
        {
            return;
        }

        SendSnapshot(HomeRules.ShownKey, 0).Forget();
    }

    /// <summary>
    /// The decider: sends the host a snapshot of the home it shows (its live state, as a copy is made). <paramref name="ask"/>:
    /// the host's ask it answers, 0 for one after a change, <see cref="LastAsk"/> for the last one. Returns what happened.
    /// </summary>
    public static async UniTask<string> SendSnapshot(string home, int ask)
    {
        if (!WorldActionService.InSharedWorld || WorldActionService.LocalIsHost || home == null || !HomeRules.Same(home, HomeRules.ShownKey))
        {
            return "no snapshot: this game does not show that home";
        }

        HomeCopy copy;
        try
        {
            copy = HomeLayer.MakeCopy(home);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Homes] Could not take a snapshot of {HomeRules.HomeName(home)}: {e.Message}");
            return "no snapshot: " + e.Message;
        }

        s_DirtyAt = -1f;
        s_StoreFingerprint = HomeLayer.StoresFingerprint();
        s_SnapshotOut = true;
        s_SnapshotOutSince = Time.realtimeSinceStartup;
        SnapshotsSent++;
        string what = $"{(ask == LastAsk ? "last snapshot" : ask > 0 ? $"snapshot for the host's ask #{ask}" : "snapshot")} of {HomeRules.HomeName(home)}: {copy.Home.Summary}";
        try
        {
            await HomeHandler.SendSnapshot(home, ask, copy, ++s_NextTarget);
            LastSnapshot = "sent " + what;
            Debug.Log($"[Homes] Sent the host a {what}.");
            return "sent the host a " + what;
        }
        catch (Exception e)
        {
            LastSnapshot = $"not kept: {what} ({e.Message})";
            Debug.LogWarning($"[Homes] The host did not keep the {what}: {e.Message}");
            return $"the host did not keep the {what}: {e.Message}";
        }
        finally
        {
            s_SnapshotOut = false;
        }
    }

    /// <summary>The decider leaving the home it shows (a switch): its last snapshot, kept by the host, before it goes.</summary>
    public static async UniTask<string> GiveUp(string home)
    {
        s_GaveUp.Add(home);
        return await SendSnapshot(home, LastAsk);
    }

    // ------------------------------------------------------------------ the host's side

    /// <summary>The host kept a decider's snapshot: the waits it answers end.</summary>
    public static void Kept(string home, int ask, string summary)
    {
        SnapshotsKept++;
        LastSnapshot = $"kept {summary}";
        foreach (Waiter waiter in s_Waiters.Where(w => HomeRules.Same(w.Home, home) && (ask == LastAsk || ask >= w.Ask)).ToList())
        {
            s_Waiters.Remove(waiter);
            waiter.Done.TrySetResult(summary);
        }
    }

    private static async UniTask<string> Wait(Waiter waiter)
    {
        (bool answered, string summary) = await UniTask.WhenAny(waiter.Done.Task, UniTask.Delay(TimeSpan.FromSeconds(WaitSeconds), ignoreTimeScale: true));
        if (!answered)
        {
            s_Waiters.Remove(waiter);
            return $"{HomeRules.HomeName(waiter.Home)}: no snapshot in {WaitSeconds:0} s (the host keeps its last one)";
        }

        return $"{HomeRules.HomeName(waiter.Home)}: {summary}";
    }

    private static Waiter AddWaiter(string home, int ask)
    {
        Waiter waiter = new Waiter { Home = home, Ask = ask, Done = new UniTaskCompletionSource<string>() };
        s_Waiters.Add(waiter);
        return waiter;
    }

    /// <summary>
    /// The host, before a save writes the records: every home a client decides is asked for a fresh snapshot (at most
    /// <see cref="WaitSeconds"/>). Returns a line per home.
    /// </summary>
    public static async UniTask<List<string>> RefreshDecidedHomes()
    {
        List<string> lines = new List<string>();
        if (!WorldActionService.InSharedWorld || !WorldActionService.LocalIsHost)
        {
            return lines;
        }

        List<UniTask<string>> waits = new List<UniTask<string>>();
        foreach (KeyValuePair<string, int> pair in s_Deciders.Where(p => p.Value != 0 && p.Value != HostActor).ToList())
        {
            int ask = ++s_NextAsk;
            waits.Add(Wait(AddWaiter(pair.Key, ask)));
            HomeHandler.AskSnapshot(pair.Key, ask);
        }

        if (waits.Count > 0)
        {
            lines.AddRange(await UniTask.WhenAll(waits));
        }

        return lines;
    }

    /// <summary>
    /// The host about to show a home a client decides: from now the host decides it (told to every game; the client sends its
    /// last snapshot), and the switch waits for that snapshot (at most <see cref="WaitSeconds"/>). Returns what happened.
    /// </summary>
    public static async UniTask<string> TakeOver(string home)
    {
        if (!WorldActionService.InSharedWorld || !WorldActionService.LocalIsHost || home == null)
        {
            return "nothing to take over";
        }

        s_Deciders.TryGetValue(home, out int decider);
        s_TakingOver = home;
        if (decider == 0 || decider == HostActor)
        {
            return $"{HomeRules.HomeName(home)}: no other game decides it";
        }

        TakeOvers++;
        Waiter waiter = AddWaiter(home, int.MaxValue); // only a last snapshot answers it
        Set(home, HostActor);
        HomeHandler.TellDecider(home, HostActor);
        return "taken over from actor " + decider + ": " + await Wait(waiter);
    }

    /// <summary>The host's switch is over (done or failed): the table follows what it shows now.</summary>
    public static void EndTakeOver()
    {
        if (s_TakingOver == null)
        {
            return;
        }

        s_TakingOver = null;
        Recompute();
    }

    // ------------------------------------------------------------------ rooms, worlds, the join snapshot

    public static void RoomChanged()
    {
        s_Deciders.Clear();
        s_ShownSince.Clear();
        s_TakingOver = null;
        s_GaveUp.Clear();
        s_DirtyAt = -1f;
        s_SnapshotOut = false;
        foreach (Waiter waiter in s_Waiters)
        {
            waiter.Done.TrySetResult("the room changed");
        }

        s_Waiters.Clear();
    }

    public static void ResetWorld()
    {
        s_GaveUp.Clear();
        s_DirtyAt = -1f;
        s_SnapshotOut = false;
        s_StoreFingerprint = null;
    }

    public static void Write(BinaryWriter writer)
    {
        writer.Write(s_Deciders.Count);
        foreach (KeyValuePair<string, int> pair in s_Deciders)
        {
            writer.Write(pair.Key);
            writer.Write(pair.Value);
        }
    }

    public static void Read(BinaryReader reader)
    {
        s_Deciders.Clear();
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            string home = reader.ReadString();
            s_Deciders[home] = reader.ReadInt32();
        }
    }

    private static string Capital(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    public static object Report() => new
    {
        deciders = s_Deciders.ToDictionary(p => p.Key, p => p.Value),
        decidesShownHome = DecidesShownHome,
        takingOver = s_TakingOver,
        changeWaiting = s_DirtyAt >= 0f,
        snapshotOut = s_SnapshotOut,
        snapshotsSent = SnapshotsSent,
        snapshotsKept = SnapshotsKept,
        handovers = Handovers,
        takeOvers = TakeOvers,
        waiting = s_Waiters.Count,
        lastSnapshot = LastSnapshot,
    };
}
