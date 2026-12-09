using System;
using System.Linq;
using System.Text;
using TOTS_ModdingTools.Helpers;
using TotS;
using UnityEngine;
using UnityEngine.AI;

public class RemotePlayer : MonoBehaviour
{
    private static readonly System.Collections.Generic.HashSet<RemotePlayer> s_All = new System.Collections.Generic.HashSet<RemotePlayer>();

    private Player totsPlayer;
    private RealtimeService.Player networkPlayer;
    private string userID;

    /// <summary>Every remote hobbit in this game now (A-02: the host animates villagers near any of them).</summary>
    public static System.Collections.Generic.IReadOnlyCollection<RemotePlayer> All
    {
        get
        {
            s_All.RemoveWhere(r => r == null);
            return s_All;
        }
    }

    private void OnDisable()
    {
        Log("OnDisable", true);
    }
    
    private void OnDestroy()
    {
        s_All.Remove(this);
        Log("OnDestroy", true);
    }

    public void SetPlayer(Player totsPlayer, string userID, RealtimeService.Player networkPlayer = null)
    {
        this.totsPlayer = totsPlayer;
        this.userID = userID;
        s_All.Add(this);

        // No network player given: look them up by user ID (and use what the lookup found)
        if (networkPlayer == null && RealtimeService.PlayerManager.Instance != null)
        {
            networkPlayer = RealtimeService.PlayerManager.Instance.GetPlayerByUserID(userID);
        }

        this.networkPlayer = networkPlayer;
        this.gameObject.name = networkPlayer != null ? networkPlayer.Name : userID;
        
        Log("SetPlayer components");

        if (totsPlayer.TryGetComponent(out PlayerCamera camera))
        {
            camera.enabled = false;
        }

        // The owner moves this hobbit (RemoteHobbitMotion sets its transform). The game's movement would pull it
        // back every frame: PlayerMovement puts the transform where its NavMeshAgent is, and an enabled agent keeps
        // the transform on its own position. Switched off here, before the hobbit wakes up, so neither ever starts:
        // PlayerMovement never registers for updates and the agent is never placed on the NavMesh.
        if (totsPlayer.TryGetComponent(out PlayerMovement movement))
        {
            movement.enabled = false;
        }

        float height = 0f;
        if (totsPlayer.TryGetComponent(out NavMeshAgent agent))
        {
            agent.enabled = false;
            height = agent.height;

            // Without its agent the hobbit is invisible to the NPCs' local avoidance, and they walk into it. A
            // moving (non-carving) obstacle of the agent's size takes its place there; it follows the root by itself.
            // On a child: Unity complains about an agent and an obstacle on one object.
            GameObject avoidance = new GameObject("RemoteHobbitAvoidance");
            avoidance.transform.SetParent(totsPlayer.transform, false);
            NavMeshObstacle obstacle = avoidance.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Capsule;
            obstacle.radius = agent.radius;
            obstacle.height = agent.height;
            obstacle.center = new Vector3(0f, agent.height / 2f, 0f);
            obstacle.carving = false;
        }

        // Parts of the player prefab that act on this game as a whole, not on the hobbit (G-07 audit). Switched off
        // before the hobbit wakes up, so they never register:
        // - GrassShaderGlobalPostion sets the one global grass-bending position every frame: two hobbits fight over it.
        // - PlayerAudioListener adds its AudioListener to the AudioManager, which keeps one of equal priority and
        //   turns the others off: it could hear the world from the remote hobbit.
        // - WeatherAmbianceController starts a rain loop on every weather change, at the hobbit.
        // - PlayerBarker is this game's player as a speaker of barks. The bark manager keys barkers by speaker ID, and
        //   a remote hobbit's has the local player's: registering it adds nothing, but its OnDisable (the remote hobbit
        //   going) removes the local player's barker from the lookup, and in the proximity list it stands in for the
        //   local player (BUG-58).
        // Its AreaVisitors are kept out of this game's areas by AreaVisitor_Patches, its BarkerProximityTrigger by
        // BarkerProximityTrigger_Patches.
        foreach (Behaviour global in totsPlayer.GetComponentsInChildren<Behaviour>(true))
        {
            // (the AudioListener itself too: the AudioManager, which would have switched it off, never hears of it)
            if (global is GrassShaderGlobalPostion || global is PlayerAudioListener || global is AudioListener || global is WeatherAmbianceController ||
                global is TotS.Barks.PlayerBarker)
            {
                global.enabled = false;
            }
        }

        Motion = gameObject.AddComponent<Multiplayer.RemoteHobbitMotion>();

        // The player's name over the hobbit (G-08), a little above the top of its agent
        NameTag = gameObject.AddComponent<Multiplayer.RemoteHobbitNameTag>();
        NameTag.Setup(this, height > 0f ? height + 0.35f : Multiplayer.RemoteHobbitNameTag.DefaultHeight);

        // Animates it from its owner's animation state, through the game's own animator (G-07)
        Animation = gameObject.AddComponent<Multiplayer.RemoteHobbitAnimation>();
        Animation.Setup(totsPlayer);

        // Whether this hobbit loads the areas around it: on the host yes, on a client no (G-06). Decided before the
        // hobbit wakes up, so no streaming trigger has counted it yet.
        RealtimeService.Scripts.IRealtimeLayer layer = RealtimeService.Scripts.RealtimeManager.Instance != null ? RealtimeService.Scripts.RealtimeManager.Instance.Layer : null;
        Streaming = Multiplayer.RemoteHobbitStreaming.Setup(totsPlayer, layer != null && layer.LocalPlayerIsHost);
        if (Streaming != null)
        {
            Streaming.SetName(gameObject.name);
            Log(Streaming.Streams ? "streams areas (this game hosts)" : "streams no areas");
        }

        // What a hobbit is made of, for deciding what else a remote one should have switched off (G-07)
        Log("Components: " + string.Join(", ", totsPlayer.GetComponents<Component>().Select(c => c.GetType().Name)));
        if (Multiplayer.Configs.Debug_TraceLogging)
        {
            foreach (Behaviour component in totsPlayer.GetComponentsInChildren<Behaviour>(true))
            {
                if (component.transform != totsPlayer.transform)
                {
                    Log($"Found component on child {component.name}: {component.GetType().Name} (enabled: {component.enabled})");
                }
            }
        }
    }

    /// <summary>
    /// The player's name in the room (the <c>Photon</c> / <c>Player Name</c> setting: logs, the room's player list), or
    /// their user ID before it is known.
    /// </summary>
    public string PlayerName
    {
        get
        {
            string name = networkPlayer?.Name;
            return string.IsNullOrEmpty(name) ? (userID ?? gameObject.name) : name;
        }
    }

    // The look whose hobbit name m_TagName holds
    private Multiplayer.PlayerLook m_TagLook;
    private string m_TagName;

    /// <summary>
    /// A-17: the name over this hobbit, its hobbit's own name as the game shows it (first and last; a name picked from the
    /// game's lists localised, a typed one as typed, wrapped so that TextMesh Pro shows it as text), from the look its owner
    /// sent last; the player's name in the room until a look with a name has arrived (a test bot sends none).
    /// </summary>
    public string TagName
    {
        get
        {
            if (!ReferenceEquals(Look, m_TagLook))
            {
                m_TagLook = Look;
                m_TagName = Look?.HobbitName != null ? Multiplayer.PlayerLook.DisplayName(Look.HobbitName, sanitise: true) : null;
            }

            return string.IsNullOrEmpty(m_TagName) ? PlayerName : m_TagName;
        }
    }

    /// <summary>The remote hobbit of the player with this user ID, or null.</summary>
    public static RemotePlayer Find(string userID)
    {
        if (string.IsNullOrEmpty(userID))
        {
            return null;
        }

        foreach (RemotePlayer remote in All)
        {
            if (remote != null && string.Equals(remote.userID, userID, System.StringComparison.OrdinalIgnoreCase))
            {
                return remote;
            }
        }

        return null;
    }

    public string UserID => userID;

    /// <summary>The look this hobbit wears (G-08); null while it has the prefab's default look.</summary>
    public Multiplayer.PlayerLook Look { get; private set; }

    /// <summary>When it was dressed (realtimeSinceStartup), or -1.</summary>
    public float LookAppliedAt { get; private set; } = -1f;

    /// <summary>The player's name over this hobbit (G-08).</summary>
    public Multiplayer.RemoteHobbitNameTag NameTag { get; private set; }

    /// <summary>
    /// Dresses this hobbit in its owner's look (G-08). A look with the recipes it already wears (a rename, A-17) only
    /// changes the name over it, unless <paramref name="force"/>.
    /// </summary>
    public bool Dress(Multiplayer.PlayerLook look, bool force = false)
    {
        if (look == null || totsPlayer == null)
        {
            return false;
        }

        if (!force && Look != null && look.SameRecipes(Look))
        {
            Log($"renamed '{Look.HobbitNameText}' -> '{look.HobbitNameText}' (the same look: not dressed again)");
            Look = look;
            return true;
        }

        bool applied = look.ApplyTo(totsPlayer);
        Log((applied ? "dressed in " : "could not be dressed in ") + look);
        if (applied)
        {
            Look = look;
            LookAppliedAt = Time.realtimeSinceStartup;
        }

        return applied;
    }

    /// <summary>Moves this hobbit from its owner's movement packets.</summary>
    public Multiplayer.RemoteHobbitMotion Motion { get; private set; }

    /// <summary>Animates this hobbit from its owner's animation state, and shows the tool in its hand.</summary>
    public Multiplayer.RemoteHobbitAnimation Animation { get; private set; }

    /// <summary>Whether this hobbit loads areas around it, and the streaming zones it is in (null: no PlayerCollider).</summary>
    public Multiplayer.RemoteHobbitStreaming Streaming { get; private set; }

    /// <summary>The collider belongs to a remote hobbit (one this mod created), not to the local player.</summary>
    public static bool IsRemoteHobbit(Collider collider)
    {
        Player player = collider != null ? GameCollider.GetPlayer(collider) : null;
        return player != null && player.GetComponent<RemotePlayer>() != null;
    }

    /// <summary>
    /// The collider is any part of a remote hobbit, also one without a <c>GameCollider</c> (its decoration trigger,
    /// for one). For trigger handlers: it looks up the parents.
    /// </summary>
    public static bool IsPartOfRemoteHobbit(Collider collider)
    {
        return collider != null && collider.GetComponentInParent<RemotePlayer>() != null;
    }

    public void Log(string message, bool includeStacktrace = false)
    {
        StringBuilder builder = new StringBuilder();
        builder.Append($"RemotePlayer {this.gameObject.name}: {message}");
        if (includeStacktrace && Multiplayer.Configs.Debug_TraceLogging)
        {
            builder.AppendLine(Environment.StackTrace);
        }
        Debug.Log(builder.ToString());
    }
}