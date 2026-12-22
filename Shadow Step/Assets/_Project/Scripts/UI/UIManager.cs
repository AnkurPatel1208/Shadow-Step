using System.Collections;
using DG.Tweening;
using ShadowStep.Core;
using ShadowStep.Gameplay;
using ShadowStep.Levels;
using ShadowStep.Monetization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ShadowStep.UI
{
    /// <summary>
    /// Orchestrates all Shadow Step UI screens: Main Menu (with animated lamp hero),
    /// Level Select grid, Settings modal, minimal In-Game HUD + touch buttons,
    /// Pause panel, Win panel (slide-up + popping stars), and smooth screen fades.
    /// </summary>
    [DisallowMultipleComponent]
    public class UIManager : MonoBehaviour
    {
        [Header("Core References")]
        [SerializeField] private GameManager gameManager;
        [SerializeField] private LevelManager levelManager;
        [SerializeField] private AudioManager audioManager;

        [Header("Panels")]
        [SerializeField] private GameObject mainMenuPanel;
        [SerializeField] private GameObject levelSelectPanel;
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private GameObject hudPanel;
        [SerializeField] private GameObject pausePanel;
        [SerializeField] private GameObject winPanel;
        [SerializeField] private RectTransform winCardTransform;

        [Header("Screen Fade")]
        [SerializeField] private CanvasGroup fadeOverlay;
        [SerializeField, Min(0.05f)] private float fadeDuration = 0.2f;

        [Header("Main Menu Hero Animation")]
        [SerializeField] private RectTransform menuLampTransform;
        [SerializeField] private RectTransform menuLampGlowTransform;
        [SerializeField] private RectTransform menuShadowTransform;

        [Header("Main Menu Buttons & Icons")]
        [SerializeField] private Button menuPlayButton;
        [SerializeField] private Button menuDailyButton;
        [SerializeField] private TMP_Text menuDailyLabel;
        [SerializeField] private Button menuLevelsButton;
        [SerializeField] private Button menuSoundButton;
        [SerializeField] private Button menuSettingsButton;
        [SerializeField] private Image menuSoundIcon;

        [Header("Level Select (10 Worlds Horizontal Carousel)")]
        [SerializeField] private Button levelSelectBackButton;
        [SerializeField] private TMP_Text totalStarsText;
        [SerializeField] private TMP_Text worldTitleText;
        [SerializeField] private TMP_Text worldStarsText;
        [SerializeField] private Button prevWorldButton;
        [SerializeField] private Button nextWorldButton;
        [SerializeField] private WorldCarouselUI worldCarousel;
        [SerializeField] private Transform worldPagesContainer;
        [SerializeField] private Transform worldDotsContainer;
        [SerializeField] private Image[] worldDotImages;
        [SerializeField] private GameObject worldLockBanner;
        [SerializeField] private TMP_Text worldLockText;
        [SerializeField] private Transform levelGridContainer; // fallback if carousel unused
        [SerializeField] private LevelCardUI levelCardPrefab;
        [SerializeField] private Color activeDotColor = new Color(0.169f, 0.165f, 0.353f, 1f);
        [SerializeField] private Color inactiveDotColor = new Color(0.75f, 0.69f, 0.60f, 0.55f);

        [Header("Settings")]
        [SerializeField] private Button settingsCloseButton;
        [SerializeField] private Button settingsSoundButton;
        [SerializeField] private Image settingsSoundIcon;
        [SerializeField] private TMP_Text settingsSoundLabel;
        [SerializeField] private Button settingsMusicButton;
        [SerializeField] private TMP_Text settingsMusicLabel;
        [SerializeField] private Button settingsHapticsButton;
        [SerializeField] private TMP_Text settingsHapticsLabel;
        [SerializeField] private Button settingsResetButton;
        [SerializeField] private TMP_Text settingsResetLabel;
        [SerializeField] private Button settingsPrivacyButton;
        [SerializeField] private Button settingsPrivacyChoicesButton;
        [SerializeField] private GameObject settingsPrivacyDivider;
        [SerializeField] private string privacyPolicyUrl = "https://ankurpatel1208.github.io/shadow-step-privacy/";

        [Header("In-Game HUD")]
        [SerializeField] private Button hudPauseButton;
        [SerializeField] private Button hudHintButton;
        [SerializeField] private TMP_Text hudLevelText;
        [SerializeField] private TMP_Text hudMovesText;
        [SerializeField] private HoldButton leftButton;
        [SerializeField] private HoldButton rightButton;
        [SerializeField] private HoldButton jumpButton;

        [Header("Pause Panel")]
        [SerializeField] private Button pauseResumeButton;
        [SerializeField] private Button pauseRestartButton;
        [SerializeField] private Button pauseMenuButton;
        [SerializeField] private Button pauseSoundButton;
        [SerializeField] private Image pauseSoundIcon;
        [SerializeField] private TMP_Text pauseSoundLabel;

        [Header("Win Panel")]
        [SerializeField] private TMP_Text winTitleText;
        [SerializeField] private TMP_Text winStatsText;
        [SerializeField] private Image[] winStarImages;
        [SerializeField] private Button winNextButton;
        [SerializeField] private TMP_Text winNextLabel;
        [SerializeField] private Button winReplayButton;
        [SerializeField] private Button winMenuButton;

        [Header("Shared Sprites & Colors")]
        [SerializeField] private Sprite soundOnSprite;
        [SerializeField] private Sprite soundOffSprite;
        [SerializeField] private Sprite filledStarSprite;
        [SerializeField] private Sprite outlineStarSprite;
        [SerializeField] private Color filledStarColor = new Color(1f, 0.824f, 0.247f, 1f);  // #FFD23F
        [SerializeField] private Color emptyStarColor = new Color(0.75f, 0.69f, 0.60f, 1f);

        private PlayerController _hookedPlayer;
        private Vector2 _menuLampBasePos;
        private Vector3 _menuGlowBaseScale = Vector3.one;
        private Vector2 _winCardTargetPos;
        private bool _resetConfirmPending;
        private Coroutine _transitionRoutine;
        private Coroutine _winRoutine;

        private void Awake()
        {
            if (gameManager == null) gameManager = FindAnyObjectByType<GameManager>();
            if (levelManager == null) levelManager = FindAnyObjectByType<LevelManager>();
            if (audioManager == null) audioManager = FindAnyObjectByType<AudioManager>();

            if (menuLampTransform != null) _menuLampBasePos = menuLampTransform.anchoredPosition;
            if (menuLampGlowTransform != null) _menuGlowBaseScale = menuLampGlowTransform.localScale;
            if (winCardTransform != null) _winCardTargetPos = winCardTransform.anchoredPosition;

            BindButtons();
        }

        private static readonly string[] WorldNames =
        {
            "Dawn", "Garden", "Cave", "Tower", "Bridge",
            "Mirror", "Gears", "Drift", "Dusk", "Midnight"
        };

        private void OnEnable()
        {
            if (gameManager != null)
            {
                gameManager.StateChanged += HandleStateChanged;
                gameManager.MovesChanged += HandleMovesChanged;
                gameManager.LevelWon += HandleLevelWon;
            }

            if (levelManager != null)
            {
                levelManager.LevelLoaded += HandleLevelLoaded;
            }

            if (audioManager != null)
            {
                audioManager.SoundToggled += HandleSoundToggled;
                audioManager.MusicToggled += HandleMusicToggled;
            }

            if (HapticManager.Instance != null)
            {
                HapticManager.Instance.HapticsToggled += HandleHapticsToggled;
            }

            if (worldCarousel != null)
            {
                worldCarousel.PageChanged += HandleWorldPageChanged;
            }

            BindHoldButtons();
        }

        private void OnDisable()
        {
            if (gameManager != null)
            {
                gameManager.StateChanged -= HandleStateChanged;
                gameManager.MovesChanged -= HandleMovesChanged;
                gameManager.LevelWon -= HandleLevelWon;
            }

            if (levelManager != null)
            {
                levelManager.LevelLoaded -= HandleLevelLoaded;
            }

            if (audioManager != null)
            {
                audioManager.SoundToggled -= HandleSoundToggled;
                audioManager.MusicToggled -= HandleMusicToggled;
            }

            if (HapticManager.Instance != null)
            {
                HapticManager.Instance.HapticsToggled -= HandleHapticsToggled;
            }

            if (worldCarousel != null)
            {
                worldCarousel.PageChanged -= HandleWorldPageChanged;
            }

            StopWinRoutine();
            if (fadeOverlay != null) fadeOverlay.DOKill();
            UnbindHoldButtons();
        }

        private void Start()
        {
            UpdateSoundVisuals(audioManager != null ? audioManager.SoundEnabled : SaveSystem.IsSoundEnabled());
            UpdateMusicVisuals(audioManager != null ? audioManager.MusicEnabled : SaveSystem.IsMusicEnabled());
            UpdateHapticsVisuals(HapticManager.Instance != null ? HapticManager.Instance.HapticsEnabled : SaveSystem.IsHapticsEnabled());
            SetFadeAlpha(0f);

            if (gameManager != null)
            {
                ApplyStateInstant(gameManager.State);
            }
            else
            {
                ShowOnly(mainMenuPanel);
            }
        }

        private void Update()
        {
            AnimateMenuHero();
        }

        private void BindButtons()
        {
            if (menuPlayButton != null) menuPlayButton.onClick.AddListener(OnMenuPlayClicked);
            if (menuDailyButton != null) menuDailyButton.onClick.AddListener(OnDailyChallengeClicked);
            if (menuLevelsButton != null) menuLevelsButton.onClick.AddListener(OnMenuLevelsClicked);
            if (menuSoundButton != null) menuSoundButton.onClick.AddListener(OnSoundToggleClicked);
            if (menuSettingsButton != null) menuSettingsButton.onClick.AddListener(OnSettingsOpenClicked);

            if (levelSelectBackButton != null) levelSelectBackButton.onClick.AddListener(OnLevelSelectBackClicked);
            if (prevWorldButton != null) prevWorldButton.onClick.AddListener(() => worldCarousel?.PreviousPage());
            if (nextWorldButton != null) nextWorldButton.onClick.AddListener(() => worldCarousel?.NextPage());

            if (settingsCloseButton != null) settingsCloseButton.onClick.AddListener(OnSettingsCloseClicked);
            if (settingsSoundButton != null) settingsSoundButton.onClick.AddListener(OnSoundToggleClicked);
            if (settingsMusicButton != null) settingsMusicButton.onClick.AddListener(OnMusicToggleClicked);
            if (settingsHapticsButton != null) settingsHapticsButton.onClick.AddListener(OnHapticsToggleClicked);
            if (settingsResetButton != null) settingsResetButton.onClick.AddListener(OnResetProgressClicked);
            if (settingsPrivacyButton != null) settingsPrivacyButton.onClick.AddListener(OnPrivacyPolicyClicked);
            if (settingsPrivacyChoicesButton != null) settingsPrivacyChoicesButton.onClick.AddListener(OnPrivacyChoicesClicked);

            if (hudPauseButton != null) hudPauseButton.onClick.AddListener(OnPauseClicked);
            if (hudHintButton != null) hudHintButton.onClick.AddListener(OnHintClicked);

            if (pauseResumeButton != null) pauseResumeButton.onClick.AddListener(OnResumeClicked);
            if (pauseRestartButton != null) pauseRestartButton.onClick.AddListener(OnRestartClicked);
            if (pauseMenuButton != null) pauseMenuButton.onClick.AddListener(OnMenuClicked);
            if (pauseSoundButton != null) pauseSoundButton.onClick.AddListener(OnSoundToggleClicked);

            if (winNextButton != null) winNextButton.onClick.AddListener(OnWinNextClicked);
            if (winReplayButton != null) winReplayButton.onClick.AddListener(OnRestartClicked);
            if (winMenuButton != null) winMenuButton.onClick.AddListener(OnMenuClicked);
        }

        private void BindHoldButtons()
        {
            if (leftButton != null)
            {
                leftButton.Pressed += OnLeftPressed;
                leftButton.Released += OnLeftReleased;
            }
            if (rightButton != null)
            {
                rightButton.Pressed += OnRightPressed;
                rightButton.Released += OnRightReleased;
            }
            if (jumpButton != null)
            {
                jumpButton.Pressed += OnJumpPressed;
                jumpButton.Released += OnJumpReleased;
            }
        }

        private void UnbindHoldButtons()
        {
            if (leftButton != null)
            {
                leftButton.Pressed -= OnLeftPressed;
                leftButton.Released -= OnLeftReleased;
            }
            if (rightButton != null)
            {
                rightButton.Pressed -= OnRightPressed;
                rightButton.Released -= OnRightReleased;
            }
            if (jumpButton != null)
            {
                jumpButton.Pressed -= OnJumpPressed;
                jumpButton.Released -= OnJumpReleased;
            }
        }

        // ---------- Button Actions ----------

        private void OnMenuPlayClicked()
        {
            if (levelManager == null || gameManager == null || levelManager.LevelCount == 0)
            {
                return;
            }

            int unlocked = SaveSystem.GetUnlockedLevel();
            int index = Mathf.Clamp(unlocked - 1, 0, levelManager.LevelCount - 1);
            RunWithFade(() => gameManager.StartLevel(index));
        }

        private void OnDailyChallengeClicked()
        {
            if (levelManager == null || gameManager == null || levelManager.LevelCount == 0)
            {
                return;
            }

            RunWithFade(() => gameManager.StartDailyChallenge());
        }

        private void OnMenuLevelsClicked()
        {
            RunWithFade(() =>
            {
                PopulateLevelGrid();
                ShowOnly(levelSelectPanel);
            });
        }

        private void OnLevelSelectBackClicked()
        {
            RunWithFade(() => ShowOnly(mainMenuPanel));
        }

        private void OnSettingsOpenClicked()
        {
            _resetConfirmPending = false;
            if (settingsResetLabel != null) settingsResetLabel.text = "Reset Progress";
            UpdateMusicVisuals(audioManager != null ? audioManager.MusicEnabled : SaveSystem.IsMusicEnabled());
            UpdateHapticsVisuals(HapticManager.Instance != null ? HapticManager.Instance.HapticsEnabled : SaveSystem.IsHapticsEnabled());
            UpdatePrivacyChoicesVisibility();
            if (settingsPanel != null)
            {
                settingsPanel.SetActive(true);
                PopModalCard(settingsPanel.transform.Find("SafeArea/Card") as RectTransform);
            }
        }

        private void OnMusicToggleClicked()
        {
            if (audioManager != null)
            {
                audioManager.ToggleMusic();
            }
            else
            {
                bool next = !SaveSystem.IsMusicEnabled();
                SaveSystem.SetMusicEnabled(next);
                UpdateMusicVisuals(next);
            }
        }

        private void OnHapticsToggleClicked()
        {
            if (HapticManager.Instance != null)
            {
                HapticManager.Instance.ToggleHaptics();
            }
            else
            {
                bool next = !SaveSystem.IsHapticsEnabled();
                SaveSystem.SetHapticsEnabled(next);
                UpdateHapticsVisuals(next);
            }
        }

        private void OnPrivacyPolicyClicked()
        {
            if (!string.IsNullOrEmpty(privacyPolicyUrl))
            {
                Application.OpenURL(privacyPolicyUrl);
            }
        }

        private void OnPrivacyChoicesClicked()
        {
            MonetizationManager.Instance?.ShowPrivacyOptionsForm(_ => UpdatePrivacyChoicesVisibility());
        }

        private void UpdatePrivacyChoicesVisibility()
        {
            bool show = MonetizationManager.Instance != null && MonetizationManager.Instance.IsPrivacyOptionsRequired;

            if (settingsPrivacyChoicesButton != null)
            {
                settingsPrivacyChoicesButton.gameObject.SetActive(show);
            }

            if (settingsPrivacyDivider != null)
            {
                settingsPrivacyDivider.SetActive(show);
            }

            if (settingsPrivacyButton != null)
            {
                var rt = settingsPrivacyButton.GetComponent<RectTransform>();
                if (rt != null)
                {
                    rt.anchoredPosition = new Vector2(show ? -168f : 0f, rt.anchoredPosition.y);
                }
            }
        }

        private void OnHintClicked()
        {
            MonetizationManager.Instance?.RequestHint();
        }

        private void OnSettingsCloseClicked()
        {
            _resetConfirmPending = false;
            if (settingsPanel != null) settingsPanel.SetActive(false);
        }

        private void OnResetProgressClicked()
        {
            if (!_resetConfirmPending)
            {
                _resetConfirmPending = true;
                if (settingsResetLabel != null) settingsResetLabel.text = "Tap Again to Reset";
                return;
            }

            _resetConfirmPending = false;
            SaveSystem.ResetAllProgress();
            if (settingsResetLabel != null) settingsResetLabel.text = "Progress Cleared";
            PopulateLevelGrid();
        }

        private void OnSoundToggleClicked()
        {
            if (audioManager != null)
            {
                audioManager.ToggleSound();
            }
            else
            {
                bool next = !SaveSystem.IsSoundEnabled();
                SaveSystem.SetSoundEnabled(next);
                UpdateSoundVisuals(next);
            }
        }

        private void OnPauseClicked() => gameManager?.PauseGame();
        private void OnResumeClicked() => gameManager?.ResumeGame();

        private void OnRestartClicked()
        {
            StopWinRoutine();
            RunWithFade(() => gameManager?.RestartLevel());
        }

        private void OnMenuClicked()
        {
            StopWinRoutine();
            RunWithFade(() => gameManager?.ReturnToMenu());
        }

        private void OnWinNextClicked()
        {
            StopWinRoutine();
            if (levelManager != null && levelManager.HasNextLevel)
            {
                RunWithFade(() => gameManager?.PlayNextLevel());
            }
            else
            {
                RunWithFade(() =>
                {
                    gameManager?.ReturnToMenu();
                    PopulateLevelGrid();
                    ShowOnly(levelSelectPanel);
                });
            }
        }

        private void OnLevelCardSelected(int levelIndex)
        {
            RunWithFade(() => gameManager?.StartLevel(levelIndex));
        }

        // ---------- Touch HUD Actions ----------

        private void OnLeftPressed() => _hookedPlayer?.SetMoveLeftHeld(true);
        private void OnLeftReleased() => _hookedPlayer?.SetMoveLeftHeld(false);
        private void OnRightPressed() => _hookedPlayer?.SetMoveRightHeld(true);
        private void OnRightReleased() => _hookedPlayer?.SetMoveRightHeld(false);
        private void OnJumpPressed() => _hookedPlayer?.PressJump();
        private void OnJumpReleased() => _hookedPlayer?.ReleaseJump();

        // ---------- State & Events ----------

        private void HandleStateChanged(GameState state)
        {
            ApplyStateInstant(state);
        }

        private void ApplyStateInstant(GameState state)
        {
            switch (state)
            {
                case GameState.MainMenu:
                    StopWinRoutine();
                    UpdateDailyButtonVisuals();
                    ShowOnly(mainMenuPanel);
                    break;

                case GameState.Playing:
                    StopWinRoutine();
                    ShowOnly(hudPanel);
                    break;

                case GameState.Paused:
                    if (hudPanel != null) hudPanel.SetActive(true);
                    if (pausePanel != null)
                    {
                        pausePanel.SetActive(true);
                        PopModalCard(pausePanel.transform.Find("SafeArea/Card") as RectTransform);
                    }
                    if (winPanel != null) winPanel.SetActive(false);
                    break;

                case GameState.LevelComplete:
                    if (hudPanel != null) hudPanel.SetActive(false);
                    if (pausePanel != null) pausePanel.SetActive(false);
                    break;
            }
        }

        private void HandleLevelLoaded(LevelData data, int index)
        {
            _hookedPlayer = levelManager != null ? levelManager.CurrentPlayer : null;

            if (hudLevelText != null)
            {
                bool isDaily = gameManager != null && gameManager.IsDailyChallengeActive;
                hudLevelText.text = isDaily ? $"Daily - L{data.levelNumber}" : $"L{data.levelNumber} - {data.worldName}";
            }

            HandleMovesChanged(0);
        }

        private void HandleMovesChanged(int moves)
        {
            if (hudMovesText != null)
            {
                hudMovesText.text = $"Moves {moves}";
            }
        }

        private void HandleSoundToggled(bool enabled)
        {
            UpdateSoundVisuals(enabled);
        }

        private void HandleMusicToggled(bool enabled)
        {
            UpdateMusicVisuals(enabled);
        }

        private void UpdateMusicVisuals(bool enabled)
        {
            if (settingsMusicLabel != null)
            {
                settingsMusicLabel.text = enabled ? "Music: ON" : "Music: OFF";
            }
        }

        private void HandleHapticsToggled(bool enabled)
        {
            UpdateHapticsVisuals(enabled);
        }

        private void UpdateHapticsVisuals(bool enabled)
        {
            if (settingsHapticsLabel != null)
            {
                settingsHapticsLabel.text = enabled ? "Vibration: ON" : "Vibration: OFF";
            }
        }

        private static void PopModalCard(RectTransform card)
        {
            if (card == null) return;
            card.DOKill();
            card.localScale = Vector3.one * 0.88f;
            card.DOScale(1f, 0.24f).SetEase(Ease.OutBack).SetUpdate(true);
        }

        private void HandleLevelWon(LevelCompletionData result)
        {
            StopWinRoutine();
            _winRoutine = StartCoroutine(PlayWinSequence(result));
        }

        private void ShowOnly(GameObject target)
        {
            if (mainMenuPanel != null) mainMenuPanel.SetActive(target == mainMenuPanel);
            if (levelSelectPanel != null) levelSelectPanel.SetActive(target == levelSelectPanel);
            if (settingsPanel != null) settingsPanel.SetActive(false);
            if (hudPanel != null) hudPanel.SetActive(target == hudPanel);
            if (pausePanel != null) pausePanel.SetActive(false);
            if (winPanel != null) winPanel.SetActive(target == winPanel);
        }

        private void UpdateSoundVisuals(bool enabled)
        {
            Sprite icon = enabled ? soundOnSprite : soundOffSprite;
            string label = enabled ? "Sound: ON" : "Sound: OFF";

            if (menuSoundIcon != null && icon != null) menuSoundIcon.sprite = icon;
            if (settingsSoundIcon != null && icon != null) settingsSoundIcon.sprite = icon;
            if (pauseSoundIcon != null && icon != null) pauseSoundIcon.sprite = icon;

            if (settingsSoundLabel != null) settingsSoundLabel.text = label;
            if (pauseSoundLabel != null) pauseSoundLabel.text = label;
        }

        private void UpdateDailyButtonVisuals()
        {
            if (menuDailyLabel == null) return;
            bool done = SaveSystem.IsDailyCompletedToday();
            int streak = SaveSystem.GetDailyStreak();
            if (done)
            {
                menuDailyLabel.text = streak > 1 ? $"Daily Done ({streak}d)" : "Daily Done!";
            }
            else
            {
                menuDailyLabel.text = streak > 0 ? $"Daily Challenge ({streak}d)" : "Daily Challenge";
            }
        }

        // ---------- Level Select (10 World Horizontal Pages) ----------

        public void PopulateLevelGrid()
        {
            if (levelCardPrefab == null || levelManager == null)
            {
                return;
            }

            int totalCount = levelManager.LevelCount;
            int totalStars = SaveSystem.GetTotalStars(totalCount);
            int unlockedLevel = SaveSystem.GetUnlockedLevel();

            if (totalStarsText != null)
            {
                totalStarsText.text = $"{totalStars} / {totalCount * 3}";
            }

            // If horizontal world pages are wired, populate each world page (20 cards each in 4x5 grid)
            if (worldPagesContainer != null && worldPagesContainer.childCount > 0)
            {
                int pageCount = worldPagesContainer.childCount;
                for (int w = 0; w < pageCount; w++)
                {
                    Transform pageGrid = worldPagesContainer.GetChild(w).Find("Grid");
                    if (pageGrid == null) continue;

                    for (int i = pageGrid.childCount - 1; i >= 0; i--)
                    {
                        Destroy(pageGrid.GetChild(i).gameObject);
                    }

                    int worldIndex1Based = w + 1;
                    bool worldUnlocked = SaveSystem.IsWorldUnlocked(worldIndex1Based, totalCount);

                    for (int i = 0; i < totalCount; i++)
                    {
                        LevelData data = levelManager.GetLevel(i);
                        if (data == null || data.worldIndex != worldIndex1Based) continue;

                        bool levelUnlocked = worldUnlocked && (data.levelNumber <= unlockedLevel || data.levelNumber == (w * 20 + 1));
                        int stars = SaveSystem.GetStars(data.levelNumber);

                        LevelCardUI card = Instantiate(levelCardPrefab, pageGrid);
                        card.gameObject.SetActive(true);
                        card.Configure(i, data.levelNumber, levelUnlocked, stars, OnLevelCardSelected, data.isMiniBoss);
                    }
                }

                if (worldCarousel != null)
                {
                    Canvas.ForceUpdateCanvases();
                    worldCarousel.UpdatePageLayout(instant: true);

                    // Jump cleanly to the highest unlocked world's page when opening Level Select
                    int activeWorldPage = 0;
                    for (int w = 1; w <= pageCount; w++)
                    {
                        if (SaveSystem.IsWorldUnlocked(w, totalCount)) activeWorldPage = w - 1;
                    }
                    worldCarousel.SetPage(activeWorldPage, instant: true);
                    HandleWorldPageChanged(activeWorldPage);
                }
                return;
            }

            // Fallback single grid
            if (levelGridContainer == null) return;
            for (int i = levelGridContainer.childCount - 1; i >= 0; i--)
            {
                Destroy(levelGridContainer.GetChild(i).gameObject);
            }
            for (int i = 0; i < totalCount; i++)
            {
                LevelData data = levelManager.GetLevel(i);
                if (data == null) continue;
                bool isUnlocked = data.levelNumber <= unlockedLevel;
                int stars = SaveSystem.GetStars(data.levelNumber);
                LevelCardUI card = Instantiate(levelCardPrefab, levelGridContainer);
                card.gameObject.SetActive(true);
                card.Configure(i, data.levelNumber, isUnlocked, stars, OnLevelCardSelected, data.isMiniBoss);
            }
        }

        private void HandleWorldPageChanged(int pageIndex)
        {
            if (levelManager == null) return;

            int world1 = pageIndex + 1;
            int totalCount = levelManager.LevelCount;
            int totalStars = SaveSystem.GetTotalStars(totalCount);
            int reqStars = SaveSystem.GetRequiredStarsForWorld(world1);
            bool unlocked = totalStars >= reqStars;

            string wName = (pageIndex >= 0 && pageIndex < WorldNames.Length) ? WorldNames[pageIndex] : $"World {world1}";
            if (worldTitleText != null)
            {
                worldTitleText.text = $"World {world1} - {wName}";
            }

            int worldStars = 0;
            int worldMaxStars = 0;
            for (int i = 0; i < totalCount; i++)
            {
                LevelData d = levelManager.GetLevel(i);
                if (d != null && d.worldIndex == world1)
                {
                    worldMaxStars += 3;
                    worldStars += SaveSystem.GetStars(d.levelNumber);
                }
            }
            if (worldStarsText != null)
            {
                worldStarsText.text = $"{worldStars} / {worldMaxStars} Stars";
            }

            if (worldLockBanner != null)
            {
                worldLockBanner.SetActive(!unlocked);
                if (!unlocked && worldLockText != null)
                {
                    worldLockText.text = $"Unlock at {reqStars} Stars ({totalStars}/{reqStars})";
                }
            }

            if (prevWorldButton != null) prevWorldButton.interactable = pageIndex > 0;
            if (nextWorldButton != null && worldCarousel != null) nextWorldButton.interactable = pageIndex < worldCarousel.PageCount - 1;

            if (worldDotImages != null)
            {
                for (int i = 0; i < worldDotImages.Length; i++)
                {
                    if (worldDotImages[i] == null) continue;
                    bool active = i == pageIndex;
                    worldDotImages[i].color = active ? activeDotColor : inactiveDotColor;
                    worldDotImages[i].rectTransform.localScale = active ? Vector3.one * 1.35f : Vector3.one;
                }
            }
        }

        // ---------- Animations ----------

        private void AnimateMenuHero()
        {
            if (mainMenuPanel == null || !mainMenuPanel.activeInHierarchy || menuLampTransform == null)
            {
                return;
            }

            float t = Time.unscaledTime;
            float offsetX = Mathf.Sin(t * 0.9f) * 68f;
            float offsetY = Mathf.Sin(t * 1.8f) * 14f;
            menuLampTransform.anchoredPosition = _menuLampBasePos + new Vector2(offsetX, offsetY);

            if (menuLampGlowTransform != null)
            {
                float pulse = 1f + Mathf.Sin(t * 2.4f) * 0.08f;
                menuLampGlowTransform.localScale = _menuGlowBaseScale * pulse;
            }

            // Gently tilt the decorative UI shadow opposite the swaying lamp
            if (menuShadowTransform != null)
            {
                float tilt = Mathf.Sin(t * 0.9f) * 9f;
                menuShadowTransform.localRotation = Quaternion.Euler(0f, 0f, tilt);
            }
        }

        private Sequence _winSequence;
        private Tween _fadeTween;

        private IEnumerator PlayWinSequence(LevelCompletionData result)
        {
            if (winPanel == null)
            {
                yield break;
            }

            if (winTitleText != null)
            {
                winTitleText.text = $"Level {result.Level.levelNumber} Complete!";
            }

            if (winStatsText != null)
            {
                winStatsText.text = $"Moves: {result.Moves}   •   Time: {result.ElapsedTime:F1}s";
            }

            if (winNextLabel != null)
            {
                if (gameManager != null && gameManager.IsDailyChallengeActive)
                    winNextLabel.text = "Done";
                else
                    winNextLabel.text = (levelManager != null && levelManager.HasNextLevel) ? "Next" : "Levels";
            }

            // Prepare stars (hidden scaled to 0 before popping in)
            if (winStarImages != null)
            {
                for (int i = 0; i < winStarImages.Length; i++)
                {
                    if (winStarImages[i] == null) continue;
                    winStarImages[i].transform.DOKill();
                    bool earned = i < result.Stars;
                    winStarImages[i].sprite = earned ? filledStarSprite : outlineStarSprite;
                    winStarImages[i].color = earned ? filledStarColor : emptyStarColor;
                    winStarImages[i].transform.localScale = Vector3.zero;
                }
            }

            winPanel.SetActive(true);

            _winSequence?.Kill();
            _winSequence = DOTween.Sequence().SetUpdate(true);

            // Smooth DOTween slide-up with Ease.OutBack
            if (winCardTransform != null)
            {
                winCardTransform.DOKill();
                Vector2 startPos = _winCardTargetPos + new Vector2(0f, -920f);
                winCardTransform.anchoredPosition = startPos;
                _winSequence.Append(winCardTransform.DOAnchorPos(_winCardTargetPos, 0.40f).SetEase(Ease.OutBack));
            }

            // Pop stars one by one with audio + haptic feedback
            if (winStarImages != null)
            {
                for (int i = 0; i < winStarImages.Length; i++)
                {
                    Image star = winStarImages[i];
                    if (star == null) continue;
                    int starIdx = i;
                    bool earned = i < result.Stars;

                    _winSequence.AppendCallback(() =>
                    {
                        if (earned)
                        {
                            audioManager?.PlayStar(starIdx);
                            HapticManager.Instance?.PlayLight();
                        }
                    });
                    _winSequence.Append(star.transform.DOScale(1f, 0.28f).SetEase(Ease.OutBack));
                    _winSequence.AppendInterval(0.06f);
                }
            }

            yield return null;
            _winRoutine = null;
        }

        private void StopWinRoutine()
        {
            if (_winRoutine != null)
            {
                StopCoroutine(_winRoutine);
                _winRoutine = null;
            }
            _winSequence?.Kill();
            _winSequence = null;
            if (winCardTransform != null) winCardTransform.DOKill();
        }

        private void RunWithFade(System.Action action)
        {
            if (fadeOverlay == null)
            {
                action?.Invoke();
                return;
            }

            if (_transitionRoutine != null)
            {
                StopCoroutine(_transitionRoutine);
                _transitionRoutine = null;
            }
            _fadeTween?.Kill();
            fadeOverlay.DOKill();

            fadeOverlay.blocksRaycasts = true;
            _fadeTween = fadeOverlay.DOFade(1f, fadeDuration)
                .SetEase(Ease.InOutQuad)
                .SetUpdate(true)
                .OnComplete(() =>
                {
                    action?.Invoke();
                    _fadeTween = fadeOverlay.DOFade(0f, fadeDuration)
                        .SetEase(Ease.InOutQuad)
                        .SetUpdate(true)
                        .OnComplete(() => fadeOverlay.blocksRaycasts = false);
                });
        }

        private void SetFadeAlpha(float a)
        {
            if (fadeOverlay != null)
            {
                fadeOverlay.alpha = a;
                fadeOverlay.blocksRaycasts = a > 0.01f;
            }
        }
    }
}
