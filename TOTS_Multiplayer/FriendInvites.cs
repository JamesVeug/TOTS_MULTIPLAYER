using System;
using System.Collections.Generic;
using System.Linq;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using TotS.UI;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Steam friends (F-57, backlog 5.11): inviting friends from the game, and a friend's invite or Join Game in Steam taken
/// wherever the player is. The layer (<see cref="IFriendInvites"/>, Steam's: <c>SteamService.Friends.cs</c>) turns each into a
/// room name; this decides what the player sees:
/// <list type="bullet">
/// <item><b>On the main menu</b> (also when Steam started the game for it): the Multiplayer menu opens with the friend's room
/// filled in and joins it, as its Join does; a room with a password asks for it there, as any join does.</item>
/// <item><b>In a world</b>: asked once the player is free (<see cref="SessionNotice"/>): playing alone or hosting, <b>Save and
/// join</b> (the game's manual save, out of the room, the main menu) or <b>Not now</b>; a client of another room, <b>Leave and
/// join</b> (its things stay in the host's world) or <b>Not now</b>. Joining then goes on from the main menu as above.</item>
/// <item>A request that failed (the room closed, another version of the mod) is told: on the menu's status line, or in the
/// world with OK.</item>
/// </list>
/// The Players tab's <b>Invite Steam friends</b> (<see cref="LorebookPlayersPage"/>) opens Steam's own invite dialog.
/// </summary>
public sealed class FriendInvites : MonoBehaviour
{
    /// <summary>The layer's friends, when it has them (Steam).</summary>
    public static IFriendInvites Layer => RealtimeManager.Instance != null ? RealtimeManager.Instance.Layer as IFriendInvites : null;

    /// <summary>A friend's room to join as soon as the main menu shows.</summary>
    private static FriendJoinRequest s_Waiting;

    /// <summary><see cref="s_Waiting"/> was agreed to in the world (Save and join): the main menu is on its way.</summary>
    private static bool s_WaitingAgreed;

    /// <summary>A friend's room the player is being asked about in the world.</summary>
    private static FriendJoinRequest s_Asking;

    private static int s_Requests;
    private static int s_Joins;
    private static readonly List<string> s_Log = new List<string>();

    private float m_NextTick;

    private void Update()
    {
        if (Time.unscaledTime < m_NextTick)
        {
            return;
        }

        m_NextTick = Time.unscaledTime + 0.25f;
        try
        {
            FriendJoinRequest request = Layer?.TakeJoinRequest();
            if (request != null)
            {
                s_Requests++;
                Take(request);
            }

            if (s_Waiting != null)
            {
                TryJoinAtMainMenu();
            }
        }
        catch (Exception e)
        {
            Debug.LogError("[FriendInvites] " + e);
        }
    }

    private static string From(FriendJoinRequest request) => string.IsNullOrEmpty(request.FriendName) ? "A friend" : request.FriendName;

    private static void Take(FriendJoinRequest request)
    {
        TotsSystemGameStates.RunningState running = Running();
        Event($"a request to join ({request.Source}) from '{request.FriendName}': " + (request.Error ?? $"room '{request.RoomName}'") + $" (this game: {running})");
        if (request.Error != null)
        {
            Fail(request, running);
            return;
        }

        RealtimeManager manager = RealtimeManager.Instance;
        if (manager == null)
        {
            return;
        }

        if (manager.HasJoinedRoom && manager.CurrentRoom != null && manager.CurrentRoom.Name == request.RoomName)
        {
            Event("already in that room");
            return;
        }

        if (running == TotsSystemGameStates.RunningState.FrontEnd || running == TotsSystemGameStates.RunningState.Undefined)
        {
            // The main menu (or the game still starting, when Steam started it for this): joined as soon as the menu shows
            s_Asking = null;
            s_Waiting = request;
            s_WaitingAgreed = false;
            return;
        }

        bool inRoom = manager.HasJoinedRoom;
        bool client = inRoom && manager.Layer != null && !manager.Layer.LocalPlayerIsHost;
        string from = From(request);
        string text = client
            ? $"{from} invited you to their world.\nLeave this world and join them? Your things stay here for when you come back."
            : inRoom
                ? $"{from} invited you to their world.\nSave and join them? The players here leave too, as when you quit."
                : $"{from} invited you to their world.\nSave this world and join them?";
        s_Waiting = null;
        s_Asking = request;
        SessionNotice.Ask(client ? SessionNotice.Kind.FriendInviteInRoom : SessionNotice.Kind.FriendInvite, text, $"{from}'s invite to '{request.RoomName}'");
    }

    private static void Fail(FriendJoinRequest request, TotsSystemGameStates.RunningState running)
    {
        string text = $"Could not join {(string.IsNullOrEmpty(request.FriendName) ? "your friend" : request.FriendName)}'s world. {request.Error}";
        if (running == TotsSystemGameStates.RunningState.InWorld || running == TotsSystemGameStates.RunningState.Loading)
        {
            SessionNotice.Tell(SessionNotice.Kind.FriendInviteFailed, text, "a friend's request failed");
            return;
        }

        MultiplayerMenu menu = MultiplayerMenu.Current;
        if (menu == null && FrontEndMainMenuPagePatches.MainMenuPage != null && FrontEndMainMenuPagePatches.MainMenuPage.isActiveAndEnabled)
        {
            menu = MultiplayerMenu.Open(FrontEndMainMenuPagePatches.MainMenuPage, MultiplayerMenu.Mode.Join);
        }

        menu?.ShowStatus(text, error: true);
    }

    /// <summary>The world's question answered (<see cref="SessionNotice"/>): join (after the save and the quit) or not.</summary>
    internal static void Answered(bool join)
    {
        if (s_Asking == null)
        {
            return;
        }

        Event(join ? $"the player goes to join '{s_Asking.RoomName}'" : "the player said not now");
        if (join)
        {
            s_Waiting = s_Asking;
            s_WaitingAgreed = true;
        }

        s_Asking = null;
    }

    private static void TryJoinAtMainMenu()
    {
        TotsSystemGameStates.RunningState running = Running();
        if (running == TotsSystemGameStates.RunningState.InWorld && !s_WaitingAgreed)
        {
            // Waiting for the main menu, but a world loaded first (ModdingTools' Auto Continue Save): asked there instead
            FriendJoinRequest request = s_Waiting;
            s_Waiting = null;
            Take(request);
            return;
        }

        if (running != TotsSystemGameStates.RunningState.FrontEnd)
        {
            return;
        }

        FrontEndMainMenuPage page = FrontEndMainMenuPagePatches.MainMenuPage;
        RealtimeManager manager = RealtimeManager.Instance;
        if (page == null || !page.isActiveAndEnabled || FrontEndMainMenuPagePatches.IsJoining || manager == null ||
            manager.Connection == null || !manager.Connection.IsConnected || manager.HasJoinedRoom)
        {
            return; // not yet: the main menu, the connection (Steam starts with the game) or a leave still to come
        }

        MultiplayerMenu menu = MultiplayerMenu.Current;
        if (menu != null && menu.Busy)
        {
            return;
        }

        FriendJoinRequest waiting = s_Waiting;
        s_Waiting = null;
        s_WaitingAgreed = false;
        if (menu != null && menu.CurrentMode != MultiplayerMenu.Mode.Join)
        {
            menu.Close("a friend's invite");
            menu = null;
        }

        menu ??= MultiplayerMenu.Open(page, MultiplayerMenu.Mode.Join);
        menu.Fill(null, waiting.RoomName);
        s_Joins++;
        Event($"joining '{waiting.RoomName}' from the main menu");
        menu.PressJoin();
    }

    private static TotsSystemGameStates.RunningState Running()
    {
        return Singleton<TotsSystemGameStates>.TryGetInstance(out TotsSystemGameStates system) && system != null
            ? system.Current
            : TotsSystemGameStates.RunningState.Undefined;
    }

    private static void Event(string what)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss} {what}");
        if (s_Log.Count > 20)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[FriendInvites] " + what);
    }

    /// <summary>For the control tool: what this side holds and has done.</summary>
    public static object Report()
    {
        IFriendInvites layer = Layer;
        return new
        {
            layer = layer != null ? layer.GetType().Name : null,
            canInvite = layer?.CanInviteFriends ?? false,
            waiting = s_Waiting?.RoomName,
            asking = s_Asking?.RoomName,
            requests = s_Requests,
            joins = s_Joins,
            log = s_Log.ToList(),
        };
    }
}
