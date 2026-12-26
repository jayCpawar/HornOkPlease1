using KalyanRush.Core;
using KalyanRush.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Ergonomic Back / Brake / Reverse / Drift touch button.
    /// Tracks pointer ID persistently through PointerDown -> PointerUp and cross-fades icon/visuals
    /// smoothly between Brake/Reverse (low speed) and Drift/Skid (above 40% max speed).
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class TouchBackDriftButton : MonoBehaviour,
        IPointerDownHandler,
        IPointerUpHandler,
        IPointerExitHandler,
        ITickable
    {
        private const float PressedScale = 0.93f;
        private const float DriftThresholdRatio = 0.40f;
        private const float ReverseThresholdKmh = 5.0f;

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private LocalScootyInput _localInput;

        [Header("Visuals & Dynamic Icon")]
        [SerializeField] private RectTransform _visualRect;
        [SerializeField] private Image _buttonImage;
        [SerializeField] private TMP_Text _label;
        [SerializeField] private CanvasGroup _brakeIconGroup;
        [SerializeField] private CanvasGroup _driftIconGroup;

        [Header("Colors")]
        [SerializeField] private Color _brakeIdleColor = new Color(0.74f, 0.18f, 0.22f, 0.82f);
        [SerializeField] private Color _brakePressedColor = new Color(0.92f, 0.24f, 0.28f, 0.98f);
        [SerializeField] private Color _reverseColor = new Color(0.86f, 0.42f, 0.10f, 0.90f);
        [SerializeField] private Color _driftReadyColor = new Color(0.08f, 0.52f, 0.88f, 0.86f);
        [SerializeField] private Color _driftActiveColor = new Color(0.14f, 0.78f, 1.0f, 0.98f);

        private TouchInputBuffer _buffer;
        private int _activePointerId = int.MinValue;
        private bool _isRegistered;
        private float _driftIconBlend;
        private float _lastAppliedDriftBlend = -1f;
        private int _lastAppliedPressed = -1;
        private Color _lastAppliedButtonColor;
        private bool _buttonColorInitialized;
        private int _lastModeVisual = -1; // 0=REV, 1=BRAKE, 2=DRIFT, 3=DRIFTING

        public void Configure(
            SimulationRunner runner,
            ScootyMotor motor,
            LocalScootyInput localInput,
            RectTransform visualRect,
            Image buttonImage,
            TMP_Text label,
            CanvasGroup brakeIconGroup,
            CanvasGroup driftIconGroup)
        {
            _motor = motor;
            _localInput = localInput;
            _visualRect = visualRect;
            _buttonImage = buttonImage;
            _label = label;
            _brakeIconGroup = brakeIconGroup;
            _driftIconGroup = driftIconGroup;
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
            TouchInputBuffer buffer = GetBuffer();
            if (buffer != null)
            {
                buffer.BackHeld = true;
                buffer.BackPressedPulse = true;
            }

            _localInput?.NotifyTouchControlUsed();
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
            if (eventData.pointerId == _activePointerId && eventData.pointerPress != gameObject)
            {
                ReleasePointer();
            }
        }

        public void Tick(float dt)
        {
            TouchInputBuffer buffer = GetBuffer();
            bool pressed = _activePointerId != int.MinValue || (buffer != null && buffer.BackHeld);

            int pressedFlag = pressed ? 1 : 0;
            if (_visualRect != null && pressedFlag != _lastAppliedPressed)
            {
                _lastAppliedPressed = pressedFlag;
                float s = pressed ? PressedScale : 1f;
                _visualRect.localScale = new Vector3(s, s, 1f);
            }

            float speedKmh = _motor != null ? _motor.Telemetry.SpeedKmh : 0f;
            float speedNorm = _motor != null ? _motor.Telemetry.NormalizedSpeed : 0f;
            bool isDrifting = (_motor != null && _motor.Telemetry.IsDrifting) ||
                              (_localInput != null && _localInput.IsTouchDriftLatched);
            bool driftModeReady = isDrifting || speedNorm > DriftThresholdRatio;
            bool reverseActive = _localInput != null && _localInput.IsTouchReverseActive;
            bool slowStopped = speedKmh < ReverseThresholdKmh;

            // Smooth cross-fade between Brake/Reverse icon and Drift/Skid icon (dirty-checked)
            float targetBlend = driftModeReady ? 1f : 0f;
            if (Mathf.Abs(_driftIconBlend - targetBlend) > 0.001f)
            {
                _driftIconBlend = Mathf.MoveTowards(_driftIconBlend, targetBlend, dt * 8f);
            }

            if (Mathf.Abs(_driftIconBlend - _lastAppliedDriftBlend) > 0.01f)
            {
                _lastAppliedDriftBlend = _driftIconBlend;
                if (_brakeIconGroup != null) _brakeIconGroup.alpha = 1f - _driftIconBlend;
                if (_driftIconGroup != null) _driftIconGroup.alpha = _driftIconBlend;
            }

            int modeVisual;
            Color targetColor;
            string targetText;

            if (isDrifting)
            {
                modeVisual = 3;
                targetColor = _driftActiveColor;
                targetText = "DRIFT";
            }
            else if (driftModeReady)
            {
                modeVisual = 2;
                targetColor = pressed ? _driftActiveColor : _driftReadyColor;
                targetText = "DRIFT";
            }
            else if (reverseActive || slowStopped)
            {
                modeVisual = 0;
                targetColor = pressed ? _reverseColor : _brakeIdleColor;
                targetText = "REV";
            }
            else
            {
                modeVisual = 1;
                targetColor = pressed ? _brakePressedColor : _brakeIdleColor;
                targetText = "BRAKE";
            }

            if (_buttonImage != null)
            {
                if (!_buttonColorInitialized)
                {
                    _buttonColorInitialized = true;
                    _lastAppliedButtonColor = targetColor;
                    _buttonImage.color = targetColor;
                }
                else
                {
                    Color next = Color.Lerp(_lastAppliedButtonColor, targetColor, Mathf.Clamp01(dt * 14f));
                    if (Mathf.Abs(next.r - targetColor.r) + Mathf.Abs(next.g - targetColor.g) +
                        Mathf.Abs(next.b - targetColor.b) + Mathf.Abs(next.a - targetColor.a) < 0.02f)
                    {
                        next = targetColor;
                    }

                    if (Mathf.Abs(next.r - _lastAppliedButtonColor.r) + Mathf.Abs(next.g - _lastAppliedButtonColor.g) +
                        Mathf.Abs(next.b - _lastAppliedButtonColor.b) + Mathf.Abs(next.a - _lastAppliedButtonColor.a) > 0.005f)
                    {
                        _lastAppliedButtonColor = next;
                        _buttonImage.color = next;
                    }
                }
            }

            if (_label != null && modeVisual != _lastModeVisual)
            {
                _lastModeVisual = modeVisual;
                _label.text = targetText;
            }
        }

        private void ReleasePointer()
        {
            if (_activePointerId == int.MinValue) return;

            _activePointerId = int.MinValue;
            TouchInputBuffer buffer = GetBuffer();
            if (buffer != null)
            {
                buffer.BackHeld = false;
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
