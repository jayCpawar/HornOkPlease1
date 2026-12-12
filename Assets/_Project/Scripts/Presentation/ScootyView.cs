using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Drives visual chassis lean and smooth yaw-damped chase camera from ScootyMotor telemetry.
    /// </summary>
    public sealed class ScootyView : MonoBehaviour, ITickable
    {
        private const float DriftFrontPivotZ = 0.60f;
        private const float FallRollAngleDeg = 76f;
        private const float FallDropOffsetY = -0.22f;
        private const float WheelSpinDegPerMeter = 360f / (2f * Mathf.PI * 0.22f);
        private const float RespawnBlinkHz = 13f;

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private Transform _visualPivot;
        [SerializeField] private Transform _steeringPivot;
        [SerializeField] private Transform _frontWheel;
        [SerializeField] private Transform _rearWheel;
        [SerializeField] private TrailRenderer _driftSkidTrail;
        [SerializeField] private Camera _chaseCamera;

        [Header("Lean & Drift Visual Tuning")]
        [SerializeField] private float _leanVisualSmooth = 14f;
        [SerializeField] private float _slipVisualSmooth = 14f;

        [Header("Chase Camera")]
        [SerializeField] private Vector3 _cameraOffset = new Vector3(0f, 2.55f, -5.8f);
        [SerializeField] private float _lookAheadDistance = 3.5f;
        [SerializeField] private float _lookHeightOffset = 1.05f;
        [SerializeField] private float _verticalFollowDamping = 12f;
        [SerializeField] private float _yawFollowSpeed = 9.5f;
        [SerializeField] private float _baseFov = 62f;
        [SerializeField] private float _boostFov = 68.5f;
        [SerializeField] private float _fovLerpSpeed = 6.5f;

        private MeshRenderer[] _cachedRenderers;
        private bool _isRegistered;
        private bool _cameraInitialized;
        private bool _lastBlinkVisible = true;
        private bool _lastSkidEmitting;
        private float _smoothedLean;
        private float _smoothedSlip;
        private float _smoothedCamYaw;
        private float _wheelSpinAngle;
        private float _blinkClock;
        private ScootyCrashState _prevCrashState;
        private Vector3 _smoothedTargetPos;

        private void Awake()
        {
            CacheVisualRenderers();
        }

        public void Initialize(SimulationRunner runner, ScootyMotor motor, Camera chaseCamera)
        {
            if (motor != null) _motor = motor;
            if (chaseCamera != null) _chaseCamera = chaseCamera;
            _cameraInitialized = false;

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

        private void OnEnable()
        {
            _cameraInitialized = false;
            RegisterWithRunner();
        }

        private void OnDisable()
        {
            _blinkClock = 0f;
            SetRenderersVisible(true);
            UnregisterFromRunner();
        }

        public void Tick(float dt)
        {
            if (_motor == null || dt <= 0f) return;
            float safeDt = dt > 0.05f ? 0.05f : dt;

            ref readonly ScootyTelemetry telemetry = ref _motor.Telemetry;
            Transform motorTransform = _motor.transform;

            if (_prevCrashState == ScootyCrashState.Falling && telemetry.CrashState != ScootyCrashState.Falling)
            {
                // Snap follow camera and clear old skid marks cleanly when teleported back to center of road
                _cameraInitialized = false;
                _smoothedLean = 0f;
                _smoothedSlip = 0f;
                if (_driftSkidTrail != null)
                {
                    _driftSkidTrail.emitting = false;
                    _driftSkidTrail.Clear();
                    _lastSkidEmitting = false;
                }
            }
            _prevCrashState = telemetry.CrashState;

            if (_visualPivot != null)
            {
                if (telemetry.CrashState == ScootyCrashState.Falling)
                {
                    float p = telemetry.FallProgress;
                    float ease = 1f - (1f - p) * (1f - p);
                    float fallRoll = -telemetry.FallSideSign * FallRollAngleDeg * ease;
                    float fallYaw = telemetry.FallSideSign * 18f * ease;
                    float fallPitch = 8f * ease;
                    _visualPivot.localPosition = new Vector3(0f, FallDropOffsetY * ease, 0f);
                    _visualPivot.localRotation = Quaternion.Euler(fallPitch, fallYaw, fallRoll);
                }
                else
                {
                    _smoothedLean = Mathf.Lerp(_smoothedLean, telemetry.LeanAngle, 1f - Mathf.Exp(-_leanVisualSmooth * safeDt));
                    _smoothedSlip = Mathf.Lerp(_smoothedSlip, telemetry.DriftSlipAngle, 1f - Mathf.Exp(-_slipVisualSmooth * safeDt));

                    // Pivot rear tail outward around front contact line during drift so back wheel clearly swings out
                    float slipRad = _smoothedSlip * Mathf.Deg2Rad;
                    float pivotKickX = -Mathf.Sin(slipRad) * DriftFrontPivotZ;
                    _visualPivot.localPosition = new Vector3(pivotKickX, 0f, 0f);
                    // Rely solely on Rigidbody.Interpolate for world yaw smoothness, adding only visual drift slip yaw + roll lean
                    _visualPivot.localRotation = Quaternion.Euler(0f, _smoothedSlip, -_smoothedLean);
                }
            }

            if (_steeringPivot != null)
            {
                _steeringPivot.localRotation = Quaternion.Euler(0f, telemetry.SteerVisualAngle, 0f);
            }

            if (telemetry.CrashState != ScootyCrashState.Falling && (_frontWheel != null || _rearWheel != null))
            {
                float signedSpeedMps = _motor.ForwardSpeedMps;
                _wheelSpinAngle = Mathf.Repeat(_wheelSpinAngle + signedSpeedMps * WheelSpinDegPerMeter * safeDt, 360f);
                Quaternion wheelRot = Quaternion.Euler(_wheelSpinAngle, 0f, 0f);
                if (_frontWheel != null) _frontWheel.localRotation = wheelRot;
                if (_rearWheel != null) _rearWheel.localRotation = wheelRot;
            }

            if (_driftSkidTrail != null)
            {
                bool shouldEmit = telemetry.IsDrifting && telemetry.CrashState != ScootyCrashState.Falling;
                if (shouldEmit != _lastSkidEmitting)
                {
                    _lastSkidEmitting = shouldEmit;
                    _driftSkidTrail.emitting = shouldEmit;
                }
            }

            UpdateRespawnBlink(telemetry.IsGhosted, safeDt);

            if (_chaseCamera != null)
            {
                Transform camTransform = _chaseCamera.transform;

                Vector3 targetPos = motorTransform.position;
                float targetYaw = motorTransform.eulerAngles.y;

                if (!_cameraInitialized)
                {
                    _cameraInitialized = true;
                    _smoothedTargetPos = targetPos;
                    _smoothedCamYaw = targetYaw;
                }
                else
                {
                    // Lock X/Z directly to the Rigidbody-interpolated position so speed changes never rubber-band distance;
                    // damp Y only to absorb minor suspension height variations.
                    _smoothedTargetPos.x = targetPos.x;
                    _smoothedTargetPos.z = targetPos.z;
                    float vertT = 1f - Mathf.Exp(-_verticalFollowDamping * safeDt);
                    _smoothedTargetPos.y = Mathf.Lerp(_smoothedTargetPos.y, targetPos.y, vertT);

                    // Exponential angle follow has zero momentum overshoot when rapidly tapping Left <-> Right
                    float yawT = 1f - Mathf.Exp(-_yawFollowSpeed * safeDt);
                    _smoothedCamYaw = Mathf.LerpAngle(_smoothedCamYaw, targetYaw, yawT);
                }

                Quaternion camYawRot = Quaternion.Euler(0f, _smoothedCamYaw, 0f);
                camTransform.position = _smoothedTargetPos + camYawRot * _cameraOffset;

                Vector3 lookTarget = _smoothedTargetPos + (camYawRot * Vector3.forward) * _lookAheadDistance + Vector3.up * _lookHeightOffset;
                Vector3 lookDir = lookTarget - camTransform.position;
                if (lookDir.sqrMagnitude > 0.001f)
                {
                    camTransform.rotation = Quaternion.LookRotation(lookDir, Vector3.up);
                }

                float targetFov = telemetry.IsBoosting ? _boostFov : _baseFov;
                _chaseCamera.fieldOfView = Mathf.Lerp(_chaseCamera.fieldOfView, targetFov, 1f - Mathf.Exp(-_fovLerpSpeed * safeDt));
            }
        }

        private void UpdateRespawnBlink(bool isGhosted, float safeDt)
        {
            if (isGhosted)
            {
                _blinkClock += safeDt;
                float cyclePhase = (_blinkClock * RespawnBlinkHz) % 1f;
                bool visible = cyclePhase < 0.68f;
                if (visible != _lastBlinkVisible)
                {
                    SetRenderersVisible(visible);
                }
            }
            else if (!_lastBlinkVisible || _blinkClock > 0f)
            {
                _blinkClock = 0f;
                if (!_lastBlinkVisible)
                {
                    SetRenderersVisible(true);
                }
            }
        }

        private void CacheVisualRenderers()
        {
            if (_visualPivot != null)
            {
                _cachedRenderers = _visualPivot.GetComponentsInChildren<MeshRenderer>(true);
            }
            else
            {
                _cachedRenderers = GetComponentsInChildren<MeshRenderer>(true);
            }
        }

        private void SetRenderersVisible(bool visible)
        {
            _lastBlinkVisible = visible;
            if (_cachedRenderers == null) return;

            for (int i = 0; i < _cachedRenderers.Length; i++)
            {
                if (_cachedRenderers[i] != null)
                {
                    _cachedRenderers[i].enabled = visible;
                }
            }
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
