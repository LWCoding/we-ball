using UnityEngine;

namespace WeBall.Gameplay
{
    /// <summary>
    /// Smoothly follows the local player's ball, without showing anything outside the level.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CameraFollow : MonoBehaviour
    {
        [SerializeField] Vector2 offset = new(0f, 0.55f);
        [Tooltip("How much of the ball's height the camera follows. Low values make it rise only slightly with each hop. " +
                 "Use 1 in tall levels, or the ball can leave the screen.")]
        [SerializeField, Range(0f, 1f)] float verticalFollow = 0.35f;
        [SerializeField] float smoothTime = 0.1f;
        [Tooltip("The area this level's camera can show, in world units. Select the camera to see it in the Scene view. " +
                 "Leave half a screen of solid wall past each end of the level, or the camera stops following near the ends.")]
        [SerializeField] Rect bounds = new(-35f, -6.5f, 70f, 14f);

        Camera view;
        Transform target;
        Vector3 velocity;

        void Awake() => view = GetComponent<Camera>();

        public void SetTarget(Transform newTarget)
        {
            target = newTarget;
            velocity = Vector3.zero;
            transform.position = GoalPosition();
        }

        void LateUpdate()
        {
            if (target != null)
                transform.position = Vector3.SmoothDamp(transform.position, GoalPosition(), ref velocity, smoothTime);
        }

        Vector3 GoalPosition()
        {
            float halfHeight = view.orthographicSize;
            float halfWidth = halfHeight * view.aspect;
            return new Vector3(
                KeepInside(target.position.x + offset.x, bounds.xMin + halfWidth, bounds.xMax - halfWidth),
                KeepInside(target.position.y * verticalFollow + offset.y, bounds.yMin + halfHeight, bounds.yMax - halfHeight),
                transform.position.z);
        }

        // Centers the view if it's bigger than the bounds (e.g. on a very wide screen).
        static float KeepInside(float value, float min, float max) =>
            min > max ? (min + max) / 2f : Mathf.Clamp(value, min, max);

        void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireCube(bounds.center, bounds.size);
        }
    }
}
