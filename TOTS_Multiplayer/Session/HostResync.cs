using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using RealtimeService;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// BACKLOG 4.2, missing-packet recovery: a client that finds a gap in the host's sequence IDs (some of the host's
/// Host-sequenced packets never reached it: <see cref="ANetworkService.HostSequenceGap"/>) reloads the host's world. Both
/// transports deliver the host's packets reliably and in order, so a gap should never happen; when it does, this game may
/// lack world actions others have, and the one way back in step is the host's world as it is now. There is no "light sync"
/// (asking for the missing packets): the host keeps no history of them.
/// <para>
/// The reload is a leave and a join of the same room: the join handshake every client goes through (SyncPacketService:
/// the host's snapshot, then the world loads in place of this one), and on the host's side an ordinary leave and rejoin
/// (G-21: the player's record, place and inventory are kept). A banner says so meanwhile (<see cref="SessionNotice"/>); if
/// the join fails the player carries on offline and is told so, as when the host leaves. At most one reload every
/// <see cref="MinIntervalSeconds"/>: another gap sooner is only logged. A gap in the chat's packets starts none
/// (<see cref="ANetworkService.ResyncOnGap"/>).
/// </para>
/// </summary>
internal static class HostResync
{
    public const float MinIntervalSeconds = 120f;

    // After the leave, Photon goes back to its master server before a room can be joined again
    private const float ReconnectWaitSeconds = 15f;
    private const int JoinTries = 3;

    public static bool Running { get; private set; }
    public static int Gaps { get; private set; }
    public static int Started { get; private set; }
    public static int NotStarted { get; private set; }
    public static string LastGap { get; private set; } = "";
    public static string LastOutcome { get; private set; } = "";

    private static float s_LastStartedAt = -1000f;
    private static readonly List<string> s_Log = new();

    public static void Init()
    {
        ANetworkService.HostSequenceGap -= OnGap;
        ANetworkService.HostSequenceGap += OnGap;
    }

    private static void OnGap(ANetworkService service, PacketCodes code, string gap)
    {
        Gaps++;
        LastGap = $"{service.ServiceType}: {gap}";
        Request($"a gap in the host's {code} packets ({gap})");
    }

    /// <summary>Starts a reload of the host's world; answers why it did not start, or null when it did.</summary>
    public static string Request(string why)
    {
        RealtimeManager manager = RealtimeManager.Instance;
        string refusal =
            manager == null || !manager.HasJoinedRoom ? "not in a room" :
            manager.Layer.LocalPlayerIsHost ? "this game is the host" :
            Running ? "a reload is already under way" :
            manager.Connection.IsRecovering ? "the connection is being recovered" :
            manager.GetComponent<SyncPacketService>()?.Phase != SyncPacketService.JoinPhase.Synced ? "the join handshake is not done" :
            Time.realtimeSinceStartup - s_LastStartedAt < MinIntervalSeconds ? $"the last reload was under {MinIntervalSeconds:0} s ago" :
            null;
        if (refusal != null)
        {
            NotStarted++;
            Log($"Not reloading the host's world for {why}: {refusal}.", warning: true);
            return refusal;
        }

        Run(manager, manager.Connection.RoomName, why).Forget();
        return null;
    }

    private static async UniTaskVoid Run(RealtimeManager manager, string roomName, string why)
    {
        Running = true;
        Started++;
        s_LastStartedAt = Time.realtimeSinceStartup;
        LastOutcome = "running";
        Log($"Out of step with the host: {why}. Leaving room '{roomName}' and joining it again to load the host's world (4.2).", warning: true);
        SessionNotice.OnResyncStarted();
        try
        {
            // Out of the packet's processing (the gap is found inside the transport's receive) before leaving
            await UniTask.Yield();
            Result left = await manager.Connection.LeaveRoom();
            if (!left.Successful && manager.HasJoinedRoom)
            {
                Finish($"could not leave the room ([{left.ErrorCode}] {left.Message}); carrying on as it is");
                SessionNotice.OnResyncFailed("the reload could not leave the room");
                return;
            }

            float deadline = Time.realtimeSinceStartup + ReconnectWaitSeconds;
            while (!manager.Connection.IsConnected && Time.realtimeSinceStartup < deadline)
            {
                await UniTask.Delay(100, ignoreTimeScale: true);
            }

            Result joined = default;
            for (int attempt = 1; attempt <= JoinTries; attempt++)
            {
                joined = await FrontEndMainMenuPagePatches.JoinRoom(roomName);
                if (joined.Successful || joined.IsPermanent)
                {
                    break;
                }

                Log($"Rejoin try {attempt} failed ([{joined.ErrorCode}] {joined.Message}).", warning: true);
                await UniTask.Delay(1000 * attempt, ignoreTimeScale: true);
            }

            if (!joined.Successful)
            {
                Finish($"could not join the room again ([{joined.ErrorCode}] {joined.Message}): playing offline");
                SessionNotice.OnResyncFailed("the reload could not join the room again");
                return;
            }

            Finish("back in the room; the host's world loads through the join handshake");
            SessionNotice.OnResyncJoined();
        }
        catch (Exception e)
        {
            Finish("threw: " + e.Message);
            Debug.LogException(e);
            SessionNotice.OnResyncFailed("the reload failed");
        }
        finally
        {
            Running = false;
        }
    }

    private static void Finish(string outcome)
    {
        LastOutcome = outcome;
        Log("Reload of the host's world: " + outcome + ".");
    }

    private static void Log(string message, bool warning = false)
    {
        string line = "[HostResync] " + message;
        if (warning)
        {
            Debug.LogWarning(line);
        }
        else
        {
            Debug.Log(line);
        }

        s_Log.Add($"{DateTime.UtcNow:HH:mm:ss.fff} {message}");
        if (s_Log.Count > 20)
        {
            s_Log.RemoveAt(0);
        }
    }

    /// <summary>For multiplayer_status.</summary>
    public static object Status() => new
    {
        running = Running,
        gaps = Gaps,
        started = Started,
        notStarted = NotStarted,
        minIntervalSeconds = MinIntervalSeconds,
        lastGap = LastGap,
        lastOutcome = LastOutcome,
        secondsSinceLast = Started == 0 ? (double?)null : Math.Round(Time.realtimeSinceStartup - s_LastStartedAt, 1),
        log = s_Log.ToArray(),
    };
}
