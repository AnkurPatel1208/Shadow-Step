using UnityEngine;

namespace ShadowStep.Core
{
    /// <summary>
    /// Lightweight PlayerPrefs persistence for Shadow Step progress, stars,
    /// best moves/time, audio preference, and future monetization flags.
    /// </summary>
    public static class SaveSystem
    {
        private const string KeyUnlockedLevel = "ShadowStep_UnlockedLevel";
        private const string KeySoundEnabled = "ShadowStep_SoundEnabled";
        private const string KeyMusicEnabled = "ShadowStep_MusicEnabled";
        private const string KeyHapticsEnabled = "ShadowStep_HapticsEnabled";
        private const string KeyCompletedSinceAd = "ShadowStep_CompletedSinceAd";
        private const string KeyDailyLastDate = "ShadowStep_DailyLastDate";
        private const string KeyDailyStreak = "ShadowStep_DailyStreak";
        private const string KeyDailyLastStars = "ShadowStep_DailyLastStars";

        // Cumulative stars required to unlock Worlds 1..10 (600 total stars across 200 levels).
        public static readonly int[] WorldStarThresholds =
        {
            0, 15, 35, 60, 90, 120, 155, 190, 230, 270
        };

        public static int GetRequiredStarsForWorld(int worldIndex1Based)
        {
            int idx = Mathf.Clamp(worldIndex1Based - 1, 0, WorldStarThresholds.Length - 1);
            return WorldStarThresholds[idx];
        }

        public static bool IsWorldUnlocked(int worldIndex1Based, int totalLevels)
        {
            if (worldIndex1Based <= 1) return true;
            return GetTotalStars(totalLevels) >= GetRequiredStarsForWorld(worldIndex1Based);
        }

        public static string GetTodayKey()
        {
            return System.DateTime.UtcNow.ToString("yyyyMMdd");
        }

        /// <summary>
        /// Deterministically selects one level index from World 5 onward (level 81..totalLevels)
        /// based on today's UTC date so every player receives the same daily puzzle.
        /// </summary>
        public static int GetDailyChallengeLevelIndex(int totalLevels)
        {
            if (totalLevels <= 0) return 0;
            int minIndex = Mathf.Min(80, totalLevels - 1); // World 5 starts at level 81 (index 80)
            int span = Mathf.Max(1, totalLevels - minIndex);

            System.DateTime d = System.DateTime.UtcNow;
            unchecked
            {
                int seed = d.Year * 10000 + d.Month * 100 + d.Day;
                int hash = seed * 73856093 ^ (seed >> 3) * 19349663;
                int offset = Mathf.Abs(hash) % span;
                return minIndex + offset;
            }
        }

        public static bool IsDailyCompletedToday()
        {
            return PlayerPrefs.GetString(KeyDailyLastDate, string.Empty) == GetTodayKey();
        }

        public static int GetDailyStreak()
        {
            return Mathf.Max(0, PlayerPrefs.GetInt(KeyDailyStreak, 0));
        }

        public static int GetDailyTodayStars()
        {
            return IsDailyCompletedToday() ? Mathf.Clamp(PlayerPrefs.GetInt(KeyDailyLastStars, 0), 0, 3) : 0;
        }

        public static void SaveDailyResult(int stars)
        {
            string today = GetTodayKey();
            string prev = PlayerPrefs.GetString(KeyDailyLastDate, string.Empty);

            if (prev != today)
            {
                string yesterday = System.DateTime.UtcNow.AddDays(-1).ToString("yyyyMMdd");
                int streak = (prev == yesterday) ? GetDailyStreak() + 1 : 1;
                PlayerPrefs.SetInt(KeyDailyStreak, streak);
                PlayerPrefs.SetString(KeyDailyLastDate, today);
                PlayerPrefs.SetInt(KeyDailyLastStars, Mathf.Clamp(stars, 1, 3));
            }
            else if (stars > PlayerPrefs.GetInt(KeyDailyLastStars, 0))
            {
                PlayerPrefs.SetInt(KeyDailyLastStars, Mathf.Clamp(stars, 1, 3));
            }

            PlayerPrefs.Save();
        }

        private static string StarsKey(int levelNumber) => $"ShadowStep_LevelStars_{levelNumber}";
        private static string BestMovesKey(int levelNumber) => $"ShadowStep_LevelBestMoves_{levelNumber}";
        private static string BestTimeKey(int levelNumber) => $"ShadowStep_LevelBestTime_{levelNumber}";

        public static int GetUnlockedLevel()
        {
            return Mathf.Max(1, PlayerPrefs.GetInt(KeyUnlockedLevel, 1));
        }

        public static void UnlockUpTo(int levelNumber)
        {
            if (levelNumber > GetUnlockedLevel())
            {
                PlayerPrefs.SetInt(KeyUnlockedLevel, levelNumber);
                PlayerPrefs.Save();
            }
        }

        public static int GetStars(int levelNumber)
        {
            return Mathf.Clamp(PlayerPrefs.GetInt(StarsKey(levelNumber), 0), 0, 3);
        }

        public static int GetBestMoves(int levelNumber)
        {
            return PlayerPrefs.GetInt(BestMovesKey(levelNumber), -1);
        }

        public static float GetBestTime(int levelNumber)
        {
            return PlayerPrefs.GetFloat(BestTimeKey(levelNumber), -1f);
        }

        public static int GetTotalStars(int levelCount)
        {
            int total = 0;
            for (int i = 1; i <= levelCount; i++)
            {
                total += GetStars(i);
            }
            return total;
        }

        /// <summary>
        /// Stores the best star rating, lowest lamp moves, and fastest completion time.
        /// Also unlocks the next level.
        /// </summary>
        public static void SaveLevelResult(int levelNumber, int stars, int moves, float elapsedSeconds, int maxLevels)
        {
            int prevStars = GetStars(levelNumber);
            if (stars > prevStars)
            {
                PlayerPrefs.SetInt(StarsKey(levelNumber), Mathf.Clamp(stars, 1, 3));
            }

            int prevMoves = GetBestMoves(levelNumber);
            if (prevMoves < 0 || moves < prevMoves)
            {
                PlayerPrefs.SetInt(BestMovesKey(levelNumber), moves);
            }

            float prevTime = GetBestTime(levelNumber);
            if (prevTime < 0f || elapsedSeconds < prevTime)
            {
                PlayerPrefs.SetFloat(BestTimeKey(levelNumber), elapsedSeconds);
            }

            int nextLevel = Mathf.Min(maxLevels, levelNumber + 1);
            if (nextLevel > GetUnlockedLevel())
            {
                PlayerPrefs.SetInt(KeyUnlockedLevel, nextLevel);
            }

            PlayerPrefs.Save();
        }

        public static bool IsSoundEnabled()
        {
            return PlayerPrefs.GetInt(KeySoundEnabled, 1) == 1;
        }

        public static void SetSoundEnabled(bool enabled)
        {
            PlayerPrefs.SetInt(KeySoundEnabled, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static bool IsMusicEnabled()
        {
            return PlayerPrefs.GetInt(KeyMusicEnabled, 1) == 1;
        }

        public static void SetMusicEnabled(bool enabled)
        {
            PlayerPrefs.SetInt(KeyMusicEnabled, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static bool IsHapticsEnabled()
        {
            return PlayerPrefs.GetInt(KeyHapticsEnabled, 1) == 1;
        }

        public static void SetHapticsEnabled(bool enabled)
        {
            PlayerPrefs.SetInt(KeyHapticsEnabled, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static int GetCompletedSinceAd()
        {
            return PlayerPrefs.GetInt(KeyCompletedSinceAd, 0);
        }

        public static int IncrementCompletedSinceAd()
        {
            int count = PlayerPrefs.GetInt(KeyCompletedSinceAd, 0) + 1;
            PlayerPrefs.SetInt(KeyCompletedSinceAd, count);
            PlayerPrefs.Save();
            return count;
        }

        public static void ResetCompletedSinceAd()
        {
            PlayerPrefs.SetInt(KeyCompletedSinceAd, 0);
            PlayerPrefs.Save();
        }

        public static void ResetAllProgress()
        {
            bool sound = IsSoundEnabled();
            bool music = IsMusicEnabled();
            bool haptics = IsHapticsEnabled();
            PlayerPrefs.DeleteAll();
            SetSoundEnabled(sound);
            SetMusicEnabled(music);
            SetHapticsEnabled(haptics);
            PlayerPrefs.Save();
        }
    }
}
