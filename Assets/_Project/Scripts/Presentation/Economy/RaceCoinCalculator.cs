using System;
using KalyanRush.Core;
using KalyanRush.Presentation.Polish;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation.Economy
{
    /// <summary>
    /// Tracks live race performance (Finish rank, 1st on lap, Knockouts, Overtakes,
    /// Driving skills, Full-throttle km, 3 persistent Star Challenges, and Win Streak)
    /// with zero per-frame allocations, producing a <see cref="RaceCoinBreakdown"/> on finish
    /// and committing the final TOTAL once to <see cref="CurrencyManager"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RaceCoinCalculator : MonoBehaviour, ITickable
    {
        private const int MaxTrackableRacers = 16;
        private const float SkillChainGraceSeconds = 2.0f;

        public static RaceCoinCalculator Instance { get; private set; }

        [Header("Configuration & Scene Dependencies")]
        [SerializeField] private CoinRewardConfigSO _config;
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private RaceStateManager _raceStateManager;
        [SerializeField] private CompetitorSpawner _competitorSpawner;
        [SerializeField] private ScootyMotor _playerMotor;
        [SerializeField] private NearMissDetector _nearMissDetector;
        [SerializeField] private CityCatalogSO _cityCatalog;

        // Pre-allocated zero-GC buffers
        private readonly RacerStandingEntry[] _standingsBuffer = new RacerStandingEntry[MaxTrackableRacers];
        private readonly int[] _trackedRacerIds = new int[MaxTrackableRacers];
        private readonly int[] _prevRacerRanks = new int[MaxTrackableRacers];
        private readonly float[] _overtakeCooldownUntil = new float[MaxTrackableRacers];
        private readonly float[] _lastPlayerHitTimeByRacer = new float[MaxTrackableRacers];
        private readonly ScootyMotor[] _boundAiMotors = new ScootyMotor[MaxTrackableRacers];
        private readonly Action<float, Vector3>[] _aiWipeoutHandlers = new Action<float, Vector3>[MaxTrackableRacers];
        private int _trackedRacerCount;

        private readonly RaceCoinBreakdown _breakdown = new RaceCoinBreakdown();

        private bool _isRegistered;
        private bool _raceActive;
        private bool _breakdownFinalized;
        private int _lastRecordedLap = 1;
        private int _firstOnLapCount;
        private int _knockoutCount;
        private int _overtakeCount;
        private int _overtakeCoins;
        private int _skillChainCount;
        private float _accumulatedSkillPoints;
        private float _currentChainScore;
        private float _skillChainGraceTimer;
        private float _fullThrottleMeters;
        private bool _aiHooksBound;
        private int _prevPlayerRank;

        public RaceCoinBreakdown LatestBreakdown => _breakdown;

        public event Action<RaceCoinBreakdown> OnBreakdownReady;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            ResolveDependencies();

            for (int i = 0; i < MaxTrackableRacers; i++)
            {
                int slot = i;
                _aiWipeoutHandlers[i] = (_, __) => HandleAiWipeout(slot);
            }
        }

        private void OnEnable()
        {
            ResolveDependencies();
            RegisterWithRunner();
            BindEvents(true);
        }

        private void OnDisable()
        {
            BindEvents(false);
            UnbindAiWipeoutHooks();
            UnregisterFromRunner();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void BindPlayerMotor(ScootyMotor playerMotor)
        {
            if (_playerMotor == playerMotor)
            {
                return;
            }

            if (_playerMotor != null)
            {
                _playerMotor.OnBearableImpact -= HandlePlayerBearableImpact;
                _playerMotor.OnWipeout -= HandlePlayerWipeoutImpact;
            }

            _playerMotor = playerMotor;

            if (_playerMotor != null && isActiveAndEnabled)
            {
                _playerMotor.OnBearableImpact += HandlePlayerBearableImpact;
                _playerMotor.OnWipeout += HandlePlayerWipeoutImpact;
            }
        }

        public void Tick(float dt)
        {
            if (!_raceActive || _breakdownFinalized || _raceStateManager == null || _config == null)
            {
                return;
            }

            if (_raceStateManager.CurrentState != RaceState.Racing)
            {
                return;
            }

            bool isMultiplayer = _raceStateManager.IsMultiplayerMode;
            if (!_aiHooksBound && !isMultiplayer && GameModeService.IsRaceMode)
            {
                BindAiWipeoutHooks();
            }

            float now = Time.unscaledTime;

            // 1. Track lap crossing in 1st place
            int curLap = _raceStateManager.CurrentLap;
            if (curLap > _lastRecordedLap)
            {
                if (_raceStateManager.CurrentPosition == 1 && GameModeService.IsRaceMode)
                {
                    _firstOnLapCount++;
                }
                _lastRecordedLap = curLap;
            }

            // 2. Track overtakes (4s per-opponent cooldown)
            if (GameModeService.IsRaceMode)
            {
                int count = _raceStateManager.GetStandingsNonAlloc(_standingsBuffer);
                int playerRank = _raceStateManager.CurrentPosition;

                for (int i = 0; i < count; i++)
                {
                    ref readonly RacerStandingEntry entry = ref _standingsBuffer[i];
                    if (entry.IsPlayer) continue;
                    int slot = GetOrAssignRacerSlot(entry.RacerId);
                    if (slot < 0) continue;

                    int prevRank = _prevRacerRanks[slot];
                    if (_prevPlayerRank > 0 && prevRank > 0 && prevRank < _prevPlayerRank && entry.Rank > playerRank && now >= _overtakeCooldownUntil[slot])
                    {
                        _overtakeCooldownUntil[slot] = now + _config.OvertakeCooldownSeconds;
                        _overtakeCount++;
                        int bonus = ComputeOvertakeBonus(playerRank);
                        _overtakeCoins += bonus;
                    }

                    _prevRacerRanks[slot] = entry.Rank;
                }
                _prevPlayerRank = playerRank;
            }

            // 3. Track Driving Skills (sustained drift + near-miss chains) & Full-Throttle km
            if (_playerMotor != null)
            {
                ScootyTelemetry tel = _playerMotor.Telemetry;
                float speedMps = Mathf.Max(0f, _playerMotor.ForwardSpeedMps);
                float distThisFrame = speedMps * dt;

                if ((tel.NormalizedSpeed >= _config.FullThrottleThreshold || tel.IsBoosting) && speedMps > 2f)
                {
                    _fullThrottleMeters += distThisFrame;
                }

                if (tel.IsDrifting && distThisFrame > 0.001f)
                {
                    float speedFactor = 0.6f + 0.8f * Mathf.Clamp01(tel.NormalizedSpeed);
                    float pts = distThisFrame * _config.DriftScorePerMeter * speedFactor;
                    AddSkillPoints(pts);
                }
                else if (_currentChainScore > 0f)
                {
                    _skillChainGraceTimer -= dt;
                    if (_skillChainGraceTimer <= 0f)
                    {
                        FinalizeActiveSkillChain();
                    }
                }
            }
        }

        private void AddSkillPoints(float points)
        {
            if (points <= 0f) return;
            _accumulatedSkillPoints += points;
            _currentChainScore += points;
            _skillChainGraceTimer = SkillChainGraceSeconds;

            if (_config != null && _currentChainScore >= _config.SkillChainThreshold)
            {
                _skillChainCount++;
                _currentChainScore -= _config.SkillChainThreshold;
            }
        }

        private void FinalizeActiveSkillChain()
        {
            if (_config != null && _currentChainScore >= _config.SkillChainThreshold * 0.45f)
            {
                _skillChainCount++;
            }
            _currentChainScore = 0f;
            _skillChainGraceTimer = 0f;
        }

        private int ComputeOvertakeBonus(int targetRank)
        {
            int step = Mathf.Max(1, _config.OvertakeStep);
            int raw = targetRank <= 1 ? _config.OvertakeMaxBonus : (targetRank == 2 ? _config.OvertakeMinBonus + step : _config.OvertakeMinBonus);
            int clamped = Mathf.Clamp(raw, _config.OvertakeMinBonus, _config.OvertakeMaxBonus);
            return (clamped / step) * step;
        }

        private void HandleRaceStateChanged(RaceState nextState)
        {
            if (nextState == RaceState.Countdown || (nextState == RaceState.Racing && !_raceActive))
            {
                if (!_raceActive)
                {
                    ResetForNewRace();
                }
            }
            else if (nextState == RaceState.Home)
            {
                _raceActive = false;
                UnbindAiWipeoutHooks();
            }
        }

        private void ResetForNewRace()
        {
            _raceActive = true;
            _breakdownFinalized = false;
            _lastRecordedLap = 1;
            _firstOnLapCount = 0;
            _knockoutCount = 0;
            _overtakeCount = 0;
            _overtakeCoins = 0;
            _skillChainCount = 0;
            _accumulatedSkillPoints = 0f;
            _currentChainScore = 0f;
            _skillChainGraceTimer = 0f;
            _fullThrottleMeters = 0f;
            _prevPlayerRank = 0;
            _trackedRacerCount = 0;

            for (int i = 0; i < MaxTrackableRacers; i++)
            {
                _trackedRacerIds[i] = 0;
                _prevRacerRanks[i] = 0;
                _overtakeCooldownUntil[i] = 0f;
                _lastPlayerHitTimeByRacer[i] = -10f;
            }

            UnbindAiWipeoutHooks();
            bool isMultiplayer = _raceStateManager != null && _raceStateManager.IsMultiplayerMode;
            if (!isMultiplayer && GameModeService.IsRaceMode)
            {
                BindAiWipeoutHooks();
            }
        }

        private void HandleNearMiss()
        {
            if (!_raceActive || _breakdownFinalized || _config == null) return;
            AddSkillPoints(_config.NearMissSkillScore);
        }

        private void HandlePlayerCollision(Vector3 contactPoint, Vector3 contactNormal, float impactSpeed, bool hitCompetitor)
        {
            if (!_raceActive || !hitCompetitor || _config == null || _competitorSpawner == null) return;
            if (_raceStateManager != null && _raceStateManager.IsMultiplayerMode) return;

            float now = Time.unscaledTime;
            float bestDistSq = 16.0f;
            int hitRacerId = -1;

            int count = _competitorSpawner.SpawnedCount;
            for (int i = 0; i < count; i++)
            {
                if (_competitorSpawner.TryGetCompetitorMotor(i, out int rId, out ScootyMotor aiMotor))
                {
                    float dSq = (aiMotor.transform.position - contactPoint).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        hitRacerId = rId;
                    }
                }
            }

            int slot = GetOrAssignRacerSlot(hitRacerId);
            if (slot >= 0)
            {
                _lastPlayerHitTimeByRacer[slot] = now;
            }
        }

        private void HandleAiWipeout(int slotIndex)
        {
            if (!_raceActive || _breakdownFinalized || _config == null) return;
            if (slotIndex < 0 || slotIndex >= MaxTrackableRacers) return;

            float now = Time.unscaledTime;
            if (now - _lastPlayerHitTimeByRacer[slotIndex] <= _config.KnockoutWindowSeconds)
            {
                _lastPlayerHitTimeByRacer[slotIndex] = -10f;
                _knockoutCount++;
            }
        }

        private int GetOrAssignRacerSlot(int racerId)
        {
            if (racerId <= 0)
            {
                return -1;
            }

            for (int i = 0; i < _trackedRacerCount; i++)
            {
                if (_trackedRacerIds[i] == racerId)
                {
                    return i;
                }
            }

            if (_trackedRacerCount >= MaxTrackableRacers)
            {
                return -1;
            }

            int slot = _trackedRacerCount++;
            _trackedRacerIds[slot] = racerId;
            return slot;
        }

        private void HandleRaceFinished(RaceResultSummary summary)
        {
            if (_breakdownFinalized || _config == null) return;
            _breakdownFinalized = true;
            _raceActive = false;

            FinalizeActiveSkillChain();

            // Check final lap crossing in 1st
            if (summary.FinalRank == 1 && GameModeService.IsRaceMode)
            {
                _firstOnLapCount++;
            }

            _breakdown.LineItems.Clear();
            int total = 0;

            // 1. Finish Position
            int finishCoins = _config.GetFinishPayout(summary.FinalRank);
            if (finishCoins > 0)
            {
                _breakdown.LineItems.Add(new CoinRewardLineItem(GetRankLabel(summary.FinalRank), 1, finishCoins, false));
                total += finishCoins;
            }

            // 2. 1st on Lap
            if (_firstOnLapCount > 0 && _config.FirstOnLapBonus > 0)
            {
                int lapCoins = _firstOnLapCount * _config.FirstOnLapBonus;
                _breakdown.LineItems.Add(new CoinRewardLineItem("1st on lap", _firstOnLapCount, lapCoins, true));
                total += lapCoins;
            }

            // 3. Knockouts
            if (_knockoutCount > 0 && _config.KnockoutBonus > 0)
            {
                int koCoins = _knockoutCount * _config.KnockoutBonus;
                _breakdown.LineItems.Add(new CoinRewardLineItem("Knockouts", _knockoutCount, koCoins, true));
                total += koCoins;
            }

            // 4. Overtakes
            if (_overtakeCount > 0 && _overtakeCoins > 0)
            {
                _breakdown.LineItems.Add(new CoinRewardLineItem("Overtakes", _overtakeCount, _overtakeCoins, true));
                total += _overtakeCoins;
            }

            // 5. Driving Skills (exact integer coins -> authentic non-round totals)
            int skillCoins = Mathf.RoundToInt(_accumulatedSkillPoints * _config.CoinsPerSkillPoint);
            if (skillCoins > 0)
            {
                int displayCount = Mathf.Max(1, _skillChainCount);
                _breakdown.LineItems.Add(new CoinRewardLineItem("Driving skills", displayCount, skillCoins, true));
                total += skillCoins;
            }

            // 6. Full-Throttle km
            int fullKm = Mathf.FloorToInt(_fullThrottleMeters / 1000f);
            if (fullKm > 0 && _config.CoinsPerFullThrottleKm > 0)
            {
                int ftCoins = fullKm * _config.CoinsPerFullThrottleKm;
                _breakdown.LineItems.Add(new CoinRewardLineItem("Full-throttle km", fullKm, ftCoins, true));
                total += ftCoins;
            }

            // 7. 3 Persistent Star Challenges + New stars bonus
            string cityId = (_cityCatalog != null && _cityCatalog.ActiveCity != null) ? _cityCatalog.ActiveCity.CityId : "kalyan";
            string starsKey = $"KSR_Stars_{cityId}";
            int savedMask = PlayerPrefs.GetInt(starsKey, 0);
            int newStarsCount = 0;

            bool star1Earned = summary.FinalRank == 1 && GameModeService.IsRaceMode;
            bool star1New = star1Earned && (savedMask & 1) == 0;
            if (star1New) { savedMask |= 1; newStarsCount++; }
            _breakdown.Stars[0] = new StarChallengeResult(
                "1ST \u00B7 NORMAL",
                star1Earned ? 1f : Mathf.Clamp01(1f - (summary.FinalRank - 1) * 0.22f),
                GetOrdinalShort(summary.FinalRank),
                star1Earned,
                star1New);

            int wreckTarget = Mathf.Max(1, _config.WreckTargetCount);
            bool star2Earned = _knockoutCount >= wreckTarget;
            bool star2New = star2Earned && (savedMask & 2) == 0;
            if (star2New) { savedMask |= 2; newStarsCount++; }
            _breakdown.Stars[1] = new StarChallengeResult(
                $"WRECK {wreckTarget}",
                Mathf.Clamp01((float)_knockoutCount / wreckTarget),
                $"{_knockoutCount}/{wreckTarget}",
                star2Earned,
                star2New);

            float targetSec = _config.GetTargetTimeSeconds(summary.TotalLaps);
            bool star3Earned = summary.TotalTimeSeconds > 0.1f && summary.TotalTimeSeconds <= targetSec;
            bool star3New = star3Earned && (savedMask & 4) == 0;
            if (star3New) { savedMask |= 4; newStarsCount++; }
            _breakdown.Stars[2] = new StarChallengeResult(
                $"UNDER {FormatShortTime(targetSec)}",
                star3Earned ? 1f : Mathf.Clamp01(targetSec / Mathf.Max(1f, summary.TotalTimeSeconds)),
                FormatShortTime(summary.TotalTimeSeconds),
                star3Earned,
                star3New);

            if (newStarsCount > 0)
            {
                PlayerPrefs.SetInt(starsKey, savedMask);
                int starCoins = newStarsCount * _config.NewStarBonus;
                if (starCoins > 0)
                {
                    _breakdown.LineItems.Add(new CoinRewardLineItem("New stars", newStarsCount, starCoins, true));
                    total += starCoins;
                }
            }

            // 8. Persistent Win Streak (0..3)
            string streakKey = $"KSR_WinStreak_{cityId}";
            int streak = PlayerPrefs.GetInt(streakKey, 0);
            if (summary.FinalRank == 1 && GameModeService.IsRaceMode)
            {
                streak = Mathf.Min(3, streak + 1);
            }
            else
            {
                streak = 0;
            }
            PlayerPrefs.SetInt(streakKey, streak);
            PlayerPrefs.Save();

            if (streak >= 2 && _config.WinStreakBonusStep > 0)
            {
                int streakCoins = (streak - 1) * _config.WinStreakBonusStep;
                _breakdown.LineItems.Add(new CoinRewardLineItem("Win streak bonus", streak, streakCoins, false));
                total += streakCoins;
            }

            _breakdown.TotalCoins = total;
            _breakdown.WinStreak = streak;
            _breakdown.ModeLabel = GameModeService.IsTestMode ? "Test run" : "Normal rivals";

            // Commit once to IAP-ready CurrencyManager
            if (CurrencyManager.Instance != null && total > 0)
            {
                CurrencyManager.Instance.AddCoins(total, "race_reward");
            }

            OnBreakdownReady?.Invoke(_breakdown);
        }

        private void BindAiWipeoutHooks()
        {
            if (_competitorSpawner == null) return;
            if (_raceStateManager != null && _raceStateManager.IsMultiplayerMode) return;
            UnbindAiWipeoutHooks();
            int count = _competitorSpawner.SpawnedCount;
            for (int i = 0; i < count; i++)
            {
                if (_competitorSpawner.TryGetCompetitorMotor(i, out int rId, out ScootyMotor motor))
                {
                    int slot = GetOrAssignRacerSlot(rId);
                    if (slot >= 0)
                    {
                        _boundAiMotors[slot] = motor;
                        motor.OnWipeout += _aiWipeoutHandlers[slot];
                    }
                }
            }
            _aiHooksBound = count > 0;
        }

        private void UnbindAiWipeoutHooks()
        {
            for (int i = 0; i < MaxTrackableRacers; i++)
            {
                if (_boundAiMotors[i] != null)
                {
                    _boundAiMotors[i].OnWipeout -= _aiWipeoutHandlers[i];
                    _boundAiMotors[i] = null;
                }
            }
            _aiHooksBound = false;
        }

        private void BindEvents(bool subscribe)
        {
            if (_raceStateManager != null)
            {
                _raceStateManager.OnRaceStateChanged -= HandleRaceStateChanged;
                _raceStateManager.OnRaceFinished -= HandleRaceFinished;
                if (subscribe)
                {
                    _raceStateManager.OnRaceStateChanged += HandleRaceStateChanged;
                    _raceStateManager.OnRaceFinished += HandleRaceFinished;
                }
            }

            if (_nearMissDetector != null)
            {
                _nearMissDetector.OnNearMissTriggered -= HandleNearMiss;
                if (subscribe) _nearMissDetector.OnNearMissTriggered += HandleNearMiss;
            }

            if (_playerMotor != null)
            {
                _playerMotor.OnBearableImpact -= HandlePlayerBearableImpact;
                _playerMotor.OnWipeout -= HandlePlayerWipeoutImpact;
                if (subscribe)
                {
                    _playerMotor.OnBearableImpact += HandlePlayerBearableImpact;
                    _playerMotor.OnWipeout += HandlePlayerWipeoutImpact;
                }
            }
        }

        private void HandlePlayerBearableImpact(float speed, Vector3 point)
        {
            HandlePlayerCollision(point, Vector3.up, speed, hitCompetitor: true);
        }

        private void HandlePlayerWipeoutImpact(float tilt, Vector3 point)
        {
            HandlePlayerCollision(point, Vector3.up, 20f, hitCompetitor: true);
        }

        private void ResolveDependencies()
        {
            if (_simulationRunner == null) _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            if (_raceStateManager == null) _raceStateManager = FindFirstObjectByType<RaceStateManager>();
            if (_competitorSpawner == null) _competitorSpawner = FindFirstObjectByType<CompetitorSpawner>();
            if (_nearMissDetector == null) _nearMissDetector = FindFirstObjectByType<NearMissDetector>();
            if (_playerMotor == null)
            {
                LocalScootyInput local = FindFirstObjectByType<LocalScootyInput>();
                if (local != null) _playerMotor = local.GetComponent<ScootyMotor>();
            }
        }

        private void RegisterWithRunner()
        {
            if (!_isRegistered && _simulationRunner != null)
            {
                _simulationRunner.Register(this);
                _isRegistered = true;
            }
        }

        private void UnregisterFromRunner()
        {
            if (_isRegistered && _simulationRunner != null)
            {
                _simulationRunner.Unregister(this);
                _isRegistered = false;
            }
        }

        private static string GetRankLabel(int rank)
        {
            switch (rank)
            {
                case 1: return "1st place";
                case 2: return "2nd place";
                case 3: return "3rd place";
                case 4: return "4th place";
                default: return $"{rank}th place";
            }
        }

        private static string GetOrdinalShort(int rank)
        {
            switch (rank)
            {
                case 1: return "1ST";
                case 2: return "2ND";
                case 3: return "3RD";
                default: return $"{rank}TH";
            }
        }

        private static string FormatShortTime(float seconds)
        {
            int totalSec = Mathf.Max(0, Mathf.FloorToInt(seconds));
            int mins = totalSec / 60;
            int secs = totalSec % 60;
            return $"{mins}:{secs:00}";
        }
    }
}
