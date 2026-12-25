using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;
using OpenMatch = Unity.Services.Lobbies.Models.Lobby;

namespace WeBall.Networking
{
    /// <summary>
    /// The matchmaking queue, built on Unity's Lobby service: a player with nobody to join posts a match that
    /// carries its Relay join code, and later players join the one that has waited longest (first come, first served).
    /// Only copies with the same <see cref="Version"/> see each other.
    /// </summary>
    public class MatchQueue
    {
        /// <summary>Bump this whenever a change stops older builds from playing with newer ones.</summary>
        const int NetworkVersion = 2;

        const string VersionKey = "version";
        const string RelayCodeKey = "relayCode";

        // The service hides a match that hasn't been refreshed for 30 seconds, so a crashed host drops out by itself.
        const float HeartbeatSeconds = 12f;

        const int RateLimitRetries = 3;
        const float RateLimitDelay = 2f;

        static string Version => $"{Application.version}-{NetworkVersion}";
        static string PlayerId => AuthenticationService.Instance.PlayerId;

        OpenMatch current;
        float nextHeartbeat;

        bool IsOwner => current != null && current.HostId == PlayerId;

        /// <summary>
        /// The longest-waiting match with a free spot, or null. While this player has a match of their own posted,
        /// only older matches count, so two players who posted at the same moment agree on who joins whom.
        /// </summary>
        public async Task<OpenMatch> FindOldestAsync(ICollection<string> ignoredIds)
        {
            var options = new QueryLobbiesOptions
            {
                Count = 25,
                Filters = new List<QueryFilter>
                {
                    new(QueryFilter.FieldOptions.S1, Version, QueryFilter.OpOptions.EQ),
                    new(QueryFilter.FieldOptions.AvailableSlots, "0", QueryFilter.OpOptions.GT),
                },
                Order = new List<QueryOrder> { new(true, QueryOrder.FieldOptions.Created) },
            };

            QueryResponse response = await WithRetry(() => LobbyService.Instance.QueryLobbiesAsync(options));
            return response.Results.FirstOrDefault(match =>
                match.HostId != PlayerId && !ignoredIds.Contains(match.Id) && (current == null || IsOlder(match, current)));
        }

        /// <summary>Posts a match for others to find.</summary>
        public async Task PostAsync(string relayJoinCode, int maxPlayers)
        {
            var options = new CreateLobbyOptions
            {
                Data = new Dictionary<string, DataObject>
                {
                    [VersionKey] = new(DataObject.VisibilityOptions.Public, Version, DataObject.IndexOptions.S1),
                    [RelayCodeKey] = new(DataObject.VisibilityOptions.Member, relayJoinCode),
                },
            };
            current = await WithRetry(() => LobbyService.Instance.CreateLobbyAsync("We Ball", maxPlayers, options));
            nextHeartbeat = Time.realtimeSinceStartup + HeartbeatSeconds;
        }

        /// <summary>Takes a spot in a match and returns its Relay join code.</summary>
        public async Task<string> JoinAsync(OpenMatch match)
        {
            current = await WithRetry(() => LobbyService.Instance.JoinLobbyByIdAsync(match.Id));
            return current.Data[RelayCodeKey].Value;
        }

        /// <summary>Ties this player's spot to their Relay connection, so the service frees it if they drop.</summary>
        public async Task LinkToRelayAsync(string allocationId)
        {
            try
            {
                await LobbyService.Instance.UpdatePlayerAsync(current.Id, PlayerId,
                    new UpdatePlayerOptions { AllocationId = allocationId });
            }
            catch (LobbyServiceException e)
            {
                Debug.LogWarning($"[MatchQueue] Could not link to Relay: {e.Message}");
            }
        }

        /// <summary>Call every frame: keeps this player's own match visible while it's open.</summary>
        public async void Tick()
        {
            if (!IsOwner || Time.realtimeSinceStartup < nextHeartbeat) return;
            nextHeartbeat = Time.realtimeSinceStartup + HeartbeatSeconds;

            try
            {
                await LobbyService.Instance.SendHeartbeatPingAsync(current.Id);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[MatchQueue] Heartbeat failed: {e.Message}");
            }
        }

        /// <summary>Takes down this player's match, or gives up their spot in someone else's.</summary>
        public async Task LeaveAsync()
        {
            if (current == null) return;
            bool wasOwner = IsOwner;
            string id = current.Id;
            current = null;

            try
            {
                if (wasOwner) await LobbyService.Instance.DeleteLobbyAsync(id);
                else await LobbyService.Instance.RemovePlayerAsync(id, PlayerId);
            }
            catch (LobbyServiceException e) when (e.Reason is LobbyExceptionReason.LobbyNotFound or LobbyExceptionReason.PlayerNotFound)
            {
                // The host already took the match down.
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[MatchQueue] Could not leave the match cleanly: {e.Message}");
            }
        }

        static bool IsOlder(OpenMatch a, OpenMatch b) =>
            a.Created != b.Created ? a.Created < b.Created : string.CompareOrdinal(a.Id, b.Id) < 0;

        // The service only allows a couple of requests every few seconds, which quick cancel-and-retry can exceed.
        static async Task<T> WithRetry<T>(Func<Task<T>> request)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    return await request();
                }
                catch (LobbyServiceException e) when (e.Reason == LobbyExceptionReason.RateLimited && attempt < RateLimitRetries)
                {
                    // Not Task.Delay, which never finishes in WebGL.
                    float resumeAt = Time.realtimeSinceStartup + RateLimitDelay;
                    while (Time.realtimeSinceStartup < resumeAt) await Awaitable.NextFrameAsync();
                }
            }
        }
    }
}
