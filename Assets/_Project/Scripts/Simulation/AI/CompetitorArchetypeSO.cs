using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// All 9 distinct AI competitor personalities supported by the shared utility brain.
    /// </summary>
    public enum CompetitorArchetypeId
    {
        Purist = 0,
        Scavenger = 1,
        Bruiser = 2,
        Gatekeeper = 3,
        Nemesis = 4,
        Shadow = 5,
        Closer = 6,
        Daredevil = 7,
        Saboteur = 8
    }

    /// <summary>
    /// Active behavioral motive selected by <see cref="CompetitorUtilityBrain"/>.
    /// </summary>
    public enum AIMotiveState
    {
        RaceLine = 0,
        ScavengePickup = 1,
        RamTarget = 2,
        BlockLane = 3,
        RetaliateNemesis = 4,
        DraftSlingshot = 5,
        EndgameSprint = 6,
        DaredevilCut = 7,
        DeployHazard = 8
    }

    /// <summary>
    /// Data-driven tuning asset for a single AI competitor archetype.
    /// Consumed by <see cref="CompetitorUtilityBrain"/> and appearance controllers.
    /// </summary>
    [CreateAssetMenu(fileName = "CompetitorArchetype", menuName = "Kalyan Rush/AI/Competitor Archetype")]
    public sealed class CompetitorArchetypeSO : ScriptableObject
    {
        /// <summary>
        /// Player scooter's default vintage pink body paint. Archetypes must remain visually distinct from this.
        /// </summary>
        public static readonly Color PlayerVintagePink = new Color(1.0f, 0.72f, 0.80f, 1.0f);

        [Header("Identity & Visuals")]
        [SerializeField] private string displayName = "Purist";
        [SerializeField] private CompetitorArchetypeId archetypeId = CompetitorArchetypeId.Purist;
        [SerializeField] private Color primaryBodyColor = new Color(0.14f, 0.42f, 0.88f, 1.0f);

        [Header("Core Driving Traits")]
        [Range(0.75f, 1.25f)]
        [SerializeField] private float basePaceScale = 1.00f;
        [Range(0f, 1f)]
        [SerializeField] private float cornerAggression = 0.50f;
        [Range(0f, 1f)]
        [SerializeField] private float overtakeDesire = 0.50f;
        [Range(0f, 1f)]
        [SerializeField] private float pickupAffinity = 0.15f;

        [Header("Motive Weights")]
        [SerializeField] private float raceLineWeight = 0.60f;
        [SerializeField] private float scavengeWeight = 0.10f;
        [SerializeField] private float ramWeight = 0.10f;
        [SerializeField] private float blockWeight = 0.10f;
        [SerializeField] private float nemesisWeight = 0.25f;
        [SerializeField] private float draftWeight = 0.15f;
        [SerializeField] private float closerWeight = 0.15f;
        [SerializeField] private float daredevilWeight = 0.15f;
        [SerializeField] private float saboteurWeight = 0.10f;

        [Header("Behavior Radii & Durations")]
        [Range(15f, 20f)]
        [SerializeField] private float bruiserAggroRadius = 18.0f;
        [Range(10f, 15f)]
        [SerializeField] private float gatekeeperBlockRadius = 12.5f;
        [Range(15f, 20f)]
        [SerializeField] private float nemesisGrudgeDuration = 18.0f;
        [Range(0.50f, 0.90f)]
        [SerializeField] private float closerSprintProgress = 0.70f;
        [Min(1f)]
        [SerializeField] private float hazardCooldown = 6.0f;
        [Min(10f)]
        [SerializeField] private float pickupScanDistance = 38.0f;
        [Min(2f)]
        [SerializeField] private float draftDistanceMin = 5.0f;
        [Min(8f)]
        [SerializeField] private float draftDistanceMax = 18.0f;

        [Header("Decision Hysteresis")]
        [Range(1.5f, 2.0f)]
        [SerializeField] private float motiveCommitSeconds = 1.75f;
        [Range(0.05f, 0.60f)]
        [SerializeField] private float hysteresisBonus = 0.20f;

        public string DisplayName => displayName;
        public CompetitorArchetypeId ArchetypeId => archetypeId;
        public Color PrimaryBodyColor => primaryBodyColor;

        public float BasePaceScale => basePaceScale;
        public float CornerAggression => cornerAggression;
        public float OvertakeDesire => overtakeDesire;
        public float PickupAffinity => pickupAffinity;

        public float RaceLineWeight => raceLineWeight;
        public float ScavengeWeight => scavengeWeight;
        public float RamWeight => ramWeight;
        public float BlockWeight => blockWeight;
        public float NemesisWeight => nemesisWeight;
        public float DraftWeight => draftWeight;
        public float CloserWeight => closerWeight;
        public float DaredevilWeight => daredevilWeight;
        public float SaboteurWeight => saboteurWeight;

        public float BruiserAggroRadius => bruiserAggroRadius;
        public float GatekeeperBlockRadius => gatekeeperBlockRadius;
        public float NemesisGrudgeDuration => nemesisGrudgeDuration;
        public float CloserSprintProgress => closerSprintProgress;
        public float HazardCooldown => hazardCooldown;
        public float PickupScanDistance => pickupScanDistance;
        public float DraftDistanceMin => draftDistanceMin;
        public float DraftDistanceMax => draftDistanceMax;

        public float MotiveCommitSeconds => motiveCommitSeconds;
        public float HysteresisBonus => hysteresisBonus;

        /// <summary>
        /// Configures all serialized parameters in one strongly-typed call.
        /// Used by editor generators and automated unit tests.
        /// </summary>
        public void Configure(
            string displayName,
            CompetitorArchetypeId archetypeId,
            Color primaryBodyColor,
            float basePaceScale,
            float cornerAggression,
            float overtakeDesire,
            float pickupAffinity,
            float raceLineWeight,
            float scavengeWeight,
            float ramWeight,
            float blockWeight,
            float nemesisWeight,
            float draftWeight,
            float closerWeight,
            float daredevilWeight,
            float saboteurWeight,
            float bruiserAggroRadius = 18.0f,
            float gatekeeperBlockRadius = 12.5f,
            float nemesisGrudgeDuration = 18.0f,
            float closerSprintProgress = 0.70f,
            float hazardCooldown = 6.0f,
            float pickupScanDistance = 38.0f,
            float draftDistanceMin = 5.0f,
            float draftDistanceMax = 18.0f,
            float motiveCommitSeconds = 1.75f,
            float hysteresisBonus = 0.20f)
        {
            this.displayName = displayName;
            this.archetypeId = archetypeId;
            this.primaryBodyColor = primaryBodyColor;
            this.basePaceScale = basePaceScale;
            this.cornerAggression = cornerAggression;
            this.overtakeDesire = overtakeDesire;
            this.pickupAffinity = pickupAffinity;

            this.raceLineWeight = raceLineWeight;
            this.scavengeWeight = scavengeWeight;
            this.ramWeight = ramWeight;
            this.blockWeight = blockWeight;
            this.nemesisWeight = nemesisWeight;
            this.draftWeight = draftWeight;
            this.closerWeight = closerWeight;
            this.daredevilWeight = daredevilWeight;
            this.saboteurWeight = saboteurWeight;

            this.bruiserAggroRadius = Mathf.Clamp(bruiserAggroRadius, 15f, 20f);
            this.gatekeeperBlockRadius = Mathf.Clamp(gatekeeperBlockRadius, 10f, 15f);
            this.nemesisGrudgeDuration = Mathf.Clamp(nemesisGrudgeDuration, 15f, 20f);
            this.closerSprintProgress = Mathf.Clamp(closerSprintProgress, 0.50f, 0.90f);
            this.hazardCooldown = Mathf.Max(1f, hazardCooldown);
            this.pickupScanDistance = Mathf.Max(10f, pickupScanDistance);
            this.draftDistanceMin = Mathf.Max(2f, draftDistanceMin);
            this.draftDistanceMax = Mathf.Max(this.draftDistanceMin + 2f, draftDistanceMax);

            this.motiveCommitSeconds = Mathf.Clamp(motiveCommitSeconds, 1.5f, 2.0f);
            this.hysteresisBonus = Mathf.Clamp(hysteresisBonus, 0.05f, 0.60f);
        }
    }
}
