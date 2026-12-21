using System;

namespace ShadowStep.Monetization
{
    /// <summary>
    /// Swappable advertising abstraction so AdMob can be replaced by LevelPlay or another SDK cleanly.
    /// </summary>
    public interface IAdsService
    {
        bool IsInitialized { get; }
        bool IsRewardedReady { get; }
        bool IsInterstitialReady { get; }

        void Initialize();

        /// <summary>
        /// Shows a rewarded hint ad. Callback receives true iff the user earned the reward.
        /// </summary>
        void ShowRewardedHint(Action<bool> onComplete);

        /// <summary>
        /// Shows an interstitial ad if available.
        /// Callback always executes once flow completes (even if skipped/unavailable).
        /// </summary>
        void ShowInterstitial(Action onClosed);
    }
}
