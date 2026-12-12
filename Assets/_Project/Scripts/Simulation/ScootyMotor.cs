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
        private const int RaycastBufferSize = 4;
        private const float SuspensionExtraReach = 0.2f;
        private const float NormalLateralGrip = 18f;
        private const float CoastDeceleration = 8f;
        private const float DriftCoastDeceleration = 2f;
        private const float DriftMomentumFloorMinRatio = 0.78f;
        private const float DriftMomentumFloorCapRatio = 0.85f;
        private const float BoostChargePerSecond = 0.35f;
        private const float MinBoostToActivate = 0.05f;
        private const float MinDriftSpeedMps = 4f;
        private const float LeanSmoothSpeed = 10f;
        private const float MaxDriftSlipAngleDeg = 24f;
        private const float MaxHandlebarSteerDeg = 24f;
        private const float CounterSteerAngleDeg = 18f;
        private const float FallSlideDeceleration = 14f;
        private const float CutMinSinAngle = 0.44f;          // ~26 deg: shallower impacts are treated as cuts (no fall/respawn)
        private const float PerpendicularMinSinAngle = 0.955f; // ~73-90 deg: square nose-on impacts stop upright on the spot
        private const float RecoverySpeedFactor = 0.30f;
        private const float MinRecoverySpeedMps = 6.5f;
        private const float MaxRecoverySpeedRatio = 0.36f;
        private const float DebugSuperBoostMultiplier = 2.0f;
        private const float DebugSuperBoostAccelMultiplier = 2.4f;
        private const float DividedRoadMinWidthMeters = 12.5f;

        [Header("Core References")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyStatsSO _stats;
        [SerializeField] private MonoBehaviour _inputProviderBehaviour;
        [SerializeField] private Transform _roadCenterNodesRoot;
        [SerializeField] private BakedSplineAsset _bakedSpline;

        [Header("2-Point Suspension Geometry")]
        [SerializeField] private float _frontAxleOffsetZ = 0.65f;
        [SerializeField] private float _rearAxleOffsetZ = -0.65f;
        [SerializeField] private float _suspensionOriginHeight = 0.45f;
        [SerializeField] private LayerMask _trackRoadMask;

        [Header("Initial State")]
        [Range(0f, 1f)]
        [SerializeField] private float _startingBoost = 0.5f;

        [Header("Arcade Steering & Drift Feel")]
        [Range(0.02f, 0.25f)]
        [SerializeField] private float _steerSmoothTime = 0.08f;
        [Range(0.02f, 0.15f)]
        [SerializeField] private float _driftSteerSmoothTime = 0.055f;
        [Range(0.2f, 1f)]
        [SerializeField] private float _highSpeedTurnScale = 0.42f;
        [Range(0.4f, 1f)]
        [SerializeField] private float _driftHighSpeedTurnScale = 0.78f;
        [Range(1f, 1.8f)]
        [SerializeField] private float _driftTurnAssist = 1.08f;

        [Header("Side Crash Fall & Center-Road Respawn")]
        [SerializeField] private float _majorCrashMinSpeedKmh = 90f;
        [SerializeField] private float _fallDuration = 0.55f;
        [SerializeField] private float _respawnBlinkDuration = 1.75f;
        [SerializeField] private float _outOfBoundsMarginY = 3.5f;

        private readonly RaycastHit[] _raycastHits = new RaycastHit[RaycastBufferSize];

        private Rigidbody _rb;
        private IScootyInput _inputProvider;
        private ScootyTelemetry _telemetry;

        private Vector3[] _trackCenters;
        private Vector3[] _trackForwards;
        private Vector3[] _trackRights;
        private float[] _trackWidths;
        private float[] _trackLeftWidths;
        private float[] _trackRightWidths;
        private float[] _trackDividerWidths;
        private float _minTrackY;

        private int _scootyLayer;
        private int _scootyGhostedLayer;
        private int _trackWallLayer;
        private int _trafficSolidLayer;

        private bool _isRegistered;
        private bool _isGrounded;
        private bool _isDrifting;
        private bool _isBoosting;
        private float _boostAmount;
        private float _driftSpeedFloor;
        private float _smoothedSteer;
        private float _steerVelocity;
        private float _currentLeanAngle;
        private float _steerVisualAngle;
        private float _driftSlipAngle;
        private float _forwardSpeedMps;
        private float _prevFixedYaw;
        private float _targetFixedYaw;
        private float _lastFixedTime;
        private float _preCrashSpeedMps;
        private Vector3 _lastIntendedHorizVel;

        private ScootyCrashState _crashState;
        private float _crashTimer;
        private float _offTrackTimer;
        private sbyte _fallSideSign = 1;
        private bool _isDebugUnlimitedBoost;

        public event Action OnBoostStart;
        public event Action OnDriftStart;
        public event Action OnDriftEnd;
        public event Action OnSideCrashFall;
        public event Action OnRespawn;

        public ref readonly ScootyTelemetry Telemetry => ref _telemetry;
        public ScootyStatsSO Stats => _stats;
        public float ForwardSpeedMps => _forwardSpeedMps;
        public bool IsDebugUnlimitedBoostActive => _isDebugUnlimitedBoost;

        public void SetDebugUnlimitedBoost(bool enabled)
        {
            _isDebugUnlimitedBoost = enabled;
            if (enabled)
            {
                _boostAmount = 1f;
                _telemetry.BoostAmount = 1f;
            }
            _telemetry.IsDebugUnlimitedBoostActive = enabled;
        }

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

            _scootyLayer = LayerMask.NameToLayer("Scooty");
            if (_scootyLayer < 0) _scootyLayer = gameObject.layer;
            _scootyGhostedLayer = LayerMask.NameToLayer("ScootyGhosted");
            if (_scootyGhostedLayer < 0) _scootyGhostedLayer = _scootyLayer;
            _trackWallLayer = LayerMask.NameToLayer("TrackWall");
            _trafficSolidLayer = LayerMask.NameToLayer("TrafficSolid");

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

            CacheTrackCenterline();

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

            if (_crashState == ScootyCrashState.Falling)
            {
                ApplyTwoPointSuspension();
                StepFalling(fixedDt);
                UpdateTelemetry(_rb.linearVelocity.magnitude, fixedDt);
                return;
            }

            if (_crashState == ScootyCrashState.Respawning)
            {
                _crashTimer -= fixedDt;
                if (_crashTimer <= 0f)
                {
                    _crashTimer = 0f;
                    _crashState = ScootyCrashState.None;
                    SetPhysicsLayer(_scootyLayer);
                }
            }

            ScootyInputState input = _inputProvider != null ? _inputProvider.SampleInput() : default;

            ApplyTwoPointSuspension();

            // Trigger safety fall only if vehicle somehow exits below track bounds
            if (_crashState == ScootyCrashState.None)
            {
                if (_rb.position.y < _minTrackY - _outOfBoundsMarginY)
                {
                    BeginSideCrashFall(_fallSideSign);
                    StepFalling(fixedDt);
                    UpdateTelemetry(0f, fixedDt);
                    return;
                }

                if (!_isGrounded)
                {
                    _offTrackTimer += fixedDt;
                    if (_offTrackTimer >= 1.4f && _rb.position.y < _minTrackY + 0.25f)
                    {
                        BeginSideCrashFall(_fallSideSign);
                        StepFalling(fixedDt);
                        UpdateTelemetry(0f, fixedDt);
                        return;
                    }
                }
                else
                {
                    _offTrackTimer = 0f;
                }
            }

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

            // Boost state & drain (unlimited super-boost overrides drain when throttling forward)
            if (_isDebugUnlimitedBoost)
            {
                _boostAmount = 1f;
            }

            bool debugBoostActive = _isDebugUnlimitedBoost && input.Throttle > 0.05f && !input.Brake && !input.Reverse;
            bool wantsBoost = debugBoostActive || (!_isDebugUnlimitedBoost && input.Boost && _boostAmount > 0f);
            if (wantsBoost)
            {
                if (!_isBoosting && (_isDebugUnlimitedBoost || _boostAmount >= MinBoostToActivate))
                {
                    _isBoosting = true;
                    OnBoostStart?.Invoke();
                }

                if (_isBoosting && !_isDebugUnlimitedBoost)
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

            // Drift state & boost charging (sustain even across brief mid-corner steer transitions)
            bool hasSteerForEntry = _isDrifting || Mathf.Abs(input.Steer) > 0.05f;
            bool canDrift = _isGrounded && input.Drift && forwardSpeed > MinDriftSpeedMps && hasSteerForEntry;
            if (canDrift != _isDrifting)
            {
                _isDrifting = canDrift;
                if (_isDrifting)
                {
                    // Preserve momentum (~78-85% of entry speed, capped within top speed envelope)
                    _driftSpeedFloor = Mathf.Clamp(
                        forwardSpeed * DriftMomentumFloorMinRatio,
                        MinDriftSpeedMps,
                        _stats.TopSpeedMps * DriftMomentumFloorCapRatio);
                    OnDriftStart?.Invoke();
                }
                else
                {
                    _driftSpeedFloor = 0f;
                    OnDriftEnd?.Invoke();
                }
            }

            if (_isDrifting)
            {
                _boostAmount = Mathf.Min(1f, _boostAmount + BoostChargePerSecond * fixedDt);
            }

            // Steering: progressive SmoothDamp input + responsive corner rotation during drift
            float activeSmoothTime = _isDrifting ? _driftSteerSmoothTime : _steerSmoothTime;
            _smoothedSteer = Mathf.SmoothDamp(_smoothedSteer, input.Steer, ref _steerVelocity, activeSmoothTime, Mathf.Infinity, fixedDt);
            float speedNorm = _stats.TopSpeedMps > 0.01f ? Mathf.Clamp01(Mathf.Abs(forwardSpeed) / _stats.TopSpeedMps) : 0f;
            float highSpeedFactor = _isDrifting
                ? Mathf.Lerp(0.95f, _driftHighSpeedTurnScale, speedNorm)
                : Mathf.Lerp(0.9f, _highSpeedTurnScale, speedNorm);
            float turnMultiplier = _isDrifting ? (_stats.DriftTurnMultiplier * _driftTurnAssist) : 1f;
            float minMoveSteerFactor = Mathf.Clamp01(Mathf.Abs(forwardSpeed) / 3f);
            if ((input.Throttle > 0.05f || input.Brake || input.Reverse) && minMoveSteerFactor < 0.35f)
            {
                minMoveSteerFactor = 0.35f;
            }
            _prevFixedYaw = _targetFixedYaw;
            _lastFixedTime = Time.fixedTime;

            float reverseBlend = forwardSpeed < -0.1f ? Mathf.Clamp01((-forwardSpeed - 0.1f) / 1.2f) : 0f;
            float reverseSign = Mathf.Lerp(1f, -1f, reverseBlend);
            float reverseTurnScale = Mathf.Lerp(1f, 0.45f, reverseBlend);
            float yawDelta = _smoothedSteer * _stats.TurnRateDeg * highSpeedFactor * turnMultiplier * minMoveSteerFactor * reverseSign * reverseTurnScale * fixedDt;
            if (Mathf.Abs(yawDelta) > 0.0001f)
            {
                _targetFixedYaw += yawDelta;
                physicsRot = Quaternion.Euler(0f, _targetFixedYaw, 0f);
                _rb.MoveRotation(physicsRot);
                forward = physicsRot * Vector3.forward;
                right = physicsRot * Vector3.right;
            }

            // Longitudinal speed control (decoupled Boost / Brake / Reverse / Forward Throttle + Drift momentum floor)
            float activeBoostMult = _isDebugUnlimitedBoost ? DebugSuperBoostMultiplier : _stats.BoostMultiplier;
            float topSpeed = _isBoosting ? _stats.TopSpeedMps * activeBoostMult : _stats.TopSpeedMps;
            if (_isBoosting)
            {
                float accelMult = _isDebugUnlimitedBoost ? DebugSuperBoostAccelMultiplier : _stats.BoostMultiplier;
                float boostAccel = _stats.Acceleration * accelMult;
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, topSpeed, boostAccel * fixedDt);
            }
            else if (input.Brake && !_isDrifting)
            {
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, _stats.BrakeForce * fixedDt);
            }
            else if (input.Reverse && !_isDrifting)
            {
                if (forwardSpeed > 0.35f)
                {
                    forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, _stats.BrakeForce * fixedDt);
                }
                else
                {
                    float targetReverse = -_stats.ReverseSpeedMps;
                    forwardSpeed = Mathf.MoveTowards(forwardSpeed, targetReverse, _stats.Acceleration * fixedDt);
                }
            }
            else if (input.Throttle > 0.05f)
            {
                float targetForward = topSpeed * Mathf.Clamp01(input.Throttle);
                if (_isDrifting)
                {
                    targetForward = Mathf.Max(targetForward, _driftSpeedFloor);
                }
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, targetForward, _stats.Acceleration * fixedDt);
                if (_isDrifting && forwardSpeed < _driftSpeedFloor)
                {
                    forwardSpeed = _driftSpeedFloor;
                }
            }
            else if (_isDrifting)
            {
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, _driftSpeedFloor, DriftCoastDeceleration * fixedDt);
                if (forwardSpeed < _driftSpeedFloor)
                {
                    forwardSpeed = _driftSpeedFloor;
                }
            }
            else
            {
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, CoastDeceleration * fixedDt);
            }

            // Lateral grip vs real-world rear-wheel slip during drift
            float gripFactor = _isDrifting ? Mathf.Clamp(1f - _stats.DriftSlipFactor, 0.25f, 0.65f) * 0.4f : 1f;
            float lateralGripAccel = NormalLateralGrip * gripFactor;
            if (_isDrifting)
            {
                float slipTarget = -_smoothedSteer * forwardSpeed * Mathf.Max(_stats.DriftSlipFactor, 0.42f) * 0.55f;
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
            _lastIntendedHorizVel = new Vector3(newVelocity.x, 0f, newVelocity.z);
            _forwardSpeedMps = Vector3.Dot(newVelocity, forward);
        }

        private void UpdateTelemetry(float speedMps, float fixedDt)
        {
            float speedKmh = speedMps * 3.6f;

            float speedRatio = _stats.TopSpeedKmh > 0.01f ? Mathf.Clamp01(speedKmh / _stats.TopSpeedKmh) : 0f;
            float leanBoost = _isDrifting ? 1.15f : 1f;
            float reverseLeanBlend = _forwardSpeedMps < -0.1f ? Mathf.Clamp01((-_forwardSpeedMps - 0.1f) / 1.2f) : 0f;
            float reverseLeanScale = Mathf.Lerp(1f, -0.35f, reverseLeanBlend);
            float targetLean = _crashState == ScootyCrashState.Falling
                ? 0f
                : _smoothedSteer * _stats.MaxLeanAngle * Mathf.Clamp01(speedRatio * 1.4f + 0.15f) * leanBoost * reverseLeanScale;
            targetLean = Mathf.Clamp(targetLean, -_stats.MaxLeanAngle * 1.15f, _stats.MaxLeanAngle * 1.15f);
            _currentLeanAngle = Mathf.Lerp(_currentLeanAngle, targetLean, fixedDt * LeanSmoothSpeed);

            float targetSlip = (_crashState == ScootyCrashState.None || _crashState == ScootyCrashState.Respawning) && _isDrifting
                ? _smoothedSteer * MaxDriftSlipAngleDeg * Mathf.Clamp(speedRatio * 1.35f, 0.55f, 1f)
                : 0f;
            _driftSlipAngle = Mathf.Lerp(_driftSlipAngle, targetSlip, fixedDt * (_isDrifting ? 10f : 8f));

            float targetHandlebar = (_crashState == ScootyCrashState.None || _crashState == ScootyCrashState.Respawning)
                ? (_isDrifting ? -_smoothedSteer * CounterSteerAngleDeg : _smoothedSteer * MaxHandlebarSteerDeg * reverseLeanScale)
                : 0f;
            _steerVisualAngle = Mathf.Lerp(_steerVisualAngle, targetHandlebar, fixedDt * 12f);

            _telemetry.SpeedKmh = speedKmh;
            _telemetry.NormalizedSpeed = speedRatio;
            _telemetry.LeanAngle = _currentLeanAngle;
            _telemetry.SteerVisualAngle = _steerVisualAngle;
            _telemetry.DriftSlipAngle = _driftSlipAngle;
            _telemetry.IsDrifting = _isDrifting && _crashState != ScootyCrashState.Falling;
            _telemetry.IsBoosting = _isBoosting && _crashState != ScootyCrashState.Falling;
            _telemetry.BoostAmount = _boostAmount;
            _telemetry.CrashState = _crashState;
            _telemetry.FallProgress = _crashState == ScootyCrashState.Falling && _fallDuration > 0.001f
                ? Mathf.Clamp01(_crashTimer / _fallDuration)
                : 0f;
            _telemetry.FallSideSign = _fallSideSign;
            _telemetry.IsGhosted = _crashState == ScootyCrashState.Respawning;
            _telemetry.IsDebugUnlimitedBoostActive = _isDebugUnlimitedBoost;
        }

        private void OnCollisionEnter(Collision col)
        {
            EvaluateMajorCrashCollision(col);
        }

        private void EvaluateMajorCrashCollision(Collision col)
        {
            if (_crashState != ScootyCrashState.None || col == null || col.contactCount <= 0) return;

            int otherLayer = col.gameObject.layer;
            if (otherLayer != _trackWallLayer && otherLayer != _trafficSolidLayer) return;

            ContactPoint contact = col.GetContact(0);
            Vector3 horizNormal = new Vector3(contact.normal.x, 0f, contact.normal.z);
            float nSq = horizNormal.sqrMagnitude;
            if (nSq < 0.001f) return;
            horizNormal /= Mathf.Sqrt(nSq);

            // Evaluate true pre-impact speed & collision angle relative to the wall
            Vector3 relHoriz = new Vector3(col.relativeVelocity.x, 0f, col.relativeVelocity.z);
            float preSpeedMps = Mathf.Max(_lastIntendedHorizVel.magnitude, relHoriz.magnitude);
            float preSpeedKmh = preSpeedMps * 3.6f;

            Quaternion rot = Quaternion.Euler(0f, _targetFixedYaw, 0f);
            Vector3 forward = rot * Vector3.forward;
            Vector3 right = rot * Vector3.right;

            Vector3 travelDir = _lastIntendedHorizVel.sqrMagnitude > 0.25f
                ? _lastIntendedHorizVel.normalized
                : forward;

            // 0 = parallel graze/cut, 1 = 90 deg perpendicular head-on into barrier
            float impactSin = Mathf.Clamp01(-Vector3.Dot(travelDir, horizNormal));
            float noseAlignment = Mathf.Abs(Vector3.Dot(forward, horizNormal));
            float sideDot = Vector3.Dot(right, horizNormal);

            // Case A: Exact / near-perpendicular head-on impact stops upright on the spot (no fall, no respawn)
            if (impactSin >= PerpendicularMinSinAngle || noseAlignment >= PerpendicularMinSinAngle || Mathf.Abs(sideDot) < 0.22f)
            {
                if (impactSin >= 0.80f)
                {
                    Vector3 v = _rb.linearVelocity;
                    _rb.linearVelocity = new Vector3(0f, v.y, 0f);
                    _lastIntendedHorizVel = Vector3.zero;
                    _forwardSpeedMps = 0f;
                }
                return;
            }

            // Case B: Mild speed (<= 90 km/h) OR shallow cut/scrape (<= ~26 deg): physics slows/deflects naturally
            if (preSpeedKmh <= _majorCrashMinSpeedKmh || impactSin <= CutMinSinAngle)
            {
                return;
            }

            // Case C: High speed (> 90 km/h) AND major angled side crash (~26..73 deg): fall & center-road respawn
            sbyte sideSign = sideDot >= 0f ? (sbyte)-1 : (sbyte)1;
            BeginSideCrashFall(sideSign);
        }

        private void BeginSideCrashFall(sbyte fallSideSign)
        {
            if (_crashState == ScootyCrashState.Falling) return;

            _crashState = ScootyCrashState.Falling;
            _crashTimer = 0f;
            _offTrackTimer = 0f;
            _fallSideSign = fallSideSign;

            float intendedSpeed = _lastIntendedHorizVel.magnitude;
            _preCrashSpeedMps = Mathf.Max(intendedSpeed, Mathf.Abs(_forwardSpeedMps));

            if (_isDrifting)
            {
                _isDrifting = false;
                _driftSpeedFloor = 0f;
                OnDriftEnd?.Invoke();
            }
            _isBoosting = false;

            SetPhysicsLayer(_scootyGhostedLayer);
            OnSideCrashFall?.Invoke();
        }

        private void StepFalling(float fixedDt)
        {
            _crashTimer += fixedDt;

            if (_rb.angularVelocity.sqrMagnitude > 0f)
            {
                _rb.angularVelocity = Vector3.zero;
            }

            Vector3 vel = _rb.linearVelocity;
            Vector3 horizVel = new Vector3(vel.x, 0f, vel.z);
            horizVel = Vector3.MoveTowards(horizVel, Vector3.zero, FallSlideDeceleration * fixedDt);
            _rb.linearVelocity = new Vector3(horizVel.x, vel.y, horizVel.z);
            _forwardSpeedMps = horizVel.magnitude;

            if (_crashTimer >= _fallDuration)
            {
                RespawnAtRoadCenter();
            }
        }

        private void RespawnAtRoadCenter()
        {
            FindNearestTrackCenter(out Vector3 centerPos, out Vector3 centerFwd, out int bestIdx);

            Vector3 spawnPos = centerPos;
            bool hasDividerArrays = _trackDividerWidths != null && _trackLeftWidths != null && _trackRightWidths != null &&
                                    bestIdx >= 0 && bestIdx < _trackDividerWidths.Length;
            if (hasDividerArrays)
            {
                float divW = _trackDividerWidths[bestIdx];
                if (divW > 0.15f)
                {
                    Vector3 rightVec = (_trackRights != null && bestIdx < _trackRights.Length)
                        ? _trackRights[bestIdx]
                        : Vector3.Cross(Vector3.up, centerFwd).normalized;
                    float sideDot = Vector3.Dot(_rb.position - centerPos, rightVec);
                    float sideWidth = sideDot > 0.25f ? _trackRightWidths[bestIdx] : _trackLeftWidths[bestIdx];
                    float sideSign = sideDot > 0.25f ? 1f : -1f;
                    float offset = sideSign * (divW * 0.5f + sideWidth * BakedSplineAsset.InnerLaneCarriagewayFraction);
                    spawnPos += rightVec * offset;
                }
            }
            else if (_trackWidths != null && bestIdx >= 0 && bestIdx < _trackWidths.Length &&
                     _trackWidths[bestIdx] >= DividedRoadMinWidthMeters)
            {
                float roadW = _trackWidths[bestIdx];
                Vector3 rightVec = (_trackRights != null && bestIdx < _trackRights.Length)
                    ? _trackRights[bestIdx]
                    : Vector3.Cross(Vector3.up, centerFwd).normalized;
                float sideDot = Vector3.Dot(_rb.position - centerPos, rightVec);
                float laneRatio = sideDot > 0.25f ? BakedSplineAsset.RightFastRatio : BakedSplineAsset.LeftSlowRatio;
                spawnPos += rightVec * (roadW * laneRatio);
            }

            _rb.angularVelocity = Vector3.zero;

            Quaternion respawnRot = Quaternion.LookRotation(centerFwd, Vector3.up);
            _targetFixedYaw = respawnRot.eulerAngles.y;
            _prevFixedYaw = _targetFixedYaw;
            _lastFixedTime = Time.fixedTime;

            float hoverY = _stats != null ? _stats.HoverHeight : 0.45f;
            _rb.position = spawnPos + Vector3.up * (hoverY + 0.08f);
            _rb.rotation = respawnRot;

            // Keep rolling forward momentum in the center lane so recovery feels continuous and alive, not like a dead stop
            float maxRecovery = _stats != null ? _stats.TopSpeedMps * MaxRecoverySpeedRatio : 16f;
            float recoverySpeed = Mathf.Clamp(_preCrashSpeedMps * RecoverySpeedFactor, MinRecoverySpeedMps, maxRecovery);
            Vector3 recoveryVel = centerFwd * recoverySpeed;
            _rb.linearVelocity = recoveryVel;

            _smoothedSteer = 0f;
            _steerVelocity = 0f;
            _currentLeanAngle = 0f;
            _steerVisualAngle = 0f;
            _driftSlipAngle = 0f;
            _forwardSpeedMps = recoverySpeed;
            _lastIntendedHorizVel = recoveryVel;
            _preCrashSpeedMps = 0f;
            _offTrackTimer = 0f;

            _crashState = ScootyCrashState.Respawning;
            _crashTimer = _respawnBlinkDuration;
            SetPhysicsLayer(_scootyGhostedLayer);
            OnRespawn?.Invoke();
        }

        private void CacheTrackCenterline()
        {
            if (_bakedSpline != null && _bakedSpline.Positions != null && _bakedSpline.Positions.Length > 0)
            {
                Vector3[] positions = _bakedSpline.Positions;
                Vector3[] tangents = _bakedSpline.Tangents;
                Vector3[] rights = _bakedSpline.RightVectors;
                float[] widths = _bakedSpline.RoadWidths;
                float[] leftWidths = _bakedSpline.LeftCarriagewayWidths;
                float[] rightWidths = _bakedSpline.RightCarriagewayWidths;
                float[] dividerWidths = _bakedSpline.DividerWidths;
                int splineCount = positions.Length;
                _trackCenters = new Vector3[splineCount];
                _trackForwards = new Vector3[splineCount];
                _trackRights = new Vector3[splineCount];
                _trackWidths = new float[splineCount];
                _trackLeftWidths = (leftWidths != null && leftWidths.Length == splineCount) ? leftWidths : null;
                _trackRightWidths = (rightWidths != null && rightWidths.Length == splineCount) ? rightWidths : null;
                _trackDividerWidths = (dividerWidths != null && dividerWidths.Length == splineCount) ? dividerWidths : null;
                _minTrackY = float.MaxValue;

                for (int i = 0; i < splineCount; i++)
                {
                    Vector3 center = positions[i];
                    Vector3 rawFwd = (tangents != null && i < tangents.Length) ? tangents[i] : Vector3.forward;
                    Vector3 flatFwd = new Vector3(rawFwd.x, 0f, rawFwd.z);
                    if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
                    flatFwd.Normalize();

                    Vector3 rightVec = (rights != null && i < rights.Length)
                        ? rights[i]
                        : Vector3.Cross(Vector3.up, flatFwd).normalized;

                    _trackCenters[i] = center;
                    _trackForwards[i] = flatFwd;
                    _trackRights[i] = rightVec;
                    _trackWidths[i] = (widths != null && i < widths.Length) ? widths[i] : 10f;
                    if (center.y < _minTrackY) _minTrackY = center.y;
                }
                return;
            }

            Transform root = _roadCenterNodesRoot;
            if (root == null)
            {
                GameObject found = GameObject.Find("RoadColliders");
                if (found != null) root = found.transform;
            }

            if (root == null || root.childCount == 0)
            {
                _trackCenters = new[] { transform.position };
                Vector3 fwd = new Vector3(transform.forward.x, 0f, transform.forward.z);
                _trackForwards = new[] { fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward };
                _trackRights = null;
                _trackWidths = null;
                _minTrackY = transform.position.y;
                return;
            }

            int count = root.childCount;
            _trackCenters = new Vector3[count];
            _trackForwards = new Vector3[count];
            _trackRights = null;
            _trackWidths = null;
            _minTrackY = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                Transform seg = root.GetChild(i);
                // RoadCol_i pivot is 0.7m below top road deck surface along seg.up
                Vector3 center = seg.position + seg.up * 0.7f;
                Vector3 flatFwd = new Vector3(seg.forward.x, 0f, seg.forward.z);
                if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;

                _trackCenters[i] = center;
                _trackForwards[i] = flatFwd.normalized;
                if (center.y < _minTrackY) _minTrackY = center.y;
            }
        }

        private void FindNearestTrackCenter(out Vector3 bestCenter, out Vector3 bestForward, out int bestIdx)
        {
            if (_trackCenters == null || _trackCenters.Length == 0)
            {
                bestCenter = transform.position;
                bestForward = Vector3.forward;
                bestIdx = -1;
                return;
            }

            Vector3 curPos = _rb.position;
            bestIdx = 0;
            float bestScore = float.MaxValue;

            for (int i = 0; i < _trackCenters.Length; i++)
            {
                Vector3 p = _trackCenters[i];
                float dx = p.x - curPos.x;
                float dy = p.y - curPos.y;
                float dz = p.z - curPos.z;
                // Slightly weight vertical match so elevated flyover crashes stay on top of the flyover
                float score = dx * dx + dz * dz + dy * dy * 2.25f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }

            bestCenter = _trackCenters[bestIdx];
            bestForward = _trackForwards[bestIdx];
        }

        private void SetPhysicsLayer(int layer)
        {
            if (gameObject.layer != layer)
            {
                gameObject.layer = layer;
            }
        }
    }
}
