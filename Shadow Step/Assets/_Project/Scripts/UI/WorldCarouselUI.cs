using System;
using DG.Tweening;
using ShadowStep.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ShadowStep.UI
{
    /// <summary>
    /// Smooth DOTween horizontal swipe/button paged container for the 10 world pages
    /// in Level Select. Dynamically resizes every page to match the live viewport width
    /// across all phone and tablet aspect ratios (never bleeds or clips).
    /// </summary>
    [DisallowMultipleComponent]
    public class WorldCarouselUI : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        [SerializeField] private RectTransform pagesContainer;
        [SerializeField] private float pageWidth = 1080f;
        [SerializeField] private int pageCount = 10;
        [SerializeField] private float snapDuration = 0.34f;
        [SerializeField] private float swipeThreshold = 110f;

        public int CurrentPage { get; private set; }
        public int PageCount => pageCount;
        public event Action<int> PageChanged;

        private RectTransform _viewportRect;
        private bool _dragging;
        private float _dragStartPointerX;
        private float _dragStartContainerX;

        private void Awake()
        {
            _viewportRect = GetComponent<RectTransform>();
            UpdatePageLayout(instant: true);
        }

        private void Start()
        {
            UpdatePageLayout(instant: true);
        }

        private void OnRectTransformDimensionsChange()
        {
            if (isActiveAndEnabled && !_dragging)
            {
                UpdatePageLayout(instant: true);
            }
        }

        public void Configure(int totalPages, float width)
        {
            pageCount = Mathf.Max(1, totalPages);
            pageWidth = Mathf.Max(100f, width);
            CurrentPage = Mathf.Clamp(CurrentPage, 0, pageCount - 1);
            ApplyPageSizes(pageWidth);
            SnapInstant(CurrentPage);
        }

        public void UpdatePageLayout(bool instant)
        {
            if (_viewportRect == null) _viewportRect = GetComponent<RectTransform>();
            if (_viewportRect == null || pagesContainer == null) return;

            float w = _viewportRect.rect.width;
            if (w < 100f) return;

            if (Mathf.Abs(w - pageWidth) > 0.5f)
            {
                pageWidth = w;
            }

            if (pagesContainer.childCount > 0)
            {
                pageCount = pagesContainer.childCount;
            }

            ApplyPageSizes(pageWidth);
            if (instant && !_dragging)
            {
                SnapInstant(CurrentPage);
            }
        }

        private void ApplyPageSizes(float width)
        {
            if (pagesContainer == null) return;

            pagesContainer.sizeDelta = new Vector2(width * pageCount, pagesContainer.sizeDelta.y);
            for (int i = 0; i < pagesContainer.childCount; i++)
            {
                RectTransform child = pagesContainer.GetChild(i) as RectTransform;
                if (child == null) continue;
                child.anchorMin = new Vector2(0f, 0f);
                child.anchorMax = new Vector2(0f, 1f);
                child.pivot = new Vector2(0f, 0.5f);
                child.anchoredPosition = new Vector2(i * width, 0f);
                child.sizeDelta = new Vector2(width, 0f);
            }
        }

        public void SetPage(int pageIndex, bool instant = false)
        {
            UpdatePageLayout(instant: false);
            int clamped = Mathf.Clamp(pageIndex, 0, Mathf.Max(0, pageCount - 1));
            bool changed = clamped != CurrentPage;
            CurrentPage = clamped;

            if (instant)
            {
                SnapInstant(CurrentPage);
            }
            else
            {
                AnimateToCurrent();
                if (changed)
                {
                    HapticManager.Instance?.PlaySelection();
                }
            }

            if (changed || instant)
            {
                PageChanged?.Invoke(CurrentPage);
            }
        }

        public void NextPage() => SetPage(CurrentPage + 1);
        public void PreviousPage() => SetPage(CurrentPage - 1);

        private void SnapInstant(int page)
        {
            if (pagesContainer != null)
            {
                pagesContainer.DOKill();
                pagesContainer.anchoredPosition = new Vector2(-page * pageWidth, pagesContainer.anchoredPosition.y);
            }
        }

        private void AnimateToCurrent()
        {
            if (pagesContainer == null) return;
            pagesContainer.DOKill();
            pagesContainer.DOAnchorPosX(-CurrentPage * pageWidth, snapDuration)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true);
        }

        private void OnDisable()
        {
            if (pagesContainer != null)
            {
                pagesContainer.DOKill();
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (pagesContainer == null) return;
            UpdatePageLayout(instant: false);
            pagesContainer.DOKill();
            _dragging = true;
            _dragStartPointerX = eventData.position.x;
            _dragStartContainerX = pagesContainer.anchoredPosition.x;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_dragging || pagesContainer == null) return;
            float scale = Mathf.Max(0.1f, GetCanvasScale());
            float deltaX = (eventData.position.x - _dragStartPointerX) / scale;
            float minX = -(pageCount - 1) * pageWidth - 120f;
            float maxX = 120f;
            Vector2 pos = pagesContainer.anchoredPosition;
            pos.x = Mathf.Clamp(_dragStartContainerX + deltaX, minX, maxX);
            pagesContainer.anchoredPosition = pos;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_dragging) return;
            _dragging = false;

            float scale = Mathf.Max(0.1f, GetCanvasScale());
            float dragDelta = (eventData.position.x - _dragStartPointerX) / scale;

            if (dragDelta <= -swipeThreshold && CurrentPage < pageCount - 1)
            {
                SetPage(CurrentPage + 1);
            }
            else if (dragDelta >= swipeThreshold && CurrentPage > 0)
            {
                SetPage(CurrentPage - 1);
            }
            else
            {
                AnimateToCurrent();
                PageChanged?.Invoke(CurrentPage);
            }
        }

        private float GetCanvasScale()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            return canvas != null ? canvas.scaleFactor : 1f;
        }
    }
}
