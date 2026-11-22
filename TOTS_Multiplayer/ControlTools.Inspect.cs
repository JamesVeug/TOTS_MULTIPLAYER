using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TotS;
using TotS.Barks;
using TotS.Character;
using TotS.Character.NPCCharacter;
using TotS.Quests;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>
/// Inspection tools for checking remote hobbits in game (G-06's open items, G-07's unseen fixes): what the game's
/// "is the player here" triggers counted, memory and frame timing from inside the game, and an NPC sent walking
/// through a hobbit.
/// </summary>
internal static partial class ControlTools
{
    private static void RegisterInspection(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_triggers",
            "TEST AID: the game's 'is the player here' triggers near the hobbits, and what they counted (G-06, G-07): bark triggers (a count " +
            "of real players inside; at 1 the area's barks are registered), quest placeholder signs (count and fade), camera volumes, and " +
            "the bark manager's barkers (the player's own barkers by speaker ID, the proximity barkers the location barks pick from, every " +
            "BarkerProximityTrigger and whose it is). For each trigger: distance from this game's hobbit and each remote hobbit (0 = inside), " +
            "and how often this mod kept a remote hobbit out of it or let the local hobbit count. events: the last trigger events, barks " +
            "started (who barked) and camera view changes, oldest first. In memory since the game started.",
            (Func<string, string>)TestTriggers,
            "{\"type\": \"object\", \"properties\": {" +
            "\"radius\": {\"type\": \"number\", \"description\": \"List triggers within this many metres of any hobbit (default 30).\"}, " +
            "\"all\": {\"type\": \"boolean\", \"description\": \"List every loaded trigger, however far.\"}, " +
            "\"events\": {\"type\": \"integer\", \"description\": \"How many of the latest events to return (default 40, max 200).\"}}}",
            readOnly: true);

        Add(addTool, "perf",
            "Memory and frame timing measured from inside this game (G-06): Unity's allocator (Profiler.GetTotalAllocatedMemoryLong / " +
            "Reserved, Mono heap), its memory counters (ProfilerRecorder: total, GC, graphics, system), GC.GetTotalMemory, and the process's " +
            "private bytes and working set (which Windows trims when memory is short; private bytes it does not). Frame timing over the " +
            "last 'seconds': frames, fps, frame times, and GPU / CPU frame times from FrameTimingManager where this build provides them. " +
            "Also the loaded world tiles and the hobbits, to say what was measured, and (A-02) the bytes and packets each packet code sent and received over the sampled seconds (traffic). The frame sampler starts at the first call.",
            (Func<string, Task<string>>)Perf,
            "{\"type\": \"object\", \"properties\": {" +
            "\"seconds\": {\"type\": \"number\", \"description\": \"Sample frames for this long before answering (0-20, default 3).\"}}}",
            readOnly: true);

        Add(addTool, "test_clock_heartbeat",
            "TEST AID (BUG-73, this session only): how often the host sends its clock when nothing changed (default 2 s), to see " +
            "whether a periodic lag spike follows it. On the host; 0.5-60 seconds, or 'reset'. Answers the old and new values.",
            (Func<string, Task<string>>)TestClockHeartbeat,
            "{\"type\": \"object\", \"properties\": {" +
            "\"seconds\": {\"type\": \"number\", \"description\": \"The new heartbeat in seconds (0.5-60).\"}, " +
            "\"reset\": {\"type\": \"boolean\", \"description\": \"Back to the default.\"}}}");

        Add(addTool, "test_perf_probe",
            "TEST AID (BUG-73, this session only): time every Update, LateUpdate and FixedUpdate of the MonoBehaviours in the chosen " +
            "assemblies, and the packet receive path per packet code, frame by frame (Harmony patches added now and removed with on: false). " +
            "multiplayer_perf then reports 'probe': for each long frame the timed work in it, and the costliest work overall. scope: 'mod' " +
            "(this mod and its transports, default), 'game' (Assembly-CSharp, -firstpass, WW.Core.Runtime: thousands of methods, the game " +
            "freezes for some seconds while they are patched) or assembly names. Answers what was patched.",
            (Func<string, Task<string>>)TestPerfProbe,
            "{\"type\": \"object\", \"properties\": {" +
            "\"on\": {\"type\": \"boolean\", \"description\": \"Switch the probe on (default true) or off.\"}, " +
            "\"scope\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}, \"description\": \"'mod', 'game' or assembly names (default ['mod']).\"}}}");

        Add(addTool, "test_npc_walk",
            "TEST AID: send an NPC walking with its own movement (the game's pathfinding and the navigation crowd's avoidance), and watch " +
            "how close it comes to each hobbit (G-07: NPCs should step round a remote hobbit). through = 'remote' (the nearest remote " +
            "hobbit) or 'local': the destination is that hobbit's position plus 'beyond' metres on the far side, so the straight path goes " +
            "through it. Or to = a point. start = warp the NPC there first. The NPC's own schedule may cancel the walk; the answer says so. " +
            "Waits until it arrives (or seconds).",
            (Func<string, Task<string>>)TestNpcWalk,
            "{\"type\": \"object\", \"properties\": {" +
            "\"npc\": {\"type\": \"string\", \"description\": \"Part of the NPC's object name (as npc_find or this tool's error lists them); nearest first.\"}, " +
            "\"through\": {\"type\": \"string\", \"enum\": [\"remote\", \"local\"], \"description\": \"Walk through this hobbit.\"}, " +
            "\"beyond\": {\"type\": \"number\", \"description\": \"With through: metres past the hobbit (default 4).\"}, " +
            "\"to\": " + PointSchema + ", " +
            "\"start\": " + PointSchema + ", " +
            "\"speed\": {\"type\": \"number\", \"description\": \"Walking speed, m/s (default: the NPC's own).\"}, " +
            "\"seconds\": {\"type\": \"number\", \"description\": \"Longest to wait (1-24, default 20).\"}}, \"required\": [\"npc\"]}");
    }

    // ---- test_triggers ----

    private static string TestTriggers(string argsJson)
    {
        JObject args = Args(argsJson);
        float radius = (float)(Number(args, "radius") ?? 30.0);
        bool all = Bool(args, "all");
        int events = Mathf.Clamp(Int(args, "events") ?? 40, 0, 200);

        TotS.PlayerManager.TryGetActivePlayer(out TotS.Player local);
        List<RemotePlayer> remotes = Object.FindObjectsOfType<RemotePlayer>().ToList();
        List<(string who, Vector3 point)> hobbits = new List<(string, Vector3)>();
        if (local != null)
        {
            hobbits.Add(("local", HobbitPoint(local.transform)));
        }

        hobbits.AddRange(remotes.Select(r => ("remote:" + r.name, HobbitPoint(r.transform))));

        // null: the trigger is switched off
        object Distances(Collider[] colliders) => hobbits.ToDictionary(h => h.who, h => float.IsInfinity(DistanceTo(colliders, h.point)) ? (double?)null : Math.Round(DistanceTo(colliders, h.point), 2));
        bool Near(Collider[] colliders) => all || hobbits.Any(h => DistanceTo(colliders, h.point) <= radius);
        object Counted(Object trigger)
        {
            TriggerAudit.Counts counts = TriggerAudit.Get(trigger);
            return counts == null ? null : new { remoteSkipped = counts.RemoteSkipped, localCounted = counts.LocalCounted };
        }

        int barkTotal = 0, signTotal = 0, volumeTotal = 0;
        List<object> barkTriggers = new List<object>();
        foreach (BarkTrigger trigger in Object.FindObjectsOfType<BarkTrigger>(true))
        {
            barkTotal++;
            Collider[] colliders = trigger.GetComponents<Collider>();
            if (!Near(colliders))
            {
                continue;
            }

            barkTriggers.Add(new
            {
                name = trigger.name,
                scene = trigger.gameObject.scene.name,
                active = trigger.isActiveAndEnabled,
                center = colliders.Length > 0 ? Vector(colliders[0].bounds.center) : Vector(trigger.transform.position),
                barks = Safe(() => trigger.m_Barks.GetObject<Articy.Unity.ArticyObject>()?.TechnicalName),
                count = trigger.m_Count,
                registered = trigger.m_BarksHandle != null,
                distance = Distances(colliders),
                counted = Counted(trigger),
            });
        }

        List<object> questSigns = new List<object>();
        foreach (QuestPlaceHolderCanvasFade sign in Object.FindObjectsOfType<QuestPlaceHolderCanvasFade>(true))
        {
            signTotal++;
            Collider[] colliders = sign.GetComponents<Collider>();
            if (!Near(colliders))
            {
                continue;
            }

            questSigns.Add(new
            {
                name = sign.name,
                path = PathFrom(sign.transform.root, sign.transform),
                scene = sign.gameObject.scene.name,
                active = sign.isActiveAndEnabled,
                center = colliders.Length > 0 ? Vector(colliders[0].bounds.center) : Vector(sign.transform.position),
                count = sign.m_Count,
                alpha = sign.m_CanvasGroup != null ? Math.Round(sign.m_CanvasGroup.alpha, 3) : (double?)null,
                distance = Distances(colliders),
                counted = Counted(sign),
            });
        }

        List<object> cameraVolumes = new List<object>();
        foreach (MonoBehaviour volume in Object.FindObjectsOfType<MonoBehaviour>(true)
                     .Where(b => b is PlayerCameraTransitionVolume || b is PlayerCameraLookAt || b is PlayerCameraTwoSidedTransitionVolume))
        {
            volumeTotal++;
            Collider[] colliders = volume.GetComponents<Collider>();
            if (!Near(colliders))
            {
                continue;
            }

            cameraVolumes.Add(new
            {
                type = volume.GetType().Name,
                name = volume.name,
                scene = volume.gameObject.scene.name,
                active = volume.isActiveAndEnabled,
                center = colliders.Length > 0 ? Vector(colliders[0].bounds.center) : Vector(volume.transform.position),
                distance = Distances(colliders),
                counted = Counted(volume),
            });
        }

        PlayerCamera camera = PlayerCamera.Instance;
        return Json(new
        {
            hobbits = hobbits.ToDictionary(h => h.who, h => Vector(h.point)),
            radius = all ? (float?)null : radius,
            barkTriggers,
            barkTriggersLoaded = barkTotal,
            questSigns,
            questSignsLoaded = signTotal,
            cameraVolumes,
            cameraVolumesLoaded = volumeTotal,
            camera = camera == null ? null : new
            {
                settings = Safe(() => camera.m_CurrentSettingsName),
                viewChanges = TriggerAudit.CameraSettingsChanges,
                lastChangeAgeSeconds = TriggerAudit.LastCameraSettingsChangeAt < 0 ? (double?)null : Math.Round(Time.realtimeSinceStartup - TriggerAudit.LastCameraSettingsChangeAt, 2),
            },
            barkers = Safe(() => BarkersReport(local, remotes)),
            eventsRecorded = TriggerAudit.EventsRecorded,
            now = Math.Round(Time.realtimeSinceStartup, 2),
            events = TriggerAudit.Events.Skip(Math.Max(0, TriggerAudit.Events.Count() - events)).Select(e => new
            {
                t = Math.Round(e.Time, 2),
                kind = e.Kind,
                trigger = e.Trigger,
                action = e.Action,
                by = e.By,
                state = e.State,
            }).ToList(),
        });
    }

    private static object BarkersReport(TotS.Player local, List<RemotePlayer> remotes)
    {
        if (!Singleton<BarkManager>.Exists)
        {
            return null;
        }

        BarkManager manager = Singleton<BarkManager>.Instance;
        ICollection<Barker> proximity = manager.m_PlayerProximityBarkers?.All ?? new List<Barker>();
        double Distance(Component c) => local == null ? -1 : Math.Round(Vector3.Distance(local.transform.position, c.transform.position), 1);
        double NearestRemote(Component c) => remotes.Count == 0 ? -1 : Math.Round(remotes.Min(r => Vector3.Distance(r.transform.position, c.transform.position)), 1);

        return new
        {
            monitoredPlayer = TriggerAudit.Owner(manager.m_MonitoredPlayer),
            // The bark layers playing now: a location's layer plays while this game's hobbit is in its barks area
            playingLayers = manager.m_PlayingLayers?.Select(l => l.ToString()).ToList(),
            registered = manager.m_AllBarkers?.All.Count,
            // Every PlayerBarker (this game's hobbit's, and any remote hobbit's): whether the bark manager knows it by its
            // speaker ID (the lookup barks are played through) and whether it is a proximity barker
            playerBarkers = Object.FindObjectsOfType<PlayerBarker>(true).Select(b => new
            {
                owner = TriggerAudit.Owner(b),
                enabled = b.isActiveAndEnabled,
                speakerId = b.SpeakerID.ToString("X"),
                lookupIsThis = manager.m_AllBarkers?.GetBarker(b.SpeakerID) == b,
                lookupOwner = TriggerAudit.Owner(manager.m_AllBarkers?.GetBarker(b.SpeakerID)) ?? "none",
                inProximity = proximity.Contains(b),
            }).ToList(),
            proximity = proximity.Where(b => b != null).Select(b => new
            {
                owner = TriggerAudit.Owner(b),
                type = b.GetType().Name,
                fromThisHobbit = Distance(b),
                fromNearestRemoteHobbit = NearestRemote(b),
            }).OrderBy(b => b.fromThisHobbit).ToList(),
            proximityTriggers = Object.FindObjectsOfType<BarkerProximityTrigger>(true).Select(t => new
            {
                owner = TriggerAudit.Owner(t),
                active = t.isActiveAndEnabled,
                path = PathFrom(t.transform.root, t.transform),
                radius = Safe(() => t.GetComponent<SphereCollider>() != null ? Math.Round(t.GetComponent<SphereCollider>().radius * t.transform.lossyScale.x, 2) : (double?)null),
            }).ToList(),
        };
    }

    /// <summary>About where a hobbit's colliders are: half a metre above its feet.</summary>
    private static Vector3 HobbitPoint(Transform hobbit) => hobbit.position + Vector3.up * 0.5f;

    /// <summary>Metres from the point to the nearest of the trigger colliders (0: inside one).</summary>
    private static float DistanceTo(Collider[] colliders, Vector3 point)
    {
        float best = float.PositiveInfinity;
        foreach (Collider collider in colliders)
        {
            // An inactive collider is no trigger (and ClosestPoint gives back the point itself)
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
            {
                continue;
            }

            // ClosestPoint takes convex shapes only; a concave mesh is measured by its bounds
            Vector3 closest = collider is MeshCollider mesh && !mesh.convex ? collider.bounds.ClosestPoint(point) : collider.ClosestPoint(point);
            best = Mathf.Min(best, Vector3.Distance(closest, point));
        }

        return best;
    }

    // ---- perf ----

    private static async Task<string> Perf(string argsJson)
    {
        JObject args = Args(argsJson);
        float seconds = Mathf.Clamp((float)(Number(args, "seconds") ?? 3.0), 0f, 20f);
        PerfSampler sampler = PerfSampler.Ensure();
        double from = Time.realtimeSinceStartupAsDouble;
        Dictionary<RealtimeService.Scenes.PacketCodes, RealtimeService.Scripts.TrafficCounter.Totals> trafficBefore = RealtimeService.Scripts.TrafficCounter.Snapshot();
        if (seconds > 0f)
        {
            await UniTask.Delay(TimeSpan.FromSeconds(seconds), ignoreTimeScale: true);
        }
        else
        {
            from -= 2.0;
        }

        const double MB = 1024.0 * 1024.0;
        double Mb(long bytes) => Math.Round(bytes / MB, 1);
        // Mono's Process gives 0 for these on Windows: asked of Windows directly
        ProcessMemoryCountersEx counters = new ProcessMemoryCountersEx { cb = (uint)Marshal.SizeOf(typeof(ProcessMemoryCountersEx)) };
        bool haveCounters = Safe(() => GetProcessMemoryInfo(GetCurrentProcess(), out counters, counters.cb));

        TotS.PlayerManager.TryGetActivePlayer(out TotS.Player local);
        List<string> tiles = new List<string>();
        int scenes = SceneManager.sceneCount;
        for (int i = 0; i < scenes; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded && scene.name.StartsWith("World_") && char.IsDigit(scene.name.Length > 6 ? scene.name[6] : 'x'))
            {
                tiles.Add(scene.name);
            }
        }

        tiles.Sort(StringComparer.Ordinal);
        double trafficSeconds = Time.realtimeSinceStartupAsDouble - from;
        object traffic = seconds > 0f ? TrafficReport(trafficBefore, RealtimeService.Scripts.TrafficCounter.Snapshot(), trafficSeconds) : null;
        return Json(new
        {
            frames = sampler.Report(from),
            // A-02: the bytes each packet code sent and received over the sampled seconds (none when seconds is 0)
            traffic,
            memory = new
            {
                // Unity's own allocator: what the engine has allocated and reserved from the system (release builds report these)
                unityAllocatedMB = Mb(Profiler.GetTotalAllocatedMemoryLong()),
                unityReservedMB = Mb(Profiler.GetTotalReservedMemoryLong()),
                unityUnusedReservedMB = Mb(Profiler.GetTotalUnusedReservedMemoryLong()),
                monoUsedMB = Mb(Profiler.GetMonoUsedSizeLong()),
                monoHeapMB = Mb(Profiler.GetMonoHeapSizeLong()),
                // Development builds only (0 otherwise)
                graphicsDriverMB = Mb(Profiler.GetAllocatedMemoryForGraphicsDriver()),
                gcTotalMB = Mb(GC.GetTotalMemory(false)),
                counters = sampler.MemoryCounters(),
                // Private bytes (commit) is what the process has allocated, wherever it lies; the working set is the part in
                // RAM now, which Windows trims when memory runs short
                process = !haveCounters ? null : new
                {
                    privateMB = Mb((long)counters.PrivateUsage.ToUInt64()),
                    workingSetMB = Mb((long)counters.WorkingSetSize.ToUInt64()),
                    peakWorkingSetMB = Mb((long)counters.PeakWorkingSetSize.ToUInt64()),
                    pagefileMB = Mb((long)counters.PagefileUsage.ToUInt64()),
                    pageFaults = counters.PageFaultCount,
                },
            },
            world = new
            {
                scenes,
                tiles = tiles.Count,
                tileNames = tiles,
                localHobbit = local == null ? null : Vector(local.transform.position),
                remoteHobbits = Object.FindObjectsOfType<RemotePlayer>().Select(r => new { name = r.name, position = Vector(r.transform.position) }).ToList(),
                timeScale = Time.timeScale,
            },
            display = new
            {
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                gpu = SystemInfo.graphicsDeviceName,
                gpuMemoryMB = SystemInfo.graphicsMemorySize,
                systemMemoryMB = SystemInfo.systemMemorySize,
                vSyncCount = QualitySettings.vSyncCount,
                targetFrameRate = Application.targetFrameRate,
                refreshRate = Math.Round(Screen.currentResolution.refreshRateRatio.value, 2),
                resolution = $"{Screen.width}x{Screen.height}",
                frameTimingFeatureEnabled = FrameTimingManager.IsFeatureEnabled(),
                gpuTimerFrequency = Safe(() => FrameTimingManager.GetGpuTimerFrequency()),
            },
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCountersEx
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
        public UIntPtr PrivateUsage;
    }

    [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(IntPtr process, out ProcessMemoryCountersEx counters, uint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    /// <summary>Records every frame's time and FrameTimingManager's CPU / GPU times, and keeps Unity's memory counters running.</summary>
    private sealed class PerfSampler : MonoBehaviour
    {
        private struct Frame
        {
            public double At;
            // Unity's unscaledDeltaTime: the game reports a fixed 16.65 ms here whatever the real frame took (BUG-73)
            public float Seconds;
            // The real time since the previous frame's Update (0 for the first one)
            public double IntervalMs;
            // A garbage collection ran since the previous frame
            public bool Gc;
            public double CpuFrameMs;
            public double CpuMainMs;
            public double CpuRenderMs;
            public double GpuMs;
            public double GpuRecorderMs;
            // The probe's timed work in this frame (BUG-73, test_perf_probe), and its outermost calls' total
            public PerfProbe.Entry[] Probe;
            public float ProbeTopMs;
        }

        private const int Capacity = 8192;
        private readonly Frame[] m_Frames = new Frame[Capacity];
        private int m_Next;
        private int m_Count;
        private readonly FrameTiming[] m_Timing = new FrameTiming[1];
        private readonly List<(string name, ProfilerRecorder recorder)> m_Memory = new();
        private ProfilerRecorder m_GpuRecorder;
        private ProfilerRecorder m_MainThreadRecorder;

        private static PerfSampler s_Instance;

        public static PerfSampler Ensure()
        {
            if (s_Instance == null)
            {
                s_Instance = Plugin.Instance.gameObject.AddComponent<PerfSampler>();
            }

            return s_Instance;
        }

        private void Awake()
        {
            foreach (string counter in new[] { "Total Used Memory", "Total Reserved Memory", "GC Used Memory", "GC Reserved Memory", "Gfx Used Memory", "Gfx Reserved Memory", "System Used Memory", "Texture Memory", "Mesh Memory" })
            {
                m_Memory.Add((counter, ProfilerRecorder.StartNew(ProfilerCategory.Memory, counter)));
            }

            m_GpuRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            m_MainThreadRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 15);
        }

        private void OnDestroy()
        {
            foreach ((string _, ProfilerRecorder recorder) in m_Memory)
            {
                recorder.Dispose();
            }

            m_GpuRecorder.Dispose();
            m_MainThreadRecorder.Dispose();
        }

        private double m_PreviousAt;
        private int m_PreviousGcCount = -1;

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            int gcCount = GC.CollectionCount(0);
            Frame frame = new Frame
            {
                At = now,
                Seconds = Time.unscaledDeltaTime,
                IntervalMs = m_PreviousAt > 0 ? (now - m_PreviousAt) * 1000.0 : 0,
                Gc = m_PreviousGcCount >= 0 && gcCount != m_PreviousGcCount,
            };
            m_PreviousAt = now;
            m_PreviousGcCount = gcCount;
            if (PerfProbe.On)
            {
                frame.Probe = PerfProbe.EndFrame(out frame.ProbeTopMs);
            }
            try
            {
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, m_Timing) > 0)
                {
                    frame.CpuFrameMs = m_Timing[0].cpuFrameTime;
                    frame.CpuMainMs = m_Timing[0].cpuMainThreadFrameTime;
                    frame.CpuRenderMs = m_Timing[0].cpuRenderThreadFrameTime;
                    frame.GpuMs = m_Timing[0].gpuFrameTime;
                }
            }
            catch (Exception)
            {
                // not available in this build
            }

            if (m_GpuRecorder.Valid && m_GpuRecorder.LastValue > 0)
            {
                // nanoseconds
                frame.GpuRecorderMs = m_GpuRecorder.LastValue / 1e6;
            }

            m_Frames[m_Next] = frame;
            m_Next = (m_Next + 1) % Capacity;
            m_Count = Math.Min(m_Count + 1, Capacity);
        }

        public object MemoryCounters()
        {
            return m_Memory.ToDictionary(m => m.name, m => m.recorder.Valid ? Math.Round(m.recorder.LastValue / (1024.0 * 1024.0), 1) : (double?)null);
        }

        public object Report(double from)
        {
            List<Frame> frames = new List<Frame>();
            for (int i = 0; i < m_Count; i++)
            {
                Frame frame = m_Frames[(m_Next - 1 - i + Capacity) % Capacity];
                if (frame.At < from)
                {
                    break;
                }

                frames.Add(frame);
            }

            if (frames.Count < 2)
            {
                return new { frames = frames.Count, note = "too few frames recorded yet: the sampler starts at the first call; ask again with seconds" };
            }

            double span = frames[0].At - frames[frames.Count - 1].At;
            double start = frames[frames.Count - 1].At;
            // Real frame intervals (wall clock between Updates); Unity's deltaTime is fixed by the game (BUG-73)
            List<double> ms = frames.Where(f => f.IntervalMs > 0).Select(f => f.IntervalMs).OrderBy(v => v).ToList();
            if (ms.Count == 0)
            {
                ms.Add(0);
            }

            double median = ms[ms.Count / 2];
            double longAt = Math.Max(33.4, median * 2.0);
            List<Frame> longFrames = frames.Where(f => f.IntervalMs >= longAt).OrderBy(f => f.At).ToList();
            List<double> gaps = longFrames.Zip(longFrames.Skip(1), (a, b) => b.At - a.At).OrderBy(v => v).ToList();
            List<Frame> gcFrames = frames.Where(f => f.Gc).OrderBy(f => f.At).ToList();
            List<double> gcGaps = gcFrames.Zip(gcFrames.Skip(1), (a, b) => b.At - a.At).OrderBy(v => v).ToList();
            List<double> gpu = frames.Where(f => f.GpuMs > 0).Select(f => f.GpuMs).OrderBy(v => v).ToList();
            List<double> cpuMain = frames.Where(f => f.CpuMainMs > 0).Select(f => f.CpuMainMs).ToList();
            List<double> cpuRender = frames.Where(f => f.CpuRenderMs > 0).Select(f => f.CpuRenderMs).ToList();
            List<double> cpuFrame = frames.Where(f => f.CpuFrameMs > 0).Select(f => f.CpuFrameMs).ToList();
            double Pct(List<double> sorted, double p) => sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * p))];

            return new
            {
                frames = frames.Count,
                seconds = Math.Round(span, 2),
                fps = Math.Round((frames.Count - 1) / span, 1),
                frameMs = new { mean = Math.Round(ms.Average(), 2), p50 = Math.Round(Pct(ms, 0.5), 2), p95 = Math.Round(Pct(ms, 0.95), 2), p99 = Math.Round(Pct(ms, 0.99), 2), max = Math.Round(ms[ms.Count - 1], 2) },
                unityDeltaMs = Math.Round(frames.Average(f => f.Seconds * 1000.0), 2),
                longFrames = new
                {
                    thresholdMs = Math.Round(longAt, 1),
                    count = longFrames.Count,
                    withGc = longFrames.Count(f => f.Gc),
                    medianGapSeconds = gaps.Count == 0 ? (double?)null : Math.Round(gaps[gaps.Count / 2], 2),
                    // the longest, in time order: seconds into the sample, length, whether a GC ran in that frame
                    longest = longFrames.OrderByDescending(f => f.IntervalMs).Take(15).OrderBy(f => f.At)
                        .Select(f => new { at = Math.Round(f.At - start, 2), ms = Math.Round(f.IntervalMs, 1), gc = f.Gc }).ToList(),
                },
                gc = new
                {
                    collections = gcFrames.Count,
                    medianGapSeconds = gcGaps.Count == 0 ? (double?)null : Math.Round(gcGaps[gcGaps.Count / 2], 2),
                    frameMsWithGc = gcFrames.Count == 0 ? (double?)null : Math.Round(gcFrames.Average(f => f.IntervalMs), 1),
                },
                gpuMs = gpu.Count == 0 ? null : new { frames = gpu.Count, mean = Math.Round(gpu.Average(), 2), p50 = Math.Round(Pct(gpu, 0.5), 2), p95 = Math.Round(Pct(gpu, 0.95), 2), max = Math.Round(gpu[gpu.Count - 1], 2) },
                cpuMainMs = cpuMain.Count == 0 ? (double?)null : Math.Round(cpuMain.Average(), 2),
                cpuRenderMs = cpuRender.Count == 0 ? (double?)null : Math.Round(cpuRender.Average(), 2),
                cpuFrameMs = cpuFrame.Count == 0 ? (double?)null : Math.Round(cpuFrame.Average(), 2),
                // The same GPU time as Unity's "GPU Frame Time" counter (ProfilerRecorder), for comparison
                gpuRecorderMs = frames.Any(f => f.GpuRecorderMs > 0) ? Math.Round(frames.Where(f => f.GpuRecorderMs > 0).Average(f => f.GpuRecorderMs), 2) : (double?)null,
                mainThreadRecorderMs = m_MainThreadRecorder.Valid && m_MainThreadRecorder.LastValue > 0 ? Math.Round(m_MainThreadRecorder.LastValue / 1e6, 2) : (double?)null,
                probe = ProbeReport(frames, longFrames),
            };
        }

        // BUG-73: what the probe timed in the long frames, and overall
        private static object ProbeReport(List<Frame> frames, List<Frame> longFrames)
        {
            if (!PerfProbe.On && frames.All(f => f.Probe == null && f.ProbeTopMs == 0))
            {
                return null;
            }

            static List<string> Top(Frame f, int count) => f.Probe == null ? new List<string>()
                : f.Probe.Where(e => e.Ms >= 0.3f).OrderByDescending(e => e.Ms).Take(count)
                    .Select(e => $"{PerfProbe.Label(e.Label)} {e.Ms:0.0} ms" + (e.Calls > 1 ? $" ({e.Calls} calls)" : "")).ToList();

            HashSet<double> longAt = new HashSet<double>(longFrames.Select(f => f.At));
            List<Frame> normal = frames.Where(f => !longAt.Contains(f.At) && f.IntervalMs > 0).ToList();
            double start = frames[frames.Count - 1].At;
            Dictionary<int, (double total, float max, int frames)> byLabel = new Dictionary<int, (double, float, int)>();
            foreach (Frame f in frames)
            {
                if (f.Probe == null)
                {
                    continue;
                }

                foreach (PerfProbe.Entry e in f.Probe)
                {
                    byLabel.TryGetValue(e.Label, out (double total, float max, int frames) v);
                    byLabel[e.Label] = (v.total + e.Ms, Math.Max(v.max, e.Ms), v.frames + 1);
                }
            }

            return new
            {
                on = PerfProbe.On,
                assemblies = PerfProbe.Assemblies.ToList(),
                methodsTimed = PerfProbe.Patched,
                // the time spent in outermost probed calls (a packet's receive inside PhotonService.Update counted once)
                probedMsPerNormalFrame = normal.Count == 0 ? (double?)null : Math.Round(normal.Average(f => f.ProbeTopMs), 2),
                probedMsPerLongFrame = longFrames.Count == 0 ? (double?)null : Math.Round(longFrames.Average(f => f.ProbeTopMs), 2),
                // each long frame: its length, the probed time in it, and the longest timed work (inclusive)
                longFrames = longFrames.OrderByDescending(f => f.IntervalMs).Take(15).OrderBy(f => f.At)
                    .Select(f => new { at = Math.Round(f.At - start, 2), ms = Math.Round(f.IntervalMs, 1), probedMs = Math.Round(f.ProbeTopMs, 1), top = Top(f, 6) }).ToList(),
                // the costliest work over the whole sample: mean ms per sampled frame, the most in one frame, frames it ran in
                overall = byLabel.OrderByDescending(kv => kv.Value.total).Take(20)
                    .Select(kv => $"{PerfProbe.Label(kv.Key)}: {kv.Value.total / frames.Count:0.000} ms/frame, max {kv.Value.max:0.0} ms, in {kv.Value.frames} frames").ToList(),
            };
        }
    }

    // ---- test_clock_heartbeat ----

    private static Task<string> TestClockHeartbeat(string argsJson)
    {
        JObject args = Args(argsJson);
        float old = RealtimeService.ClockService.HeartbeatSeconds;
        if (args["reset"]?.Type == JTokenType.Boolean && (bool)args["reset"])
        {
            RealtimeService.ClockService.HeartbeatSeconds = RealtimeService.ClockService.DefaultHeartbeatSeconds;
        }
        else
        {
            double seconds = Number(args, "seconds") ?? throw new ArgumentException("give 'seconds' (0.5-60) or 'reset': true");
            if (seconds < 0.5 || seconds > 60)
            {
                throw new ArgumentException("'seconds' must be 0.5-60");
            }

            RealtimeService.ClockService.HeartbeatSeconds = (float)seconds;
        }

        Debug.Log($"[ClockService] Test aid (BUG-73): the clock's heartbeat is now {RealtimeService.ClockService.HeartbeatSeconds} s (was {old} s).");
        return Task.FromResult(Json(new { was = old, now = RealtimeService.ClockService.HeartbeatSeconds, defaultSeconds = RealtimeService.ClockService.DefaultHeartbeatSeconds }));
    }

    // ---- test_perf_probe ----

    private static Task<string> TestPerfProbe(string argsJson)
    {
        JObject args = Args(argsJson);
        bool on = args["on"]?.Type != JTokenType.Boolean || (bool)args["on"];
        if (!on)
        {
            PerfProbe.Disable();
            return Task.FromResult(Json(new { on = false }));
        }

        List<string> scope = args["scope"] is JArray array ? array.Select(t => (string)t).Where(t => !string.IsNullOrEmpty(t)).ToList() : new List<string>();
        if (scope.Count == 0)
        {
            scope.Add("mod");
        }

        PerfSampler.Ensure();
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        PerfProbe.Enable(scope);
        return Task.FromResult(Json(new { on = true, assemblies = PerfProbe.Assemblies.ToList(), methodsTimed = PerfProbe.Patched, failed = PerfProbe.Failed, patchSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2) }));
    }

    // ---- test_npc_walk ----

    private static async Task<string> TestNpcWalk(string argsJson)
    {
        JObject args = Args(argsJson);
        string name = Str(args, "npc") ?? throw new ArgumentException("give 'npc': part of the NPC's object name");
        string through = Str(args, "through");
        float beyond = (float)(Number(args, "beyond") ?? 4.0);
        float seconds = Mathf.Clamp((float)(Number(args, "seconds") ?? 20.0), 1f, 24f);
        float? speed = Number(args, "speed") is double s ? (float)s : null;

        TotS.PlayerManager.TryGetActivePlayer(out TotS.Player local);
        List<RemotePlayer> remotes = Object.FindObjectsOfType<RemotePlayer>().ToList();
        Vector3 reference = local != null ? local.transform.position : Vector3.zero;
        List<NPCHub> npcs = Object.FindObjectsOfType<NPCHub>().Where(n => n.NPCMovement != null).ToList();
        NPCHub npc = npcs.Where(n => n.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(n => Vector3.Distance(n.transform.position, reference)).FirstOrDefault();
        if (npc == null)
        {
            throw new ArgumentException($"no active NPC named like '{name}'. Nearest: " +
                                        string.Join(", ", npcs.OrderBy(n => Vector3.Distance(n.transform.position, reference)).Take(15).Select(n => $"{n.name} ({Vector3.Distance(n.transform.position, reference):0} m)")));
        }

        NPCMovement movement = npc.NPCMovement;
        NavMeshAgent agent = npc.GetComponentInChildren<NavMeshAgent>();

        if (args["start"] != null && args["start"].Type != JTokenType.Null)
        {
            Vector3 start = Point(args["start"], "start", npc.transform.position.y);
            await WithTimeout(movement.WarpToDestination(new CharacterMovement.MovementRequestArgs(new Location(start, npc.transform.rotation))).ContinueWith(() => true), 3f);
            await UniTask.DelayFrame(2);
        }

        Transform target = null;
        if (through != null)
        {
            target = through.Equals("local", StringComparison.OrdinalIgnoreCase) ? local?.transform
                : through.Equals("remote", StringComparison.OrdinalIgnoreCase) ? remotes.OrderBy(r => Vector3.Distance(r.transform.position, npc.transform.position)).FirstOrDefault()?.transform
                : throw new ArgumentException("'through' is 'remote' or 'local'");
            if (target == null)
            {
                throw new InvalidOperationException($"no {through} hobbit to walk through");
            }
        }

        Vector3 from = npc.transform.position;
        Vector3 destination;
        if (target != null)
        {
            Vector3 direction = target.position - from;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.25f)
            {
                throw new InvalidOperationException("the NPC is standing on that hobbit: give a start point");
            }

            destination = target.position + direction.normalized * beyond;
        }
        else if (args["to"] != null && args["to"].Type != JTokenType.Null)
        {
            destination = Point(args["to"], "to", from.y);
        }
        else
        {
            throw new ArgumentException("give 'through' or 'to'");
        }

        MovementRequestCallbackUniTaskAdapter callback = new MovementRequestCallbackUniTaskAdapter(CancellationToken.None);
        Quaternion facing = Quaternion.LookRotation(Vector3.ProjectOnPlane(destination - from, Vector3.up).normalized + Vector3.forward * 1e-4f);
        Location location = new Location(destination, facing);
        CharacterMovement.MovementRequestArgs request = speed.HasValue
            ? new CharacterMovement.MovementRequestArgs(location, speed.Value)
            : new CharacterMovement.MovementRequestArgs(location);
        movement.PathfindToDestination(callback, request);
        Debug.Log($"Control tool: {npc.name} walks from {from} to {request.Destination.Position}{(target != null ? " through " + target.name : "")}");

        // Watch it: the closest it comes to each hobbit (on the ground), and its path
        List<(string who, Transform hobbit)> watched = new List<(string, Transform)>();
        if (local != null)
        {
            watched.Add(("local", local.transform));
        }

        watched.AddRange(remotes.Select(r => ("remote:" + r.name, r.transform)));
        Dictionary<string, (float distance, float at, Vector3 npc, Vector3 hobbit)> closest = watched.ToDictionary(w => w.who, _ => (float.PositiveInfinity, 0f, Vector3.zero, Vector3.zero));
        List<object> path = new List<object>();
        float started = Time.realtimeSinceStartup;
        float nextSample = 0f;
        float doneAt = -1f;
        while (Time.realtimeSinceStartup - started < seconds)
        {
            await UniTask.Yield();
            if (npc == null)
            {
                break;
            }

            float t = Time.realtimeSinceStartup - started;
            Vector3 at = npc.transform.position;
            foreach ((string who, Transform hobbit) in watched)
            {
                if (hobbit == null)
                {
                    continue;
                }

                Vector3 offset = at - hobbit.position;
                offset.y = 0f;
                if (offset.magnitude < closest[who].distance)
                {
                    closest[who] = (offset.magnitude, t, at, hobbit.position);
                }
            }

            if (t >= nextSample)
            {
                path.Add(new { t = Math.Round(t, 2), x = Math.Round(at.x, 2), z = Math.Round(at.z, 2) });
                nextSample = t + 0.25f;
            }

            if (callback.Task.Status != UniTaskStatus.Pending && doneAt < 0f)
            {
                doneAt = t;
            }

            if (doneAt >= 0f && t - doneAt > 0.5f)
            {
                break;
            }
        }

        UniTaskStatus status = callback.Task.Status;
        return Json(new
        {
            npc = npc != null ? npc.name : name,
            from = Vector(from),
            destination = Vector(request.Destination.Position),
            through = target != null ? target.name : null,
            result = status == UniTaskStatus.Succeeded ? "arrived" : status == UniTaskStatus.Canceled ? "cancelled (by the game or a new request)" : status == UniTaskStatus.Faulted ? "invalid path" : "still walking at the time limit",
            seconds = Math.Round(doneAt >= 0f ? doneAt : Time.realtimeSinceStartup - started, 2),
            end = npc != null ? Vector(npc.transform.position) : null,
            closest = closest.ToDictionary(c => c.Key, c => new
            {
                distance = Math.Round(c.Value.distance, 2),
                at = Math.Round(c.Value.at, 2),
                npc = Vector(c.Value.npc),
                hobbit = Vector(c.Value.hobbit),
            }),
            agent = agent == null ? null : new
            {
                radius = Math.Round(agent.radius, 2),
                avoidance = agent.obstacleAvoidanceType.ToString(),
                priority = agent.avoidancePriority,
                speed = Math.Round(agent.speed, 2),
            },
            remoteObstacles = remotes.Select(r => r.GetComponentInChildren<NavMeshObstacle>(true)).Where(o => o != null).Select(o => new
            {
                hobbit = o.GetComponentInParent<RemotePlayer>(true)?.name,
                enabled = o.isActiveAndEnabled,
                radius = Math.Round(o.radius, 2),
                carving = o.carving,
            }).ToList(),
            path,
        });
    }
}
