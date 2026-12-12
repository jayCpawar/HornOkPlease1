namespace KalyanRush.Core
{
    /// <summary>
    /// High-level crash and respawn lifecycle state for visual fall & invulnerability blink feedback.
    /// </summary>
    public enum ScootyCrashState : byte
    {
        None = 0,
        Falling = 1,
        Respawning = 2
    }

    /// <summary>
    /// Value-type simulation snapshot consumed by presentation (audio, VFX, HUD, rig lean).
    /// </summary>
    public struct ScootyTelemetry
    {
        public float SpeedKmh;
        public float NormalizedSpeed;
        public float LeanAngle;
        public float SteerVisualAngle;
        public float DriftSlipAngle;
        public bool IsDrifting;
        public bool IsBoosting;
        public float BoostAmount;
        public ScootyCrashState CrashState;
        public float FallProgress;
        public sbyte FallSideSign;
        public bool IsGhosted;
        public bool IsDebugUnlimitedBoostActive;
    }
}
