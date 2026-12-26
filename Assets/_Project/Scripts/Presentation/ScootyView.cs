using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Drives visual chassis lean, impact balance wobble, fast wipeout tip-over,
    /// MaterialPropertyBlock ghost shield pulse, and smooth chase camera from ScootyMotor telemetry.
    /// </summary>
    public sealed class ScootyView : MonoBehaviour, ITickable
    {
        private const float DriftFrontPivotZ = 0.60f;
        private const float WipeoutTipDuration = 0.22f;
        private const float WipeoutRollAngleDeg = 80f;
        private const float WipeoutDropOffsetY = -0.24f;
        private const float BalanceWobbleFreqCycles = 5.0f;
        private const float WheelSpinDegPerMeter = 360f / (2f * Mathf.PI * 0.22f);
        private const float RespawnBlinkHz = 13f;
        private const float RespawnPulseRadPerSec = 26f;
        private const float MaxFadeAlpha = 0.42f;
        private const float PostRespawnFadeOutDuration = 0.18f;
        private static readonly int BaseColorShaderId = Shader.PropertyToID("_BaseColor");
        private static readonly Color GhostShieldColor = new Color(0.45f, 0.96f, 1.0f, 1f);

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private Transform _visualPivot;
        [SerializeField] private Transform _steeringPivot;
        [SerializeField] private Transform _frontWheel;
        [SerializeField] private Transform _rearWheel;
        [SerializeField] private TrailRenderer _driftSkidTrail;
        [SerializeField] private Camera _chaseCamera;
        [SerializeField] private Image _wipeoutFadeImage;

        [Header("Lean & Drift Visual Tuning")]
        [SerializeField] private float _leanVisualSmooth = 14f;
        [SerializeField] private float _slipVisualSmooth = 14f;

        [Header("Particle VFX")]
        [SerializeField] private ParticleSystem _rideDustVfx;
        [SerializeField] private ParticleSystem _driftSmokeVfx;
        [SerializeField] private ParticleSystem _driftSparksVfx;
        [SerializeField] private ParticleSystem _boostFlameVfx;
        [SerializeField] private ParticleSystem _boostWindVfx;
        [SerializeField] private ParticleSystem _crashSparksVfx;
        [SerializeField] private ParticleSystem _crashDustVfx;
        [SerializeField] private ParticleSystem _wipeoutScrapeSparksVfx;

        [Header("Wind VFX - URP Package")]
        [SerializeField] private ParticleSystem _cityWindTrailsVfx;
        [SerializeField] private ParticleSystem _cityWindDustVfx;
        [SerializeField] private ParticleSystem _boostWindFastTrailsVfx;
        [SerializeField] private ParticleSystem _boostWindFastFlowsVfx;

        [Header("Integration Flags")]
        [SerializeField] private bool _legacyCameraJuiceEnabled = false;
        [SerializeField] private bool _legacyVfxEnabled = false;

        [Header("Chase Camera")]
        [SerializeField] private Vector3 _cameraOffset = new Vector3(0f, 2.55f, -5.8f);
        [SerializeField] private float _lookAheadDistance = 3.5f;
        [SerializeField] private float _lookHeightOffset = 1.05f;
        [SerializeField] private float _verticalFollowDamping = 12f;
        [SerializeField] private float _yawFollowSpeed = 9.5f;
        [SerializeField] private float _baseFov = 60f;
        [SerializeField] private float _topSpeedFov = 66f;
        [SerializeField] private float _boostFov = 72.5f;
        [SerializeField] private float _fovLerpSpeed = 6.5f;

        private MeshRenderer[] _cachedRenderers;
        private Color[] _cachedBaseColors;
        private bool[] _cachedHasBaseColor;
        private MaterialPropertyBlock _ghostPropertyBlock;

        private bool _isRegistered;
        private bool _isMotorBound;
        private ScootyMotor _boundMotor;
        private bool _cameraInitialized;
        private bool _wasGhostActive;
        private bool _lastBlinkVisible = true;
        private bool _lastSkidEmitting;
        private float _smoothedLean;
        private float _smoothedSlip;
        private float _smoothedCamYaw;
        private float _wheelSpinAngle;
        private float _blinkClock;
        private ScootyLifeState _prevLifeState;
        private Vector3 _smoothedTargetPos;

        // Balance-save wobble & fast wipeout animation state (zero GC float timers)
        private float _wobbleElapsed = 1f;
        private float _wobbleDuration = 0.35f;
        private float _wobblePeakDeg;
        private float _wipeoutAnimElapsed;
        private float _wipeoutSide = 1f;
        private float _camShakeTimer;
        private float _camShakeDuration = 0.25f;
        private float _camShakeMagnitude;
        private float _postRespawnFadeTimer;
        private float _currentFadeAlpha;

        // Cached ParticleSystem modules & dirty-checked rates (Zero GC)
        private ParticleSystem.EmissionModule _rideDustEm;
        private ParticleSystem.MainModule _rideDustMain;
        private ParticleSystem.EmissionModule _driftSmokeEm;
        private ParticleSystem.MainModule _driftSmokeMain;
        private ParticleSystem.ShapeModule _driftSmokeShape;
        private ParticleSystem.EmissionModule _driftSparksEm;
        private ParticleSystem.ShapeModule _driftSparksShape;
        private ParticleSystem.EmissionModule _boostFlameEm;
        private ParticleSystem.EmissionModule _boostWindEm;
        private ParticleSystem.MainModule _boostWindMain;
        private ParticleSystem.EmissionModule _wipeoutScrapeEm;
        private ParticleSystem.EmissionModule _cityWindTrailsEm;
        private ParticleSystem.MainModule _cityWindTrailsMain;
        private ParticleSystem.EmissionModule _cityWindDustEm;
        private ParticleSystem.EmissionModule _boostWindFastTrailsEm;
        private ParticleSystem.MainModule _boostWindFastTrailsMain;
        private ParticleSystem.EmissionModule _boostWindFastFlowsEm;
        private ParticleSystem.MainModule _boostWindFastFlowsMain;

        private float _lastRideDustRate = -1f;
        private float _lastDriftSmokeRate = -1f;
        private float _lastDriftSparksRate = -1f;
        private float _lastBoostFlameRate = -1f;
        private float _lastBoostWindRate = -1f;
        private float _lastWipeoutScrapeRate = -1f;
        private float _lastCityWindTrailsRate = -1f;
        private float _lastCityWindDustRate = -1f;
        private float _lastBoostWindFastTrailsRate = -1f;
        private float _lastBoostWindFastFlowsRate = -1f;
        private bool _wasGrounded = true;
        private bool _wasMiniTurboActive;
        private float _airborneTime;
        private float _landingDipTimer;
        private float _boostPullback;

        public float BaseFov => _baseFov;
        public Transform VisualPivot => _visualPivot;

        /// <summary>
        /// Applies one of the 4 persistent camera presets (Low / Normal / High / Roof) immediately.
        /// Zero-GC, called by <see cref="GameSettingsApplier"/> on Settings change or [C] key press.
        /// </summary>
        public void ApplyCameraPreset(CameraViewPreset preset)
        {
            switch (preset)
            {
                case CameraViewPreset.Low:
                    _cameraOffset = new Vector3(0f, 1.55f, -4.6f);
                    _lookAheadDistance = 4.5f;
                    _lookHeightOffset = 0.85f;
                    _baseFov = 64f;
                    break;
                case CameraViewPreset.Normal:
                    _cameraOffset = new Vector3(0f, 2.55f, -5.8f);
                    _lookAheadDistance = 3.5f;
                    _lookHeightOffset = 1.05f;
                    _baseFov = 60f;
                    break;
                case CameraViewPreset.High:
                    _cameraOffset = new Vector3(0f, 3.65f, -7.2f);
                    _lookAheadDistance = 4.0f;
                    _lookHeightOffset = 0.90f;
                    _baseFov = 58f;
                    break;
                case CameraViewPreset.Roof:
                    _cameraOffset = new Vector3(0f, 1.65f, -0.35f);
                    _lookAheadDistance = 8.5f;
                    _lookHeightOffset = 1.25f;
                    _baseFov = 68f;
                    break;
            }
            _topSpeedFov = _baseFov + 6f;
            _boostFov = _baseFov + 12.5f;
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
            if (_chaseCamera == null)
            {
                _chaseCamera = Camera.main;
            }

            _ghostPropertyBlock = new MaterialPropertyBlock();
            AutoResolveVfxReferences();
            CacheVfxModules();
            CacheVisualRenderers();
            ApplyFadeOverlayAlpha(0f);
        }

        public void GetDesiredGameplayCameraPose(out Vector3 pos, out Quaternion rot, out float fov)
        {
            Transform target = _motor != null ? _motor.transform : transform;
            Vector3 targetPos = target.position;
            Quaternion camYawRot = Quaternion.Euler(0f, target.eulerAngles.y, 0f);
            pos = targetPos + camYawRot * _cameraOffset;
            Vector3 lookTarget = targetPos + (camYawRot * Vector3.forward) * _lookAheadDistance + Vector3.up * _lookHeightOffset;
            Vector3 lookDir = lookTarget - pos;
            rot = lookDir.sqrMagnitude > 0.001f ? Quaternion.LookRotation(lookDir, Vector3.up) : target.rotation;
            fov = _baseFov;
        }

        public void Initialize(SimulationRunner runner, ScootyMotor motor, Camera chaseCamera)
        {
            if (motor != _motor)
            {
                UnbindMotorEvents();
                _motor = motor;
                if (_motor != null && isActiveAndEnabled)
                {
                    BindMotorEvents();
                }
            }
            _chaseCamera = chaseCamera;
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
            BindMotorEvents();
            RegisterWithRunner();
        }

        private void OnDisable()
        {
            _blinkClock = 0f;
            ResetGhostVisuals();
            ApplyFadeOverlayAlpha(0f);
            StopAllVfx();
            UnbindMotorEvents();
            UnregisterFromRunner();
        }

        private void BindMotorEvents()
        {
            if (_motor == null || (_isMotorBound && _boundMotor == _motor)) return;
            UnbindMotorEvents();

            _motor.OnBearableImpact += HandleBearableImpact;
            _motor.OnWipeout += HandleWipeout;
            _motor.OnRespawnComplete += HandleRespawnComplete;
            _motor.OnBoostStart += HandleBoostStart;
            _boundMotor = _motor;
            _isMotorBound = true;
        }

        private void UnbindMotorEvents()
        {
            if (!_isMotorBound || _boundMotor == null) return;

            _boundMotor.OnBearableImpact -= HandleBearableImpact;
            _boundMotor.OnWipeout -= HandleWipeout;
            _boundMotor.OnRespawnComplete -= HandleRespawnComplete;
            _boundMotor.OnBoostStart -= HandleBoostStart;
            _boundMotor = null;
            _isMotorBound = false;
        }

        private void HandleBoostStart()
        {
            if (!_legacyVfxEnabled) return;

            if (_boostFlameVfx != null)
            {
                _boostFlameVfx.Emit(16);
            }
            if (_boostWindFastFlowsVfx != null)
            {
                _boostWindFastFlowsVfx.Emit(4);
            }
        }

        private void HandleBearableImpact(float normalizedIntensity, Vector3 hitPoint)
        {
            Vector3 toHit = hitPoint - transform.position;
            float sideSign = Vector3.Dot(toHit, transform.right) >= 0f ? -1f : 1f;

            _wobbleElapsed = 0f;
            _wobbleDuration = 0.35f;
            _wobblePeakDeg = Mathf.Lerp(9f, 22f, Mathf.Clamp01(normalizedIntensity)) * sideSign;

            if (_legacyCameraJuiceEnabled)
            {
                StartCameraShake(Mathf.Lerp(0.08f, 0.22f, normalizedIntensity), 0.24f);
            }
            if (_legacyVfxEnabled)
            {
                EmitCrashBurst(hitPoint, Mathf.Clamp01(normalizedIntensity), isWipeout: false);
            }
        }

        private void HandleWipeout(float tiltSide, Vector3 hitPoint)
        {
            _wipeoutSide = tiltSide < 0f ? -1f : 1f;
            _wipeoutAnimElapsed = 0f;
            _wobbleElapsed = _wobbleDuration;
            if (_legacyCameraJuiceEnabled)
            {
                StartCameraShake(0.42f, 0.36f);
            }
            if (_legacyVfxEnabled)
            {
                EmitCrashBurst(hitPoint, 1f, isWipeout: true);
            }
        }

        private void HandleRespawnComplete()
        {
            _postRespawnFadeTimer = PostRespawnFadeOutDuration;
            _wobbleElapsed = _wobbleDuration;
            StopAllVfx();
        }

        private void StartCameraShake(float magnitude, float duration)
        {
            if (magnitude > _camShakeMagnitude || _camShakeTimer <= 0f)
            {
                _camShakeMagnitude = magnitude;
            }
            _camShakeDuration = Mathf.Max(0.05f, duration);
            _camShakeTimer = _camShakeDuration;
        }

        public void Tick(float dt)
        {
            if (_motor == null || dt <= 0f) return;
            float safeDt = dt > 0.05f ? 0.05f : dt;

            ref readonly ScootyTelemetry telemetry = ref _motor.Telemetry;
            Transform motorTransform = _motor.transform;

            if (_prevLifeState == ScootyLifeState.Wipeout && telemetry.LifeState != ScootyLifeState.Wipeout)
            {
                // Snap chase camera cleanly upright and clear old drift skid trails right at safe-lane respawn
                _cameraInitialized = false;
                _smoothedLean = 0f;
                _smoothedSlip = 0f;
                _wobbleElapsed = _wobbleDuration;
                _postRespawnFadeTimer = PostRespawnFadeOutDuration;
                if (_driftSkidTrail != null)
                {
                    _driftSkidTrail.emitting = false;
                    _driftSkidTrail.Clear();
                    _lastSkidEmitting = false;
                }
            }
            _prevLifeState = telemetry.LifeState;

            if (_visualPivot != null)
            {
                if (telemetry.LifeState == ScootyLifeState.Wipeout)
                {
                    _wipeoutAnimElapsed += safeDt;
                    float tipT = Mathf.Clamp01(_wipeoutAnimElapsed / WipeoutTipDuration);
                    float ease = 1f - (1f - tipT) * (1f - tipT);
                    float side = telemetry.WipeoutTiltSide != 0f ? telemetry.WipeoutTiltSide : _wipeoutSide;

                    float fallRoll = -side * WipeoutRollAngleDeg * ease;
                    float fallYaw = side * 18f * ease;
                    float fallPitch = 7f * ease;
                    _visualPivot.localPosition = new Vector3(0f, WipeoutDropOffsetY * ease, 0f);
                    _visualPivot.localRotation = Quaternion.Euler(fallPitch, fallYaw, fallRoll);
                }
                else
                {
                    _smoothedLean = Mathf.Lerp(_smoothedLean, telemetry.LeanAngle, 1f - Mathf.Exp(-_leanVisualSmooth * safeDt));
                    _smoothedSlip = Mathf.Lerp(_smoothedSlip, telemetry.DriftSlipAngle, 1f - Mathf.Exp(-_slipVisualSmooth * safeDt));

                    float wobbleRollDeg = 0f;
                    if (_wobbleElapsed < _wobbleDuration)
                    {
                        _wobbleElapsed += safeDt;
                        float p = Mathf.Clamp01(_wobbleElapsed / _wobbleDuration);
                        float envelope = 1f - p;
                        wobbleRollDeg = _wobblePeakDeg * envelope * Mathf.Sin(p * Mathf.PI * BalanceWobbleFreqCycles);
                    }

                    // Pivot rear tail outward around front contact line during drift so back wheel clearly swings out
                    float slipRad = _smoothedSlip * Mathf.Deg2Rad;
                    float pivotKickX = -Mathf.Sin(slipRad) * DriftFrontPivotZ;
                    _visualPivot.localPosition = new Vector3(pivotKickX, 0f, 0f);
                    _visualPivot.localRotation = Quaternion.Euler(telemetry.PitchAngle, _smoothedSlip, -_smoothedLean + wobbleRollDeg);
                }
            }

            if (_steeringPivot != null)
            {
                _steeringPivot.localRotation = Quaternion.Euler(0f, telemetry.SteerVisualAngle, 0f);
            }

            if (telemetry.LifeState != ScootyLifeState.Wipeout && (_frontWheel != null || _rearWheel != null))
            {
                float signedSpeedMps = _motor.ForwardSpeedMps;
                _wheelSpinAngle = Mathf.Repeat(_wheelSpinAngle + signedSpeedMps * WheelSpinDegPerMeter * safeDt, 360f);
                Quaternion frontWheelRot = Quaternion.Euler(_wheelSpinAngle, 0f, 0f);
                if (_frontWheel != null) _frontWheel.localRotation = frontWheelRot;
                // Under hard rear-brake victory drift, keep rear wheel locked/skidding while front wheel keeps rolling
                if (_rearWheel != null && !telemetry.IsVictoryRearLock)
                {
                    _rearWheel.localRotation = frontWheelRot;
                }
            }

            if (_legacyVfxEnabled && _driftSkidTrail != null)
            {
                bool shouldEmit = telemetry.IsDrifting && telemetry.LifeState != ScootyLifeState.Wipeout;
                if (shouldEmit != _lastSkidEmitting)
                {
                    _lastSkidEmitting = shouldEmit;
                    _driftSkidTrail.emitting = shouldEmit;
                }
            }

            UpdateRespawnGhostVisual(telemetry.IsGhosted, safeDt);
            UpdateParticleVfx(in telemetry, safeDt);
            UpdateScreenFadePulse(telemetry.LifeState, telemetry.FallProgress, safeDt, out float dipOffsetY);

            if (_chaseCamera != null)
            {
                if (RaceCameraDirector.Instance != null && !RaceCameraDirector.Instance.IsGameplayFollowActive)
                {
                    // Keep smoothed target synced so GameplayFollow resumes without a pop
                    _smoothedTargetPos = motorTransform.position;
                    _smoothedCamYaw = motorTransform.eulerAngles.y;
                    _cameraInitialized = true;
                    return;
                }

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

                if (_legacyCameraJuiceEnabled)
                {
                    float targetPullback = telemetry.IsBoosting ? -0.38f : (telemetry.IsDriftMiniTurboActive ? -0.18f : 0f);
                    _boostPullback = Mathf.Lerp(_boostPullback, targetPullback, 1f - Mathf.Exp(-6f * safeDt));
                }
                else
                {
                    _boostPullback = 0f;
                }

                float landingDip = 0f;
                if (_landingDipTimer > 0f)
                {
                    _landingDipTimer = Mathf.Max(0f, _landingDipTimer - safeDt);
                    float norm = _landingDipTimer / 0.22f;
                    landingDip = -0.09f * Mathf.Sin(norm * Mathf.PI);
                }

                Quaternion camYawRot = Quaternion.Euler(0f, _smoothedCamYaw, 0f);
                Vector3 dynOffset = new Vector3(_cameraOffset.x, _cameraOffset.y, _cameraOffset.z + _boostPullback);
                Vector3 camPos = _smoothedTargetPos + camYawRot * dynOffset;
                camPos.y += dipOffsetY + landingDip;

                if (_legacyCameraJuiceEnabled && _camShakeTimer > 0f)
                {
                    _camShakeTimer = Mathf.Max(0f, _camShakeTimer - safeDt);
                    float normShake = _camShakeDuration > 0.001f ? (_camShakeTimer / _camShakeDuration) : 0f;
                    float amp = _camShakeMagnitude * normShake;
                    float shakeX = Mathf.Sin(_camShakeTimer * 67f) * amp;
                    float shakeY = Mathf.Cos(_camShakeTimer * 53f) * amp * 0.7f;
                    camPos += camYawRot * new Vector3(shakeX, shakeY, 0f);
                    if (_camShakeTimer <= 0f) _camShakeMagnitude = 0f;
                }

                camTransform.position = camPos;

                Vector3 lookTarget = _smoothedTargetPos + (camYawRot * Vector3.forward) * _lookAheadDistance + Vector3.up * _lookHeightOffset;
                Vector3 lookDir = lookTarget - camTransform.position;
                if (lookDir.sqrMagnitude > 0.001f)
                {
                    camTransform.rotation = Quaternion.LookRotation(lookDir, Vector3.up);
                }

                if (_legacyCameraJuiceEnabled)
                {
                    float speedFov = Mathf.Lerp(_baseFov, _topSpeedFov, Mathf.Clamp01(telemetry.NormalizedSpeed));
                    float targetFov = telemetry.IsBoosting
                        ? _boostFov
                        : (telemetry.IsDriftMiniTurboActive ? speedFov + 3.0f : speedFov);
                    _chaseCamera.fieldOfView = Mathf.Lerp(_chaseCamera.fieldOfView, targetFov, 1f - Mathf.Exp(-_fovLerpSpeed * safeDt));
                }
            }
        }

        private void UpdateScreenFadePulse(ScootyLifeState lifeState, float wipeProgress, float safeDt, out float dipOffsetY)
        {
            dipOffsetY = 0f;
            float targetAlpha = 0f;

            if (lifeState == ScootyLifeState.Wipeout)
            {
                // Brief dip + fade ramp only in final ~30% right before respawning back into lane
                float late = Mathf.InverseLerp(0.68f, 1.0f, wipeProgress);
                dipOffsetY = -0.35f * late;
                targetAlpha = MaxFadeAlpha * late;
            }
            else if (_postRespawnFadeTimer > 0f)
            {
                _postRespawnFadeTimer = Mathf.Max(0f, _postRespawnFadeTimer - safeDt);
                float t = _postRespawnFadeTimer / PostRespawnFadeOutDuration;
                targetAlpha = MaxFadeAlpha * t;
            }

            if (Mathf.Abs(targetAlpha - _currentFadeAlpha) > 0.002f || (targetAlpha == 0f && _currentFadeAlpha > 0f))
            {
                ApplyFadeOverlayAlpha(targetAlpha);
            }
        }

        private void ApplyFadeOverlayAlpha(float alpha)
        {
            _currentFadeAlpha = Mathf.Clamp01(alpha);
            if (_wipeoutFadeImage == null) return;

            Color c = _wipeoutFadeImage.color;
            c.a = _currentFadeAlpha;
            _wipeoutFadeImage.color = c;
            bool shouldShow = _currentFadeAlpha > 0.005f;
            if (_wipeoutFadeImage.enabled != shouldShow)
            {
                _wipeoutFadeImage.enabled = shouldShow;
            }
        }

        private void UpdateRespawnGhostVisual(bool isGhosted, float safeDt)
        {
            if (isGhosted)
            {
                _wasGhostActive = true;
                _blinkClock += safeDt;

                float pulse = 0.5f + 0.5f * Mathf.Sin(_blinkClock * RespawnPulseRadPerSec);
                bool blinkVisible = ((_blinkClock * RespawnBlinkHz) % 1f) < 0.78f;

                if (_cachedRenderers != null)
                {
                    for (int i = 0; i < _cachedRenderers.Length; i++)
                    {
                        MeshRenderer mr = _cachedRenderers[i];
                        if (mr == null) continue;

                        if (mr.enabled != blinkVisible)
                        {
                            mr.enabled = blinkVisible;
                        }

                        if (_cachedHasBaseColor != null && _cachedHasBaseColor[i] && _ghostPropertyBlock != null)
                        {
                            Color baseCol = _cachedBaseColors[i];
                            _ghostPropertyBlock.SetColor(BaseColorShaderId, Color.Lerp(baseCol * 0.35f, GhostShieldColor, pulse));
                            mr.SetPropertyBlock(_ghostPropertyBlock);
                        }
                    }
                }
                _lastBlinkVisible = blinkVisible;
            }
            else if (_wasGhostActive)
            {
                _wasGhostActive = false;
                _blinkClock = 0f;
                ResetGhostVisuals();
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

            int count = _cachedRenderers != null ? _cachedRenderers.Length : 0;
            _cachedBaseColors = new Color[count];
            _cachedHasBaseColor = new bool[count];

            for (int i = 0; i < count; i++)
            {
                MeshRenderer mr = _cachedRenderers[i];
                if (mr == null) continue;
                Material mat = mr.sharedMaterial;
                if (mat != null && mat.HasProperty(BaseColorShaderId))
                {
                    _cachedHasBaseColor[i] = true;
                    _cachedBaseColors[i] = mat.GetColor(BaseColorShaderId);
                }
            }
        }

        private void ResetGhostVisuals()
        {
            _lastBlinkVisible = true;
            if (_cachedRenderers == null) return;

            for (int i = 0; i < _cachedRenderers.Length; i++)
            {
                MeshRenderer mr = _cachedRenderers[i];
                if (mr == null) continue;

                mr.enabled = true;
                mr.SetPropertyBlock(null);
            }
        }

        private void AutoResolveVfxReferences()
        {
            if (_rideDustVfx == null) _rideDustVfx = FindChildParticleSystem("VFX_RideDust");
            if (_driftSmokeVfx == null) _driftSmokeVfx = FindChildParticleSystem("VFX_DriftSmoke");
            if (_driftSparksVfx == null) _driftSparksVfx = FindChildParticleSystem("VFX_DriftSparks");
            if (_boostFlameVfx == null) _boostFlameVfx = FindChildParticleSystem("VFX_BoostFlame");
            if (_boostWindVfx == null) _boostWindVfx = FindChildParticleSystem("VFX_BoostWind");
            if (_crashSparksVfx == null) _crashSparksVfx = FindChildParticleSystem("VFX_CrashSparks");
            if (_crashDustVfx == null) _crashDustVfx = FindChildParticleSystem("VFX_CrashDust");
            if (_wipeoutScrapeSparksVfx == null) _wipeoutScrapeSparksVfx = FindChildParticleSystem("VFX_WipeoutScrapeSparks");

            if (_cityWindTrailsVfx == null) _cityWindTrailsVfx = FindPathParticleSystem("WindVFX_URP/VFX_CityWind_Trails/Wind Trails");
            if (_cityWindDustVfx == null) _cityWindDustVfx = FindPathParticleSystem("WindVFX_URP/VFX_CityWind_Dust/Dust Specs");
            if (_boostWindFastTrailsVfx == null) _boostWindFastTrailsVfx = FindPathParticleSystem("WindVFX_URP/VFX_BoostWind_FastTrails/Wind Trails");
            if (_boostWindFastFlowsVfx == null) _boostWindFastFlowsVfx = FindPathParticleSystem("WindVFX_URP/VFX_BoostWind_FastFlows/Wind Particles");
        }

        private ParticleSystem FindPathParticleSystem(string relativePath)
        {
            Transform found = transform.Find(relativePath);
            return found != null ? found.GetComponent<ParticleSystem>() : null;
        }

        private ParticleSystem FindChildParticleSystem(string childName)
        {
            Transform found = FindDeepChild(transform, childName);
            return found != null ? found.GetComponent<ParticleSystem>() : null;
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

        private void CacheVfxModules()
        {
            if (_rideDustVfx != null)
            {
                _rideDustEm = _rideDustVfx.emission;
                _rideDustMain = _rideDustVfx.main;
            }
            if (_driftSmokeVfx != null)
            {
                _driftSmokeEm = _driftSmokeVfx.emission;
                _driftSmokeMain = _driftSmokeVfx.main;
                _driftSmokeShape = _driftSmokeVfx.shape;
            }
            if (_driftSparksVfx != null)
            {
                _driftSparksEm = _driftSparksVfx.emission;
                _driftSparksShape = _driftSparksVfx.shape;
            }
            if (_boostFlameVfx != null)
            {
                _boostFlameEm = _boostFlameVfx.emission;
            }
            if (_boostWindVfx != null)
            {
                _boostWindEm = _boostWindVfx.emission;
                _boostWindMain = _boostWindVfx.main;
            }
            if (_wipeoutScrapeSparksVfx != null)
            {
                _wipeoutScrapeEm = _wipeoutScrapeSparksVfx.emission;
            }
            if (_cityWindTrailsVfx != null)
            {
                _cityWindTrailsEm = _cityWindTrailsVfx.emission;
                _cityWindTrailsMain = _cityWindTrailsVfx.main;
            }
            if (_cityWindDustVfx != null)
            {
                _cityWindDustEm = _cityWindDustVfx.emission;
            }
            if (_boostWindFastTrailsVfx != null)
            {
                _boostWindFastTrailsEm = _boostWindFastTrailsVfx.emission;
                _boostWindFastTrailsMain = _boostWindFastTrailsVfx.main;
            }
            if (_boostWindFastFlowsVfx != null)
            {
                _boostWindFastFlowsEm = _boostWindFastFlowsVfx.emission;
                _boostWindFastFlowsMain = _boostWindFastFlowsVfx.main;
            }
        }

        private void StopAllVfx()
        {
            ApplyEmissionRate(_rideDustVfx, ref _rideDustEm, 0f, ref _lastRideDustRate);
            if (_legacyVfxEnabled)
            {
                ApplyEmissionRate(_driftSmokeVfx, ref _driftSmokeEm, 0f, ref _lastDriftSmokeRate);
                ApplyEmissionRate(_driftSparksVfx, ref _driftSparksEm, 0f, ref _lastDriftSparksRate);
                ApplyEmissionRate(_boostFlameVfx, ref _boostFlameEm, 0f, ref _lastBoostFlameRate);
            }
            ApplyEmissionRate(_boostWindVfx, ref _boostWindEm, 0f, ref _lastBoostWindRate);
            ApplyEmissionRate(_wipeoutScrapeSparksVfx, ref _wipeoutScrapeEm, 0f, ref _lastWipeoutScrapeRate);
            ApplyEmissionRate(_cityWindTrailsVfx, ref _cityWindTrailsEm, 0f, ref _lastCityWindTrailsRate);
            ApplyEmissionRate(_cityWindDustVfx, ref _cityWindDustEm, 0f, ref _lastCityWindDustRate);
            ApplyEmissionRate(_boostWindFastTrailsVfx, ref _boostWindFastTrailsEm, 0f, ref _lastBoostWindFastTrailsRate);
            ApplyEmissionRate(_boostWindFastFlowsVfx, ref _boostWindFastFlowsEm, 0f, ref _lastBoostWindFastFlowsRate);
        }

        private void EmitCrashBurst(Vector3 hitPoint, float intensity, bool isWipeout)
        {
            Vector3 burstPos = hitPoint + Vector3.up * 0.22f;
            if (_crashSparksVfx != null)
            {
                _crashSparksVfx.transform.position = burstPos;
                int sparkCount = isWipeout ? 42 : Mathf.RoundToInt(Mathf.Lerp(12f, 30f, intensity));
                _crashSparksVfx.Emit(sparkCount);
            }
            if (_crashDustVfx != null)
            {
                _crashDustVfx.transform.position = burstPos;
                int dustCount = isWipeout ? 28 : Mathf.RoundToInt(Mathf.Lerp(8f, 18f, intensity));
                _crashDustVfx.Emit(dustCount);
            }
        }

        private void UpdateParticleVfx(in ScootyTelemetry telemetry, float safeDt)
        {
            bool alive = telemetry.LifeState != ScootyLifeState.Wipeout;
            bool grounded = telemetry.IsGrounded;
            float speedKmh = telemetry.SpeedKmh;
            float speedNorm = Mathf.Clamp01(telemetry.NormalizedSpeed);

            // Track airtime -> crisp landing suspension dip + road dust puff
            if (!grounded && alive)
            {
                _airborneTime += safeDt;
            }
            else if (grounded && !_wasGrounded && alive)
            {
                if (_airborneTime >= 0.16f && speedKmh > 25f)
                {
                    _landingDipTimer = 0.22f;
                    if (_rideDustVfx != null) _rideDustVfx.Emit(14);
                }
                _airborneTime = 0f;
            }
            else if (!alive)
            {
                _airborneTime = 0f;
            }
            _wasGrounded = grounded;

            // 1. Ride Dust (subtle warm road dust kicking off rear tire during normal riding)
            float rideDustRate = (alive && grounded && !telemetry.IsDrifting && speedKmh > 12f)
                ? Mathf.Lerp(6f, 26f, speedNorm)
                : 0f;
            if (rideDustRate > 0f)
            {
                _rideDustMain.startSize = Mathf.Lerp(0.28f, 0.56f, speedNorm);
                _rideDustMain.startSpeed = Mathf.Lerp(1.6f, 4.2f, speedNorm);
            }
            ApplyEmissionRate(_rideDustVfx, ref _rideDustEm, rideDustRate, ref _lastRideDustRate);

            // 2. Drift Smoke & Drift Sparks (legacy fallback only; ScootyVfxRig owns per-scooty drift VFX)
            if (_legacyVfxEnabled)
            {
                bool drifting = alive && grounded && telemetry.IsDrifting && speedKmh > 18f;
                float driftSmokeRate = drifting ? Mathf.Lerp(24f, 48f, speedNorm) : 0f;
                float driftSparkRate = (drifting && (Mathf.Abs(telemetry.DriftSlipAngle) > 7f || speedKmh > 45f))
                    ? Mathf.Lerp(14f, 36f, speedNorm)
                    : 0f;

                if (drifting)
                {
                    float kickSide = telemetry.DriftSlipAngle >= 0f ? -1f : 1f;
                    // Euler(-18, 180, 0) pitches the Cone +Y upward while shooting backward (-Z) and outward opposite slip
                    Vector3 driftSprayRot = new Vector3(-18f, 180f + kickSide * 22f, 0f);
                    if (_driftSmokeVfx != null)
                    {
                        _driftSmokeMain.startSize = Mathf.Lerp(0.62f, 1.15f, speedNorm);
                        _driftSmokeShape.rotation = driftSprayRot;
                    }
                    if (_driftSparksVfx != null)
                    {
                        _driftSparksShape.rotation = driftSprayRot;
                    }
                }
                ApplyEmissionRate(_driftSmokeVfx, ref _driftSmokeEm, driftSmokeRate, ref _lastDriftSmokeRate);
                ApplyEmissionRate(_driftSparksVfx, ref _driftSparksEm, driftSparkRate, ref _lastDriftSparksRate);
            }

            // 3. Wipeout Scrape Sparks (sliding metal sparks on fallen side)
            float wipeScrapeRate = (!alive && speedKmh > 8f) ? Mathf.Lerp(12f, 40f, speedNorm) : 0f;
            if (wipeScrapeRate > 0f && _wipeoutScrapeSparksVfx != null)
            {
                float side = telemetry.WipeoutTiltSide != 0f ? telemetry.WipeoutTiltSide : _wipeoutSide;
                Vector3 p = _wipeoutScrapeSparksVfx.transform.localPosition;
                p.x = side * 0.45f;
                _wipeoutScrapeSparksVfx.transform.localPosition = p;
            }
            ApplyEmissionRate(_wipeoutScrapeSparksVfx, ref _wipeoutScrapeEm, wipeScrapeRate, ref _lastWipeoutScrapeRate);

            // 4. Boost Exhaust Flame & Drift Mini-Turbo Surge (legacy fallback only; ScootyVfxRig owns BoostFlame)
            if (_legacyVfxEnabled)
            {
                if (telemetry.IsDriftMiniTurboActive && !_wasMiniTurboActive && _boostFlameVfx != null)
                {
                    _boostFlameVfx.Emit(18);
                }
                _wasMiniTurboActive = telemetry.IsDriftMiniTurboActive;

                float boostFlameRate = alive && telemetry.IsBoosting
                    ? 58f
                    : (alive && telemetry.IsDriftMiniTurboActive ? 34f : 0f);
                ApplyEmissionRate(_boostFlameVfx, ref _boostFlameEm, boostFlameRate, ref _lastBoostFlameRate);
            }

            // 5. Speed Effect + Vefects Wind VFX - URP (Ambient City Wind + Boost Fast Wind)
            float windRate = 0f;
            float fastTrailsRate = 0f;
            float fastFlowsRate = 0f;
            float cityTrailsRate = Mathf.Lerp(1.8f, 7.5f, speedNorm);
            float cityDustRate = Mathf.Lerp(3.5f, 13.0f, speedNorm);

            if (_cityWindTrailsVfx != null)
            {
                _cityWindTrailsMain.startSpeed = Mathf.Lerp(6f, 18f, speedNorm);
            }

            if (alive)
            {
                if (telemetry.IsBoosting)
                {
                    windRate = 18f;
                    if (_boostWindVfx != null)
                    {
                        _boostWindMain.startSpeed = 58f;
                        _boostWindMain.startColor = new Color(0.68f, 0.94f, 1.0f, 0.80f);
                    }

                    fastTrailsRate = 34f;
                    if (_boostWindFastTrailsVfx != null)
                    {
                        _boostWindFastTrailsMain.startSpeed = new ParticleSystem.MinMaxCurve(34f, 54f);
                    }

                    fastFlowsRate = 14f;
                    if (_boostWindFastFlowsVfx != null)
                    {
                        _boostWindFastFlowsMain.startSpeed = new ParticleSystem.MinMaxCurve(26f, 40f);
                    }
                }
                else if (telemetry.IsDriftMiniTurboActive)
                {
                    windRate = 12f;
                    if (_boostWindVfx != null)
                    {
                        _boostWindMain.startSpeed = 48f;
                        _boostWindMain.startColor = new Color(1.0f, 0.88f, 0.62f, 0.72f);
                    }

                    fastTrailsRate = 20f;
                    if (_boostWindFastTrailsVfx != null)
                    {
                        _boostWindFastTrailsMain.startSpeed = new ParticleSystem.MinMaxCurve(26f, 42f);
                    }

                    fastFlowsRate = 7f;
                    if (_boostWindFastFlowsVfx != null)
                    {
                        _boostWindFastFlowsMain.startSpeed = new ParticleSystem.MinMaxCurve(22f, 32f);
                    }
                }
                else if (speedKmh > 80f)
                {
                    float fastFrac = Mathf.InverseLerp(80f, 130f, speedKmh);
                    windRate = Mathf.Lerp(3f, 10f, fastFrac);
                    if (_boostWindVfx != null)
                    {
                        _boostWindMain.startSpeed = Mathf.Lerp(32f, 46f, fastFrac);
                        _boostWindMain.startColor = new Color(0.92f, 0.96f, 1.0f, Mathf.Lerp(0.28f, 0.52f, fastFrac));
                    }

                    fastTrailsRate = Mathf.Lerp(0f, 11f, fastFrac);
                    if (_boostWindFastTrailsVfx != null)
                    {
                        _boostWindFastTrailsMain.startSpeed = new ParticleSystem.MinMaxCurve(18f, Mathf.Lerp(26f, 38f, fastFrac));
                    }
                }
            }

            ApplyEmissionRate(_boostWindVfx, ref _boostWindEm, windRate, ref _lastBoostWindRate);
            ApplyEmissionRate(_cityWindTrailsVfx, ref _cityWindTrailsEm, cityTrailsRate, ref _lastCityWindTrailsRate);
            ApplyEmissionRate(_cityWindDustVfx, ref _cityWindDustEm, cityDustRate, ref _lastCityWindDustRate);
            ApplyEmissionRate(_boostWindFastTrailsVfx, ref _boostWindFastTrailsEm, fastTrailsRate, ref _lastBoostWindFastTrailsRate);
            ApplyEmissionRate(_boostWindFastFlowsVfx, ref _boostWindFastFlowsEm, fastFlowsRate, ref _lastBoostWindFastFlowsRate);
        }

        private static void ApplyEmissionRate(ParticleSystem ps, ref ParticleSystem.EmissionModule em, float rate, ref float cachedRate)
        {
            if (ps == null) return;

            bool wantsEmit = rate > 0.05f;
            if (wantsEmit && !ps.isEmitting)
            {
                em.enabled = true;
                em.rateOverTime = rate;
                cachedRate = rate;
                ps.Play(false);
                return;
            }

            if (Mathf.Abs(rate - cachedRate) <= 0.25f) return;

            cachedRate = rate;
            em.rateOverTime = rate;

            if (wantsEmit)
            {
                if (!ps.isEmitting) ps.Play(false);
            }
            else
            {
                if (ps.isEmitting) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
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
