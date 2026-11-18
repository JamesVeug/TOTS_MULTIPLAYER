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