using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Zero-GC abstraction allowing Saboteur AI (and future player power-ups) to deploy track hazards.
    /// </summary>
    public interface IHazardDropper
    {
        bool CanDropHazard(float currentTimeSeconds);
        bool TryDropHazard(int ownerRacerId, Vector3 worldPosition, Vector3 forward, float currentTimeSeconds);
    }

    /// <summary>
    /// Lightweight cooldown-gated fallback hazard dropper used until real pooled hazard prefabs exist.
    /// Tracks drop count and last drop pose for automated tests without allocating memory.
    /// </summary>
    public sealed class StubHazardDropper : IHazardDropper
    {
        private readonly float _cooldownSeconds;
        private float _lastDropTime = -999f;

        public int DropCount { get; private set; }
        public int LastOwnerRacerId { get; private set; } = -1;
        public Vector3 LastDropPosition { get; private set; }

        public StubHazardDropper(float cooldownSeconds = 6.0f)
        {
            _cooldownSeconds = Mathf.Max(0.1f, cooldownSeconds);
        }

        public bool CanDropHazard(float currentTimeSeconds)
        {
            return currentTimeSeconds - _lastDropTime >= _cooldownSeconds;
        }

        public bool TryDropHazard(int ownerRacerId, Vector3 worldPosition, Vector3 forward, float currentTimeSeconds)
        {
            if (!CanDropHazard(currentTimeSeconds))
            {
                return false;
            }

            _lastDropTime = currentTimeSeconds;
            LastOwnerRacerId = ownerRacerId;
            LastDropPosition = worldPosition;
            DropCount++;
            return true;
        }

        public void Reset()
        {
            _lastDropTime = -999f;
            LastOwnerRacerId = -1;
            LastDropPosition = Vector3.zero;
            DropCount = 0;
        }
    }
}
