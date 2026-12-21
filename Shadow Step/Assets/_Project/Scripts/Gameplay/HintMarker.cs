using DG.Tweening;
using UnityEngine;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// Pulsing gold target ring shown at a verified hintLampPosition after a rewarded hint ad.
    /// Automatically fades out and removes itself once the matching lamp moves close.
    /// </summary>
    [DisallowMultipleComponent]
    public class HintMarker : MonoBehaviour
    {
        [SerializeField] private SpriteRenderer ringRenderer;
        [SerializeField] private SpriteRenderer coreDotRenderer;
        [SerializeField] private float clearDistance = 0.55f;

        private LampController _targetLamp;
        private Sequence _pulseSeq;
        private bool _dismissing;

        public void Initialize(LampController targetLamp, Sprite ringSprite, Sprite dotSprite, Material unlitMat)
        {
            _targetLamp = targetLamp;

            if (ringRenderer == null)
            {
                var ringGO = new GameObject("HintRing");
                ringGO.transform.SetParent(transform, false);
                ringRenderer = ringGO.AddComponent<SpriteRenderer>();
                ringRenderer.sprite = ringSprite;
                ringRenderer.sharedMaterial = unlitMat;
                ringRenderer.sortingLayerName = "Lamp";
                ringRenderer.sortingOrder = 4;
                ringRenderer.color = new Color(0.91f, 0.60f, 0.11f, 0.95f); // Crisp amber-gold visible on parchment
            }

            if (coreDotRenderer == null)
            {
                var dotGO = new GameObject("HintDot");
                dotGO.transform.SetParent(transform, false);
                dotGO.transform.localScale = Vector3.one * 0.28f;
                coreDotRenderer = dotGO.AddComponent<SpriteRenderer>();
                coreDotRenderer.sprite = dotSprite;
                coreDotRenderer.sharedMaterial = unlitMat;
                coreDotRenderer.sortingLayerName = "Lamp";
                coreDotRenderer.sortingOrder = 5;
                coreDotRenderer.color = new Color(1f, 0.78f, 0.20f, 0.85f);
            }

            transform.localScale = Vector3.zero;
            transform.DOScale(1.22f, 0.35f).SetEase(Ease.OutBack).OnComplete(StartPulse);
        }

        private void StartPulse()
        {
            if (_dismissing || this == null) return;

            _pulseSeq = DOTween.Sequence();
            _pulseSeq.Append(transform.DOScale(1.42f, 0.65f).SetEase(Ease.InOutSine));
            _pulseSeq.Join(ringRenderer.DOFade(0.55f, 0.65f).SetEase(Ease.InOutSine));
            _pulseSeq.Append(transform.DOScale(1.16f, 0.65f).SetEase(Ease.InOutSine));
            _pulseSeq.Join(ringRenderer.DOFade(1.0f, 0.65f).SetEase(Ease.InOutSine));
            _pulseSeq.SetLoops(-1);
        }

        private void Update()
        {
            if (_dismissing || _targetLamp == null) return;

            if (Vector2.Distance(_targetLamp.Position, transform.position) <= clearDistance)
            {
                Dismiss();
            }
        }

        public void Dismiss()
        {
            if (_dismissing) return;
            _dismissing = true;

            _pulseSeq?.Kill();
            transform.DOKill();
            if (ringRenderer != null) ringRenderer.DOFade(0f, 0.25f);
            if (coreDotRenderer != null) coreDotRenderer.DOFade(0f, 0.25f);
            transform.DOScale(1.6f, 0.25f).SetEase(Ease.OutQuad).OnComplete(() => Destroy(gameObject));
        }

        private void OnDestroy()
        {
            _pulseSeq?.Kill();
            transform.DOKill();
            if (ringRenderer != null) ringRenderer.DOKill();
            if (coreDotRenderer != null) coreDotRenderer.DOKill();
        }
    }
}
