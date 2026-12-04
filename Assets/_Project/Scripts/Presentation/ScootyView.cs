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
        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private Transform _visualPivot;
        [SerializeField] private Camera _chaseCamera;

        [Header("Lean Tuning")]
        [SerializeField] private float _leanVisualSmooth = 14f;

        [Header("Chase Camera")]
        [SerializeField] private Vector3 _cameraOffset = new Vector3(0f, 2.6f, -5.8f);
        [SerializeField] private float _lookAheadDistance = 4.5f;
        [SerializeField] private float _lookHeightOffset = 1.15f;
        [SerializeField] private float _verticalFollowDamping = 10f;
        [SerializeField] private float _yawSmoothTime = 0.34f;
        [SerializeField] private float _baseFov = 62f;
        [SerializeField] private float _boostFov = 72f;
        [SerializeField] private float _fovLerpSpeed = 8f;

        private bool _isRegistered;
        private bool _cameraInitialized;
        private float _smoothedLean;
        private float _smoothedCamYaw;
        private float _yawVelocity;
        private Vector3 _smoothedTargetPos;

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
            UnregisterFromRunner();
        }

        public void Tick(float dt)
        {
            if (_motor == null || dt <= 0f) return;
            float safeDt = dt > 0.05f ? 0.05f : dt;

            ref readonly ScootyTelemetry telemetry = ref _motor.Telemetry;
            float interpolatedYaw = _motor.GetInterpolatedYaw();

            if (_visualPivot != null)
            {
                _smoothedLean = Mathf.Lerp(_smoothedLean, telemetry.LeanAngle, 1f - Mathf.Exp(-_leanVisualSmooth * safeDt));
                float subFrameYawOffset = Mathf.DeltaAngle(_motor.transform.eulerAngles.y, interpolatedYaw);
                _visualPivot.localRotation = Quaternion.Euler(0f, subFrameYawOffset, -_smoothedLean);
            }

            if (_chaseCamera != null)
            {
                Transform motorTransform = _motor.transform;
                Transform camTransform = _chaseCamera.transform;

                Vector3 targetPos = motorTransform.position;
                float targetYaw = interpolatedYaw;

                if (!_cameraInitialized)
                {
                    _cameraInitialized = true;
                    _smoothedTargetPos = targetPos;
                    _smoothedCamYaw = targetYaw;
                    _yawVelocity = 0f;
                }
                else
                {
                    // Lock X/Z directly to the Rigidbody-interpolated position so high-speed movement
                    // and frame-time fluctuations never cause camera distance rubber-banding;
                    // damp Y only to absorb minor suspension height variations.
                    _smoothedTargetPos.x = targetPos.x;
                    _smoothedTargetPos.z = targetPos.z;
                    float vertT = 1f - Mathf.Exp(-_verticalFollowDamping * safeDt);
                    _smoothedTargetPos.y = Mathf.Lerp(_smoothedTargetPos.y, targetPos.y, vertT);

                    _smoothedCamYaw = Mathf.SmoothDampAngle(_smoothedCamYaw, targetYaw, ref _yawVelocity, _yawSmoothTime, Mathf.Infinity, safeDt);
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
