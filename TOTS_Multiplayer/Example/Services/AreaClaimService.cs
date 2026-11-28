using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using TotS;
using TotS.Streaming;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// Who decides each area (backlog G-11; the rule is in <c>docs/systems/14-authority-and-areas.md</c>). An area is one
    /// scene of the streamed world (it has a <see cref="StreamingWorldScene"/>, so a <c>LoadCount</c>) that holds world state
    /// (a <see cref="StreamedScene"/> once loaded), keyed by its lower-cased path: the grid tiles <c>World_x_y</c>,
    /// <c>HouseInterior</c>, and scenes every game keeps loaded (<c>World_Additive_Foraging</c> and others: always the host's).
    /// <list type="bullet">
    /// <item>A client claims every area it loads (<see cref="ClaimAreaNetworkEvent"/>, once the scene has read its state:
    /// <c>StreamingScene.LoadEnd</c>) and releases it when it starts unloading it (<see cref="ReleaseAreaNetworkEvent"/>:
    /// <c>PreUnloading</c>, before <c>UnloadStart</c> writes its buffer). It finds out by looking at its
    /// <c>StreamingManager</c> five times a second, so nothing a world load or unload does is missed.</item>
    /// <item>The host decides. It refuses a claim while its own <see cref="StreamingWorldScene.LoadCount"/> for that scene
    /// is above zero (loaded or queued). When it is zero the host waits <see cref="ClaimGraceSeconds"/> from the claim, for
    /// its own load to start (its copy of the client's hobbit enters the zone one network delay plus 0.15 s of playback
    /// after the client's), and <see cref="HostLeftGraceSeconds"/> from the last moment it had the scene; then it grants the
    /// area to the first claim it received that still holds it, and records the owner.</item>
    /// <item>When the host loads an area a client owns, the host decides it from then on and the owner becomes a replica.
    /// When an owner releases an area, the host hands it to the earliest other client still holding it, or it is unowned;
    /// when the host lets go of an area clients hold, the earliest gets it after <see cref="HostLeftGraceSeconds"/>.
    /// A player who leaves the room releases everything.</item>
    /// <item>No area state moves here (that is G-12): the table only says who decides.</item>
    /// </list>
    /// The host sends the table (<see cref="AreaTableNetworkEvent"/>) at the end of every frame it changed in, and in the
    /// join snapshot.
    /// </summary>
    public class AreaClaimService : ANetworkService
    {
        /// <summary>A claim of an area the host has not loaded waits this long for the host's own load to start.</summary>
        public const float ClaimGraceSeconds = 1.0f;

        /// <summary>
        /// After the host stops having an area, clients still holding it wait this long before one is given it: a client
        /// walking out with the host's copy of its hobbit unloads the area too, and its release arrives a little later.
        /// </summary>
        public const float HostLeftGraceSeconds = 3.0f;

        private const float PollSeconds = 0.2f;
        private const int LogSize = 80;

        private static AreaClaimService s_Local;

        // Scene keys seen holding world state (a StreamedScene once loaded), on this game: only those are areas
        private static readonly HashSet<string> s_StatefulKeys = new HashSet<string>(StringComparer.Ordinal);

        public override ServiceTypes ServiceType => ServiceTypes.AreaClaimService;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static AreaClaimService Local => s_Local;

        /// <summary>Whether this service reads this game's scenes. A test bot's does not: it runs in the host's process.</summary>
        protected virtual bool IsGame => true;

        public enum AreaRole
        {
            /// <summary>Not in a room, or not synced yet.</summary>
            None,
            Host,
            Client,
        }

        /// <summary>The host's record of one area.</summary>
        public sealed class Area
        {
            public string Key;
            public string Name;
            public readonly List<HeldBy> Holders = new List<HeldBy>();
            public int OwnerActor;
            public string OwnerName = "";
            public float OwnerSince = -1f;
            public bool HostHas;
            public int HostLoadCount;
            public float HostLastHad = float.NegativeInfinity;

            // Whether the host had it at the last check, to log the moment it lets go of an area clients still hold
            public bool HostHadAtLastCheck;
        }

        /// <summary>A client that has an area loaded, on the host.</summary>
        public sealed class HeldBy
        {
            public int Actor;
            public string Name;
            public int ClaimNumber;
            public float ClaimedAt;
            public string Role = AreaTable.Pending;

            // It has been a replica of this area: if it gets the area later, it is handed on, not granted
            public bool WasReplica;
        }

        /// <summary>One line of the decision log.</summary>
        public readonly struct Decision
        {
            public readonly float At;
            public readonly string Text;

            public Decision(float at, string text)
            {
                At = at;
                Text = text;
            }
        }

        // Host
        private readonly Dictionary<string, Area> m_Areas = new Dictionary<string, Area>(StringComparer.Ordinal);
        private int m_ClaimNumber;
        private int m_Version;
        private string m_LastSignature;

        // A claim or release changed the table: sent at the end of the frame, once for every claim that arrived in it
        private bool m_TableDirty;

        // Client: claims sent and not released (key -> name), and the host's latest table
        private readonly Dictionary<string, string> m_Claimed = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> m_LoggedRoles = new Dictionary<string, string>(StringComparer.Ordinal);
        private AreaTable m_Table;

        private readonly List<Decision> m_Log = new List<Decision>();
        private float m_NextPoll;

        public AreaRole Role { get; private set; } = AreaRole.None;

        // Host counters
        public int ClaimsReceived { get; private set; }
        public int Granted { get; private set; }
        public int Refused { get; private set; }
        public int OwnedByOther { get; private set; }
        public int ReleasesReceived { get; private set; }
        public int HostTookOver { get; private set; }
        public int HandedOn { get; private set; }
        public int TablesSent { get; private set; }

        // Client counters
        public int ClaimsSent { get; private set; }
        public int ReleasesSent { get; private set; }
        public int TablesReceived { get; private set; }

        /// <summary>The decision log, oldest first (the last <see cref="LogSize"/> lines).</summary>
        public IReadOnlyList<Decision> DecisionLog => m_Log;

        /// <summary>Client: the areas it has claimed and not released (key -> name).</summary>
        public IReadOnlyDictionary<string, string> Claimed => m_Claimed;

        /// <summary>The host: its own table as it stands. A client: the host's latest. Null when there is none.</summary>
        public AreaTable CurrentTable => Role == AreaRole.Host ? BuildTable() : m_Table;

        protected override void Awake()
        {
            base.Awake();
            if (IsGame)
            {
                s_Local = this;
            }
        }

        private void OnDestroy()
        {
            if (s_Local == this)
            {
                s_Local = null;
            }
        }

        protected override void StartListeningForPackets()
        {
            // Every packet is sent by this service itself, straight to the layer. The pre-send callbacks exist because the
            // dispatcher drops a packet nobody pre-sends; a broadcast through it is refused.
            OnPreSendPacket<ClaimAreaNetworkEvent>(_ => false);
            OnPreSendPacket<ReleaseAreaNetworkEvent>(_ => false);
            OnPreSendPacket<AreaTableNetworkEvent>(_ => false);
            OnReceivedPacket<ClaimAreaNetworkEvent>(OnClaim);
            OnReceivedPacket<ReleaseAreaNetworkEvent>(OnRelease);
            OnReceivedPacket<AreaTableNetworkEvent>(OnTable);
        }

        // A table that arrives during a join is older than the snapshot, or the claims the joiner sends once synced
        // bring a newer one
        protected override bool KeepUntilSynced(PacketCodes code) => code != PacketCodes.AreaTable;

        private bool InRoomWithOthers => m_RealtimeLayer != null && m_RealtimeLayer.HasJoinedRoom &&
                                         m_RealtimeLayer.ActivePlayers != null && m_RealtimeLayer.ActivePlayers.Count >= 2;

        private AreaRole CurrentRole()
        {
            if (m_RealtimeLayer == null || !m_RealtimeLayer.HasJoinedRoom || !IsSynced)
            {
                return AreaRole.None;
            }

            return m_RealtimeLayer.LocalPlayerIsHost ? AreaRole.Host : AreaRole.Client;
        }

        // ------------------------------------------------------------------ this game's scenes

        private static bool TryGetStreaming(out StreamingManager streaming)
        {
            return Singleton<StreamingManager>.TryGetInstance(out streaming) && streaming != null && streaming.m_Scenes != null;
        }

        /// <summary>The scene's name (World_0_2), or its key's file name if it has no loader.</summary>
        public static string SceneName(StreamingScene scene, string key)
        {
            if (scene?.m_Loader != null && !string.IsNullOrEmpty(scene.m_Loader.SceneName))
            {
                return scene.m_Loader.SceneName;
            }

            return string.IsNullOrEmpty(key) ? "?" : Path.GetFileNameWithoutExtension(key);
        }

        /// <summary>
        /// The areas this game has loaded: scenes of the streamed world (a <see cref="StreamingWorldScene"/>) holding world
        /// state that have read it (<c>LoadEnd</c> has run) and have not started unloading (an unload still queued can be
        /// cancelled, so the scene counts until it starts).
        /// </summary>
        public static List<(string key, string name)> LoadedAreas(StreamingManager streaming)
        {
            List<(string, string)> areas = new List<(string, string)>();
            HashSet<string> worldScenes = new HashSet<string>(LoadCounts(streaming).Keys, StringComparer.Ordinal);
            foreach (KeyValuePair<string, StreamingScene> pair in streaming.m_Scenes)
            {
                // Only the scenes the world's streaming zones load and unload (a StreamingWorldScene). The others
                // (StreamingWorld itself) are loaded on every game from start to end: always the host's.
                StreamingScene scene = pair.Value;
                if (!worldScenes.Contains(pair.Key) || scene?.m_Loader is not StreamingSceneLoaderRuntime loader)
                {
                    continue;
                }

                if (scene.StreamedScene != null)
                {
                    s_StatefulKeys.Add(pair.Key);
                }

                bool loaded = loader.m_State == StreamingSceneLoaderRuntime.State.PostLoading ||
                              loader.m_State == StreamingSceneLoaderRuntime.State.PostInitialLoad ||
                              loader.m_State == StreamingSceneLoaderRuntime.State.Active ||
                              loader.m_State == StreamingSceneLoaderRuntime.State.UnloadQueued;
                if (loaded && scene.StreamedScene != null)
                {
                    areas.Add((pair.Key, SceneName(scene, pair.Key)));
                }
            }

            return areas;
        }

        /// <summary>This game's <see cref="StreamingWorldScene.LoadCount"/> per scene key (loaded or queued while above zero).</summary>
        public static Dictionary<string, int> LoadCounts(StreamingManager streaming)
        {
            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (streaming.m_WorldScenes == null)
            {
                return counts;
            }

            foreach (StreamingWorldScene worldScene in streaming.m_WorldScenes)
            {
                if (worldScene == null || string.IsNullOrEmpty(worldScene.ScenePath))
                {
                    continue;
                }

                string key = worldScene.ScenePath.ToLowerInvariant();
                counts.TryGetValue(key, out int count);
                counts[key] = count + Math.Max(0, worldScene.LoadCount);
            }

            return counts;
        }

        /// <summary>This game's LoadCount for one scene; -1 when it is no scene of the streamed world here (always loaded).</summary>
        private static int LoadCountOf(StreamingManager streaming, string key)
        {
            if (streaming?.m_WorldScenes == null)
            {
                return -1;
            }

            int count = -1;
            foreach (StreamingWorldScene worldScene in streaming.m_WorldScenes)
            {
                if (worldScene != null && !string.IsNullOrEmpty(worldScene.ScenePath) && worldScene.ScenePath.ToLowerInvariant() == key)
                {
                    count = Math.Max(0, count) + Math.Max(0, worldScene.LoadCount);
                }
            }

            return count;
        }

        // ------------------------------------------------------------------ every frame

        // LateUpdate, not Update: an Update here would hide ANetworkService's (Unity calls the most derived one only)
        private void LateUpdate()
        {
            Role = CurrentRole();
            if (Role == AreaRole.Host && m_TableDirty)
            {
                m_TableDirty = false;
                SendTableIfChanged();
            }

            if (!IsGame || Role == AreaRole.None || Time.realtimeSinceStartup < m_NextPoll)
            {
                return;
            }

            m_NextPoll = Time.realtimeSinceStartup + PollSeconds;
            try
            {
                if (Role == AreaRole.Host)
                {
                    HostPoll();
                }
                else
                {
                    ClientPoll();
                }
            }
            catch (Exception e)
            {
                LogError("Area update failed: " + e);
            }
        }

        // ------------------------------------------------------------------ the host

        private void HostPoll()
        {
            if (!TryGetStreaming(out StreamingManager streaming))
            {
                return; // no world: decide nothing until there is one
            }

            float now = Time.realtimeSinceStartup;
            LoadedAreas(streaming); // learns which scenes hold state
            Dictionary<string, int> counts = LoadCounts(streaming);

            foreach (KeyValuePair<string, int> pair in counts)
            {
                if (pair.Value > 0 && !m_Areas.ContainsKey(pair.Key) && s_StatefulKeys.Contains(pair.Key))
                {
                    streaming.m_Scenes.TryGetValue(pair.Key, out StreamingScene scene);
                    m_Areas[pair.Key] = new Area { Key = pair.Key, Name = SceneName(scene, pair.Key) };
                }
            }

            foreach (Area area in m_Areas.Values)
            {
                // A scene that is no part of the streamed world here is loaded from start to end: the host's
                bool world = counts.TryGetValue(area.Key, out int count);
                area.HostLoadCount = count;
                area.HostHas = count > 0 || !world;
                if (area.HostHas)
                {
                    area.HostLastHad = now;
                }
            }

            // Players who left the room release everything they held, without a word
            foreach (Area area in m_Areas.Values)
            {
                for (int i = area.Holders.Count - 1; i >= 0; i--)
                {
                    HeldBy holder = area.Holders[i];
                    if (m_RealtimeLayer.GetPlayerByActorID(holder.Actor) == null)
                    {
                        RemoveHolder(area, i, "left the room");
                    }
                }
            }

            foreach (Area area in m_Areas.Values)
            {
                Reconcile(area, now);
            }

            foreach (string key in m_Areas.Values.Where(a => !a.HostHas && a.Holders.Count == 0 && a.OwnerActor == 0).Select(a => a.Key).ToList())
            {
                m_Areas.Remove(key);
            }

            SendTableIfChanged();
        }

        private void OnClaim(ClaimAreaNetworkEvent claim)
        {
            IPlayer sender = claim.Packet?.Sender;
            if (sender == null || sender.IsLocal || m_RealtimeLayer == null || !m_RealtimeLayer.LocalPlayerIsHost || string.IsNullOrEmpty(claim.Key))
            {
                return;
            }

            float now = Time.realtimeSinceStartup;
            string playerName = NameOf(sender);
            if (!m_Areas.TryGetValue(claim.Key, out Area area))
            {
                area = new Area { Key = claim.Key, Name = string.IsNullOrEmpty(claim.Name) ? SceneName(null, claim.Key) : claim.Name };
                m_Areas[claim.Key] = area;
            }

            if (area.Holders.Any(h => h.Actor == sender.ActorID))
            {
                Record($"{area.Name}: {playerName} claims it again; it holds it already (claim ignored).");
                return;
            }

            // The host's own count now, not at the last poll
            TryGetStreaming(out StreamingManager streaming);
            int hostCount = LoadCountOf(streaming, area.Key);
            area.HostLoadCount = Math.Max(0, hostCount);
            area.HostHas = hostCount != 0; // -1: always loaded (no streamed scene), or no world here: the host's
            if (area.HostHas)
            {
                area.HostLastHad = now;
            }

            HeldBy holder = new HeldBy { Actor = sender.ActorID, Name = playerName, ClaimNumber = ++m_ClaimNumber, ClaimedAt = now };
            area.Holders.Add(holder);
            ClaimsReceived++;
            string state = area.HostHas
                ? $"the host has it (LoadCount {area.HostLoadCount})"
                : area.OwnerActor != 0
                    ? $"{area.OwnerName} owns it"
                    : $"the host has not loaded it: waiting {ClaimGraceSeconds:0.0} s for its own load";
            Record($"{area.Name}: claim #{holder.ClaimNumber} from {playerName} ({area.Holders.Count} holding it); {state}.");

            Reconcile(area, now);
            m_TableDirty = true;
        }

        private void OnRelease(ReleaseAreaNetworkEvent release)
        {
            IPlayer sender = release.Packet?.Sender;
            if (sender == null || sender.IsLocal || m_RealtimeLayer == null || !m_RealtimeLayer.LocalPlayerIsHost || string.IsNullOrEmpty(release.Key))
            {
                return;
            }

            ReleasesReceived++;
            if (!m_Areas.TryGetValue(release.Key, out Area area))
            {
                Record($"{(string.IsNullOrEmpty(release.Name) ? release.Key : release.Name)}: {NameOf(sender)} releases an area it never claimed (ignored).");
                return;
            }

            int index = area.Holders.FindIndex(h => h.Actor == sender.ActorID);
            if (index < 0)
            {
                Record($"{area.Name}: {NameOf(sender)} releases it but does not hold it (ignored).");
                return;
            }

            RemoveHolder(area, index, "released it");
            Reconcile(area, Time.realtimeSinceStartup);
            m_TableDirty = true;
        }

        private void RemoveHolder(Area area, int index, string why)
        {
            HeldBy holder = area.Holders[index];
            area.Holders.RemoveAt(index);
            bool wasOwner = area.OwnerActor == holder.Actor;
            if (wasOwner)
            {
                area.OwnerActor = 0;
                area.OwnerName = "";
                area.OwnerSince = -1f;

                // G-12: a release comes with the owner's final snapshot; a player who left sends none
                AreaStateService state = GetComponent<AreaStateService>();
                if (state != null)
                {
                    if (m_RealtimeLayer.GetPlayerByActorID(holder.Actor) == null)
                    {
                        state.OnOwnerGone(area.Key, area.Name, holder.Name);
                    }
                    else
                    {
                        state.OnOwnerReleased(area.Key, area.Name, holder.Actor, holder.Name);
                    }
                }
            }

            string after = wasOwner
                ? area.HostHas ? " (it owned it; the host has it)" : area.Holders.Count > 0 ? $" (it owned it; handing it on to {area.Holders[0].Name})" : " (it owned it; unowned now)"
                : "";
            Record($"{area.Name}: {holder.Name} {why}{after}.");
        }

        /// <summary>The host: the client that owns an area now (G-12 asks it for snapshots). False when the host decides it or nobody does.</summary>
        public bool TryGetOwner(string key, out int actor, out string name)
        {
            if (Role == AreaRole.Host && key != null && m_Areas.TryGetValue(key, out Area area) && area.OwnerActor != 0)
            {
                actor = area.OwnerActor;
                name = area.OwnerName;
                return true;
            }

            actor = 0;
            name = "";
            return false;
        }

        /// <summary>The host: every area a client owns now.</summary>
        public List<(string key, string name, int actor, string ownerName)> OwnedAreas()
        {
            return Role != AreaRole.Host
                ? new List<(string, string, int, string)>()
                : m_Areas.Values.Where(a => a.OwnerActor != 0).Select(a => (a.Key, a.Name, a.OwnerActor, a.OwnerName)).ToList();
        }

        /// <summary>Applies the rule to one area: who decides it now, and each holder's role.</summary>
        private void Reconcile(Area area, float now)
        {
            if (area.HostHadAtLastCheck && !area.HostHas && area.OwnerActor == 0 && area.Holders.Count > 0)
            {
                Record($"{area.Name}: the host no longer has it loaded; {string.Join(", ", area.Holders.Select(h => h.Name))} still hold(s) it: " +
                       $"the earliest gets it in {HostLeftGraceSeconds:0.0} s unless it lets go first.");
            }

            area.HostHadAtLastCheck = area.HostHas;

            // A-18b: a client that shows another player's home does not decide the homestead's areas (its copy of the host's
            // home there is not kept up to date); its own last snapshot came before it said so
            if (!area.HostHas && area.OwnerActor != 0 && !MayOwn(area.Key, area.OwnerActor))
            {
                Record($"{area.Name}: {area.OwnerName} now shows another player's home: it no longer decides this area of the homestead.");
                GetComponent<AreaStateService>()?.OnOwnerReleased(area.Key, area.Name, area.OwnerActor, area.OwnerName);
                area.OwnerActor = 0;
                area.OwnerName = "";
                area.OwnerSince = -1f;
            }

            if (area.HostHas)
            {
                if (area.OwnerActor != 0)
                {
                    HostTookOver++;
                    Record($"{area.Name}: the host has loaded it (LoadCount {area.HostLoadCount}): the host decides it from now; {area.OwnerName} is a replica " +
                           "(the host's load waits for its last snapshot).");
                    GetComponent<AreaStateService>()?.OnHostTakeOver(area.Key, area.Name, area.OwnerActor, area.OwnerName);
                    area.OwnerActor = 0;
                    area.OwnerName = "";
                    area.OwnerSince = -1f;
                }
            }
            else if (area.OwnerActor == 0 && area.Holders.Count > 0)
            {
                HeldBy first = area.Holders.FirstOrDefault(h => MayOwn(area.Key, h.Actor));
                if (first != null && now - first.ClaimedAt >= ClaimGraceSeconds && now - area.HostLastHad >= HostLeftGraceSeconds)
                {
                    area.OwnerActor = first.Actor;
                    area.OwnerName = first.Name;
                    area.OwnerSince = now;
                    if (first.Role == AreaTable.Pending && !first.WasReplica)
                    {
                        Granted++;
                        string others = area.Holders.Count > 1 ? $"; then {string.Join(", ", area.Holders.Skip(1).Select(h => $"#{h.ClaimNumber} {h.Name}"))}" : "";
                        Record($"{area.Name}: granted to {first.Name} (claim #{first.ClaimNumber}, the first{others}); the host has not loaded it.");
                    }
                    else
                    {
                        HandedOn++;
                        string why = area.HostLastHad > first.ClaimedAt ? "the host left it" : "its owner let go of it";
                        Record($"{area.Name}: handed to {first.Name}, the earliest still holding it (claim #{first.ClaimNumber}): {why}.");
                    }
                }
            }

            foreach (HeldBy holder in area.Holders)
            {
                string role = area.HostHas || (area.OwnerActor != 0 && area.OwnerActor != holder.Actor)
                    ? AreaTable.Replica
                    : area.OwnerActor == holder.Actor
                        ? AreaTable.Owner
                        : AreaTable.Pending;
                if (role == holder.Role)
                {
                    continue;
                }

                if (holder.Role == AreaTable.Pending && role == AreaTable.Replica)
                {
                    if (area.HostHas)
                    {
                        Refused++;
                        Record($"{area.Name}: claim #{holder.ClaimNumber} from {holder.Name} refused: the host has it (LoadCount {area.HostLoadCount}, " +
                               $"{now - holder.ClaimedAt:0.00} s after the claim). {holder.Name} is a replica.");
                    }
                    else
                    {
                        OwnedByOther++;
                        Record($"{area.Name}: claim #{holder.ClaimNumber} from {holder.Name} refused: {area.OwnerName} owns it. {holder.Name} is a replica.");
                    }
                }

                holder.Role = role;
                holder.WasReplica |= role == AreaTable.Replica;
            }
        }

        /// <summary>A-18b: whether a client may decide an area: not one of the homestead's while it shows another player's home.</summary>
        private static bool MayOwn(string key, int actor) => HomeRules.HomeOf(actor).Length == 0 || !HomeLayer.IsHomesteadArea(key);

        private AreaTable BuildTable()
        {
            IPlayer local = m_RealtimeLayer?.GetLocalPlayer();
            AreaTable table = new AreaTable
            {
                Version = m_Version,
                HostActor = local?.ActorID ?? 0,
                HostName = local != null ? NameOf(local) : "",
            };

            foreach (Area area in m_Areas.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
            {
                AreaTable.Entry entry = new AreaTable.Entry
                {
                    Key = area.Key,
                    Name = area.Name,
                    HostHas = area.HostHas,
                    HostLoadCount = area.HostLoadCount,
                    OwnerActor = area.OwnerActor,
                    OwnerName = area.OwnerName ?? "",
                };

                foreach (HeldBy holder in area.Holders)
                {
                    entry.Holders.Add(new AreaTable.Holder { Actor = holder.Actor, Name = holder.Name, ClaimNumber = holder.ClaimNumber, Role = holder.Role });
                }

                table.Entries.Add(entry);
            }

            return table;
        }

        private void SendTableIfChanged()
        {
            AreaTable table = BuildTable();
            string signature = table.Signature();
            if (signature == m_LastSignature)
            {
                return;
            }

            m_LastSignature = signature;
            table.Version = ++m_Version;
            if (!InRoomWithOthers)
            {
                return;
            }

            m_RealtimeLayer.BroadcastPacket(PacketCodes.AreaTable, table.Serialize(), false, 0);
            TablesSent++;
            if (Configs.Debug_TraceLogging)
            {
                Log($"Sent the area table v{table.Version}: {Describe(table)}.");
            }
        }

        /// <summary>Areas a client has loaded, as text: World_0_2 Player2 (owner), ...</summary>
        public static string Describe(AreaTable table)
        {
            IEnumerable<string> parts = table.Entries
                .Where(e => e.Holders.Count > 0 || e.OwnerActor != 0)
                .Select(e => $"{e.Name} [{(e.HostHas ? "host" : e.OwnerActor != 0 ? e.OwnerName : "none")}: " +
                             $"{string.Join(", ", e.Holders.Select(h => h.Name + " " + h.Role))}]");
            string text = string.Join("; ", parts);
            return text.Length == 0 ? "no client has an area loaded" : text;
        }

        // ------------------------------------------------------------------ a client

        private void ClientPoll()
        {
            if (!TryGetStreaming(out StreamingManager streaming))
            {
                return;
            }

            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host == null || host.IsLocal)
            {
                return;
            }

            List<(string key, string name)> loaded = LoadedAreas(streaming);
            HashSet<string> loadedKeys = new HashSet<string>(loaded.Select(a => a.key), StringComparer.Ordinal);

            foreach (string key in m_Claimed.Keys.Where(k => !loadedKeys.Contains(k)).ToList())
            {
                SendRelease(key, m_Claimed[key]);
            }

            foreach ((string key, string name) in loaded)
            {
                if (!m_Claimed.ContainsKey(key) && !Multiplayer.HomeLayer.IsStaleTile(key))
                {
                    SendClaim(key, name);
                }
            }
        }

        /// <summary>
        /// Claims an area from the host and counts it as held here until <see cref="SendRelease"/>. A test bot uses it
        /// directly; a player's game claims what it loads.
        /// </summary>
        public void SendClaim(string key, string name)
        {
            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host == null || host.IsLocal)
            {
                return;
            }

            m_RealtimeLayer.SendCustomPacket(PacketCodes.ClaimArea, new ClaimAreaNetworkEvent(null, key, name).Serialize(), host.ActorID);
            m_Claimed[key] = name;
            ClaimsSent++;
            Record($"{name}: loaded here; claimed it from the host.");
        }

        /// <summary>Releases an area to the host.</summary>
        public void SendRelease(string key, string name)
        {
            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host == null || host.IsLocal)
            {
                return;
            }

            m_RealtimeLayer.SendCustomPacket(PacketCodes.ReleaseArea, new ReleaseAreaNetworkEvent(null, key, name).Serialize(), host.ActorID);
            m_Claimed.Remove(key);
            ReleasesSent++;
            m_LoggedRoles.Remove(key);
            Record($"{name}: unloading here; released it to the host.");
        }

        private void OnTable(AreaTableNetworkEvent tableEvent)
        {
            IPlayer sender = tableEvent.Packet?.Sender;
            if (sender == null || sender.IsLocal || !sender.IsHost)
            {
                return;
            }

            AreaTable table;
            try
            {
                table = AreaTable.Deserialize(tableEvent.Table);
            }
            catch (Exception e)
            {
                LogError($"Could not read the host's area table ({tableEvent.Table?.Length ?? 0} bytes): {e.Message}");
                return;
            }

            TablesReceived++;
            if (m_Table != null && table.Version <= m_Table.Version)
            {
                return; // older than what we have
            }

            m_Table = table;
            LogOwnRoles(table);
        }

        /// <summary>A client logs each change of its own role in an area it holds.</summary>
        private void LogOwnRoles(AreaTable table)
        {
            int localActor = m_RealtimeLayer.LocalPlayerActorID;
            foreach (AreaTable.Entry entry in table.Entries)
            {
                // A table sent before the host had this game's release can still list it: only areas held here count
                AreaTable.Holder own = entry.Holders.FirstOrDefault(h => h.Actor == localActor);
                if (own == null || !m_Claimed.ContainsKey(entry.Key))
                {
                    continue;
                }

                if (m_LoggedRoles.TryGetValue(entry.Key, out string before) && before == own.Role)
                {
                    continue;
                }

                m_LoggedRoles[entry.Key] = own.Role;
                string why = own.Role == AreaTable.Owner
                    ? "this game decides it (the host has not loaded it)"
                    : own.Role == AreaTable.Replica
                        ? entry.HostHas ? $"a replica: the host ({table.HostName}) decides it" : $"a replica: {entry.OwnerName} decides it"
                        : "claimed; nobody decides it yet (the host waits a moment for its own load, or after leaving it)";
                Record($"{entry.Name}: {why} (claim #{own.ClaimNumber}, table v{table.Version}).");
            }
        }

        // ------------------------------------------------------------------ join snapshot

        /// <summary>The host's table at the snapshot: [has table: bool][<see cref="AreaTable"/>].</summary>
        public override void GetSyncPacketData(BinaryWriter writer)
        {
            AreaTable table = BuildTable();
            table.Version = m_Version;
            writer.Write(true);
            table.Write(writer);
            Log($"Join snapshot: the area table v{table.Version} ({table.Entries.Count} area(s); {Describe(table)}).");
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            m_Table = null;
            m_Claimed.Clear();
            m_LoggedRoles.Clear();
            if (!reader.ReadBoolean())
            {
                return true;
            }

            m_Table = AreaTable.ReadFrom(reader);
            Log($"Join snapshot: the host's area table v{m_Table.Version} ({m_Table.Entries.Count} area(s); {Describe(m_Table)}).");
            return true;
        }

        public override void OnRoomStatusChanged(IRoom room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(room, roomChangeType);
            if (m_Areas.Count > 0 || m_Claimed.Count > 0)
            {
                Record($"Room {roomChangeType}: the area table starts again.");
            }

            m_Areas.Clear();
            m_Claimed.Clear();
            m_LoggedRoles.Clear();
            m_Table = null;
            m_LastSignature = null;
            m_TableDirty = false;
            m_ClaimNumber = 0;
        }

        // ------------------------------------------------------------------ helpers

        private static string NameOf(IPlayer player) => string.IsNullOrEmpty(player?.Name) ? "actor " + player?.ActorID : player.Name;

        private void Record(string text)
        {
            m_Log.Add(new Decision(Time.realtimeSinceStartup, text));
            if (m_Log.Count > LogSize)
            {
                m_Log.RemoveRange(0, m_Log.Count - LogSize);
            }

            Log(text);
        }
    }
}
