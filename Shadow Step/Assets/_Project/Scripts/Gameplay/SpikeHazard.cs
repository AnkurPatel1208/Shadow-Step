using UnityEngine;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// Light-sensitive spike hazard (World 10: Midnight).
    /// Lethal while exposed to light; safe and visibly muted when covered by any solid shadow.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Collider2D))]
    public class SpikeHazard : MonoBehaviour
    {
        [SerializeField] private SpriteRenderer spriteRenderer;
        [SerializeField] private LayerMask shadowLayerMask;
        [SerializeField] private Color litHazardColor = new Color(0.86f, 0.25f, 0.22f, 1f);
        [SerializeField] private Color shadedSafeColor = new Color(0.28f, 0.26f, 0.44f, 0.52f);

        public bool IsSafeInShadow { get; private set; }

        private Collider2D _trigger;
        private Vector3 _baseScale = Vector3.one;

        private void Awake()
        {
            _trigger = GetComponent<Collider2D>();
            _trigger.isTrigger = true;
            _baseScale = transform.localScale;
            if (shadowLayerMask.value == 0)
            {
                shadowLayerMask = LayerMask.GetMask("Shadow");
            }
            if (spriteRenderer == null)
            {
                spriteRenderer = GetComponentInChildren<SpriteRenderer>();
            }
        }

        private void Update()
        {
            Vector2 checkPt = (Vector2)transform.position + (Vector2)(transform.up * 0.08f);
            IsSafeInShadow = Physics2D.OverlapPoint(checkPt, shadowLayerMask) != null;

            if (spriteRenderer != null)
            {
                Color targetColor = IsSafeInShadow ? shadedSafeColor : litHazardColor;
                spriteRenderer.color = Color.Lerp(spriteRenderer.color, targetColor, 1f - Mathf.Exp(-14f * Time.deltaTime));
            }

            // Accessibility cue (shape/size change, not color alone): spikes retract gently when shaded!
            Vector3 targetScale = IsSafeInShadow
                ? new Vector3(_baseScale.x, _baseScale.y * 0.45f, _baseScale.z)
                : _baseScale;
            transform.localScale = Vector3.Lerp(transform.localScale, targetScale, 1f - Mathf.Exp(-14f * Time.deltaTime));
        }

        private void OnTriggerStay2D(Collider2D other)
        {
            if (IsSafeInShadow)
            {
                return;
            }

            PlayerController player = other.GetComponentInParent<PlayerController>();
            if (player != null && !player.IsRespawning)
            {
                player.TriggerRespawn("spike");
            }
        }
    }
}
