using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Tunable configuration asset for camera trauma shake, crash response,
    /// speed/drift juice, near-miss pulse, and victory orbit camera.
    /// </summary>
    [CreateAssetMenu(fileName = "GameFeelConfig", menuName = "Kalyan Rush/Game Feel Config")]
    public sealed class GameFeelConfigSO : ScriptableObject
    {
        [Header("Camera Shake (Trauma-Based)")]
        [Min(0.1f)]
        public float TraumaDecayPerSecond = 1.65f;

        [Min(0f)]
        public float MaxTranslationOffset = 0.28f;

        [Range(0f, 8f)]
        public float MaxRollDeg = 2.6f;

        [Min(1f)]
        public float PerlinFrequency = 22.0f;

        [Range(0f, 0.5f)]
        public float BoostMicroRumbleTrauma = 0.16f;

        [Min(1f)]
        public float BoostMicroRumbleFrequency = 34.0f;

        [Range(0f, 1f)]
        public float LightImpactTrauma = 0.30f;

        [Range(0f, 1f)]
        public float HeavyImpactTrauma = 0.78f;

        [Min(0.5f)]
        public float LightImpactSpeed = 5.0f;

        [Min(1f)]
        public float HeavyImpactSpeed = 16.0f;

        [Range(0f, 0.5f)]
        public float CompetitorImpactTraumaBonus = 0.14f;

        [Header("Crash Response")]
        [Min(0f)]
        public float RecoilDistance = 0.42f;

        [Min(10f)]
        public float RecoilSpringStiffness = 180.0f;

        [Min(1f)]
        public float RecoilSpringDamping = 18.0f;

        [Range(0f, 1f)]
        public float HeavyImpactRecoilThreshold = 0.45f;

        public Color VignetteFlashColor = new Color(0.92f, 0.18f, 0.14f, 1.0f);
        public Color VignetteFlashHeavyColor = new Color(1.0f, 0.94f, 0.90f, 1.0f);

        [Range(0f, 0.85f)]
        public float VignettePeakAlpha = 0.42f;

        [Range(0.15f, 0.5f)]
        public float VignetteDuration = 0.28f;

        [Range(0f, 24f)]
        public float ChassisWobbleDeg = 10.5f;

        [Range(0.1f, 0.8f)]
        public float ChassisWobbleDuration = 0.34f;

        [Min(1f)]
        public float ChassisWobbleFrequency = 24.0f;

        [Range(0f, 0.3f)]
        public float ChassisWobbleLateralOffset = 0.08f;

        [Header("Directional Impact & Micro-Hit-Stop")]
        [Min(0f)]
        public float DirectionalImpactOffset = 0.22f;

        [Min(1f)]
        public float DirectionalImpactDecay = 14.0f;

        [Range(0f, 0.12f)]
        public float MicroHitStopDuration = 0.050f;

        [Min(0f)]
        public float MicroHitStopJoltOffset = 0.045f;

        [Range(0f, 15f)]
        public float MicroHitStopRollDeg = 3.5f;

        [Header("Speed & Drift Juice")]
        [Range(40f, 90f)]
        public float BaseFov = 60.0f;

        [Range(0f, 20f)]
        public float MaxSpeedFovKick = 6.5f;

        [Range(0f, 20f)]
        public float BoostFovExtraPush = 6.5f;

        [Min(0.5f)]
        public float FovSmoothSpeed = 7.0f;

        [Range(0f, 6f)]
        public float DriftRollDeg = 3.0f;

        [Range(0f, 1.5f)]
        public float DriftPullbackDistance = 0.32f;

        [Min(0.5f)]
        public float DriftSmoothSpeed = 6.5f;

        [Header("High-Speed Near-Miss")]
        [SerializeField] private bool _enableInternalNearMiss = false;
        public bool EnableInternalNearMiss => _enableInternalNearMiss;

        [Min(1f)]
        public float NearMissRadius = 3.2f;

        [Min(20f)]
        public float NearMissMinSpeedKmh = 70.0f;

        [Range(0f, 8f)]
        public float NearMissFovPulse = 2.8f;

        [Range(0.1f, 0.6f)]
        public float NearMissPulseDuration = 0.24f;

        [Min(0.1f)]
        public float NearMissCooldownSeconds = 0.55f;

        [Range(0f, 0.5f)]
        public float NearMissTrauma = 0.18f;

        [Header("Victory Camera")]
        [Min(0.1f)]
        public float VictoryBlendDuration = 0.95f;

        public float VictoryOrbitSpeedDegPerSec = 24.0f;

        [Min(2f)]
        public float VictoryOrbitRadius = 5.4f;

        [Min(0.5f)]
        public float VictoryOrbitHeight = 2.15f;

        [Min(0f)]
        public float VictoryLookHeightOffset = 0.95f;

        [Range(35f, 80f)]
        public float VictoryFov = 54.0f;
    }
}
