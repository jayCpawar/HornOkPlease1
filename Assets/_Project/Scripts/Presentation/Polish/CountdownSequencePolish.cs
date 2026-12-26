using System.Reflection;
using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using TMPro;
using UnityEngine;

namespace KalyanRush.Presentation.Polish
{
    /// <summary>
    /// Drives synchronized countdown audio + scale punch (sole owner of countdown text scale),
    /// plus deduplicated lap-complete, final-lap, and victory fanfare audio cues.
    /// Registered with <see cref="SimulationRunner"/> (<see cref="ITickable"/>); zero Update/FixedUpdate.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CountdownSequencePolish : MonoBehaviour, ITickable
    {
        private const float PunchStartScale = 1.45f;
        private const float TickPunchDuration = 0.35f;
        private const float GoPunchDuration = 0.42f;

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private TMP_Text _countdownText;

        private IRaceFlowState _boundFlow;
        private bool _isRegistered;
        private bool _hasStarted;

        // Deduplication & lap tracking
        private int _lastPlayedCountdownTick = int.MinValue;
        private int _lastLap = -1;
        private bool _isFinalLap;
        private bool _victoryPlayed;

        // Scale punch state (unscaled so pause/frame hitches stay crisp)
        private float _punchTimer;
        private float _punchDuration = TickPunchDuration;

        public void Configure(SimulationRunner runner, TMP_Text countdownText)
        {
            _simulationRunner = runner;
            _countdownText = countdownText;
            ResetCountdownVisualScale();
        }

        private void Awake()
        {
            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            }
            if (_countdownText == null)
            {
                GameObject go = GameObject.Find("CountdownText");
                if (go != null)
                {
                    _countdownText = go.GetComponent<TMP_Text>();
                }
                else
                {
                    RacingUIController ui = FindFirstObjectByType<RacingUIController>(FindObjectsInactive.Include);
                    if (ui != null)
                    {
                        FieldInfo fi = typeof(RacingUIController).GetField("_countdownText", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (fi != null)
                        {
                            _countdownText = fi.GetValue(ui) as TMP_Text;
                        }
                    }
                }
            }
            ResetCountdownVisualScale();
        }

        private void Start()
        {
            _hasStarted = true;
            RegisterWithRunner();
            BindFlow(RaceFlowHub.Flow);
        }

        private void OnEnable()
        {
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            if (_hasStarted)
            {
                RegisterWithRunner();
                BindFlow(RaceFlowHub.Flow);
            }
        }

        private void OnDisable()
        {
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            UnbindFlow();
            UnregisterFromRunner();
            ResetSequenceState();
        }

        public void Tick(float dt)
        {
            if (!ReferenceEquals(_boundFlow, RaceFlowHub.Flow))
            {
                BindFlow(RaceFlowHub.Flow);
            }

            float rawUnscaled = Time.unscaledDeltaTime;
            float safeUnscaledDt = rawUnscaled > 0.05f ? 0.05f : (rawUnscaled > 0f ? rawUnscaled : Mathf.Min(dt, 0.05f));
            TickScalePunch(safeUnscaledDt);

            if (_boundFlow == null)
            {
                return;
            }

            RaceState state = _boundFlow.CurrentState;
            GameMode mode = _boundFlow.ActiveGameMode;

            // Poll CurrentLap with dirty check; suppressed in TestMode, on FinalLap, or Finished
            if (state == RaceState.Racing && mode != GameMode.TestMode)
            {
                int currentLap = _boundFlow.CurrentLap;
                if (_lastLap < 0)
                {
                    _lastLap = currentLap;
                }
                else if (currentLap != _lastLap)
                {
                    bool advanced = currentLap > _lastLap;
                    _lastLap = currentLap;

                    if (advanced && !_isFinalLap && currentLap < _boundFlow.TotalLaps)
                    {
                        if (AudioManager.Instance != null)
                        {
                            AudioManager.Instance.PlayRaceSfx(AudioManager.RaceSfxType.LapComplete);
                        }
                    }
                }
            }
        }

        private void TickScalePunch(float unscaledDt)
        {
            if (_punchTimer <= 0f || _countdownText == null)
            {
                return;
            }

            _punchTimer = Mathf.Max(0f, _punchTimer - unscaledDt);
            float t = _punchDuration > 0.001f ? (_punchTimer / _punchDuration) : 0f;
            float eased = t * t;
            float scale = Mathf.Lerp(1.0f, PunchStartScale, eased);
            _countdownText.rectTransform.localScale = new Vector3(scale, scale, 1f);

            if (_punchTimer <= 0f)
            {
                _countdownText.rectTransform.localScale = Vector3.one;
            }
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void HandleCountdownTick(int secondsRemaining)
        {
            if (_boundFlow != null &&
                (_boundFlow.CurrentState == RaceState.Home || _boundFlow.CurrentState == RaceState.Finished))
            {
                return;
            }

            if (secondsRemaining == _lastPlayedCountdownTick)
            {
                return;
            }

            _lastPlayedCountdownTick = secondsRemaining;

            if (secondsRemaining > 0)
            {
                if (AudioManager.Instance != null)
                {
                    AudioManager.Instance.PlayRaceSfx(AudioManager.RaceSfxType.CountdownTick);
                }
                StartScalePunch(TickPunchDuration);
            }
            else
            {
                if (AudioManager.Instance != null)
                {
                    AudioManager.Instance.PlayRaceSfx(AudioManager.RaceSfxType.CountdownGo);
                }
                StartScalePunch(GoPunchDuration);
            }
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            if (newState == RaceState.Home || newState == RaceState.Countdown)
            {
                ResetSequenceState();
            }
        }

        private void HandleFinalLapStarted()
        {
            if (_boundFlow != null && _boundFlow.ActiveGameMode == GameMode.TestMode)
            {
                return;
            }

            if (_isFinalLap)
            {
                return;
            }

            _isFinalLap = true;
            if (_boundFlow != null)
            {
                _lastLap = _boundFlow.CurrentLap;
            }

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayRaceSfx(AudioManager.RaceSfxType.FinalLapStinger);
            }
        }

        private void HandleRaceFinished(RaceResultSummary summary)
        {
            if (summary.ActiveGameMode == GameMode.TestMode || _victoryPlayed)
            {
                return;
            }

            _victoryPlayed = true;
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayRaceSfx(AudioManager.RaceSfxType.VictoryFanfare);
            }
        }

        private void StartScalePunch(float duration)
        {
            _punchDuration = Mathf.Max(0.05f, duration);
            _punchTimer = _punchDuration;
            if (_countdownText != null)
            {
                _countdownText.rectTransform.localScale = new Vector3(PunchStartScale, PunchStartScale, 1f);
            }
        }

        private void ResetSequenceState()
        {
            _lastPlayedCountdownTick = int.MinValue;
            _lastLap = -1;
            _isFinalLap = false;
            _victoryPlayed = false;
            _punchTimer = 0f;
            ResetCountdownVisualScale();
        }

        private void ResetCountdownVisualScale()
        {
            if (_countdownText != null)
            {
                _countdownText.rectTransform.localScale = Vector3.one;
            }
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_boundFlow, flow)) return;

            UnbindFlow();
            _boundFlow = flow;
            if (_boundFlow == null) return;

            _boundFlow.OnCountdownTick += HandleCountdownTick;
            _boundFlow.OnRaceStateChanged += HandleRaceStateChanged;
            _boundFlow.OnFinalLapStarted += HandleFinalLapStarted;
            _boundFlow.OnRaceFinished += HandleRaceFinished;

            ResetSequenceState();
            if (_boundFlow.CurrentState == RaceState.Racing)
            {
                _lastLap = _boundFlow.CurrentLap;
            }
        }

        private void UnbindFlow()
        {
            if (_boundFlow == null) return;

            _boundFlow.OnCountdownTick -= HandleCountdownTick;
            _boundFlow.OnRaceStateChanged -= HandleRaceStateChanged;
            _boundFlow.OnFinalLapStarted -= HandleFinalLapStarted;
            _boundFlow.OnRaceFinished -= HandleRaceFinished;
            _boundFlow = null;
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
