using System;
using System.Collections.Generic;
using ShadowStep.Gameplay;
using UnityEngine;

namespace ShadowStep.Levels
{
    public struct LevelCompletionData
    {
        public LevelData Level;
        public int LevelIndex;
        public int Moves;
        public float ElapsedTime;
        public int Stars;
    }

    /// <summary>
    /// Instantiates LevelData ScriptableObjects cleanly into the active scene,
    /// wires lamp/player/goal/shadow references, and handles clean reloads.
    /// </summary>
    [DisallowMultipleComponent]
    public class LevelManager : MonoBehaviour
    {
        [Header("Level Catalog")]
        [SerializeField] private List<LevelData> levels = new List<LevelData>();

        [Header("Prefabs")]
        [SerializeField] private LampController lampPrefab;
        [SerializeField] private PlayerController playerPrefab;
        [SerializeField] private GoalFlag goalPrefab;
        [SerializeField] private GameObject blockPrefab;
        [SerializeField] private GameObject triangleBlockPrefab;
        [SerializeField] private GameObject spikeHazardPrefab;

        [Header("Palette Colors")]
        [SerializeField] private Color shadowBlockColor = new Color(0.6039f, 0.5412f, 0.4706f, 1f); // #9A8A78
        [SerializeField] private Color groundLedgeColor = new Color(0.5176f, 0.4549f, 0.3882f, 1f); // #847463

        [Header("Hint Marker Visuals")]
        [SerializeField] private Sprite hintRingSprite;
        [SerializeField] private Sprite hintDotSprite;
        [SerializeField] private Material unlitSpriteMaterial;

        [Header("Hierarchy Container")]
        [SerializeField] private Transform levelRoot;

        public IReadOnlyList<LevelData> Levels => levels;
        public int LevelCount => levels.Count;
        public int CurrentLevelIndex { get; private set; } = -1;
        public LevelData CurrentLevel { get; private set; }
        public bool HasNextLevel => CurrentLevelIndex >= 0 && CurrentLevelIndex + 1 < levels.Count;

        public LampController CurrentLamp { get; private set; }
        public LampController CurrentSecondLamp { get; private set; }
        public PlayerController CurrentPlayer { get; private set; }
        public GoalFlag CurrentGoal { get; private set; }

        public event Action<LevelData, int> LevelLoaded;
        public event Action<LevelData> LevelGoalReached;

        private GameObject _activeContainer;

        public LevelData GetLevel(int index)
        {
            if (index < 0 || index >= levels.Count)
            {
                return null;
            }
            return levels[index];
        }

        public void SetLevels(List<LevelData> levelList)
        {
            levels = levelList ?? new List<LevelData>();
        }

        public bool LoadLevel(int levelIndex)
        {
            if (levelIndex < 0 || levelIndex >= levels.Count || levels[levelIndex] == null)
            {
                Debug.LogWarning($"[LevelManager] Invalid level index: {levelIndex}");
                return false;
            }

            ClearCurrentLevel();

            CurrentLevelIndex = levelIndex;
            CurrentLevel = levels[levelIndex];

            _activeContainer = new GameObject($"Level_{CurrentLevel.levelNumber:00}_Runtime");
            if (levelRoot != null)
            {
                _activeContainer.transform.SetParent(levelRoot, worldPositionStays: false);
            }

            // 1. Spawn Lamp(s) first so blocks immediately bind their ShadowCaster2DCustom to them
            if (lampPrefab != null)
            {
                CurrentLamp = Instantiate(lampPrefab, CurrentLevel.lampStartPosition, Quaternion.identity, _activeContainer.transform);
                CurrentLamp.name = "Lamp";
                CurrentLamp.ResetMoveCount();

                if (CurrentLevel.hasSecondLamp)
                {
                    CurrentSecondLamp = Instantiate(lampPrefab, CurrentLevel.secondLampStartPosition, Quaternion.identity, _activeContainer.transform);
                    CurrentSecondLamp.name = "Lamp_2";
                    CurrentSecondLamp.ResetMoveCount();
                }
            }

            // 2. Spawn Blocks & Platforms
            if (blockPrefab != null && CurrentLevel.blocks != null)
            {
                for (int i = 0; i < CurrentLevel.blocks.Count; i++)
                {
                    SpawnBlock(CurrentLevel.blocks[i], i);
                }
            }

            // 2b. Spawn Spike Hazards (World 10: Midnight)
            if (spikeHazardPrefab != null && CurrentLevel.hazards != null)
            {
                for (int i = 0; i < CurrentLevel.hazards.Count; i++)
                {
                    HazardDefinition h = CurrentLevel.hazards[i];
                    GameObject hz = Instantiate(
                        spikeHazardPrefab,
                        h.position,
                        Quaternion.Euler(0f, 0f, h.rotationZ),
                        _activeContainer.transform
                    );
                    hz.name = string.IsNullOrEmpty(h.label) ? $"Spikes_{i:00}" : h.label;
                    hz.transform.localScale = new Vector3(h.size.x, h.size.y * 1.45f, 1f);
                }
            }

            // 3. Ensure lamp(s) start strictly outside all newly spawned blocks
            Physics2D.SyncTransforms();
            if (CurrentLamp != null)
            {
                CurrentLamp.SetPositionImmediate(CurrentLevel.lampStartPosition);
            }
            if (CurrentSecondLamp != null)
            {
                CurrentSecondLamp.SetPositionImmediate(CurrentLevel.secondLampStartPosition);
            }

            // 4. Spawn Player
            if (playerPrefab != null)
            {
                CurrentPlayer = Instantiate(playerPrefab, CurrentLevel.playerStartPosition, Quaternion.identity, _activeContainer.transform);
                CurrentPlayer.name = "Player";
                CurrentPlayer.SetSpawnPosition(CurrentLevel.playerStartPosition);
                float fallY = CurrentLevel.fallRespawnY;
                if (Camera.main != null && Camera.main.orthographic)
                {
                    fallY = Mathf.Min(fallY, -(Camera.main.orthographicSize + 0.6f));
                }
                CurrentPlayer.SetFallRespawnY(fallY);
            }

            // 5. Spawn Goal Flag
            if (goalPrefab != null)
            {
                CurrentGoal = Instantiate(goalPrefab, CurrentLevel.goalPosition, Quaternion.identity, _activeContainer.transform);
                CurrentGoal.name = "GoalFlag";
                CurrentGoal.ResetFlag();
                CurrentGoal.GoalReached += HandleGoalReached;
            }

            LevelLoaded?.Invoke(CurrentLevel, CurrentLevelIndex);
            return true;
        }

        public bool RestartLevel()
        {
            if (CurrentLevelIndex < 0)
            {
                return false;
            }
            return LoadLevel(CurrentLevelIndex);
        }

        public bool LoadNextLevel()
        {
            if (!HasNextLevel)
            {
                return false;
            }
            return LoadLevel(CurrentLevelIndex + 1);
        }

        public void ShowHintMarkers()
        {
            if (CurrentLevel == null || _activeContainer == null)
            {
                return;
            }

            // Clear any existing hint markers first
            var existing = _activeContainer.GetComponentsInChildren<HintMarker>();
            for (int i = 0; i < existing.Length; i++)
            {
                existing[i].Dismiss();
            }

            SpawnSingleHintMarker(CurrentLevel.hintLampPosition, CurrentLamp, "HintMarker_1");
            if (CurrentLevel.hasSecondLamp && CurrentSecondLamp != null)
            {
                SpawnSingleHintMarker(CurrentLevel.secondHintLampPosition, CurrentSecondLamp, "HintMarker_2");
            }
        }

        private void SpawnSingleHintMarker(Vector2 pos, LampController targetLamp, string markerName)
        {
            if (hintRingSprite == null || hintDotSprite == null || unlitSpriteMaterial == null)
            {
                return;
            }

            var go = new GameObject(markerName);
            go.transform.SetParent(_activeContainer.transform, worldPositionStays: false);
            go.transform.position = new Vector3(pos.x, pos.y, 0f);
            var marker = go.AddComponent<HintMarker>();
            marker.Initialize(targetLamp, hintRingSprite, hintDotSprite, unlitSpriteMaterial);
        }

        public void ClearCurrentLevel()
        {
            if (CurrentGoal != null)
            {
                CurrentGoal.GoalReached -= HandleGoalReached;
            }

            if (_activeContainer != null)
            {
                Destroy(_activeContainer);
                _activeContainer = null;
            }

            CurrentLamp = null;
            CurrentSecondLamp = null;
            CurrentPlayer = null;
            CurrentGoal = null;
            CurrentLevel = null;
        }

        private void SpawnBlock(BlockDefinition def, int index)
        {
            if (def.shape == BlockShape.LShape)
            {
                SpawnLShapeBlock(def, index);
                return;
            }

            GameObject prefabToUse = (def.shape == BlockShape.Triangle && triangleBlockPrefab != null)
                ? triangleBlockPrefab
                : blockPrefab;

            GameObject go = Instantiate(
                prefabToUse,
                def.position,
                Quaternion.Euler(0f, 0f, def.rotationZ),
                _activeContainer.transform
            );
            go.name = string.IsNullOrEmpty(def.label) ? $"Block_{index:00}" : def.label;

            ConfigureBlockPart(go, def.shape, def.size, def.castsShadow);

            if (def.isMoving || def.isRotating)
            {
                MovingBlock mover = go.AddComponent<MovingBlock>();
                mover.Configure(def);
            }
        }

        private void SpawnLShapeBlock(BlockDefinition def, int index)
        {
            // Parent carries transform + optional MovingBlock/Rotating loop.
            GameObject parent = new GameObject(string.IsNullOrEmpty(def.label) ? $"LBlock_{index:00}" : def.label);
            parent.transform.SetParent(_activeContainer.transform, worldPositionStays: false);
            parent.transform.position = def.position;
            parent.transform.rotation = Quaternion.Euler(0f, 0f, def.rotationZ);

            float hx = def.size.x * 0.5f;
            float hy = def.size.y * 0.5f;
            float thick = Mathf.Clamp(Mathf.Min(def.size.x, def.size.y) * 0.38f, 0.35f, Mathf.Min(hx, hy) * 1.1f);

            // Vertical stem (matches ShadowGeometry.AppendBlockWorldConvexParts exactly!)
            Vector2 stemSize = new Vector2(thick, def.size.y);
            Vector2 stemLocal = new Vector2(-hx + thick * 0.5f, 0f);
            GameObject stem = Instantiate(blockPrefab, parent.transform);
            stem.name = "Stem";
            stem.transform.localPosition = stemLocal;
            stem.transform.localRotation = Quaternion.identity;
            ConfigureBlockPart(stem, BlockShape.Rectangle, stemSize, def.castsShadow);

            // Horizontal foot
            float footW = def.size.x - thick;
            if (footW > 0.05f)
            {
                Vector2 footSize = new Vector2(footW, thick);
                Vector2 footLocal = new Vector2(-hx + thick + footW * 0.5f, -hy + thick * 0.5f);
                GameObject foot = Instantiate(blockPrefab, parent.transform);
                foot.name = "Foot";
                foot.transform.localPosition = footLocal;
                foot.transform.localRotation = Quaternion.identity;
                ConfigureBlockPart(foot, BlockShape.Rectangle, footSize, def.castsShadow);
            }

            if (def.isMoving || def.isRotating)
            {
                MovingBlock mover = parent.AddComponent<MovingBlock>();
                mover.Configure(def);
            }
        }

        private void ConfigureBlockPart(GameObject go, BlockShape shape, Vector2 size, bool castsShadow)
        {
            SpriteRenderer sr = go.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                sr.color = castsShadow ? shadowBlockColor : groundLedgeColor;
                if (shape == BlockShape.Rectangle)
                {
                    sr.drawMode = SpriteDrawMode.Sliced;
                    sr.size = size;
                }
                else
                {
                    sr.drawMode = SpriteDrawMode.Simple;
                    go.transform.localScale = new Vector3(size.x, size.y, 1f);
                }
            }

            if (shape == BlockShape.Rectangle)
            {
                BoxCollider2D bc = go.GetComponent<BoxCollider2D>();
                if (bc != null)
                {
                    bc.size = size;
                    bc.offset = Vector2.zero;
                }
            }

            ShadowCaster2DCustom caster = go.GetComponent<ShadowCaster2DCustom>();
            if (caster != null)
            {
                if (castsShadow)
                {
                    caster.enabled = true;
                    Transform shadowChild = go.transform.Find("ShadowSurface");
                    if (shadowChild != null) shadowChild.gameObject.SetActive(true);
                    caster.SetLamps(CurrentLamp, CurrentSecondLamp);
                }
                else
                {
                    caster.enabled = false;
                    Transform shadowChild = go.transform.Find("ShadowSurface");
                    if (shadowChild != null) shadowChild.gameObject.SetActive(false);
                    Transform shadowChild2 = go.transform.Find("ShadowSurface_2");
                    if (shadowChild2 != null) shadowChild2.gameObject.SetActive(false);
                }
            }
        }

        private void HandleGoalReached()
        {
            if (CurrentLevel != null)
            {
                LevelGoalReached?.Invoke(CurrentLevel);
            }
        }
    }
}
