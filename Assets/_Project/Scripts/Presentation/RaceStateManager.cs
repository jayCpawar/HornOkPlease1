using System;
using KalyanRush.Core;
using KalyanRush.Presentation.Collectibles;
using KalyanRush.Presentation.Economy;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Top-level race loop state machine implementing <see cref="IRaceFlowState"/> and <see cref="ITickable"/>.
    /// Registered once with <see cref="SimulationRunner"/> (zero scattered Update/FixedUpdate methods).
    /// Controls Home -> Countdown (3-2-1-GO!) -> Racing -> Paused -> Finished, lap selection (1/3/5),
    /// Race mode (4 unique AI + 1 player = 5 total) vs Test mode (0 AI, free roam), and clean restarts.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RaceStateManager : MonoBehaviour, IRaceFlowState, ITickable
    {
        private const int DefaultLapCount = 3;
        private const int CountdownStartSeconds = 3;
        private const string PlayerDisplayName = "YOU";

        /// <summary>
        /// Pre-allocated zero-input provider swapped onto <see cref="ScootyMotor"/> during locked states
        /// (Home, Countdown, Paused, Finished) so physics stays grounded without modifying ScootyMotor or LocalScootyInput.
        /// </summary>
        private sealed class NullInputProvider : IInputProvider
        {
            public static readonly NullInputProvider Instance = new NullInputProvider();
            public bool IsAIControlled => false;
            public ScootyInputState SampleInput() => default;
        }

        [Header("Core Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private CompetitorSpawner _competitorSpawner;
        [SerializeField] private RaceContextProvider _raceContext;
        [SerializeField] private LapTracker _lapTracker;
        [SerializeField] private RacerFeedbackBridge _feedbackBridge;
        [SerializeField] private BakedSplineAsset _bakedSpline;
        [SerializeField] private StartingPositionArea _startingPosition;

        [Header("Player Vehicle References")]
        [SerializeField] private Transform _playerTransform;
        [SerializeField] private Rigidbody _playerRigidbody;
        [SerializeField] private ScootyMotor _playerMotor;
        [SerializeField] private LocalScootyInput _playerLocalInput;
        [SerializeField] private Color _playerColor = new Color(1.0f, 0.72f, 0.80f, 1.0f);

        [Header("Race Configuration")]
        [SerializeField] private int _selectedLapCount = DefaultLapCount;
        [SerializeField] private float _countdownStepDuration = 1.0f;
        [SerializeField] private bool _bootToHome = true;

        private RaceState _currentState = RaceState.Home;
        private RaceState _stateBeforePause = RaceState.Racing;
        private float _countdownTimer;
        private int _lastCountdownTick = -1;
        private bool _isRegistered;
        private bool _playerFinishHandled;
        private bool _isMultiplayerMode;
        private RaceResultSummary _lastResult;

        private Vector3 _startPosition;
        private Quaternion _startRotation;
        private bool _hasCapturedStartPose;

        private Transform _defaultPlayerTransform;
        private Rigidbody _defaultPlayerRigidbody;
        private ScootyMotor _defaultPlayerMotor;
        private LocalScootyInput _defaultPlayerLocalInput;
        private bool _hasCapturedDefaultPlayerRefs;

        private readonly AIInputProvider[] _cachedAiInputs = new AIInputProvider[LapTracker.MaxRacers];
        private readonly ScootyMotor[] _cachedAiMotors = new ScootyMotor[LapTracker.MaxRacers];
        private readonly System.Collections.Generic.HashSet<int> _dyingAiInstanceIds = new System.Collections.Generic.HashSet<int>();
        private readonly System.Collections.Generic.List<(Collider a, Collider b)> _postRaceIgnoredAiPairs =
            new System.Collections.Generic.List<(Collider, Collider)>(96);
        private int _cachedAiCount;

        public RaceState CurrentState => _currentState;
        public GameMode ActiveGameMode => GameModeService.CurrentMode;
        public int SelectedLapCount => _selectedLapCount;
        public int CurrentLap => _lapTracker != null ? _lapTracker.PlayerCurrentLap : 1;
        public int TotalLaps => _selectedLapCount;
        public int CurrentPosition => _lapTracker != null ? _lapTracker.PlayerPosition : 1;
        public int TotalRacers => _lapTracker != null ? Mathf.Max(1, _lapTracker.RacerCount) : 1;
        public float RaceElapsedTime => _lapTracker != null ? _lapTracker.RaceElapsedTime : 0f;
        public float CurrentLapTime => _lapTracker != null ? _lapTracker.PlayerCurrentLapTime : 0f;
        public float BestLapTime => _lapTracker != null ? _lapTracker.PlayerBestLapTime : 0f;
        public bool IsWrongWay => _currentState == RaceState.Racing && _lapTracker != null && _lapTracker.IsWrongWay;
        public int CountdownSecondsRemaining => _currentState == RaceState.Countdown ? Mathf.Max(0, Mathf.CeilToInt(_countdownTimer)) : 0;
        public RaceResultSummary LastResult => _lastResult;

        public event Action<RaceState> OnRaceStateChanged;
        public event Action OnCountdownStarted;
        public event Action OnRaceStarted;
        public event Action<int> OnCountdownTick;
        public event Action OnFinalLapStarted;
        public event Action<RaceResultSummary> OnRaceFinished;
        public event Action<int, int> OnPositionChanged;
        public event Action OnMultiplayerRestartRequested;
        public event Action OnMultiplayerHomeRequested;

        private void Awake()
        {
            ResolveDependencies();
            CaptureStartPose();
            SubscribeToLapTracker();
        }

        private void OnEnable()
        {
            RegisterWithRunner();
            RaceFlowHub.RegisterFlow(this);
        }

        private void Start()
        {
            if (_bootToHome)
            {
                EnterHomeState();
            }
        }

        private void OnDisable()
        {
            UnregisterFromRunner();
            RaceFlowHub.UnregisterFlow(this);
        }

        private void OnDestroy()
        {
            UnsubscribeFromLapTracker();
        }

        public void Tick(float dt)
        {
            if (_isMultiplayerMode)
            {
                if (_currentState == RaceState.Racing && _lapTracker != null)
                {
                    _lapTracker.Step(dt, checkFinishAndLaps: true);
                }
                return;
            }

            if (_currentState == RaceState.Countdown)
            {
                TickCountdown(dt);
                return;
            }

            if (_currentState == RaceState.Racing)
            {
                bool isRaceMode = GameModeService.IsRaceMode;
                if (_lapTracker != null)
                {
                    _lapTracker.Step(dt, checkFinishAndLaps: isRaceMode);
                }
            }
        }

        public int GetStandingsNonAlloc(RacerStandingEntry[] buffer)
        {
            if (_lapTracker == null)
            {
                return 0;
            }

            return _lapTracker.GetStandingsNonAlloc(buffer);
        }

        public void SelectLapCount(int laps)
        {
            if (laps == 1 || laps == 3 || laps == 5)
            {
                _selectedLapCount = laps;
            }
            else
            {
                _selectedLapCount = DefaultLapCount;
            }
        }

        public void StartRace(int lapCount = -1)
        {
            if (lapCount > 0)
            {
                SelectLapCount(lapCount);
            }

            GameModeService.SetRaceMode();
            _playerFinishHandled = false;
            SetPostRaceCompetitorSafety(false);

            if (_competitorSpawner != null)
            {
                MarkCurrentAiAsDying();
                _competitorSpawner.DespawnAll();
            }

            ResetPlayerToStartLine();
            if (_playerMotor != null) _playerMotor.ResetBoostToEmpty();
            if (CurrencyManager.Instance != null) CurrencyManager.Instance.ResetSessionCoins();
            TrackPickupScanner.RespawnAllItems();

            if (_competitorSpawner != null)
            {
                _competitorSpawner.SpawnCompetitorsForCurrentMode();
            }

            CacheSpawnedCompetitors();
            SetupLapTrackerForActiveRacers();

            SetPlayerInputLocked(true);
            SetAIInputLocked(true);
            HoldVehiclesOnGrid();

            _countdownTimer = CountdownStartSeconds * Mathf.Max(0.1f, _countdownStepDuration);
            _lastCountdownTick = CountdownStartSeconds + 1;
            SetState(RaceState.Countdown);
            OnCountdownStarted?.Invoke();
            EmitCountdownTick(CountdownStartSeconds);
        }

        public void StartTestMode()
        {
            if (_isMultiplayerMode)
            {
                return;
            }

            GameModeService.SetTestMode();
            _playerFinishHandled = false;
            SetPostRaceCompetitorSafety(false);

            if (_competitorSpawner != null)
            {
                _competitorSpawner.DespawnAll();
            }

            _cachedAiCount = 0;
            ResetPlayerToStartLine();
            if (_playerMotor != null) _playerMotor.ResetBoostToEmpty();
            if (CurrencyManager.Instance != null) CurrencyManager.Instance.ResetSessionCoins();
            TrackPickupScanner.RespawnAllItems();
            SetupLapTrackerForActiveRacers();

            SetAIInputLocked(true);
            SetPlayerInputLocked(false);

            SetState(RaceState.Racing);
        }

        public void TogglePause()
        {
            if (_currentState == RaceState.Paused)
            {
                SetPaused(false);
            }
            else if (_currentState == RaceState.Racing || _currentState == RaceState.Countdown)
            {
                SetPaused(true);
            }
        }

        public void SetPaused(bool paused)
        {
            if (paused)
            {
                if (_currentState != RaceState.Racing && _currentState != RaceState.Countdown)
                {
                    return;
                }

                _stateBeforePause = _currentState;
                SetPlayerInputLocked(true);
                if (!_isMultiplayerMode)
                {
                    SetAIInputLocked(true);
                    FreezeVelocities(true);
                }
                SetState(RaceState.Paused);
            }
            else
            {
                if (_currentState != RaceState.Paused)
                {
                    return;
                }

                if (!_isMultiplayerMode)
                {
                    FreezeVelocities(false);
                }
                bool unlockDriving = _stateBeforePause == RaceState.Racing;
                SetPlayerInputLocked(!unlockDriving);
                if (!_isMultiplayerMode)
                {
                    SetAIInputLocked(!unlockDriving);
                }
                SetState(_stateBeforePause);
            }
        }

        public void RestartRace()
        {
            if (_isMultiplayerMode)
            {
                OnMultiplayerRestartRequested?.Invoke();
                return;
            }

            if (GameModeService.IsTestMode)
            {
                StartTestMode();
            }
            else
            {
                StartRace(_selectedLapCount);
            }
        }

        public void ReturnToHome()
        {
            if (_isMultiplayerMode)
            {
                OnMultiplayerHomeRequested?.Invoke();
                return;
            }

            EnterHomeState();
        }

        public bool IsMultiplayerMode => _isMultiplayerMode;

        public void SetMultiplayerMode(bool active)
        {
            _isMultiplayerMode = active;
            _playerFinishHandled = false;
            if (active)
            {
                GameModeService.SetRaceMode();
                if (_competitorSpawner != null)
                {
                    _competitorSpawner.DespawnAll();
                }
                _cachedAiCount = 0;
            }
        }

        public void BeginMultiplayerCountdown(int lapCount, int startSeconds)
        {
            _isMultiplayerMode = true;
            GameModeService.SetRaceMode();
            SelectLapCount(lapCount);
            _playerFinishHandled = false;
            _countdownTimer = startSeconds;
            _lastCountdownTick = startSeconds + 1;
            SetState(RaceState.Countdown);
            OnCountdownStarted?.Invoke();
            EmitMultiplayerCountdownTick(startSeconds);
        }

        public void EmitMultiplayerCountdownTick(int secondsRemaining)
        {
            _countdownTimer = Mathf.Max(0f, secondsRemaining);
            if (_lastCountdownTick != secondsRemaining)
            {
                _lastCountdownTick = secondsRemaining;
                OnCountdownTick?.Invoke(secondsRemaining);
            }
        }

        public void BeginMultiplayerRacing()
        {
            _isMultiplayerMode = true;
            EmitMultiplayerCountdownTick(0);
            SetState(RaceState.Racing);
            OnRaceStarted?.Invoke();
        }

        public void TriggerMultiplayerFinish(int finalRank, int totalRacers, float totalTimeSeconds, float bestLapSeconds)
        {
            if (_playerFinishHandled)
            {
                return;
            }

            _playerFinishHandled = true;
            _lastResult = new RaceResultSummary(
                finalRank: Mathf.Max(1, finalRank),
                totalRacers: Mathf.Max(1, totalRacers),
                totalLaps: _selectedLapCount,
                totalTimeSeconds: totalTimeSeconds,
                bestLapSeconds: bestLapSeconds,
                activeGameMode: GameMode.Race);

            SetState(RaceState.Finished);
            OnRaceFinished?.Invoke(_lastResult);
        }

        public void BindLocalPlayerFeedback(ScootyMotor motor)
        {
            if (_feedbackBridge != null && motor != null)
            {
                _feedbackBridge.Initialize(motor);
            }
        }

        public void BindActivePlayer(
            Transform playerTransform,
            Rigidbody playerRigidbody,
            ScootyMotor playerMotor,
            LocalScootyInput playerLocalInput)
        {
            CaptureDefaultPlayerRefs();
            _playerTransform = playerTransform;
            _playerRigidbody = playerRigidbody;
            _playerMotor = playerMotor;
            _playerLocalInput = playerLocalInput;
            BindLocalPlayerFeedback(playerMotor);
        }

        public void RestoreDefaultPlayer()
        {
            if (!_hasCapturedDefaultPlayerRefs)
            {
                return;
            }

            _playerTransform = _defaultPlayerTransform;
            _playerRigidbody = _defaultPlayerRigidbody;
            _playerMotor = _defaultPlayerMotor;
            _playerLocalInput = _defaultPlayerLocalInput;
            BindLocalPlayerFeedback(_playerMotor);
        }

        private void EnterHomeState()
        {
            _playerFinishHandled = false;
            SetPostRaceCompetitorSafety(false);
            FreezeVelocities(false);

            if (_competitorSpawner != null)
            {
                _competitorSpawner.DespawnAll();
            }

            _cachedAiCount = 0;
            ResetPlayerToStartLine();

            if (_lapTracker != null)
            {
                _lapTracker.SetSpline(_bakedSpline);
                _lapTracker.ResetTracker(_selectedLapCount);
                _lapTracker.ClearWrongWay();
            }

            SetPlayerInputLocked(true);
            SetState(RaceState.Home);
            RestorePlayerAfterVictory();
        }

        private void HoldVehiclesOnGrid()
        {
            if (_playerRigidbody != null && !_playerRigidbody.isKinematic)
            {
                Vector3 v = _playerRigidbody.linearVelocity;
                _playerRigidbody.linearVelocity = new Vector3(0f, Mathf.Min(0f, v.y), 0f);
                _playerRigidbody.angularVelocity = Vector3.zero;
            }

            for (int i = 0; i < _cachedAiCount; i++)
            {
                ScootyMotor m = _cachedAiMotors[i];
                if (m == null) continue;
                Rigidbody rb = m.GetComponent<Rigidbody>();
                if (rb == null || rb.isKinematic) continue;
                Vector3 v = rb.linearVelocity;
                rb.linearVelocity = new Vector3(0f, Mathf.Min(0f, v.y), 0f);
                rb.angularVelocity = Vector3.zero;
            }
        }

        private void TickCountdown(float dt)
        {
            HoldVehiclesOnGrid();
            _countdownTimer -= dt;
            if (_countdownTimer > 0f)
            {
                float step = Mathf.Max(0.1f, _countdownStepDuration);
                int tick = Mathf.Clamp(Mathf.CeilToInt(_countdownTimer / step), 1, CountdownStartSeconds);
                if (tick != _lastCountdownTick)
                {
                    EmitCountdownTick(tick);
                }
                return;
            }

            EmitCountdownTick(0); // GO!
            SetPlayerInputLocked(false);
            SetAIInputLocked(false);
            for (int i = 0; i < _cachedAiCount; i++)
            {
                if (_cachedAiInputs[i] != null)
                {
                    _cachedAiInputs[i].SetLaunchDelay(UnityEngine.Random.Range(0.05f, 0.18f));
                }
            }
            SetState(RaceState.Racing);
            OnRaceStarted?.Invoke();
        }

        private void EmitCountdownTick(int secondsRemaining)
        {
            _lastCountdownTick = secondsRemaining;
            OnCountdownTick?.Invoke(secondsRemaining);
        }

        private void HandlePlayerFinished(int finalRank)
        {
            if (_isMultiplayerMode)
            {
                if (_playerFinishHandled || _currentState != RaceState.Racing)
                {
                    return;
                }

                _playerFinishHandled = true;
                if (_lapTracker != null)
                {
                    _lapTracker.ClearWrongWay();
                }

                _lastResult = new RaceResultSummary(
                    finalRank: finalRank,
                    totalRacers: TotalRacers,
                    totalLaps: _selectedLapCount,
                    totalTimeSeconds: RaceElapsedTime,
                    bestLapSeconds: BestLapTime,
                    activeGameMode: GameMode.Race);

                SetState(RaceState.Finished);
                OnRaceFinished?.Invoke(_lastResult);
                return;
            }

            if (_playerFinishHandled || _currentState != RaceState.Racing || !GameModeService.IsRaceMode)
            {
                return;
            }

            _playerFinishHandled = true;
            SetPlayerInputLocked(true);
            EngagePlayerVictoryDrift();
            SetPostRaceCompetitorSafety(true);
            if (_lapTracker != null)
            {
                _lapTracker.ClearWrongWay();
            }

            _lastResult = new RaceResultSummary(
                finalRank: finalRank,
                totalRacers: TotalRacers,
                totalLaps: _selectedLapCount,
                totalTimeSeconds: RaceElapsedTime,
                bestLapSeconds: BestLapTime,
                activeGameMode: GameModeService.CurrentMode);

            SetState(RaceState.Finished);
            OnRaceFinished?.Invoke(_lastResult);
        }

        private void HandleFinalLapStarted()
        {
            OnFinalLapStarted?.Invoke();
        }

        private void HandlePositionChanged(int newPos, int totalRacers)
        {
            OnPositionChanged?.Invoke(newPos, totalRacers);
        }

        private void SetState(RaceState nextState)
        {
            if (_currentState == nextState)
            {
                return;
            }

            _currentState = nextState;
            OnRaceStateChanged?.Invoke(_currentState);
        }

        private void EngagePlayerVictoryDrift()
        {
            if (_playerTransform == null || _playerMotor == null) return;

            VictoryDriftController victoryDrift = _playerTransform.GetComponent<VictoryDriftController>();
            if (victoryDrift == null)
            {
                victoryDrift = _playerTransform.gameObject.AddComponent<VictoryDriftController>();
            }
            victoryDrift.BeginVictoryDrift(_playerMotor, _simulationRunner, _raceContext, _bakedSpline);
            _playerMotor.Initialize(victoryDrift, _simulationRunner);
        }

        private void RestorePlayerAfterVictory()
        {
            SetPostRaceCompetitorSafety(false);
            if (_playerTransform == null) return;
            VictoryDriftController victoryDrift = _playerTransform.GetComponent<VictoryDriftController>();
            if (victoryDrift != null)
            {
                victoryDrift.ResetVictoryDrift();
            }
        }

        private void SetPostRaceCompetitorSafety(bool enabled)
        {
            for (int i = 0; i < _postRaceIgnoredAiPairs.Count; i++)
            {
                var pair = _postRaceIgnoredAiPairs[i];
                if (pair.a != null && pair.b != null)
                {
                    Physics.IgnoreCollision(pair.a, pair.b, false);
                }
            }
            _postRaceIgnoredAiPairs.Clear();

            if (!enabled)
            {
                for (int i = 0; i < _cachedAiCount; i++)
                {
                    if (_cachedAiInputs[i] != null)
                    {
                        _cachedAiInputs[i].SetCruiseRolloutMode(false);
                    }
                }
                return;
            }

            // 1. Switch all AI competitors into calm staggered-lane cruise avoidance mode
            for (int i = 0; i < _cachedAiCount; i++)
            {
                AIInputProvider ai = _cachedAiInputs[i];
                if (ai == null) continue;
                float laneSpread = ((i % 2 == 0) ? -1f : 1f) * (1.4f + (i / 2) * 1.9f);
                ai.SetBaseLaneOffset(laneSpread);
                ai.SetCruiseRolloutMode(true, 13.5f);
            }

            // 2. Ignore AI-to-AI physics collisions post-race so competitors never crash or touch each other
            for (int i = 0; i < _cachedAiCount; i++)
            {
                ScootyMotor mA = _cachedAiMotors[i];
                if (mA == null) continue;
                Collider[] colsA = mA.GetComponentsInChildren<Collider>(true);

                for (int j = i + 1; j < _cachedAiCount; j++)
                {
                    ScootyMotor mB = _cachedAiMotors[j];
                    if (mB == null) continue;
                    Collider[] colsB = mB.GetComponentsInChildren<Collider>(true);

                    for (int a = 0; a < colsA.Length; a++)
                    {
                        Collider ca = colsA[a];
                        if (ca == null || ca.isTrigger) continue;
                        for (int b = 0; b < colsB.Length; b++)
                        {
                            Collider cb = colsB[b];
                            if (cb == null || cb.isTrigger) continue;
                            Physics.IgnoreCollision(ca, cb, true);
                            _postRaceIgnoredAiPairs.Add((ca, cb));
                        }
                    }
                }
            }
        }

        private void SetPlayerInputLocked(bool locked)
        {
            if (!locked)
            {
                RestorePlayerAfterVictory();
            }

            if (_playerLocalInput != null)
            {
                _playerLocalInput.enabled = !locked;
            }

            if (_playerMotor != null)
            {
                IScootyInput provider = locked
                    ? NullInputProvider.Instance
                    : (_playerLocalInput != null ? (IScootyInput)_playerLocalInput : NullInputProvider.Instance);
                _playerMotor.Initialize(provider, _simulationRunner);
            }
        }

        private void SetAIInputLocked(bool locked)
        {
            for (int i = 0; i < _cachedAiCount; i++)
            {
                AIInputProvider aiInput = _cachedAiInputs[i];
                ScootyMotor aiMotor = _cachedAiMotors[i];
                if (aiInput != null)
                {
                    aiInput.enabled = !locked;
                }

                if (aiMotor != null)
                {
                    IScootyInput provider = locked
                        ? NullInputProvider.Instance
                        : (aiInput != null ? (IScootyInput)aiInput : NullInputProvider.Instance);
                    aiMotor.Initialize(provider, _simulationRunner);
                }
            }
        }

        private void FreezeVelocities(bool freeze)
        {
            if (_playerRigidbody != null)
            {
                if (freeze)
                {
                    _playerRigidbody.linearVelocity = Vector3.zero;
                    _playerRigidbody.angularVelocity = Vector3.zero;
                    _playerRigidbody.isKinematic = true;
                }
                else
                {
                    _playerRigidbody.isKinematic = false;
                }
            }

            for (int i = 0; i < _cachedAiCount; i++)
            {
                ScootyMotor m = _cachedAiMotors[i];
                if (m == null) continue;
                Rigidbody rb = m.GetComponent<Rigidbody>();
                if (rb == null) continue;
                if (freeze)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.isKinematic = true;
                }
                else
                {
                    rb.isKinematic = false;
                }
            }
        }

        private void ResetPlayerToStartLine()
        {
            CaptureStartPose();

            if (_playerTransform != null && _hasCapturedStartPose)
            {
                _playerTransform.SetPositionAndRotation(_startPosition, _startRotation);
            }

            if (_playerRigidbody != null)
            {
                _playerRigidbody.isKinematic = false;
                _playerRigidbody.position = _startPosition;
                _playerRigidbody.rotation = _startRotation;
                _playerRigidbody.linearVelocity = Vector3.zero;
                _playerRigidbody.angularVelocity = Vector3.zero;
            }
        }

        private void MarkCurrentAiAsDying()
        {
            _dyingAiInstanceIds.Clear();
            if (_competitorSpawner == null)
            {
                return;
            }

            _competitorSpawner.CollectActiveAiInstances(_dyingAiInstanceIds);
        }

        private void CacheSpawnedCompetitors()
        {
            _cachedAiCount = 0;
            if (_competitorSpawner == null)
            {
                return;
            }

            int spawned = _competitorSpawner.SpawnedCount;
            for (int i = 0; i < spawned && _cachedAiCount < _cachedAiInputs.Length; i++)
            {
                if (_competitorSpawner.TryGetSpawnedAgent(i, out AIInputProvider ai, out ScootyMotor motor))
                {
                    if (ai != null && _dyingAiInstanceIds.Contains(ai.gameObject.GetInstanceID())) continue;
                    _cachedAiInputs[_cachedAiCount] = ai;
                    _cachedAiMotors[_cachedAiCount] = motor;
                    _cachedAiCount++;
                }
            }
            _dyingAiInstanceIds.Clear();
        }

        private void SetupLapTrackerForActiveRacers()
        {
            if (_lapTracker == null)
            {
                return;
            }

            _lapTracker.SetSpline(_bakedSpline);
            _lapTracker.ResetTracker(_selectedLapCount);

            if (_playerTransform != null)
            {
                _lapTracker.RegisterRacer(
                    racerId: 0,
                    displayName: PlayerDisplayName,
                    bodyColor: _playerColor,
                    isPlayer: true,
                    racerTransform: _playerTransform,
                    rb: _playerRigidbody);
            }

            for (int i = 0; i < _cachedAiCount; i++)
            {
                ScootyMotor motor = _cachedAiMotors[i];
                if (motor == null) continue;

                string displayName = motor.gameObject.name;
                Color bodyColor = Color.white;

                VehicleAppearanceController appearance = motor.GetComponent<VehicleAppearanceController>();
                if (appearance != null && appearance.enabled)
                {
                    Renderer rend = motor.GetComponentInChildren<Renderer>();
                    if (rend != null && rend.sharedMaterial != null && rend.sharedMaterial.HasProperty("_BaseColor"))
                    {
                        bodyColor = rend.sharedMaterial.GetColor("_BaseColor");
                    }
                }

                // Trim "AI_1_" prefix if present for cleaner HUD names.
                if (displayName.StartsWith("AI_", StringComparison.Ordinal) && displayName.Length > 5)
                {
                    int secondUnderscore = displayName.IndexOf('_', 3);
                    if (secondUnderscore >= 0 && secondUnderscore + 1 < displayName.Length)
                    {
                        displayName = displayName.Substring(secondUnderscore + 1);
                    }
                }

                _lapTracker.RegisterRacer(
                    racerId: i + 1,
                    displayName: displayName,
                    bodyColor: bodyColor,
                    isPlayer: false,
                    racerTransform: motor.transform,
                    rb: motor.GetComponent<Rigidbody>());
            }
        }

        private void CaptureStartPose()
        {
            if (_startingPosition != null)
            {
                _startingPosition.GetSlotPose(0, out _startPosition, out _startRotation);
                _hasCapturedStartPose = true;
                return;
            }

            if (_playerTransform != null)
            {
                _startPosition = _playerTransform.position;
                _startRotation = _playerTransform.rotation;
                _hasCapturedStartPose = true;
            }
        }

        private void ResolveDependencies()
        {
            if (_simulationRunner == null) _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            if (_competitorSpawner == null) _competitorSpawner = FindFirstObjectByType<CompetitorSpawner>();
            if (_raceContext == null) _raceContext = FindFirstObjectByType<RaceContextProvider>();
            if (_lapTracker == null) _lapTracker = FindFirstObjectByType<LapTracker>();
            if (_feedbackBridge == null) _feedbackBridge = FindFirstObjectByType<RacerFeedbackBridge>();
            if (_startingPosition == null) _startingPosition = FindFirstObjectByType<StartingPositionArea>();

            if (_playerLocalInput == null) _playerLocalInput = FindFirstObjectByType<LocalScootyInput>();
            if (_playerLocalInput != null)
            {
                if (_playerTransform == null) _playerTransform = _playerLocalInput.transform;
                if (_playerMotor == null) _playerMotor = _playerLocalInput.GetComponent<ScootyMotor>();
                if (_playerRigidbody == null) _playerRigidbody = _playerLocalInput.GetComponent<Rigidbody>();
            }

            if (_feedbackBridge != null && _playerMotor != null)
            {
                _feedbackBridge.Initialize(_playerMotor);
            }

            CaptureDefaultPlayerRefs();
        }

        private void CaptureDefaultPlayerRefs()
        {
            if (_hasCapturedDefaultPlayerRefs)
            {
                return;
            }

            if (_playerTransform != null || _playerMotor != null || _playerLocalInput != null)
            {
                _defaultPlayerTransform = _playerTransform;
                _defaultPlayerRigidbody = _playerRigidbody;
                _defaultPlayerMotor = _playerMotor;
                _defaultPlayerLocalInput = _playerLocalInput;
                _hasCapturedDefaultPlayerRefs = true;
            }
        }

        private void SubscribeToLapTracker()
        {
            if (_lapTracker == null) return;
            _lapTracker.OnFinalLapStarted -= HandleFinalLapStarted;
            _lapTracker.OnFinalLapStarted += HandleFinalLapStarted;
            _lapTracker.OnPositionChanged -= HandlePositionChanged;
            _lapTracker.OnPositionChanged += HandlePositionChanged;
            _lapTracker.OnPlayerFinished -= HandlePlayerFinished;
            _lapTracker.OnPlayerFinished += HandlePlayerFinished;
        }

        private void UnsubscribeFromLapTracker()
        {
            if (_lapTracker == null) return;
            _lapTracker.OnFinalLapStarted -= HandleFinalLapStarted;
            _lapTracker.OnPositionChanged -= HandlePositionChanged;
            _lapTracker.OnPlayerFinished -= HandlePlayerFinished;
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
    }
}
