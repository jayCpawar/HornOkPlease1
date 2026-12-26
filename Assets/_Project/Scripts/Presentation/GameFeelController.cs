using KalyanRush.Core;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Decoupled, zero-GC presentation juice controller driven exclusively by <see cref="SimulationRunner"/>.
    /// Provides trauma-based Perlin camera shake on a dedicated <c>CameraShakePivot</c>,
    /// directional impact kick, visual-only 50ms micro-hit-stop chassis jolt,
    /// spring-damped crash recoil, radial vignette flash, additive chassis wobble,
    /// dynamic speed/boost/drift FOV and roll, non-allocating near-miss pulse,
    /// and smooth victory orbit camera transition.
    /// Never alters simulation time scaling.
    /// </summary>
    public sealed class GameFeelController : MonoBehaviour, ITickable
    {
        private const float NoiseSeedX = 13.7f;
        private const float NoiseSeedY = 41.3f;
        private const float NoiseSeedRoll = 79.1f;
        private const float TraumaEpsilon = 0.0005f;
        private const float ZeroEpsilon = 0.0001f;
        private const int NearbyBufferCapacity = 8;

        [Header("Configuration")]
        [SerializeField] private GameFeelConfigSO _config;

        [Header("Scene References")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private Camera _chaseCamera;
        [SerializeField] private Transform _cameraShakePivot;
        [SerializeField] private Transform _playerTransform;
        [SerializeField] private Transform _visualPivot;
        [SerializeField] private Image _crashVignetteImage;
        [SerializeField] private RaceContextProvider _raceContextProvider;
        [SerializeField] private int _playerRacerId = 0;

        // Preallocated near-miss query buffer (zero GC)
        private readonly CompetitorSnapshot[] _nearbyBuffer = new CompetitorSnapshot[NearbyBufferCapacity];

        private IRaceFlowState _boundFlow;
        private IRacerFeedbackEvents _boundFeedback;
        private IRaceContext _raceContext;
        private bool _isRegistered;
        private bool _hasStarted;
        private bool _isPaused;
        private RaceState _currentState = RaceState.Racing;

        // Trauma shake & directional kick state
        private float _trauma;
        private float _boostRumble;
        private float _noiseClock;
        private Vector3 _directionalShakeOffset;

        // Visual-only unscaled micro-hit-stop state (never alters simulation clocks)
        private float _microHitStopTimer;
        private float _microHitStopDuration = 0.05f;
        private bool _microHitStopHasPose;
        private Vector3 _microHitStopFrozenPos;
        private Quaternion _microHitStopFrozenRot = Quaternion.identity;
        private Vector3 _microHitStopJoltDir = Vector3.right;
        private float _microHitStopIntensity;

        // Spring-damped recoil state (camera-local Z axis)
        private float _recoilPos;
        private float _recoilVel;

        // Crash vignette flash state
        private float _vignetteTimer;
        private float _vignetteDuration = 0.28f;
        private float _vignettePeakAlpha;
        private Color _vignetteActiveColor = Color.red;
        private float _lastAppliedVignetteAlpha = -1f;

        // Chassis wobble state (purely additive on _visualPivot)
        private float _wobbleTimer;
        private float _wobbleDuration = 0.34f;
        private float _wobblePeakDeg;
        private float _wobblePeakOffset;
        private float _wobbleSide = 1f;

        // Speed / drift / near-miss FOV & camera feel state
        private float _currentFov = 60f;
        private float _baseFovOverride;
        private bool _hasBaseFovOverride;
        private float _currentDriftRollDeg;
        private float _currentDriftPullback;
        private float _nearMissPulseTimer;
        private float _nearMissCooldownTimer;
        private bool _fovInitialized;

        // Victory orbit camera state
        private bool _victoryActive;
        private float _victoryBlendElapsed;
        private float _victoryOrbitAngleDeg;
        private Vector3 _victoryStartPos;
        private Quaternion _victoryStartRot = Quaternion.identity;
        private float _victoryStartFov = 60f;

        private void Awake()
        {
            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            }
            if (_chaseCamera == null)
            {
                _chaseCamera = Camera.main;
            }
            if (_raceContextProvider == null)
            {
                _raceContextProvider = FindFirstObjectByType<RaceContextProvider>();
            }
            _raceContext = _raceContextProvider;

            if (_config != null)
            {
                _currentFov = GetActiveBaseFov();
                _fovInitialized = true;
            }

            ResetShakePivotExact();
            ApplyVignetteAlpha(0f, Color.white);
        }

        /// <summary>
        /// Synchronizes base chase FOV from <see cref="ScootyView"/> camera preset changes.
        /// </summary>
        public void SetBaseFov(float baseFov)
        {
            _baseFovOverride = Mathf.Clamp(baseFov, 35f, 95f);
            _hasBaseFovOverride = true;
            if (!_fovInitialized)
            {
                _currentFov = _baseFovOverride;
                _fovInitialized = true;
            }
        }

        public void BindPlayerTarget(Transform playerTransform, Transform visualPivot, int playerRacerId = 0)
        {
            _playerTransform = playerTransform;
            _visualPivot = visualPivot;
            _playerRacerId = playerRacerId;
            _nearMissCooldownTimer = 0f;
            _nearMissPulseTimer = 0f;
        }

        /// <summary>
        /// Triggers the near-miss FOV and camera trauma pulse (called by <c>NearMissDetector</c>).
        /// </summary>
        public void TriggerNearMissPulse()
        {
            if (_config == null || _isPaused || _currentState != RaceState.Racing)
            {
                return;
            }

            _nearMissPulseTimer = _config.NearMissPulseDuration;
            AddTrauma(_config.NearMissTrauma);
        }

        private void Start()
        {
            _hasStarted = true;
            // Register in Start() so ScootyView (which registers in OnEnable()) runs first each Tick.
            RegisterWithRunner();
            BindHubEvents();
        }

        private void OnEnable()
        {
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered += HandleFeedbackRegistered;
            if (!_isRegistered && _hasStarted)
            {
                RegisterWithRunner();
            }
            if (_hasStarted)
            {
                BindHubEvents();
            }
        }

        private void OnDisable()
        {
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered -= HandleFeedbackRegistered;
            UnbindHubEvents();
            UnregisterFromRunner();
            ResetAllFeelState();
        }

        public void Tick(float dt)
        {
            if (_config == null || dt <= 0f)
            {
                return;
            }

            // Rebind lazily if a hub source appeared after Start (zero allocation).
            if (!ReferenceEquals(_boundFlow, RaceFlowHub.Flow))
            {
                BindFlow(RaceFlowHub.Flow);
            }
            if (!ReferenceEquals(_boundFeedback, RaceFlowHub.PlayerFeedback))
            {
                BindFeedback(RaceFlowHub.PlayerFeedback);
            }

            if (_isPaused || _currentState == RaceState.Paused)
            {
                return;
            }

            float safeDt = dt > 0.05f ? 0.05f : dt;
            float rawUnscaledDt = Time.unscaledDeltaTime;
            float safeUnscaledDt = rawUnscaledDt > 0.05f ? 0.05f : (rawUnscaledDt > 0f ? rawUnscaledDt : safeDt);

            if (_victoryActive && _currentState == RaceState.Finished)
            {
                TickVictoryCamera(safeDt);
                return;
            }

            float speedNorm = 0f;
            float speedKmh = 0f;
            bool isDrifting = false;
            float driftDir = 0f;
            bool isBoosting = false;

            if (_boundFeedback != null)
            {
                speedNorm = Mathf.Clamp01(_boundFeedback.SpeedNormalized);
                speedKmh = _boundFeedback.SpeedKmh;
                isDrifting = _boundFeedback.IsDrifting;
                driftDir = _boundFeedback.DriftDirection;
                isBoosting = _boundFeedback.IsBoosting;
            }

            // 1. High-speed near-miss pulse timer (and optional legacy scan when enabled)
            TickNearMiss(speedKmh, safeDt);

            // 2. Trauma-based Perlin + directional impact camera shake on dedicated CameraShakePivot
            TickTraumaShake(isBoosting, safeDt, out Vector3 shakeOffset, out float shakeRollDeg);

            // 3. Spring-damped recoil punch on heavy impacts
            TickRecoilSpring(safeDt, out float recoilOffset);

            // 4. Crash radial vignette flash fade
            TickVignetteFlash(safeDt);

            // 5. Visual-only ~50ms unscaled chassis micro-hit-stop jolt + additive chassis wobble on _visualPivot
            bool inHitStop = TickMicroHitStop(safeUnscaledDt);
            if (!inHitStop)
            {
                TickChassisWobble(safeDt);
            }

            // 6. Dynamic speed/boost/drift FOV, drift roll, and pullback
            TickSpeedAndDriftCamera(speedNorm, isDrifting, driftDir, isBoosting, shakeOffset, shakeRollDeg, recoilOffset, safeDt);
        }

        private void TickNearMiss(float speedKmh, float dt)
        {
            if (_nearMissPulseTimer > 0f)
            {
                _nearMissPulseTimer = Mathf.Max(0f, _nearMissPulseTimer - dt);
            }
            if (_nearMissCooldownTimer > 0f)
            {
                _nearMissCooldownTimer = Mathf.Max(0f, _nearMissCooldownTimer - dt);
                return;
            }

            if (!_config.EnableInternalNearMiss)
            {
                return;
            }

            if (_raceContext == null || _playerTransform == null || _currentState != RaceState.Racing)
            {
                return;
            }

            if (speedKmh < _config.NearMissMinSpeedKmh)
            {
                return;
            }

            int hitCount = _raceContext.GetNearbyCompetitorsNonAlloc(
                _playerRacerId,
                _playerTransform.position,
                _config.NearMissRadius,
                _nearbyBuffer);

            if (hitCount > 0)
            {
                _nearMissPulseTimer = _config.NearMissPulseDuration;
                _nearMissCooldownTimer = _config.NearMissCooldownSeconds;
                AddTrauma(_config.NearMissTrauma);
            }
        }

        private void TickTraumaShake(bool isBoosting, float dt, out Vector3 offset, out float rollDeg)
        {
            if (_trauma > 0f)
            {
                _trauma = Mathf.Max(0f, _trauma - _config.TraumaDecayPerSecond * dt);
            }

            if (_directionalShakeOffset.sqrMagnitude > ZeroEpsilon * ZeroEpsilon)
            {
                float dirDecay = Mathf.Exp(-_config.DirectionalImpactDecay * dt);
                _directionalShakeOffset *= dirDecay;
                if (_directionalShakeOffset.sqrMagnitude <= ZeroEpsilon * ZeroEpsilon)
                {
                    _directionalShakeOffset = Vector3.zero;
                }
            }
            else
            {
                _directionalShakeOffset = Vector3.zero;
            }

            float targetRumble = (isBoosting && _currentState == RaceState.Racing)
                ? _config.BoostMicroRumbleTrauma
                : 0f;
            _boostRumble = Mathf.Lerp(_boostRumble, targetRumble, 1f - Mathf.Exp(-12f * dt));
            if (_boostRumble < TraumaEpsilon && targetRumble == 0f)
            {
                _boostRumble = 0f;
            }

            float effectiveTrauma = Mathf.Clamp01(Mathf.Max(_trauma, _boostRumble));
            bool hasDirectional = _directionalShakeOffset.sqrMagnitude > ZeroEpsilon * ZeroEpsilon;
            if (effectiveTrauma <= TraumaEpsilon && !hasDirectional)
            {
                _trauma = 0f;
                _boostRumble = 0f;
                _directionalShakeOffset = Vector3.zero;
                offset = Vector3.zero;
                rollDeg = 0f;
                ResetShakePivotExact();
                return;
            }

            Vector3 perlinOffset = Vector3.zero;
            rollDeg = 0f;
            if (effectiveTrauma > TraumaEpsilon)
            {
                float freq = isBoosting && _boostRumble >= _trauma
                    ? _config.BoostMicroRumbleFrequency
                    : _config.PerlinFrequency;
                _noiseClock += dt * freq;

                float shake = effectiveTrauma * effectiveTrauma;
                float nx = Mathf.PerlinNoise(NoiseSeedX, _noiseClock) * 2f - 1f;
                float ny = Mathf.PerlinNoise(NoiseSeedY, _noiseClock) * 2f - 1f;
                float nr = Mathf.PerlinNoise(NoiseSeedRoll, _noiseClock) * 2f - 1f;

                perlinOffset = new Vector3(
                    nx * _config.MaxTranslationOffset * shake,
                    ny * _config.MaxTranslationOffset * shake * 0.72f,
                    0f);
                rollDeg = nr * _config.MaxRollDeg * shake;
            }

            offset = perlinOffset + _directionalShakeOffset;

            if (_cameraShakePivot != null)
            {
                _cameraShakePivot.localPosition = offset;
                _cameraShakePivot.localRotation = Quaternion.Euler(0f, 0f, rollDeg);
            }
        }

        private void TickRecoilSpring(float dt, out float recoilOffset)
        {
            if (Mathf.Abs(_recoilPos) < ZeroEpsilon && Mathf.Abs(_recoilVel) < ZeroEpsilon)
            {
                _recoilPos = 0f;
                _recoilVel = 0f;
                recoilOffset = 0f;
                return;
            }

            float force = -_config.RecoilSpringStiffness * _recoilPos - _config.RecoilSpringDamping * _recoilVel;
            _recoilVel += force * dt;
            _recoilPos += _recoilVel * dt;

            if (Mathf.Abs(_recoilPos) < ZeroEpsilon && Mathf.Abs(_recoilVel) < ZeroEpsilon)
            {
                _recoilPos = 0f;
                _recoilVel = 0f;
            }

            recoilOffset = _recoilPos;
        }

        private void TickVignetteFlash(float dt)
        {
            if (_vignetteTimer <= 0f)
            {
                if (_lastAppliedVignetteAlpha > 0f)
                {
                    ApplyVignetteAlpha(0f, _vignetteActiveColor);
                }
                return;
            }

            _vignetteTimer = Mathf.Max(0f, _vignetteTimer - dt);
            float norm = _vignetteDuration > 0.001f ? (_vignetteTimer / _vignetteDuration) : 0f;
            float alpha = _vignettePeakAlpha * norm * norm;
            ApplyVignetteAlpha(alpha, _vignetteActiveColor);
        }

        private bool TickMicroHitStop(float unscaledDt)
        {
            if (_microHitStopTimer <= 0f)
            {
                _microHitStopHasPose = false;
                return false;
            }

            _microHitStopTimer = Mathf.Max(0f, _microHitStopTimer - unscaledDt);
            if (_visualPivot == null)
            {
                if (_microHitStopTimer <= 0f) _microHitStopHasPose = false;
                return true;
            }

            if (!_microHitStopHasPose)
            {
                _microHitStopFrozenPos = _visualPivot.localPosition;
                _microHitStopFrozenRot = _visualPivot.localRotation;
                _microHitStopHasPose = true;
            }

            float elapsed = _microHitStopDuration - _microHitStopTimer;
            float norm = _microHitStopDuration > 0.001f ? (_microHitStopTimer / _microHitStopDuration) : 0f;
            float joltWave = Mathf.Sin(elapsed * 180f) * norm;

            float joltMag = _config.MicroHitStopJoltOffset * _microHitStopIntensity;
            Vector3 joltOffset = new Vector3(
                _microHitStopJoltDir.x * joltMag * joltWave,
                Mathf.Abs(joltWave) * joltMag * 0.45f,
                0f);
            float joltRoll = _wobbleSide * _config.MicroHitStopRollDeg * _microHitStopIntensity * joltWave;

            _visualPivot.localPosition = _microHitStopFrozenPos + joltOffset;
            _visualPivot.localRotation = _microHitStopFrozenRot * Quaternion.Euler(0f, 0f, joltRoll);

            if (_microHitStopTimer <= 0f)
            {
                _microHitStopHasPose = false;
            }

            return true;
        }

        private void TickChassisWobble(float dt)
        {
            if (_wobbleTimer <= 0f || _visualPivot == null)
            {
                return;
            }

            _wobbleTimer = Mathf.Max(0f, _wobbleTimer - dt);
            float norm = _wobbleDuration > 0.001f ? (_wobbleTimer / _wobbleDuration) : 0f;
            float elapsed = _wobbleDuration - _wobbleTimer;
            float wave = Mathf.Sin(elapsed * _config.ChassisWobbleFrequency);
            float envelope = norm * norm;

            float roll = _wobbleSide * _wobblePeakDeg * envelope * wave;
            float latOffset = _wobbleSide * _wobblePeakOffset * envelope * wave;

            // Layer purely additively on top of ScootyView's local pose (zero Rigidbody modification)
            _visualPivot.localPosition += new Vector3(latOffset, 0f, 0f);
            _visualPivot.localRotation = _visualPivot.localRotation * Quaternion.Euler(0f, 0f, roll);
        }

        private void TickSpeedAndDriftCamera(
            float speedNorm,
            bool isDrifting,
            float driftDir,
            bool isBoosting,
            Vector3 shakeOffset,
            float shakeRollDeg,
            float recoilOffset,
            float dt)
        {
            if (_chaseCamera == null || (RaceCameraDirector.Instance != null && !RaceCameraDirector.Instance.IsGameplayFollowActive))
            {
                return;
            }

            float driftBlend = 1f - Mathf.Exp(-_config.DriftSmoothSpeed * dt);
            float targetDriftRoll = isDrifting ? (-Mathf.Clamp(driftDir, -1f, 1f) * _config.DriftRollDeg) : 0f;
            float targetPullback = isDrifting ? _config.DriftPullbackDistance : 0f;
            _currentDriftRollDeg = Mathf.Lerp(_currentDriftRollDeg, targetDriftRoll, driftBlend);
            _currentDriftPullback = Mathf.Lerp(_currentDriftPullback, targetPullback, driftBlend);

            if (Mathf.Abs(_currentDriftRollDeg) < ZeroEpsilon && !isDrifting) _currentDriftRollDeg = 0f;
            if (Mathf.Abs(_currentDriftPullback) < ZeroEpsilon && !isDrifting) _currentDriftPullback = 0f;

            float nearMissFov = 0f;
            if (_nearMissPulseTimer > 0f && _config.NearMissPulseDuration > 0.001f)
            {
                float norm = _nearMissPulseTimer / _config.NearMissPulseDuration;
                nearMissFov = _config.NearMissFovPulse * Mathf.Sin(norm * Mathf.PI);
            }

            float baseFov = GetActiveBaseFov();
            float targetFov = baseFov
                + _config.MaxSpeedFovKick * speedNorm
                + (isBoosting ? _config.BoostFovExtraPush : 0f)
                + nearMissFov;

            if (!_fovInitialized)
            {
                _fovInitialized = true;
                _currentFov = targetFov;
            }
            else
            {
                _currentFov = Mathf.Lerp(_currentFov, targetFov, 1f - Mathf.Exp(-_config.FovSmoothSpeed * dt));
                if (Mathf.Abs(_currentFov - baseFov) < 0.01f && speedNorm < 0.005f && !isBoosting && _nearMissPulseTimer <= 0f)
                {
                    _currentFov = baseFov;
                }
            }

            _chaseCamera.fieldOfView = _currentFov;

            Transform camT = _chaseCamera.transform;
            if (shakeOffset.sqrMagnitude > ZeroEpsilon || Mathf.Abs(_currentDriftPullback) > ZeroEpsilon || Mathf.Abs(recoilOffset) > ZeroEpsilon)
            {
                Vector3 worldDelta = camT.right * shakeOffset.x
                    + camT.up * shakeOffset.y
                    - camT.forward * (_currentDriftPullback + recoilOffset);
                camT.position += worldDelta;
            }

            float totalRollDeg = shakeRollDeg + _currentDriftRollDeg;
            if (Mathf.Abs(totalRollDeg) > ZeroEpsilon)
            {
                camT.rotation = camT.rotation * Quaternion.Euler(0f, 0f, totalRollDeg);
            }
        }

        private void TickVictoryCamera(float dt)
        {
            if (RaceCameraDirector.Instance != null)
            {
                ResetShakePivotExact();
                return;
            }
            if (_chaseCamera == null || _playerTransform == null)
            {
                return;
            }

            // Ensure shake pivot is cleanly zeroed during celebration orbit.
            ResetShakePivotExact();
            if (_lastAppliedVignetteAlpha > 0f)
            {
                ApplyVignetteAlpha(0f, _vignetteActiveColor);
            }

            _victoryBlendElapsed += dt;
            _victoryOrbitAngleDeg = Mathf.Repeat(_victoryOrbitAngleDeg + _config.VictoryOrbitSpeedDegPerSec * dt, 360f);

            float blendDur = Mathf.Max(0.1f, _config.VictoryBlendDuration);
            float t = Mathf.Clamp01(_victoryBlendElapsed / blendDur);
            float smoothT = t * t * (3f - 2f * t);

            float rad = _victoryOrbitAngleDeg * Mathf.Deg2Rad;
            Vector3 playerPos = _playerTransform.position;
            Vector3 orbitOffset = new Vector3(
                Mathf.Sin(rad) * _config.VictoryOrbitRadius,
                _config.VictoryOrbitHeight,
                Mathf.Cos(rad) * _config.VictoryOrbitRadius);
            Vector3 desiredPos = playerPos + orbitOffset;
            Vector3 lookTarget = playerPos + Vector3.up * _config.VictoryLookHeightOffset;
            Vector3 lookDir = lookTarget - desiredPos;
            Quaternion desiredRot = lookDir.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(lookDir, Vector3.up)
                : Quaternion.identity;

            Transform camT = _chaseCamera.transform;
            camT.position = Vector3.Lerp(_victoryStartPos, desiredPos, smoothT);
            camT.rotation = Quaternion.Slerp(_victoryStartRot, desiredRot, smoothT);
            _chaseCamera.fieldOfView = Mathf.Lerp(_victoryStartFov, _config.VictoryFov, smoothT);
        }

        private void EnterVictoryCamera()
        {
            if (_chaseCamera == null || _playerTransform == null)
            {
                return;
            }

            _victoryActive = true;
            _victoryBlendElapsed = 0f;
            _victoryStartPos = _chaseCamera.transform.position;
            _victoryStartRot = _chaseCamera.transform.rotation;
            _victoryStartFov = _chaseCamera.fieldOfView;

            Vector3 rel = _victoryStartPos - _playerTransform.position;
            _victoryOrbitAngleDeg = Mathf.Atan2(rel.x, rel.z) * Mathf.Rad2Deg;

            // Stop active crash shake immediately for smooth cinematic orbit
            _trauma = 0f;
            _boostRumble = 0f;
            _directionalShakeOffset = Vector3.zero;
            _microHitStopTimer = 0f;
            _microHitStopHasPose = false;
            _recoilPos = 0f;
            _recoilVel = 0f;
            _wobbleTimer = 0f;
            _vignetteTimer = 0f;
            ResetShakePivotExact();
            ApplyVignetteAlpha(0f, _vignetteActiveColor);
        }

        private void ExitVictoryCamera()
        {
            if (!_victoryActive)
            {
                return;
            }

            _victoryActive = false;
            _victoryBlendElapsed = 0f;
            ResetAllFeelState();
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void HandleFeedbackRegistered(IRacerFeedbackEvents feedback)
        {
            BindFeedback(feedback);
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            _currentState = newState;
            _isPaused = newState == RaceState.Paused;

            if (newState == RaceState.Finished)
            {
                EnterVictoryCamera();
            }
            else if (newState == RaceState.Home || newState == RaceState.Countdown || newState == RaceState.Racing)
            {
                ExitVictoryCamera();
                if (newState == RaceState.Home || newState == RaceState.Countdown)
                {
                    ResetAllFeelState();
                }
            }
        }

        private void HandleRaceFinished(RaceResultSummary summary)
        {
            _currentState = RaceState.Finished;
            _isPaused = false;
            EnterVictoryCamera();
        }

        private void HandleCollisionImpact(Vector3 contactPoint, Vector3 contactNormal, float impactSpeed, bool hitCompetitor)
        {
            if (_config == null || _currentState == RaceState.Paused || _currentState == RaceState.Finished)
            {
                return;
            }

            float intensity = Mathf.InverseLerp(_config.LightImpactSpeed, _config.HeavyImpactSpeed, impactSpeed);
            intensity = Mathf.Clamp01(intensity);

            float traumaAdd = Mathf.Lerp(_config.LightImpactTrauma, _config.HeavyImpactTrauma, intensity);
            if (hitCompetitor)
            {
                traumaAdd += _config.CompetitorImpactTraumaBonus;
            }
            AddTrauma(traumaAdd);

            // Directional camera shake offset layered onto CameraShakePivot
            Vector3 localDir;
            if (_playerTransform != null)
            {
                localDir = _playerTransform.InverseTransformDirection(-contactNormal);
            }
            else if (_chaseCamera != null)
            {
                localDir = _chaseCamera.transform.InverseTransformDirection(-contactNormal);
            }
            else
            {
                localDir = -contactNormal;
            }

            if (localDir.sqrMagnitude > ZeroEpsilon)
            {
                localDir.Normalize();
            }
            else
            {
                localDir = Vector3.right;
            }

            float dirMagnitude = _config.DirectionalImpactOffset * Mathf.Lerp(0.4f, 1.0f, intensity);
            _directionalShakeOffset += new Vector3(
                localDir.x * dirMagnitude,
                localDir.y * dirMagnitude * 0.65f,
                0f);

            // Chassis wobble side derived from contact relative to player right vector
            if (_playerTransform != null)
            {
                Vector3 toHit = contactPoint - _playerTransform.position;
                _wobbleSide = Vector3.Dot(toHit, _playerTransform.right) >= 0f ? -1f : 1f;
            }
            else
            {
                _wobbleSide = 1f;
            }

            if (intensity >= _config.HeavyImpactRecoilThreshold)
            {
                float recoilStrength = Mathf.InverseLerp(_config.HeavyImpactRecoilThreshold, 1f, intensity);
                _recoilVel += Mathf.Lerp(0.45f, 1.0f, recoilStrength) * _config.RecoilDistance * 16f;

                // Visual-only ~50ms unscaled chassis micro-freeze/jolt (never touches simulation clocks)
                if (_config.MicroHitStopDuration > 0.001f)
                {
                    _microHitStopDuration = _config.MicroHitStopDuration;
                    _microHitStopTimer = _microHitStopDuration;
                    _microHitStopIntensity = Mathf.Lerp(0.55f, 1.0f, recoilStrength);
                    _microHitStopJoltDir = localDir;
                    _microHitStopHasPose = false;
                    if (_visualPivot != null)
                    {
                        _microHitStopFrozenPos = _visualPivot.localPosition;
                        _microHitStopFrozenRot = _visualPivot.localRotation;
                        _microHitStopHasPose = true;
                    }
                }
            }

            // Vignette flash (0.25–0.35s fade)
            _vignetteDuration = _config.VignetteDuration;
            _vignetteTimer = _vignetteDuration;
            _vignettePeakAlpha = _config.VignettePeakAlpha * Mathf.Lerp(0.45f, 1.0f, intensity);
            _vignetteActiveColor = Color.Lerp(_config.VignetteFlashColor, _config.VignetteFlashHeavyColor, intensity * 0.45f);

            _wobbleDuration = _config.ChassisWobbleDuration;
            _wobbleTimer = _wobbleDuration;
            _wobblePeakDeg = _config.ChassisWobbleDeg * Mathf.Lerp(0.4f, 1.0f, intensity);
            _wobblePeakOffset = _config.ChassisWobbleLateralOffset * Mathf.Lerp(0.35f, 1.0f, intensity);
        }

        private void HandleRespawnTriggered()
        {
            ResetAllFeelState();
        }

        private void AddTrauma(float amount)
        {
            if (amount <= 0f) return;
            _trauma = Mathf.Clamp01(_trauma + amount);
        }

        private void ResetShakePivotExact()
        {
            if (_cameraShakePivot != null)
            {
                _cameraShakePivot.localPosition = Vector3.zero;
                _cameraShakePivot.localRotation = Quaternion.identity;
            }
        }

        private void ApplyVignetteAlpha(float alpha, Color tint)
        {
            float clamped = Mathf.Clamp01(alpha);
            _lastAppliedVignetteAlpha = clamped;
            if (_crashVignetteImage == null)
            {
                return;
            }

            Color c = tint;
            c.a = clamped;
            _crashVignetteImage.color = c;
            bool shouldShow = clamped > 0.002f;
            if (_crashVignetteImage.enabled != shouldShow)
            {
                _crashVignetteImage.enabled = shouldShow;
            }
        }

        private void ResetAllFeelState()
        {
            _trauma = 0f;
            _boostRumble = 0f;
            _directionalShakeOffset = Vector3.zero;
            _microHitStopTimer = 0f;
            _microHitStopHasPose = false;
            _recoilPos = 0f;
            _recoilVel = 0f;
            _vignetteTimer = 0f;
            _wobbleTimer = 0f;
            _currentDriftRollDeg = 0f;
            _currentDriftPullback = 0f;
            _nearMissPulseTimer = 0f;
            _nearMissCooldownTimer = 0f;
            _victoryActive = false;
            _victoryBlendElapsed = 0f;

            if (_config != null)
            {
                float baseFov = GetActiveBaseFov();
                _currentFov = baseFov;
                if (_chaseCamera != null)
                {
                    _chaseCamera.fieldOfView = baseFov;
                }
            }

            ResetShakePivotExact();
            ApplyVignetteAlpha(0f, _vignetteActiveColor);
        }

        private float GetActiveBaseFov()
        {
            if (_hasBaseFovOverride)
            {
                return _baseFovOverride;
            }
            return _config != null ? _config.BaseFov : 60f;
        }

        private void BindHubEvents()
        {
            BindFlow(RaceFlowHub.Flow);
            BindFeedback(RaceFlowHub.PlayerFeedback);
        }

        private void UnbindHubEvents()
        {
            BindFlow(null);
            BindFeedback(null);
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_boundFlow, flow)) return;

            if (_boundFlow != null)
            {
                _boundFlow.OnRaceStateChanged -= HandleRaceStateChanged;
                _boundFlow.OnRaceFinished -= HandleRaceFinished;
            }

            _boundFlow = flow;
            if (_boundFlow != null)
            {
                _boundFlow.OnRaceStateChanged += HandleRaceStateChanged;
                _boundFlow.OnRaceFinished += HandleRaceFinished;
                _currentState = _boundFlow.CurrentState;
                _isPaused = _currentState == RaceState.Paused;
            }
        }

        private void BindFeedback(IRacerFeedbackEvents feedback)
        {
            if (ReferenceEquals(_boundFeedback, feedback)) return;

            if (_boundFeedback != null)
            {
                _boundFeedback.OnCollisionImpact -= HandleCollisionImpact;
                _boundFeedback.OnRespawnTriggered -= HandleRespawnTriggered;
            }

            _boundFeedback = feedback;
            if (_boundFeedback != null)
            {
                _boundFeedback.OnCollisionImpact += HandleCollisionImpact;
                _boundFeedback.OnRespawnTriggered += HandleRespawnTriggered;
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
