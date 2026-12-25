using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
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
        bool hopQueued;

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

            dance.SetDancing(!PauseMenu.IsOpen && ballAction.IsPressed());
            if (PauseMenu.IsOpen || dance.IsDancing)
            {
                moveInput = 0f;
                hopQueued = false;
                return;
            }

            moveInput = moveAction.ReadValue<float>();
            if (hopAction.WasPressedThisFrame()) hopQueued = true;
        }

        void FixedUpdate()
        {
            // While dancing, leave the velocity alone so the ball keeps falling or drifting through the air.
            if (!IsSpawned || !IsOwner || dance.IsDancing) return;

            Vector2 velocity = body.linearVelocity;
            float rate = moveInput == 0f ? deceleration : acceleration;
            velocity.x = Mathf.MoveTowards(velocity.x, moveInput * moveSpeed, rate * Time.fixedDeltaTime);
            if (hopQueued && body.IsTouching(groundFilter))
                velocity.y = hopVelocity;
            hopQueued = false;

            body.linearVelocity = velocity;
        }
    }
}
