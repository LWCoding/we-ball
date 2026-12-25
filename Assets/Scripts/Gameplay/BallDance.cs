using Unity.Netcode;
using UnityEngine;

namespace WeBall.Gameplay
{
    /// <summary>
    /// "Balling": the ball puts on sunglasses and dances in place, swaying, squashing and stretching to a beat.
    /// Only the Body child moves, which holds both the sprite and the colliders, so the dance pushes on the world
    /// while the ball itself keeps falling or drifting with whatever velocity it had.
    /// The owner syncs only whether it's dancing, and every copy animates it locally.
    /// </summary>
    [RequireComponent(typeof(Rigidbody2D))]
    public class BallDance : NetworkBehaviour
    {
        [SerializeField] Transform body;
        [SerializeField] SpriteRenderer sunglasses;
        [Tooltip("Used while rolling normally.")]
        [SerializeField] CircleCollider2D roundCollider;
        [Tooltip("Used while dancing, because a circle collider can't squash.")]
        [SerializeField] CapsuleCollider2D squashCollider;

        [Header("Moves")]
        [SerializeField] float beatsPerSecond = 2f;
        [SerializeField] float swayDistance = 0.15f;
        [SerializeField] float tiltAngle = 8f;
        [Tooltip("How much taller and shorter the ball gets, as a fraction of its size.")]
        [SerializeField] float squashAmount = 0.08f;
        [Tooltip("Seconds to ease in and out of the dance.")]
        [SerializeField] float blendTime = 0.15f;

        readonly NetworkVariable<bool> dancing = new(writePerm: NetworkVariableWritePermission.Owner);

        Rigidbody2D rigidBody;
        float radius;
        float blend;
        float danceTime;

        public bool IsDancing => dancing.Value;

        void Awake()
        {
            rigidBody = GetComponent<Rigidbody2D>();
            // Keep the balance point in the middle of the ball while the colliders sway around it.
            rigidBody.centerOfMass = Vector2.zero;
            radius = roundCollider.radius;
            ApplyPose();
        }

        /// <summary>Owner only.</summary>
        public void SetDancing(bool value)
        {
            if (dancing.Value == value) return;
            dancing.Value = value;
            // Otherwise the ball would roll away from its own swaying.
            rigidBody.freezeRotation = value;
        }

        void Update()
        {
            if (!IsSpawned || (!IsDancing && blend <= 0f)) return;

            blend = Mathf.MoveTowards(blend, IsDancing ? 1f : 0f, Time.deltaTime / blendTime);
            danceTime = blend > 0f ? danceTime + Time.deltaTime : 0f;
            ApplyPose();
        }

        void ApplyPose()
        {
            // One full sway takes two beats: squash at each side, stretch while passing the middle.
            float sway = danceTime * beatsPerSecond * Mathf.PI;
            float side = Mathf.Sin(sway) * blend;
            float height = 1f + squashAmount * Mathf.Cos(2f * sway) * blend;
            float width = 1f / height;

            // Moving down by the lost height keeps the bottom of the ball on the ground.
            var offset = new Vector3(side * swayDistance, (height - 1f) * radius, 0f);

            // The ball may have rolled to any angle, so turn the body upright for the dance.
            float rolledAngle = Mathf.DeltaAngle(0f, transform.eulerAngles.z);
            body.localPosition = Quaternion.Inverse(transform.rotation) * offset;
            body.localRotation = Quaternion.Euler(0f, 0f, -rolledAngle * blend - side * tiltAngle);
            body.localScale = new Vector3(width, height, 1f);

            bool active = blend > 0f;
            // A capsule's round ends have to be on its longer axis.
            squashCollider.direction = height >= width ? CapsuleDirection2D.Vertical : CapsuleDirection2D.Horizontal;
            squashCollider.enabled = active;
            roundCollider.enabled = !active;

            sunglasses.enabled = active;
            Color color = sunglasses.color;
            color.a = blend;
            sunglasses.color = color;
        }
    }
}
