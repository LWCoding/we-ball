using Unity.Netcode;
using UnityEngine;
using WeBall.Gameplay;

namespace WeBall.Levels
{
    /// <summary>
    /// The end of a level. Its bar fills up while every player in the match is dancing on top of it at the same time,
    /// and goes back down at the same speed as soon as anyone isn't. The server decides, and everyone sees the synced bar.
    /// </summary>
    public class GoalPlatform : NetworkBehaviour
    {
        [Tooltip("A trigger just above the platform. A ball whose center is inside counts as standing on it.")]
        [SerializeField] Collider2D standingZone;
        [Tooltip("Stretched from the platform's left edge to its right edge as the bar fills.")]
        [SerializeField] Transform fill;
        [Tooltip("How long everyone has to dance together to fill the bar. It takes just as long to empty.")]
        [SerializeField] float secondsToFill = 3f;

        readonly NetworkVariable<float> progress = new();

        /// <summary>The current level is cleared, so every ball keeps dancing until the next one starts.</summary>
        public static bool IsLevelCleared { get; private set; }

        /// <summary>From 0 to 1.</summary>
        public float Progress => progress.Value;
        public bool IsCleared => progress.Value >= 1f;

        void Update()
        {
            if (!IsSpawned) return;

            if (IsServer && !IsCleared)
                progress.Value = Mathf.MoveTowards(progress.Value, EveryoneIsDancingHere() ? 1f : 0f, Time.deltaTime / secondsToFill);

            IsLevelCleared = IsCleared;

            // The fill is a child of the platform, so its full size is a scale of 1.
            fill.localScale = new Vector3(progress.Value, 1f, 1f);
            fill.localPosition = new Vector3((progress.Value - 1f) / 2f, 0f, 0f);
        }

        public override void OnDestroy()
        {
            IsLevelCleared = false;
            base.OnDestroy();
        }

        bool EveryoneIsDancingHere()
        {
            foreach (NetworkClient client in NetworkManager.ConnectedClientsList)
            {
                // Someone who is still loading has no ball yet, and has to be waited for.
                if (client.PlayerObject == null || !client.PlayerObject.TryGetComponent(out BallDance dance)) return false;
                if (!dance.IsDancing || !standingZone.OverlapPoint(dance.transform.position)) return false;
            }
            return NetworkManager.ConnectedClientsList.Count > 0;
        }
    }
}
