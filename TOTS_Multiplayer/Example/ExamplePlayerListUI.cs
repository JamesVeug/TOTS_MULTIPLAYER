using System.Collections.Generic;
using RealtimeService.Events;
using UnityEngine;

namespace RealtimeService
{
    public class ExamplePlayerListUI : MonoBehaviour
    {
        public ExamplePlayerUI playerListItemPrefab;
        public Transform container;

        private List<ExamplePlayerUI> playerListItems = new List<ExamplePlayerUI>();

        private void Awake()
        {
            NetworkEvents<PlayerStatusNetworkEvent>.Listen(OnPlayerStatusChanged);
            NetworkEvents<PlayerPropertiesChangedNetworkEvent>.Listen(OnPlayerPropertiesChanged);
            NetworkEvents<PlayerListChangedNetworkEvent>.Listen(OnPlayerListChanged);
            NetworkEvents<PlayerHostChangedNetworkEvent>.Listen(OnHostChanged);
            playerListItemPrefab.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            NetworkEvents<PlayerStatusNetworkEvent>.Ignore(OnPlayerStatusChanged);
            NetworkEvents<PlayerPropertiesChangedNetworkEvent>.Ignore(OnPlayerPropertiesChanged);
            NetworkEvents<PlayerListChangedNetworkEvent>.Ignore(OnPlayerListChanged);
            NetworkEvents<PlayerHostChangedNetworkEvent>.Ignore(OnHostChanged);
        }

        private void OnPlayerStatusChanged(PlayerStatusNetworkEvent _)
        {
            foreach (ExamplePlayerUI ui in playerListItems)
            {
                Destroy(ui.gameObject);
            }

            playerListItems.Clear();

            Player localPlayer = PlayerManager.Instance.LocalPlayer;
            foreach (Player player in PlayerManager.Instance.Players)
            {
                ExamplePlayerUI playerUI = Instantiate(playerListItemPrefab, container);
                playerUI.SetPlayerDetails(player, localPlayer.IsHost);
                playerUI.gameObject.SetActive(true);
                playerListItems.Add(playerUI);
            }
        }

        private void OnHostChanged(PlayerHostChangedNetworkEvent obj)
        {
            // This event is triggered when the host changes, we can update the player list accordingly.
            OnPlayerStatusChanged(new PlayerStatusNetworkEvent());
        }

        private void OnPlayerListChanged(PlayerListChangedNetworkEvent obj)
        {
            OnPlayerStatusChanged(new PlayerStatusNetworkEvent());
        }

        private void OnPlayerPropertiesChanged(PlayerPropertiesChangedNetworkEvent obj)
        {
            OnPlayerStatusChanged(new PlayerStatusNetworkEvent());
        }
    }
}