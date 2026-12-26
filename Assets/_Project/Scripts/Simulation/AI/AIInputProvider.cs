using System;
using KalyanRush.Core;
using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// 3-stage stuck recovery state exposed for diagnostics and deterministic unit testing.
    /// </summary>
    public enum WatchdogStage
    {
        Normal = 0,
        ReverseUnwedge = 1,
        Respawned = 2
    }

    /// <summary>
    /// Zero-GC autonomous scooty driver implementing <see cref="IInputProvider"/> and <see cref="IFixedTickable"/>.
    /// Drives <see cref="ScootyMotor"/> strictly through <see cref="SampleInput"/> with zero Update/FixedUpdate methods.
    /// </summary>
    public sealed class AIInputProvider : MonoBehaviour, IInputProvider, IFixedTickable
    {
        public const int WhiskerCount = 5;
        public const float StallSpeedThresholdMps = 2.0f;
        public const float ReverseUnwedgeSeconds = 1.5f;
        public const float RespawnSeconds = 4.5f;
        public const float GhostImmunitySeconds = 1.5f;

        private const int WhiskerHitBufferSize = 4;
        private const float StallRecoveryHysteresisMps = 0.5f;
        private const float DefaultWallMarginMeters = 1.95f;
        private const float DividerMarginMeters = 1.65f;
        private const float MinForwardThrottle = 0.1f;

        [Header("Spline & References")]
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private BakedSplineAsset _bakedSpline;
        [SerializeField] private SimulationRunner _simulationRunner;

        [Header("Look-Ahead Steering")]
        [SerializeField] private float _minLookAheadMeters = 6.5f;
        [SerializeField] private float _maxLookAheadMeters = 18.0f;
        [SerializeField] private float _lookAheadSpeedFactor = 0.34f;
        [SerializeField] private float _maxSteerAngleDeg = 38.0f;
        [SerializeField] private float _steerResponseGain = 0.92f;
        [SerializeField] private float _steerSmoothingSpeed = 12.0f;

        [Header("Curvature Speed / Drift / Boost")]
        [SerializeField] private float _nearTangentOffsetMeters = 3.0f;
        [SerializeField] private float _minFarTangentOffsetMeters = 18.0f;
        [SerializeField] private float _maxFarTangentOffsetMeters = 38.0f;
        [SerializeField] private float _farTangentSpeedFactor = 0.55f;
        [Range(0.5f, 0.99f)]
        [SerializeField] private float _brakeCurvatureDotThreshold = 0.86f;
        [Range(0.5f, 0.99f)]
        [SerializeField] private float _driftCurvatureDotThreshold = 0.92f;
        [Range(0.85f, 1.0f)]
        [SerializeField] private float _boostCurvatureDotThreshold = 0.985f;
        [SerializeField] private float _minCornerBrakeSpeedMps = 10.0f;
        [SerializeField] private float _minDriftSpeedMps = 11.0f;
        [SerializeField] private float _minBoostSpeedMps = 10.0f;

        [Header("Lane Offset & Bounds")]
        [SerializeField] private float _baseLaneOffset;
        [SerializeField] private float _laneSmoothTime = 0.42f;
        [SerializeField] private float _wallMarginMeters = DefaultWallMarginMeters;
        [SerializeField] private float _dividerMarginMeters = DividerMarginMeters;
        [SerializeField] private bool _preferLeftCarriagewayOnDividedRoad = false;

        [Header("Whisker Obstacle Avoidance")]
        [SerializeField] private float _whiskerOriginHeight = 0.75f;
        [SerializeField] private float _minWhiskerLength = 8.0f;
        [SerializeField] private float _maxWhiskerLength = 20.0f;
        [SerializeField] private float _whiskerSpeedFactor = 0.48f;
        [SerializeField] private float _whiskerSteerWeight = 0.85f;
        [SerializeField] private float _overtakeOffsetStep = 1.6f;

        private static readonly float[] WhiskerAnglesDeg = { -36f, -16f, 0f, 16f, 36f };
        private static readonly float[] WhiskerLengthScales = { 0.65f, 0.88f, 1.0f, 0.88f, 0.65f };

        private readonly RaycastHit[] _whiskerHits = new RaycastHit[WhiskerHitBufferSize];
        private readonly float[] _whiskerDistances = new float[WhiskerCount];
        private readonly bool[] _whiskerBlocked = new bool[WhiskerCount];
        private readonly CompetitorSnapshot[] _nearbyCompetitors = new CompetitorSnapshot[8];

        private Rigidbody _rb;
        private IRaceContext _raceContext;
        private int _racerId = -1;
        private int _obstacleLayerMask;
        private bool _isRegistered;
        private bool _layersCached;

        private AIDriveIntent _intent = AIDriveIntent.Default;
        private bool _hasIntent;
        private ScootyInputState _currentInput;

        private float _currentSplineDistance;
        private float _currentLaneOffset;
        private float _smoothedLaneOffset;
        private float _laneOffsetVelocity;
        private float _upcomingCurvatureDot = 1f;
        private float _avoidanceSteerBias;
        private float _smoothedSteerOutput;
        private float _overtakeBiasOffset;
        private bool _hasAnyWhiskerHit;
        private int _lastNearestSplineIdx = -1;

        private WatchdogStage _watchdogStage = WatchdogStage.Normal;
        private float _stallTimer;
        private float _ghostImmunityTimer;
        private float _reverseSteerSign = 1f;
        private static bool _victoryExclusionActive;
        private static Vector3 _victoryExclusionCenter;
        private static float _victoryExclusionRadius = 6f;

        public static void SetVictoryExclusionZone(bool active, Vector3 center, float radius = 6f)
        {
            _victoryExclusionActive = active;
            _victoryExclusionCenter = center;
            _victoryExclusionRadius = Mathf.Max(2f, radius);
        }

        private float _launchDelayRemaining;
        private bool _cruiseRolloutMode;
        private float _cruiseMaxSpeedMps = 16f;

        public void SetLaunchDelay(float seconds)
        {
            _launchDelayRemaining = Mathf.Max(0f, seconds);
            _stallTimer = 0f;
            if (_launchDelayRemaining > 0f)
            {
                _currentInput = default;
            }
        }

        public void SetCruiseRolloutMode(bool enabled, float maxSpeedMps = 16f)
        {
            _cruiseRolloutMode = enabled;
            _cruiseMaxSpeedMps = Mathf.Max(6f, maxSpeedMps);
            _stallTimer = 0f;
            _launchDelayRemaining = 0f;
        }

        public event Action OnRequestGhostRespawn;

        public bool IsAIControlled => true;
        public WatchdogStage CurrentWatchdogStage => _watchdogStage;
        public float StallTimer => _stallTimer;
        public float GhostImmunityTimer => _ghostImmunityTimer;
        public float CurrentSplineDistance => _currentSplineDistance;
        public float CurrentLaneOffset => _currentLaneOffset;
        public float SmoothedLaneOffset => _smoothedLaneOffset;
        public float UpcomingCurvatureDot => _upcomingCurvatureDot;
        public bool HasObstacleHit => _hasAnyWhiskerHit;
        public ScootyInputState LastInputState => _currentInput;
        public AIDriveIntent CurrentIntent => _intent;

        public void Initialize(
            ScootyMotor motor,
            BakedSplineAsset bakedSpline = null,
            IRaceContext raceContext = null,
            SimulationRunner simulationRunner = null,
            float baseLaneOffset = 0f,
            int racerId = -1)
        {
            _motor = motor;
            _rb = motor != null ? motor.GetComponent<Rigidbody>() : GetComponent<Rigidbody>();

            if (bakedSpline != null)
            {
                _bakedSpline = bakedSpline;
            }

            if (raceContext != null)
            {
                _raceContext = raceContext;
            }

            _baseLaneOffset = baseLaneOffset;
            _smoothedLaneOffset = baseLaneOffset;
            _laneOffsetVelocity = 0f;
            _racerId = racerId;
            _lastNearestSplineIdx = -1;

            CacheObstacleLayerMask();
            ResetWatchdog();

            if (simulationRunner != null && simulationRunner != _simulationRunner)
            {
                UnregisterFromRunner();
                _simulationRunner = simulationRunner;
                if (isActiveAndEnabled)
                {
                    RegisterWithRunner();
                }
            }
            else if (isActiveAndEnabled)
            {
                RegisterWithRunner();
            }
        }

        public void SetRaceContext(IRaceContext raceContext)
        {
            _raceContext = raceContext;
        }

        public void SetDriveIntent(in AIDriveIntent intent)
        {
            _intent = intent;
            _hasIntent = true;
        }

        public void ClearDriveIntent()
        {
            _intent = AIDriveIntent.Default;
            _hasIntent = false;
        }

        public void SetBaseLaneOffset(float laneOffset)
        {
            _baseLaneOffset = laneOffset;
        }

        public void ResetWatchdog()
        {
            _watchdogStage = WatchdogStage.Normal;
            _stallTimer = 0f;
            _ghostImmunityTimer = 0f;
        }

        /// <summary>
        /// Zero-GC input read consumed by <see cref="ScootyMotor"/> during its FixedTick.
        /// </summary>
        public ScootyInputState SampleInput()
        {
            return _currentInput;
        }

        /// <summary>
        /// Pure deterministic 3-stage stuck watchdog step:
        /// Normal -> ReverseUnwedge (1.5s) -> Respawned (4.5s, 1.5s ghost immunity).
        /// </summary>
        public WatchdogStage StepWatchdog(float dt, float speedMps, float throttle)
        {
            if (dt < 0f) dt = 0f;

            if (_ghostImmunityTimer > 0f)
            {
                _ghostImmunityTimer = Mathf.Max(0f, _ghostImmunityTimer - dt);
            }

            bool isRecovered = speedMps >= (StallSpeedThresholdMps + StallRecoveryHysteresisMps);
            bool isNotThrottlingInNormal = throttle <= MinForwardThrottle && _watchdogStage == WatchdogStage.Normal;

            if (isRecovered || isNotThrottlingInNormal)
            {
                _stallTimer = 0f;
                _watchdogStage = WatchdogStage.Normal;
                return _watchdogStage;
            }

            if (speedMps < StallSpeedThresholdMps && throttle > MinForwardThrottle)
            {
                _stallTimer += dt;
            }
            else if (speedMps >= StallSpeedThresholdMps && _watchdogStage == WatchdogStage.ReverseUnwedge)
            {
                _stallTimer = 0f;
                _watchdogStage = WatchdogStage.Normal;
                return _watchdogStage;
            }

            if (_stallTimer >= RespawnSeconds)
            {
                _stallTimer = 0f;
                _ghostImmunityTimer = GhostImmunitySeconds;
                _watchdogStage = WatchdogStage.Respawned;
                return _watchdogStage;
            }

            if (_stallTimer >= ReverseUnwedgeSeconds)
            {
                _watchdogStage = WatchdogStage.ReverseUnwedge;
                return _watchdogStage;
            }

            _watchdogStage = WatchdogStage.Normal;
            return _watchdogStage;
        }

        public void FixedTick(float fixedDt)
        {
            if (fixedDt <= 0f) return;

            if (_launchDelayRemaining > 0f)
            {
                _launchDelayRemaining = Mathf.Max(0f, _launchDelayRemaining - fixedDt);
                _stallTimer = 0f;
                _currentInput = default;
                return;
            }

            if (!_layersCached)
            {
                CacheObstacleLayerMask();
            }

            Vector3 worldPos = _rb != null ? _rb.position : transform.position;
            Quaternion worldRot = _rb != null ? _rb.rotation : transform.rotation;
            Vector3 flatForward = worldRot * Vector3.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude > 0.0001f)
            {
                flatForward.Normalize();
            }
            else
            {
                flatForward = Vector3.forward;
            }

            Vector3 velocity = _rb != null ? _rb.linearVelocity : Vector3.zero;
            Vector3 flatVelocity = new Vector3(velocity.x, 0f, velocity.z);
            float speedMps = flatVelocity.magnitude;

            // 1. Project current position onto spline
            float leftWidth = 6f;
            float rightWidth = 6f;
            float dividerWidth = 0f;
            float dividerHeight = 0f;
            bool hasSplineSample = EvaluateCurrentSplinePosition(
                worldPos,
                out _currentSplineDistance,
                out _currentLaneOffset,
                out _,
                out _,
                out leftWidth,
                out rightWidth,
                out dividerWidth,
                out dividerHeight);

            // 2. Non-allocating 5-whisker obstacle detection
            float whiskerBias = EvaluateWhiskers(worldPos, flatForward, speedMps, out float forwardClearanceNorm);

            // 3. Dynamic lane offset clamped within drivable road bounds
            float desiredLaneOffset = (_hasIntent && !_cruiseRolloutMode) ? _intent.TargetLaneOffset : _baseLaneOffset;
            if (_victoryExclusionActive)
            {
                Vector3 toZone = _victoryExclusionCenter - worldPos;
                toZone.y = 0f;
                if (toZone.sqrMagnitude < 40f * 40f)
                {
                    // Shift AI smoothly to the opposite clear lane away from VictoryDriftAnchor
                    desiredLaneOffset = _currentLaneOffset <= 0f
                        ? Mathf.Max(3.5f, _victoryExclusionRadius * 0.85f)
                        : -Mathf.Max(3.5f, _victoryExclusionRadius * 0.85f);
                }
            }
            if (_overtakeBiasOffset != 0f)
            {
                desiredLaneOffset += _overtakeBiasOffset;
            }

            float postRaceRepelSteer = 0f;
            float postRaceSpeedCapFactor = 1f;
            bool postRaceForceBrake = false;
            if (_cruiseRolloutMode && _raceContext != null)
            {
                Vector3 flatRight = new Vector3(flatForward.z, 0f, -flatForward.x);
                int nearCount = _raceContext.GetNearbyCompetitorsNonAlloc(_racerId, worldPos, 9.5f, _nearbyCompetitors);
                for (int i = 0; i < nearCount; i++)
                {
                    CompetitorSnapshot other = _nearbyCompetitors[i];
                    Vector3 delta = other.Position - worldPos;
                    delta.y = 0f;
                    float distSq = delta.sqrMagnitude;
                    if (distSq < 0.0001f) continue;

                    float fwdDist = Vector3.Dot(delta, flatForward);
                    float latDist = Vector3.Dot(delta, flatRight);
                    float absLat = Mathf.Abs(latDist);

                    // Keep clean lateral separation from adjacent or ahead competitors so nobody touches
                    if (fwdDist > -1.5f && fwdDist < 8.5f && absLat < 2.8f)
                    {
                        float awaySign = latDist >= 0f ? -1f : 1f;
                        float latUrgency = 1f - Mathf.Clamp01(absLat / 2.8f);
                        float distUrgency = 1f - Mathf.Clamp01(Mathf.Max(0f, fwdDist) / 8.5f);
                        desiredLaneOffset += awaySign * 2.2f * latUrgency;
                        postRaceRepelSteer += awaySign * 0.65f * latUrgency * (0.4f + 0.6f * distUrgency);
                    }

                    // Yield / brake cleanly if a competitor is directly ahead in the same lane
                    if (fwdDist > 0.2f && fwdDist < 7.5f && absLat < 2.1f)
                    {
                        if (fwdDist < 3.6f)
                        {
                            postRaceForceBrake = true;
                            postRaceSpeedCapFactor = 0f;
                        }
                        else
                        {
                            float gapFactor = Mathf.Clamp01((fwdDist - 3.6f) / 3.9f);
                            postRaceSpeedCapFactor = Mathf.Min(postRaceSpeedCapFactor, gapFactor * 0.7f);
                        }
                    }
                }
            }

            float clampedLaneOffset = ClampLaneOffsetToBounds(
                desiredLaneOffset,
                _currentLaneOffset,
                leftWidth,
                rightWidth,
                dividerWidth,
                dividerHeight);

            _smoothedLaneOffset = Mathf.SmoothDamp(
                _smoothedLaneOffset,
                clampedLaneOffset,
                ref _laneOffsetVelocity,
                _laneSmoothTime,
                Mathf.Infinity,
                fixedDt);

            _smoothedLaneOffset = ClampLaneOffsetToBounds(
                _smoothedLaneOffset,
                _currentLaneOffset,
                leftWidth,
                rightWidth,
                dividerWidth,
                dividerHeight);

            // 4. Speed-scaled spline look-ahead steering
            float steer = 0f;
            float lookAheadDist = Mathf.Clamp(_minLookAheadMeters + speedMps * _lookAheadSpeedFactor, _minLookAheadMeters, _maxLookAheadMeters);
            Vector3 steerTarget = worldPos + flatForward * lookAheadDist;

            if (_hasIntent && !_cruiseRolloutMode && _intent.HasOverrideSteerTarget)
            {
                steerTarget = _intent.OverrideSteerTarget;
            }
            else if (hasSplineSample && EvaluateSplinePoint(
                _currentSplineDistance + lookAheadDist,
                out Vector3 targetPos,
                out _,
                out Vector3 targetRight,
                out float targetLeftW,
                out float targetRightW,
                out float targetDivW,
                out float targetDivH))
            {
                float targetOffset = ClampLaneOffsetToBounds(
                    _smoothedLaneOffset,
                    _currentLaneOffset,
                    targetLeftW,
                    targetRightW,
                    targetDivW,
                    targetDivH);
                steerTarget = targetPos + targetRight * targetOffset;
            }

            Vector3 toTarget = steerTarget - worldPos;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude > 0.0001f)
            {
                float signedAngleDeg = Vector3.SignedAngle(flatForward, toTarget, Vector3.up);
                steer = (signedAngleDeg / Mathf.Max(1f, _maxSteerAngleDeg)) * _steerResponseGain;
            }

            float rawAvoidanceBias = whiskerBias * _whiskerSteerWeight;
            float smoothFactor = 1f - Mathf.Exp(-10.0f * fixedDt);
            _avoidanceSteerBias = Mathf.Lerp(_avoidanceSteerBias, rawAvoidanceBias, smoothFactor);
            float rawSteer = Mathf.Clamp(steer + _avoidanceSteerBias, -1f, 1f);
            float steerAlpha = 1f - Mathf.Exp(-Mathf.Max(1f, _steerSmoothingSpeed) * fixedDt);
            _smoothedSteerOutput = Mathf.Lerp(_smoothedSteerOutput, rawSteer, steerAlpha);
            steer = _smoothedSteerOutput;

            // 5. Upcoming corner curvature detection for brake / drift / straightaway boost
            _upcomingCurvatureDot = EvaluateUpcomingCurvature(_currentSplineDistance, speedMps);
            float aggression = _hasIntent ? Mathf.Clamp01(_intent.AggressionBias) : 0f;
            float speedScale = _hasIntent ? Mathf.Clamp(_intent.SpeedScale, 0.2f, 1.35f) : 1f;

            float brakeDot = _brakeCurvatureDotThreshold - aggression * 0.08f;
            float driftDot = _driftCurvatureDotThreshold - aggression * 0.04f;

            bool sharpCorner = _upcomingCurvatureDot < brakeDot;
            bool driftCorner = _upcomingCurvatureDot < driftDot;

            float desiredThrottle = speedScale;
            bool brake = false;
            bool drift = false;
            bool boost = false;
            bool reverse = false;

            if (_whiskerBlocked[2] && forwardClearanceNorm < 0.35f && speedMps > 6.0f)
            {
                brake = true;
                desiredThrottle = 0f;
            }
            else if (sharpCorner && speedMps > _minCornerBrakeSpeedMps)
            {
                brake = true;
                desiredThrottle = 0.25f * speedScale;
            }
            else if (_hasAnyWhiskerHit && forwardClearanceNorm < 0.65f)
            {
                desiredThrottle = Mathf.Min(desiredThrottle, Mathf.Lerp(0.45f, 1f, forwardClearanceNorm));
            }
            else if (Mathf.Abs(steer) > 0.55f && speedMps > 16.0f)
            {
                // Feather throttle softly through hard turns so AI carves clean racing arcs instead of sliding wide into walls.
                desiredThrottle = Mathf.Min(desiredThrottle, 0.72f);
            }

            bool wantsIntentDrift = _hasIntent && _intent.ForceDrift && speedMps > _minDriftSpeedMps && Mathf.Abs(steer) > 0.15f;
            bool wantsCornerDrift = driftCorner && speedMps > _minDriftSpeedMps && Mathf.Abs(steer) > 0.25f;
            if ((wantsIntentDrift || wantsCornerDrift) && !brake)
            {
                drift = true;
                brake = false;
            }

            bool holdBoost = _hasIntent && _intent.ShouldHoldBoost;
            bool forceBoost = _hasIntent && _intent.ForceBoost;
            bool straightAwayClear = _upcomingCurvatureDot > _boostCurvatureDotThreshold &&
                                     Mathf.Abs(steer) < 0.18f &&
                                     !_hasAnyWhiskerHit &&
                                     !brake &&
                                     !drift &&
                                     speedMps > _minBoostSpeedMps;
            if (!holdBoost && !brake && !drift && (forceBoost || straightAwayClear))
            {
                boost = true;
            }

            // 6. 3-stage stuck watchdog (uses intended drive throttle before reverse override).
            // Skip watchdog while motor is kinematic/paused/locked on grid so countdown never triggers respawn.
            if (_rb != null && _rb.isKinematic)
            {
                _stallTimer = 0f;
                _watchdogStage = WatchdogStage.Normal;
                _currentInput = default;
                return;
            }

            float watchdogThrottle = Mathf.Max(0f, speedScale);
            WatchdogStage stage = StepWatchdog(fixedDt, speedMps, watchdogThrottle);

            if (stage == WatchdogStage.Respawned)
            {
                TriggerGhostRespawn();
                _currentInput = new ScootyInputState(0f, 1f, false, false, false, false);
                return;
            }

            if (stage == WatchdogStage.ReverseUnwedge)
            {
                reverse = true;
                brake = false;
                drift = false;
                boost = false;
                desiredThrottle = 0f;
                steer = _reverseSteerSign * 0.85f;
            }

            if (_cruiseRolloutMode)
            {
                bool whiskerBrake = _whiskerBlocked[2] && forwardClearanceNorm < 0.42f && speedMps > 4.5f;
                bool shouldBrake = postRaceForceBrake || whiskerBrake;
                float cruiseSteer = Mathf.Clamp(steer + postRaceRepelSteer, -1f, 1f);
                float baseCruiseThrottle = speedMps < _cruiseMaxSpeedMps ? 0.60f : 0.12f;
                if (sharpCorner && speedMps > 10f)
                {
                    baseCruiseThrottle = Mathf.Min(baseCruiseThrottle, 0.25f);
                }
                if (_hasAnyWhiskerHit && forwardClearanceNorm < 0.65f)
                {
                    baseCruiseThrottle = Mathf.Min(baseCruiseThrottle, forwardClearanceNorm * 0.55f);
                }
                float finalCruiseThrottle = shouldBrake ? 0f : Mathf.Clamp01(baseCruiseThrottle * postRaceSpeedCapFactor);

                _currentInput = new ScootyInputState(
                    steer: cruiseSteer,
                    throttle: finalCruiseThrottle,
                    brake: shouldBrake,
                    reverse: false,
                    drift: false,
                    boost: false);
                return;
            }

            _currentInput = new ScootyInputState(
                steer: Mathf.Clamp(steer, -1f, 1f),
                throttle: Mathf.Clamp01(desiredThrottle),
                brake: brake,
                reverse: reverse,
                drift: drift,
                boost: boost);
        }

        private void Awake()
        {
            if (_motor == null)
            {
                _motor = GetComponent<ScootyMotor>();
            }
            if (_rb == null)
            {
                _rb = GetComponent<Rigidbody>();
            }
            CacheObstacleLayerMask();
        }

        private void OnEnable()
        {
            RegisterWithRunner();
        }

        private void OnDisable()
        {
            UnregisterFromRunner();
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

        private void CacheObstacleLayerMask()
        {
            int mask = 0;
            int wallLayer = LayerMask.NameToLayer("TrackWall");
            int trafficLayer = LayerMask.NameToLayer("TrafficSolid");
            int scootyLayer = LayerMask.NameToLayer("Scooty");

            if (wallLayer >= 0) mask |= 1 << wallLayer;
            if (trafficLayer >= 0) mask |= 1 << trafficLayer;
            if (scootyLayer >= 0) mask |= 1 << scootyLayer;

            _obstacleLayerMask = mask;
            _layersCached = true;
        }

        private float EvaluateWhiskers(Vector3 worldPos, Vector3 flatForward, float speedMps, out float forwardClearanceNorm)
        {
            forwardClearanceNorm = 1f;
            _hasAnyWhiskerHit = false;
            _overtakeBiasOffset = 0f;

            if (_obstacleLayerMask == 0)
            {
                for (int i = 0; i < WhiskerCount; i++)
                {
                    _whiskerBlocked[i] = false;
                    _whiskerDistances[i] = _maxWhiskerLength;
                }
                return 0f;
            }

            float baseLength = Mathf.Clamp(_minWhiskerLength + speedMps * _whiskerSpeedFactor, _minWhiskerLength, _maxWhiskerLength);
            Vector3 origin = worldPos + Vector3.up * _whiskerOriginHeight;

            float steerSum = 0f;
            float leftClearance = 0f;
            float rightClearance = 0f;

            for (int i = 0; i < WhiskerCount; i++)
            {
                float angleDeg = WhiskerAnglesDeg[i];
                float rayLen = baseLength * WhiskerLengthScales[i];
                Vector3 dir = Quaternion.Euler(0f, angleDeg, 0f) * flatForward;

                float nearestDist = rayLen;
                bool blocked = false;

                int hitCount = Physics.RaycastNonAlloc(
                    origin,
                    dir,
                    _whiskerHits,
                    rayLen,
                    _obstacleLayerMask,
                    QueryTriggerInteraction.Ignore);

                for (int h = 0; h < hitCount; h++)
                {
                    RaycastHit hit = _whiskerHits[h];
                    if (hit.collider == null) continue;
                    if (_rb != null && hit.rigidbody == _rb) continue;
                    if (hit.transform == transform) continue;

                    if (hit.distance < nearestDist)
                    {
                        nearestDist = hit.distance;
                        blocked = true;
                    }
                }

                _whiskerBlocked[i] = blocked;
                _whiskerDistances[i] = nearestDist;

                float clearanceNorm = rayLen > 0.001f ? Mathf.Clamp01(nearestDist / rayLen) : 1f;
                if (i < 2) leftClearance += clearanceNorm;
                else if (i > 2) rightClearance += clearanceNorm;

                if (blocked)
                {
                    _hasAnyWhiskerHit = true;
                    float urgency = 1f - clearanceNorm;

                    if (i < 2)
                    {
                        steerSum += urgency;
                    }
                    else if (i > 2)
                    {
                        steerSum -= urgency;
                    }
                }

                if (i == 2)
                {
                    forwardClearanceNorm = clearanceNorm;
                }
            }

            if (_whiskerBlocked[2])
            {
                float sideDir = rightClearance >= leftClearance ? 1f : -1f;
                float centerUrgency = 1f - forwardClearanceNorm;
                steerSum += sideDir * centerUrgency * 1.15f;
                _overtakeBiasOffset = sideDir * _overtakeOffsetStep * centerUrgency;
                _reverseSteerSign = -sideDir;
            }
            else if (Mathf.Abs(steerSum) > 0.05f)
            {
                _reverseSteerSign = steerSum > 0f ? -1f : 1f;
            }

            return Mathf.Clamp(steerSum, -1f, 1f);
        }

        private float EvaluateUpcomingCurvature(float currentDist, float speedMps)
        {
            float farOffset = Mathf.Clamp(_minFarTangentOffsetMeters + speedMps * _farTangentSpeedFactor, _minFarTangentOffsetMeters, _maxFarTangentOffsetMeters);

            if (!EvaluateSplinePoint(currentDist + _nearTangentOffsetMeters, out _, out Vector3 nearTan, out _, out _, out _, out _, out _))
            {
                return 1f;
            }

            if (!EvaluateSplinePoint(currentDist + farOffset, out _, out Vector3 farTan, out _, out _, out _, out _, out _))
            {
                return 1f;
            }

            nearTan.y = 0f;
            farTan.y = 0f;

            if (nearTan.sqrMagnitude < 0.0001f || farTan.sqrMagnitude < 0.0001f)
            {
                return 1f;
            }

            nearTan.Normalize();
            farTan.Normalize();
            return Mathf.Clamp(Vector3.Dot(nearTan, farTan), -1f, 1f);
        }

        private float ClampLaneOffsetToBounds(
            float targetOffset,
            float currentOffset,
            float leftCarriagewayWidth,
            float rightCarriagewayWidth,
            float dividerWidth,
            float dividerHeight)
        {
            if (dividerWidth > 0.1f && dividerHeight > 0.05f)
            {
                float halfDiv = dividerWidth * 0.5f;
                // Always stay on the carriageway we are currently riding in so AI never tries to steer through a center divider.
                bool useLeft = currentOffset <= 0f || (_preferLeftCarriagewayOnDividedRoad && Mathf.Abs(currentOffset) < 0.05f);

                if (useLeft)
                {
                    float minLeft = -(halfDiv + Mathf.Max(0f, leftCarriagewayWidth - _wallMarginMeters));
                    float maxLeft = -(halfDiv + _dividerMarginMeters);
                    if (minLeft > maxLeft)
                    {
                        return -(halfDiv + leftCarriagewayWidth * 0.5f);
                    }
                    return Mathf.Clamp(targetOffset, minLeft, maxLeft);
                }

                float minRight = halfDiv + _dividerMarginMeters;
                float maxRight = halfDiv + Mathf.Max(0f, rightCarriagewayWidth - _wallMarginMeters);
                if (minRight > maxRight)
                {
                    return halfDiv + rightCarriagewayWidth * 0.5f;
                }
                return Mathf.Clamp(targetOffset, minRight, maxRight);
            }

            float minOffset = -(Mathf.Max(0f, leftCarriagewayWidth - _wallMarginMeters));
            float maxOffset = Mathf.Max(0f, rightCarriagewayWidth - _wallMarginMeters);
            if (minOffset > maxOffset)
            {
                return 0f;
            }
            return Mathf.Clamp(targetOffset, minOffset, maxOffset);
        }

        private bool EvaluateCurrentSplinePosition(
            Vector3 worldPos,
            out float splineDist,
            out float laneOffset,
            out Vector3 tangent,
            out Vector3 right,
            out float leftWidth,
            out float rightWidth,
            out float dividerWidth,
            out float dividerHeight)
        {
            if (_bakedSpline != null && _bakedSpline.Positions != null && _bakedSpline.Positions.Length > 0 && _bakedSpline.TotalLength > 0.001f)
            {
                int bestIdx = FindNearestBakedSplineIndex(worldPos);
                splineDist = bestIdx * BakedSplineAsset.SampleIntervalMeters;

                _bakedSpline.EvaluateCorridorAtDistance(
                    splineDist,
                    out Vector3 centerPos,
                    out tangent,
                    out right,
                    out leftWidth,
                    out rightWidth,
                    out dividerWidth,
                    out dividerHeight);

                Vector3 delta = worldPos - centerPos;
                delta.y = 0f;
                laneOffset = Vector3.Dot(delta, right);
                return true;
            }

            if (_raceContext != null && _raceContext.EvaluateSplineAtWorldPosition(
                worldPos,
                out splineDist,
                out laneOffset,
                out tangent,
                out right,
                out float roadWidth))
            {
                leftWidth = roadWidth * 0.5f;
                rightWidth = roadWidth * 0.5f;
                dividerWidth = 0f;
                dividerHeight = 0f;
                return true;
            }

            splineDist = 0f;
            laneOffset = 0f;
            tangent = Vector3.forward;
            right = Vector3.right;
            leftWidth = 6f;
            rightWidth = 6f;
            dividerWidth = 0f;
            dividerHeight = 0f;
            return false;
        }

        private bool EvaluateSplinePoint(
            float distance,
            out Vector3 pos,
            out Vector3 tangent,
            out Vector3 right,
            out float leftWidth,
            out float rightWidth,
            out float dividerWidth,
            out float dividerHeight)
        {
            if (_bakedSpline != null && _bakedSpline.Positions != null && _bakedSpline.Positions.Length > 0 && _bakedSpline.TotalLength > 0.001f)
            {
                _bakedSpline.EvaluateCorridorAtDistance(
                    distance,
                    out pos,
                    out tangent,
                    out right,
                    out leftWidth,
                    out rightWidth,
                    out dividerWidth,
                    out dividerHeight);
                return true;
            }

            if (_raceContext != null && _raceContext.EvaluateSplineAtDistance(
                distance,
                out pos,
                out tangent,
                out right,
                out float roadWidth))
            {
                leftWidth = roadWidth * 0.5f;
                rightWidth = roadWidth * 0.5f;
                dividerWidth = 0f;
                dividerHeight = 0f;
                return true;
            }

            pos = Vector3.zero;
            tangent = Vector3.forward;
            right = Vector3.right;
            leftWidth = 6f;
            rightWidth = 6f;
            dividerWidth = 0f;
            dividerHeight = 0f;
            return false;
        }

        private int FindNearestBakedSplineIndex(Vector3 worldPos)
        {
            Vector3[] positions = _bakedSpline.Positions;
            int count = positions.Length;
            if (count <= 1) return 0;

            if (_lastNearestSplineIdx >= 0 && _lastNearestSplineIdx < count)
            {
                int localBest = _lastNearestSplineIdx;
                float localBestScore = float.MaxValue;
                const int window = 32;

                for (int offset = -window; offset <= window; offset++)
                {
                    int idx = (_lastNearestSplineIdx + offset) % count;
                    if (idx < 0) idx += count;

                    Vector3 p = positions[idx];
                    float dx = p.x - worldPos.x;
                    float dy = p.y - worldPos.y;
                    float dz = p.z - worldPos.z;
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
                    return localBest;
                }
            }

            int bestIdx = 0;
            float bestScore = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                Vector3 p = positions[i];
                float dx = p.x - worldPos.x;
                float dy = p.y - worldPos.y;
                float dz = p.z - worldPos.z;
                float score = dx * dx + dz * dz + dy * dy * 2.25f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }

            _lastNearestSplineIdx = bestIdx;
            return bestIdx;
        }

        private void TriggerGhostRespawn()
        {
            _smoothedLaneOffset = _baseLaneOffset;
            _laneOffsetVelocity = 0f;
            _avoidanceSteerBias = 0f;
            _smoothedSteerOutput = 0f;
            _overtakeBiasOffset = 0f;
            _lastNearestSplineIdx = -1;

            if (_motor != null)
            {
                _motor.RequestRespawn();
            }
            else
            {
                OnRequestGhostRespawn?.Invoke();
            }
        }
    }
}
