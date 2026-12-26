using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Presentation.VFX
{
    /// <summary>
    /// Lightweight zero-GC UI radial speed-lines overlay on <c>Canvas_GameFeel</c>.
    /// Smoothly fades from 0 to 0.28 during boost / high speed and drops cleanly to 0
    /// on wipeout, pause, finish, countdown, or home. Driven via <see cref="SimulationRunner"/>.
    /// </summary>
    public sealed class BoostSpeedLinesOverlay : MonoBehaviour, ITickable
    {
        private const float AlphaEpsilon = 0.002f;

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private Image _speedLinesImage;
        [SerializeField] private ScootyMotor _playerMotor;

        [Header("Intensity & Fade Tuning")]
        [Range(0f, 0.5f)]
        [SerializeField] private float _boostMaxAlpha = 0.28f;
        [Range(0f, 0.4f)]
        [SerializeField] private float _highSpeedMaxAlpha = 0.14f;
        [Range(0.3f, 0.98f)]
        [SerializeField] private float _highSpeedStartNorm = 0.72f;
        [SerializeField] private float _fadeInSpeed = 10f;
        [SerializeField] private float _fadeOutSpeed = 15f;
        [SerializeField] private Color _tintColor = new Color(0.75f, 0.96f, 1.0f, 1f);

        private IRaceFlowState _boundFlow;
        private IRacerFeedbackEvents _boundFeedback;
        private RaceState _currentState = RaceState.Home;
        private bool _isRegistered;
        private float _currentAlpha;
        private float _lastAppliedAlpha = -1f;

        public void BindPlayerMotor(ScootyMotor playerMotor)
        {
            _playerMotor = playerMotor;
            ApplyAlphaImmediate(0f);
        }

        private void Awake()
        {
            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            }
            if (_speedLinesImage == null)
            {
                _speedLinesImage = GetComponent<Image>();
            }
            if (_speedLinesImage != null)
            {
                _speedLinesImage.raycastTarget = false;
            }
            if (_playerMotor == null)
            {
                LocalScootyInput localInput = FindFirstObjectByType<LocalScootyInput>();
                if (localInput != null)
                {
                    _playerMotor = localInput.GetComponent<ScootyMotor>();
                }
            }

            ApplyAlphaImmediate(0f);
        }

        private void OnEnable()
        {
            if (_speedLinesImage != null)
            {
                _speedLinesImage.raycastTarget = false;
            }

            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered += HandleFeedbackRegistered;
            BindFlow(RaceFlowHub.Flow);
            BindFeedback(RaceFlowHub.PlayerFeedback);
            RegisterWithRunner();
            ApplyAlphaImmediate(0f);
        }

        private void OnDisable()
        {
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered -= HandleFeedbackRegistered;
            UnbindFlow();
            UnbindFeedback();
            UnregisterFromRunner();
            ApplyAlphaImmediate(0f);
        }

        public void Tick(float dt)
        {
            if (dt <= 0f || _speedLinesImage == null)
            {
                return;
            }

            if (_boundFlow == null && RaceFlowHub.Flow != null)
            {
                BindFlow(RaceFlowHub.Flow);
            }
            if (_boundFeedback == null && RaceFlowHub.PlayerFeedback != null)
            {
                BindFeedback(RaceFlowHub.PlayerFeedback);
            }

            bool isWipeout = _playerMotor != null && _playerMotor.Telemetry.LifeState == ScootyLifeState.Wipeout;
            bool allowActive = _currentState == RaceState.Racing && _boundFeedback != null && !isWipeout;

            float targetAlpha = 0f;
            if (allowActive)
            {
                if (_boundFeedback.IsBoosting)
                {
                    targetAlpha = _boostMaxAlpha;
                }
                else
                {
                    float speedNorm = Mathf.Clamp01(_boundFeedback.SpeedNormalized);
                    if (speedNorm > _highSpeedStartNorm)
                    {
                        float t = Mathf.InverseLerp(_highSpeedStartNorm, 1f, speedNorm);
                        targetAlpha = _highSpeedMaxAlpha * t;
                    }
                }
            }

            float safeDt = dt > 0.05f ? 0.05f : dt;
            float speed = targetAlpha > _currentAlpha ? _fadeInSpeed : _fadeOutSpeed;
            float blend = 1f - Mathf.Exp(-speed * safeDt);
            _currentAlpha = Mathf.Lerp(_currentAlpha, targetAlpha, blend);
            if (_currentAlpha < AlphaEpsilon && targetAlpha == 0f)
            {
                _currentAlpha = 0f;
            }

            if (Mathf.Abs(_currentAlpha - _lastAppliedAlpha) > 0.0015f || (_currentAlpha == 0f && _lastAppliedAlpha > 0f))
            {
                ApplyAlpha(_currentAlpha);
            }
        }

        private void ApplyAlphaImmediate(float alpha)
        {
            _currentAlpha = Mathf.Clamp01(alpha);
            ApplyAlpha(_currentAlpha);
        }

        private void ApplyAlpha(float alpha)
        {
            _lastAppliedAlpha = alpha;
            if (_speedLinesImage == null) return;

            Color c = _tintColor;
            c.a = alpha;
            _speedLinesImage.color = c;

            bool shouldEnable = alpha > AlphaEpsilon;
            if (_speedLinesImage.enabled != shouldEnable)
            {
                _speedLinesImage.enabled = shouldEnable;
            }
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void HandleFeedbackRegistered(IRacerFeedbackEvents feedback)
        {
            BindFeedback(feedback);
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            _currentState = newState;
            if (newState != RaceState.Racing)
            {
                ApplyAlphaImmediate(0f);
            }
        }

        private void HandleRespawnTriggered()
        {
            ApplyAlphaImmediate(0f);
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_boundFlow, flow)) return;
            UnbindFlow();

            _boundFlow = flow;
            if (_boundFlow != null)
            {
                _boundFlow.OnRaceStateChanged += HandleRaceStateChanged;
                _currentState = _boundFlow.CurrentState;
            }
        }

        private void UnbindFlow()
        {
            if (_boundFlow == null) return;
            _boundFlow.OnRaceStateChanged -= HandleRaceStateChanged;
            _boundFlow = null;
        }

        private void BindFeedback(IRacerFeedbackEvents feedback)
        {
            if (ReferenceEquals(_boundFeedback, feedback)) return;
            UnbindFeedback();

            _boundFeedback = feedback;
            if (_boundFeedback != null)
            {
                _boundFeedback.OnRespawnTriggered += HandleRespawnTriggered;
                if (_playerMotor == null && _boundFeedback is RacerFeedbackBridge bridge)
                {
                    _playerMotor = bridge.PlayerMotor;
                }
            }
        }

        private void UnbindFeedback()
        {
            if (_boundFeedback == null) return;
            _boundFeedback.OnRespawnTriggered -= HandleRespawnTriggered;
            _boundFeedback = null;
        }

        private void RegisterWithRunner()
        {
            if (_isRegistered || _simulationRunner == null) return;
            _simulationRunner.Register(this);
            _isRegistered = true;
        }

        private void UnregisterFromRunner()
        {
            if (!_isRegistered || _simulationRunner == null) return;
            _simulationRunner.Unregister(this);
            _isRegistered = false;
        }
    }
}
