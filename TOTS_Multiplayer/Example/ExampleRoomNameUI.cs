using Cysharp.Threading.Tasks;
using RealtimeService.Scripts;
using RealtimeService.Events;
using TMPro;
using UnityEngine;

public class ExampleRoomNameUI : MonoBehaviour
{
    public TMP_InputField RoomNameText;

    private bool m_IsInRoom = false;

    private void Awake()
    {
        NetworkEvents<RoomPropertiesChangesNetworkEvent>.Listen(OnRoomPropertiesChanges);
        NetworkEvents<RoomStatusChangedNetworkEvent>.Listen(OnRoomStatusChanged);
        RoomNameText.onSubmit.AddListener(OnSubmitNewRoomName);
    }

    private void OnDestroy()
    {
        NetworkEvents<RoomPropertiesChangesNetworkEvent>.Ignore(OnRoomPropertiesChanges);
        RoomNameText.onSubmit.RemoveListener(OnSubmitNewRoomName);
    }

    private void OnSubmitNewRoomName(string arg0)
    {
        if (!m_IsInRoom)
        {
            if (string.IsNullOrEmpty(RoomNameText.text))
            {
                RealtimeManager.Instance.Connection.JoinRandomRoom().Forget();
            }
            else
            {
                RealtimeManager.Instance.Connection.SetRoomToAutoJoin(RoomNameText.text);
                RealtimeManager.Instance.Connection.JoinRoom().Forget();
            }
        }
    }

    private void OnRoomPropertiesChanges(RoomPropertiesChangesNetworkEvent changeEvent)
    {
        if(changeEvent.Properties.HasName)
        {
            RoomNameText.SetTextWithoutNotify(changeEvent.Properties.Name);
        }
    }

    private void OnRoomStatusChanged(RoomStatusChangedNetworkEvent obj)
    {
        RoomNameText.interactable = obj.StatusEventType == RoomStatusChangedNetworkEvent.EventType.Left;
        m_IsInRoom = !RoomNameText.interactable;
    }
}