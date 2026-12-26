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
        private const int OverlapBufferSize = 4;
        private const float SuspensionExtraReach = 0.2f;
        private const float NormalLateralGrip = 18f;
        private const float CoastDeceleration = 8f;
        private const float MinBoostToActivate = 0.05f;
        private const float AutoExitDriftSpeedMps = 20f / 3.6f;
        private const float LeanSmoothSpeed = 10f;
        private const float MaxDriftSlipAngleDeg = 24f;
        private const float MaxHandlebarSteerDeg = 24f;
        private const float CounterSteerAngleDeg = 18f;
        private const float WipeoutSlideDeceleration = 18f;
        private const float BearableImpactCooldownSeconds = 0.25f;
        private const float BalanceWobbleDurationSeconds = 0.35f;
        private const float WipeoutTipTriggerDeg = 70f;
        private const float WipeoutTipTriggerHoldSeconds = 0.60f;
        private const float BearableMinPostSpeedMps = 5.0f;
        private const float RespawnClearanceHalfExtentsX = 1.05f;
        private const float RespawnClearanceHalfExtentsY = 0.85f;
        private const float RespawnClearanceHalfExtentsZ = 2.10f;
        private const float DebugSuperBoostMultiplier = 2.0f;
        private const float DebugSuperBoostAccelMultiplier = 2.4f;
        private const float DividedRoadMinWidthMeters = 12.5f;
        private const float MiniTurboRequiredDriftSeconds = 0.70f;
        private const float MiniTurboDurationSeconds = 0.65f;
        private const float MiniTurboSpeedMultiplier = 1.12f;
        private const float MiniTurboBoostBonus = 0.10f;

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
        [SerializeField] private float _startingBoost = 0f;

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

        [Header("Safety Out-Of-Bounds Fallback")]
        [SerializeField] private float _outOfBoundsMarginY = 3.5f;

        private readonly RaycastHit[] _raycastHits = new RaycastHit[RaycastBufferSize];
        private readonly Collider[] _overlapColliders = new Collider[OverlapBufferSize];

        private Rigidbody _rb;
        private IScootyInput _inputProvider;
        private float _groundSlopeTanY;
        private float _avgGroundY;
        private bool _hasTwoAxleSlope;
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
        private int _trackRoadLayer;
        private int _trackWallLayer;
        private int _trafficSolidLayer;

        private bool _isRegistered;
        private bool _isGrounded;
        private bool _isDrifting;
        private bool _isBoosting;
        private float _boostAmount;
        private float _driftEntrySpeedMps;
        private float _smoothedSteer;
        private float _steerVelocity;
        private float _currentLeanAngle;
        private float _steerVisualAngle;
        private float _driftSlipAngle;
        private float _forwardSpeedMps;
        private float _prevFixedYaw;
        private float _targetFixedYaw;
        private float _lastFixedTime;
        private Vector3 _lastVelocity;

        private ScootyLifeState _lifeState = ScootyLifeState.Driving;
        private float _lifeTimer;
        private float _bearableCooldownTimer;
        private float _balanceWobbleTimer;
        private float _balanceWobbleIntensity;
        private float _tipOverTimer;
        private float _offTrackTimer;
        private float _wipeoutTiltSide = 1f;
        private int _lastNearestSplineIdx = -1;
        private bool _isDebugUnlimitedBoost;
        private float _driftHoldTimer;
        private float _miniTurboTimer;

        public event Action OnBoostStart;
        public event Action OnDriftStart;
        public event Action OnDriftEnd;
        public event Action<float, Vector3> OnBearableImpact;
        public event Action<float, Vector3> OnWipeout;
        public event Action OnRespawnComplete;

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
        /// Deterministic presentation-only pose/telemetry driver for VictoryDriftController.
        /// Keeps wheel spin, lean, rear drift smoke, sparks, skid trails, and drift SFX active
        /// without uncontrolled Rigidbody impulse or wipeout triggers. Zero-GC.
        /// </summary>
        public void PushVictoryPresentationPose(
            Vector3 worldPos,
            Quaternion worldRot,
            float speedMps,
            float leanAngleDeg,
            bool isDrifting,
            float driftSlipDeg,
            float steerVisualDeg = 0f,
            float pitchDeg = 0f,
            bool rearWheelLock = false)
        {
            if (_rb != null)
            {
                if (!_rb.isKinematic)
                {
                    _rb.linearVelocity = Vector3.zero;
                    _rb.angularVelocity = Vector3.zero;
                    _rb.isKinematic = true;
                }
                _rb.MovePosition(worldPos);
                _rb.MoveRotation(worldRot);
            }
            else
            {
                transform.SetPositionAndRotation(worldPos, worldRot);
            }

            float yaw = worldRot.eulerAngles.y;
            _prevFixedYaw = yaw;
            _targetFixedYaw = yaw;
            _lastFixedTime = Time.fixedTime;
            _forwardSpeedMps = speedMps;

            if (isDrifting != _isDrifting)
            {
                _isDrifting = isDrifting;
                if (_isDrifting) OnDriftStart?.Invoke();
                else OnDriftEnd?.Invoke();
            }
            _isBoosting = false;
            _currentLeanAngle = leanAngleDeg;
            _steerVisualAngle = steerVisualDeg;
            _driftSlipAngle = driftSlipDeg;

            float topMps = _stats != null && _stats.TopSpeedMps > 0.1f ? _stats.TopSpeedMps : 34.7f;
            _telemetry.SpeedKmh = speedMps * 3.6f;
            _telemetry.NormalizedSpeed = Mathf.Clamp01(speedMps / topMps);
            _telemetry.LeanAngle = leanAngleDeg;
            _telemetry.PitchAngle = pitchDeg;
            _telemetry.SteerVisualAngle = steerVisualDeg;
            _telemetry.DriftSlipAngle = driftSlipDeg;
            _telemetry.IsDrifting = isDrifting;
            _telemetry.IsVictoryRearLock = rearWheelLock;
            _telemetry.IsBoosting = false;
            _telemetry.IsGrounded = true;
            _telemetry.LifeState = ScootyLifeState.Driving;
            _telemetry.CrashState = ScootyCrashState.None;
        }

        /// <summary>
        /// Grants boost energy from track pickups (0..1 normalized). Zero-GC.
        /// </summary>
        public void AddBoostEnergy(float amount)
        {
            if (amount <= 0f) return;
            _boostAmount = Mathf.Clamp01(_boostAmount + amount);
            _telemetry.BoostAmount = _boostAmount;
        }

        /// <summary>
        /// Resets boost energy to 0 at race start/restart (unless unlimited debug boost is active).
        /// </summary>
        public void ResetBoostToEmpty()
        {
            if (_isDebugUnlimitedBoost)
            {
                _boostAmount = 1f;
                _telemetry.BoostAmount = 1f;
                return;
            }

            _isBoosting = false;
            _boostAmount = 0f;
            _telemetry.IsBoosting = false;
            _telemetry.BoostAmount = 0f;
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

        public void SetBakedSpline(BakedSplineAsset spline)
        {
            if (spline == null || ReferenceEquals(_bakedSpline, spline))
            {
                return;
            }

            _bakedSpline = spline;
            _lastNearestSplineIdx = -1;
            CacheTrackCenterline();
        }

        public void SyncPoseState(Vector3 position, Quaternion rotation)
        {
            float yaw = rotation.eulerAngles.y;
            _targetFixedYaw = yaw;
            _prevFixedYaw = yaw;
            _lastFixedTime = Time.fixedTime;
            _lastVelocity = Vector3.zero;
            _forwardSpeedMps = 0f;
            _smoothedSteer = 0f;
            _steerVelocity = 0f;
            _currentLeanAngle = 0f;
            _steerVisualAngle = 0f;
            _driftSlipAngle = 0f;
            _lastNearestSplineIdx = -1;

            if (_rb != null)
            {
                bool wasKinematic = _rb.isKinematic;
                _rb.isKinematic = false;
                _rb.position = position;
                _rb.rotation = rotation;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
                _rb.isKinematic = wasKinematic;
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
            _trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            _trackWallLayer = LayerMask.NameToLayer("TrackWall");
            _trafficSolidLayer = LayerMask.NameToLayer("TrafficSolid");

            if (_trackRoadMask.value == 0 && _trackRoadLayer >= 0)
            {
                _trackRoadMask = 1 << _trackRoadLayer;
            }

            if (_inputProvider == null && _inputProviderBehaviour != null)
            {
                _inputProvider = _inputProviderBehaviour as IScootyInput;
            }

            CacheTrackCenterline();

            _boostAmount = Mathf.Clamp01(_startingBoost);
            _telemetry.BoostAmount = _boostAmount;
            _telemetry.LifeState = _lifeState;
            _telemetry.WipeoutTiltSide = _wipeoutTiltSide;

            _targetFixedYaw = _rb.rotation.eulerAngles.y;
            _prevFixedYaw = _targetFixedYaw;
            _lastFixedTime = Time.fixedTime;
            _lastVelocity = Vector3.zero;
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

        /// <summary>
        /// Triggers an immediate manual safe-lane respawn cleanly without allocations.
        /// </summary>
        public void RequestRespawn()
        {
            if (_stats == null || _rb == null) return;

            if (_isDrifting)
            {
                _isDrifting = false;
                _driftEntrySpeedMps = 0f;
                OnDriftEnd?.Invoke();
            }
            _driftHoldTimer = 0f;
            _miniTurboTimer = 0f;
            _isBoosting = false;
            PerformSafeLaneRespawn(syncTransformImmediately: true);
            UpdateTelemetry(_forwardSpeedMps, Time.fixedDeltaTime);
        }

        public void FixedTick(float fixedDt)
        {
            if (_stats == null || _rb == null || _rb.isKinematic) return;

            if (_bearableCooldownTimer > 0f)
            {
                _bearableCooldownTimer = Mathf.Max(0f, _bearableCooldownTimer - fixedDt);
            }
            if (_balanceWobbleTimer > 0f)
            {
                _balanceWobbleTimer = Mathf.Max(0f, _balanceWobbleTimer - fixedDt);
            }

            FindNearestTrackSampleFast(_rb.position, out Vector3 nearestCenter, out _, out _);

            if (_lifeState == ScootyLifeState.Wipeout)
            {
                if (_rb.position.y >= nearestCenter.y - 1.5f)
                {
                    ApplyTwoPointSuspension();
                }
                StepWipeout(fixedDt);
                Vector3 wipeHorizVel = _rb.linearVelocity;
                wipeHorizVel.y = 0f;
                _lastVelocity = wipeHorizVel;
                UpdateTelemetry(wipeHorizVel.magnitude, fixedDt);
                return;
            }

            if (_lifeState == ScootyLifeState.RespawnInvulnerable)
            {
                _lifeTimer -= fixedDt;
                if (_lifeTimer <= 0f)
                {
                    _lifeTimer = 0f;
                    _lifeState = ScootyLifeState.Driving;
                    SetPhysicsLayer(_scootyLayer);
                    OnRespawnComplete?.Invoke();
                }
            }

            ScootyInputState input = _inputProvider != null ? _inputProvider.SampleInput() : default;

            ApplyTwoPointSuspension();

            // Safety wipeout checks: dropped > 3.5m below nearest spline elevation OR tipped > 70 deg for > 0.6s
            if (_lifeState == ScootyLifeState.Driving)
            {
                if (_rb.position.y < nearestCenter.y - _outOfBoundsMarginY)
                {
                    BeginWipeout(_wipeoutTiltSide, _rb.position);
                    StepWipeout(fixedDt);
                    UpdateTelemetry(0f, fixedDt);
                    return;
                }

                float tipAngleDeg = Vector3.Angle(transform.up, Vector3.up);
                if (tipAngleDeg > WipeoutTipTriggerDeg)
                {
                    _tipOverTimer += fixedDt;
                    if (_tipOverTimer >= WipeoutTipTriggerHoldSeconds)
                    {
                        BeginWipeout(_wipeoutTiltSide, _rb.position);
                        StepWipeout(fixedDt);
                        UpdateTelemetry(0f, fixedDt);
                        return;
                    }
                }
                else
                {
                    _tipOverTimer = 0f;
                }

                if (!_isGrounded)
                {
                    _offTrackTimer += fixedDt;
                    if (_offTrackTimer >= 1.4f && _rb.position.y < nearestCenter.y - 1.5f)
                    {
                        BeginWipeout(_wipeoutTiltSide, _rb.position);
                        StepWipeout(fixedDt);
                        UpdateTelemetry(0f, fixedDt);
                        return;
                    }
                }
                else
                {
                    _offTrackTimer = 0f;
                }
            }
            else if (_lifeState == ScootyLifeState.RespawnInvulnerable && _rb.position.y < nearestCenter.y - _outOfBoundsMarginY)
            {
                PerformSafeLaneRespawn(syncTransformImmediately: false);
                UpdateTelemetry(_forwardSpeedMps, fixedDt);
                return;
            }

            StepMovement(in input, fixedDt);

            Vector3 horizVel = _rb.linearVelocity;
            horizVel.y = 0f;
            _lastVelocity = horizVel;
            UpdateTelemetry(horizVel.magnitude, fixedDt);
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
            const float ExtraOriginLift = 1.5f;
            float rayStartLift = _suspensionOriginHeight + ExtraOriginLift;
            float rayLength = rayStartLift + _stats.HoverHeight + SuspensionExtraReach;
            Vector3 forward = Quaternion.Euler(0f, _targetFixedYaw, 0f) * Vector3.forward;
            Vector3 baseOrigin = _rb.position + Vector3.up * rayStartLift;

            bool frontHit = StepSuspensionRay(baseOrigin + forward * _frontAxleOffsetZ, Vector3.down, rayLength, rayStartLift, out float frontGroundY);
            bool rearHit = StepSuspensionRay(baseOrigin + forward * _rearAxleOffsetZ, Vector3.down, rayLength, rayStartLift, out float rearGroundY);
            _isGrounded = frontHit || rearHit;
            _hasTwoAxleSlope = frontHit && rearHit;

            if (_hasTwoAxleSlope)
            {
                _avgGroundY = (frontGroundY + rearGroundY) * 0.5f;
                float wheelbase = Mathf.Max(0.25f, _frontAxleOffsetZ - _rearAxleOffsetZ);
                _groundSlopeTanY = Mathf.Clamp((frontGroundY - rearGroundY) / wheelbase, -0.35f, 0.35f);
            }
            else if (frontHit || rearHit)
            {
                _avgGroundY = frontHit ? frontGroundY : rearGroundY;
                _groundSlopeTanY = 0f;
            }

            // Emergency anti-sink floor clamp using center-axle average height (prevents sawtooth snapping on ramps)
            if (_isGrounded)
            {
                float emergencyMinY = _avgGroundY + _stats.HoverHeight * 0.45f;
                if (_rb.position.y < emergencyMinY)
                {
                    Vector3 clampedPos = _rb.position;
                    clampedPos.y = emergencyMinY;
                    _rb.position = clampedPos;

                    Vector3 vel = _rb.linearVelocity;
                    if (vel.y < 0f)
                    {
                        vel.y = 0f;
                        _rb.linearVelocity = vel;
                    }
                }
            }
        }

        private bool StepSuspensionRay(Vector3 origin, Vector3 direction, float rayLength, float rayStartLift, out float groundY)
        {
            int hitCount = Physics.RaycastNonAlloc(origin, direction, _raycastHits, rayLength, _trackRoadMask, QueryTriggerInteraction.Ignore);
            if (hitCount <= 0)
            {
                groundY = 0f;
                return false;
            }

            float nearestDistance = _raycastHits[0].distance;
            groundY = _raycastHits[0].point.y;
            for (int i = 1; i < hitCount; i++)
            {
                if (_raycastHits[i].distance < nearestDistance)
                {
                    nearestDistance = _raycastHits[i].distance;
                    groundY = _raycastHits[i].point.y;
                }
            }

            float groundClearance = nearestDistance - rayStartLift;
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

            if (_miniTurboTimer > 0f)
            {
                _miniTurboTimer = Mathf.Max(0f, _miniTurboTimer - fixedDt);
            }

            bool debugBoostActive = _isDebugUnlimitedBoost && input.Throttle > 0.05f && !input.Brake && !input.Reverse;
            bool wantsBoost = debugBoostActive || (!_isDebugUnlimitedBoost && input.Boost && _boostAmount > 0f);
            if (wantsBoost)
            {
                // Pressing Boost immediately exits an active drift and launches cleanly out of the corner
                if (_isDrifting && (_isDebugUnlimitedBoost || _boostAmount >= MinBoostToActivate))
                {
                    if (_driftHoldTimer >= MiniTurboRequiredDriftSeconds)
                    {
                        _miniTurboTimer = MiniTurboDurationSeconds;
                    }
                    _isDrifting = false;
                    _driftHoldTimer = 0f;
                    _driftEntrySpeedMps = 0f;
                    OnDriftEnd?.Invoke();
                }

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

            // Drift state (auto-exits below 20 km/h; boost immediately cancels drift; drifting does NOT generate boost)
            bool hasSteerForEntry = _isDrifting || Mathf.Abs(input.Steer) > 0.05f;
            bool canDrift = _isGrounded && !_isBoosting && input.Drift && forwardSpeed >= AutoExitDriftSpeedMps && hasSteerForEntry;
            if (canDrift != _isDrifting)
            {
                _isDrifting = canDrift;
                if (_isDrifting)
                {
                    _driftEntrySpeedMps = forwardSpeed;
                    _driftHoldTimer = 0f;
                    OnDriftStart?.Invoke();
                }
                else
                {
                    if (_driftHoldTimer >= MiniTurboRequiredDriftSeconds && input.Throttle > 0.05f && !input.Brake && !input.Reverse)
                    {
                        _miniTurboTimer = MiniTurboDurationSeconds;
                    }
                    _driftHoldTimer = 0f;
                    _driftEntrySpeedMps = 0f;
                    OnDriftEnd?.Invoke();
                }
            }

            if (_isDrifting && forwardSpeed >= _stats.MinDriftSpeedMps - 0.1f)
            {
                _driftHoldTimer += fixedDt;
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

            // Longitudinal speed control (decoupled Boost / Mini-Turbo / Brake / Reverse / Drift Scrub / Forward Throttle)
            bool miniTurboActive = _miniTurboTimer > 0f && input.Throttle > 0.05f && !input.Brake && !input.Reverse;
            float activeBoostMult = _isDebugUnlimitedBoost ? DebugSuperBoostMultiplier : _stats.BoostMultiplier;
            float topSpeed = _isBoosting
                ? _stats.TopSpeedMps * activeBoostMult
                : (miniTurboActive ? _stats.TopSpeedMps * MiniTurboSpeedMultiplier : _stats.TopSpeedMps);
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
            else if (_isDrifting)
            {
                float driftCapMps = Mathf.Min(_stats.TopSpeedMps * _stats.DriftSpeedCapRatio, _driftEntrySpeedMps);
                float scrubRateMps = _stats.DriftSpeedScrubMps * (0.6f + 0.4f * Mathf.Abs(input.Steer));

                if (input.Throttle > 0.05f)
                {
                    // Prevent throttle from accelerating above drift cap; smoothly scrub speed down toward MinDriftSpeedMps
                    if (forwardSpeed > _stats.MinDriftSpeedMps)
                    {
                        forwardSpeed = Mathf.MoveTowards(forwardSpeed, _stats.MinDriftSpeedMps, scrubRateMps * fixedDt);
                    }
                    else
                    {
                        float lowTarget = Mathf.Min(_stats.MinDriftSpeedMps, driftCapMps);
                        forwardSpeed = Mathf.MoveTowards(forwardSpeed, lowTarget, _stats.Acceleration * fixedDt);
                    }

                    forwardSpeed = Mathf.Min(forwardSpeed, Mathf.Max(driftCapMps, _driftEntrySpeedMps));
                }
                else
                {
                    float coastScrub = Mathf.Max(CoastDeceleration, scrubRateMps);
                    forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, coastScrub * fixedDt);
                }
            }
            else if (input.Throttle > 0.05f)
            {
                float targetForward = topSpeed * Mathf.Clamp01(input.Throttle);
                float accelRate = miniTurboActive ? _stats.Acceleration * 1.35f : _stats.Acceleration;
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, targetForward, accelRate * fixedDt);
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
            // Prevent oblique wall or slip vectors from spiking speed above active speed envelope
            float horizSq = newVelocity.x * newVelocity.x + newVelocity.z * newVelocity.z;
            float maxAllowedSpeed = _isBoosting
                ? topSpeed
                : (_isDrifting
                    ? Mathf.Min(_stats.TopSpeedMps, Mathf.Max(Mathf.Abs(forwardSpeed) * 1.03f, _stats.MinDriftSpeedMps))
                    : Mathf.Max(topSpeed, Mathf.Abs(forwardSpeed)));
            if (horizSq > maxAllowedSpeed * maxAllowedSpeed)
            {
                float scale = maxAllowedSpeed / Mathf.Sqrt(horizSq);
                newVelocity.x *= scale;
                newVelocity.z *= scale;
            }
            float fwdDot = Vector3.Dot(newVelocity, forward);
            if (_isGrounded && _hasTwoAxleSlope)
            {
                // Project vertical velocity cleanly onto the bridge slope + smooth hover-height tracking
                float targetHoverY = _avgGroundY + _stats.HoverHeight;
                float heightError = targetHoverY - _rb.position.y;
                float slopeFollowY = fwdDot * _groundSlopeTanY + Mathf.Clamp(heightError * 12f, -6f, 6f);
                newVelocity.y = Mathf.Lerp(velocity.y, slopeFollowY, 1f - Mathf.Exp(-22f * fixedDt));
            }
            else
            {
                newVelocity.y = velocity.y;
            }
            _rb.linearVelocity = newVelocity;
            _forwardSpeedMps = fwdDot;
        }

        private void UpdateTelemetry(float speedMps, float fixedDt)
        {
            float speedKmh = speedMps * 3.6f;

            float speedRatio = _stats.TopSpeedKmh > 0.01f ? Mathf.Clamp01(speedKmh / _stats.TopSpeedKmh) : 0f;
            float leanBoost = _isDrifting ? 1.15f : 1f;
            float reverseLeanBlend = _forwardSpeedMps < -0.1f ? Mathf.Clamp01((-_forwardSpeedMps - 0.1f) / 1.2f) : 0f;
            float reverseLeanScale = Mathf.Lerp(1f, -0.35f, reverseLeanBlend);
            float targetLean = _lifeState == ScootyLifeState.Wipeout
                ? 0f
                : _smoothedSteer * _stats.MaxLeanAngle * Mathf.Clamp01(speedRatio * 1.4f + 0.15f) * leanBoost * reverseLeanScale;
            targetLean = Mathf.Clamp(targetLean, -_stats.MaxLeanAngle * 1.15f, _stats.MaxLeanAngle * 1.15f);
            _currentLeanAngle = Mathf.Lerp(_currentLeanAngle, targetLean, fixedDt * LeanSmoothSpeed);

            bool canDrivePose = _lifeState != ScootyLifeState.Wipeout;
            float targetSlip = canDrivePose && _isDrifting
                ? _smoothedSteer * MaxDriftSlipAngleDeg * Mathf.Clamp(speedRatio * 1.35f, 0.55f, 1f)
                : 0f;
            _driftSlipAngle = Mathf.Lerp(_driftSlipAngle, targetSlip, fixedDt * (_isDrifting ? 10f : 8f));

            float targetHandlebar = canDrivePose
                ? (_isDrifting ? -_smoothedSteer * CounterSteerAngleDeg : _smoothedSteer * MaxHandlebarSteerDeg * reverseLeanScale)
                : 0f;
            _steerVisualAngle = Mathf.Lerp(_steerVisualAngle, targetHandlebar, fixedDt * 12f);

            ScootyCrashState mappedCrashState = _lifeState == ScootyLifeState.Wipeout
                ? ScootyCrashState.Falling
                : (_lifeState == ScootyLifeState.RespawnInvulnerable ? ScootyCrashState.Respawning : ScootyCrashState.None);

            float wipeDuration = _stats != null && _stats.WipeoutDurationSeconds > 0.001f ? _stats.WipeoutDurationSeconds : 0.85f;
            float wipeProgress = _lifeState == ScootyLifeState.Wipeout
                ? Mathf.Clamp01(1f - (_lifeTimer / wipeDuration))
                : 0f;

            _telemetry.SpeedKmh = speedKmh;
            _telemetry.NormalizedSpeed = speedRatio;
            _telemetry.LeanAngle = _currentLeanAngle;
            _telemetry.SteerVisualAngle = _steerVisualAngle;
            _telemetry.DriftSlipAngle = _driftSlipAngle;
            _telemetry.IsDrifting = _isDrifting && _lifeState != ScootyLifeState.Wipeout;
            _telemetry.IsBoosting = _isBoosting && _lifeState != ScootyLifeState.Wipeout;
            _telemetry.IsGrounded = _isGrounded && _lifeState != ScootyLifeState.Wipeout;
            _telemetry.IsDriftMiniTurboActive = _miniTurboTimer > 0f && _lifeState != ScootyLifeState.Wipeout;
            _telemetry.BoostAmount = _boostAmount;
            _telemetry.LifeState = _lifeState;
            _telemetry.CrashState = mappedCrashState;
            _telemetry.FallProgress = wipeProgress;
            _telemetry.FallSideSign = (sbyte)(_wipeoutTiltSide < 0f ? -1 : 1);
            _telemetry.BalanceWobbleAmount = _balanceWobbleTimer > 0f
                ? _balanceWobbleIntensity * (_balanceWobbleTimer / BalanceWobbleDurationSeconds)
                : 0f;
            _telemetry.WipeoutTiltSide = _wipeoutTiltSide;
            _telemetry.IsGhosted = _lifeState == ScootyLifeState.RespawnInvulnerable;
            _telemetry.IsDebugUnlimitedBoostActive = _isDebugUnlimitedBoost;
        }

        private void OnCollisionEnter(Collision col)
        {
            EvaluateCollisionImpact(col);
        }

        private void EvaluateCollisionImpact(Collision col)
        {
            if (_stats == null || _rb == null || _lifeState == ScootyLifeState.Wipeout || col == null || col.contactCount <= 0)
            {
                return;
            }

            int otherLayer = col.gameObject.layer;
            if (otherLayer == _trackRoadLayer) return;
            if (otherLayer != _trackWallLayer && otherLayer != _trafficSolidLayer && otherLayer != _scootyLayer)
            {
                return;
            }

            // Pick deepest horizontal inward contact without allocating col.contacts
            Vector3 bestNormal = Vector3.zero;
            Vector3 bestPoint = Vector3.zero;
            float bestClosingSpeedMps = -1f;

            int contactCount = col.contactCount;
            for (int i = 0; i < contactCount; i++)
            {
                ContactPoint cp = col.GetContact(i);
                Vector3 horizNormal = new Vector3(cp.normal.x, 0f, cp.normal.z);
                float nSq = horizNormal.sqrMagnitude;
                if (nSq < 0.01f) continue;

                horizNormal /= Mathf.Sqrt(nSq);
                float closingMps = Vector3.Dot(-_lastVelocity, horizNormal);
                if (closingMps > bestClosingSpeedMps)
                {
                    bestClosingSpeedMps = closingMps;
                    bestNormal = horizNormal;
                    bestPoint = cp.point;
                }
            }

            if (bestNormal.sqrMagnitude < 0.5f) return;

            float preSpeedSq = _lastVelocity.sqrMagnitude;
            if (preSpeedSq < 0.25f) return;

            Vector3 travelDir = _lastVelocity / Mathf.Sqrt(preSpeedSq);
            float closingSpeedKmh = Mathf.Max(0f, Vector3.Dot(-_lastVelocity, bestNormal) * 3.6f);
            float impactAngleDeg = Vector3.Angle(travelDir, -bestNormal);

            bool isGrazingScrape = impactAngleDeg > (90f - _stats.GrazingAngleMaxDeg);
            bool isBearable = _lifeState == ScootyLifeState.RespawnInvulnerable ||
                              closingSpeedKmh < _stats.WipeoutImpactSpeedKmh ||
                              isGrazingScrape;

            if (isBearable)
            {
                if (_bearableCooldownTimer > 0f) return;
                _bearableCooldownTimer = BearableImpactCooldownSeconds;

                float preSpeedMps = Mathf.Sqrt(preSpeedSq);
                Vector3 wallSlide = _lastVelocity - bestNormal * Vector3.Dot(_lastVelocity, bestNormal);
                Vector3 wallSlideDir = wallSlide.sqrMagnitude > 0.01f
                    ? wallSlide.normalized
                    : Vector3.Cross(Vector3.up, bestNormal).normalized;

                float reducedSpeed = preSpeedMps * (1f - _stats.BearableSpeedLossRatio);
                if (preSpeedMps >= BearableMinPostSpeedMps)
                {
                    reducedSpeed = Mathf.Max(BearableMinPostSpeedMps, reducedSpeed);
                }

                float pushOutMps = Mathf.Clamp(2.5f + closingSpeedKmh * 0.05f, 2.5f, 6.5f);
                Vector3 nextHorizVel = wallSlideDir * reducedSpeed + bestNormal * pushOutMps;
                _rb.linearVelocity = new Vector3(nextHorizVel.x, _rb.linearVelocity.y, nextHorizVel.z);
                _rb.position += bestNormal * 0.06f;
                _lastVelocity = nextHorizVel;

                Quaternion physicsRot = Quaternion.Euler(0f, _targetFixedYaw, 0f);
                _forwardSpeedMps = Vector3.Dot(nextHorizVel, physicsRot * Vector3.forward);

                float intensity = Mathf.Clamp01(closingSpeedKmh / Mathf.Max(1f, _stats.WipeoutImpactSpeedKmh));
                intensity = Mathf.Max(0.20f, intensity);
                _balanceWobbleIntensity = intensity;
                _balanceWobbleTimer = BalanceWobbleDurationSeconds;

                OnBearableImpact?.Invoke(intensity, bestPoint);
                return;
            }

            // TIER 2 — Direct impact >= WipeoutImpactSpeedKmh triggers fast wipeout slide & instant lane respawn
            Vector3 right = Quaternion.Euler(0f, _targetFixedYaw, 0f) * Vector3.right;
            float sideDot = Vector3.Dot(right, bestNormal);
            float tiltSide = sideDot >= 0f ? -1f : 1f;
            BeginWipeout(tiltSide, bestPoint);
        }

        private void BeginWipeout(float tiltSide, Vector3 hitPoint)
        {
            if (_lifeState == ScootyLifeState.Wipeout) return;

            _lifeState = ScootyLifeState.Wipeout;
            _lifeTimer = _stats != null ? _stats.WipeoutDurationSeconds : 0.85f;
            _wipeoutTiltSide = tiltSide < 0f ? -1f : 1f;
            _offTrackTimer = 0f;
            _tipOverTimer = 0f;
            _balanceWobbleTimer = 0f;
            _balanceWobbleIntensity = 0f;

            if (_isDrifting)
            {
                _isDrifting = false;
                _driftEntrySpeedMps = 0f;
                OnDriftEnd?.Invoke();
            }
            _driftHoldTimer = 0f;
            _miniTurboTimer = 0f;
            _isBoosting = false;

            SetPhysicsLayer(_scootyGhostedLayer);
            OnWipeout?.Invoke(_wipeoutTiltSide, hitPoint);
        }

        private void StepWipeout(float fixedDt)
        {
            _lifeTimer -= fixedDt;

            if (_rb.angularVelocity.sqrMagnitude > 0f)
            {
                _rb.angularVelocity = Vector3.zero;
            }

            Vector3 vel = _rb.linearVelocity;
            Vector3 horizVel = new Vector3(vel.x, 0f, vel.z);
            horizVel = Vector3.MoveTowards(horizVel, Vector3.zero, WipeoutSlideDeceleration * fixedDt);
            _rb.linearVelocity = new Vector3(horizVel.x, vel.y, horizVel.z);
            _forwardSpeedMps = horizVel.magnitude;

            if (_lifeTimer <= 0f)
            {
                PerformSafeLaneRespawn(syncTransformImmediately: false);
            }
        }

        private void PerformSafeLaneRespawn(bool syncTransformImmediately)
        {
            Vector3 spawnPos;
            Vector3 spawnFwd;

            if (_bakedSpline != null && _bakedSpline.Positions != null && _bakedSpline.Positions.Length > 0 && _bakedSpline.TotalLength > 1f)
            {
                FindNearestTrackSampleFast(_rb.position, out _, out _, out int bestIdx);
                float crashDist = Mathf.Max(0, bestIdx) * BakedSplineAsset.SampleIntervalMeters;
                float pullback = _stats != null ? _stats.RespawnPullbackMeters : 8.0f;
                float respawnDist = Mathf.Repeat(crashDist - pullback, _bakedSpline.TotalLength);

                // Never spawn on center divider: evaluate Lane 1 (Left Inner Fast) and check TrafficSolid + TrackWall clearance
                _bakedSpline.EvaluateTrafficLane(respawnDist, 1, out spawnPos, out spawnFwd);
                Vector3 lane1Fwd = new Vector3(spawnFwd.x, 0f, spawnFwd.z);
                lane1Fwd = lane1Fwd.sqrMagnitude > 0.001f ? lane1Fwd.normalized : Vector3.forward;
                Quaternion lane1Rot = Quaternion.LookRotation(lane1Fwd, Vector3.up);

                Vector3 checkCenter = spawnPos + Vector3.up * ((_stats != null ? _stats.HoverHeight : 0.45f) + 0.55f);
                Vector3 halfExtents = new Vector3(RespawnClearanceHalfExtentsX, RespawnClearanceHalfExtentsY, RespawnClearanceHalfExtentsZ);

                int trafficMask = _trafficSolidLayer >= 0 ? (1 << _trafficSolidLayer) : 0;
                int wallMask = _trackWallLayer >= 0 ? (1 << _trackWallLayer) : 0;

                bool occupied = trafficMask != 0 &&
                    Physics.OverlapBoxNonAlloc(checkCenter, halfExtents, _overlapColliders, lane1Rot, trafficMask, QueryTriggerInteraction.Ignore) > 0;
                if (!occupied && wallMask != 0)
                {
                    occupied = Physics.OverlapBoxNonAlloc(checkCenter, halfExtents, _overlapColliders, lane1Rot, wallMask, QueryTriggerInteraction.Ignore) > 0;
                }

                if (occupied)
                {
                    _bakedSpline.EvaluateTrafficLane(respawnDist, 0, out spawnPos, out spawnFwd);
                }
            }
            else
            {
                FindNearestTrackSampleFast(_rb.position, out spawnPos, out spawnFwd, out _);
            }

            Vector3 flatFwd = new Vector3(spawnFwd.x, 0f, spawnFwd.z);
            flatFwd = flatFwd.sqrMagnitude > 0.001f ? flatFwd.normalized : Vector3.forward;

            _rb.angularVelocity = Vector3.zero;
            Quaternion respawnRot = Quaternion.LookRotation(flatFwd, Vector3.up);
            _targetFixedYaw = respawnRot.eulerAngles.y;
            _prevFixedYaw = _targetFixedYaw;
            _lastFixedTime = Time.fixedTime;

            Vector3 finalPos = spawnPos + Vector3.up * 0.55f;
            _rb.position = finalPos;
            _rb.rotation = respawnRot;
            if (syncTransformImmediately)
            {
                transform.SetPositionAndRotation(finalPos, respawnRot);
                Physics.SyncTransforms();
            }

            float launchSpeedMps = _stats != null ? _stats.RespawnLaunchSpeedMps : (30f / 3.6f);
            Vector3 launchVel = flatFwd * launchSpeedMps;
            _rb.linearVelocity = launchVel;

            _smoothedSteer = 0f;
            _steerVelocity = 0f;
            _currentLeanAngle = 0f;
            _steerVisualAngle = 0f;
            _driftSlipAngle = 0f;
            _forwardSpeedMps = launchSpeedMps;
            _lastVelocity = launchVel;
            _offTrackTimer = 0f;
            _tipOverTimer = 0f;
            _bearableCooldownTimer = 0f;
            _balanceWobbleTimer = 0f;
            _balanceWobbleIntensity = 0f;
            _lastNearestSplineIdx = -1;

            _lifeState = ScootyLifeState.RespawnInvulnerable;
            _lifeTimer = _stats != null ? _stats.RespawnGhostSeconds : 1.50f;
            SetPhysicsLayer(_scootyGhostedLayer);
            OnRespawnComplete?.Invoke();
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

        private void FindNearestTrackSampleFast(Vector3 curPos, out Vector3 bestCenter, out Vector3 bestForward, out int bestIdx)
        {
            if (_trackCenters == null || _trackCenters.Length == 0)
            {
                bestCenter = transform.position;
                bestForward = Vector3.forward;
                bestIdx = -1;
                return;
            }

            int count = _trackCenters.Length;
            if (_lastNearestSplineIdx >= 0 && _lastNearestSplineIdx < count)
            {
                int localBest = _lastNearestSplineIdx;
                float localBestScore = float.MaxValue;
                const int window = 32;
                for (int offset = -window; offset <= window; offset++)
                {
                    int idx = (_lastNearestSplineIdx + offset) % count;
                    if (idx < 0) idx += count;

                    Vector3 p = _trackCenters[idx];
                    float dx = p.x - curPos.x;
                    float dy = p.y - curPos.y;
                    float dz = p.z - curPos.z;
                    float score = dx * dx + dz * dz + dy * dy * 2.25f;
                    if (score < localBestScore)
                    {
                        localBestScore = score;
                        localBest = idx;
                    }
                }

                if (localBestScore < 1600f)
                {
                    _lastNearestSplineIdx = localBest;
                    bestIdx = localBest;
                    bestCenter = _trackCenters[localBest];
                    bestForward = _trackForwards[localBest];
                    return;
                }
            }

            bestIdx = 0;
            float bestScore = float.MaxValue;

            for (int i = 0; i < count; i++)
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

            _lastNearestSplineIdx = bestIdx;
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
