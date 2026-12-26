using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Lightweight zero-GC implementation of <see cref="IRaceContext"/> tracking the player
    /// and spawned AI competitors along a <see cref="BakedSplineAsset"/>.
    /// Driven exclusively via <see cref="SimulationRunner"/> (<see cref="IFixedTickable"/>).
    /// </summary>
    public sealed class RaceContextProvider : MonoBehaviour, IRaceContext, IFixedTickable
    {
        private const int MaxRacers = 16;
        private const int LocalSearchWindow = 40;
        private const float FallbackFullScanDistSqr = 900f; // 30m^2

        private struct RacerEntry
        {
            public int RacerId;
            public bool IsPlayer;
            public int ArchetypeIndex;
            public Transform Transform;
            public Rigidbody Rigidbody;
            public ScootyMotor Motor;
            public int LastSplineIndex;
            public float StartSplineDistance;
            public float AccumulatedDistance;
            public float LastSplineDistance;
            public bool HasInitialSample;
            public CompetitorSnapshot Snapshot;
        }

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private BakedSplineAsset _bakedSpline;

        private readonly RacerEntry[] _racers = new RacerEntry[MaxRacers];
        private int _racerCount;
        private int _playerSlot = -1;
        private int _leaderSlot = -1;
        private float _raceTimeSeconds;
        private bool _isRegistered;

        public float TrackLength => _bakedSpline != null ? _bakedSpline.TotalLength : 0f;
        public float RaceTimeSeconds => _raceTimeSeconds;
        public int ActiveRacerCount => _racerCount;
        public BakedSplineAsset BakedSpline => _bakedSpline;

        public void Initialize(SimulationRunner runner, BakedSplineAsset bakedSpline)
        {
            if (bakedSpline != null)
            {
                _bakedSpline = bakedSpline;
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
        }

        private void Awake()
        {
            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            }
        }

        private void OnEnable()
        {
            RegisterWithRunner();
        }

        private void OnDisable()
        {
            UnregisterFromRunner();
        }

        /// <summary>
        /// Clears all registered racers and resets race clock.
        /// </summary>
        public void ResetRaceContext()
        {
            _racerCount = 0;
            _playerSlot = -1;
            _leaderSlot = -1;
            _raceTimeSeconds = 0f;
        }

        /// <summary>
        /// Registers a player or AI racer for zero-GC tracking.
        /// Returns true when registered (or already present).
        /// </summary>
        public bool RegisterRacer(
            int racerId,
            bool isPlayer,
            Transform racerTransform,
            Rigidbody rb,
            ScootyMotor motor,
            int archetypeIndex = -1)
        {
            if (racerTransform == null)
            {
                return false;
            }

            for (int i = 0; i < _racerCount; i++)
            {
                if (_racers[i].RacerId == racerId)
                {
                    return true;
                }
            }

            if (_racerCount >= MaxRacers)
            {
                return false;
            }

            int slot = _racerCount++;
            RacerEntry entry = default;
            entry.RacerId = racerId;
            entry.IsPlayer = isPlayer;
            entry.ArchetypeIndex = archetypeIndex;
            entry.Transform = racerTransform;
            entry.Rigidbody = rb;
            entry.Motor = motor;
            entry.LastSplineIndex = -1;

            if (EvaluateSplineInternal(racerTransform.position, ref entry.LastSplineIndex, out float splineDist, out float laneOffset, out _, out _, out _))
            {
                entry.StartSplineDistance = splineDist;
                entry.LastSplineDistance = splineDist;
                entry.HasInitialSample = true;
                float speed = rb != null ? rb.linearVelocity.magnitude : 0f;
                Vector3 vel = rb != null ? rb.linearVelocity : Vector3.zero;
                entry.Snapshot = new CompetitorSnapshot(
                    racerId,
                    isPlayer,
                    racerTransform.position,
                    vel,
                    speed,
                    laneOffset,
                    0f,
                    splineDist,
                    archetypeIndex);
            }
            else
            {
                entry.Snapshot = new CompetitorSnapshot(
                    racerId,
                    isPlayer,
                    racerTransform.position,
                    Vector3.zero,
                    0f,
                    0f,
                    0f,
                    0f,
                    archetypeIndex);
            }

            _racers[slot] = entry;
            if (isPlayer)
            {
                _playerSlot = slot;
            }
            if (_leaderSlot < 0)
            {
                _leaderSlot = slot;
            }

            return true;
        }

        public void UnregisterRacer(int racerId)
        {
            for (int i = 0; i < _racerCount; i++)
            {
                if (_racers[i].RacerId != racerId)
                {
                    continue;
                }

                int last = _racerCount - 1;
                if (i != last)
                {
                    _racers[i] = _racers[last];
                }

                if (_playerSlot == i)
                {
                    _playerSlot = -1;
                }
                else if (i != last && _playerSlot == last)
                {
                    _playerSlot = i;
                }

                _racers[last] = default;
                _racerCount--;
                RecomputeLeaderSlot();
                return;
            }
        }

        public void FixedTick(float fixedDt)
        {
            _raceTimeSeconds += fixedDt;
            float trackLen = TrackLength;

            float bestProgress = float.MinValue;
            int bestSlot = -1;

            for (int i = 0; i < _racerCount; i++)
            {
                ref RacerEntry entry = ref _racers[i];
                if (entry.Transform == null)
                {
                    continue;
                }

                Vector3 pos = entry.Rigidbody != null ? entry.Rigidbody.position : entry.Transform.position;
                Vector3 vel = entry.Rigidbody != null ? entry.Rigidbody.linearVelocity : Vector3.zero;
                float speed = entry.Motor != null ? Mathf.Abs(entry.Motor.ForwardSpeedMps) : vel.magnitude;

                float splineDist = entry.LastSplineDistance;
                float laneOffset = entry.Snapshot.LaneOffset;

                if (EvaluateSplineInternal(pos, ref entry.LastSplineIndex, out float evalDist, out float evalLane, out _, out _, out _))
                {
                    if (!entry.HasInitialSample)
                    {
                        entry.StartSplineDistance = evalDist;
                        entry.LastSplineDistance = evalDist;
                        entry.HasInitialSample = true;
                    }
                    else if (trackLen > 0.01f)
                    {
                        float delta = evalDist - entry.LastSplineDistance;
                        if (delta < -trackLen * 0.5f) delta += trackLen;
                        else if (delta > trackLen * 0.5f) delta -= trackLen;

                        entry.AccumulatedDistance += delta;
                        entry.LastSplineDistance = evalDist;
                    }

                    splineDist = evalDist;
                    laneOffset = evalLane;
                }

                float normProgress = trackLen > 0.01f ? Mathf.Clamp01(entry.AccumulatedDistance / trackLen) : 0f;
                entry.Snapshot = new CompetitorSnapshot(
                    entry.RacerId,
                    entry.IsPlayer,
                    pos,
                    vel,
                    speed,
                    laneOffset,
                    normProgress,
                    splineDist,
                    entry.ArchetypeIndex);

                if (normProgress > bestProgress)
                {
                    bestProgress = normProgress;
                    bestSlot = i;
                }
            }

            _leaderSlot = bestSlot;
        }

        public bool EvaluateSplineAtDistance(
            float distance,
            out Vector3 position,
            out Vector3 tangent,
            out Vector3 right,
            out float roadWidth)
        {
            if (_bakedSpline == null || _bakedSpline.SampleCount == 0 || _bakedSpline.TotalLength <= 0.0001f)
            {
                position = Vector3.zero;
                tangent = Vector3.forward;
                right = Vector3.right;
                roadWidth = 12f;
                return false;
            }

            _bakedSpline.EvaluateAtDistance(distance, out position, out tangent, out right, out roadWidth);
            return true;
        }

        public bool EvaluateSplineAtWorldPosition(
            Vector3 worldPosition,
            out float splineDistance,
            out float laneOffset,
            out Vector3 tangent,
            out Vector3 right,
            out float roadWidth)
        {
            int hintIndex = -1;
            return EvaluateSplineInternal(worldPosition, ref hintIndex, out splineDistance, out laneOffset, out tangent, out right, out roadWidth);
        }

        public bool TryGetPlayerSnapshot(out CompetitorSnapshot player)
        {
            if (_playerSlot >= 0 && _playerSlot < _racerCount)
            {
                player = _racers[_playerSlot].Snapshot;
                return true;
            }

            player = default;
            return false;
        }

        public bool TryGetLeaderSnapshot(out CompetitorSnapshot leader)
        {
            if (_leaderSlot >= 0 && _leaderSlot < _racerCount)
            {
                leader = _racers[_leaderSlot].Snapshot;
                return true;
            }

            leader = default;
            return false;
        }

        public float GetRaceProgress(int racerId)
        {
            for (int i = 0; i < _racerCount; i++)
            {
                if (_racers[i].RacerId == racerId)
                {
                    return _racers[i].Snapshot.NormalizedProgress;
                }
            }

            return 0f;
        }

        public int GetNearbyCompetitorsNonAlloc(
            int selfRacerId,
            Vector3 origin,
            float radius,
            CompetitorSnapshot[] results)
        {
            if (results == null || results.Length == 0 || radius <= 0f)
            {
                return 0;
            }

            float radiusSqr = radius * radius;
            int written = 0;
            int maxWrite = results.Length;

            for (int i = 0; i < _racerCount && written < maxWrite; i++)
            {
                ref readonly CompetitorSnapshot snap = ref _racers[i].Snapshot;
                if (snap.RacerId == selfRacerId)
                {
                    continue;
                }

                float dx = snap.Position.x - origin.x;
                float dy = snap.Position.y - origin.y;
                float dz = snap.Position.z - origin.z;
                if ((dx * dx + dy * dy + dz * dz) <= radiusSqr)
                {
                    results[written++] = snap;
                }
            }

            return written;
        }

        private void RecomputeLeaderSlot()
        {
            float bestProgress = float.MinValue;
            int bestSlot = -1;
            for (int i = 0; i < _racerCount; i++)
            {
                float progress = _racers[i].Snapshot.NormalizedProgress;
                if (progress > bestProgress)
                {
                    bestProgress = progress;
                    bestSlot = i;
                }
            }
            _leaderSlot = bestSlot;
        }

        private bool EvaluateSplineInternal(
            Vector3 worldPosition,
            ref int hintIndex,
            out float splineDistance,
            out float laneOffset,
            out Vector3 tangent,
            out Vector3 right,
            out float roadWidth)
        {
            if (_bakedSpline == null || _bakedSpline.Positions == null || _bakedSpline.Positions.Length == 0)
            {
                splineDistance = 0f;
                laneOffset = 0f;
                tangent = Vector3.forward;
                right = Vector3.right;
                roadWidth = 12f;
                return false;
            }

            Vector3[] positions = _bakedSpline.Positions;
            int count = positions.Length;
            int bestIdx = 0;
            float bestDistSqr = float.MaxValue;

            if (hintIndex >= 0 && hintIndex < count)
            {
                for (int offset = -LocalSearchWindow; offset <= LocalSearchWindow; offset++)
                {
                    int idx = hintIndex + offset;
                    if (idx < 0) idx += count;
                    else if (idx >= count) idx -= count;

                    Vector3 p = positions[idx];
                    float dx = worldPosition.x - p.x;
                    float dy = worldPosition.y - p.y;
                    float dz = worldPosition.z - p.z;
                    float dSqr = dx * dx + dy * dy + dz * dz;
                    if (dSqr < bestDistSqr)
                    {
                        bestDistSqr = dSqr;
                        bestIdx = idx;
                    }
                }
            }

            if (hintIndex < 0 || bestDistSqr > FallbackFullScanDistSqr)
            {
                for (int i = 0; i < count; i++)
                {
                    Vector3 p = positions[i];
                    float dx = worldPosition.x - p.x;
                    float dy = worldPosition.y - p.y;
                    float dz = worldPosition.z - p.z;
                    float dSqr = dx * dx + dy * dy + dz * dz;
                    if (dSqr < bestDistSqr)
                    {
                        bestDistSqr = dSqr;
                        bestIdx = i;
                    }
                }
            }

            hintIndex = bestIdx;
            splineDistance = bestIdx * BakedSplineAsset.SampleIntervalMeters;

            Vector3 center = positions[bestIdx];
            tangent = (_bakedSpline.Tangents != null && bestIdx < _bakedSpline.Tangents.Length)
                ? _bakedSpline.Tangents[bestIdx]
                : Vector3.forward;
            right = (_bakedSpline.RightVectors != null && bestIdx < _bakedSpline.RightVectors.Length)
                ? _bakedSpline.RightVectors[bestIdx]
                : Vector3.right;
            roadWidth = (_bakedSpline.RoadWidths != null && bestIdx < _bakedSpline.RoadWidths.Length)
                ? _bakedSpline.RoadWidths[bestIdx]
                : 12f;

            Vector3 delta = worldPosition - center;
            laneOffset = Vector3.Dot(delta, right);
            return true;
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
