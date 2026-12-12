using System;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Pre-allocated touch state buffer written directly by ergonomic mobile touch controls
    /// and sampled without allocations by <see cref="LocalScootyInput"/>.
    /// </summary>
    [Serializable]
    public sealed class TouchInputBuffer
    {
        public float SteerAxis;
        public bool SteerHeld;

        public bool ForwardHeld;
        public bool SwipeBoostTriggered;
        public bool SwipeBoostHeld;
        public float SwipeBoostProgress;

        public bool BackHeld;
        public bool BackPressedPulse;

        public bool AnyHeld => SteerHeld || ForwardHeld || BackHeld;

        public void Clear()
        {
            SteerAxis = 0f;
            SteerHeld = false;
            ForwardHeld = false;
            SwipeBoostTriggered = false;
            SwipeBoostHeld = false;
            SwipeBoostProgress = 0f;
            BackHeld = false;
            BackPressedPulse = false;
        }
    }
}
