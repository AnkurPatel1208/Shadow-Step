using RichHaptic;
using RichHaptic.Data;
using UnityEngine;

namespace ShadowStep.Core
{
    /// <summary>
    /// Centralized wrapper over the RichHaptic package with persistent user toggle.
    /// Never throws in Editor or on devices without haptic motors.
    /// </summary>
    [DisallowMultipleComponent]
    public class HapticManager : MonoBehaviour
    {
        public static HapticManager Instance { get; private set; }

        [SerializeField, Range(0f, 1f)] private float outputLevel = 0.85f;

        public bool HapticsEnabled { get; private set; } = true;
        public event System.Action<bool> HapticsToggled;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            HapticsEnabled = SaveSystem.IsHapticsEnabled();
            ApplySettings();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void ToggleHaptics()
        {
            SetHapticsEnabled(!HapticsEnabled);
        }

        public void SetHapticsEnabled(bool enabled)
        {
            HapticsEnabled = enabled;
            SaveSystem.SetHapticsEnabled(enabled);
            ApplySettings();
            HapticsToggled?.Invoke(enabled);

            if (enabled)
            {
                PlaySelection();
            }
        }

        private void ApplySettings()
        {
            Haptics.HapticsEnabled = HapticsEnabled;
            Haptics.OutputLevel = outputLevel;
        }

        public void PlaySelection() => SafePlay(PresetType.Selection);
        public void PlayLight() => SafePlay(PresetType.LightImpact);
        public void PlaySoft() => SafePlay(PresetType.SoftImpact);
        public void PlayMedium() => SafePlay(PresetType.MediumImpact);
        public void PlaySuccess() => SafePlay(PresetType.Success);
        public void PlayWarning() => SafePlay(PresetType.Warning);
        public void PlayFailure() => SafePlay(PresetType.Failure);

        private void SafePlay(PresetType preset)
        {
            if (!HapticsEnabled)
            {
                return;
            }
            Haptics.PlayPreset(preset);
        }
    }
}
