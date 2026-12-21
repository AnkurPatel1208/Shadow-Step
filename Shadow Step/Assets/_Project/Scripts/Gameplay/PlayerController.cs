using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// 2D platformer character controller for Shadow Step.
    /// Uses Dynamic Rigidbody2D (no rotation) + CapsuleCollider2D with:
    /// - Keyboard controls (A/D or Left/Right, W/Up/Space, R to respawn) via New Input System
    /// - Public UI button hooks (for mobile touch controls)
    /// - Ground check with coyote time and jump buffering
    /// - Small step-up helper (~7-12 px) for smooth traversal over shadow slopes & edges
    /// - Fall-out-of-bounds and trapped-in-shadow/block respawn detection
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D))]
    [RequireComponent(typeof(CapsuleCollider2D))]
    public class PlayerController : MonoBehaviour
    {
        [Header("Movement")]
        [SerializeField, Min(0.5f)] private float moveSpeed = 4.6f;
        [SerializeField, Min(1f)] private float groundAcceleration = 48f;
        [SerializeField, Min(1f)] private float groundDeceleration = 55f;
        [SerializeField, Min(1f)] private float airAcceleration = 28f;
        [SerializeField, Min(1f)] private float airDeceleration = 18f;

        [Header("Jumping")]
        [SerializeField, Min(1f)] private float jumpVelocity = 9.2f;
        [SerializeField, Range(0.1f, 1f)] private float jumpCutMultiplier = 0.5f;
        [SerializeField, Min(0f)] private float coyoteTime = 0.1f;
        [SerializeField, Min(0f)] private float jumpBufferTime = 0.12f;
        [SerializeField, Min(0.5f)] private float maxFallSpeed = 16f;

        [Header("Ground Check & Slopes")]
        [Tooltip("Solid layers the character can stand and walk on (Block, Shadow, Default).")]
        [SerializeField] private LayerMask groundLayerMask;

        [SerializeField, Min(0.01f)] private float groundCheckDistance = 0.04f;
        [Tooltip("Minimum normal.y to count as walkable ground (0.45 ≈ up to ~63° slope).")]
        [SerializeField, Range(0.1f, 0.95f)] private float minGroundNormalY = 0.45f;

        [Header("Step-Up Helper (~7 px default at 1080x1920, ortho 8)")]
        [Tooltip("Maximum lip/crease height the character automatically steps up onto (world units).")]
        [SerializeField, Min(0.01f)] private float maxStepHeight = 0.12f;
        [SerializeField, Min(0.01f)] private float stepCheckForward = 0.08f;

        [Header("Respawn & Trap Detection")]
        [Tooltip("Y position below which the character respawns.")]
        [SerializeField] private float fallRespawnY = -9.2f;

        [Tooltip("Layers that trap/crush the character if its core becomes buried inside.")]
        [SerializeField] private LayerMask trapLayerMask;

        [SerializeField, Min(0.02f)] private float trapCheckRadius = 0.13f;
        [Tooltip("Brief grace delay so grazing a moving shadow edge does not cause unfair respawns.")]
        [SerializeField, Min(0f)] private float trapGraceDuration = 0.14f;
        [SerializeField, Min(0f)] private float respawnDelay = 0.18f;
        [SerializeField, Min(0f)] private float respawnGracePeriod = 0.25f;

        [Header("Visual Polish")]
        [Tooltip("Child transform flipped when changing direction and squashed/stretched on jump/land.")]
        [SerializeField] private Transform visualsTransform;
        [SerializeField] private SpriteRenderer bodyRenderer;
        [SerializeField] private float squashLerpSpeed = 16f;

        // Public read-only state & events
        public bool IsGrounded { get; private set; }
        public bool IsRespawning => _respawnTimer > 0f;
        public string LastRespawnReason { get; private set; } = "manual";
        public bool FacingRight { get; private set; } = true;
        public Vector2 SpawnPosition => _spawnPosition;

        /// <summary>Raised immediately when the player dies/respawns (for camera shake & SFX).</summary>
        public event Action Respawned;

        /// <summary>Raised on jump launch and landing (for soft quiet SFX).</summary>
        public event Action Jumped;
        public event Action Landed;

        private Rigidbody2D _rb;
        private CapsuleCollider2D _capsule;
        private ContactFilter2D _groundFilter;
        private ContactFilter2D _trapFilter;

        private readonly RaycastHit2D[] _castBuffer = new RaycastHit2D[8];
        private readonly Collider2D[] _overlapBuffer = new Collider2D[8];

        private float _baseGravityScale;
        private Vector2 _spawnPosition;
        private Vector2 _groundNormal = Vector2.up;
        private float _groundGap = float.MaxValue;

        // Input state (keyboard + mobile UI combined)
        private bool _uiLeftHeld;
        private bool _uiRightHeld;
        private float _moveInput;
        private bool _jumpCutRequested;
        private bool _canControl = true;

        // Timers
        private float _coyoteTimer;
        private float _jumpBufferTimer;
        private float _trapTimer;
        private float _respawnTimer;
        private float _invulnerableTimer;
        private bool _wasGrounded;

        // Visual squash/stretch
        private Vector3 _baseVisualScale = Vector3.one;
        private Vector3 _targetVisualScale = Vector3.one;
        private Color _baseBodyColor = Color.white;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody2D>();
            _capsule = GetComponent<CapsuleCollider2D>();

            _rb.bodyType = RigidbodyType2D.Dynamic;
            _rb.freezeRotation = true;
            _rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            _rb.interpolation = RigidbodyInterpolation2D.Interpolate;
            _baseGravityScale = _rb.gravityScale;

            _spawnPosition = _rb.position;

            if (visualsTransform != null)
            {
                _baseVisualScale = visualsTransform.localScale;
                _targetVisualScale = _baseVisualScale;
            }

            if (bodyRenderer != null)
            {
                _baseBodyColor = bodyRenderer.color;
            }

            RebuildFilters();
        }

        private void OnValidate()
        {
            RebuildFilters();
        }

        private void RebuildFilters()
        {
            _groundFilter = new ContactFilter2D
            {
                useLayerMask = true,
                layerMask = groundLayerMask,
                useTriggers = false
            };

            _trapFilter = new ContactFilter2D
            {
                useLayerMask = true,
                layerMask = trapLayerMask,
                useTriggers = false
            };
        }

        // ---------- Public API (for LevelManager, GameManager & Mobile UI Buttons) ----------

        public void SetControlEnabled(bool enabled)
        {
            _canControl = enabled;
            if (!enabled)
            {
                _uiLeftHeld = false;
                _uiRightHeld = false;
                _moveInput = 0f;
                _jumpBufferTimer = 0f;
            }
        }

        public void SetFallRespawnY(float y)
        {
            fallRespawnY = y;
        }

        public void SetSpawnPosition(Vector2 worldPos)
        {
            _spawnPosition = worldPos;
        }

        public void RespawnImmediate(Vector2 worldPos)
        {
            _spawnPosition = worldPos;
            CompleteRespawn();
        }

        public void TriggerRespawn()
        {
            TriggerRespawn("manual");
        }

        public void TriggerRespawn(string reason)
        {
            if (_respawnTimer > 0f)
            {
                return;
            }

            LastRespawnReason = reason;
            _respawnTimer = Mathf.Max(0.01f, respawnDelay);
            _rb.linearVelocity = Vector2.zero;
            _rb.gravityScale = 0f;
            _trapTimer = 0f;
            _jumpBufferTimer = 0f;

            Respawned?.Invoke();
        }

        public void SetMoveLeftHeld(bool held) => _uiLeftHeld = held;
        public void SetMoveRightHeld(bool held) => _uiRightHeld = held;

        public void PressJump()
        {
            if (_canControl && _respawnTimer <= 0f)
            {
                _jumpBufferTimer = jumpBufferTime;
            }
        }

        public void ReleaseJump()
        {
            if (_rb != null && _rb.linearVelocity.y > 0f)
            {
                _jumpCutRequested = true;
            }
        }

        // ---------- Update Loop ----------

        private void Update()
        {
            if (_respawnTimer > 0f)
            {
                _respawnTimer -= Time.deltaTime;
                UpdateRespawnVisual();
                if (_respawnTimer <= 0f)
                {
                    CompleteRespawn();
                }
                return;
            }

            if (_invulnerableTimer > 0f)
            {
                _invulnerableTimer -= Time.deltaTime;
                UpdateInvulnerableVisual();
            }
            else if (bodyRenderer != null && bodyRenderer.color != _baseBodyColor)
            {
                bodyRenderer.color = _baseBodyColor;
            }

            ReadInput();
            UpdateVisuals();
        }

        private void ReadInput()
        {
            if (!_canControl)
            {
                _moveInput = 0f;
                return;
            }

            bool keyLeft = false;
            bool keyRight = false;
            bool jumpPressed = false;
            bool jumpReleased = false;
            bool respawnPressed = false;

            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                keyLeft = kb.aKey.isPressed || kb.leftArrowKey.isPressed;
                keyRight = kb.dKey.isPressed || kb.rightArrowKey.isPressed;
                jumpPressed = kb.spaceKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame || kb.upArrowKey.wasPressedThisFrame;
                jumpReleased = kb.spaceKey.wasReleasedThisFrame || kb.wKey.wasReleasedThisFrame || kb.upArrowKey.wasReleasedThisFrame;
                respawnPressed = kb.rKey.wasPressedThisFrame;
            }

            if (respawnPressed)
            {
                TriggerRespawn();
                return;
            }

            float dir = 0f;
            if (keyLeft || _uiLeftHeld) dir -= 1f;
            if (keyRight || _uiRightHeld) dir += 1f;
            _moveInput = dir;

            if (jumpPressed)
            {
                _jumpBufferTimer = jumpBufferTime;
            }

            if (jumpReleased && _rb.linearVelocity.y > 0f)
            {
                _jumpCutRequested = true;
            }

            // Update timers
            if (_jumpBufferTimer > 0f)
            {
                _jumpBufferTimer -= Time.deltaTime;
            }
        }

        private void FixedUpdate()
        {
            if (_respawnTimer > 0f)
            {
                return;
            }

            CheckGround();
            CheckRespawnConditions();
            if (_respawnTimer > 0f)
            {
                return;
            }

            // Coyote timer update
            if (IsGrounded)
            {
                _coyoteTimer = coyoteTime;
            }
            else if (_coyoteTimer > 0f)
            {
                _coyoteTimer -= Time.fixedDeltaTime;
            }

            // Land squash
            if (!_wasGrounded && IsGrounded)
            {
                ApplySquash(1.22f, 0.80f);
                Landed?.Invoke();
            }
            _wasGrounded = IsGrounded;

            // Step-up small lips & shadow slope creases before applying horizontal motion
            if (IsGrounded && Mathf.Abs(_moveInput) > 0.05f)
            {
                TryStepUp(Mathf.Sign(_moveInput));
            }

            ApplyHorizontalMovement();
            ApplyJump();
            ClampFallSpeed();
        }

        private void CheckGround()
        {
            Bounds b = _capsule.bounds;
            const float boxHeight = 0.02f;
            const float originLift = 0.03f;
            Vector2 boxSize = new Vector2(b.size.x * 0.72f, boxHeight);
            Vector2 origin = new Vector2(b.center.x, b.min.y + originLift);
            float castDistance = groundCheckDistance + originLift;

            int hitCount = Physics2D.BoxCast(
                origin,
                boxSize,
                0f,
                Vector2.down,
                _groundFilter,
                _castBuffer,
                castDistance
            );

            bool foundGround = false;
            Vector2 bestNormal = Vector2.up;
            float bestNormalY = -1f;
            float bestGap = float.MaxValue;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit2D hit = _castBuffer[i];
                if (hit.collider == null || hit.collider == _capsule)
                {
                    continue;
                }

                // Ignore hits starting strictly inside a collider (handled by trap detection)
                if (hit.distance <= 0.0001f && hit.normal.sqrMagnitude < 0.01f)
                {
                    continue;
                }

                if (hit.normal.y >= minGroundNormalY && hit.normal.y > bestNormalY)
                {
                    foundGround = true;
                    bestNormalY = hit.normal.y;
                    bestNormal = hit.normal;
                    // Box bottom starts (originLift - boxHeight * 0.5f) above capsule feet.
                    bestGap = Mathf.Max(0f, hit.distance - (originLift - boxHeight * 0.5f));
                }
            }

            IsGrounded = foundGround;
            _groundNormal = foundGround ? bestNormal : Vector2.up;
            _groundGap = foundGround ? bestGap : float.MaxValue;
        }

        private void ApplyHorizontalMovement()
        {
            Vector2 vel = _rb.linearVelocity;
            float targetVx = _moveInput * moveSpeed;

            bool accelerating = Mathf.Abs(_moveInput) > 0.01f;
            float rate = IsGrounded
                ? (accelerating ? groundAcceleration : groundDeceleration)
                : (accelerating ? airAcceleration : airDeceleration);

            // Hold firmly on walkable sloped shadows when resting flush (prevents sliding without hovering).
            if (IsGrounded && !accelerating && _jumpBufferTimer <= 0f && vel.y <= 0.05f &&
                _groundNormal.y < 0.995f && _groundGap <= 0.015f)
            {
                _rb.gravityScale = 0f;
                vel.x = 0f;
                vel.y = 0f;
                _rb.linearVelocity = vel;
                return;
            }

            _rb.gravityScale = _baseGravityScale;

            float newVx = Mathf.MoveTowards(vel.x, targetVx, rate * Time.fixedDeltaTime);
            vel.x = newVx;

            // Project gentle slope motion along the ground tangent so walking up shadow ramps feels smooth.
            if (IsGrounded && accelerating && _jumpBufferTimer <= 0f && vel.y <= 0.2f && _groundNormal.y < 0.995f)
            {
                Vector2 slopeRight = new Vector2(_groundNormal.y, -_groundNormal.x).normalized;
                if (slopeRight.x < 0f) slopeRight = -slopeRight;
                float speedAlongSlope = newVx / Mathf.Max(0.4f, slopeRight.x);
                speedAlongSlope = Mathf.Clamp(speedAlongSlope, -moveSpeed * 1.15f, moveSpeed * 1.15f);
                _rb.linearVelocity = slopeRight * speedAlongSlope;
                return;
            }

            _rb.linearVelocity = vel;
        }

        private void ApplyJump()
        {
            if (_jumpBufferTimer > 0f && _coyoteTimer > 0f)
            {
                _rb.gravityScale = _baseGravityScale;
                Vector2 vel = _rb.linearVelocity;
                vel.y = jumpVelocity;
                _rb.linearVelocity = vel;

                _jumpBufferTimer = 0f;
                _coyoteTimer = 0f;
                IsGrounded = false;
                _jumpCutRequested = false;

                ApplySquash(0.82f, 1.24f);
                Jumped?.Invoke();
            }
            else if (_jumpCutRequested)
            {
                _jumpCutRequested = false;
                Vector2 vel = _rb.linearVelocity;
                if (vel.y > 0f)
                {
                    vel.y *= jumpCutMultiplier;
                    _rb.linearVelocity = vel;
                }
            }
        }

        private void ClampFallSpeed()
        {
            Vector2 vel = _rb.linearVelocity;
            if (vel.y < -maxFallSpeed)
            {
                vel.y = -maxFallSpeed;
                _rb.linearVelocity = vel;
            }
        }

        /// <summary>
        /// Automatically lifts the character up tiny ledges/creases (up to maxStepHeight)
        /// when moving horizontally into a low lip or steep shadow transition.
        /// </summary>
        private void TryStepUp(float moveDir)
        {
            Bounds b = _capsule.bounds;
            float halfW = b.extents.x;
            float feetY = b.min.y;
            float castDist = halfW + stepCheckForward;

            Vector2 lowOrigin = new Vector2(b.center.x, feetY + 0.025f);
            Vector2 highOrigin = new Vector2(b.center.x, feetY + maxStepHeight + 0.04f);
            Vector2 dirVec = new Vector2(moveDir, 0f);

            // 1. Check if there is a low obstacle right in front of the feet
            RaycastHit2D lowHit = Physics2D.Raycast(lowOrigin, dirVec, castDist, groundLayerMask);
            if (lowHit.collider == null || lowHit.collider == _capsule)
            {
                return;
            }

            // Skip walkable slopes already handled by tangent movement
            if (lowHit.normal.y >= minGroundNormalY)
            {
                return;
            }

            // 2. Make sure space above maxStepHeight is clear (not a full wall)
            RaycastHit2D highHit = Physics2D.Raycast(highOrigin, dirVec, castDist + 0.02f, groundLayerMask);
            if (highHit.collider != null && highHit.collider != _capsule)
            {
                return;
            }

            // 3. Cast straight down from just past the lip to find the exact top surface
            Vector2 downOrigin = new Vector2(lowHit.point.x + moveDir * 0.03f, feetY + maxStepHeight + 0.05f);
            RaycastHit2D downHit = Physics2D.Raycast(downOrigin, Vector2.down, maxStepHeight + 0.06f, groundLayerMask);
            if (downHit.collider == null || downHit.collider == _capsule)
            {
                return;
            }

            float stepDelta = downHit.point.y - feetY;
            if (stepDelta <= 0.005f || stepDelta > maxStepHeight + 0.01f)
            {
                return;
            }

            // 4. Verify the raised capsule won't clip into a ceiling above
            Vector2 targetCenter = new Vector2(b.center.x + moveDir * 0.02f, b.center.y + stepDelta + 0.01f);
            Vector2 checkSize = new Vector2(_capsule.size.x * 0.85f, _capsule.size.y * 0.92f);
            int overlapCount = Physics2D.OverlapCapsule(
                targetCenter,
                checkSize,
                CapsuleDirection2D.Vertical,
                0f,
                _groundFilter,
                _overlapBuffer
            );

            for (int i = 0; i < overlapCount; i++)
            {
                if (_overlapBuffer[i] != null && _overlapBuffer[i] != _capsule)
                {
                    return;
                }
            }

            _rb.position = new Vector2(_rb.position.x + moveDir * 0.02f, _rb.position.y + stepDelta + 0.01f);
        }

        private void CheckRespawnConditions()
        {
            if (_rb.position.y < fallRespawnY)
            {
                TriggerRespawn("fall");
                return;
            }

            if (_invulnerableTimer > 0f || trapLayerMask.value == 0)
            {
                _trapTimer = 0f;
                return;
            }

            Vector2 center = _capsule.bounds.center;
            int count = Physics2D.OverlapCircle(center, trapCheckRadius, _trapFilter, _overlapBuffer);
            bool trapped = false;
            for (int i = 0; i < count; i++)
            {
                if (_overlapBuffer[i] != null && _overlapBuffer[i] != _capsule)
                {
                    trapped = true;
                    break;
                }
            }

            if (trapped)
            {
                _trapTimer += Time.fixedDeltaTime;
                if (_trapTimer >= trapGraceDuration)
                {
                    TriggerRespawn("shadow");
                }
            }
            else
            {
                _trapTimer = 0f;
            }
        }

        private void CompleteRespawn()
        {
            _respawnTimer = 0f;
            _trapTimer = 0f;
            _jumpBufferTimer = 0f;
            _coyoteTimer = 0f;
            _jumpCutRequested = false;

            _rb.position = _spawnPosition;
            transform.position = new Vector3(_spawnPosition.x, _spawnPosition.y, transform.position.z);
            _rb.linearVelocity = Vector2.zero;
            _rb.gravityScale = _baseGravityScale;
            _invulnerableTimer = respawnGracePeriod;

            if (bodyRenderer != null)
            {
                bodyRenderer.color = _baseBodyColor;
            }

            ApplySquash(1.18f, 0.84f);
        }

        private void ApplySquash(float xMult, float yMult)
        {
            if (visualsTransform == null)
            {
                return;
            }

            float sign = FacingRight ? 1f : -1f;
            visualsTransform.localScale = new Vector3(
                Mathf.Abs(_baseVisualScale.x) * xMult * sign,
                _baseVisualScale.y * yMult,
                _baseVisualScale.z
            );
        }

        private void UpdateVisuals()
        {
            if (visualsTransform == null)
            {
                return;
            }

            if (_moveInput > 0.05f) FacingRight = true;
            else if (_moveInput < -0.05f) FacingRight = false;

            float sign = FacingRight ? 1f : -1f;
            _targetVisualScale = new Vector3(
                Mathf.Abs(_baseVisualScale.x) * sign,
                _baseVisualScale.y,
                _baseVisualScale.z
            );

            // Smoothly return squash/stretch to resting scale while keeping facing sign crisp
            Vector3 current = visualsTransform.localScale;
            current.x = Mathf.Abs(current.x) * sign;
            visualsTransform.localScale = Vector3.Lerp(
                current,
                _targetVisualScale,
                1f - Mathf.Exp(-squashLerpSpeed * Time.deltaTime)
            );
        }

        private void UpdateRespawnVisual()
        {
            if (bodyRenderer == null)
            {
                return;
            }

            float alpha = Mathf.Clamp01(_respawnTimer / Mathf.Max(0.01f, respawnDelay));
            Color c = _baseBodyColor;
            c.a = alpha * 0.6f;
            bodyRenderer.color = c;
        }

        private void UpdateInvulnerableVisual()
        {
            if (bodyRenderer == null)
            {
                return;
            }

            float pulse = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.time * 24f));
            Color c = _baseBodyColor;
            c.a = pulse;
            bodyRenderer.color = c;
        }

        private void OnDrawGizmosSelected()
        {
            CapsuleCollider2D cap = _capsule != null ? _capsule : GetComponent<CapsuleCollider2D>();
            if (cap == null)
            {
                return;
            }

            Bounds b = cap.bounds;

            // Ground check box (green)
            Gizmos.color = new Color(0.2f, 0.85f, 0.45f, 0.8f);
            float castDistG = groundCheckDistance + 0.03f;
            Vector2 boxSize = new Vector2(b.size.x * 0.72f, 0.02f);
            Vector3 boxCenter = new Vector3(b.center.x, b.min.y + 0.03f - castDistG * 0.5f, 0f);
            Gizmos.DrawWireCube(boxCenter, new Vector3(boxSize.x, castDistG + 0.02f, 0f));

            // Trap detection core (red)
            Gizmos.color = new Color(1f, 0.25f, 0.25f, 0.8f);
            Gizmos.DrawWireSphere(b.center, trapCheckRadius);

            // Step-up rays (gold)
            float dir = FacingRight ? 1f : -1f;
            float castDist = b.extents.x + stepCheckForward;
            Gizmos.color = new Color(1f, 0.824f, 0.247f, 0.9f);
            Vector3 lowOrigin = new Vector3(b.center.x, b.min.y + 0.025f, 0f);
            Vector3 highOrigin = new Vector3(b.center.x, b.min.y + maxStepHeight + 0.04f, 0f);
            Gizmos.DrawLine(lowOrigin, lowOrigin + Vector3.right * (dir * castDist));
            Gizmos.DrawLine(highOrigin, highOrigin + Vector3.right * (dir * castDist));
        }
    }
}
