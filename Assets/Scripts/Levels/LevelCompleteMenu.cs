using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using WeBall.Networking;

namespace WeBall.Levels
{
    /// <summary>
    /// Shown once the level is cleared. The next level starts when every player has pressed Ready.
    /// </summary>
    public class LevelCompleteMenu : NetworkBehaviour
    {
        [SerializeField] GoalPlatform goal;
        [SerializeField] GameObject panel;
        [SerializeField] Button readyButton;
        [SerializeField] Text readyCountText;

        readonly NetworkVariable<int> readyCount = new();
        readonly NetworkVariable<int> playerCount = new();

        // Server only.
        readonly HashSet<ulong> readyClients = new();
        bool loadingNextLevel;

        void Awake()
        {
            panel.SetActive(false);
            readyButton.onClick.AddListener(PressReady);
        }

        void Update()
        {
            if (!IsSpawned || !goal.IsSpawned) return;

            if (IsServer) UpdateReadyPlayers();

            panel.SetActive(goal.IsCleared);
            readyCountText.text = $"Ready: {readyCount.Value}/{playerCount.Value}";
        }

        void PressReady()
        {
            readyButton.interactable = false;
            ReadyRpc();
        }

        [Rpc(SendTo.Server)]
        void ReadyRpc(RpcParams rpcParams = default)
        {
            if (goal.IsCleared) readyClients.Add(rpcParams.Receive.SenderClientId);
        }

        void UpdateReadyPlayers()
        {
            // The NetworkManager keeps running for a moment while the host leaves.
            if (NetworkManager == null || !NetworkManager.IsListening) return;

            // Checked every frame because players can also join or leave while the others are waiting.
            IReadOnlyList<ulong> players = NetworkManager.ConnectedClientsIds;
            playerCount.Value = players.Count;
            readyCount.Value = players.Count(readyClients.Contains);

            if (!goal.IsCleared || loadingNextLevel || readyCount.Value < playerCount.Value) return;

            // Doesn't start if another player is in the middle of joining, so keep trying.
            string nextLevel = SceneNames.LevelAfter(gameObject.scene.name);
            loadingNextLevel = NetworkManager.SceneManager.LoadScene(nextLevel, LoadSceneMode.Single) == SceneEventProgressStatus.Started;
        }
    }
}
