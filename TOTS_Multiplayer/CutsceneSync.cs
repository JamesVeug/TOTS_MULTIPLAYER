using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RealtimeService;
using TotS;
using TotS.Character.NPCCharacter;
using TotS.Cutscenes;
using TotS.Timeline;
using UnityEngine;
using WW;

namespace Multiplayer;

/// <summary>What a game plays (backlog A-09). The night's scenes are G-19's and G-23's, not counted here.</summary>
public enum CutsceneKind : byte
{
    None = 0,

    /// <summary>A cutscene manager scene (<c>CutsceneManager</c>, state "Cutscene"): staged at its own location, the game hides every villager.</summary>
    Scene = 1,

    /// <summary>A quest cutscene (<c>QuestCutscene</c>, state "CutScene"): a quest node's timeline played in the world.</summary>
    Quest = 2,

    /// <summary>The credits (<c>CreditsGameState</c>).</summary>
    Credits = 3,
}

/// <summary>
/// Cutscenes in a shared world (backlog A-09; the rule is in <c>docs/systems/18-cutscenes.md</c>).
/// <list type="bullet">
/// <item><b>Each player watches their own game's cutscenes; the others carry on.</b> Every game tells the others what its player
/// watches (<see cref="CutsceneService"/>), which their name tag over that player's hobbit shows.</item>
/// <item><b>No cutscene changes the shared world for the others.</b> In a shared world the game's suppression of every villager on
/// a cutscene manager scene is skipped (<see cref="BeforeUpdatePrimaryNPCs"/>: they are everyone's), and such a scene's time markers
/// and its reset at the end never set the shared clock (<see cref="SkipTimeMarker"/>, <see cref="SkipTimeReset"/>).</item>
/// <item><b>The watcher's game hides what would stand in its scene:</b> during a cutscene manager scene the villagers (the game's own
/// visibility requests) and the other players' hobbits (their renderers) are hidden on that game only, and shown again when it ends.
/// Name tags are hidden during any cutscene that holds the player, and during the night.</item>
/// </list>
/// Outside a shared world nothing here changes the game.
/// </summary>
public static class CutsceneSync
{
    /// <summary>The context of this mod's visibility request on a villager hidden for a cutscene.</summary>
    public const string VisibilityContext = "Multiplayer.Cutscene";

    // Above the game's own "show" requests (none on villagers above 10); hiding wins over every one of them
    private const int VisibilityPriority = 1000;

    private const int MaxHistory = 30;

    /// <summary>What one game plays: its kind (none when nothing) and the cutscene's name.</summary>
    public readonly struct Watching : IEquatable<Watching>
    {
        public readonly CutsceneKind Kind;
        public readonly string Name;

        public Watching(CutsceneKind kind, string name)
        {
            Kind = kind;
            Name = kind == CutsceneKind.None ? "" : name ?? "";
        }

        public bool IsWatching => Kind != CutsceneKind.None;

        /// <summary>[version: byte = 1][kind: byte][name: string]</summary>
        public byte[] Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write((byte)1);
                writer.Write((byte)Kind);
                writer.Write(Name ?? "");
            }

            return stream.ToArray();
        }

        public static Watching Deserialize(byte[] data)
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(data ?? new byte[0]));
            byte version = reader.ReadByte();
            if (version != 1)
            {
                throw new InvalidDataException("cutscene state version " + version);
            }

            CutsceneKind kind = (CutsceneKind)reader.ReadByte();
            return new Watching(kind, reader.ReadString());
        }

        public bool Equals(Watching other) => Kind == other.Kind && string.Equals(Name ?? "", other.Name ?? "", StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is Watching other && Equals(other);

        public override int GetHashCode() => ((int)Kind * 397) ^ (Name ?? "").GetHashCode();

        public override string ToString() => Kind switch
        {
            CutsceneKind.None => "nothing",
            CutsceneKind.Scene => $"cutscene manager scene '{Name}'",
            CutsceneKind.Quest => $"quest cutscene '{Name}'",
            CutsceneKind.Credits => "the credits",
            _ => $"{Kind} '{Name}'",
        };
    }

    /// <summary>What another player's game plays, as it last said.</summary>
    public sealed class PlayerCutscene
    {
        public string UserID;
        public string PlayerName;
        public Watching Watching;

        /// <summary>When this game heard it (realtimeSinceStartup), less how long it had played by then (from a join snapshot).</summary>
        public float Since;
    }

    public sealed class HistoryEntry
    {
        public string Utc;
        public string Text;
    }

    private static readonly Dictionary<string, PlayerCutscene> s_Players = new Dictionary<string, PlayerCutscene>(StringComparer.OrdinalIgnoreCase);

    // What this game hides now: the villagers' renderer controls it asked to hide, the renderers of remote hobbits it switched off
    private static readonly HashSet<BaseCharacterRenderers> s_HiddenVillagers = new HashSet<BaseCharacterRenderers>();
    private static readonly HashSet<Renderer> s_HiddenRenderers = new HashSet<Renderer>();
    private static readonly List<Renderer> s_RendererBuffer = new List<Renderer>();

    private static readonly List<HistoryEntry> s_History = new List<HistoryEntry>();

    // Cutscene controllers whose time markers set the clock (outside a shared world): their reset at the end is let through
    private static readonly HashSet<int> s_MarkersApplied = new HashSet<int>();

    private static bool s_WasShared;
    private static float s_NextPrune;

    /// <summary>What this game plays now.</summary>
    public static Watching Local { get; private set; }

    /// <summary>Since when (realtimeSinceStartup) this game plays <see cref="Local"/>.</summary>
    public static float LocalSince { get; private set; }

    /// <summary>This game is in a day transition (the night's question, scenes or summary).</summary>
    public static bool InNight { get; private set; }

    /// <summary>A cutscene (or the night) holds this game's player: its UI is off, so are the name tags.</summary>
    public static bool LocalHoldsPlayer => Local.IsWatching || InNight;

    /// <summary>This game hides the villagers and the other hobbits for its cutscene now.</summary>
    public static bool Hiding { get; private set; }

    public static int HiddenVillagers => s_HiddenVillagers.Count;
    public static int HiddenHobbitRenderers => s_HiddenRenderers.Count;

    /// <summary>Times this game's suppression of the villagers was skipped (a cutscene manager scene in a shared world).</summary>
    public static int SuppressionsSkipped { get; private set; }

    /// <summary>A cutscene's time markers and resets not applied in a shared world.</summary>
    public static int TimeMarkersSkipped { get; private set; }
    public static int TimeResetsSkipped { get; private set; }
    public static string LastTimeSkipped { get; private set; }

    /// <summary>Cutscenes this game played since it started, and how many of them it hid the world for.</summary>
    public static int Started { get; private set; }
    public static int ScenesHidden { get; private set; }

    public static IReadOnlyList<HistoryEntry> History => s_History;

    public static IEnumerable<PlayerCutscene> Players => s_Players.Values;

    private static bool Shared => WorldActionService.InSharedWorld;

    // ------------------------------------------------------------------ this game's cutscene

    /// <summary>Every frame (from <see cref="CutsceneService"/>): what this game plays, and what it hides for it.</summary>
    public static void Tick()
    {
        Watching now = Detect(out bool night);
        InNight = night;
        if (!now.Equals(Local))
        {
            Watching old = Local;
            Local = now;
            LocalSince = Time.realtimeSinceStartup;
            if (now.IsWatching)
            {
                Started++;
                Note($"This game plays {now}" + (old.IsWatching ? $" (after {old})." : "."));
            }
            else
            {
                Note($"This game's {old} is over.");
            }
        }

        bool shared = Shared;
        if (shared && Local.Kind == CutsceneKind.Scene)
        {
            HideWorld();
        }
        else if (Hiding)
        {
            ShowWorld();
        }

        if (shared != s_WasShared)
        {
            s_WasShared = shared;
            ReapplySuppression();
        }

        if (Time.realtimeSinceStartup >= s_NextPrune)
        {
            s_NextPrune = Time.realtimeSinceStartup + 2f;
            PrunePlayers();
        }
    }

    private static Watching Detect(out bool night)
    {
        night = false;
        try
        {
            TotsGameStates states = Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates s) ? s : null;
            night = states != null && states.DayTransitionGameState != null && states.DayTransitionGameState.Enabled;

            if (Singleton<CutsceneManager>.TryGetInstance(out CutsceneManager manager) && manager != null && manager.IsPlayingCutscene)
            {
                return new Watching(CutsceneKind.Scene, manager.m_ActiveCutsceneDefinition?.CutsceneName ?? "?");
            }

            if (states != null)
            {
                QuestCutSceneGameState quest = states.QuestCutSceneState;
                if (quest != null && quest.m_Current != null)
                {
                    UnityEngine.Playables.PlayableDirector director = quest.m_Current.m_Director;
                    return new Watching(CutsceneKind.Quest, director != null ? director.name : "?");
                }

                if (states.CreditsGameState != null && states.CreditsGameState.Enabled)
                {
                    return new Watching(CutsceneKind.Credits, "Credits");
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Cutscenes] Could not read what this game plays: " + e.Message);
        }

        return default;
    }

    /// <summary>
    /// A cutscene manager scene plays here in a shared world: the villagers and the other players' hobbits are hidden on this game
    /// (the game hides its villagers for such a scene; here they run on for everyone, so they are only made invisible). Run every
    /// frame meanwhile, so a villager spawned or a hobbit dressed during the scene is hidden too.
    /// </summary>
    private static void HideWorld()
    {
        if (!Hiding)
        {
            Hiding = true;
            ScenesHidden++;
        }

        foreach (NpcSync.Villager villager in NpcSync.Villagers.Values)
        {
            NPCHub hub = NpcSync.HubOf(villager);
            BaseCharacterRenderers renderers = hub != null && hub.Art != null ? hub.Art.Renderers : null;
            if (renderers == null)
            {
                continue;
            }

            renderers.RequestVisible(visible: false, VisibilityContext, VisibilityPriority); // no change if asked already
            if (s_HiddenVillagers.Add(renderers))
            {
                // A hidden animator culls, and a villager this game drives would wait for its generic animations meanwhile
                NpcSync.AnimateAlwaysForCutscene(hub.Character, true);
            }
        }

        foreach (RemotePlayer remote in RemotePlayer.All)
        {
            s_RendererBuffer.Clear();
            remote.GetComponentsInChildren(true, s_RendererBuffer);
            foreach (Renderer renderer in s_RendererBuffer)
            {
                if (renderer != null && !renderer.forceRenderingOff)
                {
                    renderer.forceRenderingOff = true;
                    s_HiddenRenderers.Add(renderer);
                }
            }
        }

        s_RendererBuffer.Clear();
    }

    /// <summary>Shows again everything <see cref="HideWorld"/> hid.</summary>
    private static void ShowWorld()
    {
        int villagers = 0;
        foreach (BaseCharacterRenderers renderers in s_HiddenVillagers)
        {
            if (renderers != null)
            {
                renderers.RemoveVisibilityRequest(VisibilityContext);
                villagers++;
            }
        }

        s_HiddenVillagers.Clear();
        NpcSync.StopAnimateAlwaysForCutscene();

        int hobbits = 0;
        foreach (Renderer renderer in s_HiddenRenderers)
        {
            if (renderer != null)
            {
                renderer.forceRenderingOff = false;
                hobbits++;
            }
        }

        s_HiddenRenderers.Clear();
        Hiding = false;
        Note($"Shown again after the cutscene: {villagers} villagers, {hobbits} renderers of other players' hobbits.");
    }

    // ------------------------------------------------------------------ the game's own changes to the shared world

    /// <summary>
    /// Prefix of <c>NPCManager.UpdatePrimaryNPCs</c> (the game state changed): the game suppresses every villager (hidden, its scenario
    /// cancelled) when the new state's AI is <c>Disabled</c>, a cutscene manager scene's. In a shared world the villagers are
    /// everyone's, so none is suppressed (and any suppression is lifted); the watcher's game only hides them (<see cref="HideWorld"/>).
    /// </summary>
    public static bool BeforeUpdatePrimaryNPCs(NPCManager manager, GameStateManager.IStateCapabilityAI capability)
    {
        if (!Shared || manager == null)
        {
            return true;
        }

        if (capability != null && capability.GetAIAvailabilityBehaviour() == GameStateManager.IStateCapabilityAI.GameStateAIAvailabilityBehaviour.Disabled)
        {
            SuppressionsSkipped++;
            Note("The game's suppression of every villager for this cutscene skipped: in a shared world they are everyone's (hidden on this game only).");
        }

        foreach (NPCManager.NPCLookup lookup in manager.m_NPCLookup)
        {
            try
            {
                lookup?.Data?.SetSupressNPC(false);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Cutscenes] Could not lift the suppression of {lookup?.ID?.ID}: {e.Message}");
            }
        }

        return false;
    }

    /// <summary>Entering or leaving a shared world mid-cutscene: the villagers' suppression as the current game state wants it.</summary>
    private static void ReapplySuppression()
    {
        try
        {
            if (!Singleton<NPCManager>.TryGetInstance(out NPCManager manager) || manager == null || !Singleton<GameStateManager>.Exists)
            {
                return;
            }

            GameStateManager.IStateCapabilityAI capability = Singleton<GameStateManager>.Instance.StateCapabilityAI;
            if (capability != null)
            {
                manager.UpdatePrimaryNPCs(capability); // the prefix above decides in a shared world
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Cutscenes] Could not reapply the villagers' suppression: " + e.Message);
        }
    }

    /// <summary>
    /// Prefix of <c>CutsceneController.OnNotify</c> for a time marker: in a shared world a cutscene never sets the shared clock (it
    /// plays at the shared time of day; the others' sky, villagers' schedules and shops carry on). True: skip it. A marker applied
    /// (outside a shared world) is noted, so that the scene's reset puts the time back even if the world is shared by then.
    /// </summary>
    public static bool SkipTimeMarker(CutsceneController controller, DateTimeOverrideMarker marker)
    {
        if (marker == null)
        {
            return false;
        }

        if (!Shared)
        {
            if (controller != null)
            {
                s_MarkersApplied.Add(controller.GetInstanceID());
            }

            return false;
        }

        TimeMarkersSkipped++;
        LastTimeSkipped = $"marker to {ClockService.Text(marker.OverrideDateTime)} in {Local}";
        Note($"A cutscene's time marker ({ClockService.Text(marker.OverrideDateTime)}) skipped: in a shared world no cutscene sets the shared clock.");
        return true;
    }

    /// <summary>
    /// Prefix of <c>CutsceneResetDateTimeOverrides.CutsceneFinished</c>: in a shared world its reset is skipped with the markers. But
    /// a scene whose markers set the clock (it started before the world was shared) puts the time back as the game does. True: skip it.
    /// </summary>
    public static bool SkipTimeReset(CutsceneResetDateTimeOverrides reset)
    {
        if (reset == null)
        {
            return false;
        }

        bool applied = reset.m_CutsceneController != null && s_MarkersApplied.Remove(reset.m_CutsceneController.GetInstanceID());
        if (!Shared || applied)
        {
            if (Shared)
            {
                Note("A cutscene's reset of the clock let through: its time markers set the clock before the world was shared, so it puts the time back.");
            }

            return false;
        }

        TimeResetsSkipped++;
        string to = reset.m_ResetToPreviousDateTimeValue ? "the time it started at" : ClockService.Text(reset.m_DateTimeResetValue);
        LastTimeSkipped = $"reset to {to}";
        Note($"A cutscene's reset of the clock (to {to}) skipped: in a shared world no cutscene sets the shared clock.");
        return true;
    }

    // ------------------------------------------------------------------ the other players

    /// <summary>What another player's game plays (from <see cref="CutsceneService"/>).</summary>
    public static void SetPlayer(string userID, string playerName, Watching watching, float playedSeconds = 0f)
    {
        if (string.IsNullOrEmpty(userID))
        {
            return;
        }

        s_Players.TryGetValue(userID, out PlayerCutscene known);
        if (!watching.IsWatching)
        {
            if (known != null)
            {
                s_Players.Remove(userID);
                Note($"{playerName}'s {known.Watching} is over.");
            }

            return;
        }

        if (known != null && known.Watching.Equals(watching))
        {
            return;
        }

        s_Players[userID] = new PlayerCutscene
        {
            UserID = userID,
            PlayerName = playerName,
            Watching = watching,
            Since = Time.realtimeSinceStartup - Mathf.Max(0f, playedSeconds),
        };
        Note($"{playerName} is watching {watching}.");
    }

    public static PlayerCutscene PlayerOf(string userID)
    {
        return !string.IsNullOrEmpty(userID) && s_Players.TryGetValue(userID, out PlayerCutscene known) ? known : null;
    }

    /// <summary>The line under a remote hobbit's name while its player watches a cutscene, or null.</summary>
    public static string TagLine(string userID)
    {
        PlayerCutscene known = PlayerOf(userID);
        if (known == null)
        {
            return null;
        }

        return known.Watching.Kind == CutsceneKind.Credits ? "watching the credits" : "watching a cutscene";
    }

    public static void ClearPlayers()
    {
        s_Players.Clear();
    }

    private static void PrunePlayers()
    {
        if (s_Players.Count == 0)
        {
            return;
        }

        HashSet<string> present = new HashSet<string>(WorldActionService.PlayersInRoom().Select(p => p.UserID).Where(u => u != null), StringComparer.OrdinalIgnoreCase);
        foreach (string gone in s_Players.Keys.Where(u => !present.Contains(u)).ToList())
        {
            Note($"{s_Players[gone].PlayerName} left the room during {s_Players[gone].Watching}.");
            s_Players.Remove(gone);
        }
    }

    public static void Note(string text)
    {
        Debug.Log("[Cutscenes] " + text);
        s_History.Add(new HistoryEntry { Utc = DateTime.UtcNow.ToString("HH:mm:ss.fff"), Text = text });
        if (s_History.Count > MaxHistory)
        {
            s_History.RemoveAt(0);
        }
    }
}
