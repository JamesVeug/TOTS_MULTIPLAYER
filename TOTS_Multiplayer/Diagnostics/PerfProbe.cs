using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RealtimeService.Scenes;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Multiplayer;

/// <summary>
/// TEST AID (BUG-73): times every <c>Update</c>, <c>LateUpdate</c> and <c>FixedUpdate</c> of the MonoBehaviours in chosen
/// assemblies (this mod's and its transports' by default, the game's on request) and the packet receive path per packet
/// code, frame by frame, so <c>multiplayer_perf</c> can say what ran in a long frame. Harmony patches added when it is
/// switched on and removed when it is switched off; nothing is patched otherwise.
/// </summary>
internal static class PerfProbe
{
    private const string HarmonyId = "TOTS.Multiplayer.PerfProbe";
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    private static Harmony s_Harmony;
    private static readonly Dictionary<MethodBase, int> s_Index = new();
    private static readonly List<string> s_Labels = new();
    private static readonly Dictionary<PacketCodes, int> s_ReceiveIndex = new();
    private static double[] s_FrameMs = new double[64];
    private static int[] s_FrameCalls = new int[64];
    private static readonly List<int> s_Touched = new();
    private static int s_Depth;
    private static double s_TopLevelMs;

    public static bool On => s_Harmony != null;

    /// <summary>What was patched, for the answer.</summary>
    public static int Patched { get; private set; }

    public static int Failed { get; private set; }

    public static List<string> Assemblies { get; } = new();

    /// <summary>One labelled piece of work in one frame: inclusive milliseconds and how many calls.</summary>
    public struct Entry
    {
        public int Label;
        public float Ms;
        public int Calls;
    }

    public static string Label(int index) => index >= 0 && index < s_Labels.Count ? s_Labels[index] : "?";

    /// <summary>Switches the probe on for the named assemblies ("mod", "game", or an assembly's name); answers what it patched.</summary>
    public static void Enable(IEnumerable<string> scopes)
    {
        Disable();
        s_Harmony = new Harmony(HarmonyId);
        HashSet<Assembly> assemblies = new HashSet<Assembly>();
        foreach (string scope in scopes)
        {
            switch (scope.ToLowerInvariant())
            {
                case "mod":
                    assemblies.Add(typeof(Plugin).Assembly);
                    AddByName(assemblies, "PhotonServiceLayer");
                    AddByName(assemblies, "SteamServiceLayer");
                    AddByName(assemblies, "HostRelayLayer");
                    AddByName(assemblies, "DirectServiceLayer");
                    AddByName(assemblies, "Photon");
                    break;
                case "game":
                    AddByName(assemblies, "Assembly-CSharp");
                    AddByName(assemblies, "Assembly-CSharp-firstpass");
                    AddByName(assemblies, "WW.Core.Runtime");
                    break;
                default:
                    if (!AddByName(assemblies, scope))
                    {
                        throw new ArgumentException($"no loaded assembly named '{scope}' (give 'mod', 'game' or an assembly's name)");
                    }

                    break;
            }
        }

        HarmonyMethod prefix = new HarmonyMethod(typeof(PerfProbe).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic));
        HarmonyMethod postfix = new HarmonyMethod(typeof(PerfProbe).GetMethod(nameof(Postfix), BindingFlags.Static | BindingFlags.NonPublic));
        foreach (Assembly assembly in assemblies)
        {
            Assemblies.Add(assembly.GetName().Name);
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = e.Types.Where(t => t != null).ToArray();
            }

            foreach (Type type in types)
            {
                if (type.ContainsGenericParameters || type.Name == "PerfSampler")
                {
                    continue;
                }

                // The game's own update loop (TotS.ScriptsUpdater) calls IScriptUpdate.ScriptUpdate(float) on registered objects
                MethodInfo scriptUpdate = type.GetMethod("ScriptUpdate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, new[] { typeof(float) }, null);
                if (scriptUpdate != null && !scriptUpdate.IsAbstract && scriptUpdate.GetMethodBody() != null)
                {
                    Patch(scriptUpdate, $"{type.FullName}.ScriptUpdate", prefix, postfix);
                }

                if (!typeof(MonoBehaviour).IsAssignableFrom(type))
                {
                    continue;
                }

                foreach (string name in new[] { "Update", "LateUpdate", "FixedUpdate" })
                {
                    MethodInfo method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (method == null || method.IsAbstract || method.GetMethodBody() == null)
                    {
                        continue;
                    }

                    Patch(method, $"{type.FullName}.{name}", prefix, postfix);
                }
            }
        }

        // The packets received, per code (inside PhotonService.Update / the Steam layer's receive)
        MethodInfo receive = AccessTools.Method(typeof(NetworkEventDispatcher), nameof(NetworkEventDispatcher.OnReceivePacketFromLayer));
        if (receive != null)
        {
            try
            {
                s_Harmony.Patch(receive,
                    prefix: new HarmonyMethod(typeof(PerfProbe).GetMethod(nameof(ReceivePrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(PerfProbe).GetMethod(nameof(ReceivePostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                Patched++;
            }
            catch (Exception e)
            {
                Failed++;
                Debug.LogWarning($"[PerfProbe] Could not patch the receive path: {e.Message}");
            }
        }

        Debug.Log($"[PerfProbe] On (BUG-73): {Patched} method(s) timed in {string.Join(", ", Assemblies)}; {Failed} could not be patched.");
    }

    public static void Disable()
    {
        if (s_Harmony != null)
        {
            s_Harmony.UnpatchSelf();
            s_Harmony = null;
            Debug.Log("[PerfProbe] Off.");
        }

        s_Index.Clear();
        s_Labels.Clear();
        s_ReceiveIndex.Clear();
        s_Touched.Clear();
        Assemblies.Clear();
        Patched = 0;
        Failed = 0;
        s_Depth = 0;
        s_TopLevelMs = 0;
    }

    /// <summary>
    /// Called by the frame sampler once a frame: the work timed since its previous call (the same span as the frame interval
    /// it records), and the time spent in outermost probed calls (nested ones, such as a packet's receive inside
    /// PhotonService.Update, counted once).
    /// </summary>
    public static Entry[] EndFrame(out float topLevelMs)
    {
        topLevelMs = (float)s_TopLevelMs;
        s_TopLevelMs = 0;
        s_Depth = 0;
        if (s_Touched.Count == 0)
        {
            return null;
        }

        Entry[] entries = new Entry[s_Touched.Count];
        for (int i = 0; i < s_Touched.Count; i++)
        {
            int label = s_Touched[i];
            entries[i] = new Entry { Label = label, Ms = (float)s_FrameMs[label], Calls = s_FrameCalls[label] };
            s_FrameMs[label] = 0;
            s_FrameCalls[label] = 0;
        }

        s_Touched.Clear();
        return entries;
    }

    private static bool AddByName(HashSet<Assembly> assemblies, string name)
    {
        Assembly assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
        if (assembly == null)
        {
            return false;
        }

        assemblies.Add(assembly);
        return true;
    }

    private static void Patch(MethodInfo method, string label, HarmonyMethod prefix, HarmonyMethod postfix)
    {
        if (s_Index.ContainsKey(method))
        {
            return;
        }

        try
        {
            s_Index[method] = NewLabel(label);
            s_Harmony.Patch(method, prefix: prefix, postfix: postfix);
            Patched++;
        }
        catch (Exception)
        {
            s_Index.Remove(method);
            Failed++;
        }
    }

    private static int NewLabel(string label)
    {
        s_Labels.Add(label);
        if (s_Labels.Count > s_FrameMs.Length)
        {
            Array.Resize(ref s_FrameMs, s_FrameMs.Length * 2);
            Array.Resize(ref s_FrameCalls, s_FrameCalls.Length * 2);
        }

        return s_Labels.Count - 1;
    }

    private static void Add(int index, long startTicks)
    {
        double ms = (Stopwatch.GetTimestamp() - startTicks) * TicksToMs;
        if (s_FrameCalls[index] == 0)
        {
            s_Touched.Add(index);
        }

        s_FrameMs[index] += ms;
        s_FrameCalls[index]++;
        s_Depth--;
        if (s_Depth <= 0)
        {
            s_Depth = 0;
            s_TopLevelMs += ms;
        }
    }

    private static void Prefix(out long __state)
    {
        s_Depth++;
        __state = Stopwatch.GetTimestamp();
    }

    private static void Postfix(long __state, MethodBase __originalMethod)
    {
        if (__originalMethod != null && s_Index.TryGetValue(__originalMethod, out int index))
        {
            Add(index, __state);
        }
        else
        {
            s_Depth = Math.Max(0, s_Depth - 1);
        }
    }

    private static void ReceivePrefix(out long __state)
    {
        s_Depth++;
        __state = Stopwatch.GetTimestamp();
    }

    private static void ReceivePostfix(long __state, PacketCodes code)
    {
        if (!s_ReceiveIndex.TryGetValue(code, out int index))
        {
            index = NewLabel("receive " + code);
            s_ReceiveIndex[code] = index;
        }

        Add(index, __state);
    }
}
