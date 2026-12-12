using KalyanRush.Core;
using KalyanRush.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Minimal zero-GC debug HUD showing speedometer, nitro gauge fill, active input mode,
    /// and the Auto-Accelerate toggle button.
    /// </summary>
    public sealed class RaceDebugHUD : MonoBehaviour, ITickable
    {
        private const string AutoAccelOnText = "AUTO-ACCEL: ON";
        private const string AutoAccelOffText = "AUTO-ACCEL: OFF";
        private const string ModeKeyboardText = "INPUT: KEYBOARD";
        private const string ModeGamepadText = "INPUT: GAMEPAD";
        private const string ModeTouchText = "INPUT: TOUCH";
        private const string TestBoostOnText = "TEST BOOST [J+K]: ON";

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private LocalScootyInput _localInput;

        [Header("HUD Elements")]
        [SerializeField] private TMP_Text _speedText;
        [SerializeField] private TMP_Text _fpsText;
        [SerializeField] private Image _boostFillImage;
        [SerializeField] private Button _autoAccelButton;
        [SerializeField] private TMP_Text _autoAccelLabel;
        [SerializeField] private TMP_Text _modeLabel;
        [SerializeField] private TMP_Text _testBoostLabel;

        private bool _isRegistered;
        private int _lastDisplayedSpeed = -1;
        private int _lastDisplayedFps = -1;
        private int _fpsFrameCount;
        private float _fpsAccumTime;
        private float _lastBoostFill = -1f;
        private bool _lastTestBoostActive;
        private bool _testBoostInitialized;

        public void Configure(
            SimulationRunner runner,
            ScootyMotor motor,
            LocalScootyInput localInput,
            TMP_Text speedText,
            Image boostFillImage,
            Button autoAccelButton,
            TMP_Text autoAccelLabel,
            TMP_Text modeLabel = null,
            TMP_Text fpsText = null,
            TMP_Text testBoostLabel = null)
        {
            UnbindInputEvents();

            _motor = motor;
            _localInput = localInput;
            _speedText = speedText;
            _fpsText = fpsText;
            _boostFillImage = boostFillImage;
            _autoAccelLabel = autoAccelLabel;
            _modeLabel = modeLabel;
            if (testBoostLabel != null)
            {
                _testBoostLabel = testBoostLabel;
            }

            if (_autoAccelButton != null)
            {
                _autoAccelButton.onClick.RemoveListener(HandleAutoAccelClicked);
            }
            _autoAccelButton = autoAccelButton;
            if (_autoAccelButton != null)
            {
                _autoAccelButton.onClick.AddListener(HandleAutoAccelClicked);
            }

            if (runner != null && runner != _simulationRunner)
            {
                UnregisterFromRunner();
                _simulationRunner = runner;
                if (isActiveAndEnabled)
                {
                    RegisterWithRunner();
                }
            }

            if (isActiveAndEnabled)
            {
                BindInputEvents();
                SyncLabels();
            }
        }

        private void Awake()
        {
            if (_autoAccelButton != null)
            {
                _autoAccelButton.onClick.AddListener(HandleAutoAccelClicked);
            }
        }

        private void OnEnable()
        {
            RegisterWithRunner();
            BindInputEvents();
            SyncLabels();
        }

        private void OnDisable()
        {
            UnbindInputEvents();
            UnregisterFromRunner();
        }

        private void OnDestroy()
        {
            if (_autoAccelButton != null)
            {
                _autoAccelButton.onClick.RemoveListener(HandleAutoAccelClicked);
            }
        }

        public void Tick(float dt)
        {
            if (_motor == null) return;

            ref readonly ScootyTelemetry telemetry = ref _motor.Telemetry;

            if (_speedText != null)
            {
                int speedInt = Mathf.RoundToInt(telemetry.SpeedKmh);
                if (speedInt != _lastDisplayedSpeed)
                {
                    _lastDisplayedSpeed = speedInt;
                    _speedText.SetText("{0} KM/H", speedInt);
                }
            }

            if (_boostFillImage != null)
            {
                float boost = Mathf.Clamp01(telemetry.BoostAmount);
                if (Mathf.Abs(boost - _lastBoostFill) > 0.001f)
                {
                    _lastBoostFill = boost;
                    _boostFillImage.fillAmount = boost;
                }
            }

            if (_fpsText != null)
            {
                _fpsFrameCount++;
                _fpsAccumTime += Time.unscaledDeltaTime;
                if (_fpsAccumTime >= 0.25f)
                {
                    int fps = Mathf.RoundToInt(_fpsFrameCount / _fpsAccumTime);
                    _fpsFrameCount = 0;
                    _fpsAccumTime = 0f;
                    if (fps != _lastDisplayedFps)
                    {
                        _lastDisplayedFps = fps;
                        _fpsText.SetText("{0} FPS", fps);
                    }
                }
            }

            UpdateTestBoostIndicator(telemetry.IsDebugUnlimitedBoostActive);
        }

        private void HandleAutoAccelClicked()
        {
            if (_localInput != null)
            {
                _localInput.ToggleAutoAccelerate();
            }
        }

        private void HandleAutoAccelChanged(bool enabled)
        {
            UpdateAutoAccelLabel(enabled);
        }

        private void HandleInputModeChanged(InputMode mode)
        {
            UpdateModeLabel(mode);
        }

        private void SyncLabels()
        {
            UpdateTestBoostIndicator(_motor != null && _motor.IsDebugUnlimitedBoostActive);
            if (_localInput == null) return;

            UpdateAutoAccelLabel(_localInput.AutoAccelerate);
            UpdateModeLabel(_localInput.ActiveMode);
        }

        private void UpdateTestBoostIndicator(bool active)
        {
            if (_testBoostLabel == null) return;
            if (!_testBoostInitialized || active != _lastTestBoostActive)
            {
                _testBoostInitialized = true;
                _lastTestBoostActive = active;
                _testBoostLabel.gameObject.SetActive(active);
                if (active)
                {
                    _testBoostLabel.text = TestBoostOnText;
                }
            }
        }

        private void UpdateAutoAccelLabel(bool enabled)
        {
            if (_autoAccelLabel != null)
            {
                _autoAccelLabel.text = enabled ? AutoAccelOnText : AutoAccelOffText;
            }
        }

        private void UpdateModeLabel(InputMode mode)
        {
            if (_modeLabel == null) return;

            switch (mode)
            {
                case InputMode.Touch:
                    _modeLabel.text = ModeTouchText;
                    break;
                case InputMode.Gamepad:
                    _modeLabel.text = ModeGamepadText;
                    break;
                default:
                    _modeLabel.text = ModeKeyboardText;
                    break;
            }
        }

        private void BindInputEvents()
        {
            if (_localInput == null) return;

            _localInput.OnAutoAccelerateChanged -= HandleAutoAccelChanged;
            _localInput.OnAutoAccelerateChanged += HandleAutoAccelChanged;
            _localInput.OnInputModeChanged -= HandleInputModeChanged;
            _localInput.OnInputModeChanged += HandleInputModeChanged;
        }

        private void UnbindInputEvents()
        {
            if (_localInput == null) return;

            _localInput.OnAutoAccelerateChanged -= HandleAutoAccelChanged;
            _localInput.OnInputModeChanged -= HandleInputModeChanged;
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
