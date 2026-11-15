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

        if (networkPlayer == null)
        {
            this.networkPlayer = RealtimeService.PlayerManager.Instance.GetPlayerByUserID(userID);
        }
        
        if (networkPlayer != null)
        {
            this.networkPlayer = networkPlayer;
            this.gameObject.name = networkPlayer.Name;
        }
        else
        {
            this.gameObject.name = userID;
        }
        
        Log("SetPlayer components");

        if (totsPlayer.TryGetComponent(out PlayerCamera camera))
        {
            camera.enabled = false;
        }

        foreach (MonoBehaviour component in totsPlayer.GetComponents<MonoBehaviour>())
        {
            Log($"Found component: {component.GetType().Name}");
        }
    }

    public void Log(string message, bool includeStacktrace = false)
    {
        StringBuilder builder = new StringBuilder();
        builder.Append($"RemotePlayer {this.gameObject.name}: {message}");
        if (includeStacktrace)
        {
            builder.AppendLine(Environment.StackTrace);
        }
        Debug.Log(builder.ToString());
    }
}