using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService;
using RealtimeService.Scripts;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// BACKLOG 5.9 part 3: how the room this game hosts is listed. <c>Photon</c> / <c>Public Room</c> on: the room is in every
/// room list of its region (Photon: the region's lobby; Steam: a lobby search), shown with its host's name, whether it asks
/// for a password and this mod's version (<see cref="KeyHost"/>, <see cref="KeyPassword"/>, <see cref="KeyVersion"/>). Off (the
/// default): found by its name only, as before. The layer is told at startup and at every change of those settings, and a room
/// hosted at the time takes the change at once.
/// </summary>
public static class RoomListings
{
    public const string KeyHost = "h";
    public const string KeyPassword = "pw";
    public const string KeyVersion = "v";

    /// <summary>The layer's room list, when it has one (both transports do).</summary>
    public static IRoomBrowser Browser => RealtimeManager.Instance != null ? RealtimeManager.Instance.Layer as IRoomBrowser : null;

    public static HostedRoomListing Build()
    {
        HostedRoomListing listing = new HostedRoomListing { Public = Configs.Photon_PublicRoom };
        listing.Properties[KeyHost] = Trim(Configs.Photon_PlayerName, 32);
        listing.Properties[KeyPassword] = RoomPassword.IsSet ? "1" : "0";
        listing.Properties[KeyVersion] = Plugin.PLUGIN_VERSION;
        return listing;
    }

    /// <summary>Tells the layer (startup, and every change of a listed setting).</summary>
    public static void Publish()
    {
        IRoomBrowser browser = Browser;
        if (browser == null)
        {
            return;
        }

        HostedRoomListing listing = Build();
        browser.SetHostedRoomListing(listing);
        Debug.Log($"[RoomListings] Hosted rooms are {(listing.Public ? "public (listed)" : "private (found by name)")}; host '{listing.Properties[KeyHost]}', password {listing.Properties[KeyPassword]}, version {listing.Properties[KeyVersion]}");
    }

    public static bool HasPassword(RoomListing room) => room.Get(KeyPassword) == "1";

    /// <summary>This mod's version differs from the room's (4.9 would refuse the join).</summary>
    public static bool OtherVersion(RoomListing room) => !string.IsNullOrEmpty(room.Get(KeyVersion)) && room.Get(KeyVersion) != Plugin.PLUGIN_VERSION;

    public static bool IsFull(RoomListing room) => room.MaxPlayers > 0 && room.PlayerCount >= room.MaxPlayers;

    private static string Trim(string text, int max)
    {
        text = (text ?? "").Trim();
        return text.Length > max ? text.Substring(0, max) : text;
    }
}

/// <summary>
/// BACKLOG 5.9 part 3: the Photon region. Rooms are per region, so a host and its players must be in the same one. The
/// multiplayer menu (or the <c>Photon</c> / <c>Fixed Region</c> entry in the Mods tab) changes it without a restart: in no
/// room the connection is closed and opened again in the new region; in a room the change waits until the game is in none
/// (the next time the menu opens, or Host Multiplayer is pressed), since the room would be lost. Each region's ping is
/// measured beside the connection (<see cref="IRegionPinger"/>).
/// </summary>
internal static class RegionSwitch
{
    public static IRegionPinger Pinger => RealtimeManager.Instance != null ? RealtimeManager.Instance.Layer as IRegionPinger : null;

    /// <summary>A switch is under way.</summary>
    public static bool Switching { get; private set; }

    /// <summary>The region the next connect uses (its code).</summary>
    public static string UsedRegion => RealtimeManager.Instance?.RealtimeConfig?.FixedRegion;

    /// <summary>The configured region is not the one the connection uses (changed while in a room).</summary>
    public static bool Pending => Plugin.ActiveTransport == Configs.TransportType.Photon && UsedRegion != null && UsedRegion != Configs.Photon_FixedRegion.Code;

    /// <summary>A region's name from its code (the code itself for one not in the table).</summary>
    public static string DisplayName(string code) => Configs.PhotonRegions.FirstOrDefault(r => r.Code == code)?.DisplayName ?? code;

    /// <summary>The last measured ping of a region: -1 when it did not answer, null when not measured.</summary>
    public static int? PingOf(string code) => Pinger?.GetRegionPings().FirstOrDefault(p => p.Code == code)?.PingMs;

    /// <summary>Saves the region to the config and moves the connection there (see the class).</summary>
    public static async UniTask<Result> SwitchTo(Configs.PhotonRegion region)
    {
        if (region == null)
        {
            return Result.Failure(-1, "No such region.");
        }

        if (Configs.Photon_FixedRegion.Code != region.Code)
        {
            Configs.Photon_FixedRegion = region; // its SettingChanged calls ApplyConfigured; awaited below as well
        }

        return await ApplyConfigured("chosen");
    }

    /// <summary>
    /// Moves the connection to the configured region when it is in another and the game is in no room. Succeeds at once when
    /// there is nothing to do; fails (and changes nothing) in a room.
    /// </summary>
    public static async UniTask<Result> ApplyConfigured(string why)
    {
        RealtimeManager manager = RealtimeManager.Instance;
        if (Plugin.ActiveTransport != Configs.TransportType.Photon || manager == null || manager.RealtimeConfig == null)
        {
            return Result.Success;
        }

        string wanted = Configs.Photon_FixedRegion.Code;
        while (Switching)
        {
            await UniTask.Delay(100, ignoreTimeScale: true);
        }

        if (manager.RealtimeConfig.FixedRegion == wanted)
        {
            return Result.Success;
        }

        if (manager.HasJoinedRoom)
        {
            Debug.Log($"[RegionSwitch] Region {DisplayName(wanted)} ({why}) waits: this game is in a room");
            return Result.Failure(-1, "Leave the room first: a room is in one region.");
        }

        Switching = true;
        try
        {
            string from = manager.RealtimeConfig.FixedRegion;
            manager.RealtimeConfig.FixedRegion = wanted; // read by the layer at every connect (the test bot's too)
            Debug.Log($"[RegionSwitch] Moving from {DisplayName(from)} to {DisplayName(wanted)} ({why})");
            RoomListings.Browser?.StopBrowsing();
            if (manager.Connection.IsConnected)
            {
                Result off = await manager.Connection.DisconnectFromServer();
                if (!off.Successful)
                {
                    Debug.LogWarning($"[RegionSwitch] Disconnect failed: {off.Message}");
                }
            }

            if (!Configs.Multiplayer_Active)
            {
                return Result.Success;
            }

            Result on = await manager.Connection.ConnectToServer();
            Debug.Log(on.Successful
                ? $"[RegionSwitch] Connected in {DisplayName(wanted)}"
                : $"[RegionSwitch] Could not connect in {DisplayName(wanted)}: {on.Message}");
            return on;
        }
        finally
        {
            Switching = false;
        }
    }
}
