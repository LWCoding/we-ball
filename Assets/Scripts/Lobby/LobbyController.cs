using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using WeBall.Networking;
using WeBall.Saving;

namespace WeBall.Lobby
{
    /// <summary>
    /// Waits for enough players, then lets the host pick a save slot while everyone else waits.
    /// Picking a slot moves the whole session into the first level.
    /// Not used for now: matches start directly in the first level until saving is added.
    /// </summary>
    public class LobbyController : NetworkBehaviour
    {
        [Tooltip("How many players (including the host) must be connected before the host can start.")]
        [SerializeField] int minPlayersToStart = 2;

        [SerializeField] Text playerCountText;
        [SerializeField] Text statusText;
        [SerializeField] GameObject saveSlotPanel;
        [SerializeField] Button[] saveSlotButtons;
        [SerializeField] Button leaveButton;

        readonly NetworkVariable<int> playerCount = new();
        bool starting;

        void Awake()
        {
            saveSlotPanel.SetActive(false);
            leaveButton.onClick.AddListener(() => ConnectionManager.Instance.Leave());

            for (int i = 0; i < saveSlotButtons.Length; i++)
            {
                int slot = i;
                saveSlotButtons[i].onClick.AddListener(() => ChooseSaveSlot(slot));
            }
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                for (int i = 0; i < saveSlotButtons.Length; i++)
                    saveSlotButtons[i].GetComponentInChildren<Text>().text = SaveSystem.Describe(i);
            }

            playerCount.OnValueChanged += OnLobbyChanged;
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            playerCount.OnValueChanged -= OnLobbyChanged;
        }

        void Update()
        {
            // Only sends over the network when the count actually changes.
            // The NetworkManager can be gone for a frame while leaving the session.
            if (IsServer && NetworkManager != null && NetworkManager.IsListening)
                playerCount.Value = NetworkManager.ConnectedClientsIds.Count;
        }

        void ChooseSaveSlot(int slot)
        {
            if (!IsServer || starting) return;
            starting = true;

            GameSession.Begin(slot);
            saveSlotPanel.SetActive(false);
            statusText.text = "Starting...";
            NetworkManager.SceneManager.LoadScene(SceneNames.FirstLevel, LoadSceneMode.Single);
        }

        void OnLobbyChanged(int previous, int current) => Refresh();

        void Refresh()
        {
            if (starting) return;

            int count = playerCount.Value;
            bool enoughPlayers = count >= minPlayersToStart;

            playerCountText.text = $"Players: {count}/{ConnectionManager.Instance.MaxPlayers}";
            saveSlotPanel.SetActive(IsServer && enoughPlayers);

            if (!enoughPlayers)
                statusText.text = "Waiting for another player...";
            else if (IsServer)
                statusText.text = "Choose a save slot:";
            else
                statusText.text = "Waiting for the host to choose a save slot...";
        }
    }
}
