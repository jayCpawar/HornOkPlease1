using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Immutable zero-GC snapshot of a racer's state on the circuit.
    /// </summary>
    public readonly struct CompetitorSnapshot
    {
        public readonly int RacerId;
        public readonly bool IsPlayer;
        public readonly Vector3 Position;
        public readonly Vector3 Velocity;
        public readonly float SpeedMps;
        public readonly float LaneOffset;
        public readonly float NormalizedProgress;
        public readonly float SplineDistance;
        public readonly int ArchetypeIndex;

        public CompetitorSnapshot(
            int racerId,
            bool isPlayer,
            Vector3 position,
            Vector3 velocity,
            float speedMps,
            float laneOffset,
            float normalizedProgress,
            float splineDistance,
            int archetypeIndex = -1)
        {
            RacerId = racerId;
            IsPlayer = isPlayer;
            Position = position;
            Velocity = velocity;
            SpeedMps = speedMps;
            LaneOffset = laneOffset;
            NormalizedProgress = normalizedProgress;
            SplineDistance = splineDistance;
            ArchetypeIndex = archetypeIndex;
        }
    }

    /// <summary>
    /// Read-only race context shared by AI drivers, motive brains, and future race HUD/telemetry.
    /// All query methods are non-allocating.
    /// </summary>
    public interface IRaceContext
    {
        float TrackLength { get; }
        float RaceTimeSeconds { get; }
        int ActiveRacerCount { get; }

        bool EvaluateSplineAtDistance(
            float distance,
            out Vector3 position,
            out Vector3 tangent,
            out Vector3 right,
            out float roadWidth);

        bool EvaluateSplineAtWorldPosition(
            Vector3 worldPosition,
            out float splineDistance,
            out float laneOffset,
            out Vector3 tangent,
            out Vector3 right,
            out float roadWidth);

        bool TryGetPlayerSnapshot(out CompetitorSnapshot player);

        bool TryGetLeaderSnapshot(out CompetitorSnapshot leader);

        float GetRaceProgress(int racerId);

        int GetNearbyCompetitorsNonAlloc(
            int selfRacerId,
            Vector3 origin,
            float radius,
            CompetitorSnapshot[] results);
    }
}
