using System;
using KalyanRush.Core;
using KalyanRush.Presentation.Economy;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Serializable row binding for the 5-racer Victory / Race Complete standings list.
    /// Pre-allocated at build time for zero-GC population.
    /// </summary>
    [Serializable]
    public sealed class StandingRowUI
    {
        public GameObject Root;
        public Image Background;
        public Image ColorSwatch;
        public TMP_Text RankText;
        public TMP_Text NameText;
        public TMP_Text TimeText;
    }

    /// <summary>
    /// Zero-GC, SimulationRunner-driven UI controller for Home, In-Game HUD,
    /// Pause Overlay, and Victory / Race Complete screens.
    /// Consumes <see cref="RaceFlowHub.Flow"/> and <see cref="RaceFlowHub.PlayerFeedback"/>.
    /// </summary>
    public sealed class RacingUIController : MonoBehaviour, ITickable
    {
        private const int MaxStandingsRows = 9;
        private const float RankPulseDuration = 0.45f;
        private const float CountdownGoDisplayDuration = 0.85f;
        private const float FinalLapDisplayDuration = 2.4f;
        private const float BoostBarReadyThreshold = 0.99f;
        private const float MaxSpeedKmhForBar = 110f;

        private static readonly string[] OrdinalUpper =
        {
            "--", "1ST", "2ND", "3RD", "4TH", "5TH", "6TH", "7TH", "8TH", "9TH"
        };

        private static readonly string[] OrdinalLower =
        {
            "--", "1st", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th", "9th"
        };

        private static readonly string[] FinishBannerByRank =
        {
            "RACE COMPLETE",
            "VICTORY! 1ST PLACE",
            "2ND PLACE — PODIUM!",
            "3RD PLACE — PODIUM!",
            "FINISH — 4TH PLACE",
            "FINISH — 5TH PLACE",
            "FINISH — 6TH PLACE",
            "FINISH — 7TH PLACE",
            "FINISH — 8TH PLACE",
            "FINISH — 9TH PLACE"
        };

        // Official 5-swatch palette (sampled from Image 1, confirmed #F5B82E gold)
        private static readonly Color LapToggleActiveBg = new Color32(0x00, 0xE5, 0xFF, 0xFF);      // #00E5FF Electric Cyan (tinted pill sprite)
        private static readonly Color LapToggleInactiveBg = new Color32(0x2D, 0x32, 0x3A, 0xD4);    // #2D323A Dark Charcoal/Slate
        private static readonly Color LapToggleActiveText = new Color32(0xE6, 0xD5, 0xB8, 0xFF);    // #E6D5B8 Warm Sand/Cream
        private static readonly Color LapToggleInactiveText = new Color32(0xE6, 0xD5, 0xB8, 0xCC);  // Warm Sand/Cream muted

        private static readonly Color SpeedBarNormalColor = new Color32(0x00, 0xE5, 0xFF, 0xFF);    // #00E5FF Electric Cyan
        private static readonly Color SpeedBarBoostColor = new Color32(0xFF, 0x6B, 0x1A, 0xFF);     // #FF6B1A Fiery Orange
        private static readonly Color SpeedBarDriftColor = new Color32(0xF5, 0xB8, 0x2E, 0xFF);     // #F5B82E Metallic Gold

        private static readonly Color BoostBarChargingColor = new Color32(0x00, 0xE5, 0xFF, 0xE6);  // #00E5FF Electric Cyan
        private static readonly Color BoostBarReadyColor = new Color32(0xF5, 0xB8, 0x2E, 0xFF);     // #F5B82E Metallic Gold
        private static readonly Color BoostBarActiveColor = new Color32(0xFF, 0x6B, 0x1A, 0xFF);    // #FF6B1A Fiery Orange

        private static readonly Color RankDefaultColor = new Color32(0xF5, 0xB8, 0x2E, 0xFF);       // #F5B82E Metallic Gold
        private static readonly Color RankGainColor = new Color32(0x00, 0xE5, 0xFF, 0xFF);          // #00E5FF Electric Cyan
        private static readonly Color RankDropColor = new Color32(0xFF, 0x6B, 0x1A, 0xFF);          // #FF6B1A Fiery Orange

        private static readonly Color GoldBannerColor = new Color32(0xF5, 0xB8, 0x2E, 0xFF);        // #F5B82E Metallic Gold
        private static readonly Color SilverBannerColor = new Color32(0xE6, 0xD5, 0xB8, 0xFF);      // #E6D5B8 Warm Sand/Cream
        private static readonly Color BronzeBannerColor = new Color32(0xFF, 0x6B, 0x1A, 0xFF);      // #FF6B1A Fiery Orange
        private static readonly Color NeutralBannerColor = new Color32(0x00, 0xE5, 0xFF, 0xFF);     // #00E5FF Electric Cyan

        private static readonly Color StandingPlayerBg = new Color32(0x00, 0xE5, 0xFF, 0x3D);       // Cyan translucent highlight
        private static readonly Color StandingEvenBg = new Color32(0x2D, 0x32, 0x3A, 0x99);         // Dark Charcoal
        private static readonly Color StandingOddBg = new Color32(0x2D, 0x32, 0x3A, 0x66);          // Dark Charcoal subtle

        [Header("Core Wiring")]
        [SerializeField] private SimulationRunner _simulationRunner;

        [Header("Top-Level Panels")]
        [SerializeField] private GameObject _homePanel;
        [SerializeField] private GameObject _hudPanel;
        [SerializeField] private GameObject _pauseOverlay;
        [SerializeField] private GameObject _victoryPanel;

        [Header("Home Screen")]
        [SerializeField] private Button _lap1Button;
        [SerializeField] private Image _lap1ButtonBg;
        [SerializeField] private TMP_Text _lap1ButtonText;
        [SerializeField] private Button _lap3Button;
        [SerializeField] private Image _lap3ButtonBg;
        [SerializeField] private TMP_Text _lap3ButtonText;
        [SerializeField] private Button _lap5Button;
        [SerializeField] private Image _lap5ButtonBg;
        [SerializeField] private TMP_Text _lap5ButtonText;
        [SerializeField] private Button _startGameButton;
        [SerializeField] private Button _testModeButton;
        [SerializeField] private Button _controlsToggleButton;
        [SerializeField] private GameObject _controlsHintPanel;

        [Header("In-Game HUD — Top Left")]
        [SerializeField] private GameObject _positionGroup;
        [SerializeField] private TMP_Text _positionRankText;
        [SerializeField] private TMP_Text _positionTotalText;
        [SerializeField] private GameObject _lapGroup;
        [SerializeField] private TMP_Text _lapValueText;
        [SerializeField] private GameObject _testModeBadge;
        [SerializeField] private TMP_Text _raceTimerText;
        [SerializeField] private TMP_Text _bestLapText;
        [SerializeField] private TMP_Text _currentLapText;

        [Header("In-Game HUD — Pause Button")]
        [SerializeField] private Button _pauseButton;

        [Header("In-Game HUD — Bottom Center Speed & Boost")]
        [SerializeField] private TMP_Text _speedValueText;
        [SerializeField] private Image _speedBarFill;
        [SerializeField] private Image _boostBarFill;
        [SerializeField] private TMP_Text _boostStateText;

        [Header("In-Game HUD — Flaming Curved Speedometer Gauge")]
        [SerializeField] private Image _speedGaugeArcFill;
        [SerializeField] private Image _speedGaugeDialBacking;
        [SerializeField, Range(0.4f, 1.0f)] private float _speedGaugeArcSpan = 0.778f; // 280 deg sweep (7:15 -> 4:45)
        [SerializeField] private float _speedGaugeMaxKmh = 180f;

        [Header("In-Game HUD — Dynamic Callouts")]
        [SerializeField] private bool _driveCountdownScale = false;
        [SerializeField] private GameObject _countdownGroup;
        [SerializeField] private TMP_Text _countdownText;
        [SerializeField] private GameObject _finalLapBanner;
        [SerializeField] private TMP_Text _finalLapText;
        [SerializeField] private GameObject _wrongWayBanner;
        [SerializeField] private CanvasGroup _wrongWayCanvasGroup;

        [Header("Pause Overlay")]
        [SerializeField] private TMP_Text _pauseModeSubtitleText;
        [SerializeField] private Button _resumeButton;
        [SerializeField] private Button _restartButton;
        [SerializeField] private Button _switchModeButton;
        [SerializeField] private TMP_Text _switchModeButtonText;
        [SerializeField] private Button _pauseHomeButton;

        [Header("Pause Confirmation Popup")]
        [SerializeField] private GameObject _pauseConfirmPopup;
        [SerializeField] private TMP_Text _pauseConfirmTitleText;
        [SerializeField] private TMP_Text _pauseConfirmBodyText;
        [SerializeField] private Button _pauseConfirmYesButton;
        [SerializeField] private Button _pauseConfirmCancelButton;

        private enum PendingPauseAction : byte
        {
            None = 0,
            Restart = 1,
            ExitHome = 2
        }
        private PendingPauseAction _pendingPauseAction;

        [Header("Victory / Race Complete Panel")]
        [SerializeField] private TMP_Text _victoryBannerText;
        [SerializeField] private Image _victoryBannerAccent;
        [SerializeField] private TMP_Text _victoryTotalTimeText;
        [SerializeField] private TMP_Text _victoryBestLapText;
        [SerializeField] private TMP_Text _victoryLapsText;
        [SerializeField] private StandingRowUI[] _standingRows = new StandingRowUI[MaxStandingsRows];
        [SerializeField] private Button _raceAgainButton;
        [SerializeField] private Button _victoryHomeButton;

        [Header("Coin & Wallet Displays (Zero-GC TMP)")]
        [SerializeField] private TMP_Text _hudCoinsText;
        [SerializeField] private TMP_Text _homeWalletCoinsText;
        [SerializeField] private TMP_Text _victoryCoinsEarnedText;
        [SerializeField] private TMP_Text _victoryTotalCoinsText;

        // Bound runtime contracts
        private IRaceFlowState _flow;
        private IRacerFeedbackEvents _feedback;
        private bool _isRegisteredWithRunner;
        private bool _controlsVisible;

        // Pre-allocated standings buffer (zero-GC)
        private readonly RacerStandingEntry[] _standingsBuffer = new RacerStandingEntry[MaxStandingsRows];

        // Dirty-check caches
        private bool _hasStateCache;
        private RaceState _lastState;
        private GameMode _lastGameMode;
        private int _lastSelectedLapCount = -1;
        private int _lastPosition = -1;
        private int _lastTotalRacers = -1;
        private int _lastLap = -1;
        private int _lastTotalLaps = -1;
        private int _lastTimerCentis = -1;
        private int _lastCurrentLapCentis = -1;
        private int _lastBestLapCentis = -1;
        private int _lastSpeedKmhInt = -1;
        private int _lastSpeedBarBucket = -1;
        private int _lastBoostBucket = -1;
        private bool _lastIsBoosting;
        private bool _lastIsDrifting;
        private bool _lastWrongWay;
        private int _lastCountdownInt = -1;

        // Transient visual animation timers (unscaled so callouts stay crisp)
        private float _rankPulseTimer;
        private Color _rankPulseColor = RankDefaultColor;
        private float _countdownPopTimer;
        private float _countdownGoTimer;
        private float _finalLapTimer;
        private float _victoryRevealTimer;
        private bool _waitingVictoryReveal;
        private VictoryDriftController _subscribedVictoryDrift;
        private float _wrongWayFlashPhase;

        private void Awake()
        {
            WireButtons();
            if (_controlsHintPanel != null)
            {
                _controlsHintPanel.SetActive(_controlsVisible);
            }

            HideAllCallouts();
            ApplyPanelVisibility(RaceState.Home, GameMode.Race);
            UpdateLapToggleVisuals(3);
        }

        private void OnEnable()
        {
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered += HandlePlayerFeedbackRegistered;

            if (RaceFlowHub.Flow != null)
            {
                BindFlow(RaceFlowHub.Flow);
            }

            if (RaceFlowHub.PlayerFeedback != null)
            {
                _feedback = RaceFlowHub.PlayerFeedback;
            }

            RegisterWithRunner();
            BindCurrencyEvents(true);
            RefreshCoinDisplays();
        }

        private void OnDisable()
        {
            BindCurrencyEvents(false);
            BindVictoryDriftReveal(null);
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered -= HandlePlayerFeedbackRegistered;

            UnbindFlow();
            UnregisterFromRunner();
        }

        private void OnDestroy()
        {
            UnwireButtons();
        }

        public void Tick(float dt)
        {
            if (_flow == null && RaceFlowHub.Flow != null)
            {
                BindFlow(RaceFlowHub.Flow);
            }

            if (_feedback == null && RaceFlowHub.PlayerFeedback != null)
            {
                _feedback = RaceFlowHub.PlayerFeedback;
            }

            float unscaledDt = Time.unscaledDeltaTime;

            if (_flow != null)
            {
                RaceState state = _flow.CurrentState;
                GameMode mode = _flow.ActiveGameMode;

                if (!_hasStateCache || state != _lastState || mode != _lastGameMode)
                {
                    SyncStateAndMode(state, mode);
                }

                if (state == RaceState.Home)
                {
                    int selectedLaps = _flow.SelectedLapCount;
                    if (selectedLaps != _lastSelectedLapCount)
                    {
                        _lastSelectedLapCount = selectedLaps;
                        UpdateLapToggleVisuals(selectedLaps);
                    }
                }
                else if (state == RaceState.Countdown || state == RaceState.Racing)
                {
                    UpdateRaceHud(mode, state, unscaledDt);
                }
                else if (state == RaceState.Finished && _waitingVictoryReveal)
                {
                    _victoryRevealTimer -= unscaledDt;
                    if (_victoryRevealTimer <= 0f)
                    {
                        _waitingVictoryReveal = false;
                        if (_victoryPanel != null) _victoryPanel.SetActive(true);
                    }
                }
            }

            UpdateCalloutAnimations(unscaledDt);
        }

        private void RegisterWithRunner()
        {
            if (_isRegisteredWithRunner) return;

            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            }

            if (_simulationRunner != null)
            {
                _simulationRunner.Register(this);
                _isRegisteredWithRunner = true;
            }
        }

        private void UnregisterFromRunner()
        {
            if (!_isRegisteredWithRunner) return;

            if (_simulationRunner != null)
            {
                _simulationRunner.Unregister(this);
            }

            _isRegisteredWithRunner = false;
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void HandlePlayerFeedbackRegistered(IRacerFeedbackEvents feedback)
        {
            _feedback = feedback;
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_flow, flow)) return;

            UnbindFlow();
            _flow = flow;

            if (_flow == null) return;

            _flow.OnRaceStateChanged += HandleRaceStateChanged;
            _flow.OnCountdownTick += HandleCountdownTick;
            _flow.OnFinalLapStarted += HandleFinalLapStarted;
            _flow.OnRaceFinished += HandleRaceFinished;
            _flow.OnPositionChanged += HandlePositionChanged;

            _hasStateCache = false;
            SyncStateAndMode(_flow.CurrentState, _flow.ActiveGameMode);
            _lastSelectedLapCount = _flow.SelectedLapCount;
            UpdateLapToggleVisuals(_lastSelectedLapCount);
        }

        private void UnbindFlow()
        {
            if (_flow == null) return;

            _flow.OnRaceStateChanged -= HandleRaceStateChanged;
            _flow.OnCountdownTick -= HandleCountdownTick;
            _flow.OnFinalLapStarted -= HandleFinalLapStarted;
            _flow.OnRaceFinished -= HandleRaceFinished;
            _flow.OnPositionChanged -= HandlePositionChanged;
            _flow = null;
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            GameMode mode = _flow != null ? _flow.ActiveGameMode : GameMode.Race;
            SyncStateAndMode(newState, mode);
        }

        private void HandleCountdownTick(int secondsRemaining)
        {
            if (_countdownGroup == null || _countdownText == null) return;

            _lastCountdownInt = secondsRemaining;
            if (secondsRemaining > 0)
            {
                _countdownGroup.SetActive(true);
                _countdownText.SetText("{0}", secondsRemaining);
                _countdownText.color = Color.white;
                _countdownPopTimer = 0.35f;
                _countdownGoTimer = 0f;
            }
            else
            {
                _countdownGroup.SetActive(true);
                _countdownText.text = "GO!";
                _countdownText.color = BoostBarReadyColor;
                _countdownPopTimer = 0.4f;
                _countdownGoTimer = CountdownGoDisplayDuration;
            }
        }

        private void HandleFinalLapStarted()
        {
            if (_flow != null && _flow.ActiveGameMode == GameMode.TestMode) return;
            if (_finalLapBanner == null) return;

            _finalLapBanner.SetActive(true);
            if (_finalLapText != null)
            {
                _finalLapText.text = "FINAL LAP!";
            }

            _finalLapTimer = FinalLapDisplayDuration;
        }

        private void HandleRaceFinished(RaceResultSummary summary)
        {
            PopulateVictoryScreen(summary);
            SyncStateAndMode(RaceState.Finished, summary.ActiveGameMode);
        }

        private void HandlePositionChanged(int oldPos, int newPos)
        {
            if (_positionRankText == null) return;

            if (oldPos > 0 && newPos > 0 && newPos != oldPos)
            {
                _rankPulseColor = newPos < oldPos ? RankGainColor : RankDropColor;
                _rankPulseTimer = RankPulseDuration;
                _positionRankText.color = _rankPulseColor;
            }
        }

        private void SyncStateAndMode(RaceState state, GameMode mode)
        {
            _hasStateCache = true;
            _lastState = state;
            _lastGameMode = mode;

            ApplyPanelVisibility(state, mode);

            if (state == RaceState.Home)
            {
                ClosePauseConfirm();
                _waitingVictoryReveal = false;
                _victoryRevealTimer = 0f;
                BindVictoryDriftReveal(null);
                HideAllCallouts();
                ResetHudDirtyCaches();
                if (_flow != null)
                {
                    _lastSelectedLapCount = _flow.SelectedLapCount;
                    UpdateLapToggleVisuals(_lastSelectedLapCount);
                }
            }
            else if (state == RaceState.Countdown)
            {
                _waitingVictoryReveal = false;
                _victoryRevealTimer = 0f;
                BindVictoryDriftReveal(null);
                ResetHudDirtyCaches();
                if (_finalLapBanner != null) _finalLapBanner.SetActive(false);
                if (_wrongWayBanner != null) _wrongWayBanner.SetActive(false);
                _finalLapTimer = 0f;
                _lastWrongWay = false;

                if (_flow != null && _flow.CountdownSecondsRemaining > 0)
                {
                    HandleCountdownTick(_flow.CountdownSecondsRemaining);
                }
            }
            else if (state == RaceState.Racing)
            {
                if (_countdownGoTimer <= 0f && _countdownGroup != null)
                {
                    _countdownGroup.SetActive(false);
                }
            }
            else if (state == RaceState.Paused)
            {
                ClosePauseConfirm();
                UpdatePauseOverlayLabels(mode);
            }
            else if (state == RaceState.Finished)
            {
                ClosePauseConfirm();
                HideAllCallouts();
                _waitingVictoryReveal = true;
                bool isMp = _flow is RaceStateManager rsm && rsm.IsMultiplayerMode;
                if (isMp)
                {
                    BindVictoryDriftReveal(null);
                    _victoryRevealTimer = 0.65f;
                }
                else
                {
                    // Safety fallback timer so Victory UI always appears; synced early to VictoryDriftController.OnPhaseCParked!
                    _victoryRevealTimer = 8.0f;
                    VictoryDriftController vdc = FindFirstObjectByType<VictoryDriftController>();
                    BindVictoryDriftReveal(vdc);
                    if (vdc != null && vdc.IsParked)
                    {
                        _victoryRevealTimer = 0.35f;
                    }
                }
                if (_victoryPanel != null) _victoryPanel.SetActive(false);
                if (_flow != null)
                {
                    PopulateVictoryScreen(_flow.LastResult);
                }
            }
        }

        private void HandleVictoryDriftParked()
        {
            if (_waitingVictoryReveal && _victoryRevealTimer > 0.35f)
            {
                _victoryRevealTimer = 0.35f;
            }
        }

        private void BindVictoryDriftReveal(VictoryDriftController controller)
        {
            if (_subscribedVictoryDrift != null)
            {
                _subscribedVictoryDrift.OnPhaseCParked -= HandleVictoryDriftParked;
                _subscribedVictoryDrift = null;
            }
            if (controller != null)
            {
                controller.OnPhaseCParked += HandleVictoryDriftParked;
                _subscribedVictoryDrift = controller;
            }
        }

        private void ApplyPanelVisibility(RaceState state, GameMode mode)
        {
            bool isHome = state == RaceState.Home;
            bool isCountdown = state == RaceState.Countdown;
            bool isPaused = state == RaceState.Paused;
            bool isFinished = state == RaceState.Finished;
            bool showHud = isCountdown || state == RaceState.Racing || isPaused;
            bool showHudWidgets = !isCountdown && (state == RaceState.Racing || isPaused);
            bool isTestMode = mode == GameMode.TestMode;

            if (_homePanel != null) _homePanel.SetActive(isHome);
            if (_hudPanel != null) _hudPanel.SetActive(showHud);
            if (_pauseOverlay != null) _pauseOverlay.SetActive(isPaused);
            if (_victoryPanel != null) _victoryPanel.SetActive(isFinished && !_waitingVictoryReveal);

            if (_positionGroup != null) _positionGroup.SetActive(showHudWidgets && !isTestMode);
            if (_lapGroup != null) _lapGroup.SetActive(showHudWidgets && !isTestMode);
            if (_testModeBadge != null) _testModeBadge.SetActive(showHudWidgets && isTestMode);
            if (_pauseButton != null) _pauseButton.gameObject.SetActive(showHudWidgets);
        }

        private void UpdateRaceHud(GameMode mode, RaceState state, float unscaledDt)
        {
            bool isTestMode = mode == GameMode.TestMode;

            if (!isTestMode)
            {
                int pos = _flow.CurrentPosition;
                int total = _flow.TotalRacers;
                if (pos != _lastPosition || total != _lastTotalRacers)
                {
                    _lastPosition = pos;
                    _lastTotalRacers = total;
                    if (_positionRankText != null)
                    {
                        _positionRankText.text = GetOrdinalLower(pos);
                    }
                    if (_positionTotalText != null)
                    {
                        _positionTotalText.SetText("/ {0}", total);
                    }
                }

                int lap = _flow.CurrentLap;
                int totalLaps = _flow.TotalLaps;
                if (lap != _lastLap || totalLaps != _lastTotalLaps)
                {
                    _lastLap = lap;
                    _lastTotalLaps = totalLaps;
                    if (_lapValueText != null)
                    {
                        _lapValueText.SetText("LAP {0} / {1}", lap, totalLaps);
                    }
                }
            }

            // Timers (centiseconds dirty check for zero-GC)
            int raceCentis = Mathf.Max(0, Mathf.FloorToInt(_flow.RaceElapsedTime * 100f));
            if (raceCentis != _lastTimerCentis)
            {
                _lastTimerCentis = raceCentis;
                SetFormattedTime(_raceTimerText, raceCentis);
            }

            int currentLapCentis = Mathf.Max(0, Mathf.FloorToInt(_flow.CurrentLapTime * 100f));
            if (currentLapCentis != _lastCurrentLapCentis)
            {
                _lastCurrentLapCentis = currentLapCentis;
                SetFormattedTime(_currentLapText, currentLapCentis);
            }

            float bestLap = _flow.BestLapTime;
            int bestCentis = bestLap > 0.001f ? Mathf.FloorToInt(bestLap * 100f) : -2;
            if (bestCentis != _lastBestLapCentis)
            {
                _lastBestLapCentis = bestCentis;
                if (_bestLapText != null)
                {
                    if (bestCentis > 0)
                    {
                        SetFormattedTime(_bestLapText, bestCentis);
                    }
                    else
                    {
                        _bestLapText.text = "--:--.--";
                    }
                }
            }

            // Speedometer & Boost bar
            if (_feedback != null)
            {
                float speedKmh = Mathf.Max(0f, _feedback.SpeedKmh);
                int speedInt = Mathf.RoundToInt(speedKmh);
                if (speedInt != _lastSpeedKmhInt)
                {
                    _lastSpeedKmhInt = speedInt;
                    if (_speedValueText != null)
                    {
                        _speedValueText.SetText("{0}", speedInt);
                    }
                }

                float speedNorm = Mathf.Clamp01(speedKmh / MaxSpeedKmhForBar);
                float gaugeNorm = Mathf.Clamp01(speedKmh / Mathf.Max(60f, _speedGaugeMaxKmh));
                bool isBoosting = _feedback.IsBoosting;
                bool isDrifting = _feedback.IsDrifting;
                int speedBucket = Mathf.RoundToInt(gaugeNorm * 200f);
                bool speedChanged = speedBucket != _lastSpeedBarBucket || isBoosting != _lastIsBoosting || isDrifting != _lastIsDrifting;
                if (speedChanged)
                {
                    _lastSpeedBarBucket = speedBucket;
                    if (_speedBarFill != null)
                    {
                        _speedBarFill.fillAmount = speedNorm;
                        _speedBarFill.color = isBoosting
                            ? SpeedBarBoostColor
                            : (isDrifting ? SpeedBarDriftColor : SpeedBarNormalColor);
                    }
                    if (_speedGaugeArcFill != null)
                    {
                        _speedGaugeArcFill.fillAmount = gaugeNorm * _speedGaugeArcSpan;
                        if (isBoosting)
                        {
                            _speedGaugeArcFill.color = SpeedBarBoostColor;
                        }
                        else if (isDrifting)
                        {
                            _speedGaugeArcFill.color = SpeedBarDriftColor;
                        }
                        else
                        {
                            // Smooth 3-stop arcade ramp: Electric Cyan -> Metallic Gold -> Fiery Orange redline
                            Color arcCol = gaugeNorm < 0.55f
                                ? Color.Lerp(SpeedBarNormalColor, SpeedBarDriftColor, gaugeNorm / 0.55f)
                                : Color.Lerp(SpeedBarDriftColor, SpeedBarBoostColor, (gaugeNorm - 0.55f) / 0.45f);
                            _speedGaugeArcFill.color = arcCol;
                        }
                    }
                }

                // Dynamic flaming dial scale/alpha pulse at high speed or active boost
                if (_speedGaugeDialBacking != null)
                {
                    if (isBoosting)
                    {
                        float p = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 16f);
                        _speedGaugeDialBacking.color = new Color(1f, Mathf.Lerp(0.86f, 1f, p), Mathf.Lerp(0.75f, 1f, p), 1f);
                        float sc = 1.0f + 0.025f * p;
                        _speedGaugeDialBacking.rectTransform.localScale = new Vector3(sc, sc, 1f);
                    }
                    else if (gaugeNorm > 0.72f)
                    {
                        float heat = (gaugeNorm - 0.72f) / 0.28f;
                        float p = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 10f);
                        _speedGaugeDialBacking.color = new Color(1f, Mathf.Lerp(1f, 0.92f, heat * p), Mathf.Lerp(1f, 0.85f, heat * p), 1f);
                        _speedGaugeDialBacking.rectTransform.localScale = Vector3.one;
                    }
                    else
                    {
                        _speedGaugeDialBacking.color = Color.white;
                        _speedGaugeDialBacking.rectTransform.localScale = Vector3.one;
                    }
                }

                float boost = Mathf.Clamp01(_feedback.BoostAmount);
                int boostBucket = Mathf.RoundToInt(boost * 200f);
                if (boostBucket != _lastBoostBucket || isBoosting != _lastIsBoosting || isDrifting != _lastIsDrifting)
                {
                    _lastBoostBucket = boostBucket;
                    _lastIsBoosting = isBoosting;
                    _lastIsDrifting = isDrifting;

                    bool isReady = boost >= BoostBarReadyThreshold;
                    if (_boostBarFill != null)
                    {
                        _boostBarFill.fillAmount = boost;
                        if (isBoosting)
                        {
                            _boostBarFill.color = BoostBarActiveColor;
                        }
                        else if (isReady)
                        {
                            _boostBarFill.color = BoostBarReadyColor;
                        }
                        else
                        {
                            _boostBarFill.color = boost <= 0.005f
                                ? new Color(0.28f, 0.34f, 0.42f, 0.45f)
                                : BoostBarChargingColor;
                        }
                    }

                    if (_boostStateText != null)
                    {
                        if (isBoosting)
                        {
                            _boostStateText.text = "NITRO ACTIVE";
                            _boostStateText.color = BoostBarActiveColor;
                            _boostStateText.rectTransform.localScale = Vector3.one;
                        }
                        else if (isReady)
                        {
                            _boostStateText.text = "NITRO READY!";
                            _boostStateText.color = BoostBarReadyColor;
                        }
                        else
                        {
                            _boostStateText.text = "NITRO";
                            _boostStateText.color = LapToggleInactiveText;
                            _boostStateText.rectTransform.localScale = Vector3.one;
                        }
                    }
                }

                // Subtle electric cyan / gold pulse on charged nitro bar + "NITRO READY!" text
                if (!isBoosting && boost >= BoostBarReadyThreshold)
                {
                    float pulse = 0.78f + 0.22f * Mathf.Sin(Time.unscaledTime * 7f);
                    if (_boostBarFill != null)
                    {
                        Color c = BoostBarReadyColor;
                        c.a = pulse;
                        _boostBarFill.color = c;
                    }
                    if (_boostStateText != null)
                    {
                        float textScale = 1.0f + 0.06f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 7f));
                        _boostStateText.rectTransform.localScale = new Vector3(textScale, textScale, 1f);
                    }
                }
            }

            // Wrong way warning
            bool isWrongWay = !isTestMode && state == RaceState.Racing && _flow.IsWrongWay;
            if (isWrongWay != _lastWrongWay)
            {
                _lastWrongWay = isWrongWay;
                _wrongWayFlashPhase = 0f;
                if (_wrongWayBanner != null)
                {
                    _wrongWayBanner.SetActive(isWrongWay);
                }
            }

            if (isWrongWay && _wrongWayCanvasGroup != null)
            {
                _wrongWayFlashPhase += unscaledDt * 8f;
                _wrongWayCanvasGroup.alpha = 0.45f + 0.55f * Mathf.Abs(Mathf.Sin(_wrongWayFlashPhase));
            }
        }

        private void UpdateCalloutAnimations(float unscaledDt)
        {
            if (_rankPulseTimer > 0f)
            {
                _rankPulseTimer = Mathf.Max(0f, _rankPulseTimer - unscaledDt);
                if (_positionRankText != null)
                {
                    float t = 1f - (_rankPulseTimer / RankPulseDuration);
                    _positionRankText.color = Color.Lerp(_rankPulseColor, RankDefaultColor, t);
                }
            }

            if (_countdownPopTimer > 0f && _countdownText != null)
            {
                _countdownPopTimer = Mathf.Max(0f, _countdownPopTimer - unscaledDt);
                if (_driveCountdownScale)
                {
                    float t = _countdownPopTimer / 0.35f;
                    float scale = 1f + t * 0.35f;
                    _countdownText.rectTransform.localScale = new Vector3(scale, scale, 1f);
                }
            }

            if (_countdownGoTimer > 0f)
            {
                _countdownGoTimer -= unscaledDt;
                if (_countdownGoTimer <= 0f && _countdownGroup != null)
                {
                    _countdownGroup.SetActive(false);
                }
            }

            if (_finalLapTimer > 0f)
            {
                _finalLapTimer -= unscaledDt;
                if (_finalLapTimer <= 0f && _finalLapBanner != null)
                {
                    _finalLapBanner.SetActive(false);
                }
            }
        }

        private void UpdateLapToggleVisuals(int selectedLaps)
        {
            SetLapToggleStyle(_lap1ButtonBg, _lap1ButtonText, selectedLaps == 1);
            SetLapToggleStyle(_lap3ButtonBg, _lap3ButtonText, selectedLaps == 3);
            SetLapToggleStyle(_lap5ButtonBg, _lap5ButtonText, selectedLaps == 5);
        }

        private static void SetLapToggleStyle(Image bg, TMP_Text label, bool isActive)
        {
            if (bg != null)
            {
                bg.color = isActive ? LapToggleActiveBg : LapToggleInactiveBg;
            }
            if (label != null)
            {
                label.color = isActive ? LapToggleActiveText : LapToggleInactiveText;
            }
        }

        private void UpdatePauseOverlayLabels(GameMode mode)
        {
            bool isMp = _flow is RaceStateManager rsm && rsm.IsMultiplayerMode;
            bool isTestMode = !isMp && mode == GameMode.TestMode;
            if (_pauseModeSubtitleText != null)
            {
                _pauseModeSubtitleText.text = isMp ? "MULTIPLAYER" : (isTestMode ? "TEST MODE" : "RACE MODE");
            }
            if (_switchModeButton != null)
            {
                _switchModeButton.gameObject.SetActive(false);
            }
        }

        private void PopulateVictoryScreen(RaceResultSummary summary)
        {
            int rank = Mathf.Max(1, summary.FinalRank);
            if (_victoryBannerText != null)
            {
                int clampedRank = rank < FinishBannerByRank.Length ? rank : 0;
                _victoryBannerText.text = FinishBannerByRank[clampedRank];
                if (summary.IsVictory)
                {
                    _victoryBannerText.color = GoldBannerColor;
                }
                else if (summary.IsPodium)
                {
                    _victoryBannerText.color = rank == 2 ? SilverBannerColor : BronzeBannerColor;
                }
                else
                {
                    _victoryBannerText.color = NeutralBannerColor;
                }
            }

            if (_victoryBannerAccent != null)
            {
                _victoryBannerAccent.color = rank == 1
                    ? GoldBannerColor
                    : (rank == 2 ? SilverBannerColor : (rank == 3 ? BronzeBannerColor : NeutralBannerColor));
            }

            SetFormattedTime(_victoryTotalTimeText, Mathf.Max(0, Mathf.FloorToInt(summary.TotalTimeSeconds * 100f)));
            RefreshCoinDisplays();

            if (_victoryBestLapText != null)
            {
                if (summary.BestLapSeconds > 0.001f)
                {
                    SetFormattedTime(_victoryBestLapText, Mathf.FloorToInt(summary.BestLapSeconds * 100f));
                }
                else
                {
                    _victoryBestLapText.text = "--:--.--";
                }
            }

            if (_victoryLapsText != null)
            {
                _victoryLapsText.SetText("{0}", Mathf.Max(0, summary.TotalLaps));
            }

            // Zero-GC standings snapshot (scales smoothly for 5-9 racers).
            int count = _flow != null ? _flow.GetStandingsNonAlloc(_standingsBuffer) : 0;
            bool compactRows = count > 5;
            if (_standingRows.Length > 0 && _standingRows[0] != null && _standingRows[0].Root != null)
            {
                Transform listParent = _standingRows[0].Root.transform.parent;
                if (listParent != null)
                {
                    VerticalLayoutGroup vlg = listParent.GetComponent<VerticalLayoutGroup>();
                    if (vlg != null)
                    {
                        vlg.spacing = compactRows ? 3f : 6f;
                    }
                }
            }

            for (int i = 0; i < _standingRows.Length; i++)
            {
                StandingRowUI row = _standingRows[i];
                if (row == null || row.Root == null) continue;

                if (i < count)
                {
                    RacerStandingEntry entry = _standingsBuffer[i];
                    row.Root.SetActive(true);

                    LayoutElement le = row.Root.GetComponent<LayoutElement>();
                    if (le != null)
                    {
                        le.preferredHeight = compactRows ? 25f : 45f;
                    }
                    else
                    {
                        RectTransform rowRt = row.Root.transform as RectTransform;
                        if (rowRt != null)
                        {
                            rowRt.sizeDelta = new Vector2(rowRt.sizeDelta.x, compactRows ? 25f : 45f);
                        }
                    }

                    if (row.Background != null)
                    {
                        row.Background.color = entry.IsPlayer
                            ? StandingPlayerBg
                            : ((i & 1) == 0 ? StandingEvenBg : StandingOddBg);
                    }

                    if (row.ColorSwatch != null)
                    {
                        row.ColorSwatch.color = entry.BodyColor;
                    }

                    if (row.RankText != null)
                    {
                        row.RankText.text = GetOrdinalUpper(entry.Rank);
                        row.RankText.color = entry.IsPlayer ? GoldBannerColor : Color.white;
                    }

                    if (row.NameText != null)
                    {
                        row.NameText.text = entry.IsPlayer
                            ? (string.IsNullOrEmpty(entry.DisplayName) ? "YOU" : entry.DisplayName)
                            : (string.IsNullOrEmpty(entry.DisplayName) ? "RACER" : entry.DisplayName);
                        row.NameText.color = entry.IsPlayer ? GoldBannerColor : LapToggleInactiveText;
                    }

                    if (row.TimeText != null)
                    {
                        if (entry.IsFinished && entry.TotalTimeSeconds > 0.001f)
                        {
                            SetFormattedTime(row.TimeText, Mathf.FloorToInt(entry.TotalTimeSeconds * 100f));
                        }
                        else
                        {
                            row.TimeText.text = "RACING";
                        }
                    }
                }
                else
                {
                    row.Root.SetActive(false);
                }
            }
        }

        private void HideAllCallouts()
        {
            if (_countdownGroup != null) _countdownGroup.SetActive(false);
            if (_finalLapBanner != null) _finalLapBanner.SetActive(false);
            if (_wrongWayBanner != null) _wrongWayBanner.SetActive(false);
            _countdownPopTimer = 0f;
            _countdownGoTimer = 0f;
            _finalLapTimer = 0f;
            _rankPulseTimer = 0f;
            _lastCountdownInt = -1;
            _lastWrongWay = false;
        }

        private void ResetHudDirtyCaches()
        {
            _lastPosition = -1;
            _lastTotalRacers = -1;
            _lastLap = -1;
            _lastTotalLaps = -1;
            _lastTimerCentis = -1;
            _lastCurrentLapCentis = -1;
            _lastBestLapCentis = -1;
            _lastSpeedKmhInt = -1;
            _lastSpeedBarBucket = -1;
            _lastBoostBucket = -1;
            _lastIsBoosting = false;
            _lastIsDrifting = false;
        }

        private static void SetFormattedTime(TMP_Text target, int totalCentis)
        {
            if (target == null) return;

            int mins = totalCentis / 6000;
            int rem = totalCentis - mins * 6000;
            int secs = rem / 100;
            int centis = rem - secs * 100;
            target.SetText("{0:00}:{1:00}.{2:00}", mins, secs, centis);
        }

        private static string GetOrdinalUpper(int rank)
        {
            if (rank >= 1 && rank < OrdinalUpper.Length) return OrdinalUpper[rank];
            return OrdinalUpper[0];
        }

        private static string GetOrdinalLower(int rank)
        {
            if (rank >= 1 && rank < OrdinalLower.Length) return OrdinalLower[rank];
            return OrdinalLower[0];
        }

        // --- Button Callbacks ---

        private void WireButtons()
        {
            if (_lap1Button != null) _lap1Button.onClick.AddListener(OnLap1Clicked);
            if (_lap3Button != null) _lap3Button.onClick.AddListener(OnLap3Clicked);
            if (_lap5Button != null) _lap5Button.onClick.AddListener(OnLap5Clicked);
            if (_startGameButton != null) _startGameButton.onClick.AddListener(OnStartGameClicked);
            if (_testModeButton != null) _testModeButton.onClick.AddListener(OnTestModeClicked);
            if (_controlsToggleButton != null) _controlsToggleButton.onClick.AddListener(OnControlsToggleClicked);

            if (_pauseButton != null) _pauseButton.onClick.AddListener(OnPauseClicked);
            if (_resumeButton != null) _resumeButton.onClick.AddListener(OnResumeClicked);
            if (_restartButton != null) _restartButton.onClick.AddListener(OnRestartClicked);
            if (_pauseHomeButton != null) _pauseHomeButton.onClick.AddListener(OnPauseHomeClicked);
            if (_pauseConfirmYesButton != null) _pauseConfirmYesButton.onClick.AddListener(OnPauseConfirmYesClicked);
            if (_pauseConfirmCancelButton != null) _pauseConfirmCancelButton.onClick.AddListener(OnPauseConfirmCancelClicked);

            if (_raceAgainButton != null) _raceAgainButton.onClick.AddListener(OnRaceAgainClicked);
            if (_victoryHomeButton != null) _victoryHomeButton.onClick.AddListener(OnHomeClicked);
        }

        private void UnwireButtons()
        {
            if (_lap1Button != null) _lap1Button.onClick.RemoveListener(OnLap1Clicked);
            if (_lap3Button != null) _lap3Button.onClick.RemoveListener(OnLap3Clicked);
            if (_lap5Button != null) _lap5Button.onClick.RemoveListener(OnLap5Clicked);
            if (_startGameButton != null) _startGameButton.onClick.RemoveListener(OnStartGameClicked);
            if (_testModeButton != null) _testModeButton.onClick.RemoveListener(OnTestModeClicked);
            if (_controlsToggleButton != null) _controlsToggleButton.onClick.RemoveListener(OnControlsToggleClicked);

            if (_pauseButton != null) _pauseButton.onClick.RemoveListener(OnPauseClicked);
            if (_resumeButton != null) _resumeButton.onClick.RemoveListener(OnResumeClicked);
            if (_restartButton != null) _restartButton.onClick.RemoveListener(OnRestartClicked);
            if (_pauseHomeButton != null) _pauseHomeButton.onClick.RemoveListener(OnPauseHomeClicked);
            if (_pauseConfirmYesButton != null) _pauseConfirmYesButton.onClick.RemoveListener(OnPauseConfirmYesClicked);
            if (_pauseConfirmCancelButton != null) _pauseConfirmCancelButton.onClick.RemoveListener(OnPauseConfirmCancelClicked);

            if (_raceAgainButton != null) _raceAgainButton.onClick.RemoveListener(OnRaceAgainClicked);
            if (_victoryHomeButton != null) _victoryHomeButton.onClick.RemoveListener(OnHomeClicked);
        }

        private void OnLap1Clicked() => SelectLap(1);
        private void OnLap3Clicked() => SelectLap(3);
        private void OnLap5Clicked() => SelectLap(5);

        private void SelectLap(int laps)
        {
            _lastSelectedLapCount = laps;
            UpdateLapToggleVisuals(laps);
            _flow?.SelectLapCount(laps);
        }

        private void OnStartGameClicked()
        {
            int laps = _lastSelectedLapCount > 0 ? _lastSelectedLapCount : 3;
            _flow?.StartRace(laps);
        }

        private void OnTestModeClicked()
        {
            _flow?.StartTestMode();
        }

        private void OnControlsToggleClicked()
        {
            _controlsVisible = !_controlsVisible;
            if (_controlsHintPanel != null)
            {
                _controlsHintPanel.SetActive(_controlsVisible);
            }
        }

        private void OnPauseClicked()
        {
            _flow?.TogglePause();
        }

        private void OnResumeClicked()
        {
            ClosePauseConfirm();
            _flow?.SetPaused(false);
        }

        private void OnRestartClicked()
        {
            if (_pauseConfirmPopup != null)
            {
                OpenPauseConfirm(
                    PendingPauseAction.Restart,
                    "RESTART RACE?",
                    "Are you sure you want to restart?\nCurrent progress will be lost.");
                return;
            }
            _flow?.RestartRace();
        }

        private void OnPauseHomeClicked()
        {
            if (_pauseConfirmPopup != null)
            {
                OpenPauseConfirm(
                    PendingPauseAction.ExitHome,
                    "EXIT TO HOME?",
                    "Are you sure you want to exit to the home screen?\nCurrent progress will be lost.");
                return;
            }
            _flow?.ReturnToHome();
            RefreshCoinDisplays();
        }

        private void OpenPauseConfirm(PendingPauseAction action, string title, string body)
        {
            _pendingPauseAction = action;
            if (_pauseConfirmTitleText != null) _pauseConfirmTitleText.text = title;
            if (_pauseConfirmBodyText != null) _pauseConfirmBodyText.text = body;
            if (_pauseConfirmPopup != null) _pauseConfirmPopup.SetActive(true);
        }

        private void ClosePauseConfirm()
        {
            _pendingPauseAction = PendingPauseAction.None;
            if (_pauseConfirmPopup != null) _pauseConfirmPopup.SetActive(false);
        }

        private void OnPauseConfirmYesClicked()
        {
            PendingPauseAction action = _pendingPauseAction;
            ClosePauseConfirm();
            if (action == PendingPauseAction.Restart)
            {
                _flow?.RestartRace();
            }
            else if (action == PendingPauseAction.ExitHome)
            {
                _flow?.ReturnToHome();
                RefreshCoinDisplays();
            }
        }

        private void OnPauseConfirmCancelClicked()
        {
            ClosePauseConfirm();
        }

        private void OnRaceAgainClicked()
        {
            _flow?.RestartRace();
        }

        private void OnHomeClicked()
        {
            _flow?.ReturnToHome();
            RefreshCoinDisplays();
        }

        private void BindCurrencyEvents(bool subscribe)
        {
            CurrencyManager cm = CurrencyManager.Instance;
            if (cm == null) return;

            cm.OnSessionCoinsChanged -= HandleSessionCoinsChanged;
            cm.OnTotalCoinsChanged -= HandleTotalCoinsChanged;
            if (subscribe)
            {
                cm.OnSessionCoinsChanged += HandleSessionCoinsChanged;
                cm.OnTotalCoinsChanged += HandleTotalCoinsChanged;
            }
        }

        private void RefreshCoinDisplays()
        {
            CurrencyManager cm = CurrencyManager.Instance;
            if (cm == null) return;

            HandleSessionCoinsChanged(cm.SessionCoins);
            HandleTotalCoinsChanged(cm.TotalCoins);
        }

        private void HandleSessionCoinsChanged(int sessionCoins)
        {
            if (_hudCoinsText != null)
            {
                _hudCoinsText.SetText("{0}", sessionCoins);
            }
            if (_victoryCoinsEarnedText != null)
            {
                _victoryCoinsEarnedText.SetText("+{0} COINS", sessionCoins);
            }
        }

        private void HandleTotalCoinsChanged(int totalCoins)
        {
            if (_homeWalletCoinsText != null)
            {
                _homeWalletCoinsText.SetText("{0}", totalCoins);
            }
            if (_victoryTotalCoinsText != null)
            {
                _victoryTotalCoinsText.SetText("WALLET: {0}", totalCoins);
            }
        }
    }
}
