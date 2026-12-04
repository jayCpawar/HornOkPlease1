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

        public float TopSpeedKmh => _topSpeedKmh;
        public float TopSpeedMps => _topSpeedKmh / 3.6f;
        public float Acceleration => _acceleration;
        public float BrakeForce => _brakeForce;
        public float ReverseSpeed => _reverseSpeed;
        public float ReverseSpeedMps => _reverseSpeed / 3.6f;
        public float TurnRateDeg => _turnRateDeg;
        public float DriftTurnMultiplier => _driftTurnMultiplier;
        public float DriftSlipFactor => _driftSlipFactor;
        public float BoostMultiplier => _boostMultiplier;
        public float BoostDuration => _boostDuration;
        public float BoostDrainRate => _boostDrainRate;
        public float HoverHeight => _hoverHeight;
        public float SuspensionStiffness => _suspensionStiffness;
        public float SuspensionDamping => _suspensionDamping;
        public float MaxLeanAngle => _maxLeanAngle;
    }
}
