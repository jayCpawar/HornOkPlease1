using System;
using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using UnityEngine;
using UnityEngine.InputSystem;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Browser-to-Unity bridge receiving JS SendMessage notifications from the WebGL template.
    /// Enforces strictly mobile-only touch HUD visibility and landscape pause gating.
    /// Attach to a root GameObject named "WebBridge".
    /// </summary>
    public sealed class WebBridge : MonoBehaviour
    {
        [Header("Scene Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private LocalScootyInput _localInput;
        [SerializeField] private GameObject _touchHudRoot;

        [Header("Behavior")]
        [SerializeField] private bool _hideTouchHudOnDesktop = true;

        private bool _isPortraitPaused;
        private bool _isMobileDeviceTier;
        private float _savedTimeScale = 1f;
        private float _savedAudioVolume = 1f;
        private IRaceFlowState _boundFlow;

        public bool IsPortraitPaused => _isPortraitPaused;

        public void Configure(
            SimulationRunner runner,
            LocalScootyInput localInput,
            GameObject touchHudRoot)
        {
            _simulationRunner = runner;
            _localInput = localInput;
            _touchHudRoot = touchHudRoot;
        }

        public void BindLocalInput(LocalScootyInput localInput)
        {
            if (_localInput == localInput)
            {
                return;
            }

            if (_localInput != null)
            {
                _localInput.OnInputModeChanged -= HandleInputModeChanged;
            }

            _localInput = localInput;

            if (_localInput != null)
            {
                if (isActiveAndEnabled)
                {
                    _localInput.OnInputModeChanged += HandleInputModeChanged;
                }
                _localInput.ApplyDeviceTier(_isMobileDeviceTier);
            }

            ApplyTouchHudVisibility();
        }

        private void Awake()
        {
            _isMobileDeviceTier = Application.isMobilePlatform || Touchscreen.current != null;
            ApplyTouchHudVisibility();
        }

        private void OnEnable()
        {
            if (_localInput != null)
            {
                _localInput.OnInputModeChanged -= HandleInputModeChanged;
                _localInput.OnInputModeChanged += HandleInputModeChanged;
            }

            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            BindFlow(RaceFlowHub.Flow);

            ApplyTouchHudVisibility();
        }

        private void OnDisable()
        {
            if (_localInput != null)
            {
                _localInput.OnInputModeChanged -= HandleInputModeChanged;
            }

            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            BindFlow(null);

            if (_isPortraitPaused)
            {
                ResumeFromPortrait();
            }
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
            ApplyTouchHudVisibility();
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_boundFlow, flow)) return;

            if (_boundFlow != null)
            {
                _boundFlow.OnRaceStateChanged -= HandleRaceStateChanged;
            }

            _boundFlow = flow;

            if (_boundFlow != null)
            {
                _boundFlow.OnRaceStateChanged += HandleRaceStateChanged;
            }
        }

        private void HandleRaceStateChanged(RaceState nextState)
        {
            if (nextState != RaceState.Racing && _localInput != null)
            {
                _localInput.ClearTouchState();
            }

            ApplyTouchHudVisibility();
        }

        /// <summary>
        /// Invoked by browser JS via SendMessage("WebBridge", "OnOrientationChanged", "portrait" | "landscape").
        /// </summary>
        public void OnOrientationChanged(string state)
        {
            if (string.Equals(state, "portrait", StringComparison.OrdinalIgnoreCase))
            {
                PauseForPortrait();
            }
            else if (string.Equals(state, "landscape", StringComparison.OrdinalIgnoreCase))
            {
                ResumeFromPortrait();
            }
        }

        /// <summary>
        /// Invoked by browser JS via SendMessage("WebBridge", "OnDeviceTierDetected", "mobile" | "desktop").
        /// </summary>
        public void OnDeviceTierDetected(string tier)
        {
            _isMobileDeviceTier = string.Equals(tier, "mobile", StringComparison.OrdinalIgnoreCase);

            if (_localInput != null)
            {
                _localInput.ApplyDeviceTier(_isMobileDeviceTier);
            }

            ApplyTouchHudVisibility();
        }

        private void HandleInputModeChanged(InputMode mode)
        {
            // Keep mobile touch HUD visible on mobile/touch browsers even if stray focus/key events arrive;
            // only hide automatically when a physical Gamepad takes over or on non-mobile Desktop.
            if (mode == InputMode.Gamepad)
            {
                if (_touchHudRoot != null && _hideTouchHudOnDesktop)
                {
                    _touchHudRoot.SetActive(false);
                }
            }
            else
            {
                ApplyTouchHudVisibility();
            }
        }

        private void ApplyTouchHudVisibility()
        {
            if (_touchHudRoot == null) return;

            // Strictly show mobile touch controls ONLY during active gameplay (never on Home, Countdown, Pause, or Victory)
            RaceState currentState = _boundFlow != null ? _boundFlow.CurrentState : RaceState.Home;
            bool isGameplayActive = currentState == RaceState.Racing;
            bool allowTouchUi = _isMobileDeviceTier &&
                                (_localInput == null || _localInput.ActiveMode != InputMode.Gamepad);
            bool desired = isGameplayActive && (allowTouchUi || !_hideTouchHudOnDesktop);
            if (_touchHudRoot.activeSelf != desired)
            {
                _touchHudRoot.SetActive(desired);
            }
        }

        private void PauseForPortrait()
        {
            if (_localInput != null)
            {
                _localInput.ClearTouchState();
            }

            if (_isPortraitPaused) return;

            _isPortraitPaused = true;
            _savedTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            _savedAudioVolume = AudioListener.volume;

            if (_simulationRunner != null)
            {
                _simulationRunner.IsPaused = true;
            }

            Time.timeScale = 0f;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
        }

        private void ResumeFromPortrait()
        {
            if (!_isPortraitPaused) return;

            _isPortraitPaused = false;

            if (_simulationRunner != null)
            {
                _simulationRunner.IsPaused = false;
            }

            Time.timeScale = _savedTimeScale > 0f ? _savedTimeScale : 1f;
            if (AudioManager.Instance != null)
            {
                AudioListener.volume = GameSettingsManager.IsMuted ? 0f : 1f;
                AudioListener.pause = !(AudioManager.Instance.IsAudioUnlocked && Application.isFocused);
            }
            else
            {
                AudioListener.volume = _savedAudioVolume;
                AudioListener.pause = false;
            }
        }
    }
}
