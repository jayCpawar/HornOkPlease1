using System;
using System.Collections.Generic;
using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// High-speed, arrival-gated 2-phase Victory Drift controller:
    /// Phase A: Captures real racing entry momentum (clamped to [minApproachSpeed, maxApproachSpeed])
    ///          and advances along a smooth Cubic Bezier by arc-length velocity (distance += speed * dt)
    ///          straight to VictoryDriftAnchor's entry point.
    /// Phase B: Enters at 100% approach speed, whips early into ~96-deg drift via driftYawSnapCurve,
    ///          and scrubs smoothly down to 0 km/h along driftSlideLength using EaseOutCubic.
    /// Zero per-frame GC allocations.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VictoryDriftController : MonoBehaviour, IScootyInput, IFixedTickable
    {
        public enum VictoryPhase : byte
        {
            Inactive = 0,
            CenterApproach = 1,
            DriftStop = 2,
            Parked = 3
        }

        private const float ArrivalToleranceMeters = 0.40f;

        [Header("High-Speed Approach & Drift Tuning")]
        [Min(10f)] [SerializeField] private float _minApproachSpeed = 28f;
        [Min(15f)] [SerializeField] private float _maxApproachSpeed = 38f;
        [Range(12f, 26f)] [SerializeField] private float _driftSlideLength = 19.5f;
        [SerializeField] private float _peakDriftLeanDeg = 26f;
        [SerializeField] private float _peakCounterSteerDeg = 30f;
        [SerializeField] private float _peakBrakePitchDeg = 7.5f;
        [SerializeField] private float _parkedKickstandLeanDeg = -7.0f;
        [SerializeField] private float _parkedHandlebarTurnDeg = 16.0f;
        [SerializeField] private AnimationCurve _driftYawSnapCurve = new AnimationCurve(
            new Keyframe(0f, 0f, 0f, 0.8f),
            new Keyframe(0.18f, 0.22f, 1.8f, 1.9f),
            new Keyframe(0.55f, 0.78f, 1.1f, 0.8f),
            new Keyframe(0.82f, 0.98f, 0.25f, 0.1f),
            new Keyframe(1f, 1f, 0f, 0f));

        private ScootyMotor _motor;
        private Rigidbody _rb;
        private SimulationRunner _runner;
        private VictoryDriftZone _driftZone;
        private CompetitorSpawner _competitorSpawner;

        private int _originalLayer = -1;
        private int _ghostedLayer = -1;

        private VictoryPhase _phase = VictoryPhase.Inactive;
        private bool _isRegistered;
        private float _driftSign = 1f;

        // High-speed arc-length state
        private float _approachSpeedMps = 28f;
        private float _currentSpeedMps = 28f;
        private float _bezierDistanceTraveled;
        private float _bezierTotalArcLength = 20f;
        private float _driftProgress01;
        private float _phaseASmoothedLean;
        private float _phaseASmoothedSteer;
        private Vector3 _prevPhaseATangent = Vector3.forward;

        // Cubic Bezier Phase A control points
        private Vector3 _p0;
        private Vector3 _p1;
        private Vector3 _p2;
        private Vector3 _p3;
        private Vector3 _entryFwd = Vector3.forward;
        private Vector3 _parkedPos;
        private Quaternion _parkedRot = Quaternion.identity;

        private readonly List<(Collider a, Collider b)> _ignoredPairs = new List<(Collider, Collider)>(32);
        private readonly RaycastHit[] _roadHits = new RaycastHit[4];

        public VictoryPhase Phase => _phase;
        public float DriftSign => _driftSign;
        public float CurrentSpeedMps => _currentSpeedMps;
        public float SlideProgress01 => _driftProgress01;
        public Vector3 RoadForward => _entryFwd;
        public Vector3 EntryPos => _p3;
        public bool IsParked => _phase == VictoryPhase.Parked;
        public bool IsAIControlled => false;

        public event Action OnPhaseBDriftStarted;
        public event Action OnPhaseCParked;

        public ScootyInputState SampleInput() => default;

        private void Awake()
        {
            _motor = GetComponent<ScootyMotor>();
            _rb = GetComponent<Rigidbody>();
            _originalLayer = gameObject.layer;
            _ghostedLayer = LayerMask.NameToLayer("ScootyGhosted");
        }

        public void BeginVictoryDrift(
            ScootyMotor motor,
            SimulationRunner runner,
            RaceContextProvider raceContext,
            BakedSplineAsset bakedSpline = null)
        {
            if (motor != null) _motor = motor;
            if (_rb == null && _motor != null) _rb = _motor.GetComponent<Rigidbody>();
            _runner = runner;

            if (_driftZone == null) _driftZone = FindFirstObjectByType<VictoryDriftZone>();
            if (_competitorSpawner == null) _competitorSpawner = FindFirstObjectByType<CompetitorSpawner>();

            if (_originalLayer < 0) _originalLayer = gameObject.layer;
            if (_ghostedLayer >= 0) SetLayerRecursive(gameObject, _ghostedLayer);

            ApplyTwoLayerAiProtection(enable: true);

            // Capture real racing momentum at finish crossing (no pre-drift slowdown!)
            float rbHorizSpeed = 0f;
            if (_rb != null)
            {
                Vector3 v = _rb.linearVelocity;
                v.y = 0f;
                rbHorizSpeed = v.magnitude;
            }
            float rawEntrySpeed = Mathf.Max(_motor != null ? _motor.ForwardSpeedMps : 0f, rbHorizSpeed);
            _approachSpeedMps = Mathf.Clamp(rawEntrySpeed, _minApproachSpeed, Mathf.Max(_minApproachSpeed, _maxApproachSpeed));
            _currentSpeedMps = _approachSpeedMps;

            Vector3 startPos = _rb != null ? _rb.position : transform.position;
            Vector3 startFwd = transform.forward;
            startFwd.y = 0f;
            if (startFwd.sqrMagnitude < 0.0001f) startFwd = Vector3.forward;
            startFwd.Normalize();

            Vector3 entryPos;
            if (_driftZone != null)
            {
                _driftZone.GetEntryPose(out entryPos, out _entryFwd);
                _driftSign = _driftZone.PreferredDriftSideSign;
            }
            else
            {
                _entryFwd = startFwd;
                entryPos = startPos + startFwd * 20f;
                _driftSign = 1f;
            }

            float chord = Mathf.Max(4f, Vector3.Distance(startPos, entryPos));
            _p0 = startPos;
            _p1 = startPos + startFwd * (chord * 0.42f);
            _p2 = entryPos - _entryFwd * (chord * 0.42f);
            _p3 = entryPos;

            _bezierTotalArcLength = ApproximateBezierLength(_p0, _p1, _p2, _p3);
            _bezierDistanceTraveled = 0f;
            _driftProgress01 = 0f;
            _prevPhaseATangent = startFwd;
            _phaseASmoothedLean = 0f;
            _phaseASmoothedSteer = 0f;

            _phase = VictoryPhase.CenterApproach;
            enabled = true;

            RegisterWithRunner();
        }

        public void ResetVictoryDrift()
        {
            _phase = VictoryPhase.Inactive;
            _currentSpeedMps = 0f;
            _driftProgress01 = 0f;
            _phaseASmoothedLean = 0f;
            _phaseASmoothedSteer = 0f;
            ApplyTwoLayerAiProtection(enable: false);

            if (_motor != null)
            {
                _motor.PushVictoryPresentationPose(transform.position, transform.rotation, 0f, 0f, false, 0f, 0f, 0f, false);
            }

            if (_rb != null)
            {
                _rb.isKinematic = false;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }

            if (_originalLayer >= 0 && gameObject.layer != _originalLayer)
            {
                SetLayerRecursive(gameObject, _originalLayer);
            }

            UnregisterFromRunner();
            enabled = false;
        }

        private void OnDisable()
        {
            ApplyTwoLayerAiProtection(enable: false);
            UnregisterFromRunner();
        }

        private void OnDestroy()
        {
            ApplyTwoLayerAiProtection(enable: false);
        }

        public void FixedTick(float fixedDt)
        {
            if (_phase == VictoryPhase.Inactive || _motor == null) return;
            if (_phase == VictoryPhase.Parked) return;

            if (_phase == VictoryPhase.CenterApproach)
            {
                TickPhaseAHighSpeedBezier(fixedDt);
                return;
            }

            TickPhaseBHighSpeedDrift(fixedDt);
        }

        private void TickPhaseAHighSpeedBezier(float fixedDt)
        {
            _currentSpeedMps = _approachSpeedMps;
            _bezierDistanceTraveled += _currentSpeedMps * fixedDt;
            float t = _bezierTotalArcLength > 0.01f ? Mathf.Clamp01(_bezierDistanceTraveled / _bezierTotalArcLength) : 1f;

            Vector3 pos = EvaluateBezier(_p0, _p1, _p2, _p3, t);
            Vector3 tangent = EvaluateBezierTangent(_p0, _p1, _p2, _p3, t);
            tangent.y = 0f;
            if (tangent.sqrMagnitude < 0.0001f) tangent = _entryFwd;
            tangent.Normalize();

            pos = SnapToRoad(pos);
            Quaternion rot = Quaternion.LookRotation(tangent, Vector3.up);

            // Real motorcycle lane-carve lean & handlebar turn computed from instantaneous yaw rate (right turn = +Y cross = +lean)
            float crossY = Vector3.Cross(_prevPhaseATangent, tangent).y;
            float yawRate = fixedDt > 0.0001f ? crossY / fixedDt : 0f;
            _prevPhaseATangent = tangent;
            float targetLean = Mathf.Clamp(yawRate * 16f, -22f, 22f);
            float targetSteer = Mathf.Clamp(yawRate * 9f, -14f, 14f);
            float smooth = 1f - Mathf.Exp(-14f * fixedDt);
            _phaseASmoothedLean = Mathf.Lerp(_phaseASmoothedLean, targetLean, smooth);
            _phaseASmoothedSteer = Mathf.Lerp(_phaseASmoothedSteer, targetSteer, smooth);

            // Subtle anticipation rear-brake dip as scooty approaches the drift entry point
            float brakeAnticipation = Mathf.Clamp01((t - 0.80f) / 0.20f);
            float pitchDeg = brakeAnticipation * (_peakBrakePitchDeg * 0.45f);

            _motor.PushVictoryPresentationPose(
                pos, rot, _currentSpeedMps, _phaseASmoothedLean,
                isDrifting: false, driftSlipDeg: 0f,
                steerVisualDeg: _phaseASmoothedSteer, pitchDeg: pitchDeg, rearWheelLock: false);

            float distToEntry = Vector3.Distance(new Vector3(pos.x, 0f, pos.z), new Vector3(_p3.x, 0f, _p3.z));
            if (t >= 1f && distToEntry <= ArrivalToleranceMeters)
            {
                _phase = VictoryPhase.DriftStop;
                _driftProgress01 = 0f;
                OnPhaseBDriftStarted?.Invoke();
            }
        }

        private void TickPhaseBHighSpeedDrift(float fixedDt)
        {
            float slideLen = Mathf.Max(8f, _driftSlideLength);
            // Constant tire-friction deceleration: du/dt = v0 / (2 * L), so distance(u) = L*(1 - (1-u)^2) and v(u) = v0*(1-u).
            // Eliminates the sluggish tail crawl and matches exact physical braking duration T = 2*L/v0 (~1.3s game time).
            float slideDurationGameSec = Mathf.Max(0.8f, (2f * slideLen) / Mathf.Max(10f, _approachSpeedMps));
            _driftProgress01 = Mathf.Clamp01(_driftProgress01 + fixedDt / slideDurationGameSec);

            float u = _driftProgress01;
            _currentSpeedMps = _approachSpeedMps * (1f - u);
            if (u >= 0.985f) _currentSpeedMps = 0f;

            // Smooth S-curve yaw sweep (tail initiates naturally while moving forward, then commits across arc)
            float yawFraction = _driftYawSnapCurve != null ? _driftYawSnapCurve.Evaluate(u) : u;

            Vector3 pos;
            Quaternion rot;
            if (_driftZone != null)
            {
                _driftZone.GetDriftPose(u, _driftSign, slideLen, _driftZone.DriftAngleDeg, out pos, out rot, yawFraction);
            }
            else
            {
                float maxLat = 1.65f;
                float inv = 1f - u;
                float forwardEase = 1f - inv * inv;
                float latT = SmoothStep(Mathf.Clamp01((u - 0.08f) / 0.84f));
                Vector3 right = new Vector3(_entryFwd.z, 0f, -_entryFwd.x);
                pos = _p3 + _entryFwd * (slideLen * forwardEase) + right * (_driftSign * Mathf.Sin(latT * Mathf.PI * 0.5f) * maxLat);
                rot = Quaternion.LookRotation(_entryFwd, Vector3.up) * Quaternion.Euler(0f, _driftSign * 96f * yawFraction, 0f);
            }

            float speedRatio = _minApproachSpeed > 0.1f ? Mathf.Clamp01(_currentSpeedMps / _minApproachSpeed) : 1f;
            bool isDrifting = u < 0.88f && _currentSpeedMps > 1.4f;
            bool rearWheelLock = u < 0.80f && _currentSpeedMps > 2.2f;

            // 1. Lean INTO the drift (+_driftSign = tilts RIGHT on a right turn!), with damped grip-catch rebound -> kickstand settle
            float leanDeg;
            if (u < 0.72f)
            {
                float rampIn = SmoothStep(Mathf.Clamp01(u / 0.18f));
                float taperOut = Mathf.Lerp(1f, 0.58f, Mathf.Clamp01((u - 0.38f) / 0.34f));
                leanDeg = _driftSign * _peakDriftLeanDeg * rampIn * taperOut;
            }
            else
            {
                float catchT = Mathf.Clamp01((u - 0.72f) / 0.28f);
                float startLean = _driftSign * _peakDriftLeanDeg * 0.58f;
                // Damped spring catch wobble as rear tire regains traction, settling onto left kickstand angle
                float springDecay = (1f - catchT) * (1f - catchT);
                float rebound = -_driftSign * 5.5f * Mathf.Sin(catchT * Mathf.PI) * springDecay;
                leanDeg = Mathf.Lerp(startLean, _parkedKickstandLeanDeg, SmoothStep(catchT)) + rebound;
            }

            // 2. Real counter-steering: front wheel turns OPPOSITE the drift yaw (-_driftSign) to point along travel vector,
            //    then settles to a stylish slightly-turned parked handlebar angle.
            float steerVisualDeg;
            if (u < 0.76f)
            {
                float counterIn = SmoothStep(Mathf.Clamp01(u / 0.16f));
                float counterHold = Mathf.Lerp(1f, 0.72f, Mathf.Clamp01((u - 0.45f) / 0.31f));
                steerVisualDeg = -_driftSign * _peakCounterSteerDeg * counterIn * counterHold;
            }
            else
            {
                float settleT = SmoothStep(Mathf.Clamp01((u - 0.76f) / 0.24f));
                float startSteer = -_driftSign * _peakCounterSteerDeg * 0.72f;
                float parkedSteer = -_driftSign * _parkedHandlebarTurnDeg;
                steerVisualDeg = Mathf.Lerp(startSteer, parkedSteer, settleT);
            }

            // 3. Braking pitch nose-dive (+X tilts nose down under hard rear braking), rebounding gently on stop
            float pitchDeg;
            if (u < 0.68f)
            {
                float diveIn = SmoothStep(Mathf.Clamp01(u / 0.12f));
                float holdRatio = Mathf.Lerp(1f, 0.55f, Mathf.Clamp01((u - 0.20f) / 0.48f));
                pitchDeg = _peakBrakePitchDeg * diveIn * holdRatio;
            }
            else
            {
                float reboundT = Mathf.Clamp01((u - 0.68f) / 0.32f);
                float startPitch = _peakBrakePitchDeg * 0.55f;
                float forkUnload = -3.2f * Mathf.Sin(reboundT * Mathf.PI) * (1f - reboundT * 0.5f);
                pitchDeg = Mathf.Lerp(startPitch, 0f, SmoothStep(reboundT)) + forkUnload;
            }

            // Subtle secondary whip only (NO double-stacked +28 deg over-rotation on top of the Rigidbody's 96 deg slide!)
            float slipDeg = isDrifting ? (_driftSign * 5.0f * Mathf.Sin(u * Mathf.PI) * speedRatio) : 0f;

            _motor.PushVictoryPresentationPose(pos, rot, _currentSpeedMps, leanDeg, isDrifting, slipDeg, steerVisualDeg, pitchDeg, rearWheelLock);

            if (u >= 1f)
            {
                _phase = VictoryPhase.Parked;
                _currentSpeedMps = 0f;
                if (_driftZone != null)
                {
                    _driftZone.GetDriftPose(1f, _driftSign, slideLen, _driftZone.DriftAngleDeg, out pos, out rot, 1f);
                }
                _parkedPos = pos;
                _parkedRot = rot;
                _motor.PushVictoryPresentationPose(
                    _parkedPos, _parkedRot, 0f, _parkedKickstandLeanDeg,
                    isDrifting: false, driftSlipDeg: 0f,
                    steerVisualDeg: -_driftSign * _parkedHandlebarTurnDeg, pitchDeg: 0f, rearWheelLock: false);
                OnPhaseCParked?.Invoke();
            }
        }

        private static float SmoothStep(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        private void ApplyTwoLayerAiProtection(bool enable)
        {
            for (int i = 0; i < _ignoredPairs.Count; i++)
            {
                var pair = _ignoredPairs[i];
                if (pair.a != null && pair.b != null)
                {
                    Physics.IgnoreCollision(pair.a, pair.b, false);
                }
            }
            _ignoredPairs.Clear();

            if (!enable)
            {
                AIInputProvider.SetVictoryExclusionZone(false, Vector3.zero, 6f);
                return;
            }

            Vector3 zoneCenter = _driftZone != null ? _driftZone.transform.position : transform.position;
            float zoneRadius = _driftZone != null ? _driftZone.SafetyRadius * 2f : 6f;
            AIInputProvider.SetVictoryExclusionZone(true, zoneCenter, zoneRadius);

            if (_competitorSpawner == null) return;
            Collider[] playerCols = GetComponentsInChildren<Collider>(true);
            int aiCount = _competitorSpawner.SpawnedCount;
            for (int i = 0; i < aiCount; i++)
            {
                if (_competitorSpawner.TryGetSpawnedAgent(i, out _, out ScootyMotor aiMotor) && aiMotor != null)
                {
                    Collider[] aiCols = aiMotor.GetComponentsInChildren<Collider>(true);
                    for (int p = 0; p < playerCols.Length; p++)
                    {
                        Collider pc = playerCols[p];
                        if (pc == null || pc.isTrigger) continue;
                        for (int a = 0; a < aiCols.Length; a++)
                        {
                            Collider ac = aiCols[a];
                            if (ac == null || ac.isTrigger) continue;
                            Physics.IgnoreCollision(pc, ac, true);
                            _ignoredPairs.Add((pc, ac));
                        }
                    }
                }
            }
        }

        private Vector3 SnapToRoad(Vector3 candidate)
        {
            int trackRoad = LayerMask.NameToLayer("TrackRoad");
            int mask = trackRoad >= 0 ? (1 << trackRoad) : Physics.DefaultRaycastLayers;
            int hits = Physics.RaycastNonAlloc(candidate + Vector3.up * 6f, Vector3.down, _roadHits, 16f, mask, QueryTriggerInteraction.Ignore);
            if (hits > 0)
            {
                float bestY = float.NegativeInfinity;
                bool found = false;
                for (int i = 0; i < hits; i++)
                {
                    if (_roadHits[i].collider == null || _roadHits[i].collider.isTrigger) continue;
                    if (_roadHits[i].point.y > bestY) { bestY = _roadHits[i].point.y; found = true; }
                }
                if (found) return new Vector3(candidate.x, bestY + 0.55f, candidate.z);
            }
            return candidate;
        }

        private static float ApproximateBezierLength(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            float len = 0f;
            Vector3 prev = p0;
            const int segs = 8;
            for (int i = 1; i <= segs; i++)
            {
                Vector3 pt = EvaluateBezier(p0, p1, p2, p3, (float)i / segs);
                len += Vector3.Distance(prev, pt);
                prev = pt;
            }
            return len;
        }

        private static Vector3 EvaluateBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            return (u * u * u) * p0 + (3f * u * u * t) * p1 + (3f * u * t * t) * p2 + (t * t * t) * p3;
        }

        private static Vector3 EvaluateBezierTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            return 3f * u * u * (p1 - p0) + 6f * u * t * (p2 - p1) + 3f * t * t * (p3 - p2);
        }

        private static void SetLayerRecursive(GameObject root, int layer)
        {
            root.layer = layer;
            Transform t = root.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (c != null) SetLayerRecursive(c.gameObject, layer);
            }
        }

        private void RegisterWithRunner()
        {
            if (!_isRegistered && _runner != null)
            {
                _runner.Register(this);
                _isRegistered = true;
            }
        }

        private void UnregisterFromRunner()
        {
            if (_isRegistered && _runner != null)
            {
                _runner.Unregister(this);
                _isRegistered = false;
            }
        }
    }
}
