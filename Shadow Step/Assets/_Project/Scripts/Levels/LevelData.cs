using System;
using System.Collections.Generic;
using UnityEngine;

namespace ShadowStep.Levels
{
    public enum BlockShape
    {
        Rectangle = 0,
        Triangle = 1,
        LShape = 2
    }

    [Serializable]
    public class BlockDefinition
    {
        public string label = "Block";
        public BlockShape shape = BlockShape.Rectangle;
        public Vector2 position = Vector2.zero;
        public Vector2 size = new Vector2(2f, 0.65f);
        public float rotationZ = 0f;

        [Tooltip("True for floating shadow-casting blocks; false for solid ground/wall ledges.")]
        public bool castsShadow = true;

        [Header("Optional Moving Block Settings (Sliding Loop)")]
        public bool isMoving = false;
        public Vector2 moveOffset = Vector2.zero;
        [Min(0f)] public float moveSpeed = 1f;
        public float movePhaseOffset = 0f;

        [Header("Optional Rotating Block Settings (Loop)")]
        public bool isRotating = false;
        [Tooltip("Continuous rotation speed (deg/sec) when rotateAmplitudeDeg is 0.")]
        public float rotateSpeedDeg = 35f;
        [Tooltip("If > 0, oscillates +/- this angle around rotationZ instead of spinning continuously.")]
        [Min(0f)] public float rotateAmplitudeDeg = 0f;
        [Min(0f)] public float rotateSpeedRad = 1.2f;
        public float rotatePhaseOffset = 0f;
    }

    [Serializable]
    public class HazardDefinition
    {
        public string label = "Spikes";
        public Vector2 position = Vector2.zero;
        public Vector2 size = new Vector2(1.2f, 0.36f);
        public float rotationZ = 0f;
    }

    /// <summary>
    /// Data asset defining one Shadow Step level: blocks (rectangles, triangles, L-shapes,
    /// moving/rotating), 1 or 2 lamps, light-sensitive spike hazards, player/goal positions,
    /// verified hint solution, 3-star thresholds, and generator/solver metadata.
    /// </summary>
    [CreateAssetMenu(fileName = "Level_01", menuName = "Shadow Step/Level Data", order = 1)]
    public class LevelData : ScriptableObject
    {
        [Header("Identity")]
        [Range(1, 10)] public int worldIndex = 1;
        public string worldName = "Dawn";
        [Min(1)] public int levelNumber = 1;
        public string levelTitle = "First Shadow";
        public bool isMiniBoss = false;

        [Header("Entities")]
        public Vector2 lampStartPosition = new Vector2(0f, 3.2f);
        public bool hasSecondLamp = false;
        public Vector2 secondLampStartPosition = new Vector2(2.8f, 3.2f);

        public Vector2 playerStartPosition = new Vector2(-2.8f, -2.4f);
        public Vector2 goalPosition = new Vector2(2.8f, -1.0f);

        [Header("Hint Solution (Verified)")]
        [Tooltip("Primary lamp position shown when the player uses a rewarded-ad Hint.")]
        public Vector2 hintLampPosition = new Vector2(-2.3f, -3.5f);
        [Tooltip("Secondary lamp position for 2-lamp levels.")]
        public Vector2 secondHintLampPosition = new Vector2(2.8f, 3.2f);

        [Header("Bounds")]
        public float fallRespawnY = -9.2f;

        [Header("3-Star Thresholds")]
        [Min(1)] public int threeStarMaxMoves = 2;
        [Min(1)] public int twoStarMaxMoves = 5;
        [Min(1f)] public float threeStarMaxTime = 20f;
        [Min(1f)] public float twoStarMaxTime = 45f;

        [Header("Blocks, Platforms & Hazards")]
        public List<BlockDefinition> blocks = new List<BlockDefinition>();
        public List<HazardDefinition> hazards = new List<HazardDefinition>();

        [Header("Generator / Solver Metadata")]
        public bool isGenerated = false;
        public int seed = 0;
        public int minLampMoves = 1;
        public int requiredJumps = 1;
        [Range(0f, 1f)] public float solutionAreaFraction = 0f;
        public float difficultyScore = 0f;

        /// <summary>
        /// Calculates 1-3 star rating using both lamp move count and elapsed seconds.
        /// </summary>
        public int CalculateStars(int lampMoves, float elapsedSeconds)
        {
            if (lampMoves <= threeStarMaxMoves && elapsedSeconds <= threeStarMaxTime)
            {
                return 3;
            }

            if (lampMoves <= twoStarMaxMoves && elapsedSeconds <= twoStarMaxTime)
            {
                return 2;
            }

            return 1;
        }
    }
}
