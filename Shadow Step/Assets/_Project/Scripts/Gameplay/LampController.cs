using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// Draggable point lamp controlled via Unity's Input System (touch & mouse).
    /// Features a large grab radius, smooth block collision sliding (never enters blocks),
    /// viewport clamping, move counting, and a gentle breathing glow animation.
    /// </summary>
    [DisallowMultipleComponent]
    public class LampController : MonoBehaviour
    {
        [Header("Input & Dragging")]
        [Tooltip("World-space grab radius around the lamp center (large for thumb-friendly touch).")]
        [SerializeField, Min(0.2f)] private float touchRadius = 1.25f;

        [Tooltip("Smooth follow speed while dragging (higher = snappier response).")]
        [SerializeField, Min(1f)] private float dragFollowSpeed = 35f;

        [Tooltip("Minimum distance moved during a drag to count as 1 lamp move.")]
        [SerializeField, Min(0.01f)] private float minMoveDistanceForCount = 0.08f;

        [Header("Collision & Bounds")]
        [Tooltip("Radius kept clear of solid blocks so the lamp never enters them.")]
        [SerializeField, Min(0.05f)] private float blockClearanceRadius = 0.42f;

        [Tooltip("Physics2D layers that block the lamp from entering.")]
        [SerializeField] private LayerMask blockLayerMask;

        [Tooltip("Padding from the camera viewport edges (world units).")]
        [SerializeField, Min(0f)] private float viewportPadding = 0.55f;

        [Tooltip("Optional camera override. Defaults to Camera.main.")]
        [SerializeField] private Camera targetCamera;

        [Header("Visual Polish (Glow Pulse)")]
        [Tooltip("Optional child transform for the soft radial glow sprite.")]
        [SerializeField] private Transform glowTransform;

        [SerializeField] private float pulseSpeed = 2.4f;
        [SerializeField] private float pulseScaleAmount = 0.07f;
        [SerializeField] private float dragGlowScaleMultiplier = 1.18f;

        [Header("Audio / UI Hooks")]
        public int MoveCount { get; private set; }
        public bool IsDragging { get; private set; }
        public Vector2 Position => transform.position;
        public float BlockClearanceRadius => blockClearanceRadius;

        /// <summary>Raised whenever the lamp position changes.</summary>
        public event Action<Vector2> PositionChanged;

        /// <summary>Raised when a valid drag finishes and increments MoveCount.</summary>
        public event Action<int> MoveCountChanged;

        private const int MaxSlideIterations = 4;
        private const float SkinOffset = 0.005f;
        private const int OverlapBufferSize = 8;

        private readonly Collider2D[] _overlapBuffer = new Collider2D[OverlapBufferSize];
        private ContactFilter2D _blockFilter;

        private Vector2 _dragOffset;
        private Vector2 _dragStartPos;
        private Vector2 _lastBroadcastPos;
        private Vector3 _baseGlowScale = Vector3.one;
        private bool _canDrag = true;

        private void Awake()
        {
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
            }

            if (glowTransform != null)
            {
                _baseGlowScale = glowTransform.localScale;
            }

            RebuildBlockFilter();
            _lastBroadcastPos = transform.position;
        }

        private void OnValidate()
        {
            RebuildBlockFilter();
        }

        private void RebuildBlockFilter()
        {
            _blockFilter = new ContactFilter2D
            {
                useLayerMask = true,
                layerMask = blockLayerMask,
                useTriggers = false
            };
        }

        private void Update()
        {
            HandlePointerInput();
            UpdateGlowPulse();

            Vector2 currentPos = transform.position;
            if ((currentPos - _lastBroadcastPos).sqrMagnitude > 1e-8f)
            {
                _lastBroadcastPos = currentPos;
                PositionChanged?.Invoke(currentPos);
            }
        }

        /// <summary>
        /// Allows UI/GameManager to temporarily lock dragging (e.g. while paused or on win screen).
        /// </summary>
        public void SetDraggable(bool draggable)
        {
            _canDrag = draggable;
            if (!draggable && IsDragging)
            {
                EndDrag(countMove: false);
            }
        }

        /// <summary>
        /// Teleports the lamp immediately (used when loading/restarting a level).
        /// </summary>
        public void SetPositionImmediate(Vector2 worldPos)
        {
            Vector2 clamped = ClampToCameraBounds(worldPos);
            clamped = PushOutOfBlocks(clamped, transform.position);
            transform.position = new Vector3(clamped.x, clamped.y, transform.position.z);
            _lastBroadcastPos = clamped;
            PositionChanged?.Invoke(clamped);
        }

        /// <summary>
        /// Resets move counter to zero (used when loading/restarting a level).
        /// </summary>
        public void ResetMoveCount()
        {
            MoveCount = 0;
            MoveCountChanged?.Invoke(MoveCount);
        }

        private static readonly System.Collections.Generic.List<LampController> ActiveLamps =
            new System.Collections.Generic.List<LampController>(4);

        private void OnEnable()
        {
            if (!ActiveLamps.Contains(this))
            {
                ActiveLamps.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveLamps.Remove(this);
            if (IsDragging)
            {
                EndDrag(countMove: false);
            }
        }

        private void HandlePointerInput()
        {
            if (!_canDrag || targetCamera == null)
            {
                return;
            }

            Pointer pointer = Pointer.current;
            if (pointer == null)
            {
                return;
            }

            Vector2 screenPos = pointer.position.ReadValue();
            Vector2 worldPos = ScreenToWorld2D(screenPos);

            if (!IsDragging)
            {
                if (pointer.press.wasPressedThisFrame && !IsPointerOverUI(pointer))
                {
                    float dist = Vector2.Distance(worldPos, transform.position);
                    if (dist <= touchRadius && IsClosestDraggableLamp(worldPos, dist))
                    {
                        IsDragging = true;
                        _dragStartPos = transform.position;
                        _dragOffset = (Vector2)transform.position - worldPos;
                        ShadowStep.Core.HapticManager.Instance?.PlaySelection();
                    }
                }
            }
            else
            {
                if (pointer.press.isPressed)
                {
                    Vector2 targetPos = worldPos + _dragOffset;
                    Vector2 currentPos = transform.position;

                    // Smooth follow keeps motion calm while staying super responsive.
                    float t = 1f - Mathf.Exp(-dragFollowSpeed * Time.deltaTime);
                    Vector2 desiredPos = Vector2.Lerp(currentPos, targetPos, t);

                    Vector2 resolvedPos = ResolveMovement(currentPos, desiredPos);
                    transform.position = new Vector3(resolvedPos.x, resolvedPos.y, transform.position.z);
                }

                if (pointer.press.wasReleasedThisFrame || !pointer.press.isPressed)
                {
                    EndDrag(countMove: true);
                }
            }
        }

        /// <summary>
        /// Ensures when 2 lamps are present (Worlds 6, 9, 10) only the closest lamp grabs the touch.
        /// </summary>
        private bool IsClosestDraggableLamp(Vector2 worldPos, float myDist)
        {
            for (int i = 0; i < ActiveLamps.Count; i++)
            {
                LampController other = ActiveLamps[i];
                if (other == null || other == this || !other._canDrag)
                {
                    continue;
                }
                if (other.IsDragging)
                {
                    return false;
                }

                float otherDist = Vector2.Distance(worldPos, other.transform.position);
                if (otherDist <= other.touchRadius && otherDist + 0.001f < myDist)
                {
                    return false;
                }
            }
            return true;
        }

        private void EndDrag(bool countMove)
        {
            IsDragging = false;

            if (countMove)
            {
                float moved = Vector2.Distance(transform.position, _dragStartPos);
                if (moved >= minMoveDistanceForCount)
                {
                    MoveCount++;
                    MoveCountChanged?.Invoke(MoveCount);
                }
            }
        }

        /// <summary>
        /// Moves from 'from' toward 'to' using CircleCast slide resolution so the lamp
        /// never tunnels into or gets stuck inside solid blocks.
        /// </summary>
        private Vector2 ResolveMovement(Vector2 from, Vector2 to)
        {
            Vector2 clampedTarget = ClampToCameraBounds(to);
            Vector2 pos = from;
            Vector2 remaining = clampedTarget - from;

            for (int i = 0; i < MaxSlideIterations; i++)
            {
                float distance = remaining.magnitude;
                if (distance < 0.0001f)
                {
                    break;
                }

                Vector2 direction = remaining / distance;
                RaycastHit2D hit = Physics2D.CircleCast(
                    pos,
                    blockClearanceRadius,
                    direction,
                    distance,
                    blockLayerMask
                );

                if (hit.collider == null)
                {
                    pos += remaining;
                    break;
                }

                // If we already started overlapping the collider, rely on depenetration fallback.
                if (hit.distance <= 0.0001f)
                {
                    Vector2 slide = remaining - hit.normal * Vector2.Dot(remaining, hit.normal);
                    if (slide.sqrMagnitude < 1e-8f)
                    {
                        break;
                    }

                    // Only accept slide if it moves away from or tangent to the surface.
                    remaining = slide;
                    continue;
                }

                // Move up to contact minus a tiny skin offset so we stay strictly outside the block.
                float moveDist = Mathf.Max(0f, hit.distance - SkinOffset);
                pos += direction * moveDist;

                float leftoverDist = distance - moveDist;
                Vector2 leftover = direction * leftoverDist;

                // Project remaining motion along the surface tangent so dragging feels buttery.
                Vector2 normal = hit.normal;
                float intoSurface = Vector2.Dot(leftover, normal);
                if (intoSurface < 0f)
                {
                    leftover -= normal * intoSurface;
                }

                remaining = leftover;
            }

            pos = PushOutOfBlocks(pos, from);
            pos = ClampToCameraBounds(pos);
            return pos;
        }

        private Vector2 PushOutOfBlocks(Vector2 candidate, Vector2 safeFallback)
        {
            if (blockLayerMask.value == 0)
            {
                return candidate;
            }

            Vector2 pos = candidate;
            for (int pass = 0; pass < 3; pass++)
            {
                int count = Physics2D.OverlapCircle(pos, blockClearanceRadius, _blockFilter, _overlapBuffer);
                if (count == 0)
                {
                    return pos;
                }

                bool pushedAny = false;
                for (int i = 0; i < count; i++)
                {
                    Collider2D col = _overlapBuffer[i];
                    if (col == null)
                    {
                        continue;
                    }

                    Vector2 closest = col.ClosestPoint(pos);
                    Vector2 diff = pos - closest;
                    float dist = diff.magnitude;

                    if (dist < 0.0001f)
                    {
                        // Strictly inside a block collider — push out along the shortest bounds axis.
                        Bounds b = col.bounds;
                        float dxLeft = Mathf.Abs(pos.x - b.min.x);
                        float dxRight = Mathf.Abs(b.max.x - pos.x);
                        float dyBottom = Mathf.Abs(pos.y - b.min.y);
                        float dyTop = Mathf.Abs(b.max.y - pos.y);
                        float minEdge = Mathf.Min(Mathf.Min(dxLeft, dxRight), Mathf.Min(dyBottom, dyTop));
                        float pad = blockClearanceRadius + SkinOffset;

                        if (minEdge == dyTop) pos.y = b.max.y + pad;
                        else if (minEdge == dyBottom) pos.y = b.min.y - pad;
                        else if (minEdge == dxLeft) pos.x = b.min.x - pad;
                        else pos.x = b.max.x + pad;

                        pushedAny = true;
                        continue;
                    }

                    float penetration = (blockClearanceRadius + SkinOffset) - dist;
                    if (penetration > 0f)
                    {
                        pos += (diff / dist) * penetration;
                        pushedAny = true;
                    }
                }

                if (!pushedAny)
                {
                    break;
                }
            }

            // Final check: if still stuck overlapping (e.g. tight corner), revert to last safe position.
            if (Physics2D.OverlapCircle(pos, blockClearanceRadius - SkinOffset, _blockFilter, _overlapBuffer) > 0)
            {
                return safeFallback;
            }

            return pos;
        }

        private Vector2 ClampToCameraBounds(Vector2 worldPos)
        {
            if (targetCamera == null || !targetCamera.orthographic)
            {
                return worldPos;
            }

            float halfHeight = targetCamera.orthographicSize;
            float halfWidth = halfHeight * targetCamera.aspect;
            Vector2 camPos = targetCamera.transform.position;

            float minX = camPos.x - halfWidth + viewportPadding;
            float maxX = camPos.x + halfWidth - viewportPadding;
            float minY = camPos.y - halfHeight + viewportPadding;
            float maxY = camPos.y + halfHeight - viewportPadding;

            return new Vector2(
                Mathf.Clamp(worldPos.x, minX, maxX),
                Mathf.Clamp(worldPos.y, minY, maxY)
            );
        }

        private Vector2 ScreenToWorld2D(Vector2 screenPos)
        {
            float zDist = Mathf.Abs(transform.position.z - targetCamera.transform.position.z);
            Vector3 world = targetCamera.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, zDist));
            return new Vector2(world.x, world.y);
        }

        private static bool IsPointerOverUI(Pointer pointer)
        {
            if (EventSystem.current == null)
            {
                return false;
            }

            if (pointer is Touchscreen touchscreen)
            {
                int touchId = touchscreen.primaryTouch.touchId.ReadValue();
                return EventSystem.current.IsPointerOverGameObject(touchId);
            }

            return EventSystem.current.IsPointerOverGameObject();
        }

        private void UpdateGlowPulse()
        {
            if (glowTransform == null)
            {
                return;
            }

            float pulse = 1f + Mathf.Sin(Time.time * pulseSpeed) * pulseScaleAmount;
            float dragMult = IsDragging ? dragGlowScaleMultiplier : 1f;
            float targetScale = pulse * dragMult;

            glowTransform.localScale = Vector3.Lerp(
                glowTransform.localScale,
                _baseGlowScale * targetScale,
                1f - Mathf.Exp(-14f * Time.deltaTime)
            );
        }

        private void OnDrawGizmosSelected()
        {
            // Grab radius (gold)
            Gizmos.color = new Color(1f, 0.824f, 0.247f, 0.45f);
            Gizmos.DrawWireSphere(transform.position, touchRadius);

            // Solid block clearance radius (coral)
            Gizmos.color = new Color(1f, 0.541f, 0.239f, 0.85f);
            Gizmos.DrawWireSphere(transform.position, blockClearanceRadius);
        }
    }
}
