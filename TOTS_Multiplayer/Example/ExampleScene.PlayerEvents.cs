using System.Linq;
using RealtimeService.Events;

namespace RealtimeService.Scenes
{
    public partial class ExampleScene
    {
        private void ServerLog(string text)
        {
            m_MessageText.text += $"\n<color=green>{text}</color>";
        }
        private void OnReceivePlayerEvent(PlayerStatusNetworkEvent obj)
        {
            if (obj.PlayerEventType == PlayerStatusNetworkEvent.EventType.Joined)
            {
                ServerLog($"{obj.Player.Name} joined the room");
            }
            else if (obj.PlayerEventType == PlayerStatusNetworkEvent.EventType.Left)
            {
                ServerLog($"{obj.Player.Name} left the room");
            }
        }
        
        private void OnReceivePlayerPropertiesChangedEvent(PlayerPropertiesChangedNetworkEvent obj)
        {
            // string changedProperties = string.Join(", ", obj.Properties.GetProperties().Select(a=> $"{a.Key}: {a.Value}"));
            // ServerLog($"{obj.Player.Name} changed ({changedProperties})");
        }

        private void OnReceiveHostChangedEvent(PlayerHostChangedNetworkEvent obj)
        {
            ServerLog($"{obj.Player.Name} is now the host");
        }
    }
}