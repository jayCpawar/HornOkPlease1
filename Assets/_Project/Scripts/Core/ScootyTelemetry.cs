namespace KalyanRush.Core
{
    /// <summary>
    /// Lifecycle state tracking active riding, fast wipeout slide, and post-respawn ghost invulnerability.
    /// </summary>
    public enum ScootyLifeState : byte
    {
        Driving = 0,
        Wipeout = 1,
        RespawnInvulnerable = 2
    }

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
        public float PitchAngle;
        public float SteerVisualAngle;
        public float DriftSlipAngle;
        public bool IsDrifting;
        public bool IsVictoryRearLock;
        public bool IsBoosting;
        public bool IsGrounded;
        public bool IsDriftMiniTurboActive;
        public float BoostAmount;
        public ScootyLifeState LifeState;
        public ScootyCrashState CrashState;
        public float FallProgress;
        public sbyte FallSideSign;
        public float BalanceWobbleAmount;
        public float WipeoutTiltSide;
        public bool IsGhosted;
        public bool IsDebugUnlimitedBoostActive;
    }
}
