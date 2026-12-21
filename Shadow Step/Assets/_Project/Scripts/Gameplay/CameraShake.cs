using UnityEngine;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// Subtle, drift-free screen shake helper attached to the fixed Main Camera.
    /// </summary>
    [DisallowMultipleComponent]
    public class CameraShake : MonoBehaviour
    {
        [SerializeField] private float defaultIntensity = 0.14f;
        [SerializeField] private float defaultDuration = 0.18f;

        private Vector3 _basePosition;
        private float _timer;
        private float _duration;
        private float _intensity;

        private void Awake()
        {
            _basePosition = transform.position;
        }

        public void Shake()
        {
            Shake(defaultIntensity, defaultDuration);
        }

        public void Shake(float intensity, float duration)
        {
            _intensity = Mathf.Max(_intensity, intensity);
            _duration = Mathf.Max(0.01f, duration);
            _timer = _duration;
        }

        private void LateUpdate()
        {
            if (_timer <= 0f)
            {
                return;
            }

            _timer -= Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (_timer <= 0f)
            {
                _intensity = 0f;
                transform.position = _basePosition;
                return;
            }

            float damper = _timer / _duration;
            Vector2 offset = Random.insideUnitCircle * (_intensity * damper);
            transform.position = new Vector3(
                _basePosition.x + offset.x,
                _basePosition.y + offset.y,
                _basePosition.z
            );
        }
    }
}
