using KalyanRush.Core;
using KalyanRush.Presentation.VFX;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Scene-level zero-GC camera-perimeter SpeedWind VFX controller and legacy <see cref="PooledVfxLibrary"/> bridge.
    /// Per-scooty drift and boost continuous emitters are owned exclusively by <see cref="ScootyVfxRig"/>,
    /// and exact-contact impacts are owned by <see cref="CollisionVfxRelay"/> + <see cref="VFXPoolManager"/>.
    /// Registered with <see cref="SimulationRunner"/> (no Update/FixedUpdate).
    /// </summary>
    public sealed class RacingVfxController : MonoBehaviour, ITickable
    {
        private const float LightScrapeMaxSpeed = 16f;
        private const float SpeedWindThreshold = 0.35f;
        private const float ScrapeCooldownSeconds = 0.09f;
        private const float HeavyCrashCooldownSeconds = 0.14f;
        private const float EmissionEpsilon = 0.25f;
        private const float AlphaEpsilon = 0.02f;

        [Header("Core Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private PooledVfxLibrary _vfxLibrary;
        [SerializeField] private Camera _targetCamera;
        [SerializeField] private Transform _playerAnchor;

        [Header("Scene Camera-Perimeter Speed Wind")]
        [SerializeField] private ParticleSystem _speedWindVfx;

        [Header("Speed Wind Perimeter Tuning")]
        [SerializeField] private float _windForwardOffset = 7.5f;
        [SerializeField] private float _windMaxRateNormal = 18f;
        [SerializeField] private float _windMaxRateBoost = 42f;
        [SerializeField] private float _windMaxAlphaNormal = 0.26f;
        [SerializeField] private float _windMaxAlphaBoost = 0.56f;
        [SerializeField] private float _windLengthNormal = 3.2f;
        [SerializeField] private float _windLengthBoost = 6.4f;
        [SerializeField] private float _windSpeedNormal = 24f;
        [SerializeField] private float _windSpeedBoost = 46f;
        [SerializeField] private Color _windBaseColor = new Color(0.88f, 0.96f, 1.0f, 1f);

        // Cached modules (zero GC)
        private ParticleSystem.EmissionModule _speedWindEm;
        private ParticleSystem.MainModule _speedWindMain;
        private ParticleSystemRenderer _speedWindRenderer;
        private bool _hasSpeedWind;

        // Event bindings
        private IRaceFlowState _boundFlow;
        private IRacerFeedbackEvents _boundFeedback;
        private bool _isRegistered;
        private bool _modulesCached;

        // Dirty-checked state
        private RaceState _lastRaceState = RaceState.Home;
        private float _lastWindRate = -1f;
        private float _lastWindAlpha = -1f;
        private float _lastWindLength = -1f;
        private float _lastWindSpeed = -1f;
        private float _scrapeCooldownTimer;
        private float _heavyCrashCooldownTimer;

        private void OnEnable()
        {
            CacheModules();

            if (_targetCamera == null)
            {
                _targetCamera = Camera.main;
            }

            if (_vfxLibrary != null && !_vfxLibrary.IsInitialized)
            {
                _vfxLibrary.Initialize();
            }

            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered += HandleFeedbackRegistered;

            BindFlow(RaceFlowHub.Flow);
            BindFeedback(RaceFlowHub.PlayerFeedback);

            RegisterWithRunner();
            StopAndClearContinuousVfx();
        }

        private void OnDisable()
        {
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered -= HandleFeedbackRegistered;

            UnbindFlow();
            UnbindFeedback();
            UnregisterFromRunner();
            StopAndClearContinuousVfx();
        }

        private void CacheModules()
        {
            if (_modulesCached) return;

            _hasSpeedWind = _speedWindVfx != null;
            if (_hasSpeedWind)
            {
                _speedWindEm = _speedWindVfx.emission;
                _speedWindMain = _speedWindVfx.main;
                _speedWindRenderer = _speedWindVfx.GetComponent<ParticleSystemRenderer>();
            }

            _modulesCached = true;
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

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void HandleFeedbackRegistered(IRacerFeedbackEvents feedback)
        {
            BindFeedback(feedback);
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

        private void BindFeedback(IRacerFeedbackEvents feedback)
        {
            if (ReferenceEquals(_boundFeedback, feedback)) return;
            UnbindFeedback();

            _boundFeedback = feedback;
            if (_boundFeedback != null)
            {
                _boundFeedback.OnCollisionImpact += HandleCollisionImpact;
                _boundFeedback.OnRespawnTriggered += HandleRespawnTriggered;

                if (_playerAnchor == null && _boundFeedback is Component comp)
                {
                    _playerAnchor = comp.transform;
                }
            }
        }

        private void UnbindFeedback()
        {
            if (_boundFeedback == null) return;
            _boundFeedback.OnCollisionImpact -= HandleCollisionImpact;
            _boundFeedback.OnRespawnTriggered -= HandleRespawnTriggered;
            _boundFeedback = null;
        }

        public void Tick(float dt)
        {
            if (dt <= 0f) return;

            if (_scrapeCooldownTimer > 0f)
            {
                _scrapeCooldownTimer -= dt;
            }
            if (_heavyCrashCooldownTimer > 0f)
            {
                _heavyCrashCooldownTimer -= dt;
            }

            if (_boundFeedback == null)
            {
                if (RaceFlowHub.PlayerFeedback != null)
                {
                    BindFeedback(RaceFlowHub.PlayerFeedback);
                }
                else
                {
                    SilenceContinuousEmitters();
                    return;
                }
            }

            if (_boundFlow == null && RaceFlowHub.Flow != null)
            {
                BindFlow(RaceFlowHub.Flow);
            }

            RaceState currentState = _boundFlow != null ? _boundFlow.CurrentState : RaceState.Racing;
            bool allowActiveFeedback = currentState == RaceState.Racing;

            float speedNorm = allowActiveFeedback ? Mathf.Clamp01(_boundFeedback.SpeedNormalized) : 0f;
            bool isBoosting = allowActiveFeedback && _boundFeedback.IsBoosting;

            UpdateSpeedWind(speedNorm, isBoosting);
        }

        private void UpdateSpeedWind(float speedNorm, bool isBoosting)
        {
            if (!_hasSpeedWind) return;

            if (_targetCamera == null)
            {
                _targetCamera = Camera.main;
            }

            if (_targetCamera != null)
            {
                Transform camT = _targetCamera.transform;
                Transform windT = _speedWindVfx.transform;
                // Anchor ahead of the camera facing back so donut-shaped streaks rush past viewport edges,
                // keeping the center screen completely clear.
                windT.SetPositionAndRotation(
                    camT.position + camT.forward * _windForwardOffset,
                    Quaternion.LookRotation(-camT.forward, camT.up));
            }

            float speedT = speedNorm <= SpeedWindThreshold
                ? 0f
                : Mathf.Clamp01((speedNorm - SpeedWindThreshold) / (1f - SpeedWindThreshold));

            float targetRate = isBoosting
                ? Mathf.Max(_windMaxRateNormal * speedT, _windMaxRateBoost)
                : _windMaxRateNormal * speedT;

            float targetAlpha = isBoosting
                ? Mathf.Max(_windMaxAlphaNormal * speedT, _windMaxAlphaBoost)
                : _windMaxAlphaNormal * speedT;

            float targetLength = isBoosting
                ? _windLengthBoost
                : Mathf.Lerp(_windLengthNormal * 0.65f, _windLengthNormal, speedT);

            float targetSpeed = isBoosting
                ? _windSpeedBoost
                : Mathf.Lerp(_windSpeedNormal * 0.65f, _windSpeedNormal, speedT);

            if (Mathf.Abs(targetRate - _lastWindRate) > EmissionEpsilon || (targetRate == 0f && _lastWindRate != 0f))
            {
                _speedWindEm.rateOverTime = targetRate;
                _lastWindRate = targetRate;
                if (targetRate > 0f && !_speedWindVfx.isPlaying)
                {
                    _speedWindVfx.Play();
                }
            }

            if (Mathf.Abs(targetAlpha - _lastWindAlpha) > AlphaEpsilon || (targetAlpha == 0f && _lastWindAlpha != 0f))
            {
                Color c = _windBaseColor;
                c.a = targetAlpha;
                _speedWindMain.startColor = c;
                _lastWindAlpha = targetAlpha;
            }

            if (Mathf.Abs(targetSpeed - _lastWindSpeed) > 0.5f)
            {
                _speedWindMain.startSpeed = targetSpeed;
                _lastWindSpeed = targetSpeed;
            }

            if (_speedWindRenderer != null && Mathf.Abs(targetLength - _lastWindLength) > 0.1f)
            {
                _speedWindRenderer.lengthScale = targetLength;
                _lastWindLength = targetLength;
            }
        }

        private void HandleCollisionImpact(Vector3 contactPoint, Vector3 contactNormal, float impactSpeed, bool hitCompetitor)
        {
            // When VFXPoolManager + CollisionVfxRelay are active, CollisionVfxRelay owns exact-contact spawning.
            if (VFXPoolManager.Instance != null || _vfxLibrary == null) return;

            Vector3 safeNormal = contactNormal.sqrMagnitude > 0.0001f ? contactNormal.normalized : Vector3.up;
            Quaternion alignedRot = Quaternion.LookRotation(safeNormal, Vector3.up);

            if (impactSpeed < LightScrapeMaxSpeed)
            {
                if (_scrapeCooldownTimer > 0f) return;
                _scrapeCooldownTimer = ScrapeCooldownSeconds;

                float scrapeScale = hitCompetitor ? 1.1f : Mathf.Lerp(0.75f, 1.15f, Mathf.Clamp01(impactSpeed / LightScrapeMaxSpeed));
                _vfxLibrary.SpawnOneShot(VfxPoolKind.LightScrapeSparks, contactPoint, alignedRot, scrapeScale);
            }
            else
            {
                if (_heavyCrashCooldownTimer > 0f) return;
                _heavyCrashCooldownTimer = HeavyCrashCooldownSeconds;

                float crashScale = Mathf.Lerp(1.0f, 1.35f, Mathf.Clamp01((impactSpeed - LightScrapeMaxSpeed) / 18f));
                _vfxLibrary.SpawnOneShot(VfxPoolKind.HeavyCrashImpact, contactPoint, alignedRot, crashScale);
            }
        }

        private void HandleRespawnTriggered()
        {
            SilenceContinuousEmitters();
            if (VFXPoolManager.Instance != null || _vfxLibrary == null) return;

            Vector3 pos = _playerAnchor != null ? _playerAnchor.position + Vector3.up * 0.6f : transform.position;
            Quaternion rot = _playerAnchor != null ? _playerAnchor.rotation : Quaternion.identity;
            _vfxLibrary.SpawnOneShot(VfxPoolKind.RespawnFlash, pos, rot, 1f);
        }

        private void HandleRaceFinished(RaceResultSummary summary)
        {
            // When VFXPoolManager + ScootyVfxRig are active, ScootyVfxRig owns FinishGateConfetti & victory bursts.
            if (VFXPoolManager.Instance != null || _vfxLibrary == null) return;

            Vector3 basePos = _playerAnchor != null ? _playerAnchor.position : transform.position;
            Quaternion rot = _playerAnchor != null ? _playerAnchor.rotation : Quaternion.identity;

            if (summary.IsPodium)
            {
                float scale = summary.IsVictory ? 1.25f : 1.0f;
                _vfxLibrary.SpawnOneShot(VfxPoolKind.VictoryPodiumConfetti, basePos + Vector3.up * 2.2f, rot, scale);

                if (summary.IsVictory && _playerAnchor != null)
                {
                    _vfxLibrary.SpawnOneShot(
                        VfxPoolKind.VictoryFinishFlare,
                        basePos + _playerAnchor.forward * 1.4f + Vector3.up * 1.3f,
                        rot,
                        1.15f);
                }
            }
            else
            {
                _vfxLibrary.SpawnOneShot(VfxPoolKind.VictoryFinishFlare, basePos + Vector3.up * 1.4f, rot, 1.0f);
            }
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            bool shouldResetPool = newState == RaceState.Home
                || (newState == RaceState.Countdown && _lastRaceState != RaceState.Countdown);

            if (shouldResetPool)
            {
                ResetAllVfx();
            }
            else if (newState == RaceState.Paused)
            {
                SilenceContinuousEmitters();
            }

            _lastRaceState = newState;
        }

        /// <summary>
        /// Stops continuous SpeedWind emitter and despawns all pooled one-shot VFX (clean Home/Restart reset).
        /// </summary>
        public void ResetAllVfx()
        {
            _scrapeCooldownTimer = 0f;
            _heavyCrashCooldownTimer = 0f;
            StopAndClearContinuousVfx();

            if (_vfxLibrary != null)
            {
                _vfxLibrary.DespawnAll();
            }
        }

        public void BindPlayerAnchor(Transform playerAnchor)
        {
            _playerAnchor = playerAnchor;
        }

        private void SilenceContinuousEmitters()
        {
            if (_hasSpeedWind && _lastWindRate != 0f)
            {
                _speedWindEm.rateOverTime = 0f;
                _lastWindRate = 0f;
            }
        }

        private void StopAndClearContinuousVfx()
        {
            _lastWindRate = -1f;
            _lastWindAlpha = -1f;
            _lastWindLength = -1f;
            _lastWindSpeed = -1f;

            if (_hasSpeedWind && _speedWindVfx != null)
            {
                ParticleSystem.EmissionModule em = _speedWindVfx.emission;
                em.rateOverTime = 0f;
                _speedWindVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }
    }
}
