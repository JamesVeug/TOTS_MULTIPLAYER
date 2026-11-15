using System;
using RealtimeService;
using RealtimeService.Scripts;
using RealtimeService.Events;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ExampleRoomVisibleToggleUI : MonoBehaviour
{
    public Toggle Toggle;
    
    private bool m_IsInRoom = false;

    private void Awake()
    {
        NetworkEvents<RoomPropertiesChangesNetworkEvent>.Listen(OnRoomPropertiesChanges);
        NetworkEvents<RoomStatusChangedNetworkEvent>.Listen(OnRoomStatusChanged);
        Toggle.onValueChanged.AddListener(OnSubmitNewRoomName);
        Toggle.interactable = false;
    }

    private void OnDestroy()
    {
        NetworkEvents<RoomPropertiesChangesNetworkEvent>.Ignore(OnRoomPropertiesChanges);
        Toggle.onValueChanged.RemoveListener(OnSubmitNewRoomName);
    }

    private void OnSubmitNewRoomName(bool b)
    {
        if (m_IsInRoom)
        {
            RoomProperties properties = new RoomProperties();
            properties.IsVisible = b;
            RoomPropertiesChangesNetworkEvent.Broadcast(properties);
        }
    }

    private void OnRoomPropertiesChanges(RoomPropertiesChangesNetworkEvent changeEvent)
    {
        if(changeEvent.Properties.HasIsVisible)
        {
            Toggle.SetIsOnWithoutNotify(changeEvent.Properties.IsVisible);
        }
    }

    private void OnRoomStatusChanged(RoomStatusChangedNetworkEvent obj)
    {
        switch (obj.StatusEventType)
        {
            case RoomStatusChangedNetworkEvent.EventType.Created:
                Toggle.SetIsOnWithoutNotify(obj.Room.IsVisible);
                Toggle.interactable = true;
                m_IsInRoom = false;
                break;
            case RoomStatusChangedNetworkEvent.EventType.Joined:
                Toggle.SetIsOnWithoutNotify(obj.Room.IsVisible);
                Toggle.interactable = obj.Room.IsLocalPlayerHost;
                m_IsInRoom = true;
                break;
            case RoomStatusChangedNetworkEvent.EventType.Left:
                Toggle.interactable = true;
                m_IsInRoom = false;
                break;
            default:
                throw new ArgumentOutOfRangeException();
        };
    }
}