using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Dedicated left-thumb steering zone hosting Left and Right visual buttons.
    /// Tracks a single finger ID across PointerDown, Drag, and PointerUp so horizontal thumb
    /// slides swap smoothly between Left (-1) and Right (+1) without lifting or dropping outside bounds.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class TouchSteerZone : MonoBehaviour,
        IPointerDownHandler,
        IDragHandler,
        IPointerUpHandler,
        IPointerExitHandler
    {
        private const float CenterHysteresisPx = 6f;
        private const float PressedScale = 0.94f;

        [Header("Dependencies")]
        [SerializeField] private LocalScootyInput _localInput;

        [Header("Button Visuals")]
        [SerializeField] private RectTransform _leftVisualRect;
        [SerializeField] private Graphic _leftVisualGraphic;
        [SerializeField] private RectTransform _rightVisualRect;
        [SerializeField] private Graphic _rightVisualGraphic;
        [SerializeField] private Color _idleColor = new Color(0.11f, 0.16f, 0.24f, 0.78f);
        [SerializeField] private Color _activeColor = new Color(0.18f, 0.44f, 0.72f, 0.96f);

        private RectTransform _zoneRect;
        private TouchInputBuffer _buffer;
        private int _activePointerId = int.MinValue;
        private float _currentSteer;
        private float _lastAppliedVisualSteer = -99f;

        public void Configure(
            LocalScootyInput localInput,
            RectTransform leftRect,
            Graphic leftGraphic,
            RectTransform rightRect,
            Graphic rightGraphic)
        {
            _localInput = localInput;
            _leftVisualRect = leftRect;
            _leftVisualGraphic = leftGraphic;
            _rightVisualRect = rightRect;
            _rightVisualGraphic = rightGraphic;
            _buffer = _localInput != null ? _localInput.TouchBuffer : null;
        }

        public void BindInput(LocalScootyInput localInput)
        {
            ReleaseSteer();
            _localInput = localInput;
            _buffer = _localInput != null ? _localInput.TouchBuffer : null;
        }

        private void Awake()
        {
            _zoneRect = GetComponent<RectTransform>();
            if (_buffer == null && _localInput != null)
            {
                _buffer = _localInput.TouchBuffer;
            }
            ApplyVisualState(0f);
        }

        private void OnDisable()
        {
            ReleaseSteer();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                ReleaseSteer();
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_activePointerId != int.MinValue) return;

            _activePointerId = eventData.pointerId;
            UpdateSteerFromPointer(eventData, isInitialPress: true);
            _localInput?.NotifyTouchControlUsed();
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _activePointerId) return;

            UpdateSteerFromPointer(eventData, isInitialPress: false);
            if (_localInput != null && _localInput.ActiveMode != InputMode.Touch)
            {
                _localInput.NotifyTouchControlUsed();
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId == _activePointerId)
            {
                ReleaseSteer();
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            // Keep active thumb-slide steering intact while pressed; release only orphaned pointers.
            if (eventData.pointerId == _activePointerId && eventData.pointerPress != gameObject)
            {
                ReleaseSteer();
            }
        }

        private void UpdateSteerFromPointer(PointerEventData eventData, bool isInitialPress)
        {
            if (_zoneRect == null) _zoneRect = GetComponent<RectTransform>();

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _zoneRect,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 localPoint))
            {
                return;
            }

            float offsetX = localPoint.x - _zoneRect.rect.center.x;
            float nextSteer = _currentSteer;
            if (isInitialPress || Mathf.Approximately(_currentSteer, 0f))
            {
                nextSteer = offsetX < 0f ? -1f : 1f;
            }
            else if (_currentSteer < 0f && offsetX > CenterHysteresisPx)
            {
                nextSteer = 1f;
            }
            else if (_currentSteer > 0f && offsetX < -CenterHysteresisPx)
            {
                nextSteer = -1f;
            }

            _currentSteer = nextSteer;
            TouchInputBuffer buffer = GetBuffer();
            if (buffer != null)
            {
                buffer.SteerHeld = true;
                buffer.SteerAxis = nextSteer;
            }

            ApplyVisualState(nextSteer);
        }

        private void ReleaseSteer()
        {
            if (_activePointerId == int.MinValue && Mathf.Approximately(_currentSteer, 0f))
            {
                return;
            }

            _activePointerId = int.MinValue;
            _currentSteer = 0f;

            TouchInputBuffer buffer = GetBuffer();
            if (buffer != null)
            {
                buffer.SteerHeld = false;
                buffer.SteerAxis = 0f;
            }

            ApplyVisualState(0f);
        }

        private void ApplyVisualState(float steer)
        {
            if (Mathf.Approximately(steer, _lastAppliedVisualSteer)) return;
            _lastAppliedVisualSteer = steer;

            bool leftOn = steer < -0.5f;
            bool rightOn = steer > 0.5f;

            if (_leftVisualRect != null)
            {
                float s = leftOn ? PressedScale : 1f;
                _leftVisualRect.localScale = new Vector3(s, s, 1f);
            }
            if (_leftVisualGraphic != null)
            {
                _leftVisualGraphic.color = leftOn ? _activeColor : _idleColor;
            }

            if (_rightVisualRect != null)
            {
                float s = rightOn ? PressedScale : 1f;
                _rightVisualRect.localScale = new Vector3(s, s, 1f);
            }
            if (_rightVisualGraphic != null)
            {
                _rightVisualGraphic.color = rightOn ? _activeColor : _idleColor;
            }
        }

        private TouchInputBuffer GetBuffer()
        {
            return _buffer ?? (_localInput != null ? _localInput.TouchBuffer : null);
        }
    }
}
