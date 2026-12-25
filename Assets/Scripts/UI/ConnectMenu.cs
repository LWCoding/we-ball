using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using WeBall.Networking;

namespace WeBall.UI
{
    /// <summary>
    /// The first screen: Find Match, which turns into Cancel with a timer while searching.
    /// </summary>
    public class ConnectMenu : MonoBehaviour
    {
        [SerializeField] Button findMatchButton;
        [SerializeField] Button cancelButton;
        [Tooltip("Starts the game alone. Only shown in the Editor and development builds.")]
        [SerializeField] Button soloButton;
        [SerializeField] Text timerText;
        [SerializeField] Text statusText;

#if DEVELOPMENT_BUILD && !UNITY_EDITOR
        static bool usedJoinArgument;
#endif

        float searchStartedAt;

        void Start()
        {
            findMatchButton.onClick.AddListener(FindMatch);
            cancelButton.onClick.AddListener(Cancel);
            soloButton.onClick.AddListener(StartSolo);
            soloButton.gameObject.SetActive(Debug.isDebugBuild);

            ConnectionManager.Instance.ConnectionFailed += ShowIdle;
            ShowIdle(ConnectionManager.LastDisconnectMessage);

#if DEVELOPMENT_BUILD && !UNITY_EDITOR
            // Testing shortcut: launch a development build with "-join" to find a match automatically (once).
            if (!usedJoinArgument && Array.IndexOf(Environment.GetCommandLineArgs(), "-join") >= 0)
            {
                usedJoinArgument = true;
                FindMatch();
            }
#endif
        }

        void OnDestroy()
        {
            if (ConnectionManager.Instance != null)
                ConnectionManager.Instance.ConnectionFailed -= ShowIdle;
        }

        void Update()
        {
            if (!ConnectionManager.Instance.IsSearching) return;

            int seconds = Mathf.FloorToInt(Time.realtimeSinceStartup - searchStartedAt);
            timerText.text = $"Searching {seconds / 60}:{seconds % 60:00}";

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                Cancel();
        }

        async void FindMatch()
        {
            searchStartedAt = Time.realtimeSinceStartup;
            SetSearching(true);
            statusText.text = "";
            try
            {
                bool matched = await ConnectionManager.Instance.FindMatchAsync();
                // The scene may have changed while we were awaiting.
                if (!matched || this == null) return;

                timerText.gameObject.SetActive(false);
                cancelButton.interactable = false;
                soloButton.interactable = false;
                statusText.text = "Match found!";
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ShowIdle($"Could not find a match: {e.Message}");
            }
        }

        async void StartSolo()
        {
            SetSearching(false);
            findMatchButton.interactable = false;
            soloButton.interactable = false;
            statusText.text = "Starting solo...";
            try
            {
                await ConnectionManager.Instance.StartSoloAsync();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ShowIdle($"Could not start solo: {e.Message}");
            }
        }

        void Cancel()
        {
            // Too late once a match is found.
            if (!ConnectionManager.Instance.IsSearching) return;

            ConnectionManager.Instance.CancelSearch();
            ShowIdle("");
        }

        void ShowIdle(string message)
        {
            if (this == null) return;
            SetSearching(false);
            statusText.text = message;
        }

        void SetSearching(bool searching)
        {
            findMatchButton.gameObject.SetActive(!searching);
            cancelButton.gameObject.SetActive(searching);
            findMatchButton.interactable = true;
            cancelButton.interactable = true;
            soloButton.interactable = true;
            timerText.gameObject.SetActive(searching);
            timerText.text = "Searching 0:00";
        }
    }
}
