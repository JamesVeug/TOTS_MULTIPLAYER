using RealtimeService.Events;
using TMPro;

namespace RealtimeService.Scenes {
    public partial class ExampleScene {
        public TMP_Text m_NetworkObjectsTextField;
        public NetworkObjectCollection m_NetworkObjectCollection;

        private void OnUpdatedNetworkObject(NetworkObjectUpdatedNetworkEvent obj) {
            DisplayMessageInUI(null, $"Network Object {obj.Object.ID} has been Updated!");
            UpdateNetworkObjectsTextField();
        }

        private void OnDestroyedNetworkObject(NetworkObjectDestroyedNetworkEvent obj) {
            DisplayMessageInUI(null, $"Network Object {obj.ID} has been Destroyed!");
            UpdateNetworkObjectsTextField();
        }

        private void OnCreatedNetworkObject(NetworkObjectCreatedNetworkEvent obj) {
            DisplayMessageInUI(null, $"Network Object {obj.Object.ID} has been Created!");
            UpdateNetworkObjectsTextField();
        }
        
        private void UpdateNetworkObjectsTextField() {
            string text = "Network Objects:\n";
            foreach (NetworkObject obj in m_NetworkObjectCollection.Objects) {
                string objectText = $"ID: {obj.ID}\n";
                objectText +=       $"\tOwner: {obj.Owner.Name}\n";
                objectText +=       $"\tData:\n";
                foreach (var data in obj.Data) {
                    objectText +=   $"\t\t{data.Key}: {data.Value}\n";
                }
                text += objectText + "\n";
            }

            m_NetworkObjectsTextField.text = text;
        }
    }
}