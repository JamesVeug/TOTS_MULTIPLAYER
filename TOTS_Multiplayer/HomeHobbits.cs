using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Players in different homes do not meet (A-18b, <c>docs/systems/22-homes.md</c>, section 9): inside the homestead's polygon
/// a remote hobbit whose game shows another home than this game's is hidden here (its renderers, colliders, name tag and chat
/// bubble). Outside the homestead everyone sees everyone. Checked every frame, so a hobbit vanishes as it steps in and comes
/// back as it steps out, and a renderer added meanwhile (the tool in hand, a dress) is hidden too.
/// </summary>
internal static class HomeHobbits
{
    private sealed class Hidden
    {
        public readonly List<Renderer> Renderers = new List<Renderer>();
        public readonly List<Collider> Colliders = new List<Collider>();
    }

    private static readonly Dictionary<RemotePlayer, Hidden> s_Hidden = new Dictionary<RemotePlayer, Hidden>();
    private static readonly List<Renderer> s_Renderers = new List<Renderer>();
    private static readonly List<Collider> s_Colliders = new List<Collider>();

    public static int HiddenNow => s_Hidden.Count;

    /// <summary>The home a remote player's game shows ("" the host's).</summary>
    public static string HomeOf(RemotePlayer remote)
    {
        if (remote == null || remote.UserID == null)
        {
            return "";
        }

        RealtimeService.Scripts.IPlayer player = RealtimeService.WorldActionService.PlayerByUserId(remote.UserID);
        return player != null ? HomeRules.HomeOf(player.ActorID) : "";
    }

    /// <summary>Whether a remote hobbit is in another home than this game's now (inside the homestead).</summary>
    public static bool InOtherHome(RemotePlayer remote) =>
        remote != null && RealtimeService.WorldActionService.InSharedWorld && !HomeRules.ShowsHere(HomeOf(remote)) && HomeLayer.InShape(remote.transform.position);

    /// <summary>Whether this game hides a remote hobbit now (its name tag and chat bubble follow).</summary>
    public static bool IsHidden(RemotePlayer remote) => remote != null && s_Hidden.ContainsKey(remote);

    /// <summary>The map marker's words for a remote hobbit inside the homestead: whose home it is in.</summary>
    public static string MapSuffix(RemotePlayer remote)
    {
        if (remote == null || !RealtimeService.WorldActionService.InSharedWorld || !HomeLayer.InShape(remote.transform.position))
        {
            return null;
        }

        string home = HomeOf(remote);
        string owner = home.Length > 0 && HomeRules.Same(home, remote.UserID) ? "their home" : HomeRules.HomeName(home);
        return " (at " + owner + ")";
    }

    /// <summary>Every frame: hides the hobbits in another home, shows those that left it.</summary>
    public static void Tick()
    {
        HomeRules.PruneLeavers();
        HomeRules.TickMapQuiet();
        foreach (RemotePlayer remote in RemotePlayer.All)
        {
            if (remote == null)
            {
                continue;
            }

            if (InOtherHome(remote))
            {
                Hide(remote);
            }
            else if (s_Hidden.ContainsKey(remote))
            {
                Show(remote);
            }
        }

        if (s_Hidden.Count > 0)
        {
            foreach (RemotePlayer gone in s_Hidden.Keys.Where(r => r == null).ToList())
            {
                s_Hidden.Remove(gone);
            }
        }
    }

    private static void Hide(RemotePlayer remote)
    {
        if (!s_Hidden.TryGetValue(remote, out Hidden hidden))
        {
            hidden = new Hidden();
            s_Hidden[remote] = hidden;
            Debug.Log($"[Homes] {remote.TagName} is in {HomeRules.HomeName(HomeOf(remote))}, not the one shown here: hidden.");
        }

        s_Renderers.Clear();
        remote.GetComponentsInChildren(true, s_Renderers);
        foreach (Renderer renderer in s_Renderers)
        {
            if (renderer != null && !renderer.forceRenderingOff)
            {
                renderer.forceRenderingOff = true;
                hidden.Renderers.Add(renderer);
            }
        }

        s_Colliders.Clear();
        remote.GetComponentsInChildren(true, s_Colliders);
        foreach (Collider collider in s_Colliders)
        {
            // A collider that streams the world around the hobbit (the host's, G-06) stays on: switched off and on, its triggers
            // would count it in again without counting it out, and nothing would load around it meanwhile
            if (collider != null && collider.enabled && collider.GetComponent<TotS.GameCollider>()?.StreamingAgent == null)
            {
                collider.enabled = false;
                hidden.Colliders.Add(collider);
            }
        }

        s_Renderers.Clear();
        s_Colliders.Clear();
    }

    private static void Show(RemotePlayer remote)
    {
        Hidden hidden = s_Hidden[remote];
        s_Hidden.Remove(remote);
        foreach (Renderer renderer in hidden.Renderers)
        {
            if (renderer != null)
            {
                renderer.forceRenderingOff = false;
            }
        }

        foreach (Collider collider in hidden.Colliders)
        {
            if (collider != null)
            {
                collider.enabled = true;
            }
        }

        Debug.Log($"[Homes] {remote.TagName} shown again.");
    }

    /// <summary>A new world or the room left: everything hidden comes back.</summary>
    public static void ShowAll()
    {
        foreach (RemotePlayer remote in s_Hidden.Keys.ToList())
        {
            if (remote != null)
            {
                Show(remote);
            }
        }

        s_Hidden.Clear();
    }

    public static object Report() => RemotePlayer.All.Where(r => r != null).Select(r => new
    {
        player = r.TagName,
        home = HomeOf(r),
        inHomestead = HomeLayer.InShape(r.transform.position),
        hidden = IsHidden(r),
    }).ToList();
}
