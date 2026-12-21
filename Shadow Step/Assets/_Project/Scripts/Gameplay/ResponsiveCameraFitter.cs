using UnityEngine;

namespace ShadowStep.Gameplay
{
    /// <summary>
    /// Dynamically adjusts an orthographic camera so the full playable world width AND height
    /// always remain visible across every phone and tablet aspect ratio (e.g. 9:22, 9:20, 9:19.5, 9:16, 3:4).
    /// Prevents levels from ever getting cut off horizontally on tall/narrow devices.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public class ResponsiveCameraFitter : MonoBehaviour
    {
        [Header("Guaranteed Visible World Bounds")]
        [Tooltip("Minimum visible width in world units (widest blocks across all 200 levels sit in [-4.30, +4.27]).")]
        [SerializeField, Min(4f)] private float minVisibleWidth = 9.4f;

        [Tooltip("Minimum visible height in world units.")]
        [SerializeField, Min(6f)] private float minVisibleHeight = 16.0f;

        [Tooltip("Optional vertical offset applied when extra height appears on tall screens " +
                 "(positive shifts camera slightly down so gameplay sits clear of top HUD).")]
        [SerializeField] private float extraHeightOffsetRatio = 0f;

        private Camera _cam;
        private int _lastPixelW;
        private int _lastPixelH;
        private float _lastMinW;
        private float _lastMinH;
        private float _baseY;
        private bool _baseYCaptured;

        private void Awake()
        {
            _cam = GetComponent<Camera>();
            _baseY = transform.position.y;
            _baseYCaptured = true;
            Apply();
        }

        private void OnEnable()
        {
            if (_cam == null) _cam = GetComponent<Camera>();
            if (!_baseYCaptured)
            {
                _baseY = transform.position.y;
                _baseYCaptured = true;
            }
            Apply();
        }

        private void LateUpdate()
        {
            if (_cam == null) return;

            if (_cam.pixelWidth != _lastPixelW ||
                _cam.pixelHeight != _lastPixelH ||
                !Mathf.Approximately(minVisibleWidth, _lastMinW) ||
                !Mathf.Approximately(minVisibleHeight, _lastMinH))
            {
                Apply();
            }
        }

        public void Apply()
        {
            if (_cam == null) _cam = GetComponent<Camera>();
            if (_cam == null || !_cam.orthographic) return;

            int pw = _cam.pixelWidth;
            int ph = _cam.pixelHeight;
            if (pw <= 0 || ph <= 0) return;

            _lastPixelW = pw;
            _lastPixelH = ph;
            _lastMinW = minVisibleWidth;
            _lastMinH = minVisibleHeight;

            float aspect = (float)pw / ph;
            float orthoByHeight = minVisibleHeight * 0.5f;
            float orthoByWidth = (minVisibleWidth * 0.5f) / Mathf.Max(0.1f, aspect);
            float targetOrtho = Mathf.Max(orthoByHeight, orthoByWidth);

            _cam.orthographicSize = targetOrtho;

            if (extraHeightOffsetRatio != 0f && _baseYCaptured)
            {
                float extraHalfH = Mathf.Max(0f, targetOrtho - orthoByHeight);
                Vector3 p = transform.position;
                p.y = _baseY + extraHalfH * extraHeightOffsetRatio;
                transform.position = p;
            }
        }
    }
}
