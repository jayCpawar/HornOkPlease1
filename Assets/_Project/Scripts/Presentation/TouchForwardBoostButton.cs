using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Ergonomic Forward touch control supporting Hold-to-Accelerate plus upward swipe-to-Boost.
    /// Sliding up keeps ForwardHeld continuously active across the entire upper-right drag region.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class TouchForwardBoostButton : MonoBehaviour,
        IPointerDownHandler,
        IDragHandler,
        IPointerUpHandler,
        IPointerExitHandler,
        ITickable
    {
        private const float PressedScale = 0.94f;
        private const float BoostSustainMinY = 26f;
        private const float BoostRearmMaxY = 12f;
        private const float MinBoostReadyRatio = 0.05f;

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private LocalScootyInput _localInput;

        [Header("Swipe-Up Boost Tuning (Canvas Ref Px)")]
        [Range(45f, 60f)]
        [SerializeField] private float _swipeDeadzonePx = 52f;
        [SerializeField] private float _minUpwardVelocityPxPerSec = 150f;

        [Header("Visual Feedback")]
        [SerializeField] private RectTransform _buttonVisualRect;
        [SerializeField] private Graphic _buttonGraphic;
        [SerializeField] private CanvasGroup _boostCueGroup;
        [SerializeField] private Image _swipeTrackFill;
        [SerializeField] private Color _idleColor = new Color(0.10f, 0.56f, 0.34f, 0.84f);
        [SerializeField] private Color _pressedColor = new Color(0.14f, 0.72f, 0.44f, 0.98f);
        [SerializeField] private Color _boostingColor = new Color(0.98f, 0.62f, 0.06f, 0.98f);
        [SerializeField] private Color _cueReadyColor = new Color(1.0f, 0.80f, 0.14f, 0.92f);
        [SerializeField] private Color _cueEmptyColor = new Color(0.45f, 0.52f, 0.62f, 0.28f);

        private RectTransform _rectTransform;
        private TouchInputBuffer _buffer;
        private int _activePointerId = int.MinValue;
        private float _pressStartLocalY;
        private float _prevLocalY;
        private float _prevDragTime;
        private float _smoothedUpVelocity;
        private bool _swipeTriggeredThisDrag;
        private bool _isRegistered;
        private float _pulsePhase;
        private int _lastAppliedVisualState = -1;
        private float _lastAppliedFill = -1f;
        private float _lastAppliedCueAlpha = -1f;
        private int _lastTrackColorState = -1;

        public void Configure(
            SimulationRunner runner,
            ScootyMotor motor,
            LocalScootyInput localInput,
            RectTransform buttonVisualRect,
            Graphic buttonGraphic,
            CanvasGroup boostCueGroup,
            Image swipeTrackFill)
        {
            _motor = motor;
            _localInput = localInput;
            _buttonVisualRect = buttonVisualRect;
            _buttonGraphic = buttonGraphic;
            _boostCueGroup = boostCueGroup;
            _swipeTrackFill = swipeTrackFill;
            _buffer = _localInput != null ? _localInput.TouchBuffer : null;

            if (runner != null && runner != _simulationRunner)
            {
                UnregisterFromRunner();
                _simulationRunner = runner;
                if (isActiveAndEnabled)
                {
                    RegisterWithRunner();
                }
            }
        }

        public void BindInput(LocalScootyInput localInput, ScootyMotor motor)
        {
            ReleasePointer();
            _localInput = localInput;
            _motor = motor;
            _buffer = _localInput != null ? _localInput.TouchBuffer : null;
        }

        private void Awake()
        {
            _rectTransform = GetComponent<RectTransform>();
            if (_buffer == null && _localInput != null)
            {
                _buffer = _localInput.TouchBuffer;
            }
        }

        private void OnEnable()
        {
            RegisterWithRunner();
        }

        private void OnDisable()
        {
            UnregisterFromRunner();
            ReleasePointer();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                ReleasePointer();
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_activePointerId != int.MinValue) return;

            _activePointerId = eventData.pointerId;
            if (_rectTransform == null) _rectTransform = GetComponent<RectTransform>();

            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _rectTransform,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 localPoint);

            _pressStartLocalY = localPoint.y;
            _prevLocalY = localPoint.y;
            _prevDragTime = Time.unscaledTime;
            _smoothedUpVelocity = 0f;
            _swipeTriggeredThisDrag = false;

            TouchInputBuffer buffer = GetBuffer();
            if (buffer != null)
            {
                buffer.ForwardHeld = true;
                buffer.SwipeBoostHeld = false;
                buffer.SwipeBoostProgress = 0f;
            }

            _localInput?.NotifyTouchControlUsed();
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _activePointerId) return;

            if (_rectTransform == null) _rectTransform = GetComponent<RectTransform>();
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _rectTransform,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 localPoint))
            {
                return;
            }

            float now = Time.unscaledTime;
            float dt = Mathf.Max(0.001f, now - _prevDragTime);
            float instantVelocity = (localPoint.y - _prevLocalY) / dt;
            _smoothedUpVelocity = Mathf.Lerp(_smoothedUpVelocity, instantVelocity, Mathf.Clamp01(dt * 18f));
            _prevLocalY = localPoint.y;
            _prevDragTime = now;

            // If finger drifted slightly below start before flicking up, anchor origin downward cleanly
            if (localPoint.y < _pressStartLocalY)
            {
                _pressStartLocalY = localPoint.y;
            }

            float totalUpTravel = localPoint.y - _pressStartLocalY;
            TouchInputBuffer buffer = GetBuffer();
            if (buffer == null) return;

            buffer.ForwardHeld = true;
            buffer.SwipeBoostProgress = Mathf.Clamp01(totalUpTravel / _swipeDeadzonePx);

            float effectiveUpVelocity = Mathf.Max(instantVelocity, _smoothedUpVelocity);
            if (!_swipeTriggeredThisDrag &&
                totalUpTravel >= _swipeDeadzonePx &&
                effectiveUpVelocity >= _minUpwardVelocityPxPerSec)
            {
                _swipeTriggeredThisDrag = true;
                buffer.SwipeBoostTriggered = true;
                buffer.SwipeBoostHeld = true;
            }
            else if (_swipeTriggeredThisDrag)
            {
                if (totalUpTravel >= BoostSustainMinY)
                {
                    buffer.SwipeBoostHeld = true;
                }
                else
                {
                    buffer.SwipeBoostHeld = false;
                    if (totalUpTravel <= BoostRearmMaxY)
                    {
                        _swipeTriggeredThisDrag = false;
                    }
                }
            }

            if (_localInput != null && _localInput.ActiveMode != InputMode.Touch)
            {
                _localInput.NotifyTouchControlUsed();
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId == _activePointerId)
            {
                ReleasePointer();
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            // Keep upward-swipe boost drags intact while pressed; release only orphaned pointers.
            if (eventData.pointerId == _activePointerId && eventData.pointerPress != gameObject)
            {
                ReleasePointer();
            }
        }

        public void Tick(float dt)
        {
            TouchInputBuffer buffer = GetBuffer();
            bool pressed = _activePointerId != int.MinValue || (buffer != null && buffer.ForwardHeld);
            bool boosting = _motor != null && _motor.Telemetry.IsBoosting;
            bool boostReady = _motor != null && _motor.Telemetry.BoostAmount >= MinBoostReadyRatio;

            int visualState = (pressed ? 1 : 0) | (boosting ? 2 : 0);
            if (visualState != _lastAppliedVisualState)
            {
                _lastAppliedVisualState = visualState;
                if (_buttonVisualRect != null)
                {
                    float s = pressed ? PressedScale : 1f;
                    _buttonVisualRect.localScale = new Vector3(s, s, 1f);
                }

                if (_buttonGraphic != null)
                {
                    _buttonGraphic.color = boosting ? _boostingColor : (pressed ? _pressedColor : _idleColor);
                }
            }

            if (_swipeTrackFill != null && buffer != null)
            {
                float fill = boosting ? 1f : buffer.SwipeBoostProgress;
                int trackColorState = boosting ? 2 : (boostReady ? 1 : 0);
                if (Mathf.Abs(fill - _lastAppliedFill) > 0.015f || trackColorState != _lastTrackColorState)
                {
                    _lastAppliedFill = fill;
                    _lastTrackColorState = trackColorState;
                    _swipeTrackFill.fillAmount = fill;
                    Color trackCol = boosting
                        ? _boostingColor
                        : (boostReady ? _cueReadyColor : _cueEmptyColor);
                    trackCol.a = boosting ? 0.95f : (0.28f + 0.60f * fill);
                    _swipeTrackFill.color = trackCol;
                }
            }

            if (_boostCueGroup != null)
            {
                float alpha;
                if (boosting)
                {
                    alpha = 1f;
                }
                else if (boostReady)
                {
                    _pulsePhase += dt * 4.5f;
                    alpha = 0.68f + 0.32f * Mathf.Sin(_pulsePhase);
                }
                else
                {
                    alpha = 0.28f;
                }

                if (Mathf.Abs(alpha - _lastAppliedCueAlpha) > 0.03f)
                {
                    _lastAppliedCueAlpha = alpha;
                    _boostCueGroup.alpha = alpha;
                }
            }
        }

        private void ReleasePointer()
        {
            if (_activePointerId == int.MinValue) return;

            _activePointerId = int.MinValue;
            _swipeTriggeredThisDrag = false;

            TouchInputBuffer buffer = GetBuffer();
            if (buffer != null)
            {
                buffer.ForwardHeld = false;
                buffer.SwipeBoostHeld = false;
                buffer.SwipeBoostProgress = 0f;
            }
        }

        private TouchInputBuffer GetBuffer()
        {
            return _buffer ?? (_localInput != null ? _localInput.TouchBuffer : null);
        }

        private void RegisterWithRunner()
        {
            if (!_isRegistered && _simulationRunner != null)
            {
                _simulationRunner.Register(this);
                _isRegistered = true;
            }
        }

        private void UnregisterFromRunner()
        {
            if (_isRegistered && _simulationRunner != null)
            {
                _simulationRunner.Unregister(this);
                _isRegistered = false;
            }
        }
    }
}
