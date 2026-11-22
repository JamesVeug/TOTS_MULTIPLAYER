using System.Collections.Generic;
using System.Text;
using RealtimeService;
using RealtimeService.Scripts;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Multiplayer;

public class NetworkMetre : MonoBehaviour
{
    private Text Text;

    private void Awake()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32767;
        gameObject.AddComponent<CanvasScaler>();

        GameObject go = new GameObject("Text");
        go.transform.SetParent(canvas.transform);
        Text = go.AddComponent<Text>();

        Font font = TMP_Settings.defaultFontAsset.sourceFontFile;
        if (font == null && TMP_Settings.defaultFontAsset.fallbackFontAssetTable.Count > 0)
        {
            font = TMP_Settings.defaultFontAsset.fallbackFontAssetTable[0].sourceFontFile;
        }
        Text.font = font;
        
        RectTransform rectTransform = Text.GetComponent<RectTransform>();
        rectTransform.anchorMin = Vector2.zero;
        rectTransform.anchorMax = Vector2.one;
        rectTransform.offsetMin = Vector2.zero;
        rectTransform.offsetMax = Vector2.zero;
    }

    private void Update()
    {
        string text = GetText();
        Text.text = text;
    }

    private string GetText()
    {
        if (RealtimeManager.Instance == null)
        {
            return "RealtimeManager does not exist";
        }

        StringBuilder text = new StringBuilder();
        text.AppendLine("State: " + RealtimeManager.Instance.Connection.CurrentState);
        text.AppendLine("Connected: " + RealtimeManager.Instance.Connection.IsConnected);

        
        if (RealtimeManager.Instance.HasJoinedRoom)
        {
            Room room = RealtimeManager.Instance.CurrentRoom;
            text.AppendLine($"Room: {room.Name} {room.PlayerCount}/{room.MaxPlayers}");

            foreach (Player player in PlayerManager.Instance.Players)
            {
                text.AppendLine($"- {player.Name}");
            }
        }
        else
        {
            // "Connected" alone read as hosting (the user's run, 2026-11-21): in no room, this game plays on its own (4.3a)
            text.AppendLine("Offline: in no room");
        }


        List<SimulatedPlayer> simulatedPlayers = LocalSimulatedPlayerManager.Instance.SimulatedPlayers;
        if (simulatedPlayers.Count > 0)
        {
            text.AppendLine("\nSimulated Players: ");
            foreach (SimulatedPlayer player in simulatedPlayers)
            {
                text.AppendLine(player.PlayerName);
                
                
                SimulatedRealtimeConnectionController connection = player.Connection;
                text.AppendLine($"State: {connection.CurrentState}");
                text.AppendLine($"Connected: {connection.IsConnected}");
                if (player.RealtimeLayer.HasJoinedRoom)
                {
                    IRoom room = player.RealtimeLayer.CurrentRoom;
                    text.AppendLine($"Room: {room.Name}");
                }
            }
            
        }
        
        return text.ToString();
    }
}