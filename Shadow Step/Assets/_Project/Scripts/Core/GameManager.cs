using System;
using ShadowStep.Gameplay;
using ShadowStep.Levels;
using ShadowStep.Monetization;
using UnityEngine;

namespace ShadowStep.Core
{
    public enum GameState
    {
        MainMenu = 0,
        Playing = 1,
        Paused = 2,
        LevelComplete = 3
    }

    /// <summary>
    /// High-level game state orchestrator linking LevelManager, AudioManager,
    /// CameraShake, SaveSystem, and future UIManager / AdsService.
    /// </summary>
    [DisallowMultipleComponent]
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        [Header("References")]
        [SerializeField] private LevelManager levelManager;
        [SerializeField] private AudioManager audioManager;
        [SerializeField] private CameraShake cameraShake;

        [Header("Startup (Step 3 testing = true; Step 4 menu = false)")]
        [SerializeField] private bool startPlayingImmediately = true;
        [SerializeField] private int startupLevelIndex = 0;

        public GameState State { get; private set; } = GameState.MainMenu;
        public bool IsDailyChallengeActive { get; private set; }
        public float ElapsedTime { get; private set; }
        public int CurrentMoves
        {
            get
            {
                if (levelManager == null) return 0;
                int total = levelManager.CurrentLamp != null ? levelManager.CurrentLamp.MoveCount : 0;
                if (levelManager.CurrentSecondLamp != null) total += levelManager.CurrentSecondLamp.MoveCount;
                return total;
            }
        }

        public event Action<GameState> StateChanged;
        public event Action<int> MovesChanged;
        public event Action<LevelCompletionData> LevelWon;

        private LampController _hookedLamp;
        private LampController _hookedSecondLamp;
        private PlayerController _hookedPlayer;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;

            if (levelManager == null) levelManager = FindAnyObjectByType<LevelManager>();
            if (audioManager == null) audioManager = FindAnyObjectByType<AudioManager>();
            if (cameraShake == null && Camera.main != null) cameraShake = Camera.main.GetComponent<CameraShake>();
        }

        private void OnEnable()
        {
            if (levelManager != null)
            {
                levelManager.LevelLoaded += HandleLevelLoaded;
                levelManager.LevelGoalReached += HandleGoalReached;
            }
        }

        private void OnDisable()
        {
            if (levelManager != null)
            {
                levelManager.LevelLoaded -= HandleLevelLoaded;
                levelManager.LevelGoalReached -= HandleGoalReached;
            }

            UnhookEntities();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void Start()
        {
            Time.timeScale = 1f;

            if (startPlayingImmediately && levelManager != null && levelManager.LevelCount > 0)
            {
                StartLevel(Mathf.Clamp(startupLevelIndex, 0, levelManager.LevelCount - 1));
            }
            else
            {
                SetState(GameState.MainMenu);
            }
        }

        private void Update()
        {
            if (State == GameState.Playing)
            {
                ElapsedTime += Time.deltaTime;
            }
        }

        // ---------- Public Flow API (for UIManager & Testing) ----------

        public void StartLevel(int levelIndex)
        {
            if (levelManager == null)
            {
                return;
            }

            IsDailyChallengeActive = false;
            Time.timeScale = 1f;
            ElapsedTime = 0f;

            if (levelManager.LoadLevel(levelIndex))
            {
                SetState(GameState.Playing);
            }
        }

        public void StartDailyChallenge()
        {
            if (levelManager == null || levelManager.LevelCount == 0)
            {
                return;
            }

            int dailyIndex = SaveSystem.GetDailyChallengeLevelIndex(levelManager.LevelCount);
            IsDailyChallengeActive = true;
            Time.timeScale = 1f;
            ElapsedTime = 0f;

            if (levelManager.LoadLevel(dailyIndex))
            {
                SetState(GameState.Playing);
            }
        }

        public void RestartLevel()
        {
            if (levelManager == null)
            {
                return;
            }

            Time.timeScale = 1f;
            ElapsedTime = 0f;

            if (levelManager.RestartLevel())
            {
                SetState(GameState.Playing);
            }
        }

        public void PlayNextLevel()
        {
            if (levelManager == null)
            {
                return;
            }

            if (IsDailyChallengeActive)
            {
                ReturnToMenu();
                return;
            }

            // Interstitial rule: ONLY after a level WIN (never after failure), every 4 wins.
            if (MonetizationManager.Instance != null)
            {
                MonetizationManager.Instance.MaybeShowInterstitialAfterWin(AdvanceAfterWin);
            }
            else
            {
                AdvanceAfterWin();
            }
        }

        private void AdvanceAfterWin()
        {
            if (levelManager.HasNextLevel)
            {
                Time.timeScale = 1f;
                ElapsedTime = 0f;
                levelManager.LoadNextLevel();
                SetState(GameState.Playing);
            }
            else
            {
                ReturnToMenu();
            }
        }

        public void PauseGame()
        {
            if (State != GameState.Playing)
            {
                return;
            }

            Time.timeScale = 0f;
            SetState(GameState.Paused);
        }

        public void ResumeGame()
        {
            if (State != GameState.Paused)
            {
                return;
            }

            Time.timeScale = 1f;
            SetState(GameState.Playing);
        }

        public void ReturnToMenu()
        {
            IsDailyChallengeActive = false;
            Time.timeScale = 1f;
            levelManager?.ClearCurrentLevel();
            SetState(GameState.MainMenu);
        }

        // ---------- Event Handlers ----------

        private void SetState(GameState newState)
        {
            State = newState;

            bool interactive = newState == GameState.Playing;
            if (_hookedLamp != null) _hookedLamp.SetDraggable(interactive);
            if (_hookedSecondLamp != null) _hookedSecondLamp.SetDraggable(interactive);
            if (_hookedPlayer != null) _hookedPlayer.SetControlEnabled(interactive);

            audioManager?.SetMusicDucked(newState == GameState.Paused);
            StateChanged?.Invoke(newState);
        }

        private void HandleLevelLoaded(LevelData data, int index)
        {
            UnhookEntities();

            _hookedLamp = levelManager.CurrentLamp;
            _hookedSecondLamp = levelManager.CurrentSecondLamp;
            _hookedPlayer = levelManager.CurrentPlayer;

            if (_hookedLamp != null)
            {
                _hookedLamp.MoveCountChanged += HandleLampMoveCountChanged;
            }
            if (_hookedSecondLamp != null)
            {
                _hookedSecondLamp.MoveCountChanged += HandleLampMoveCountChanged;
            }
            MovesChanged?.Invoke(CurrentMoves);

            if (_hookedPlayer != null)
            {
                _hookedPlayer.Respawned += HandlePlayerRespawned;
                _hookedPlayer.Jumped += HandlePlayerJumped;
                _hookedPlayer.Landed += HandlePlayerLanded;
            }

            AnalyticsManager.Instance?.TrackLevelStart(data.levelNumber, data.worldName, IsDailyChallengeActive);
        }

        private void UnhookEntities()
        {
            if (_hookedLamp != null)
            {
                _hookedLamp.MoveCountChanged -= HandleLampMoveCountChanged;
                _hookedLamp = null;
            }
            if (_hookedSecondLamp != null)
            {
                _hookedSecondLamp.MoveCountChanged -= HandleLampMoveCountChanged;
                _hookedSecondLamp = null;
            }

            if (_hookedPlayer != null)
            {
                _hookedPlayer.Respawned -= HandlePlayerRespawned;
                _hookedPlayer.Jumped -= HandlePlayerJumped;
                _hookedPlayer.Landed -= HandlePlayerLanded;
                _hookedPlayer = null;
            }
        }

        private void HandleLampMoveCountChanged(int moves)
        {
            int total = CurrentMoves;
            if (moves > 0)
            {
                audioManager?.PlayLampDrop();
                HapticManager.Instance?.PlayLight();
            }
            MovesChanged?.Invoke(total);
        }

        private void HandlePlayerRespawned()
        {
            audioManager?.PlayRespawn();
            HapticManager.Instance?.PlayWarning();
            cameraShake?.Shake();

            if (levelManager != null && levelManager.CurrentLevel != null && _hookedPlayer != null)
            {
                AnalyticsManager.Instance?.TrackRespawn(levelManager.CurrentLevel.levelNumber, _hookedPlayer.LastRespawnReason);
            }
        }

        private void HandlePlayerJumped()
        {
            audioManager?.PlayJump();
            HapticManager.Instance?.PlayLight();
        }

        private void HandlePlayerLanded()
        {
            audioManager?.PlayLand();
            HapticManager.Instance?.PlaySoft();
        }

        private void HandleGoalReached(LevelData level)
        {
            if (State != GameState.Playing)
            {
                return;
            }

            int moves = CurrentMoves;
            float time = ElapsedTime;
            int stars = level.CalculateStars(moves, time);

            if (IsDailyChallengeActive)
            {
                SaveSystem.SaveDailyResult(stars);
            }
            else
            {
                SaveSystem.SaveLevelResult(level.levelNumber, stars, moves, time, levelManager.LevelCount);
            }
            SaveSystem.IncrementCompletedSinceAd();

            audioManager?.PlayGoal();
            HapticManager.Instance?.PlaySuccess();
            AnalyticsManager.Instance?.TrackLevelComplete(level.levelNumber, level.worldName, moves, stars, time, IsDailyChallengeActive);

            var result = new LevelCompletionData
            {
                Level = level,
                LevelIndex = levelManager.CurrentLevelIndex,
                Moves = moves,
                ElapsedTime = time,
                Stars = stars
            };

            SetState(GameState.LevelComplete);
            LevelWon?.Invoke(result);

            Debug.Log($"[Shadow Step] Level {level.levelNumber} complete! Moves={moves}, Time={time:F1}s, Stars={stars}/3");
        }
    }
}
