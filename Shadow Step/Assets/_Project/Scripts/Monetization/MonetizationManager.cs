using System;
using ShadowStep.Core;
using ShadowStep.Levels;
using UnityEngine;

namespace ShadowStep.Monetization
{
    /// <summary>
    /// Coordinates rewarded hints and frequency-capped interstitials
    /// (every 4 level wins, NEVER after a failure). Ads-only monetization via IAdsService.
    /// </summary>
    [DisallowMultipleComponent]
    public class MonetizationManager : MonoBehaviour
    {
        public static MonetizationManager Instance { get; private set; }

        [Header("AdMob Unit IDs (defaults are Google official TEST IDs)")]
        [SerializeField] private string androidRewardedAdUnitId = AdMobAdsService.DefaultAndroidRewardedId;
        [SerializeField] private string iosRewardedAdUnitId = AdMobAdsService.DefaultIosRewardedId;
        [SerializeField] private string androidInterstitialAdUnitId = AdMobAdsService.DefaultAndroidInterstitialId;
        [SerializeField] private string iosInterstitialAdUnitId = AdMobAdsService.DefaultIosInterstitialId;

        [Header("Rules")]
        [SerializeField, Min(1)] private int winsPerInterstitial = 4;
        [SerializeField] private bool simulateRewardInEditorIfUnavailable = true;

        [Header("References")]
        [SerializeField] private LevelManager levelManager;

        public IAdsService AdsService { get; private set; }
        public bool IsPrivacyOptionsRequired =>
            AdsService is AdMobAdsService admob && admob.IsPrivacyOptionsRequired;

        public void ShowPrivacyOptionsForm(Action<string> onClosed = null)
        {
            if (AdsService is AdMobAdsService admob)
            {
                admob.ShowPrivacyOptionsForm(onClosed);
            }
            else
            {
                onClosed?.Invoke(null);
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            if (levelManager == null) levelManager = FindAnyObjectByType<LevelManager>();

            AdsService = new AdMobAdsService(
                androidRewardedAdUnitId,
                iosRewardedAdUnitId,
                androidInterstitialAdUnitId,
                iosInterstitialAdUnitId,
                simulateRewardInEditorIfUnavailable);
        }

        private void Start()
        {
            AdsService?.Initialize();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Requests a rewarded hint ad; if earned, displays pulsing amber-gold HintMarker(s)
        /// at the current level's verified hintLampPosition (and 2nd lamp if present).
        /// </summary>
        public void RequestHint(Action<bool> onComplete = null)
        {
            LevelData level = levelManager != null ? levelManager.CurrentLevel : null;
            if (level == null)
            {
                onComplete?.Invoke(false);
                return;
            }

            AnalyticsManager.Instance?.TrackHintRequested(level.levelNumber);

            if (AdsService == null)
            {
                onComplete?.Invoke(false);
                return;
            }

            AdsService.ShowRewardedHint(earned =>
            {
                if (earned)
                {
                    AnalyticsManager.Instance?.TrackHintRewarded(level.levelNumber);
                    HapticManager.Instance?.PlayLight();
                    levelManager?.ShowHintMarkers();
                }
                onComplete?.Invoke(earned);
            });
        }

        /// <summary>
        /// Called ONLY when advancing after a level WIN (never after failure/respawn/restart).
        /// Shows an interstitial every 4 completed levels.
        /// </summary>
        public void MaybeShowInterstitialAfterWin(Action onContinue)
        {
            if (AdsService == null)
            {
                onContinue?.Invoke();
                return;
            }

            int completed = SaveSystem.GetCompletedSinceAd();
            if (completed >= winsPerInterstitial)
            {
                SaveSystem.ResetCompletedSinceAd();
                AdsService.ShowInterstitial(onContinue);
            }
            else
            {
                onContinue?.Invoke();
            }
        }
    }
}
