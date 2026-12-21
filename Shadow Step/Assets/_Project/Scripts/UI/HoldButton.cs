using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ShadowStep.UI
{
    /// <summary>
    /// Pointer-down/up hold button for mobile platformer touch controls (Left, Right, Jump).
    /// Supports multi-touch cleanly and tracks the active pointerId so sliding off releases safely.
    /// </summary>
    [DisallowMultipleComponent]
    public class HoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public event Action Pressed;
        public event Action Released;

        private bool _isHeld;
        private int _activePointerId = int.MinValue;

        private void OnDisable()
        {
            if (_isHeld)
            {
                _isHeld = false;
                _activePointerId = int.MinValue;
                Released?.Invoke();
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_isHeld)
            {
                return;
            }

            _isHeld = true;
            _activePointerId = eventData.pointerId;
            Pressed?.Invoke();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_isHeld && eventData.pointerId == _activePointerId)
            {
                _isHeld = false;
                _activePointerId = int.MinValue;
                Released?.Invoke();
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (_isHeld && eventData.pointerId == _activePointerId)
            {
                _isHeld = false;
                _activePointerId = int.MinValue;
                Released?.Invoke();
            }
        }
    }
}
