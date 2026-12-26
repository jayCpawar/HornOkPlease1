using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation
{
    public enum RaceCameraMode : byte
    {
        CountdownCinematic = 0,
        GameplayFollow = 1,
        FinishSlowMoOrbit = 2
    }

    /// <summary>
    /// Single authoritative camera coordinator attached to Main Camera.
    /// - CountdownCinematic: smooth 3-second grid sweep blending seamlessly into active preset on GO!
    /// - GameplayFollow: delegates to ScootyView + GameFeelController (presets, shake, boost FOV).
    /// - FinishSlowMoOrbit: wide movie-style 3-beat drift cinematography (never over-zooms; >= 4.2m hard floor),
    ///   SphereCast obstacle avoidance via yaw/height adjustment, and automatic full-vehicle Bounds framing
    ///   inside the left half of the viewport beside the right-side COINS card.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(50)]
    public sealed class RaceCameraDirector : MonoBehaviour
    {
        private const float DefaultFixedDeltaTimeFallback = 0.02f;
        private const float SphereCastRadius = 0.35f;
        private const float HardMinHeroDistance = 4.2f;

        public static RaceCameraDirector Instance { get; private set; }

        [Header("Scene References")]
        [SerializeField] private Camera _mainCamera;
        [SerializeField] private Transform _playerTransform;
        [SerializeField] private ScootyView _playerView;
        [SerializeField] private RaceStateManager _raceStateManager;

        [Header("Countdown Cinematic (3 - 2 - 1 -> GO!)")]
        [SerializeField] private float _countdownDuration = 3.0f;
        [SerializeField] private float _introFovOffset = -6f;

        [Header("Wide Movie-Style Victory Drift Constraints")]
        [Range(5.0f, 6.5f)]
        [SerializeField] private float _driftCameraDistance = 5.6f;
        [Min(4.2f)]
        [SerializeField] private float _finalHeroDistance = 4.8f;
        [SerializeField] private float _driftFOV = 54f;
        [SerializeField] private float _finalHeroFOV = 50f;
        [Range(0.85f, 1.15f)]
        [SerializeField] private float _cameraHeight = 1.00f;
        [Range(0f, 8f)]
        [SerializeField] private float _maxDutchRollAngle = 4.5f;

        [Header("Finish 3-Beat Slow-Motion Timing (Unscaled)")]
        [SerializeField] private float _phaseASlowMoScale = 0.65f;
        [SerializeField] private float _phaseBDeepSlowMoScale = 0.42f;
        [SerializeField] private float _phaseCHoldTimeScale = 0.35f;
        [SerializeField] private float _phaseBBlendDuration = 0.55f;
        [SerializeField] private float _phaseCBlendDuration = 0.65f;
        [SerializeField] private float _heroTargetSmoothTime = 0.10f;
        [SerializeField] private float _driftEntryPunchStrength = 0.085f;
        [SerializeField] private float _driftEntryFovKick = 2.5f;

        private RaceCameraMode _currentMode = RaceCameraMode.GameplayFollow;
        private float _defaultFixedDeltaTime = DefaultFixedDeltaTimeFallback;
        private int _collisionMask;

        // Countdown state
        private float _countdownElapsed;

        // Finish 3-Beat Drift state (phase-locked to VictoryDriftController + road-anchored)
        private float _finishElapsed;
        private float _phaseBStartElapsed;
        private float _phaseCStartElapsed;
        private bool _hasPhaseBStarted;
        private bool _hasPhaseCStarted;
        private float _driftEntryPunchTimer;
        private float _currentTimeScale = 1f;
        private Vector3 _finishStartPos;
        private Quaternion _finishStartRot;
        private float _finishStartFov = 62f;
        private Vector3 _lockedRoadFwd = Vector3.forward;
        private Vector3 _lockedRoadRight = Vector3.right;
        private float _heroSideSign = 1f;
        private Vector3 _smoothedHeroTarget;
        private Vector3 _heroTargetVelocity;
        private Vector3 _camPosVelocity;
        private Vector3 _smoothedCamPos;
        private VictoryDriftController _victoryDriftController;
        private VictoryDriftController _subscribedDriftController;

        // Pre-cached player renderers & 8-corner buffer for zero-GC Bounds framing
        private Renderer[] _playerRenderers;
        private readonly Vector3[] _boundsCorners = new Vector3[8];
        private float _calibratedHeroDistance;
        private float _calibratedRightShift = 1.35f;

        public RaceCameraMode CurrentMode => _currentMode;
        public bool IsGameplayFollowActive => _currentMode == RaceCameraMode.GameplayFollow;
        public float FinalHeroDistance => Mathf.Max(HardMinHeroDistance, _finalHeroDistance);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            _defaultFixedDeltaTime = Time.fixedDeltaTime > 0.0001f ? Time.fixedDeltaTime : DefaultFixedDeltaTimeFallback;

            if (_mainCamera == null) _mainCamera = GetComponent<Camera>() ?? Camera.main;
            ResolveDependencies();

            int trackWall = LayerMask.NameToLayer("TrackWall");
            int trackRoad = LayerMask.NameToLayer("TrackRoad");
            _collisionMask = (1 << 0);
            if (trackWall >= 0) _collisionMask |= (1 << trackWall);
            if (trackRoad >= 0) _collisionMask |= (1 << trackRoad);
        }

        private void OnEnable()
        {
            ResolveDependencies();
            BindEvents(true);
            RestoreTimeScale();
        }

        private void OnDisable()
        {
            BindEvents(false);
            BindVictoryDriftEvents(null);
            RestoreTimeScale();
        }

        private void OnDestroy()
        {
            BindVictoryDriftEvents(null);
            RestoreTimeScale();
            if (Instance == this) Instance = null;
        }

        public void RestoreTimeScale()
        {
            _currentTimeScale = 1f;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = _defaultFixedDeltaTime;
        }

        public void BindPlayerTarget(Transform playerTransform, ScootyView playerView)
        {
            _playerTransform = playerTransform;
            _playerView = playerView != null ? playerView : (playerTransform != null ? playerTransform.GetComponent<ScootyView>() : null);
            _playerRenderers = _playerTransform != null ? _playerTransform.GetComponentsInChildren<Renderer>(false) : null;
            _victoryDriftController = null;
            BindVictoryDriftEvents(null);
        }

        private void LateUpdate()
        {
            if (_mainCamera == null || _playerTransform == null) return;

            if (_currentMode == RaceCameraMode.CountdownCinematic)
            {
                UpdateCountdownCinematic(Time.unscaledDeltaTime);
            }
            else if (_currentMode == RaceCameraMode.FinishSlowMoOrbit)
            {
                UpdateFinishWideDriftCinematic(Time.unscaledDeltaTime);
            }
        }

        private void HandleRaceStateChanged(RaceState nextState)
        {
            if (nextState == RaceState.Countdown)
            {
                BindVictoryDriftEvents(null);
                RestoreTimeScale();
                EnterCountdownCinematic();
            }
            else if (nextState == RaceState.Racing || nextState == RaceState.Home || nextState == RaceState.Paused)
            {
                if (nextState != RaceState.Paused)
                {
                    BindVictoryDriftEvents(null);
                }
                RestoreTimeScale();
                if (nextState != RaceState.Paused)
                {
                    _currentMode = RaceCameraMode.GameplayFollow;
                }
            }
            else if (nextState == RaceState.Finished)
            {
                EnterFinishSlowMoOrbit();
            }
        }

        private void EnterCountdownCinematic()
        {
            _currentMode = RaceCameraMode.CountdownCinematic;
            _countdownElapsed = 0f;
        }

        private void UpdateCountdownCinematic(float dt)
        {
            _countdownElapsed += dt;
            float dur = Mathf.Max(0.5f, _countdownDuration);
            float t = Mathf.Clamp01(_countdownElapsed / dur);

            Vector3 pPos = _playerTransform.position;
            Vector3 pFwd = _playerTransform.forward;
            pFwd.y = 0f;
            if (pFwd.sqrMagnitude < 0.0001f) pFwd = Vector3.forward;
            pFwd.Normalize();
            Vector3 pRight = new Vector3(pFwd.z, 0f, -pFwd.x);

            Vector3 posA = pPos + pFwd * 5.2f + pRight * 2.6f + Vector3.up * 1.15f;
            Vector3 lookA = pPos - pFwd * 1.5f + Vector3.up * 0.9f;

            Vector3 posB = pPos + pRight * 4.4f - pFwd * 1.4f + Vector3.up * 1.65f;
            Vector3 lookB = pPos + pFwd * 8.0f + Vector3.up * 0.95f;

            Vector3 targetFollowPos;
            Quaternion targetFollowRot;
            float targetFollowFov;
            if (_playerView != null)
            {
                _playerView.GetDesiredGameplayCameraPose(out targetFollowPos, out targetFollowRot, out targetFollowFov);
            }
            else
            {
                targetFollowPos = pPos - pFwd * 4.6f + Vector3.up * 2.1f;
                targetFollowRot = Quaternion.LookRotation((pPos + pFwd * 6f - targetFollowPos).normalized, Vector3.up);
                targetFollowFov = 62f;
            }

            Vector3 desiredPos;
            Quaternion desiredRot;
            float desiredFov;

            if (t < 0.38f)
            {
                float u = SmoothStep(t / 0.38f);
                desiredPos = Vector3.Lerp(posA, posA + pRight * 0.6f - pFwd * 0.8f, u);
                desiredRot = Quaternion.LookRotation((lookA - desiredPos).normalized, Vector3.up);
                desiredFov = targetFollowFov + _introFovOffset;
            }
            else if (t < 0.72f)
            {
                float u = SmoothStep((t - 0.38f) / 0.34f);
                desiredPos = Vector3.Lerp(posA + pRight * 0.6f - pFwd * 0.8f, posB, u);
                Vector3 lookPt = Vector3.Lerp(lookA, lookB, u);
                desiredRot = Quaternion.LookRotation((lookPt - desiredPos).normalized, Vector3.up);
                desiredFov = Mathf.Lerp(targetFollowFov + _introFovOffset, targetFollowFov + _introFovOffset * 0.5f, u);
            }
            else
            {
                float u = SmoothStep((t - 0.72f) / 0.28f);
                desiredPos = Vector3.Lerp(posB, targetFollowPos, u);
                Quaternion rotB = Quaternion.LookRotation((lookB - posB).normalized, Vector3.up);
                desiredRot = Quaternion.Slerp(rotB, targetFollowRot, u);
                desiredFov = Mathf.Lerp(targetFollowFov + _introFovOffset * 0.5f, targetFollowFov, u);
            }

            desiredPos = ResolveCountdownCameraCollision(pPos + Vector3.up * 0.8f, desiredPos);
            _mainCamera.transform.SetPositionAndRotation(desiredPos, desiredRot);
            _mainCamera.fieldOfView = desiredFov;
        }

        private void EnterFinishSlowMoOrbit()
        {
            if (_playerTransform == null)
            {
                return;
            }

            bool isMp = _raceStateManager != null && _raceStateManager.IsMultiplayerMode;
            if (isMp)
            {
                RestoreTimeScale();
            }

            _currentMode = RaceCameraMode.FinishSlowMoOrbit;
            _finishElapsed = 0f;
            _phaseBStartElapsed = 0f;
            _phaseCStartElapsed = 0f;
            _hasPhaseBStarted = false;
            _hasPhaseCStarted = false;
            _driftEntryPunchTimer = 0f;
            _currentTimeScale = 1f;
            _finishStartPos = _mainCamera.transform.position;
            _finishStartRot = _mainCamera.transform.rotation;
            _finishStartFov = _mainCamera.fieldOfView;
            _smoothedCamPos = _finishStartPos;
            _camPosVelocity = Vector3.zero;

            _smoothedHeroTarget = _playerTransform.position + Vector3.up * 0.62f;
            _heroTargetVelocity = Vector3.zero;

            if (_playerTransform != null)
            {
                _victoryDriftController = _playerTransform.GetComponent<VictoryDriftController>();
            }
            BindVictoryDriftEvents(_victoryDriftController);

            // Sync immediately in case VictoryDriftController already transitioned this frame
            if (_victoryDriftController != null)
            {
                if (_victoryDriftController.Phase == VictoryDriftController.VictoryPhase.DriftStop)
                {
                    HandlePhaseBDriftStarted();
                }
                else if (_victoryDriftController.Phase == VictoryDriftController.VictoryPhase.Parked)
                {
                    HandlePhaseBDriftStarted();
                    HandlePhaseCParked();
                }
            }

            if (_playerRenderers == null && _playerTransform != null)
            {
                _playerRenderers = _playerTransform.GetComponentsInChildren<Renderer>(false);
            }

            // Lock stable road-travel direction so the camera NEVER violently whips 96 deg chasing the spinning nose!
            Vector3 roadFwd = (_victoryDriftController != null && _victoryDriftController.RoadForward.sqrMagnitude > 0.01f)
                ? _victoryDriftController.RoadForward
                : _playerTransform.forward;
            roadFwd.y = 0f;
            if (roadFwd.sqrMagnitude < 0.0001f) roadFwd = Vector3.forward;
            _lockedRoadFwd = roadFwd.normalized;
            _lockedRoadRight = new Vector3(_lockedRoadFwd.z, 0f, -_lockedRoadFwd.x);

            float preferredSide = _victoryDriftController != null ? _victoryDriftController.DriftSign : 1f;
            // Test BOTH left-outside and right-outside arcs relative to the stable road frame
            _heroSideSign = ChooseClearOutsideArc(_lockedRoadFwd, _lockedRoadRight, preferredSide);
            _calibratedHeroDistance = Mathf.Max(HardMinHeroDistance, _finalHeroDistance);
            _calibratedRightShift = 1.35f;
        }

        private void HandlePhaseBDriftStarted()
        {
            if (_hasPhaseBStarted) return;
            _hasPhaseBStarted = true;
            _phaseBStartElapsed = _finishElapsed;
            _driftEntryPunchTimer = 0.28f;

            // Lock exact road forward from the drift zone once Beat 2 begins
            if (_victoryDriftController != null && _victoryDriftController.RoadForward.sqrMagnitude > 0.01f)
            {
                Vector3 fwd = _victoryDriftController.RoadForward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.0001f)
                {
                    _lockedRoadFwd = fwd.normalized;
                    _lockedRoadRight = new Vector3(_lockedRoadFwd.z, 0f, -_lockedRoadFwd.x);
                }
            }
        }

        private void HandlePhaseCParked()
        {
            if (!_hasPhaseBStarted)
            {
                _hasPhaseBStarted = true;
                _phaseBStartElapsed = _finishElapsed;
            }
            if (_hasPhaseCStarted) return;
            _hasPhaseCStarted = true;
            _phaseCStartElapsed = _finishElapsed;
        }

        private void BindVictoryDriftEvents(VictoryDriftController controller)
        {
            if (_subscribedDriftController != null)
            {
                _subscribedDriftController.OnPhaseBDriftStarted -= HandlePhaseBDriftStarted;
                _subscribedDriftController.OnPhaseCParked -= HandlePhaseCParked;
                _subscribedDriftController = null;
            }

            if (controller != null)
            {
                controller.OnPhaseBDriftStarted += HandlePhaseBDriftStarted;
                controller.OnPhaseCParked += HandlePhaseCParked;
                _subscribedDriftController = controller;
            }
        }

        private void UpdateFinishWideDriftCinematic(float unscaledDt)
        {
            _finishElapsed += unscaledDt;

            // Keep phase flags synced even if controller was added after EnterFinishSlowMoOrbit
            if (_victoryDriftController == null && _playerTransform != null)
            {
                _victoryDriftController = _playerTransform.GetComponent<VictoryDriftController>();
                if (_victoryDriftController != null) BindVictoryDriftEvents(_victoryDriftController);
            }
            if (_victoryDriftController != null)
            {
                if (!_hasPhaseBStarted && _victoryDriftController.Phase == VictoryDriftController.VictoryPhase.DriftStop)
                {
                    HandlePhaseBDriftStarted();
                }
                else if (!_hasPhaseCStarted && _victoryDriftController.Phase == VictoryDriftController.VictoryPhase.Parked)
                {
                    HandlePhaseCParked();
                }
            }

            float slideProg = _victoryDriftController != null ? _victoryDriftController.SlideProgress01 : 0f;
            bool isMp = _raceStateManager != null && _raceStateManager.IsMultiplayerMode;

            if (!isMp)
            {
                // Phase-Locked Slow-Motion Ramp: fast punchy approach -> deep dramatic drift -> gentle hero hold
                float targetScale;
                if (!_hasPhaseBStarted)
                {
                    targetScale = Mathf.Lerp(1f, _phaseASlowMoScale, SmoothStep(_finishElapsed / 0.35f));
                }
                else if (!_hasPhaseCStarted)
                {
                    targetScale = _phaseBDeepSlowMoScale;
                }
                else
                {
                    targetScale = _phaseCHoldTimeScale;
                }
                _currentTimeScale = Mathf.Lerp(_currentTimeScale, targetScale, 1f - Mathf.Exp(-7.5f * unscaledDt));
                Time.timeScale = Mathf.Clamp(_currentTimeScale, 0.08f, 1f);
                Time.fixedDeltaTime = _defaultFixedDeltaTime * Time.timeScale;
            }
            else if (Time.timeScale != 1f)
            {
                RestoreTimeScale();
            }

            Vector3 rFwd = _lockedRoadFwd;
            Vector3 rRight = _lockedRoadRight;
            float sideSign = _heroSideSign;
            float lowHeight = Mathf.Clamp(_cameraHeight, 0.85f, 1.15f);

            // SmoothDamp target in world space, nudged slightly back along the stable road axis so full scooty + rider + smoke plume frame together
            Vector3 rawTarget = _playerTransform.position + Vector3.up * 0.62f - rFwd * 0.25f;
            _smoothedHeroTarget = Vector3.SmoothDamp(_smoothedHeroTarget, rawTarget, ref _heroTargetVelocity, _heroTargetSmoothTime, Mathf.Infinity, unscaledDt);

            // Beat 1: Low Trackside Crane Lead-In (~7.6m ahead, ~2.8m lateral, ~0.95m low) — oncoming scooty charges toward lens
            Vector3 beat1Desired = _smoothedHeroTarget + rFwd * 7.6f + rRight * (sideSign * 2.8f) + Vector3.up * (0.95f - 0.62f);
            Vector3 beat1Pos = ResolveWideCameraAvoidance(_smoothedHeroTarget, beat1Desired, rFwd, sideSign, 6.6f);

            // Beat 2: Road-Anchored Sweeping Wide Drift Showcase (5.6m, 54 deg FOV)
            // Gentle dolly arc relative to stable road frame while scooty whips 96 deg sideways ACROSS the frame!
            float driftDist = Mathf.Clamp(_driftCameraDistance, 5.0f, 6.5f);
            float sweepAngle = SmoothStep(slideProg);
            Vector3 beat2StartDir = (rFwd * 0.80f + rRight * (sideSign * 0.60f)).normalized;
            Vector3 beat2EndDir = (rFwd * 0.56f + rRight * (sideSign * 0.83f)).normalized;
            Vector3 beat2Dir = Vector3.Slerp(beat2StartDir, beat2EndDir, sweepAngle).normalized;
            Vector3 beat2Desired = _smoothedHeroTarget + beat2Dir * driftDist + Vector3.up * (lowHeight - 0.62f);
            Vector3 beat2Pos = ResolveWideCameraAvoidance(_smoothedHeroTarget, beat2Desired, rFwd, sideSign, driftDist);

            // Beat 3: Wide Front-3/4 Hero Pose (>= 4.2m hard floor, 50 deg FOV, subtle breathing sway, auto Bounds check)
            float holdElapsed = _hasPhaseCStarted ? Mathf.Max(0f, _finishElapsed - _phaseCStartElapsed) : 0f;
            float breathX = Mathf.Sin(holdElapsed * 0.70f) * 0.06f;
            float breathY = Mathf.Cos(holdElapsed * 0.55f) * 0.03f;

            Vector3 heroDir = (rFwd * 0.66f + rRight * (sideSign * 0.75f)).normalized;
            float heroDist = Mathf.Max(HardMinHeroDistance, _calibratedHeroDistance);
            Vector3 beat3Desired = _smoothedHeroTarget + heroDir * heroDist + rRight * breathX + Vector3.up * (lowHeight - 0.62f + breathY);
            Vector3 beat3Pos = ResolveWideCameraAvoidance(_smoothedHeroTarget, beat3Desired, rFwd, sideSign, heroDist);

            // Compute camera right vector for left-half viewport framing beside right-side COINS UI
            Vector3 toCam = beat3Pos - _smoothedHeroTarget;
            toCam.y = 0f;
            Vector3 camRight = toCam.sqrMagnitude > 0.001f
                ? Vector3.Cross(Vector3.up, (-toCam).normalized)
                : rRight;

            // Automatic Full-Vehicle Bounds Check once scooty enters late drift / parked pose
            if (_hasPhaseCStarted || (_hasPhaseBStarted && slideProg >= 0.78f))
            {
                RefineHeroFramingForBounds(beat3Pos, heroDir, camRight, lowHeight);
                heroDist = Mathf.Max(HardMinHeroDistance, _calibratedHeroDistance);
                beat3Desired = _smoothedHeroTarget + heroDir * heroDist + rRight * breathX + Vector3.up * (lowHeight - 0.62f + breathY);
                beat3Pos = ResolveWideCameraAvoidance(_smoothedHeroTarget, beat3Desired, rFwd, sideSign, heroDist);
            }

            Vector3 targetCamPos;
            Vector3 lookTarget;
            float targetFov;
            float targetDutchDeg;

            if (!_hasPhaseBStarted)
            {
                float u = SmoothStep(_finishElapsed / 0.45f);
                targetCamPos = Vector3.Lerp(_finishStartPos, beat1Pos, u);
                lookTarget = _smoothedHeroTarget;
                targetFov = Mathf.Lerp(_finishStartFov, _driftFOV, u * 0.55f);
                targetDutchDeg = Mathf.Lerp(0f, sideSign * _maxDutchRollAngle * 0.30f, u);
            }
            else if (!_hasPhaseCStarted)
            {
                float blendU = SmoothStep((_finishElapsed - _phaseBStartElapsed) / Mathf.Max(0.15f, _phaseBBlendDuration));
                targetCamPos = Vector3.Lerp(beat1Pos, beat2Pos, blendU);
                lookTarget = _smoothedHeroTarget + camRight * (_calibratedRightShift * 0.55f * Mathf.Clamp01(slideProg * 1.15f));
                targetFov = _driftFOV;
                targetDutchDeg = Mathf.Sin(Mathf.Clamp01(slideProg) * Mathf.PI) * (sideSign * _maxDutchRollAngle);
            }
            else
            {
                float blendU = SmoothStep((_finishElapsed - _phaseCStartElapsed) / Mathf.Max(0.20f, _phaseCBlendDuration));
                targetCamPos = Vector3.Lerp(beat2Pos, beat3Pos, blendU);
                lookTarget = _smoothedHeroTarget + camRight * Mathf.Lerp(_calibratedRightShift * 0.55f, _calibratedRightShift, blendU);
                targetFov = Mathf.Lerp(_driftFOV, _finalHeroFOV, blendU);
                targetDutchDeg = Mathf.Lerp(sideSign * _maxDutchRollAngle * 0.15f, 0f, blendU);
            }

            // Smooth unscaled damping so phase transitions are buttery seamless with zero pop
            _smoothedCamPos = Vector3.SmoothDamp(_smoothedCamPos, targetCamPos, ref _camPosVelocity, 0.08f, Mathf.Infinity, unscaledDt);

            // Drift-entry micro camera punch + subtle FOV kick when rear tire locks & breaks loose
            Vector3 punchOffset = Vector3.zero;
            float fovKick = 0f;
            if (_driftEntryPunchTimer > 0f)
            {
                _driftEntryPunchTimer = Mathf.Max(0f, _driftEntryPunchTimer - unscaledDt);
                float p = _driftEntryPunchTimer / 0.28f;
                float env = p * p;
                punchOffset = new Vector3(
                    Mathf.Sin(_finishElapsed * 58f) * _driftEntryPunchStrength * env,
                    Mathf.Cos(_finishElapsed * 71f) * _driftEntryPunchStrength * 0.65f * env,
                    0f);
                fovKick = _driftEntryFovKick * env;
            }

            Vector3 finalPos = _smoothedCamPos + punchOffset;
            Quaternion baseRot = Quaternion.LookRotation((lookTarget - finalPos).normalized, Vector3.up);
            _mainCamera.transform.SetPositionAndRotation(finalPos, baseRot * Quaternion.Euler(0f, 0f, targetDutchDeg));
            _mainCamera.fieldOfView = Mathf.Lerp(_mainCamera.fieldOfView, targetFov + fovKick, 1f - Mathf.Exp(-10f * unscaledDt));
        }

        private float ChooseClearOutsideArc(Vector3 fwd, Vector3 right, float preferredSide)
        {
            Vector3 pivot = (_victoryDriftController != null ? _victoryDriftController.EntryPos : _playerTransform.position) + Vector3.up * 0.7f;
            float testDist = Mathf.Max(5.2f, _driftCameraDistance);
            Vector3 leftDir = (fwd * 0.72f - right * 0.69f).normalized;
            Vector3 rightDir = (fwd * 0.72f + right * 0.69f).normalized;

            float leftClear = Physics.SphereCast(pivot, SphereCastRadius, leftDir, out RaycastHit lHit, testDist, _collisionMask, QueryTriggerInteraction.Ignore)
                ? lHit.distance : testDist;
            float rightClear = Physics.SphereCast(pivot, SphereCastRadius, rightDir, out RaycastHit rHit, testDist, _collisionMask, QueryTriggerInteraction.Ignore)
                ? rHit.distance : testDist;

            // If preferred side (front-3/4 facing the turning headlight!) is unobstructed within 0.5m, pick it
            if (preferredSide >= 0f && rightClear >= leftClear - 0.5f) return 1f;
            if (preferredSide < 0f && leftClear >= rightClear - 0.5f) return -1f;
            return rightClear >= leftClear ? 1f : -1f;
        }

        /// <summary>
        /// Avoids obstacles by adjusting yaw/height slightly rather than collapsing distance below HardMinHeroDistance (4.2m).
        /// </summary>
        private Vector3 ResolveWideCameraAvoidance(Vector3 pivot, Vector3 desiredPos, Vector3 pFwd, float sideSign, float targetDist)
        {
            float safeDist = Mathf.Max(HardMinHeroDistance, targetDist);
            Vector3 dir = desiredPos - pivot;
            float dist = dir.magnitude;
            if (dist < 0.05f) return desiredPos;

            Vector3 unitDir = dir / dist;
            if (!Physics.SphereCast(pivot, SphereCastRadius, unitDir, out _, safeDist, _collisionMask, QueryTriggerInteraction.Ignore))
            {
                return desiredPos;
            }

            // Try slight yaw & height lifts while preserving >= safeDist
            float[] yawOffsets = { -14f * sideSign, 14f * sideSign, -28f * sideSign, 28f * sideSign };
            for (int i = 0; i < yawOffsets.Length; i++)
            {
                Vector3 candidateDir = (Quaternion.Euler(0f, yawOffsets[i], 0f) * unitDir + Vector3.up * 0.14f).normalized;
                if (!Physics.SphereCast(pivot, SphereCastRadius, candidateDir, out _, safeDist, _collisionMask, QueryTriggerInteraction.Ignore))
                {
                    return pivot + candidateDir * safeDist;
                }
            }

            // Final fallback: elevate slightly, never shrink distance below HardMinHeroDistance (4.2m)
            return pivot + (unitDir + Vector3.up * 0.25f).normalized * safeDist;
        }

        private void RefineHeroFramingForBounds(Vector3 camPos, Vector3 heroDir, Vector3 camRight, float lowHeight)
        {
            if (_playerRenderers == null || _playerRenderers.Length == 0) return;

            Bounds combined = new Bounds(_playerTransform.position + Vector3.up * 0.7f, new Vector3(1.1f, 1.4f, 2.1f));
            bool hasBounds = false;
            for (int i = 0; i < _playerRenderers.Length; i++)
            {
                Renderer r = _playerRenderers[i];
                if (r == null || !r.enabled) continue;
                if (!hasBounds) { combined = r.bounds; hasBounds = true; }
                else combined.Encapsulate(r.bounds);
            }
            if (!hasBounds) return;

            Vector3 min = combined.min;
            Vector3 max = combined.max;
            _boundsCorners[0] = new Vector3(min.x, min.y, min.z);
            _boundsCorners[1] = new Vector3(max.x, min.y, min.z);
            _boundsCorners[2] = new Vector3(min.x, max.y, min.z);
            _boundsCorners[3] = new Vector3(max.x, max.y, min.z);
            _boundsCorners[4] = new Vector3(min.x, min.y, max.z);
            _boundsCorners[5] = new Vector3(max.x, min.y, max.z);
            _boundsCorners[6] = new Vector3(min.x, max.y, max.z);
            _boundsCorners[7] = new Vector3(max.x, max.y, max.z);

            // Project 8 corners using current camera
            float minX = 1f, maxX = 0f, minY = 1f, maxY = 0f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 vp = _mainCamera.WorldToViewportPoint(_boundsCorners[i]);
                if (vp.z <= 0.1f) { minX = 0f; maxX = 1f; break; }
                if (vp.x < minX) minX = vp.x;
                if (vp.x > maxX) maxX = vp.x;
                if (vp.y < minY) minY = vp.y;
                if (vp.y > maxY) maxY = vp.y;
            }

            // Keep x inside [0.06 .. 0.48] and y inside [0.18 .. 0.80]
            if (maxX > 0.48f) _calibratedRightShift = Mathf.Min(2.4f, _calibratedRightShift + 0.04f);
            else if (minX < 0.06f) _calibratedRightShift = Mathf.Max(0.4f, _calibratedRightShift - 0.04f);

            if (minY < 0.18f || maxY > 0.80f || (maxX - minX) > 0.42f)
            {
                _calibratedHeroDistance = Mathf.Clamp(_calibratedHeroDistance + 0.06f, HardMinHeroDistance, 6.2f);
            }
        }

        private Vector3 ResolveCountdownCameraCollision(Vector3 pivot, Vector3 desiredPos)
        {
            Vector3 dir = desiredPos - pivot;
            float dist = dir.magnitude;
            if (dist < 0.05f) return desiredPos;

            if (Physics.SphereCast(pivot, SphereCastRadius, dir / dist, out RaycastHit hit, dist, _collisionMask, QueryTriggerInteraction.Ignore))
            {
                float safeDist = Mathf.Max(0.8f, hit.distance - 0.15f);
                return pivot + (dir / dist) * safeDist;
            }

            return desiredPos;
        }

        private static float SmoothStep(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        private void BindEvents(bool subscribe)
        {
            if (_raceStateManager == null) return;
            _raceStateManager.OnRaceStateChanged -= HandleRaceStateChanged;
            if (subscribe) _raceStateManager.OnRaceStateChanged += HandleRaceStateChanged;
        }

        private void ResolveDependencies()
        {
            if (_raceStateManager == null) _raceStateManager = FindFirstObjectByType<RaceStateManager>();
            if (_playerTransform == null)
            {
                LocalScootyInput local = FindFirstObjectByType<LocalScootyInput>();
                if (local != null) _playerTransform = local.transform;
            }
            if (_playerView == null && _playerTransform != null)
            {
                _playerView = _playerTransform.GetComponent<ScootyView>();
            }
        }
    }
}
