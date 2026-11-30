using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using RealtimeService;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// TEST AID (EDGE-CASES "Test aids" 1, <c>multiplayer_test_delay</c>): makes the packets this game receives arrive late, as
/// a slow or congested connection would, so a check can reach the 10 s world action timeout (E-6.1, E-6.2) and the other
/// waits that two copies on one machine never reach. Each packet of the chosen codes that reaches this game's own
/// dispatcher is held <see cref="Seconds"/> before it is handled, in the order it came; while any is held, a later one of
/// those codes queues behind it, so nothing overtakes (a Host-sequenced packet overtaking would look like a gap).
/// <para>
/// Held at <see cref="NetworkEventDispatcher.OnReceivePacketFromLayer"/> with its own Harmony ID, patched when the aid is
/// switched on and removed when it is off: nothing is patched otherwise. What this game relays as host is not held (the
/// relay is below the dispatcher); only what it handles itself. Held packets are dropped, not handled, once this game is
/// out of the room, as a connection that ends loses what was still on its way.
/// </para>
/// </summary>
internal static class PacketDelay
{
    private const string HarmonyId = "TOTS.Multiplayer.PacketDelay";
    private const int LogSize = 30;

    private sealed class Held
    {
        public NetworkEventDispatcher Dispatcher;
        public Packet Packet;
        public PacketCodes Code;
        public byte[] Body;
        public float ArrivedAt;
        public float DueAt;
    }

    private static Harmony s_Harmony;
    private static readonly Queue<Held> s_Held = new();
    private static readonly List<string> s_Log = new();
    private static bool s_Releasing;

    /// <summary>Whether new packets are being held now.</summary>
    public static bool Holding => s_Harmony != null && Seconds > 0f && (HoldUntil <= 0f || Time.realtimeSinceStartup < HoldUntil);

    /// <summary>How long each packet is held.</summary>
    public static float Seconds { get; private set; }

    /// <summary>Real time after which new packets are no longer held (0: until switched off).</summary>
    public static float HoldUntil { get; private set; }

    /// <summary>The codes held; null: every code.</summary>
    public static HashSet<PacketCodes> Codes { get; private set; }

    public static string ScopeName { get; private set; } = "";

    public static int HeldCount { get; private set; }
    public static int Released { get; private set; }
    public static int Dropped { get; private set; }
    public static int Unholdable { get; private set; }
    public static float LongestHeldSeconds { get; private set; }

    public static int Waiting => s_Held.Count;

    /// <summary>The codes of every world action message: requests, results and refusals.</summary>
    public static readonly PacketCodes[] WorldActionCodes = { PacketCodes.WorldActionRequest, PacketCodes.WorldActionResult, PacketCodes.WorldActionRefused };

    /// <summary>
    /// Holds each packet of <paramref name="codes"/> (null: every code) that reaches this game from now on for
    /// <paramref name="seconds"/>, for <paramref name="forSeconds"/> (0: until <see cref="Stop"/>).
    /// </summary>
    public static void Start(float seconds, HashSet<PacketCodes> codes, string scopeName, float forSeconds)
    {
        Seconds = seconds;
        Codes = codes;
        ScopeName = scopeName;
        HoldUntil = forSeconds > 0f ? Time.realtimeSinceStartup + forSeconds : 0f;
        if (s_Harmony == null)
        {
            s_Harmony = new Harmony(HarmonyId);
            s_Harmony.Patch(AccessTools.Method(typeof(NetworkEventDispatcher), nameof(NetworkEventDispatcher.OnReceivePacketFromLayer)),
                prefix: new HarmonyMethod(typeof(PacketDelay), nameof(ReceivePrefix)));
        }

        Pump.Ensure();
        Record($"On: {scopeName} held {seconds:0.##} s each" + (forSeconds > 0f ? $" for the next {forSeconds:0.##} s" : " until switched off") + ".");
    }

    /// <summary>
    /// No new packet is held. Those already held are handled at their time (<paramref name="flush"/>: now), in order; the
    /// patch goes once none is left.
    /// </summary>
    public static void Stop(bool flush)
    {
        Seconds = 0f;
        HoldUntil = 0f;
        if (flush)
        {
            foreach (Held held in s_Held)
            {
                held.DueAt = 0f;
            }
        }

        Record(flush ? $"Off: {s_Held.Count} held packet(s) handled now." : $"Off: {s_Held.Count} held packet(s) still handled at their time.");
        Release();
    }

    public static object Report()
    {
        float now = Time.realtimeSinceStartup;
        return new
        {
            on = s_Harmony != null,
            holding = Holding,
            seconds = Seconds,
            scope = ScopeName,
            codes = Codes?.Select(c => c.ToString()).OrderBy(c => c).ToList(),
            holdsNewForSeconds = HoldUntil > 0f ? Math.Max(0f, HoldUntil - now) : (float?)null,
            waiting = s_Held.Count,
            nextDueInSeconds = s_Held.Count > 0 ? Math.Max(0f, s_Held.Peek().DueAt - now) : (float?)null,
            waitingByCode = s_Held.GroupBy(h => h.Code).ToDictionary(g => g.Key.ToString(), g => g.Count()),
            held = HeldCount,
            released = Released,
            dropped = Dropped,
            unholdable = Unholdable,
            longestHeldSeconds = Math.Round(LongestHeldSeconds, 2),
            log = s_Log.ToList(),
        };
    }

    private static bool Matches(PacketCodes code) => Codes == null || Codes.Contains(code);

    // Returns false (the packet is held) or true (handled now, as without the aid)
    private static bool ReceivePrefix(NetworkEventDispatcher __instance, BinaryReader reader, Packet packet, PacketCodes code)
    {
        if (s_Releasing || !Matches(code))
        {
            return true;
        }

        // Only this game's own dispatcher (a test bot in this process has its own)
        WorldActionService local = WorldActionService.Local;
        if (local == null || local.GetComponent<NetworkEventDispatcher>() != __instance)
        {
            return true;
        }

        // Held while holding, or while an earlier one of these codes is still held (nothing overtakes)
        if (!Holding && s_Held.Count == 0)
        {
            return true;
        }

        if (reader?.BaseStream == null || !reader.BaseStream.CanSeek)
        {
            Unholdable++;
            return true;
        }

        float now = Time.realtimeSinceStartup;
        Stream stream = reader.BaseStream;
        byte[] body = reader.ReadBytes((int)(stream.Length - stream.Position));
        float due = Holding ? now + Seconds : now;
        if (s_Held.Count > 0)
        {
            due = Math.Max(due, s_Held.Last().DueAt);
        }

        s_Held.Enqueue(new Held { Dispatcher = __instance, Packet = packet, Code = code, Body = body, ArrivedAt = now, DueAt = due });
        HeldCount++;
        if (!FrequentPackets.IsFrequent(code) || Configs.Debug_TraceLogging)
        {
            Record($"Held {code} from {packet?.Sender?.Name ?? "?"} ({body.Length} B), due in {due - now:0.0} s.");
        }

        return false;
    }

    /// <summary>Handles every held packet whose time has come, in order.</summary>
    private static void Release()
    {
        float now = Time.realtimeSinceStartup;
        while (s_Held.Count > 0 && s_Held.Peek().DueAt <= now)
        {
            Held held = s_Held.Dequeue();
            float heldFor = now - held.ArrivedAt;
            LongestHeldSeconds = Math.Max(LongestHeldSeconds, heldFor);
            IRealtimeLayer layer = held.Dispatcher != null ? held.Dispatcher.GetComponentInChildren<IRealtimeLayer>(false) : null;
            if (held.Dispatcher == null || layer == null || !layer.HasJoinedRoom)
            {
                Dropped++;
                Record($"Dropped {held.Code} held {heldFor:0.0} s: this game is no longer in the room.");
                continue;
            }

            s_Releasing = true;
            try
            {
                using BinaryReader reader = new BinaryReader(new MemoryStream(held.Body));
                held.Dispatcher.OnReceivePacketFromLayer(reader, held.Packet, held.Code);
                Released++;
                if (!FrequentPackets.IsFrequent(held.Code) || Configs.Debug_TraceLogging)
                {
                    Record($"Handled {held.Code} after {heldFor:0.0} s.");
                }
            }
            catch (Exception e)
            {
                Record($"Handling {held.Code} after {heldFor:0.0} s failed: {e.Message}");
                Debug.LogError($"[PacketDelay] Handling a held {held.Code} failed: {e}");
            }
            finally
            {
                s_Releasing = false;
            }
        }

        if (s_Held.Count == 0 && Seconds <= 0f && s_Harmony != null)
        {
            s_Harmony.UnpatchSelf();
            s_Harmony = null;
            Record("Patch removed.");
        }
    }

    private static void Record(string text)
    {
        s_Log.Add($"{DateTime.UtcNow:HH:mm:ss.fff} {text}");
        if (s_Log.Count > LogSize)
        {
            s_Log.RemoveRange(0, s_Log.Count - LogSize);
        }

        Debug.Log("[Multiplayer] [TestDelay] " + text);
    }

    /// <summary>Releases held packets every frame (on the plugin's object).</summary>
    private sealed class Pump : MonoBehaviour
    {
        private static Pump s_Instance;

        public static void Ensure()
        {
            if (s_Instance == null)
            {
                s_Instance = Plugin.Instance.gameObject.AddComponent<Pump>();
            }
        }

        private void Update()
        {
            if (s_Harmony == null)
            {
                return;
            }

            if (Seconds > 0f && HoldUntil > 0f && Time.realtimeSinceStartup >= HoldUntil)
            {
                Seconds = 0f;
                HoldUntil = 0f;
                Record("The hold's time is up: new packets are handled at once.");
            }

            Release();
        }
    }
}
