using RealtimeService.Events;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RealtimeService
{
    public class ExamplePlayerUI : MonoBehaviour
    {
        public TMP_Text nameText;
        public TMP_Text pingText;
        public Button kickButton;

        private Player player;

        private void Awake()
        {
            kickButton.onClick.AddListener(OnKickButtonClick);
        }

        private void OnKickButtonClick()
        {
            KickPlayerNetworkEvent.Broadcast(player.ActorID);
        }

        public void SetPlayerDetails(Player player, bool localPlayerIsHost)
        {
            this.player = player;
            if (nameText != null)
            {
                string name = player.Name;
                if (!player.IsActive)
                {
                    name += "(NotActive)";
                }

                if (player.IsHost)
                {
                    name += " (Host)";
                }

                if (player.IsLocal)
                {
                    name = "<b>" + name + "</b>";
                }

                nameText.text = name;
                nameText.color = player.Color;
            }

            if (pingText != null)
            {
                pingText.text = $"{player.Ping}ms";
            }

            if (kickButton != null)
            {
                kickButton.gameObject.SetActive(!player.IsLocal && localPlayerIsHost);
                // kickButton.onClick.RemoveAllListeners();
                // kickButton.onClick.AddListener(() => KickPlayer(player));
            }
        }
    }
}