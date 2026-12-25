using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.SinglePlayer;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using UnityEngine.SceneManagement;
using OpenMatch = Unity.Services.Lobbies.Models.Lobby;

namespace WeBall.Networking
{
    /// <summary>
    /// Owns the network session: signs in to Unity Services, finds a match through the <see cref="MatchQueue"/>,
    /// and starts Netcode over Relay. The player who has waited longest is the host, and the others join them.
    /// Lives on the NetworkManager GameObject, so it persists across scene loads.
    /// </summary>
    [RequireComponent(typeof(NetworkManager), typeof(UnityTransport), typeof(SinglePlayerTransport))]
    public class ConnectionManager : MonoBehaviour
    {
        // Secure WebSockets on every platform: browsers (WebGL/itch.io) can't use UDP, and a web player
        // can only talk to a desktop player if both use the same protocol.
        const string RelayConnectionType = "wss";

        // How often a waiting host looks for an older match, in case two players started searching at the same moment.
        const float QueueCheckSeconds = 5f;

        [Tooltip("Maximum players per session, including the host.")]
        [SerializeField] int maxPlayers = 4;

        [Tooltip("How long to wait for a found match's host to answer before looking for another match.")]
        [SerializeField] float joinTimeout = 10f;

        public static ConnectionManager Instance { get; private set; }

        /// <summary>Why the last session ended, shown by the connect menu. Empty if the player left on purpose.</summary>
        public static string LastDisconnectMessage { get; private set; } = "";

        /// <summary>Raised when the connection to a found match is lost while still on the connect screen.</summary>
        public event Action<string> ConnectionFailed;

        public int MaxPlayers => maxPlayers;
        public int PlayerCount => networkManager.IsListening ? networkManager.ConnectedClientsIds.Count : 0;

        /// <summary>Looking for a match (false again once connected to someone, cancelled or failed).</summary>
        public bool IsSearching { get; private set; }

        readonly MatchQueue queue = new();
        NetworkManager networkManager;
        CancellationTokenSource search;
        Task lastSearch = Task.CompletedTask;
        bool leavingOnPurpose;
        bool quitting;

        void Awake()
        {
            Instance = this;
            networkManager = GetComponent<NetworkManager>();
            GetComponent<UnityTransport>().UseWebSockets = true;
            // Don't make everyone wait long for a player whose game is paused (e.g. a background browser tab);
            // PlayerSpawner still gives them a ball whenever they finish loading.
            networkManager.NetworkConfig.LoadSceneTimeOut = 15;
            networkManager.OnClientStopped += HandleClientStopped;
            Application.quitting += () => quitting = true;
        }

        void Update() => queue.Tick();

        void OnDestroy()
        {
            search?.Cancel();
            _ = queue.LeaveAsync();
            if (Instance == this) Instance = null;
            if (networkManager != null) networkManager.OnClientStopped -= HandleClientStopped;
        }

        /// <summary>
        /// Joins the longest-waiting match, or waits as the host of a new one until someone joins.
        /// Returns true once connected to another player, false if cancelled, and throws if it fails.
        /// </summary>
        public Task<bool> FindMatchAsync()
        {
            // After an earlier match, the old NetworkManager clears the singleton when it's destroyed,
            // which can happen after this one has loaded.
            if (NetworkManager.Singleton != networkManager) networkManager.SetSingleton();

            CancelSearch();
            search = new CancellationTokenSource();
            IsSearching = true;

            Task<bool> task = SearchAsync(lastSearch, search.Token);
            lastSearch = task;
            return task;
        }

        /// <summary>Stops searching. The search cleans up after itself in the background.</summary>
        public void CancelSearch()
        {
            search?.Cancel();
            search = null;
            IsSearching = false;
        }

        /// <summary>
        /// Testing shortcut: goes straight into the Game scene alone and offline, skipping matchmaking, the lobby
        /// and saving. Nobody else can join. Throws if it fails.
        /// </summary>
        public async Task StartSoloAsync()
        {
            CancelSearch();
            // Let a search that was just cancelled finish shutting down. Its caller already handled any error.
            try { await lastSearch; }
            catch { }
            if (this == null) return;

            if (NetworkManager.Singleton != networkManager) networkManager.SetSingleton();
            // Unlike UnityTransport without Relay, this one can host in a browser too.
            // It never needs switching back, because leaving the game replaces this whole object.
            networkManager.NetworkConfig.NetworkTransport = GetComponent<SinglePlayerTransport>();
            if (!networkManager.StartHost())
            {
                networkManager.NetworkConfig.NetworkTransport = GetComponent<UnityTransport>();
                throw new Exception("Netcode failed to start the host.");
            }
            networkManager.SceneManager.LoadScene(SceneNames.Game, LoadSceneMode.Single);
        }

        async Task<bool> SearchAsync(Task previousSearch, CancellationToken cancel)
        {
            // Let a search that was just cancelled finish shutting down first. Its caller already handled any error.
            try { await previousSearch; }
            catch { }

            try
            {
                cancel.ThrowIfCancellationRequested();
                await EnsureSignedInAsync();

                var unreachable = new HashSet<string>();
                bool matched = false;
                while (!matched)
                {
                    cancel.ThrowIfCancellationRequested();
                    OpenMatch match = await queue.FindOldestAsync(unreachable);
                    cancel.ThrowIfCancellationRequested();

                    if (match == null)
                    {
                        matched = await HostUntilMatchedAsync(unreachable, cancel);
                    }
                    else
                    {
                        matched = await TryJoinAsync(match, cancel);
                        if (!matched) unreachable.Add(match.Id);
                    }
                }

                IsSearching = false;
                // Clients are synced to whatever scene the host is in, now and when they connect later.
                if (networkManager.IsServer)
                    networkManager.SceneManager.LoadScene(SceneNames.Lobby, LoadSceneMode.Single);
                return true;
            }
            catch (Exception)
            {
                await StopSessionAsync();
                if (cancel.IsCancellationRequested) return false;
                IsSearching = false;
                throw;
            }
        }

        /// <summary>Returns false if the match can't be joined (it filled up, or its host is gone).</summary>
        async Task<bool> TryJoinAsync(OpenMatch match, CancellationToken cancel)
        {
            try
            {
                string relayJoinCode = await queue.JoinAsync(match);
                cancel.ThrowIfCancellationRequested();
                JoinAllocation allocation = await RelayService.Instance.JoinAllocationAsync(relayJoinCode);
                cancel.ThrowIfCancellationRequested();

                GetComponent<UnityTransport>().SetRelayServerData(allocation.ToRelayServerData(RelayConnectionType));
                if (!networkManager.StartClient())
                    throw new Exception("Netcode failed to start the client.");

                float giveUpAt = Time.realtimeSinceStartup + joinTimeout;
                while (networkManager.IsListening && !networkManager.IsConnectedClient && Time.realtimeSinceStartup < giveUpAt)
                {
                    await Awaitable.NextFrameAsync();
                    cancel.ThrowIfCancellationRequested();
                }

                if (networkManager.IsConnectedClient)
                {
                    _ = queue.LinkToRelayAsync(allocation.AllocationId.ToString());
                    return true;
                }
                Debug.LogWarning($"[ConnectionManager] Match {match.Id} didn't answer, looking for another.");
            }
            catch (Exception e) when (e is LobbyServiceException or RelayServiceException)
            {
                Debug.LogWarning($"[ConnectionManager] Could not join match {match.Id}, looking for another: {e.Message}");
            }

            await StopSessionAsync();
            return false;
        }

        /// <summary>Returns false if an older match turned up, which should be joined instead.</summary>
        async Task<bool> HostUntilMatchedAsync(ICollection<string> unreachable, CancellationToken cancel)
        {
            // The host takes one slot, so Relay only needs room for the other players.
            Allocation allocation = await RelayService.Instance.CreateAllocationAsync(maxPlayers - 1);
            string relayJoinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
            cancel.ThrowIfCancellationRequested();

            GetComponent<UnityTransport>().SetRelayServerData(allocation.ToRelayServerData(RelayConnectionType));
            if (!networkManager.StartHost())
                throw new Exception("Netcode failed to start the host.");
            await queue.PostAsync(relayJoinCode, maxPlayers);

            float nextCheck = Time.realtimeSinceStartup + QueueCheckSeconds;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                if (!networkManager.IsListening) throw new Exception("Lost connection to the server.");
                if (PlayerCount > 1) return true;

                if (Time.realtimeSinceStartup >= nextCheck)
                {
                    nextCheck = Time.realtimeSinceStartup + QueueCheckSeconds;
                    if (await OlderMatchExistsAsync(unreachable) && PlayerCount == 1)
                    {
                        await StopSessionAsync();
                        return false;
                    }
                }
                else
                {
                    await Awaitable.NextFrameAsync();
                }
            }
        }

        async Task<bool> OlderMatchExistsAsync(ICollection<string> unreachable)
        {
            try
            {
                return await queue.FindOldestAsync(unreachable) != null;
            }
            catch (LobbyServiceException e)
            {
                // A hiccup shouldn't end the wait: others can still find this match.
                Debug.LogWarning($"[ConnectionManager] Could not check the queue: {e.Message}");
                return false;
            }
        }

        /// <summary>Leaves the queue and shuts Netcode down, ready to start again.</summary>
        async Task StopSessionAsync()
        {
            // The whole object goes away when the game closes or play mode stops.
            if (this == null) return;

            Task leaving = queue.LeaveAsync();
            if (networkManager.IsListening) networkManager.Shutdown();
            while (networkManager != null && (networkManager.IsListening || networkManager.ShutdownInProgress))
                await Awaitable.NextFrameAsync();
            await leaving;
        }

        /// <summary>Leaves the session. If this is the host, every client is disconnected too.</summary>
        public void Leave()
        {
            if (leavingOnPurpose) return;
            leavingOnPurpose = true;
            _ = queue.LeaveAsync();

            if (!networkManager.IsServer)
            {
                networkManager.Shutdown();
                return;
            }

            // Tell clients why they're being dropped, then give the message a moment to send before shutting down.
            foreach (ulong clientId in networkManager.ConnectedClientsIds.ToArray())
            {
                if (clientId != NetworkManager.ServerClientId)
                    networkManager.DisconnectClient(clientId, "The host ended the game.");
            }
            StartCoroutine(ShutdownAfterDelay());
        }

        IEnumerator ShutdownAfterDelay()
        {
            yield return new WaitForSecondsRealtime(0.25f);
            networkManager.Shutdown();
        }

        static async Task EnsureSignedInAsync()
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                var options = new InitializationOptions();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                // Give each running copy its own anonymous player so several copies can play together
                // on one machine (e.g. Multiplayer Play Mode virtual players share the same saved login otherwise).
                options.SetProfile("dev_" + Guid.NewGuid().ToString("N").Substring(0, 8));
#endif
                await UnityServices.InitializeAsync(options);
            }

            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        void HandleClientStopped(bool wasHost)
        {
            // A search handles its own shutdowns (cancelling, or moving on to another match).
            if (quitting || IsSearching || (search == null && SceneManager.GetActiveScene().name == SceneNames.Connect)) return;

            _ = queue.LeaveAsync();
            string reason = networkManager.DisconnectReason;
            if (leavingOnPurpose)
                reason = "";
            else if (string.IsNullOrEmpty(reason) || reason.StartsWith("[Disconnect Event]"))
                // Netcode fills in a technical description when the host didn't send a reason.
                reason = wasHost ? "Lost connection to the server." : "Lost connection to the host.";
            leavingOnPurpose = false;

            if (SceneManager.GetActiveScene().name == SceneNames.Connect)
            {
                // Never made it out of the connect screen, so just report the failure.
                ConnectionFailed?.Invoke(string.IsNullOrEmpty(reason) ? "Lost connection to the match." : reason);
                return;
            }

            // The Connect scene has its own NetworkManager, so throw this one away and start fresh.
            LastDisconnectMessage = reason;
            Destroy(gameObject);
            SceneManager.LoadScene(SceneNames.Connect);
        }
    }
}
