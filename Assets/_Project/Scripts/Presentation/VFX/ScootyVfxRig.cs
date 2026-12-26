using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation.VFX
{
    /// <summary>
    /// Sole owner of per-scooty continuous VFX (boost exhaust flame + cyan holographic pulses/trails
    /// on <c>ExhaustBoostSocket</c>; drift smoke + sparks + <c>DriftSkidTrail</c> on <c>RearWheelContactSocket</c>),
    /// respawn holographic flash, finish-gate confetti (player only), and AI LOD throttling.
    /// Registered with <see cref="SimulationRunner"/> (<see cref="ITickable"/>) — zero Update/FixedUpdate.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ScootyVfxRig : MonoBehaviour, ITickable
    {
        public static readonly Vector3 DefaultExhaustSocketLocalPos = new Vector3(0f, 0.34f, -0.96f);
        public static readonly Vector3 DefaultRearWheelSocketLocalPos = new Vector3(0f, 0.06f, -0.78f);

        private const float DriftMinSpeedKmh = 18f;
        private const float EmissionEpsilon = 0.25f;
        private const float MaxAiEmissionScale = 0.35f;

        [Header("Core Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private Transform _visualPivot;
        [SerializeField] private bool _isAI;

        [Header("VFX Sockets")]
        [SerializeField] private Transform _exhaustBoostSocket;
        [SerializeField] private Transform _rearWheelContactSocket;

        [Header("Exhaust Boost Emitters")]
        [SerializeField] private ParticleSystem _boostFlameVfx;
        [SerializeField] private ParticleSystem _boostHoloPulseVfx;
        [SerializeField] private TrailRenderer _boostHoloTrail;

        [Header("Rear Wheel Drift Emitters")]
        [SerializeField] private ParticleSystem _driftSmokeVfx;
        [SerializeField] private ParticleSystem _driftSparksVfx;
        [SerializeField] private TrailRenderer _driftSkidTrail;

        [Header("Boost & Drift Rates")]
        [SerializeField] private float _boostFlameRate = 48f;
        [SerializeField] private int _boostStartBurstCount = 16;
        [SerializeField] private float _boostHoloPulseRate = 14f;
        [SerializeField] private float _boostHoloPoolInterval = 0.22f;
        [SerializeField] private float _driftSmokeMaxRate = 38f;
        [SerializeField] private float _driftSparksMaxRate = 32f;

        [Header("AI LOD Budget")]
        [Range(0.10f, MaxAiEmissionScale)]
        [SerializeField] private float _aiEmissionScale = 0.30f;

        // Cached ParticleSystem modules (zero GC)
        private ParticleSystem.EmissionModule _boostFlameEm;
        private ParticleSystem.EmissionModule _boostHoloEm;
        private ParticleSystem.EmissionModule _driftSmokeEm;
        private ParticleSystem.MainModule _driftSmokeMain;
        private ParticleSystem.ShapeModule _driftSmokeShape;
        private ParticleSystem.EmissionModule _driftSparksEm;
        private ParticleSystem.ShapeModule _driftSparksShape;

        private bool _hasBoostFlame;
        private bool _hasBoostHoloPulse;
        private bool _hasDriftSmoke;
        private bool _hasDriftSparks;
        private bool _modulesCached;

        private IRaceFlowState _boundFlow;
        private RaceState _lastRaceState = RaceState.Home;
        private ScootyLifeState _prevLifeState = ScootyLifeState.Driving;
        private int _scootyGhostedLayer = -1;

        private bool _isRegistered;
        private bool _isMotorBound;
        private bool _wasBoosting;
        private bool _lastSkidEmitting;
        private bool _lastHoloTrailEmitting;
        private bool _finishConfettiSpawned;
        private float _boostHoloPulseTimer;
        private bool _isRemoteNetworkPeer;
        private bool _remoteIsBoosting;

        private float _lastBoostFlameRate = -1f;
        private float _lastBoostHoloRate = -1f;
        private float _lastDriftSmokeRate = -1f;
        private float _lastDriftSparksRate = -1f;

        public bool IsAI => _isAI;
        public Transform ExhaustBoostSocket => _exhaustBoostSocket;
        public Transform RearWheelContactSocket => _rearWheelContactSocket;

        public void Configure(bool isAI, SimulationRunner runner)
        {
            _isAI = isAI;
            if (!isAI)
            {
                _isRemoteNetworkPeer = false;
                _remoteIsBoosting = false;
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

            ApplyAiLodVisibility();
        }

        public void SetRemoteNetworkMode(bool isRemote)
        {
            _isRemoteNetworkPeer = isRemote;
            if (isRemote)
            {
                _isAI = true;
                ApplyAiLodVisibility();
            }
            else
            {
                _remoteIsBoosting = false;
            }
        }

        public void SetRemoteBoosting(bool isBoosting)
        {
            bool wasBoosting = _remoteIsBoosting;
            _remoteIsBoosting = isBoosting;
            if (_isRemoteNetworkPeer && isBoosting && !wasBoosting)
            {
                HandleBoostStart();
            }
        }

        private void Awake()
        {
            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            }
            if (_motor == null)
            {
                _motor = GetComponent<ScootyMotor>();
            }
            if (_visualPivot == null)
            {
                Transform vp = FindDeepChild(transform, "VisualPivot");
                _visualPivot = vp != null ? vp : transform;
            }

            _scootyGhostedLayer = LayerMask.NameToLayer("ScootyGhosted");
            ResolveSocketsAndEmitters();
            CacheModules();
            ApplyAiLodVisibility();
        }

        private void Start()
        {
            if (!_isAI && GetComponent<AIInputProvider>() != null)
            {
                Configure(true, _simulationRunner);
            }
        }

        private void OnEnable()
        {
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            BindFlow(RaceFlowHub.Flow);
            BindMotorEvents();
            RegisterWithRunner();
            StopAndClearAllContinuous();
        }

        private void OnDisable()
        {
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            UnbindFlow();
            UnbindMotorEvents();
            UnregisterFromRunner();
            StopAndClearAllContinuous();
        }

        public void Tick(float dt)
        {
            if (dt <= 0f) return;

            if (_boundFlow == null && RaceFlowHub.Flow != null)
            {
                BindFlow(RaceFlowHub.Flow);
            }

            RaceState state = _boundFlow != null ? _boundFlow.CurrentState : RaceState.Racing;
            float safeDt = dt > 0.05f ? 0.05f : dt;
            float aiScale = _isAI ? Mathf.Clamp(_aiEmissionScale, 0.10f, MaxAiEmissionScale) : 1f;

            if (_isRemoteNetworkPeer)
            {
                if (state != RaceState.Racing)
                {
                    SilenceContinuousEmitters();
                    return;
                }

                UpdateBoostEmitters(_remoteIsBoosting, aiScale, safeDt);
                UpdateDriftEmitters(false, 0f, 0f, aiScale, false);
                _wasBoosting = _remoteIsBoosting;
                return;
            }

            if (_motor == null) return;

            ref readonly ScootyTelemetry t = ref _motor.Telemetry;
            if (_prevLifeState == ScootyLifeState.Wipeout && t.LifeState != ScootyLifeState.Wipeout)
            {
                ClearTrails();
            }
            _prevLifeState = t.LifeState;

            bool isVictoryShowcase = !_isAI && state == RaceState.Finished && (t.IsDrifting || t.SpeedKmh > DriftMinSpeedKmh);
            bool allowActive = (state == RaceState.Racing || isVictoryShowcase) && t.LifeState != ScootyLifeState.Wipeout;

            if (!allowActive)
            {
                SilenceContinuousEmitters();
                return;
            }

            bool isBoosting = !isVictoryShowcase && t.IsBoosting;
            UpdateBoostEmitters(isBoosting, aiScale, safeDt);

            bool isDrifting = t.IsDrifting && t.IsGrounded && t.SpeedKmh > (isVictoryShowcase ? 3.0f : DriftMinSpeedKmh);
            float speedNorm = Mathf.Clamp01(t.NormalizedSpeed);
            UpdateDriftEmitters(isDrifting, speedNorm, t.DriftSlipAngle, aiScale, isVictoryShowcase || t.IsVictoryRearLock);

            _wasBoosting = isBoosting;
        }

        /// <summary>
        /// Stops continuous emitters and clears skid/holo trails cleanly (Home/Countdown/Respawn).
        /// </summary>
        public void StopAndClearAllContinuous()
        {
            SilenceContinuousEmitters();
            ClearTrails();

            if (_hasBoostFlame && _boostFlameVfx != null)
            {
                _boostFlameVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            if (_hasBoostHoloPulse && _boostHoloPulseVfx != null)
            {
                _boostHoloPulseVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            if (_hasDriftSmoke && _driftSmokeVfx != null)
            {
                _driftSmokeVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            if (_hasDriftSparks && _driftSparksVfx != null)
            {
                _driftSparksVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            _lastBoostFlameRate = -1f;
            _lastBoostHoloRate = -1f;
            _lastDriftSmokeRate = -1f;
            _lastDriftSparksRate = -1f;
            _wasBoosting = false;
            _boostHoloPulseTimer = 0f;
        }

        private void UpdateBoostEmitters(bool isBoosting, float aiScale, float dt)
        {
            float targetFlameRate = isBoosting ? _boostFlameRate * aiScale : 0f;
            ApplyEmissionRate(_boostFlameVfx, _hasBoostFlame, ref _boostFlameEm, targetFlameRate, ref _lastBoostFlameRate);

            if (_isAI)
            {
                ApplyEmissionRate(_boostHoloPulseVfx, _hasBoostHoloPulse, ref _boostHoloEm, 0f, ref _lastBoostHoloRate);
                SetBoostHoloTrailEmitting(false);
                return;
            }

            float targetHoloRate = isBoosting ? _boostHoloPulseRate : 0f;
            ApplyEmissionRate(_boostHoloPulseVfx, _hasBoostHoloPulse, ref _boostHoloEm, targetHoloRate, ref _lastBoostHoloRate);
            SetBoostHoloTrailEmitting(isBoosting);

            if (isBoosting)
            {
                _boostHoloPulseTimer -= dt;
                if (!_wasBoosting || _boostHoloPulseTimer <= 0f)
                {
                    _boostHoloPulseTimer = _boostHoloPoolInterval;
                    SpawnExhaustHoloPulse();
                }
            }
            else
            {
                _boostHoloPulseTimer = 0f;
            }
        }

        private void UpdateDriftEmitters(bool isDrifting, float speedNorm, float driftSlipAngle, float aiScale, bool forceShowcaseJuice = false)
        {
            float boost = forceShowcaseJuice ? 1.35f : 1f;
            float smokeRate = isDrifting ? Mathf.Lerp(26f, _driftSmokeMaxRate, speedNorm) * aiScale * boost : 0f;
            float sparkRate = (isDrifting && (forceShowcaseJuice || Mathf.Abs(driftSlipAngle) > 5f || speedNorm > 0.42f))
                ? Mathf.Lerp(16f, _driftSparksMaxRate, speedNorm) * aiScale * boost
                : 0f;

            if (isDrifting)
            {
                float kickSide = driftSlipAngle >= 0f ? -1f : 1f;
                Vector3 sprayRot = new Vector3(-18f, 180f + kickSide * 22f, 0f);
                if (_hasDriftSmoke)
                {
                    _driftSmokeMain.startSize = Mathf.Lerp(0.65f, 1.25f, speedNorm) * (forceShowcaseJuice ? 1.15f : 1f);
                    _driftSmokeShape.rotation = sprayRot;
                }
                if (_hasDriftSparks)
                {
                    _driftSparksShape.rotation = sprayRot;
                }
            }

            ApplyEmissionRate(_driftSmokeVfx, _hasDriftSmoke, ref _driftSmokeEm, smokeRate, ref _lastDriftSmokeRate);
            ApplyEmissionRate(_driftSparksVfx, _hasDriftSparks, ref _driftSparksEm, sparkRate, ref _lastDriftSparksRate);
            SetDriftSkidTrailEmitting(isDrifting && !_isAI);
        }

        private void SilenceContinuousEmitters()
        {
            ApplyEmissionRate(_boostFlameVfx, _hasBoostFlame, ref _boostFlameEm, 0f, ref _lastBoostFlameRate);
            ApplyEmissionRate(_boostHoloPulseVfx, _hasBoostHoloPulse, ref _boostHoloEm, 0f, ref _lastBoostHoloRate);
            ApplyEmissionRate(_driftSmokeVfx, _hasDriftSmoke, ref _driftSmokeEm, 0f, ref _lastDriftSmokeRate);
            ApplyEmissionRate(_driftSparksVfx, _hasDriftSparks, ref _driftSparksEm, 0f, ref _lastDriftSparksRate);
            SetBoostHoloTrailEmitting(false);
            SetDriftSkidTrailEmitting(false);
            _wasBoosting = false;
            _boostHoloPulseTimer = 0f;
        }

        private void ClearTrails()
        {
            SetDriftSkidTrailEmitting(false);
            if (_driftSkidTrail != null)
            {
                _driftSkidTrail.Clear();
            }

            SetBoostHoloTrailEmitting(false);
            if (_boostHoloTrail != null)
            {
                _boostHoloTrail.Clear();
            }
        }

        private void SetDriftSkidTrailEmitting(bool emitting)
        {
            if (_driftSkidTrail == null) return;
            if (emitting != _lastSkidEmitting)
            {
                _lastSkidEmitting = emitting;
                _driftSkidTrail.emitting = emitting;
            }
        }

        private void SetBoostHoloTrailEmitting(bool emitting)
        {
            if (_boostHoloTrail == null) return;
            if (emitting != _lastHoloTrailEmitting)
            {
                _lastHoloTrailEmitting = emitting;
                _boostHoloTrail.emitting = emitting;
            }
        }

        private void SpawnExhaustHoloPulse()
        {
            if (VFXPoolManager.Instance == null) return;

            Vector3 pos = _exhaustBoostSocket != null
                ? _exhaustBoostSocket.position
                : transform.TransformPoint(DefaultExhaustSocketLocalPos);
            Quaternion rot = _exhaustBoostSocket != null
                ? Quaternion.LookRotation(-_exhaustBoostSocket.forward, Vector3.up)
                : Quaternion.LookRotation(-transform.forward, Vector3.up);

            VFXPoolManager.Instance.Spawn(ExtendedVfxKind.BoostHoloPulse, pos, rot, 1f, _isAI);
        }

        private void HandleBoostStart()
        {
            if (_boundFlow != null && _boundFlow.CurrentState != RaceState.Racing)
            {
                return;
            }

            if (_isAI)
            {
                if (_hasBoostFlame && _boostFlameVfx != null)
                {
                    int aiBurst = Mathf.Max(2, Mathf.RoundToInt(_boostStartBurstCount * _aiEmissionScale));
                    _boostFlameVfx.Emit(aiBurst);
                }
                return;
            }

            if (_hasBoostFlame && _boostFlameVfx != null)
            {
                _boostFlameVfx.Emit(_boostStartBurstCount);
            }
            if (_hasBoostHoloPulse && _boostHoloPulseVfx != null)
            {
                _boostHoloPulseVfx.Emit(6);
            }

            SpawnExhaustHoloPulse();
            _boostHoloPulseTimer = _boostHoloPoolInterval;
        }

        private void HandleRespawnComplete()
        {
            // ScootyMotor invokes OnRespawnComplete BEFORE UpdateTelemetry() runs, so Telemetry.LifeState
            // is still stale here. On teleport, ScootyMotor has already switched gameObject.layer to
            // ScootyGhosted; when ghost invulnerability expires, it switches back to Scooty.
            bool isTeleport = _scootyGhostedLayer >= 0
                ? gameObject.layer == _scootyGhostedLayer
                : (_motor == null || _motor.Telemetry.LifeState != ScootyLifeState.RespawnInvulnerable);
            if (!isTeleport)
            {
                return;
            }

            StopAndClearAllContinuous();

            Vector3 pos = transform.position + Vector3.up * 0.6f;
            Quaternion rot = transform.rotation;
            VFXPoolManager.Instance?.Spawn(ExtendedVfxKind.RespawnFlash, pos, rot, 1f, _isAI);

            if (!_isAI)
            {
                AudioManager.Instance?.PlayRaceSfx(AudioManager.RaceSfxType.RespawnChime);
            }
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            if (newState == RaceState.Home || (newState == RaceState.Countdown && _lastRaceState != RaceState.Countdown))
            {
                _finishConfettiSpawned = false;
                StopAndClearAllContinuous();
            }
            else if (newState == RaceState.Paused || newState == RaceState.Finished)
            {
                SilenceContinuousEmitters();
            }

            _lastRaceState = newState;
        }

        private void HandleRaceFinished(RaceResultSummary summary)
        {
            SilenceContinuousEmitters();
            TrySpawnFinishGateConfetti(summary.IsPodium, summary.IsVictory);
        }

        private void TrySpawnFinishGateConfetti(bool isPodium, bool isVictory)
        {
            if (_isAI || _finishConfettiSpawned || VFXPoolManager.Instance == null)
            {
                return;
            }

            _finishConfettiSpawned = true;
            Vector3 basePos = transform.position;
            Quaternion rot = transform.rotation;

            Vector3 gatePos = basePos + transform.forward * 3.5f + Vector3.up * 2.6f;
            VFXPoolManager.Instance.Spawn(ExtendedVfxKind.FinishGateConfetti, gatePos, rot, 1.15f, isAI: false);

            if (isPodium)
            {
                float podiumScale = isVictory ? 1.25f : 1.0f;
                VFXPoolManager.Instance.Spawn(
                    ExtendedVfxKind.VictoryPodiumConfetti,
                    basePos + Vector3.up * 2.2f,
                    rot,
                    podiumScale,
                    isAI: false);

                if (isVictory)
                {
                    VFXPoolManager.Instance.Spawn(
                        ExtendedVfxKind.VictoryFinishFlare,
                        basePos + transform.forward * 1.4f + Vector3.up * 1.3f,
                        rot,
                        1.15f,
                        isAI: false);
                }
            }
        }

        private void ApplyAiLodVisibility()
        {
            if (_boostHoloTrail != null)
            {
                _boostHoloTrail.emitting = false;
                _boostHoloTrail.Clear();
                _boostHoloTrail.enabled = !_isAI;
            }
            if (_driftSkidTrail != null)
            {
                if (_isAI)
                {
                    _driftSkidTrail.emitting = false;
                    _driftSkidTrail.Clear();
                }
                _driftSkidTrail.enabled = !_isAI;
            }
        }

        private void ResolveSocketsAndEmitters()
        {
            if (_exhaustBoostSocket == null)
            {
                _exhaustBoostSocket = FindDeepChild(transform, "ExhaustBoostSocket");
            }
            if (_rearWheelContactSocket == null)
            {
                _rearWheelContactSocket = FindDeepChild(transform, "RearWheelContactSocket");
            }

            if (_boostFlameVfx == null)
            {
                _boostFlameVfx = FindChildParticleSystem(_exhaustBoostSocket, "VFX_BoostFlame")
                    ?? FindDeepChildComponent<ParticleSystem>(transform, "VFX_BoostFlame");
            }
            if (_boostHoloPulseVfx == null)
            {
                _boostHoloPulseVfx = FindChildParticleSystem(_exhaustBoostSocket, "VFX_BoostHoloPulse")
                    ?? FindChildParticleSystem(_exhaustBoostSocket, "VFX_BoostHoloTrail")
                    ?? FindDeepChildComponent<ParticleSystem>(transform, "VFX_BoostHoloPulse")
                    ?? FindDeepChildComponent<ParticleSystem>(transform, "VFX_BoostHoloTrail");
            }
            if (_boostHoloTrail == null)
            {
                _boostHoloTrail = FindDeepChildComponent<TrailRenderer>(_exhaustBoostSocket, "BoostHoloTrail")
                    ?? FindDeepChildComponent<TrailRenderer>(_exhaustBoostSocket, "VFX_BoostHoloTrail")
                    ?? FindDeepChildComponent<TrailRenderer>(transform, "BoostHoloTrail")
                    ?? FindDeepChildComponent<TrailRenderer>(transform, "VFX_BoostHoloTrail");
            }

            if (_driftSmokeVfx == null)
            {
                _driftSmokeVfx = FindChildParticleSystem(_rearWheelContactSocket, "VFX_DriftSmoke")
                    ?? FindDeepChildComponent<ParticleSystem>(transform, "VFX_DriftSmoke");
            }
            if (_driftSparksVfx == null)
            {
                _driftSparksVfx = FindChildParticleSystem(_rearWheelContactSocket, "VFX_DriftSparks")
                    ?? FindDeepChildComponent<ParticleSystem>(transform, "VFX_DriftSparks");
            }
            if (_driftSkidTrail == null)
            {
                _driftSkidTrail = FindDeepChildComponent<TrailRenderer>(_rearWheelContactSocket, "DriftSkidTrail")
                    ?? FindDeepChildComponent<TrailRenderer>(transform, "DriftSkidTrail");
            }
        }

        private void CacheModules()
        {
            if (_modulesCached) return;

            _hasBoostFlame = _boostFlameVfx != null;
            if (_hasBoostFlame)
            {
                _boostFlameEm = _boostFlameVfx.emission;
            }

            _hasBoostHoloPulse = _boostHoloPulseVfx != null;
            if (_hasBoostHoloPulse)
            {
                _boostHoloEm = _boostHoloPulseVfx.emission;
            }

            _hasDriftSmoke = _driftSmokeVfx != null;
            if (_hasDriftSmoke)
            {
                _driftSmokeEm = _driftSmokeVfx.emission;
                _driftSmokeMain = _driftSmokeVfx.main;
                _driftSmokeShape = _driftSmokeVfx.shape;
            }

            _hasDriftSparks = _driftSparksVfx != null;
            if (_hasDriftSparks)
            {
                _driftSparksEm = _driftSparksVfx.emission;
                _driftSparksShape = _driftSparksVfx.shape;
            }

            _modulesCached = true;
        }

        private static void ApplyEmissionRate(
            ParticleSystem ps,
            bool hasPs,
            ref ParticleSystem.EmissionModule em,
            float targetRate,
            ref float lastRate)
        {
            if (!hasPs || ps == null) return;

            if (Mathf.Abs(targetRate - lastRate) > EmissionEpsilon || (targetRate == 0f && lastRate != 0f))
            {
                em.rateOverTime = targetRate;
                lastRate = targetRate;

                if (targetRate > 0f && !ps.isPlaying)
                {
                    ps.Play();
                }
            }
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_boundFlow, flow)) return;
            UnbindFlow();

            _boundFlow = flow;
            if (_boundFlow != null)
            {
                _boundFlow.OnRaceStateChanged += HandleRaceStateChanged;
                _boundFlow.OnRaceFinished += HandleRaceFinished;
                _lastRaceState = _boundFlow.CurrentState;
            }
        }

        private void UnbindFlow()
        {
            if (_boundFlow == null) return;
            _boundFlow.OnRaceStateChanged -= HandleRaceStateChanged;
            _boundFlow.OnRaceFinished -= HandleRaceFinished;
            _boundFlow = null;
        }

        private void BindMotorEvents()
        {
            if (_isMotorBound || _motor == null) return;
            _motor.OnBoostStart += HandleBoostStart;
            _motor.OnRespawnComplete += HandleRespawnComplete;
            _isMotorBound = true;
        }

        private void UnbindMotorEvents()
        {
            if (!_isMotorBound || _motor == null)
            {
                _isMotorBound = false;
                return;
            }

            _motor.OnBoostStart -= HandleBoostStart;
            _motor.OnRespawnComplete -= HandleRespawnComplete;
            _isMotorBound = false;
        }

        private void RegisterWithRunner()
        {
            if (_isRegistered || _simulationRunner == null) return;
            _simulationRunner.Register(this);
            _isRegistered = true;
        }

        private void UnregisterFromRunner()
        {
            if (!_isRegistered || _simulationRunner == null) return;
            _simulationRunner.Unregister(this);
            _isRegistered = false;
        }

        private static ParticleSystem FindChildParticleSystem(Transform parent, string name)
        {
            if (parent == null) return null;
            Transform child = FindDeepChild(parent, name);
            return child != null ? child.GetComponent<ParticleSystem>() : null;
        }

        private static T FindDeepChildComponent<T>(Transform parent, string name) where T : Component
        {
            if (parent == null) return null;
            Transform child = FindDeepChild(parent, name);
            return child != null ? child.GetComponent<T>() : null;
        }

        private static Transform FindDeepChild(Transform parent, string childName)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (c.name == childName) return c;
                Transform nested = FindDeepChild(c, childName);
                if (nested != null) return nested;
            }
            return null;
        }
    }
}
