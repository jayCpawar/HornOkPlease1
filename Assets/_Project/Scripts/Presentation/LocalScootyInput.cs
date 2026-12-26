using System;
using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;

namespace KalyanRush.Presentation
{
    public enum InputMode
    {
        Keyboard = 0,
        Gamepad = 1,
        Touch = 2
    }

    /// <summary>
    /// Zero-GC 3-mode local input provider supporting Keyboard, Gamepad, and ergonomic mobile Touch.
    /// Feeds clean decoupled ScootyInputState (Steer [-1..1], Throttle [0..1], Brake, Reverse, Drift, Boost)
    /// into ScootyMotor while managing mobile Tap-to-Drift latch, 150ms Back-to-Steer buffer,
    /// 0.25s Brake-to-Reverse delay, and Swipe-Up Boost burst.
    /// </summary>
    public sealed class LocalScootyInput : MonoBehaviour, IScootyInput, ITickable
    {
        private const float StickDeadzone = 0.12f;
        private const float TriggerThreshold = 0.08f;

        private const float DriftMinSpeedRatio = 0.40f;
        private const float DriftSustainMinSpeedRatio = 0.16f;
        private const float ReverseSpeedThresholdKmh = 5.0f;
        private const float StandstillSpeedThresholdKmh = 1.2f;
        private const float BackToDriftBufferSeconds = 0.15f;
        private const float DriftStraightExitSeconds = 0.40f;
        private const float CounterSteerExitSeconds = 0.06f;
        private const float BrakeToReverseDelaySeconds = 0.25f;
        private const float SwipeBoostBurstSeconds = 0.85f;

        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private bool _touchAutoAccelerate = false;
        [SerializeField] private bool _desktopAutoAccelerate = false;
        [SerializeField] private bool allowDebugHotkeys = false;

        private readonly TouchInputBuffer _touchBuffer = new TouchInputBuffer();

        private const float TouchModeHoldSeconds = 0.65f;

        private InputMode _activeMode = InputMode.Keyboard;
        private bool _isRegistered;
        private bool _touchActivityPending;
        private float _touchModeHoldTimer;
        private bool _wasDebugBoostComboHeld;
        private bool _wasRespawnKeyHeld;

        // Touch contextual state machine fields (zero-GC value types)
        private bool _touchDriftLatched;
        private float _touchDriftDirection;
        private float _driftStraightTimer;
        private float _driftCounterSteerTimer;
        private float _backToDriftBufferTimer;
        private bool _backPressStartedSlow;
        private bool _touchReverseEngaged;
        private float _standstillHoldTimer;
        private float _swipeBoostBurstTimer;

        // Resolved per-frame Touch output snapshot
        private float _resolvedTouchSteer;
        private float _resolvedTouchThrottle;
        private bool _resolvedTouchBrake;
        private bool _resolvedTouchReverse;
        private bool _resolvedTouchDrift;
        private bool _resolvedTouchBoost;

        public event Action<InputMode> OnInputModeChanged;
        public event Action<bool> OnAutoAccelerateChanged;

        public TouchInputBuffer TouchBuffer => _touchBuffer;
        public InputMode ActiveMode => _activeMode;
        public bool AutoAccelerate =>
            _activeMode == InputMode.Touch ? _touchAutoAccelerate : _desktopAutoAccelerate;

        public bool IsTouchDriftLatched => _touchDriftLatched;
        public bool IsTouchReverseActive => _resolvedTouchReverse;

        public void Initialize(SimulationRunner simulationRunner, ScootyMotor motor = null)
        {
            if (motor != null)
            {
                _motor = motor;
            }

            if (simulationRunner != null && simulationRunner != _simulationRunner)
            {
                UnregisterFromRunner();
                _simulationRunner = simulationRunner;
                if (isActiveAndEnabled)
                {
                    RegisterWithRunner();
                }
            }
            else if (isActiveAndEnabled && !_isRegistered && _simulationRunner != null)
            {
                RegisterWithRunner();
            }
        }

        public void SetAutoAccelerate(bool enabled)
        {
            bool changed;
            if (_activeMode == InputMode.Touch)
            {
                changed = _touchAutoAccelerate != enabled;
                _touchAutoAccelerate = enabled;
            }
            else
            {
                changed = _desktopAutoAccelerate != enabled;
                _desktopAutoAccelerate = enabled;
            }

            if (changed)
            {
                OnAutoAccelerateChanged?.Invoke(AutoAccelerate);
            }
        }

        public void ToggleAutoAccelerate()
        {
            SetAutoAccelerate(!AutoAccelerate);
        }

        public void NotifyTouchControlUsed()
        {
            _touchActivityPending = true;
            _touchModeHoldTimer = TouchModeHoldSeconds;
            SwitchMode(InputMode.Touch);
        }

        public void ApplyDeviceTier(bool isMobile)
        {
            bool prevAutoAccel = AutoAccelerate;
            if (isMobile)
            {
                _touchAutoAccelerate = false; // Mobile uses dedicated Hold Forward button
                _activeMode = InputMode.Touch;
            }
            else
            {
                _desktopAutoAccelerate = false;
                ResetTouchContextState();
                _touchBuffer.Clear();
                _activeMode = InputMode.Keyboard;
            }

            OnInputModeChanged?.Invoke(_activeMode);

            bool nextAutoAccel = AutoAccelerate;
            if (prevAutoAccel != nextAutoAccel)
            {
                OnAutoAccelerateChanged?.Invoke(nextAutoAccel);
            }
        }

        public void ClearTouchState()
        {
            _touchBuffer.Clear();
            _touchActivityPending = false;
            _touchModeHoldTimer = 0f;
            ResetTouchContextState();
        }

        private void Awake()
        {
            EnableMultiTouch();
            if (_motor == null)
            {
                _motor = GetComponent<ScootyMotor>();
            }

            if (Application.isMobilePlatform)
            {
                _activeMode = InputMode.Touch;
            }
            else
            {
                _activeMode = InputMode.Keyboard;
            }
        }

        private void OnEnable()
        {
            RegisterWithRunner();
        }

        private void OnDisable()
        {
            _wasDebugBoostComboHeld = false;
            _wasRespawnKeyHeld = false;
            ClearTouchState();
            UnregisterFromRunner();
        }

        public void Tick(float dt)
        {
            if (_motor != null)
            {
                Keyboard kb = Keyboard.current;
                bool respawnHeld = kb != null && kb.rKey.isPressed;
                if (respawnHeld && !_wasRespawnKeyHeld)
                {
                    _motor.RequestRespawn();
                }
                _wasRespawnKeyHeld = respawnHeld;

#if UNITY_EDITOR
                if (allowDebugHotkeys)
                {
                    bool comboHeld = kb != null && kb.jKey.isPressed && kb.kKey.isPressed;
                    if (comboHeld && !_wasDebugBoostComboHeld)
                    {
                        _motor.SetDebugUnlimitedBoost(!_motor.IsDebugUnlimitedBoostActive);
                    }

                    _wasDebugBoostComboHeld = comboHeld;
                }
#endif
            }

            if (_touchActivityPending || _touchBuffer.AnyHeld)
            {
                _touchActivityPending = false;
                _touchModeHoldTimer = TouchModeHoldSeconds;
                SwitchMode(InputMode.Touch);
            }
            else
            {
                if (_touchModeHoldTimer > 0f)
                {
                    _touchModeHoldTimer = Mathf.Max(0f, _touchModeHoldTimer - dt);
                }

                if (_touchModeHoldTimer <= 0f && HasKeyboardActivity())
                {
                    SwitchMode(InputMode.Keyboard);
                }
                else if (HasGamepadActivity())
                {
                    _touchModeHoldTimer = 0f;
                    SwitchMode(InputMode.Gamepad);
                }
                else if (HasTouchscreenActivity())
                {
                    _touchModeHoldTimer = TouchModeHoldSeconds;
                    SwitchMode(InputMode.Touch);
                }
            }

            if (_activeMode == InputMode.Touch)
            {
                ResolveTouchDriveState(dt);
            }
        }

        public ScootyInputState SampleInput()
        {
            switch (_activeMode)
            {
                case InputMode.Touch:
                    return new ScootyInputState(
                        _resolvedTouchSteer,
                        _resolvedTouchThrottle,
                        _resolvedTouchBrake,
                        _resolvedTouchReverse,
                        _resolvedTouchDrift,
                        _resolvedTouchBoost);
                case InputMode.Gamepad:
                    return SampleGamepad();
                default:
                    return SampleKeyboard();
            }
        }

        private void ResolveTouchDriveState(float dt)
        {
            float speedKmh = _motor != null ? _motor.Telemetry.SpeedKmh : 0f;
            float speedNorm = _motor != null ? _motor.Telemetry.NormalizedSpeed : 0f;
            float boostAmount = _motor != null ? _motor.Telemetry.BoostAmount : 0f;

            float steer = Mathf.Clamp(_touchBuffer.SteerAxis, -1f, 1f);
            if (GameSettingsManager.TouchDriving == TouchDrivingMode.Tilt && UnityEngine.InputSystem.Accelerometer.current != null)
            {
                float accelX = UnityEngine.InputSystem.Accelerometer.current.acceleration.ReadValue().x;
                float deadzone = 0.08f;
                if (Mathf.Abs(accelX) > deadzone)
                {
                    steer = Mathf.Clamp((accelX - Mathf.Sign(accelX) * deadzone) * 2.4f, -1f, 1f);
                }
                else
                {
                    steer = 0f;
                }
            }
            bool hasSteer = Mathf.Abs(steer) > 0.1f;

            bool forwardHeld = _touchBuffer.ForwardHeld || _touchAutoAccelerate;
            bool backHeld = _touchBuffer.BackHeld;
            bool backJustPressed = _touchBuffer.BackPressedPulse;
            _touchBuffer.BackPressedPulse = false;

            // 1. Boost via Forward swipe-up gesture (never drops ForwardHeld)
            if (_touchBuffer.SwipeBoostTriggered)
            {
                _touchBuffer.SwipeBoostTriggered = false;
                _swipeBoostBurstTimer = SwipeBoostBurstSeconds;
            }

            if (!_touchBuffer.ForwardHeld)
            {
                _swipeBoostBurstTimer = 0f;
            }
            else if (_swipeBoostBurstTimer > 0f)
            {
                _swipeBoostBurstTimer = Mathf.Max(0f, _swipeBoostBurstTimer - dt);
            }

            bool boostOut = _touchBuffer.ForwardHeld &&
                            (_touchBuffer.SwipeBoostHeld || _swipeBoostBurstTimer > 0f) &&
                            boostAmount > 0.01f;

            // 2. Back press edge & 150 ms Back -> Steer Drift input buffer
            if (backJustPressed)
            {
                _backPressStartedSlow = speedKmh < ReverseSpeedThresholdKmh;
                _standstillHoldTimer = 0f;
                if (speedNorm > DriftMinSpeedRatio && !hasSteer)
                {
                    _backToDriftBufferTimer = BackToDriftBufferSeconds;
                }
            }
            else if (_backToDriftBufferTimer > 0f)
            {
                _backToDriftBufferTimer = Mathf.Max(0f, _backToDriftBufferTimer - dt);
            }

            if (!backHeld)
            {
                _backPressStartedSlow = false;
                _touchReverseEngaged = false;
                _standstillHoldTimer = 0f;
            }

            // 3. Tap-to-Drift latch (High speed > 40% + Steering)
            bool wantsDriftTrigger = (backJustPressed || backHeld || _backToDriftBufferTimer > 0f) &&
                                     hasSteer &&
                                     speedNorm > DriftMinSpeedRatio &&
                                     !boostOut;
            if (wantsDriftTrigger && !_touchDriftLatched)
            {
                _touchDriftLatched = true;
                _touchDriftDirection = Mathf.Sign(steer);
                _driftStraightTimer = 0f;
                _driftCounterSteerTimer = 0f;
                _backToDriftBufferTimer = 0f;
            }

            // 4. Drift auto-exit rules: Boost triggered, low speed, straight ~0.4s, or hard counter-steer
            if (_touchDriftLatched)
            {
                if (boostOut || speedNorm < DriftSustainMinSpeedRatio)
                {
                    _touchDriftLatched = false;
                }
                else if (!hasSteer)
                {
                    _driftCounterSteerTimer = 0f;
                    _driftStraightTimer += dt;
                    if (_driftStraightTimer >= DriftStraightExitSeconds)
                    {
                        _touchDriftLatched = false;
                    }
                }
                else
                {
                    _driftStraightTimer = 0f;
                    if (steer * _touchDriftDirection < -0.5f)
                    {
                        _driftCounterSteerTimer += dt;
                        if (_driftCounterSteerTimer >= CounterSteerExitSeconds)
                        {
                            _touchDriftLatched = false;
                        }
                    }
                    else
                    {
                        _driftCounterSteerTimer = 0f;
                    }
                }
            }

            // 5. Brake vs Reverse (with 0.25s Brake-to-Reverse hold delay from high speed)
            bool brakeOut = false;
            bool reverseOut = false;
            if (backHeld && !_touchDriftLatched)
            {
                if (_touchReverseEngaged)
                {
                    reverseOut = true;
                }
                else if (speedKmh < ReverseSpeedThresholdKmh)
                {
                    if (_backPressStartedSlow)
                    {
                        _touchReverseEngaged = true;
                        reverseOut = true;
                    }
                    else if (speedKmh <= StandstillSpeedThresholdKmh)
                    {
                        _standstillHoldTimer += dt;
                        if (_standstillHoldTimer >= BrakeToReverseDelaySeconds)
                        {
                            _touchReverseEngaged = true;
                            reverseOut = true;
                        }
                        else
                        {
                            brakeOut = true;
                        }
                    }
                    else
                    {
                        brakeOut = true;
                    }
                }
                else
                {
                    brakeOut = true;
                }
            }

            _resolvedTouchSteer = steer;
            _resolvedTouchDrift = _touchDriftLatched;
            _resolvedTouchBoost = boostOut;
            _resolvedTouchBrake = brakeOut;
            _resolvedTouchReverse = reverseOut;
            _resolvedTouchThrottle = (!brakeOut && !reverseOut && forwardHeld) ? 1f : 0f;
        }

        private ScootyInputState SampleKeyboard()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return _desktopAutoAccelerate
                    ? new ScootyInputState(0f, 1f, false, false, false, false)
                    : default;
            }

            bool forwardKey = keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed;
            bool backKey = keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed;
            float throttle = forwardKey ? 1f : (_desktopAutoAccelerate && !backKey ? 1f : 0f);

            // Use signed forward velocity so accelerating past 5 km/h in reverse never flips back to Brake
            float signedForwardMps = _motor != null ? _motor.ForwardSpeedMps : 0f;
            bool brake = backKey && signedForwardMps > (ReverseSpeedThresholdKmh / 3.6f);
            bool reverse = backKey && !brake;

            float steer = 0f;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) steer += 1f;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) steer -= 1f;

            bool drift = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            bool boost = keyboard.spaceKey.isPressed || keyboard.nKey.isPressed;

            return new ScootyInputState(steer, throttle, brake, reverse, drift, boost);
        }

        private ScootyInputState SampleGamepad()
        {
            Gamepad gamepad = Gamepad.current;
            if (gamepad == null)
            {
                return _desktopAutoAccelerate
                    ? new ScootyInputState(0f, 1f, false, false, false, false)
                    : default;
            }

            float rt = gamepad.rightTrigger.ReadValue();
            float lt = gamepad.leftTrigger.ReadValue();
            float throttle = rt > TriggerThreshold ? Mathf.Clamp01(rt) :
                (_desktopAutoAccelerate && lt <= TriggerThreshold ? 1f : 0f);

            bool backHeld = lt > TriggerThreshold;
            float signedForwardMps = _motor != null ? _motor.ForwardSpeedMps : 0f;
            bool brake = backHeld && signedForwardMps > (ReverseSpeedThresholdKmh / 3.6f);
            bool reverse = backHeld && !brake;

            float rawSteer = gamepad.leftStick.x.ReadValue();
            float steer = Mathf.Abs(rawSteer) >= StickDeadzone ? Mathf.Clamp(rawSteer, -1f, 1f) : 0f;

            bool drift = gamepad.buttonSouth.isPressed;
            bool boost = gamepad.buttonEast.isPressed || gamepad.rightShoulder.isPressed;

            return new ScootyInputState(steer, throttle, brake, reverse, drift, boost);
        }

        private void ResetTouchContextState()
        {
            _touchDriftLatched = false;
            _touchDriftDirection = 0f;
            _driftStraightTimer = 0f;
            _driftCounterSteerTimer = 0f;
            _backToDriftBufferTimer = 0f;
            _backPressStartedSlow = false;
            _touchReverseEngaged = false;
            _standstillHoldTimer = 0f;
            _swipeBoostBurstTimer = 0f;
            _resolvedTouchSteer = 0f;
            _resolvedTouchThrottle = 0f;
            _resolvedTouchBrake = false;
            _resolvedTouchReverse = false;
            _resolvedTouchDrift = false;
            _resolvedTouchBoost = false;
        }

        private static bool HasKeyboardActivity()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return false;

            return keyboard.wKey.isPressed || keyboard.sKey.isPressed ||
                   keyboard.aKey.isPressed || keyboard.dKey.isPressed ||
                   keyboard.upArrowKey.isPressed || keyboard.downArrowKey.isPressed ||
                   keyboard.leftArrowKey.isPressed || keyboard.rightArrowKey.isPressed ||
                   keyboard.spaceKey.isPressed || keyboard.leftShiftKey.isPressed ||
                   keyboard.rightShiftKey.isPressed;
        }

        private static bool HasGamepadActivity()
        {
            Gamepad gamepad = Gamepad.current;
            if (gamepad == null) return false;

            Vector2 stick = gamepad.leftStick.ReadValue();
            if (stick.x * stick.x + stick.y * stick.y > StickDeadzone * StickDeadzone)
            {
                return true;
            }

            return gamepad.rightTrigger.ReadValue() > TriggerThreshold ||
                   gamepad.leftTrigger.ReadValue() > TriggerThreshold ||
                   gamepad.buttonSouth.isPressed ||
                   gamepad.buttonEast.isPressed ||
                   gamepad.rightShoulder.isPressed;
        }

        private static bool HasTouchscreenActivity()
        {
            Touchscreen touchscreen = Touchscreen.current;
            return touchscreen != null && touchscreen.primaryTouch.press.isPressed;
        }

        private void SwitchMode(InputMode nextMode)
        {
            if (_activeMode == nextMode) return;

            bool prevAutoAccel = AutoAccelerate;
            if (_activeMode == InputMode.Touch && nextMode != InputMode.Touch)
            {
                ClearTouchState();
            }

            _activeMode = nextMode;
            OnInputModeChanged?.Invoke(_activeMode);

            bool nextAutoAccel = AutoAccelerate;
            if (prevAutoAccel != nextAutoAccel)
            {
                OnAutoAccelerateChanged?.Invoke(nextAutoAccel);
            }
        }

        private static void EnableMultiTouch()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            Input.multiTouchEnabled = true;
#endif
#if ENABLE_INPUT_SYSTEM
            if (!EnhancedTouchSupport.enabled)
            {
                EnhancedTouchSupport.Enable();
            }
#endif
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
