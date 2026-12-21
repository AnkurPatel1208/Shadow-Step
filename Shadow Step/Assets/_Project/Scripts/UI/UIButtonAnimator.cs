using DG.Tweening;
using ShadowStep.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ShadowStep.UI
{
    /// <summary>
    /// Smooth DOTween press animation for UI buttons (scales to 0.95 on down,
    /// springs back with Ease.OutBack on release). Works cleanly during Pause (unscaled time).
    /// Also triggers optional click SFX and subtle RichHaptic selection tick.
    /// </summary>
    [DisallowMultipleComponent]
    public class UIButtonAnimator : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        [SerializeField, Range(0.8f, 1f)] private float pressedScale = 0.95f;
        [SerializeField, Min(0.02f)] private float pressDuration = 0.08f;
        [SerializeField, Min(0.04f)] private float releaseDuration = 0.22f;
        [SerializeField] private bool playClickSound = true;
        [SerializeField] private bool playHaptic = true;

        private Vector3 _baseScale = Vector3.one;
        private bool _initialized;

        private void Awake()
        {
            CacheBaseScale();
        }

        private void OnEnable()
        {
            CacheBaseScale();
            transform.DOKill();
            transform.localScale = _baseScale;
        }

        private void OnDisable()
        {
            transform.DOKill();
        }

        private void CacheBaseScale()
        {
            if (!_initialized)
            {
                _baseScale = transform.localScale;
                _initialized = true;
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            CacheBaseScale();
            transform.DOKill();
            transform.DOScale(_baseScale * pressedScale, pressDuration)
                .SetEase(Ease.OutQuad)
                .SetUpdate(true);

            if (playClickSound && AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayButton();
            }

            if (playHaptic && HapticManager.Instance != null)
            {
                HapticManager.Instance.PlaySelection();
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            SpringBack();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            SpringBack();
        }

        private void SpringBack()
        {
            CacheBaseScale();
            transform.DOKill();
            transform.DOScale(_baseScale, releaseDuration)
                .SetEase(Ease.OutBack)
                .SetUpdate(true);
        }
    }
}
