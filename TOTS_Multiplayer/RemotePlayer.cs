using System;
using System.Text;
using TOTS_ModdingTools.Helpers;
using TotS;
using UnityEngine;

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

        // The inventory of what a hobbit is made of, for deciding what a remote one should have switched off
        if (Multiplayer.Configs.Debug_TraceLogging)
        {
            foreach (MonoBehaviour component in totsPlayer.GetComponents<MonoBehaviour>())
            {
                Log($"Found component: {component.GetType().Name}");
            }
        }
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