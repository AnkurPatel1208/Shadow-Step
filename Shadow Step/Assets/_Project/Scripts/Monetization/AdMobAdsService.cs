using System;
using GameAnalyticsSDK;
using GoogleMobileAds.Api;
using GoogleMobileAds.Common;
using ShadowStep.Core;
using UnityEngine;

namespace ShadowStep.Monetization
{
    /// <summary>
    /// Google Mobile Ads (v11.7.0) implementation of IAdsService.
    /// Uses Google's official TEST ad unit IDs by default — replace with live IDs before store release.
    /// Reports all ad events to AnalyticsManager.
    /// </summary>
    public sealed class AdMobAdsService : IAdsService
    {
        // Google's official sample/test ad unit IDs (safe for development & testing)
        public const string DefaultAndroidRewardedId = "ca-app-pub-3940256099942544/5224354917";
        public const string DefaultIosRewardedId = "ca-app-pub-3940256099942544/1712485313";
        public const string DefaultAndroidInterstitialId = "ca-app-pub-3940256099942544/1033173712";
        public const string DefaultIosInterstitialId = "ca-app-pub-3940256099942544/4411468910";

        private readonly string _rewardedUnitId;
        private readonly string _interstitialUnitId;
        private readonly bool _simulateRewardInEditorIfUnavailable;

        private RewardedAd _rewardedAd;
        private InterstitialAd _interstitialAd;
        private bool _isLoadingRewarded;
        private bool _isLoadingInterstitial;

        public bool IsInitialized { get; private set; }
        public bool IsRewardedReady => _rewardedAd != null && _rewardedAd.CanShowAd();
        public bool IsInterstitialReady => _interstitialAd != null && _interstitialAd.CanShowAd();

        public AdMobAdsService(
            string androidRewardedId,
            string iosRewardedId,
            string androidInterstitialId,
            string iosInterstitialId,
            bool simulateRewardInEditorIfUnavailable = true)
        {
#if UNITY_IOS
            _rewardedUnitId = string.IsNullOrEmpty(iosRewardedId) ? DefaultIosRewardedId : iosRewardedId;
            _interstitialUnitId = string.IsNullOrEmpty(iosInterstitialId) ? DefaultIosInterstitialId : iosInterstitialId;
#else
            _rewardedUnitId = string.IsNullOrEmpty(androidRewardedId) ? DefaultAndroidRewardedId : androidRewardedId;
            _interstitialUnitId = string.IsNullOrEmpty(androidInterstitialId) ? DefaultAndroidInterstitialId : androidInterstitialId;
#endif
            _simulateRewardInEditorIfUnavailable = simulateRewardInEditorIfUnavailable;
        }

        public void Initialize()
        {
            if (IsInitialized) return;

            try
            {
                MobileAdsEventExecutor.Initialize();
                MobileAds.Initialize(_ =>
                {
                    MobileAdsEventExecutor.ExecuteInUpdate(() =>
                    {
                        IsInitialized = true;
                        LoadRewarded();
                        LoadInterstitial();
                    });
                });
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AdMobAdsService] Failed to initialize MobileAds: {ex.Message}");
            }
        }

        public void ShowRewardedHint(Action<bool> onComplete)
        {
            if (IsRewardedReady)
            {
                bool earned = false;
                RewardedAd activeAd = _rewardedAd;
                _rewardedAd = null;

                activeAd.OnAdFullScreenContentClosed += () => MobileAdsEventExecutor.ExecuteInUpdate(() =>
                {
                    activeAd.Destroy();
                    LoadRewarded();
                    onComplete?.Invoke(earned);
                });

                activeAd.OnAdFullScreenContentFailed += error => MobileAdsEventExecutor.ExecuteInUpdate(() =>
                {
                    Debug.LogWarning($"[AdMobAdsService] Rewarded show failed: {error.GetMessage()}");
                    AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.FailedShow, GAAdType.RewardedVideo, "hint");
                    activeAd.Destroy();
                    LoadRewarded();
                    onComplete?.Invoke(false);
                });

                activeAd.OnAdClicked += () => MobileAdsEventExecutor.ExecuteInUpdate(() =>
                    AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.Clicked, GAAdType.RewardedVideo, "hint"));

                AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.Show, GAAdType.RewardedVideo, "hint");
                activeAd.Show(_ => MobileAdsEventExecutor.ExecuteInUpdate(() =>
                {
                    earned = true;
                    AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.RewardReceived, GAAdType.RewardedVideo, "hint");
                }));
                return;
            }

            LoadRewarded();

            if (Application.isEditor && _simulateRewardInEditorIfUnavailable)
            {
                Debug.Log("[AdMobAdsService] Editor fallback: simulated rewarded hint completed.");
                AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.RewardReceived, GAAdType.RewardedVideo, "hint_editor_sim");
                onComplete?.Invoke(true);
                return;
            }

            AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.FailedShow, GAAdType.RewardedVideo, "hint");
            onComplete?.Invoke(false);
        }

        public void ShowInterstitial(Action onClosed)
        {
            if (IsInterstitialReady)
            {
                InterstitialAd activeAd = _interstitialAd;
                _interstitialAd = null;

                activeAd.OnAdFullScreenContentClosed += () => MobileAdsEventExecutor.ExecuteInUpdate(() =>
                {
                    activeAd.Destroy();
                    LoadInterstitial();
                    onClosed?.Invoke();
                });

                activeAd.OnAdFullScreenContentFailed += error => MobileAdsEventExecutor.ExecuteInUpdate(() =>
                {
                    Debug.LogWarning($"[AdMobAdsService] Interstitial show failed: {error.GetMessage()}");
                    AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.FailedShow, GAAdType.Interstitial, "level_advance");
                    activeAd.Destroy();
                    LoadInterstitial();
                    onClosed?.Invoke();
                });

                activeAd.OnAdClicked += () => MobileAdsEventExecutor.ExecuteInUpdate(() =>
                    AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.Clicked, GAAdType.Interstitial, "level_advance"));

                AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.Show, GAAdType.Interstitial, "level_advance");
                activeAd.Show();
                return;
            }

            LoadInterstitial();
            onClosed?.Invoke();
        }

        private void LoadRewarded()
        {
            if (_isLoadingRewarded || IsRewardedReady) return;
            _isLoadingRewarded = true;

            AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.Request, GAAdType.RewardedVideo, "hint");
            var request = new AdRequest();
            RewardedAd.Load(_rewardedUnitId, request, (ad, error) => MobileAdsEventExecutor.ExecuteInUpdate(() =>
            {
                _isLoadingRewarded = false;
                if (error != null || ad == null)
                {
                    Debug.Log($"[AdMobAdsService] Rewarded load unavailable: {error?.GetMessage()}");
                    return;
                }

                _rewardedAd = ad;
                AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.Loaded, GAAdType.RewardedVideo, "hint");
            }));
        }

        private void LoadInterstitial()
        {
            if (_isLoadingInterstitial || IsInterstitialReady) return;
            _isLoadingInterstitial = true;

            AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.Request, GAAdType.Interstitial, "level_advance");
            var request = new AdRequest();
            InterstitialAd.Load(_interstitialUnitId, request, (ad, error) => MobileAdsEventExecutor.ExecuteInUpdate(() =>
            {
                _isLoadingInterstitial = false;
                if (error != null || ad == null)
                {
                    Debug.Log($"[AdMobAdsService] Interstitial load unavailable: {error?.GetMessage()}");
                    return;
                }

                _interstitialAd = ad;
                AnalyticsManager.Instance?.TrackAdEvent(GAAdAction.Loaded, GAAdType.Interstitial, "level_advance");
            }));
        }
    }
}
