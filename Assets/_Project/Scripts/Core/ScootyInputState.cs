namespace KalyanRush.Core
{
    /// <summary>
    /// Immutable per-tick decoupled racer control state shared across Touch, Keyboard, Gamepad, AI, and Remote inputs.
    /// </summary>
    public readonly struct ScootyInputState
    {
        public readonly float Steer;      // -1 (Left) to 1 (Right)
        public readonly float Throttle;   //  0 to 1 (Forward)
        public readonly bool Brake;
        public readonly bool Reverse;
        public readonly bool Drift;
        public readonly bool Boost;

        public ScootyInputState(
            float steer,
            float throttle,
            bool brake,
            bool reverse,
            bool drift,
            bool boost)
        {
            Steer = steer;
            Throttle = throttle;
            Brake = brake;
            Reverse = reverse;
            Drift = drift;
            Boost = boost;
        }
    }
}
