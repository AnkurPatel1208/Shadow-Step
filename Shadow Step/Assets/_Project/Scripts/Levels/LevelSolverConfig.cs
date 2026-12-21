using ShadowStep.Gameplay;
using UnityEngine;

namespace ShadowStep.Levels
{
    /// <summary>
    /// Shared physics and sampling configuration for the Level Solver, Generator, and Validator.
    /// Keeps reachability checks synchronized with PlayerController values.
    /// </summary>
    [CreateAssetMenu(fileName = "LevelSolverConfig", menuName = "Shadow Step/Level Solver Config", order = 2)]
    public class LevelSolverConfig : ScriptableObject
    {
        [Header("Player Physics (Synced to PlayerController)")]
        [Min(0.5f)] public float moveSpeed = 4.6f;
        [Min(1f)] public float jumpVelocity = 10.6f;
        [Min(1f)] public float gravity = 25.506f; // Physics2D.gravity (9.81) * gravityScale (2.6)
        [Min(0.1f)] public float capsuleWidth = 0.56f;
        [Min(0.2f)] public float capsuleHeight = 0.88f;
        [Min(0.01f)] public float maxStepHeight = 0.12f;
        [Range(0.1f, 0.95f)] public float minGroundNormalY = 0.45f;

        [Header("Safety Margin (Prevents Frame-Perfect Jumps)")]
        [Tooltip("Multiplier applied to effective jump height & horizontal reach inside the solver.")]
        [Range(0.5f, 1f)] public float safetyMargin = 0.82f;

        [Header("Arena & Lamp Bounds (Portrait 9:16, Ortho 8)")]
        public float worldHalfWidth = 4.5f;
        public float worldHalfHeight = 8.0f;
        public float hudSafeMinY = -5.4f;
        public float hudSafeMaxY = 5.4f;
        public float lampViewportPadding = 0.55f;
        public float lampClearance = 0.42f;
        public float shadowLength = 32f;

        [Header("Solver Sampling")]
        [Tooltip("Walkable surface node spacing along block/shadow edges (world units).")]
        [Range(0.18f, 0.6f)] public float surfaceNodeSpacing = 0.32f;

        [Tooltip("Default lamp grid step during generation (0.35u ≈ fast; 0.10u ≈ 12 px at 1080x1920).")]
        [Range(0.10f, 0.8f)] public float generatorLampGridStep = 0.35f;

        [Tooltip("Fine grid step (~12 px on 1080x1920 with ortho size 8 is 0.10u).")]
        [Range(0.08f, 0.35f)] public float fineLampGridStep = 0.10f;

        [Tooltip("Number of loop phase samples for moving/rotating blocks.")]
        [Range(3, 12)] public int movingTimeSamples = 5;

        [Tooltip("Fraction of sampled loop phases that must be solvable for moving/rotating levels.")]
        [Range(0.2f, 1f)] public float minSolvablePhaseFraction = 0.4f;

        [Header("Target Solution-Area Ranges per World (1-10)")]
        [Tooltip("Minimum fraction of valid lamp positions that must solve each world (1..10).")]
        public float[] worldMinSolutionArea =
        {
            0.04f, 0.03f, 0.02f, 0.015f, 0.012f,
            0.010f, 0.008f, 0.006f, 0.004f, 0.002f
        };

        [Tooltip("Maximum fraction of valid lamp positions allowed to solve each world (1..10).")]
        public float[] worldMaxSolutionArea =
        {
            0.22f, 0.18f, 0.14f, 0.11f, 0.09f,
            0.075f, 0.06f, 0.05f, 0.038f, 0.028f
        };

        public float SafeMaxJumpHeight => (jumpVelocity * jumpVelocity / (2f * gravity)) * safetyMargin;
        public float SafeJumpVelocity => jumpVelocity * Mathf.Sqrt(safetyMargin);
        public float SafeMoveSpeed => moveSpeed * safetyMargin;

        public void GetTargetAreaRange(int worldIndex1Based, out float minFrac, out float maxFrac)
        {
            int idx = Mathf.Clamp(worldIndex1Based - 1, 0, 9);
            minFrac = (worldMinSolutionArea != null && worldMinSolutionArea.Length > idx)
                ? worldMinSolutionArea[idx] : 0.005f;
            maxFrac = (worldMaxSolutionArea != null && worldMaxSolutionArea.Length > idx)
                ? worldMaxSolutionArea[idx] : 0.15f;
        }

        /// <summary>
        /// Copies live values from a PlayerController prefab/instance into this config asset.
        /// </summary>
        public void SyncFromPlayer(PlayerController player)
        {
            if (player == null) return;

            Rigidbody2D rb = player.GetComponent<Rigidbody2D>();
            CapsuleCollider2D cap = player.GetComponent<CapsuleCollider2D>();

            if (cap != null)
            {
                capsuleWidth = cap.size.x;
                capsuleHeight = cap.size.y;
            }
            if (rb != null)
            {
                gravity = Mathf.Abs(Physics2D.gravity.y) * rb.gravityScale;
            }

            // Read private serialized tuning fields safely via reflection only in Editor? Better keep defaults unless set.
            Debug.Log($"[LevelSolverConfig] Synced capsule ({capsuleWidth:F2}x{capsuleHeight:F2}) and gravity ({gravity:F2}) from {player.name}.");
        }
    }
}
