using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Value-type pickup target returned by <see cref="IPickupScanner"/>.
    /// </summary>
    public readonly struct PickupCandidate
    {
        public readonly int Id;
        public readonly Vector3 Position;
        public readonly float DistanceAhead;
        public readonly float LaneOffset;
        public readonly byte PickupType;

        public PickupCandidate(int id, Vector3 position, float distanceAhead, float laneOffset, byte pickupType = 0)
        {
            Id = id;
            Position = position;
            DistanceAhead = distanceAhead;
            LaneOffset = laneOffset;
            PickupType = pickupType;
        }
    }

    /// <summary>
    /// Zero-GC abstraction for scanning upcoming pickups/power-ups along the track.
    /// </summary>
    public interface IPickupScanner
    {
        bool TryFindNearestPickupAhead(
            Vector3 origin,
            Vector3 forward,
            float maxDistance,
            float maxLateralOffset,
            out PickupCandidate candidate);
    }

    /// <summary>
    /// Lightweight fallback scanner used when real track pickups are not yet spawned.
    /// Keeps Scavenger AI safe and zero-GC until real pickup pools plug in.
    /// </summary>
    public sealed class NullPickupScanner : IPickupScanner
    {
        public static readonly NullPickupScanner Instance = new NullPickupScanner();

        private NullPickupScanner() { }

        public bool TryFindNearestPickupAhead(
            Vector3 origin,
            Vector3 forward,
            float maxDistance,
            float maxLateralOffset,
            out PickupCandidate candidate)
        {
            candidate = default;
            return false;
        }
    }
}
