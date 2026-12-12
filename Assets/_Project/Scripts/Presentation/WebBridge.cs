using System;
using KalyanRush.Core;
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
            ApplyTouchHudVisibility();
        }

        private void OnDisable()
        {
            if (_localInput != null)
            {
                _localInput.OnInputModeChanged -= HandleInputModeChanged;
            }

            if (_isPortraitPaused)
            {
                ResumeFromPortrait();
            }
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

            bool allowTouchUi = _isMobileDeviceTier &&
                                (_localInput == null || _localInput.ActiveMode != InputMode.Gamepad);
            bool desired = allowTouchUi || !_hideTouchHudOnDesktop;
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
            AudioListener.volume = _savedAudioVolume;
            AudioListener.pause = false;
        }
    }
}
