using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;
using UnityEngine.Audio;

namespace KalyanRush.Presentation.Audio
{
    /// <summary>
    /// Per-scooty procedural audio emitter running on <see cref="SimulationRunner"/> ITickable.
    /// Drives smooth CVT engine pitch/gain, player-only Vefects wind rush, drift tyre screech,
    /// boost ignition + sustain loop, and AI spatialization / nearest-3 voice capping.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ScootyAudioEmitter : MonoBehaviour, ITickable
    {
        private const float EngineIdleGainRatio = 0.22f;
        private const float EngineCruiseGainRatio = 0.65f;
        private const float WindStartSpeedNorm = 0.35f;
        private const float DriftMinSlipAngleDeg = 4f;
        private const float DriftMaxSlipAngleDeg = 24f;

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private bool _isAI;

        private AudioSource _engineSource;
        private AudioSource _driftSource;
        private AudioSource _boostSource;
        private AudioSource _boostIgnitionSource;
        private AudioSource _windSource;

        private bool _sourcesCreated;
        private bool _isRegisteredRunner;
        private bool _isRegisteredManager;
        private bool _isSubscribedMotor;
        private bool _configuredExplicitly;

        private bool _voiceAudible = true;
        private float _voiceDistanceScale = 1f;
        private bool _isRemoteNetworkPeer;
        private bool _remoteIsBoosting;
        private Vector3 _lastRemotePos;
        private bool _hasLastRemotePos;

        private float _currentEnginePitch = 0.78f;
        private float _currentEngineGain;
        private float _currentWindGain;
        private float _currentDriftGain;
        private float _currentBoostGain;

        public bool IsAI => _isAI;

        public void Configure(bool isAI, SimulationRunner runner)
        {
            _configuredExplicitly = true;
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
            }

            EnsureSourcesCreated();
            ApplyRoleConfiguration();

            if (isActiveAndEnabled)
            {
                RegisterWithRunner();
                RegisterWithManager();
            }
        }

        public void SetRemoteNetworkMode(bool isRemote)
        {
            _isRemoteNetworkPeer = isRemote;
            _hasLastRemotePos = false;
            _lastRemotePos = transform.position;
            if (!isRemote)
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

        public void SetVoiceAudible(bool audible, float distanceScale)
        {
            _voiceAudible = audible;
            _voiceDistanceScale = Mathf.Clamp01(distanceScale);

            if (!audible)
            {
                SilenceAll();
            }
        }

        public void SilenceAll()
        {
            _currentEngineGain = 0f;
            _currentWindGain = 0f;
            _currentDriftGain = 0f;
            _currentBoostGain = 0f;

            StopSource(_engineSource);
            StopSource(_driftSource);
            StopSource(_boostSource);
            StopSource(_windSource);
        }

        private void Awake()
        {
            if (_motor == null) _motor = GetComponent<ScootyMotor>();
            if (_simulationRunner == null) _simulationRunner = FindFirstObjectByType<SimulationRunner>();

            EnsureSourcesCreated();
            ApplyRoleConfiguration();
        }

        private void Start()
        {
            // Fallback AI detection so CompetitorSpawner order never misclassifies an AI scooty
            if (!_configuredExplicitly && GetComponent<AIInputProvider>() != null)
            {
                _isAI = true;
                ApplyRoleConfiguration();
            }
            else if (_isAI)
            {
                ApplyRoleConfiguration();
            }
        }

        private void OnEnable()
        {
            if (_motor == null) _motor = GetComponent<ScootyMotor>();
            SubscribeToMotor();
            RegisterWithRunner();
            RegisterWithManager();
        }

        private void OnDisable()
        {
            SilenceAll();
            UnsubscribeFromMotor();
            UnregisterFromRunner();
            UnregisterFromManager();
        }

        private void OnDestroy()
        {
            UnsubscribeFromMotor();
            UnregisterFromRunner();
            UnregisterFromManager();
        }

        public void Tick(float dt)
        {
            AudioManager mgr = AudioManager.Instance;
            if (mgr == null || !mgr.IsAudioUnlocked || AudioListener.pause)
            {
                SilenceAll();
                return;
            }

            if (!_isRemoteNetworkPeer && _motor == null)
            {
                SilenceAll();
                return;
            }

            AudioCueLibrarySO lib = mgr.Library;
            if (lib == null)
            {
                SilenceAll();
                return;
            }

            IRaceFlowState flow = RaceFlowHub.Flow;
            bool isPlayerVictoryShowcase = false;
            if (flow != null)
            {
                RaceState state = flow.CurrentState;
                if (state == RaceState.Home || state == RaceState.Paused)
                {
                    SilenceAll();
                    return;
                }
                if (state == RaceState.Finished)
                {
                    if (_isAI || _isRemoteNetworkPeer)
                    {
                        SilenceAll();
                        return;
                    }
                    ref readonly ScootyTelemetry finT = ref _motor.Telemetry;
                    if (!finT.IsDrifting && finT.SpeedKmh <= 2f)
                    {
                        SilenceAll();
                        return;
                    }
                    isPlayerVictoryShowcase = true;
                }
            }

            if ((_isAI || _isRemoteNetworkPeer) && !_voiceAudible)
            {
                SilenceAll();
                return;
            }

            EnsureMixerRouting(mgr);
            float safeDt = Mathf.Max(0f, dt);

            if (_isRemoteNetworkPeer)
            {
                Vector3 curPos = transform.position;
                float speedMps = 0f;
                if (_hasLastRemotePos && safeDt > 0.0001f)
                {
                    Vector3 delta = curPos - _lastRemotePos;
                    delta.y = 0f;
                    speedMps = delta.magnitude / safeDt;
                }
                _lastRemotePos = curPos;
                _hasLastRemotePos = true;

                float remoteMixScale = (mgr.HasAudioMixer ? 1f : mgr.EffectsFallbackLinear) * _voiceDistanceScale;
                float remoteSpeedNorm = Mathf.Clamp01(speedMps / 34.7f);
                float remoteTargetPitch = Mathf.Lerp(lib.engineIdlePitch, lib.engineTopPitch, Mathf.Pow(remoteSpeedNorm, 0.85f));
                if (_remoteIsBoosting)
                {
                    remoteTargetPitch += lib.engineBoostPitchLift;
                }

                float remoteThrottleGain = Mathf.Lerp(EngineIdleGainRatio, EngineCruiseGainRatio, remoteSpeedNorm);
                if (_remoteIsBoosting)
                {
                    remoteThrottleGain += 0.20f;
                }

                float remoteTargetEngineGain = lib.aiEngineGain * Mathf.Clamp01(remoteThrottleGain) * remoteMixScale;
                _currentEnginePitch = Mathf.Lerp(_currentEnginePitch, remoteTargetPitch, 1f - Mathf.Exp(-10f * safeDt));
                _currentEngineGain = Mathf.MoveTowards(_currentEngineGain, remoteTargetEngineGain, safeDt * 3.5f);
                DriveLoopSource(_engineSource, lib.scootyEngineLoop, _currentEngineGain, _currentEnginePitch);

                _currentDriftGain = 0f;
                StopSource(_driftSource);

                float remoteTargetBoostGain = _remoteIsBoosting ? lib.boostSustainGain * remoteMixScale : 0f;
                float remoteTargetBoostPitch = _remoteIsBoosting ? Mathf.Lerp(0.96f, 1.14f, remoteSpeedNorm) : 0.96f;
                _currentBoostGain = Mathf.MoveTowards(_currentBoostGain, remoteTargetBoostGain, safeDt * 8.0f);
                DriveLoopSource(_boostSource, lib.boostSustainLoop, _currentBoostGain, remoteTargetBoostPitch);
                return;
            }

            ref readonly ScootyTelemetry t = ref _motor.Telemetry;
            bool isWipeout = t.LifeState == ScootyLifeState.Wipeout;

            float mixScale = (mgr.HasAudioMixer ? 1f : mgr.EffectsFallbackLinear) * (_isAI ? _voiceDistanceScale : 1f);

            // 1. Smooth CVT engine pitch & gain (zero multi-gear shifts)
            float speedNorm = Mathf.Clamp01(t.NormalizedSpeed);
            float targetEnginePitch = Mathf.Lerp(lib.engineIdlePitch, lib.engineTopPitch, Mathf.Pow(speedNorm, 0.85f));
            if (t.IsBoosting && !isWipeout)
            {
                targetEnginePitch += lib.engineBoostPitchLift;
            }

            float baseEngineRoleGain = _isAI ? lib.aiEngineGain : lib.playerEngineGain;
            float throttleGain = Mathf.Lerp(EngineIdleGainRatio, EngineCruiseGainRatio, speedNorm);
            if (t.IsBoosting && !isWipeout)
            {
                throttleGain += 0.20f;
            }
            if (isWipeout)
            {
                throttleGain = 0.08f;
                targetEnginePitch = lib.engineIdlePitch * 0.85f;
            }

            float targetEngineGain = baseEngineRoleGain * Mathf.Clamp01(throttleGain) * mixScale * (isPlayerVictoryShowcase ? 0.55f : 1f);
            _currentEnginePitch = Mathf.Lerp(_currentEnginePitch, targetEnginePitch, 1f - Mathf.Exp(-10f * safeDt));
            _currentEngineGain = Mathf.MoveTowards(_currentEngineGain, targetEngineGain, safeDt * 3.5f);
            DriveLoopSource(_engineSource, lib.scootyEngineLoop, _currentEngineGain, _currentEnginePitch);

            // 2. Player-only Vefects wind rush above NormalizedSpeed > 0.35
            if (!_isAI && _windSource != null && _windSource.enabled)
            {
                float windFactor = (!isWipeout && speedNorm > WindStartSpeedNorm)
                    ? Mathf.InverseLerp(WindStartSpeedNorm, 1.0f, speedNorm)
                    : 0f;
                if (t.IsBoosting && !isWipeout)
                {
                    windFactor = Mathf.Min(1.25f, windFactor + 0.2f);
                }

                float targetWindGain = windFactor * lib.windRushMaxGain * mixScale * (isPlayerVictoryShowcase ? 0.5f : 1f);
                float targetWindPitch = Mathf.Lerp(0.88f, 1.18f, Mathf.Clamp01(windFactor));
                _currentWindGain = Mathf.MoveTowards(_currentWindGain, targetWindGain, safeDt * 2.5f);
                DriveLoopSource(_windSource, lib.windRushLoop, _currentWindGain, targetWindPitch);
            }

            // 3. Drift tyre screech crossfade
            float absSlip = Mathf.Abs(t.DriftSlipAngle);
            bool victoryLockedSlide = t.IsVictoryRearLock && t.IsDrifting && t.SpeedKmh > 3f;
            bool driftAudible = !isWipeout && t.IsDrifting && t.IsGrounded && (victoryLockedSlide || absSlip > DriftMinSlipAngleDeg);
            float slipFactor = driftAudible
                ? (victoryLockedSlide
                    ? Mathf.Clamp01(0.45f + speedNorm * 0.75f)
                    : Mathf.InverseLerp(DriftMinSlipAngleDeg, DriftMaxSlipAngleDeg, absSlip) * Mathf.Clamp01(speedNorm * 1.4f))
                : 0f;
            float targetDriftGain = slipFactor * lib.driftScreechMaxGain * mixScale;
            float targetDriftPitch = Mathf.Lerp(0.86f, 1.12f, slipFactor);
            _currentDriftGain = Mathf.MoveTowards(_currentDriftGain, targetDriftGain, safeDt * 6.0f);
            DriveLoopSource(_driftSource, lib.driftScreechLoop, _currentDriftGain, targetDriftPitch);

            // 4. Boost sustain loop
            bool boostAudible = !isWipeout && t.IsBoosting;
            float targetBoostGain = boostAudible ? lib.boostSustainGain * mixScale : 0f;
            float targetBoostPitch = boostAudible ? Mathf.Lerp(0.96f, 1.14f, speedNorm) : 0.96f;
            _currentBoostGain = Mathf.MoveTowards(_currentBoostGain, targetBoostGain, safeDt * 8.0f);
            DriveLoopSource(_boostSource, lib.boostSustainLoop, _currentBoostGain, targetBoostPitch);
        }

        private void HandleBoostStart()
        {
            AudioManager mgr = AudioManager.Instance;
            if (mgr == null || !mgr.IsAudioUnlocked || AudioListener.pause) return;
            if (_isAI && !_voiceAudible) return;

            IRaceFlowState flow = RaceFlowHub.Flow;
            if (flow != null)
            {
                RaceState state = flow.CurrentState;
                if (state == RaceState.Home || state == RaceState.Paused || state == RaceState.Finished) return;
            }

            AudioCueLibrarySO lib = mgr.Library;
            if (lib == null || lib.boostIgnition == null || _boostIgnitionSource == null) return;

            EnsureMixerRouting(mgr);
            float mixScale = (mgr.HasAudioMixer ? 1f : mgr.EffectsFallbackLinear) * (_isAI ? _voiceDistanceScale * 0.7f : 1f);
            _boostIgnitionSource.pitch = _isAI ? 1.04f : 1.0f;
            _boostIgnitionSource.PlayOneShot(lib.boostIgnition, lib.boostIgnitionGain * mixScale);
        }

        private void DriveLoopSource(AudioSource src, AudioClip clip, float gain, float pitch)
        {
            if (src == null || !src.enabled) return;

            if (clip == null || gain <= 0.002f)
            {
                if (src.isPlaying)
                {
                    src.Stop();
                }
                src.volume = 0f;
                return;
            }

            if (!ReferenceEquals(src.clip, clip))
            {
                src.clip = clip;
            }

            src.pitch = Mathf.Clamp(pitch, 0.25f, 2.5f);
            src.volume = Mathf.Clamp(gain, 0f, 1.5f);

            if (!src.isPlaying)
            {
                src.Play();
            }
        }

        private static void StopSource(AudioSource src)
        {
            if (src != null && src.isPlaying)
            {
                src.Stop();
            }
            if (src != null)
            {
                src.volume = 0f;
            }
        }

        private void EnsureSourcesCreated()
        {
            if (_sourcesCreated) return;
            _sourcesCreated = true;

            _engineSource = CreateLoopSource("Audio_ScootyEngine", loop: true);
            _driftSource = CreateLoopSource("Audio_DriftScreech", loop: true);
            _boostSource = CreateLoopSource("Audio_BoostSustain", loop: true);
            _boostIgnitionSource = CreateLoopSource("Audio_BoostIgnition", loop: false);
            _windSource = CreateLoopSource("Audio_WindRush", loop: true);
        }

        private AudioSource CreateLoopSource(string childName, bool loop)
        {
            Transform existing = transform.Find(childName);
            GameObject child = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null)
            {
                child.transform.SetParent(transform, false);
            }

            AudioSource src = child.GetComponent<AudioSource>();
            if (src == null)
            {
                src = child.AddComponent<AudioSource>();
            }

            src.playOnAwake = false;
            src.loop = loop;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 3f;
            src.maxDistance = 55f;
            src.dopplerLevel = 0.25f;
            src.volume = loop ? 0f : 1f;
            return src;
        }

        private void ApplyRoleConfiguration()
        {
            float spatial = _isAI ? 0.85f : 0f;

            if (_engineSource != null) _engineSource.spatialBlend = spatial;
            if (_driftSource != null) _driftSource.spatialBlend = spatial;
            if (_boostSource != null) _boostSource.spatialBlend = spatial;
            if (_boostIgnitionSource != null) _boostIgnitionSource.spatialBlend = spatial;

            if (_windSource != null)
            {
                if (_isAI)
                {
                    _windSource.Stop();
                    _windSource.clip = null;
                    _windSource.enabled = false;
                }
                else
                {
                    _windSource.enabled = true;
                    _windSource.spatialBlend = 0f;
                }
            }
        }

        private void EnsureMixerRouting(AudioManager mgr)
        {
            AudioMixerGroup sfxGroup = mgr.SfxGroup;
            if (sfxGroup == null) return;

            if (_engineSource != null && !ReferenceEquals(_engineSource.outputAudioMixerGroup, sfxGroup))
                _engineSource.outputAudioMixerGroup = sfxGroup;
            if (_driftSource != null && !ReferenceEquals(_driftSource.outputAudioMixerGroup, sfxGroup))
                _driftSource.outputAudioMixerGroup = sfxGroup;
            if (_boostSource != null && !ReferenceEquals(_boostSource.outputAudioMixerGroup, sfxGroup))
                _boostSource.outputAudioMixerGroup = sfxGroup;
            if (_boostIgnitionSource != null && !ReferenceEquals(_boostIgnitionSource.outputAudioMixerGroup, sfxGroup))
                _boostIgnitionSource.outputAudioMixerGroup = sfxGroup;
            if (_windSource != null && _windSource.enabled && !ReferenceEquals(_windSource.outputAudioMixerGroup, sfxGroup))
                _windSource.outputAudioMixerGroup = sfxGroup;
        }

        private void SubscribeToMotor()
        {
            if (_isSubscribedMotor || _motor == null) return;
            _motor.OnBoostStart += HandleBoostStart;
            _isSubscribedMotor = true;
        }

        private void UnsubscribeFromMotor()
        {
            if (!_isSubscribedMotor || _motor == null)
            {
                _isSubscribedMotor = false;
                return;
            }
            _motor.OnBoostStart -= HandleBoostStart;
            _isSubscribedMotor = false;
        }

        private void RegisterWithRunner()
        {
            if (!_isRegisteredRunner && _simulationRunner != null)
            {
                _simulationRunner.Register(this);
                _isRegisteredRunner = true;
            }
        }

        private void UnregisterFromRunner()
        {
            if (_isRegisteredRunner && _simulationRunner != null)
            {
                _simulationRunner.Unregister(this);
                _isRegisteredRunner = false;
            }
        }

        private void RegisterWithManager()
        {
            if (!_isRegisteredManager && AudioManager.Instance != null)
            {
                AudioManager.Instance.RegisterEmitter(this);
                _isRegisteredManager = true;
            }
        }

        private void UnregisterFromManager()
        {
            if (_isRegisteredManager && AudioManager.Instance != null)
            {
                AudioManager.Instance.UnregisterEmitter(this);
                _isRegisteredManager = false;
            }
        }
    }
}
