using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using WeBall.Levels;
using WeBall.UI;

namespace WeBall.Gameplay
{
    /// <summary>
    /// A player's ball. The owning player reads input and simulates it locally
    /// (owner-authoritative NetworkTransform), and everyone else sees the synced result.
    /// </summary>
    [RequireComponent(typeof(Rigidbody2D), typeof(BallDance))]
    public class BallController : NetworkBehaviour
    {
        [SerializeField] SpriteRenderer ballSprite;
        [SerializeField] float moveSpeed = 7f;
        [SerializeField] float acceleration = 40f;
        [Tooltip("How quickly the ball slows down with no input. Lower means it coasts further.")]
        [SerializeField] float deceleration = 14f;
        [Tooltip("Hop height is this squared, divided by twice the gravity (9.81 x the Rigidbody's Gravity Scale).")]
        [SerializeField] float hopVelocity = 7.83f;
        [Tooltip("A hop pressed this many seconds before landing still happens, right on landing.")]
        [SerializeField] float hopBufferTime = 0.15f;
        [Tooltip("The ball can still hop this many seconds after leaving the ground. Covers its little bounce on landing.")]
        [SerializeField] float groundedGraceTime = 0.2f;
        [SerializeField] Color[] playerColors =
        {
            new(0.95f, 0.35f, 0.3f), new(0.3f, 0.6f, 0.95f), new(0.35f, 0.8f, 0.4f), new(0.95f, 0.8f, 0.25f),
        };

        Rigidbody2D body;
        BallDance dance;
        ContactFilter2D groundFilter;
        InputAction moveAction;
        InputAction hopAction;
        InputAction ballAction;
        float moveInput;
        float hopPressedAt = float.NegativeInfinity;
        float groundedAt = float.NegativeInfinity;
        float hoppedAt = float.NegativeInfinity;

        void Awake()
        {
            body = GetComponent<Rigidbody2D>();
            dance = GetComponent<BallDance>();

            // "Grounded" means touching something below us (ground, platforms, or another ball).
            groundFilter = new ContactFilter2D();
            groundFilter.SetNormalAngle(45f, 135f);
        }

        public override void OnNetworkSpawn()
        {
            name = $"Player {OwnerClientId}";
            ballSprite.color = playerColors[(int)(OwnerClientId % (ulong)playerColors.Length)];

            if (!IsOwner) return;

            moveAction = new InputAction("Move", InputActionType.Value);
            moveAction.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/a").With("Positive", "<Keyboard>/d");
            moveAction.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/leftArrow").With("Positive", "<Keyboard>/rightArrow");
            moveAction.AddBinding("<Gamepad>/leftStick/x");

            hopAction = new InputAction("Hop", InputActionType.Button);
            hopAction.AddBinding("<Keyboard>/space");
            hopAction.AddBinding("<Keyboard>/w");
            hopAction.AddBinding("<Keyboard>/upArrow");
            hopAction.AddBinding("<Gamepad>/buttonSouth");

            ballAction = new InputAction("Ball", InputActionType.Button);
            ballAction.AddBinding("<Keyboard>/b");
            ballAction.AddBinding("<Gamepad>/buttonEast");

            moveAction.Enable();
            hopAction.Enable();
            ballAction.Enable();

            if (Camera.main != null && Camera.main.TryGetComponent(out CameraFollow follow))
                follow.SetTarget(transform);
        }

        public override void OnNetworkDespawn()
        {
            moveAction?.Dispose();
            hopAction?.Dispose();
            ballAction?.Dispose();
        }

        void Update()
        {
            if (!IsSpawned || !IsOwner) return;

            // Once the level is cleared, the ball keeps dancing by itself and ignores all input.
            dance.SetDancing(GoalPlatform.IsLevelCleared || (!PauseMenu.IsOpen && ballAction.IsPressed()));
            if (PauseMenu.IsOpen || dance.IsDancing)
            {
                moveInput = 0f;
                hopPressedAt = float.NegativeInfinity;
                return;
            }

            moveInput = moveAction.ReadValue<float>();
            if (hopAction.WasPressedThisFrame()) hopPressedAt = Time.time;
        }

        void FixedUpdate()
        {
            // While dancing, leave the velocity alone so the ball keeps falling or drifting through the air.
            if (!IsSpawned || !IsOwner || dance.IsDancing) return;

            Vector2 velocity = body.linearVelocity;
            float rate = moveInput == 0f ? deceleration : acceleration;
            velocity.x = Mathf.MoveTowards(velocity.x, moveInput * moveSpeed, rate * Time.fixedDeltaTime);

            // Ignore the ground for a moment after hopping, so one landing can't give two hops.
            if (body.IsTouching(groundFilter) && Time.time - hoppedAt > 0.1f)
                groundedAt = Time.time;
            if (Time.time - hopPressedAt <= hopBufferTime && Time.time - groundedAt <= groundedGraceTime)
            {
                velocity.y = hopVelocity;
                hoppedAt = Time.time;
                hopPressedAt = groundedAt = float.NegativeInfinity;
            }

            body.linearVelocity = velocity;
        }
    }
}
