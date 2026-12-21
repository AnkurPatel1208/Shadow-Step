using System.Collections.Generic;
using GameAnalyticsSDK;
using UnityEngine;

namespace ShadowStep.Core
{
    /// <summary>
    /// Safe wrapper around GameAnalyticsSDK.
    /// Initializes cleanly (skipping silently if game keys aren't set yet)
    /// and reports progression, respawn, hint, and ad events.
    /// </summary>
    [DisallowMultipleComponent]
    public class AnalyticsManager : MonoBehaviour
    {
        public static AnalyticsManager Instance { get; private set; }

        [SerializeField] private bool logDebugEventsInEditor = true;

        private bool _initialized;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void Start()
        {
            TryInitialize();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void TryInitialize()
        {
            if (_initialized) return;

            try
            {
                var settings = GameAnalytics.SettingsGA;
                if (settings == null || !HasConfiguredKeys(settings))
                {
                    if (logDebugEventsInEditor)
                    {
                        Debug.Log("[AnalyticsManager] GameAnalytics keys not configured yet; running in local log mode.");
                    }
                    return;
                }

                GameAnalytics.Initialize();
                _initialized = true;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[AnalyticsManager] Skipped GameAnalytics init: {ex.Message}");
            }
        }

        private static bool HasConfiguredKeys(GameAnalyticsSDK.Setup.Settings settings)
        {
#if UNITY_ANDROID
            return settings.Platforms != null && settings.Platforms.Count > 0 &&
                   settings.GetGameKey(0) != null && settings.GetGameKey(0).Length > 0 &&
                   settings.GetSecretKey(0) != null && settings.GetSecretKey(0).Length > 0;
#elif UNITY_IOS
            return settings.Platforms != null && settings.Platforms.Count > 0 &&
                   settings.GetGameKey(0) != null && settings.GetGameKey(0).Length > 0 &&
                   settings.GetSecretKey(0) != null && settings.GetSecretKey(0).Length > 0;
#else
            return settings.Platforms != null && settings.Platforms.Count > 0 &&
                   !string.IsNullOrEmpty(settings.GetGameKey(0)) &&
                   !string.IsNullOrEmpty(settings.GetSecretKey(0));
#endif
        }

        public void TrackLevelStart(int levelNumber, string worldName, bool isDaily)
        {
            string mode = isDaily ? "Daily" : "Campaign";
            string lvl = $"L{levelNumber:000}";

            if (_initialized)
            {
                GameAnalytics.NewProgressionEvent(GAProgressionStatus.Start, mode, worldName, lvl);
            }
            else if (logDebugEventsInEditor && Application.isEditor)
            {
                Debug.Log($"[Analytics] Start: {mode}/{worldName}/{lvl}");
            }
        }

        public void TrackLevelComplete(int levelNumber, string worldName, int moves, int stars, float elapsedSeconds, bool isDaily)
        {
            string mode = isDaily ? "Daily" : "Campaign";
            string lvl = $"L{levelNumber:000}";

            if (_initialized)
            {
                var fields = new Dictionary<string, object>
                {
                    { "moves", moves },
                    { "stars", stars },
                    { "time_sec", Mathf.RoundToInt(elapsedSeconds) }
                };
                GameAnalytics.NewProgressionEvent(GAProgressionStatus.Complete, mode, worldName, lvl, stars, fields);
            }
            else if (logDebugEventsInEditor && Application.isEditor)
            {
                Debug.Log($"[Analytics] Complete: {mode}/{worldName}/{lvl} moves={moves} stars={stars} time={elapsedSeconds:F1}s");
            }
        }

        public void TrackRespawn(int levelNumber, string reason)
        {
            string eventId = $"Gameplay:Respawn:{reason}:L{levelNumber:000}";
            if (_initialized)
            {
                GameAnalytics.NewDesignEvent(eventId);
            }
            else if (logDebugEventsInEditor && Application.isEditor)
            {
                Debug.Log($"[Analytics] {eventId}");
            }
        }

        public void TrackHintRequested(int levelNumber)
        {
            string eventId = $"Hint:Requested:L{levelNumber:000}";
            if (_initialized) GameAnalytics.NewDesignEvent(eventId);
            else if (logDebugEventsInEditor && Application.isEditor) Debug.Log($"[Analytics] {eventId}");
        }

        public void TrackHintRewarded(int levelNumber)
        {
            string eventId = $"Hint:Rewarded:L{levelNumber:000}";
            if (_initialized) GameAnalytics.NewDesignEvent(eventId);
            else if (logDebugEventsInEditor && Application.isEditor) Debug.Log($"[Analytics] {eventId}");
        }

        public void TrackAdEvent(GAAdAction action, GAAdType adType, string placement)
        {
            if (_initialized)
            {
                GameAnalytics.NewAdEvent(action, adType, "admob", placement);
            }
            else if (logDebugEventsInEditor && Application.isEditor)
            {
                Debug.Log($"[Analytics] Ad {adType} {action} ({placement})");
            }
        }
    }
}
