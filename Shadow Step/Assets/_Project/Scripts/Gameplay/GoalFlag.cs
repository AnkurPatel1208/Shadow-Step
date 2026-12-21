using System;
using UnityEngine;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// End-of-level goal flag. Triggers once when touched by the player,
    /// plays celebratory particles, and emits GoalReached.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Collider2D))]
    public class GoalFlag : MonoBehaviour
    {
        [Header("Visuals & Polish")]
        [Tooltip("Optional child transform for the pennant cloth so it waves gently.")]
        [SerializeField] private Transform pennantTransform;
        [SerializeField] private float waveSpeed = 3.2f;
        [SerializeField] private float waveAngle = 6f;

        [Tooltip("Optional particle burst played when the player touches the flag.")]
        [SerializeField] private ParticleSystem celebrationParticles;

        public bool IsReached { get; private set; }

        /// <summary>Raised once when the player reaches the flag.</summary>
        public event Action GoalReached;

        private Collider2D _triggerCollider;
        private Quaternion _basePennantRotation = Quaternion.identity;

        private void Awake()
        {
            _triggerCollider = GetComponent<Collider2D>();
            _triggerCollider.isTrigger = true;

            if (pennantTransform != null)
            {
                _basePennantRotation = pennantTransform.localRotation;
            }
        }

        private void Update()
        {
            if (pennantTransform != null)
            {
                float mult = IsReached ? 2.2f : 1f;
                float angle = Mathf.Sin(Time.time * waveSpeed * mult) * waveAngle;
                pennantTransform.localRotation = _basePennantRotation * Quaternion.Euler(0f, 0f, angle);
            }
        }

        public void ResetFlag()
        {
            IsReached = false;
            if (_triggerCollider != null)
            {
                _triggerCollider.enabled = true;
            }
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (IsReached)
            {
                return;
            }

            if (other.GetComponentInParent<PlayerController>() != null)
            {
                IsReached = true;
                if (celebrationParticles != null)
                {
                    celebrationParticles.Play();
                }

                GoalReached?.Invoke();
            }
        }
    }
}
