using System;
using KalyanRush.Core;
using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// Arcade 2-point raycast suspension scooty physics driver.
    /// Operates strictly within the Simulation assembly without Presentation or Networking dependencies.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class ScootyMotor : MonoBehaviour, IFixedTickable
    {
        private const int RaycastBufferSize = 2;
        private const float SuspensionExtraReach = 0.2f;
        private const float NormalLateralGrip = 18f;
        private const float CoastDeceleration = 8f;
        private const float BoostChargePerSecond = 0.35f;
        private const float MinBoostToActivate = 0.05f;
        private const float MinDriftSpeedMps = 4f;
        private const float LeanSmoothSpeed = 10f;

        [Header("Core References")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyStatsSO _stats;
        [SerializeField] private MonoBehaviour _inputProviderBehaviour;

        [Header("2-Point Suspension Geometry")]
        [SerializeField] private float _frontAxleOffsetZ = 0.65f;
        [SerializeField] private float _rearAxleOffsetZ = -0.65f;
        [SerializeField] private float _suspensionOriginHeight = 0.45f;
        [SerializeField] private LayerMask _trackRoadMask;

        [Header("Initial State")]
        [Range(0f, 1f)]
        [SerializeField] private float _startingBoost = 0.5f;

        [Header("Arcade Steering Feel")]
        [Range(0.02f, 0.25f)]
        [SerializeField] private float _steerSmoothTime = 0.08f;
        [Range(0.2f, 1f)]
        [SerializeField] private float _highSpeedTurnScale = 0.42f;

        private readonly RaycastHit[] _raycastHits = new RaycastHit[RaycastBufferSize];

        private Rigidbody _rb;
        private IScootyInput _inputProvider;
        private ScootyTelemetry _telemetry;

        private bool _isRegistered;
        private bool _isGrounded;
        private bool _isDrifting;
        private bool _isBoosting;
        private float _boostAmount;
        private float _smoothedSteer;
        private float _steerVelocity;
        private float _currentLeanAngle;
        private float _prevFixedYaw;
        private float _targetFixedYaw;
        private float _lastFixedTime;

        public event Action OnBoostStart;
        public event Action OnDriftStart;
        public event Action OnDriftEnd;

        public ref readonly ScootyTelemetry Telemetry => ref _telemetry;
        public ScootyStatsSO Stats => _stats;

        /// <summary>
        /// Returns smoothly interpolated heading yaw in degrees for the current render frame
        /// without mutating the Rigidbody's Transform during Update().
        /// </summary>
        public float GetInterpolatedYaw()
        {
            float fixedDt = Time.fixedDeltaTime;
            float alpha = fixedDt > 0.0001f ? Mathf.Clamp01((Time.time - _lastFixedTime) / fixedDt) : 1f;
            return Mathf.LerpAngle(_prevFixedYaw, _targetFixedYaw, alpha);
        }

        public void Initialize(IScootyInput inputProvider, SimulationRunner simulationRunner, ScootyStatsSO stats = null)
        {
            _inputProvider = inputProvider;
            if (stats != null)
            {
                _stats = stats;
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
        }

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            // Freeze all physics-induced rotation (X/Y/Z) so oblique wall/traffic impacts never spin the Rigidbody;
            // all intentional yaw steering is applied deterministically via Rigidbody.MoveRotation.
            _rb.constraints |= RigidbodyConstraints.FreezeRotation;

            if (_trackRoadMask.value == 0)
            {
                int roadLayer = LayerMask.NameToLayer("TrackRoad");
                if (roadLayer >= 0)
                {
                    _trackRoadMask = 1 << roadLayer;
                }
            }

            if (_inputProvider == null && _inputProviderBehaviour != null)
            {
                _inputProvider = _inputProviderBehaviour as IScootyInput;
            }

            _boostAmount = Mathf.Clamp01(_startingBoost);
            _telemetry.BoostAmount = _boostAmount;

            _targetFixedYaw = _rb.rotation.eulerAngles.y;
            _prevFixedYaw = _targetFixedYaw;
            _lastFixedTime = Time.fixedTime;
        }

        private void OnEnable()
        {
            _targetFixedYaw = _rb != null ? _rb.rotation.eulerAngles.y : transform.eulerAngles.y;
            _prevFixedYaw = _targetFixedYaw;
            _lastFixedTime = Time.fixedTime;
            RegisterWithRunner();
        }

        private void OnDisable()
        {
            UnregisterFromRunner();
        }

        public void FixedTick(float fixedDt)
        {
            if (_stats == null || _rb == null) return;

            Vector3 postPhysicsVel = _rb.linearVelocity;
            postPhysicsVel.y = 0f;
            float postPhysicsSpeedMps = postPhysicsVel.magnitude;

            ScootyInputState input = _inputProvider != null ? _inputProvider.SampleInput() : default;

            ApplyTwoPointSuspension();
            StepMovement(in input, fixedDt);
            UpdateTelemetry(postPhysicsSpeedMps, fixedDt);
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

        private void ApplyTwoPointSuspension()
        {
            float rayLength = _suspensionOriginHeight + _stats.HoverHeight + SuspensionExtraReach;
            Vector3 forward = Quaternion.Euler(0f, _targetFixedYaw, 0f) * Vector3.forward;
            Vector3 baseOrigin = _rb.position + Vector3.up * _suspensionOriginHeight;

            bool frontHit = StepSuspensionRay(baseOrigin + forward * _frontAxleOffsetZ, Vector3.down, rayLength);
            bool rearHit = StepSuspensionRay(baseOrigin + forward * _rearAxleOffsetZ, Vector3.down, rayLength);
            _isGrounded = frontHit || rearHit;
        }

        private bool StepSuspensionRay(Vector3 origin, Vector3 direction, float rayLength)
        {
            int hitCount = Physics.RaycastNonAlloc(origin, direction, _raycastHits, rayLength, _trackRoadMask, QueryTriggerInteraction.Ignore);
            if (hitCount <= 0) return false;

            float nearestDistance = _raycastHits[0].distance;
            for (int i = 1; i < hitCount; i++)
            {
                if (_raycastHits[i].distance < nearestDistance)
                {
                    nearestDistance = _raycastHits[i].distance;
                }
            }

            float groundClearance = nearestDistance - _suspensionOriginHeight;
            float compression = _stats.HoverHeight - groundClearance;
            if (compression <= 0f) return true;

            float verticalVel = _rb.GetPointVelocity(origin).y;
            float springAccel = (compression * _stats.SuspensionStiffness) - (verticalVel * _stats.SuspensionDamping);
            if (springAccel > 0f)
            {
                // Divide across 2 suspension points so stiffness/damping values match combined vertical response.
                _rb.AddForce(Vector3.up * (springAccel * 0.5f), ForceMode.Acceleration);
            }

            return true;
        }

        private void StepMovement(in ScootyInputState input, float fixedDt)
        {
            if (_rb.angularVelocity.sqrMagnitude > 0f)
            {
                _rb.angularVelocity = Vector3.zero;
            }

            Quaternion physicsRot = Quaternion.Euler(0f, _targetFixedYaw, 0f);
            Vector3 forward = physicsRot * Vector3.forward;
            Vector3 right = physicsRot * Vector3.right;

            Vector3 velocity = _rb.linearVelocity;
            float forwardSpeed = Vector3.Dot(velocity, forward);
            float lateralSpeed = Vector3.Dot(velocity, right);

            // Boost state & drain
            bool wantsBoost = input.BoostPressed && _boostAmount > 0f;
            if (wantsBoost)
            {
                if (!_isBoosting && _boostAmount >= MinBoostToActivate)
                {
                    _isBoosting = true;
                    OnBoostStart?.Invoke();
                }

                if (_isBoosting)
                {
                    _boostAmount = Mathf.Max(0f, _boostAmount - _stats.BoostDrainRate * fixedDt);
                    if (_boostAmount <= 0f)
                    {
                        _isBoosting = false;
                    }
                }
            }
            else
            {
                _isBoosting = false;
            }

            // Drift state & boost charging
            bool canDrift = _isGrounded && input.IsDrifting && forwardSpeed > MinDriftSpeedMps && Mathf.Abs(input.Steer) > 0.05f;
            if (canDrift != _isDrifting)
            {
                _isDrifting = canDrift;
                if (_isDrifting)
                {
                    OnDriftStart?.Invoke();
                }
                else
                {
                    OnDriftEnd?.Invoke();
                }
            }

            if (_isDrifting)
            {
                _boostAmount = Mathf.Min(1f, _boostAmount + BoostChargePerSecond * fixedDt);
            }

            // Steering: progressive SmoothDamp input + natural high-speed turn-rate attenuation
            _smoothedSteer = Mathf.SmoothDamp(_smoothedSteer, input.Steer, ref _steerVelocity, _steerSmoothTime, Mathf.Infinity, fixedDt);
            float speedNorm = _stats.TopSpeedMps > 0.01f ? Mathf.Clamp01(Mathf.Abs(forwardSpeed) / _stats.TopSpeedMps) : 0f;
            float highSpeedFactor = Mathf.Lerp(0.9f, _highSpeedTurnScale, speedNorm);
            float turnMultiplier = _isDrifting ? _stats.DriftTurnMultiplier : 1f;
            float minMoveSteerFactor = Mathf.Clamp01(Mathf.Abs(forwardSpeed) / 3f);
            if (Mathf.Abs(input.Throttle) > 0.05f && minMoveSteerFactor < 0.35f)
            {
                minMoveSteerFactor = 0.35f;
            }
            _prevFixedYaw = _targetFixedYaw;
            _lastFixedTime = Time.fixedTime;

            float reverseSign = forwardSpeed < -0.5f ? -1f : 1f;
            float yawDelta = _smoothedSteer * _stats.TurnRateDeg * highSpeedFactor * turnMultiplier * minMoveSteerFactor * reverseSign * fixedDt;
            if (Mathf.Abs(yawDelta) > 0.0001f)
            {
                _targetFixedYaw += yawDelta;
                physicsRot = Quaternion.Euler(0f, _targetFixedYaw, 0f);
                _rb.MoveRotation(physicsRot);
                forward = physicsRot * Vector3.forward;
                right = physicsRot * Vector3.right;
            }

            // Longitudinal speed control
            float topSpeed = _isBoosting ? _stats.TopSpeedMps * _stats.BoostMultiplier : _stats.TopSpeedMps;
            if (_isBoosting)
            {
                float boostAccel = _stats.Acceleration * _stats.BoostMultiplier;
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, topSpeed, boostAccel * fixedDt);
            }
            else if (input.Throttle > 0.05f)
            {
                float targetForward = topSpeed * Mathf.Clamp01(input.Throttle);
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, targetForward, _stats.Acceleration * fixedDt);
            }
            else if (input.Throttle < -0.05f)
            {
                if (forwardSpeed > 0.5f)
                {
                    forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, _stats.BrakeForce * fixedDt);
                }
                else
                {
                    float targetReverse = -_stats.ReverseSpeedMps * Mathf.Clamp01(-input.Throttle);
                    forwardSpeed = Mathf.MoveTowards(forwardSpeed, targetReverse, _stats.Acceleration * fixedDt);
                }
            }
            else
            {
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, CoastDeceleration * fixedDt);
            }

            // Lateral grip vs rear-slip drift
            float gripFactor = _isDrifting ? (1f - _stats.DriftSlipFactor) * 0.35f : 1f;
            float lateralGripAccel = NormalLateralGrip * gripFactor;
            if (_isDrifting)
            {
                float slipTarget = -_smoothedSteer * forwardSpeed * _stats.DriftSlipFactor * 0.45f;
                lateralSpeed = Mathf.MoveTowards(lateralSpeed, slipTarget, lateralGripAccel * fixedDt);
            }
            else
            {
                lateralSpeed = Mathf.MoveTowards(lateralSpeed, 0f, lateralGripAccel * fixedDt);
            }

            Vector3 newVelocity = forward * forwardSpeed + right * lateralSpeed;
            // Prevent oblique wall contacts from combining forward + lateral speed above topSpeed
            float horizSq = newVelocity.x * newVelocity.x + newVelocity.z * newVelocity.z;
            float maxAllowedSpeed = _isBoosting ? topSpeed : Mathf.Max(_stats.TopSpeedMps, Mathf.Abs(forwardSpeed));
            if (horizSq > maxAllowedSpeed * maxAllowedSpeed)
            {
                float scale = maxAllowedSpeed / Mathf.Sqrt(horizSq);
                newVelocity.x *= scale;
                newVelocity.z *= scale;
            }
            newVelocity.y = velocity.y;
            _rb.linearVelocity = newVelocity;
        }

        private void UpdateTelemetry(float speedMps, float fixedDt)
        {
            float speedKmh = speedMps * 3.6f;

            float speedRatio = _stats.TopSpeedKmh > 0.01f ? Mathf.Clamp01(speedKmh / _stats.TopSpeedKmh) : 0f;
            float leanBoost = _isDrifting ? 1.15f : 1f;
            float targetLean = _smoothedSteer * _stats.MaxLeanAngle * Mathf.Clamp01(speedRatio * 1.4f + 0.15f) * leanBoost;
            targetLean = Mathf.Clamp(targetLean, -_stats.MaxLeanAngle * 1.15f, _stats.MaxLeanAngle * 1.15f);
            _currentLeanAngle = Mathf.Lerp(_currentLeanAngle, targetLean, fixedDt * LeanSmoothSpeed);

            _telemetry.SpeedKmh = speedKmh;
            _telemetry.NormalizedSpeed = speedRatio;
            _telemetry.LeanAngle = _currentLeanAngle;
            _telemetry.IsDrifting = _isDrifting;
            _telemetry.IsBoosting = _isBoosting;
            _telemetry.BoostAmount = _boostAmount;
            _telemetry.IsGhosted = false;
        }
    }
}
