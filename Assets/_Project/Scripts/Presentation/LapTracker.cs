using System;
using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Pure zero-GC sequential spline/checkpoint lap, rank, wrong-way, and lap-time tracker
    /// supporting up to 16 racers along a <see cref="BakedSplineAsset"/>.
    /// Prevents reverse-crossing exploits by requiring progressive normalized sector traversal
    /// (0.25 -> 0.50 -> 0.75 -> wrap) before crediting a lap.
    /// Driven explicitly by <see cref="RaceStateManager"/> (no Update/FixedUpdate methods).
    /// </summary>
    public sealed class LapTracker : MonoBehaviour
    {
        public const int MaxRacers = 16;
        private const int LocalSearchWindow = 40;
        private const float FallbackFullScanDistSqr = 900f; // 30m^2

        private const float WrongWayDotThreshold = -0.35f;
        private const float WrongWayHoldSeconds = 1.2f;
        private const float MinSpeedForWrongWayMps = 2.0f;

        private const float Sector1Threshold = 0.25f;
        private const float Sector2Threshold = 0.50f;
        private const float Sector3Threshold = 0.75f;
        private const float WrapLowThreshold = 0.25f;
        private const float WrapHighThreshold = 0.75f;

        private struct TrackedRacer
        {
            public int RacerId;
            public string DisplayName;
            public Color BodyColor;
            public bool IsPlayer;
            public Transform Transform;
            public Rigidbody Rigidbody;

            public int LastSplineIndex;
            public float StartNormalizedOffset;
            public float RawNormalizedPos;
            public float NormalizedProgress; // Relative to racer's start line [0..1)
            public int CompletedLaps;
            public byte SectorProgress; // 0: start, 1: passed 0.25, 2: passed 0.50, 3: passed 0.75
            public float RaceProgressTotal; // CompletedLaps + NormalizedProgress (clamped to targetLaps on finish)

            public float LapStartTime;
            public float BestLapSeconds;
            public float TotalFinishTimeSeconds;
            public bool IsFinished;
            public int Rank;
        }

        [Header("Spline Reference")]
        [SerializeField] private BakedSplineAsset _bakedSpline;

        private readonly TrackedRacer[] _racers = new TrackedRacer[MaxRacers];
        private readonly int[] _sortOrder = new int[MaxRacers];
        private int _racerCount;
        private int _playerSlot = -1;

        private int _targetLaps = 3;
        private float _raceElapsedTime;
        private float _wrongWayTimer;
        private bool _isWrongWay;
        private bool _finalLapTriggered;
        private int _lastPlayerPosition = -1;

        public event Action OnFinalLapStarted;
        public event Action<int, int> OnPositionChanged;
        public event Action<int> OnPlayerFinished; // passes final rank

        public int RacerCount => _racerCount;
        public int TargetLaps => _targetLaps;
        public float RaceElapsedTime => _raceElapsedTime;
        public bool IsWrongWay => _isWrongWay;
        public BakedSplineAsset BakedSpline => _bakedSpline;

        public int PlayerCurrentLap
        {
            get
            {
                if (_playerSlot < 0 || _playerSlot >= _racerCount) return 1;
                int lap = _racers[_playerSlot].CompletedLaps + 1;
                return Mathf.Clamp(lap, 1, Mathf.Max(1, _targetLaps));
            }
        }

        public int PlayerPosition
        {
            get
            {
                if (_playerSlot < 0 || _playerSlot >= _racerCount) return 1;
                return Mathf.Max(1, _racers[_playerSlot].Rank);
            }
        }

        public float PlayerCurrentLapTime
        {
            get
            {
                if (_playerSlot < 0 || _playerSlot >= _racerCount) return 0f;
                ref readonly TrackedRacer p = ref _racers[_playerSlot];
                if (p.IsFinished) return p.BestLapSeconds;
                return Mathf.Max(0f, _raceElapsedTime - p.LapStartTime);
            }
        }

        public float PlayerBestLapTime
        {
            get
            {
                if (_playerSlot < 0 || _playerSlot >= _racerCount) return 0f;
                return _racers[_playerSlot].BestLapSeconds;
            }
        }

        public float PlayerNormalizedProgress
        {
            get
            {
                if (_playerSlot < 0 || _playerSlot >= _racerCount) return 0f;
                return _racers[_playerSlot].NormalizedProgress;
            }
        }

        public void SetSpline(BakedSplineAsset spline)
        {
            if (spline != null)
            {
                _bakedSpline = spline;
            }
        }

        public void ResetTracker(int targetLaps)
        {
            _racerCount = 0;
            _playerSlot = -1;
            _targetLaps = Mathf.Max(1, targetLaps);
            _raceElapsedTime = 0f;
            _wrongWayTimer = 0f;
            _isWrongWay = false;
            _finalLapTriggered = false;
            _lastPlayerPosition = -1;
        }

        /// <summary>
        /// Registers a racer (player or AI) into the lap tracker. Zero allocations.
        /// </summary>
        public bool RegisterRacer(
            int racerId,
            string displayName,
            Color bodyColor,
            bool isPlayer,
            Transform racerTransform,
            Rigidbody rb = null)
        {
            if (racerTransform == null || _racerCount >= MaxRacers)
            {
                return false;
            }

            for (int i = 0; i < _racerCount; i++)
            {
                if (_racers[i].RacerId == racerId)
                {
                    if (!string.IsNullOrEmpty(displayName))
                    {
                        _racers[i].DisplayName = displayName;
                    }
                    _racers[i].BodyColor = bodyColor;
                    _racers[i].IsPlayer = isPlayer;
                    _racers[i].Transform = racerTransform;
                    _racers[i].Rigidbody = rb != null ? rb : racerTransform.GetComponent<Rigidbody>();
                    if (isPlayer)
                    {
                        _playerSlot = i;
                    }
                    return true;
                }
            }

            int slot = _racerCount++;
            TrackedRacer entry = default;
            entry.RacerId = racerId;
            entry.DisplayName = string.IsNullOrEmpty(displayName) ? (isPlayer ? "YOU" : $"AI {racerId}") : displayName;
            entry.BodyColor = bodyColor;
            entry.IsPlayer = isPlayer;
            entry.Transform = racerTransform;
            entry.Rigidbody = rb != null ? rb : racerTransform.GetComponent<Rigidbody>();
            entry.LastSplineIndex = -1;
            entry.Rank = slot + 1;

            if (TryEvaluateClosestSpline(racerTransform.position, ref entry.LastSplineIndex, out float normPos, out _))
            {
                entry.StartNormalizedOffset = normPos;
                entry.RawNormalizedPos = normPos;
            }

            _racers[slot] = entry;
            _sortOrder[slot] = slot;

            if (isPlayer)
            {
                _playerSlot = slot;
                _lastPlayerPosition = entry.Rank;
            }

            return true;
        }

        public void UpdateRacerMetadata(int racerId, string displayName, Color bodyColor)
        {
            for (int i = 0; i < _racerCount; i++)
            {
                if (_racers[i].RacerId == racerId)
                {
                    if (!string.IsNullOrEmpty(displayName))
                    {
                        _racers[i].DisplayName = displayName;
                    }
                    _racers[i].BodyColor = bodyColor;
                    return;
                }
            }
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

                RecomputeRankings();

                if (_playerSlot >= 0 && _playerSlot < _racerCount)
                {
                    int newPos = _racers[_playerSlot].Rank;
                    if (newPos != _lastPlayerPosition)
                    {
                        _lastPlayerPosition = newPos;
                        OnPositionChanged?.Invoke(newPos, _racerCount);
                    }
                }
                return;
            }
        }

        /// <summary>
        /// Advances timers, sequential sector checkpoints, wrong-way detection, and live rankings.
        /// Call from <see cref="RaceStateManager.Tick"/> while in <see cref="RaceState.Racing"/>.
        /// </summary>
        public void Step(float dt, bool checkFinishAndLaps)
        {
            if (dt <= 0f || _racerCount == 0)
            {
                return;
            }

            _raceElapsedTime += dt;

            for (int i = 0; i < _racerCount; i++)
            {
                ref TrackedRacer r = ref _racers[i];
                if (r.Transform == null)
                {
                    continue;
                }

                Vector3 pos = r.Rigidbody != null ? r.Rigidbody.position : r.Transform.position;
                if (!TryEvaluateClosestSpline(pos, ref r.LastSplineIndex, out float rawNorm, out Vector3 tangent))
                {
                    continue;
                }

                float prevRelNorm = r.NormalizedProgress;
                float relNorm = Mathf.Repeat(rawNorm - r.StartNormalizedOffset, 1f);
                r.RawNormalizedPos = rawNorm;

                if (!r.IsFinished && checkFinishAndLaps)
                {
                    // Strict forward sector gating prevents reverse-crossing start-line exploits.
                    if (r.SectorProgress == 0 && relNorm >= Sector1Threshold && relNorm < Sector2Threshold)
                    {
                        r.SectorProgress = 1;
                    }
                    else if (r.SectorProgress == 1 && relNorm >= Sector2Threshold && relNorm < Sector3Threshold)
                    {
                        r.SectorProgress = 2;
                    }
                    else if (r.SectorProgress == 2 && relNorm >= Sector3Threshold)
                    {
                        r.SectorProgress = 3;
                    }

                    // Valid lap completion requires having reached sector 3 (>= 0.75) and wrapping into < 0.25.
                    bool validWrap = r.SectorProgress == 3 && prevRelNorm >= WrapHighThreshold && relNorm < WrapLowThreshold;
                    if (validWrap)
                    {
                        float lapDuration = Mathf.Max(0.01f, _raceElapsedTime - r.LapStartTime);
                        if (r.BestLapSeconds <= 0f || lapDuration < r.BestLapSeconds)
                        {
                            r.BestLapSeconds = lapDuration;
                        }

                        r.CompletedLaps++;
                        r.SectorProgress = 0;
                        r.LapStartTime = _raceElapsedTime;

                        if (r.CompletedLaps >= _targetLaps)
                        {
                            r.IsFinished = true;
                            r.TotalFinishTimeSeconds = _raceElapsedTime;
                            r.NormalizedProgress = 0f;
                            r.RaceProgressTotal = _targetLaps;
                        }
                        else if (r.IsPlayer && !_finalLapTriggered && _targetLaps >= 2 && r.CompletedLaps == _targetLaps - 1)
                        {
                            _finalLapTriggered = true;
                            OnFinalLapStarted?.Invoke();
                        }
                    }
                }

                if (!r.IsFinished)
                {
                    r.NormalizedProgress = relNorm;
                    // Guard against negative wrap before first sector crossing (e.g. reversing slightly off the grid).
                    float effectiveProgress = (r.SectorProgress == 0 && relNorm > WrapHighThreshold)
                        ? relNorm - 1f
                        : relNorm;
                    r.RaceProgressTotal = r.CompletedLaps + effectiveProgress;
                }

                if (r.IsPlayer)
                {
                    UpdateWrongWay(dt, in r, tangent);
                }
            }

            RecomputeRankings();

            if (_playerSlot >= 0 && _playerSlot < _racerCount)
            {
                int newPos = _racers[_playerSlot].Rank;
                if (newPos != _lastPlayerPosition)
                {
                    _lastPlayerPosition = newPos;
                    OnPositionChanged?.Invoke(newPos, _racerCount);
                }

                if (checkFinishAndLaps && _racers[_playerSlot].IsFinished)
                {
                    OnPlayerFinished?.Invoke(newPos);
                }
            }
        }

        /// <summary>
        /// Writes sorted standings into <paramref name="buffer"/> with zero heap allocations.
        /// Returns the number of entries written.
        /// </summary>
        public int GetStandingsNonAlloc(RacerStandingEntry[] buffer)
        {
            if (buffer == null || buffer.Length == 0 || _racerCount == 0)
            {
                return 0;
            }

            int count = Mathf.Min(_racerCount, buffer.Length);
            for (int i = 0; i < count; i++)
            {
                int slot = _sortOrder[i];
                ref readonly TrackedRacer r = ref _racers[slot];
                float totalTime = r.IsFinished ? r.TotalFinishTimeSeconds : _raceElapsedTime;

                buffer[i] = new RacerStandingEntry(
                    r.RacerId,
                    r.DisplayName,
                    r.BodyColor,
                    r.IsPlayer,
                    r.Rank,
                    r.CompletedLaps,
                    r.NormalizedProgress,
                    r.RaceProgressTotal,
                    totalTime,
                    r.BestLapSeconds,
                    r.IsFinished);
            }

            return count;
        }

        public void ClearWrongWay()
        {
            _wrongWayTimer = 0f;
            _isWrongWay = false;
        }

        private void UpdateWrongWay(float dt, in TrackedRacer player, Vector3 splineTangent)
        {
            Vector3 flatTan = new Vector3(splineTangent.x, 0f, splineTangent.z);
            Vector3 flatFwd = new Vector3(player.Transform.forward.x, 0f, player.Transform.forward.z);
            float speed = player.Rigidbody != null ? player.Rigidbody.linearVelocity.magnitude : 0f;

            if (flatTan.sqrMagnitude < 0.0001f || flatFwd.sqrMagnitude < 0.0001f || speed < MinSpeedForWrongWayMps)
            {
                _wrongWayTimer = Mathf.Max(0f, _wrongWayTimer - dt * 2f);
                if (_wrongWayTimer <= 0f)
                {
                    _isWrongWay = false;
                }
                return;
            }

            float dot = Vector3.Dot(flatFwd.normalized, flatTan.normalized);
            if (dot < WrongWayDotThreshold)
            {
                _wrongWayTimer += dt;
                if (_wrongWayTimer >= WrongWayHoldSeconds)
                {
                    _isWrongWay = true;
                }
            }
            else
            {
                _wrongWayTimer = 0f;
                _isWrongWay = false;
            }
        }

        private void RecomputeRankings()
        {
            for (int i = 0; i < _racerCount; i++)
            {
                _sortOrder[i] = i;
            }

            // Zero-GC insertion sort (max 16 racers).
            for (int i = 1; i < _racerCount; i++)
            {
                int keySlot = _sortOrder[i];
                int j = i - 1;
                while (j >= 0 && CompareSlots(keySlot, _sortOrder[j]) < 0)
                {
                    _sortOrder[j + 1] = _sortOrder[j];
                    j--;
                }
                _sortOrder[j + 1] = keySlot;
            }

            for (int i = 0; i < _racerCount; i++)
            {
                _racers[_sortOrder[i]].Rank = i + 1;
            }
        }

        private int CompareSlots(int slotA, int slotB)
        {
            ref readonly TrackedRacer a = ref _racers[slotA];
            ref readonly TrackedRacer b = ref _racers[slotB];

            if (a.IsFinished != b.IsFinished)
            {
                return a.IsFinished ? -1 : 1;
            }

            if (a.IsFinished && b.IsFinished)
            {
                int timeCmp = a.TotalFinishTimeSeconds.CompareTo(b.TotalFinishTimeSeconds);
                if (timeCmp != 0) return timeCmp;
            }
            else
            {
                // Higher progress ranks earlier.
                int progCmp = b.RaceProgressTotal.CompareTo(a.RaceProgressTotal);
                if (progCmp != 0) return progCmp;
            }

            return a.RacerId.CompareTo(b.RacerId);
        }

        private bool TryEvaluateClosestSpline(
            Vector3 worldPos,
            ref int hintIndex,
            out float normalizedPos,
            out Vector3 tangent)
        {
            if (_bakedSpline == null || _bakedSpline.Positions == null || _bakedSpline.Positions.Length == 0 || _bakedSpline.TotalLength <= 0.001f)
            {
                normalizedPos = 0f;
                tangent = Vector3.forward;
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
                    float dx = worldPos.x - p.x;
                    float dy = worldPos.y - p.y;
                    float dz = worldPos.z - p.z;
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
                    float dx = worldPos.x - p.x;
                    float dy = worldPos.y - p.y;
                    float dz = worldPos.z - p.z;
                    float dSqr = dx * dx + dy * dy + dz * dz;
                    if (dSqr < bestDistSqr)
                    {
                        bestDistSqr = dSqr;
                        bestIdx = i;
                    }
                }
            }

            hintIndex = bestIdx;
            float dist = bestIdx * BakedSplineAsset.SampleIntervalMeters;
            normalizedPos = Mathf.Repeat(dist / _bakedSpline.TotalLength, 1f);

            tangent = (_bakedSpline.Tangents != null && bestIdx < _bakedSpline.Tangents.Length)
                ? _bakedSpline.Tangents[bestIdx]
                : Vector3.forward;
            return true;
        }
    }
}
