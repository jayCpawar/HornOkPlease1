using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// Immutable runtime configuration for a scooty archetype's arcade handling and suspension.
    /// </summary>
    [CreateAssetMenu(fileName = "Scooty_Stats", menuName = "KalyanRush/Scooty Stats", order = 0)]
    public sealed class ScootyStatsSO : ScriptableObject
    {
        [Header("Speed & Longitudinal Drive")]
        [Min(1f)]
        [SerializeField] private float _topSpeedKmh = 95f;
        [Min(0.1f)]
        [SerializeField] private float _acceleration = 22f;
        [Min(0.1f)]
        [SerializeField] private float _brakeForce = 38f;
        [Min(0f)]
        [SerializeField] private float _reverseSpeed = 18f;

        [Header("Steering & Drift")]
        [Min(1f)]
        [SerializeField] private float _turnRateDeg = 115f;
        [Min(1f)]
        [SerializeField] private float _driftTurnMultiplier = 1.45f;
        [Range(0f, 1f)]
        [SerializeField] private float _driftSlipFactor = 0.35f;
        [Range(0.5f, 0.98f)]
        [SerializeField] private float _driftSpeedCapRatio = 0.80f;
        [Range(5f, 45f)]
        [SerializeField] private float _driftSpeedScrubRate = 16.0f;
        [Range(15f, 70f)]
        [SerializeField] private float _minDriftSpeedKmh = 35.0f;

        [Header("Nitro / Boost")]
        [Min(1f)]
        [SerializeField] private float _boostMultiplier = 1.38f;
        [Min(0.1f)]
        [SerializeField] private float _boostDuration = 2.2f;
        [Min(0.01f)]
        [SerializeField] private float _boostDrainRate = 0.45f;

        [Header("2-Point Raycast Suspension & Lean")]
        [Min(0.05f)]
        [SerializeField] private float _hoverHeight = 0.45f;
        [Min(1f)]
        [SerializeField] private float _suspensionStiffness = 140f;
        [Min(0f)]
        [SerializeField] private float _suspensionDamping = 18f;
        [Range(0f, 60f)]
        [SerializeField] private float _maxLeanAngle = 28f;

        [Header("Impact & Wipeout Tuning")]
        [Range(30f, 220f)]
        [SerializeField] private float _wipeoutImpactSpeedKmh = 105.0f;
        [Range(10f, 50f)]
        [SerializeField] private float _grazingAngleMaxDeg = 30.0f;
        [Range(0.05f, 0.5f)]
        [SerializeField] private float _bearableSpeedLossRatio = 0.20f;
        [Range(0.4f, 1.8f)]
        [SerializeField] private float _wipeoutDurationSeconds = 0.85f;
        [Range(0.5f, 3.0f)]
        [SerializeField] private float _respawnGhostSeconds = 1.50f;
        [Range(4f, 20f)]
        [SerializeField] private float _respawnPullbackMeters = 8.0f;
        [Range(10f, 60f)]
        [SerializeField] private float _respawnLaunchSpeedKmh = 30.0f;

        public float TopSpeedKmh => _topSpeedKmh;
        public float TopSpeedMps => _topSpeedKmh / 3.6f;
        public float Acceleration => _acceleration;
        public float BrakeForce => _brakeForce;
        public float ReverseSpeed => _reverseSpeed;
        public float ReverseSpeedMps => _reverseSpeed / 3.6f;
        public float TurnRateDeg => _turnRateDeg;
        public float DriftTurnMultiplier => _driftTurnMultiplier;
        public float DriftSlipFactor => _driftSlipFactor;
        public float DriftSpeedCapRatio => _driftSpeedCapRatio;
        public float DriftSpeedScrubRate => _driftSpeedScrubRate;
        public float DriftSpeedScrubMps => _driftSpeedScrubRate / 3.6f;
        public float MinDriftSpeedKmh => _minDriftSpeedKmh;
        public float MinDriftSpeedMps => _minDriftSpeedKmh / 3.6f;
        public float BoostMultiplier => _boostMultiplier;
        public float BoostDuration => _boostDuration;
        public float BoostDrainRate => _boostDrainRate;
        public float HoverHeight => _hoverHeight;
        public float SuspensionStiffness => _suspensionStiffness;
        public float SuspensionDamping => _suspensionDamping;
        public float MaxLeanAngle => _maxLeanAngle;
        public float WipeoutImpactSpeedKmh => _wipeoutImpactSpeedKmh;
        public float GrazingAngleMaxDeg => _grazingAngleMaxDeg;
        public float BearableSpeedLossRatio => _bearableSpeedLossRatio;
        public float WipeoutDurationSeconds => _wipeoutDurationSeconds;
        public float RespawnGhostSeconds => _respawnGhostSeconds;
        public float RespawnPullbackMeters => _respawnPullbackMeters;
        public float RespawnLaunchSpeedKmh => _respawnLaunchSpeedKmh;
        public float RespawnLaunchSpeedMps => _respawnLaunchSpeedKmh / 3.6f;
    }
}
