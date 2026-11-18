using System;
using System.Linq;
using System.Text;
using TOTS_ModdingTools.Helpers;
using TotS;
using UnityEngine;
using UnityEngine.AI;

public class RemotePlayer : MonoBehaviour
{
    private Player totsPlayer;
    private RealtimeService.Player networkPlayer;
    private string userID;

    

    private void OnDisable()
    {
        Log("OnDisable", true);
    }
    
    private void OnDestroy()
    {
        Log("OnDestroy", true);
    }

    public void SetPlayer(Player totsPlayer, string userID, RealtimeService.Player networkPlayer = null)
    {
        this.totsPlayer = totsPlayer;
        this.userID = userID;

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

        if (totsPlayer.TryGetComponent(out NavMeshAgent agent))
        {
            agent.enabled = false;
        }

        Motion = gameObject.AddComponent<Multiplayer.RemoteHobbitMotion>();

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

    /// <summary>Moves this hobbit from its owner's movement packets.</summary>
    public Multiplayer.RemoteHobbitMotion Motion { get; private set; }

    /// <summary>Whether this hobbit loads areas around it, and the streaming zones it is in (null: no PlayerCollider).</summary>
    public Multiplayer.RemoteHobbitStreaming Streaming { get; private set; }

    /// <summary>The collider belongs to a remote hobbit (one this mod created), not to the local player.</summary>
    public static bool IsRemoteHobbit(Collider collider)
    {
        Player player = collider != null ? GameCollider.GetPlayer(collider) : null;
        return player != null && player.GetComponent<RemotePlayer>() != null;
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