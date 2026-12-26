using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Data-driven payout & star challenge tuning for <see cref="RaceCoinCalculator"/>.
    /// Zero magic numbers in calculation code.
    /// </summary>
    [CreateAssetMenu(fileName = "CoinRewardConfig", menuName = "Kalyan Rush/Economy/Coin Reward Config")]
    public sealed class CoinRewardConfigSO : ScriptableObject
    {
        [Header("Finish Position Payouts (1st..5th)")]
        [SerializeField] private int[] _finishRankPayouts = { 900, 650, 450, 300, 200 };

        [Header("Per-Lap & Combat Bonuses")]
        [Min(0)] [SerializeField] private int _firstOnLapBonus = 150;
        [Min(0)] [SerializeField] private int _knockoutBonus = 250;
        [Min(0.5f)] [SerializeField] private float _knockoutWindowSeconds = 3.0f;

        [Header("Overtakes (25-Coin Steps, Cooldown Gated)")]
        [Min(0)] [SerializeField] private int _overtakeMinBonus = 75;
        [Min(0)] [SerializeField] private int _overtakeMaxBonus = 125;
        [Min(1)] [SerializeField] private int _overtakeStep = 25;
        [Min(0.5f)] [SerializeField] private float _overtakeCooldownSeconds = 4.0f;

        [Header("Driving Skills (Drifting + High-Speed Near-Misses)")]
        [Min(10f)] [SerializeField] private float _skillChainThreshold = 120f;
        [Min(1f)] [SerializeField] private float _driftScorePerMeter = 1.65f;
        [Min(1f)] [SerializeField] private float _nearMissSkillScore = 55f;
        [Min(0.1f)] [SerializeField] private float _coinsPerSkillPoint = 0.65f;

        [Header("Full-Throttle Distance")]
        [Range(0.5f, 1f)] [SerializeField] private float _fullThrottleThreshold = 0.90f;
        [Min(0)] [SerializeField] private int _coinsPerFullThrottleKm = 100;

        [Header("3 Star Challenges & Win Streak")]
        [Min(0)] [SerializeField] private int _newStarBonus = 100;
        [Min(1)] [SerializeField] private int _wreckTargetCount = 3;
        [Min(30f)] [SerializeField] private float _targetTime1LapSeconds = 115f;
        [Min(60f)] [SerializeField] private float _targetTime3LapsSeconds = 330f;
        [Min(90f)] [SerializeField] private float _targetTime5LapsSeconds = 540f;
        [Min(0)] [SerializeField] private int _winStreakBonusStep = 75;

        public int GetFinishPayout(int rank)
        {
            if (_finishRankPayouts == null || _finishRankPayouts.Length == 0) return 0;
            int idx = Mathf.Clamp(rank - 1, 0, _finishRankPayouts.Length - 1);
            return Mathf.Max(0, _finishRankPayouts[idx]);
        }

        public int FirstOnLapBonus => _firstOnLapBonus;
        public int KnockoutBonus => _knockoutBonus;
        public float KnockoutWindowSeconds => _knockoutWindowSeconds;
        public int OvertakeMinBonus => _overtakeMinBonus;
        public int OvertakeMaxBonus => _overtakeMaxBonus;
        public int OvertakeStep => _overtakeStep;
        public float OvertakeCooldownSeconds => _overtakeCooldownSeconds;
        public float SkillChainThreshold => _skillChainThreshold;
        public float DriftScorePerMeter => _driftScorePerMeter;
        public float NearMissSkillScore => _nearMissSkillScore;
        public float CoinsPerSkillPoint => _coinsPerSkillPoint;
        public float FullThrottleThreshold => _fullThrottleThreshold;
        public int CoinsPerFullThrottleKm => _coinsPerFullThrottleKm;
        public int NewStarBonus => _newStarBonus;
        public int WreckTargetCount => _wreckTargetCount;
        public int WinStreakBonusStep => _winStreakBonusStep;

        public float GetTargetTimeSeconds(int lapCount)
        {
            if (lapCount <= 1) return _targetTime1LapSeconds;
            if (lapCount <= 3) return _targetTime3LapsSeconds;
            return _targetTime5LapsSeconds;
        }
    }
}
