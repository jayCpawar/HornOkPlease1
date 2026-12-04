namespace KalyanRush.Core
{
    /// <summary>
    /// Value-type simulation snapshot consumed by presentation (audio, VFX, HUD, rig lean).
    /// </summary>
    public struct ScootyTelemetry
    {
        public float SpeedKmh;
        public float NormalizedSpeed;
        public float LeanAngle;
        public bool IsDrifting;
        public bool IsBoosting;
        public float BoostAmount;
        public bool IsGhosted;
    }
}
