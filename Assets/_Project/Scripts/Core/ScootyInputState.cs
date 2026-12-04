namespace KalyanRush.Core
{
    /// <summary>
    /// Immutable per-tick racer control state shared across Local, AI, and Remote input providers.
    /// </summary>
    public readonly struct ScootyInputState
    {
        public readonly float Throttle;     // -1 to 1
        public readonly float Steer;        // -1 to 1
        public readonly bool IsDrifting;
        public readonly bool BoostPressed;

        public ScootyInputState(float throttle, float steer, bool isDrifting, bool boostPressed)
        {
            Throttle = throttle;
            Steer = steer;
            IsDrifting = isDrifting;
            BoostPressed = boostPressed;
        }
    }
}
