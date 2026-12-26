using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// Zero-GC intent command sent from a high-level AI motive/utility brain to <see cref="AIInputProvider"/>.
    /// Decouples tactical decision-making from low-level spline steering, obstacle avoidance, and watchdog recovery.
    /// </summary>
    public readonly struct AIDriveIntent
    {
        public readonly float TargetLaneOffset;
        public readonly float SpeedScale;
        public readonly float AggressionBias;
        public readonly bool ForceDrift;
        public readonly bool ForceBoost;
        public readonly bool ShouldHoldBoost;
        public readonly Vector3 OverrideSteerTarget;
        public readonly bool HasOverrideSteerTarget;

        public static AIDriveIntent Default => new AIDriveIntent(
            targetLaneOffset: 0f,
            speedScale: 1f,
            aggressionBias: 0f,
            forceDrift: false,
            forceBoost: false,
            shouldHoldBoost: false,
            overrideSteerTarget: Vector3.zero,
            hasOverrideSteerTarget: false);

        public AIDriveIntent(
            float targetLaneOffset,
            float speedScale = 1f,
            float aggressionBias = 0f,
            bool forceDrift = false,
            bool forceBoost = false,
            bool shouldHoldBoost = false,
            Vector3 overrideSteerTarget = default,
            bool hasOverrideSteerTarget = false)
        {
            TargetLaneOffset = targetLaneOffset;
            SpeedScale = speedScale;
            AggressionBias = aggressionBias;
            ForceDrift = forceDrift;
            ForceBoost = forceBoost;
            ShouldHoldBoost = shouldHoldBoost;
            OverrideSteerTarget = overrideSteerTarget;
            HasOverrideSteerTarget = hasOverrideSteerTarget;
        }
    }
}
