using System;
using DG.Tweening;
using UnityEngine;

namespace ShadowStep.Core
{
    /// <summary>
    /// Calm, quiet audio manager handling both looping background music (with smooth DOTween
    /// fades & pause ducking) and SFX (with optional AudioClip overrides + procedural fallbacks).
    /// </summary>
    [DisallowMultipleComponent]
    public class AudioManager : MonoBehaviour
    {
        public static AudioManager Instance { get; private set; }

        [Header("Background Music")]
        [Tooltip("Looping background music track (assign any .wav/.ogg/.mp3 to swap anytime).")]
        [SerializeField] private AudioClip musicClip;
        [SerializeField, Range(0f, 1f)] private float musicVolume = 0.24f;
        [SerializeField, Range(0f, 1f)] private float pauseDuckMultiplier = 0.42f;
        [SerializeField, Min(0.05f)] private float musicFadeDuration = 0.45f;

        [Header("SFX Volume")]
        [SerializeField, Range(0f, 1f)] private float sfxVolume = 0.3f;

        [Header("Optional SFX AudioClip Overrides")]
        [SerializeField] private AudioClip buttonClip;
        [SerializeField] private AudioClip jumpClip;
        [SerializeField] private AudioClip landClip;
        [SerializeField] private AudioClip lampDropClip;
        [SerializeField] private AudioClip respawnClip;
        [SerializeField] private AudioClip goalClip;
        [SerializeField] private AudioClip starClip;

        public bool SoundEnabled { get; private set; } = true;
        public bool MusicEnabled { get; private set; } = true;
        public event Action<bool> SoundToggled;
        public event Action<bool> MusicToggled;

        private AudioSource _sfxSource;
        private AudioSource _musicSource;
        private bool _isDucked;
        private Tween _musicFadeTween;

        // Generated calm procedural SFX clips (used when override slots are empty)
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

            _sfxSource = GetComponent<AudioSource>();
            if (_sfxSource == null)
            {
                _sfxSource = gameObject.AddComponent<AudioSource>();
            }
            _sfxSource.playOnAwake = false;
            _sfxSource.loop = false;
            _sfxSource.spatialBlend = 0f;

            _musicSource = gameObject.AddComponent<AudioSource>();
            _musicSource.playOnAwake = false;
            _musicSource.loop = true;
            _musicSource.spatialBlend = 0f;
            _musicSource.ignoreListenerPause = false;
            _musicSource.volume = 0f;

            SoundEnabled = SaveSystem.IsSoundEnabled();
            MusicEnabled = SaveSystem.IsMusicEnabled();
            BuildFallbackClips();
        }

        private void Start()
        {
            if (musicClip != null && MusicEnabled)
            {
                StartMusic(musicClip);
            }
        }

        private void OnDestroy()
        {
            _musicFadeTween?.Kill();
            if (Instance == this)
            {
                Instance = null;
            }
        }

        // ---------- Music Control ----------

        public void ToggleMusic()
        {
            SetMusicEnabled(!MusicEnabled);
        }

        public void SetMusicEnabled(bool enabled)
        {
            MusicEnabled = enabled;
            SaveSystem.SetMusicEnabled(enabled);
            MusicToggled?.Invoke(enabled);

            if (enabled)
            {
                if (musicClip != null)
                {
                    if (!_musicSource.isPlaying)
                    {
                        StartMusic(musicClip);
                    }
                    else
                    {
                        FadeMusicTo(TargetMusicVolume());
                    }
                }
            }
            else
            {
                FadeMusicTo(0f, stopWhenSilent: false);
            }
        }

        public void SetMusicDucked(bool ducked)
        {
            if (_isDucked == ducked) return;
            _isDucked = ducked;

            if (MusicEnabled && _musicSource != null && _musicSource.isPlaying)
            {
                FadeMusicTo(TargetMusicVolume());
            }
        }

        public void SetMusicClip(AudioClip clip)
        {
            musicClip = clip;
            if (clip == null)
            {
                _musicFadeTween?.Kill();
                _musicSource.Stop();
                _musicSource.clip = null;
                return;
            }

            if (MusicEnabled)
            {
                StartMusic(clip);
            }
        }

        private void StartMusic(AudioClip clip)
        {
            if (_musicSource == null || clip == null) return;
            _musicSource.clip = clip;
            _musicSource.volume = 0f;
            _musicSource.Play();
            FadeMusicTo(TargetMusicVolume());
        }

        private float TargetMusicVolume()
        {
            if (!MusicEnabled) return 0f;
            return _isDucked ? musicVolume * pauseDuckMultiplier : musicVolume;
        }

        private void FadeMusicTo(float targetVol, bool stopWhenSilent = false)
        {
            if (_musicSource == null) return;
            _musicFadeTween?.Kill();
            _musicFadeTween = _musicSource.DOFade(targetVol, musicFadeDuration)
                .SetEase(Ease.InOutSine)
                .SetUpdate(true)
                .OnComplete(() =>
                {
                    if (stopWhenSilent && targetVol <= 0.001f && _musicSource != null)
                    {
                        _musicSource.Stop();
                    }
                });
        }

        // ---------- SFX Control ----------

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
            if (!SoundEnabled || clip == null || _sfxSource == null)
            {
                return;
            }

            _sfxSource.pitch = pitch;
            _sfxSource.PlayOneShot(clip, sfxVolume * scale);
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
