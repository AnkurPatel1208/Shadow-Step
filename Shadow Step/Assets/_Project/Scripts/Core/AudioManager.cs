using System;
using UnityEngine;

namespace ShadowStep.Core
{
    /// <summary>
    /// Calm, quiet audio manager with optional AudioClip slots and clean procedural
    /// fallback tones so SFX work out of the box before final audio assets are added.
    /// </summary>
    [DisallowMultipleComponent]
    public class AudioManager : MonoBehaviour
    {
        public static AudioManager Instance { get; private set; }

        [Header("Volume")]
        [SerializeField, Range(0f, 1f)] private float sfxVolume = 0.3f;

        [Header("Optional AudioClip Overrides")]
        [SerializeField] private AudioClip buttonClip;
        [SerializeField] private AudioClip jumpClip;
        [SerializeField] private AudioClip landClip;
        [SerializeField] private AudioClip lampDropClip;
        [SerializeField] private AudioClip respawnClip;
        [SerializeField] private AudioClip goalClip;
        [SerializeField] private AudioClip starClip;

        public bool SoundEnabled { get; private set; } = true;
        public event Action<bool> SoundToggled;

        private AudioSource _source;

        // Generated calm procedural clips (used when override slots are empty)
        private AudioClip _procButton;
        private AudioClip _procJump;
        private AudioClip _procLand;
        private AudioClip _procLampDrop;
        private AudioClip _procRespawn;
        private AudioClip _procGoal;
        private AudioClip _procStar;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            _source = GetComponent<AudioSource>();
            if (_source == null)
            {
                _source = gameObject.AddComponent<AudioSource>();
            }
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;

            SoundEnabled = SaveSystem.IsSoundEnabled();
            BuildFallbackClips();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void ToggleSound()
        {
            SetSoundEnabled(!SoundEnabled);
        }

        public void SetSoundEnabled(bool enabled)
        {
            SoundEnabled = enabled;
            SaveSystem.SetSoundEnabled(enabled);
            SoundToggled?.Invoke(enabled);
        }

        public void PlayButton() => PlayOneShot(buttonClip != null ? buttonClip : _procButton, 0.5f, 1f);
        public void PlayJump() => PlayOneShot(jumpClip != null ? jumpClip : _procJump, 0.55f, 1f);
        public void PlayLand() => PlayOneShot(landClip != null ? landClip : _procLand, 0.35f, 1f);
        public void PlayLampDrop() => PlayOneShot(lampDropClip != null ? lampDropClip : _procLampDrop, 0.45f, 1f);
        public void PlayRespawn() => PlayOneShot(respawnClip != null ? respawnClip : _procRespawn, 0.6f, 1f);
        public void PlayGoal() => PlayOneShot(goalClip != null ? goalClip : _procGoal, 0.85f, 1f);

        public void PlayStar(int starIndex)
        {
            float pitch = 1f + starIndex * 0.14f;
            PlayOneShot(starClip != null ? starClip : _procStar, 0.7f, pitch);
        }

        private void PlayOneShot(AudioClip clip, float scale, float pitch)
        {
            if (!SoundEnabled || clip == null || _source == null)
            {
                return;
            }

            _source.pitch = pitch;
            _source.PlayOneShot(clip, sfxVolume * scale);
        }

        private void BuildFallbackClips()
        {
            _procButton = CreateTone("SFX_Button", 520f, 620f, 0.06f, 0.35f);
            _procJump = CreateTone("SFX_Jump", 290f, 520f, 0.11f, 0.3f);
            _procLand = CreateTone("SFX_Land", 150f, 85f, 0.07f, 0.25f);
            _procLampDrop = CreateTone("SFX_LampDrop", 420f, 360f, 0.08f, 0.22f);
            _procRespawn = CreateTone("SFX_Respawn", 260f, 110f, 0.20f, 0.35f);
            _procStar = CreateTone("SFX_Star", 660f, 880f, 0.16f, 0.35f);
            _procGoal = CreateChime("SFX_Goal", new[] { 523.25f, 659.25f, 783.99f }, 0.48f, 0.38f);
        }

        private static AudioClip CreateTone(string name, float startFreq, float endFreq, float duration, float amplitude)
        {
            const int sampleRate = 22050;
            int samples = Mathf.Max(1, Mathf.RoundToInt(sampleRate * duration));
            float[] data = new float[samples];
            float phase = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                float freq = Mathf.Lerp(startFreq, endFreq, t);
                phase += (2f * Mathf.PI * freq) / sampleRate;

                // Soft attack & exponential decay for a calm, non-harsh feel
                float attack = Mathf.Clamp01(t / 0.08f);
                float decay = Mathf.Pow(1f - t, 1.8f);
                data[i] = Mathf.Sin(phase) * amplitude * attack * decay;
            }

            AudioClip clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateChime(string name, float[] freqs, float duration, float amplitude)
        {
            const int sampleRate = 22050;
            int samples = Mathf.Max(1, Mathf.RoundToInt(sampleRate * duration));
            float[] data = new float[samples];
            float noteGap = 0.09f;

            for (int n = 0; n < freqs.Length; n++)
            {
                int startSample = Mathf.RoundToInt(n * noteGap * sampleRate);
                float phase = 0f;
                for (int i = startSample; i < samples; i++)
                {
                    float localT = (float)(i - startSample) / Mathf.Max(1, samples - startSample);
                    phase += (2f * Mathf.PI * freqs[n]) / sampleRate;
                    float attack = Mathf.Clamp01(localT / 0.04f);
                    float decay = Mathf.Pow(1f - localT, 2.2f);
                    data[i] += Mathf.Sin(phase) * (amplitude / freqs.Length) * 1.4f * attack * decay;
                }
            }

            AudioClip clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
