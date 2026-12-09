using System;
using Cysharp.Threading.Tasks;
using RealtimeService;
using TotS;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A client's clean quit (BUG-95, E-2.5, E-13.1): before the game quits to the main menu or exits, the client sends the host
/// what it has not told it yet, so a quit no longer loses what a crash does. Its inventory (with mail and progress) went on
/// a poll (0.3 to 1 s after a change), a home it decides 2 s after a change, the areas it owns every 5 s: a quit in between
/// left the host's record without them (an item gained just before was lost; a store move in the client's own home reached
/// the host in neither half or in one only). Now the quit waits, at most <see cref="MaxWaitSeconds"/>, while the client sends
/// its inventory, a last snapshot of a home it decides (answered by the host) and a final snapshot of each area it owns,
/// then a moment for the transport, then quits and leaves the room as before.
/// </summary>
internal static class CleanLeave
{
    private const float MaxWaitSeconds = 4f;
    private const float FlushSeconds = 0.5f;

    private static bool s_Sending;
    private static bool s_Passing;

    /// <summary>Clean quits that sent the host their last changes first.</summary>
    public static int Sent { get; private set; }

    public static string Last { get; private set; } = "";

    /// <summary>This client's quit is waiting for its last changes to go out.</summary>
    public static bool Sending => s_Sending;

    /// <summary>
    /// From the quit prefix (<c>TotsGameStates.RestartGame</c> / <c>ExitGame</c>): true when the game's quit goes ahead now (the
    /// caller leaves the room as before); false when this client sends its last changes first and quits by itself afterwards.
    /// </summary>
    public static bool QuitGoesAhead(bool exit)
    {
        if (s_Passing)
        {
            return true;
        }

        if (s_Sending)
        {
            return false; // a second press while the first quit waits
        }

        if (!WorldActionService.InSharedWorld || WorldActionService.LocalIsHost)
        {
            return true; // the host's own (it saves), or nothing shared to send
        }

        s_Sending = true;
        SendThenQuit(exit).Forget();
        return false;
    }

    private static async UniTaskVoid SendThenQuit(bool exit)
    {
        float started = Time.realtimeSinceStartup;
        string what;
        try
        {
            what = await SendLastChanges();
            float flushUntil = Time.realtimeSinceStartup + FlushSeconds;
            while (Time.realtimeSinceStartup < flushUntil)
            {
                await UniTask.Yield();
            }
        }
        catch (Exception e)
        {
            what = "failed: " + e.Message;
            Debug.LogWarning("[Multiplayer] Sending the last changes before quitting failed: " + e);
        }

        Sent++;
        Last = $"{(exit ? "exit" : "quit to the main menu")} after {Time.realtimeSinceStartup - started:0.00} s: {what}";
        Debug.Log("[Multiplayer] Clean quit (BUG-95): " + Last);
        s_Sending = false;
        s_Passing = true;
        try
        {
            TotsGameStates states = Singleton<TotsGameStates>.Instance;
            if (states != null)
            {
                if (exit)
                {
                    states.ExitGame();
                }
                else
                {
                    states.RestartGame();
                }
            }
        }
        finally
        {
            s_Passing = false;
        }
    }

    /// <summary>Sends the host this client's last changes; answers what went.</summary>
    private static async UniTask<string> SendLastChanges()
    {
        float deadline = Time.realtimeSinceStartup + MaxWaitSeconds;

        // Its inventory, mail and progress: one message, now
        PlayerInventoryService.SendNow();
        string sent = "inventory sent";

        // A home it decides, changed since its last snapshot: a last one, which the host answers once kept
        if (HomeDeciders.DecidesShownHome && HomeDeciders.ChangeWaiting)
        {
            UniTask<string> home = HomeDeciders.SendSnapshot(HomeRules.ShownKey, 0);
            while (home.Status == UniTaskStatus.Pending && Time.realtimeSinceStartup < deadline)
            {
                await UniTask.Yield();
            }

            sent += home.Status == UniTaskStatus.Succeeded ? "; " + home.GetAwaiter().GetResult() : "; the home's snapshot not answered in time";
        }

        // The areas it owns: a final snapshot of each that changed
        AreaStateService areas = AreaStateService.Local;
        if (areas != null && Time.realtimeSinceStartup < deadline)
        {
            UniTask<int> finals = areas.SendFinalsBeforeLeaving(deadline);
            while (finals.Status == UniTaskStatus.Pending && Time.realtimeSinceStartup < deadline)
            {
                await UniTask.Yield();
            }

            sent += finals.Status == UniTaskStatus.Succeeded ? $"; {finals.GetAwaiter().GetResult()} owned area snapshot(s)" : "; owned areas not written in time";
        }

        return sent;
    }
}
