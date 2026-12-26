using KalyanRush.Core;
using KalyanRush.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Live runtime applier for <see cref="GameSettingsManager"/>.
    /// Zero per-frame GC allocations, runs on <see cref="SimulationRunner"/> ITickable.
    /// Handles Audio (logarithmic dB), Camera presets + [C] cycling, Sky Lighting (HDRI),
    /// Motion Blur Volume, zero-GC 0.5s FPS overlay, and Touch HUD Size/Opacity/Left-Handed mirroring.
    /// </summary>
    public sealed class GameSettingsApplier : MonoBehaviour, ITickable
    {
        private const float FpsSampleInterval = 0.5f;

        [Header("Core References")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private ScootyView _playerScootyView;
        [SerializeField] private LocalScootyInput _localInput;
        [SerializeField] private GameFeelController _gameFeelController;

        [Header("Audio")]
        [SerializeField] private AudioMixer _audioMixer;
        [SerializeField] private string _musicVolumeParam = "MusicVolume";
        [SerializeField] private string _effectsVolumeParam = "EffectsVolume";
        [SerializeField] private AudioSource _musicSource;
        [SerializeField] private AudioSource[] _effectsSources;

        [Header("Graphics")]
        [SerializeField] private Behaviour _motionBlurVolume;
        [SerializeField] private TMP_Text _fpsOverlayText;
        [SerializeField] private GameObject _fpsOverlayRoot;

        [Header("Touch Controls Layout")]
        [SerializeField] private CanvasGroup _touchControlsCanvasGroup;
        [SerializeField] private RectTransform _touchSteerCluster;
        [SerializeField] private RectTransform _touchForwardCluster;
        [SerializeField] private RectTransform _touchBackDriftCluster;

        private bool _isRegistered;
        private bool _cachedDefaultLighting;
        private AmbientMode _defaultAmbientMode;
        private Color _defaultAmbientSkyColor;
        private float _defaultReflectionIntensity;

        private bool _cachedTouchAnchors;
        private Vector2 _defaultSteerAnchorMin, _defaultSteerAnchorMax, _defaultSteerPos;
        private Vector2 _defaultFwdAnchorMin, _defaultFwdAnchorMax, _defaultFwdPos;
        private Vector2 _defaultBackAnchorMin, _defaultBackAnchorMax, _defaultBackPos;

        private float _fpsTimer;
        private int _fpsFrames;
        private int _lastDisplayedFps = -1;
        private bool _wasCamKeyHeld;
        private bool _wasMuteKeyHeld;

        private void Awake()
        {
            if (_gameFeelController == null)
            {
                _gameFeelController = FindFirstObjectByType<GameFeelController>();
            }
            GameSettingsManager.EnsureInitialized();
            CacheDefaults();
        }

        private void OnEnable()
        {
            GameSettingsManager.OnAudioSettingsChanged += ApplyAudio;
            GameSettingsManager.OnCameraPresetChanged += ApplyCamera;
            GameSettingsManager.OnGraphicsSettingsChanged += ApplyGraphics;
            GameSettingsManager.OnShowFrameRateChanged += ApplyFpsVisibility;
            GameSettingsManager.OnTouchLayoutChanged += ApplyTouchControls;

            ApplyAll();
            RegisterWithRunner();
        }

        private void OnDisable()
        {
            GameSettingsManager.OnAudioSettingsChanged -= ApplyAudio;
            GameSettingsManager.OnCameraPresetChanged -= ApplyCamera;
            GameSettingsManager.OnGraphicsSettingsChanged -= ApplyGraphics;
            GameSettingsManager.OnShowFrameRateChanged -= ApplyFpsVisibility;
            GameSettingsManager.OnTouchLayoutChanged -= ApplyTouchControls;

            UnregisterFromRunner();
        }

        public void Tick(float dt)
        {
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                // [C] cycles camera preset cleanly during race and stays synced with saved setting
                bool cHeld = kb.cKey.isPressed;
                if (cHeld && !_wasCamKeyHeld)
                {
                    if (RaceCameraDirector.Instance == null || RaceCameraDirector.Instance.IsGameplayFollowActive)
                    {
                        GameSettingsManager.CycleCameraPreset();
                    }
                }
                _wasCamKeyHeld = cHeld;

                // [M] toggles quick mute (synced with Image 2 keyboard bindings)
                bool mHeld = kb.mKey.isPressed;
                if (mHeld && !_wasMuteKeyHeld)
                {
                    GameSettingsManager.ToggleMute();
                }
                _wasMuteKeyHeld = mHeld;
            }

            // Zero-GC FPS readout updated every 0.5s
            if (GameSettingsManager.ShowFrameRate && _fpsOverlayText != null)
            {
                _fpsFrames++;
                _fpsTimer += Time.unscaledDeltaTime;
                if (_fpsTimer >= FpsSampleInterval)
                {
                    int fps = Mathf.RoundToInt(_fpsFrames / Mathf.Max(0.001f, _fpsTimer));
                    _fpsFrames = 0;
                    _fpsTimer = 0f;
                    if (fps != _lastDisplayedFps)
                    {
                        _lastDisplayedFps = fps;
                        _fpsOverlayText.SetText("{0} FPS", fps);
                    }
                }
            }
        }

        public void ApplyAll()
        {
            CacheDefaults();
            ApplyAudio();
            ApplyCamera(GameSettingsManager.CameraPreset);
            ApplyGraphics();
            ApplyFpsVisibility(GameSettingsManager.ShowFrameRate);
            ApplyTouchControls();
        }

        public void BindPlayerTargets(ScootyView playerView, LocalScootyInput localInput)
        {
            _playerScootyView = playerView;
            _localInput = localInput;
            ApplyCamera(GameSettingsManager.CameraPreset);
            if (_localInput != null)
            {
                _localInput.SetAutoAccelerate(GameSettingsManager.TouchDriving == TouchDrivingMode.AutoGas);
            }
        }

        private void CacheDefaults()
        {
            if (!_cachedDefaultLighting)
            {
                _defaultAmbientMode = RenderSettings.ambientMode;
                _defaultAmbientSkyColor = RenderSettings.ambientSkyColor;
                _defaultReflectionIntensity = RenderSettings.reflectionIntensity;
                _cachedDefaultLighting = true;
            }

            if (!_cachedTouchAnchors && _touchSteerCluster != null)
            {
                _defaultSteerAnchorMin = _touchSteerCluster.anchorMin;
                _defaultSteerAnchorMax = _touchSteerCluster.anchorMax;
                _defaultSteerPos = _touchSteerCluster.anchoredPosition;

                if (_touchForwardCluster != null)
                {
                    _defaultFwdAnchorMin = _touchForwardCluster.anchorMin;
                    _defaultFwdAnchorMax = _touchForwardCluster.anchorMax;
                    _defaultFwdPos = _touchForwardCluster.anchoredPosition;
                }
                if (_touchBackDriftCluster != null)
                {
                    _defaultBackAnchorMin = _touchBackDriftCluster.anchorMin;
                    _defaultBackAnchorMax = _touchBackDriftCluster.anchorMax;
                    _defaultBackPos = _touchBackDriftCluster.anchoredPosition;
                }
                _cachedTouchAnchors = true;
            }
        }

        private void ApplyAudio()
        {
            bool muted = GameSettingsManager.IsMuted;
            int musicPct = muted ? 0 : GameSettingsManager.MusicVolumePct;
            int effectsPct = muted ? 0 : GameSettingsManager.EffectsVolumePct;

            float musicDb = GameSettingsManager.VolumePctToDecibels(musicPct);
            float effectsDb = GameSettingsManager.VolumePctToDecibels(effectsPct);

            if (_audioMixer != null)
            {
                _audioMixer.SetFloat(_musicVolumeParam, musicDb);
                _audioMixer.SetFloat(_effectsVolumeParam, effectsDb);
                AudioListener.volume = muted ? 0f : 1f;
            }
            else
            {
                // Master AudioListener fallback ensures observable volume changes even with zero AudioMixer assets.
                AudioListener.volume = muted ? 0f : Mathf.Max(musicPct, effectsPct) / 100f;
            }

            if (_musicSource != null)
            {
                _musicSource.volume = musicPct / 100f;
            }

            if (_effectsSources != null)
            {
                float sfxLin = effectsPct / 100f;
                for (int i = 0; i < _effectsSources.Length; i++)
                {
                    if (_effectsSources[i] != null)
                    {
                        _effectsSources[i].volume = sfxLin;
                    }
                }
            }
        }

        private void ApplyCamera(CameraViewPreset preset)
        {
            if (_playerScootyView != null)
            {
                _playerScootyView.ApplyCameraPreset(preset);
                if (_gameFeelController == null)
                {
                    _gameFeelController = FindFirstObjectByType<GameFeelController>();
                }
                _gameFeelController?.SetBaseFov(_playerScootyView.BaseFov);
            }
        }

        private void ApplyGraphics()
        {
            bool hdri = GameSettingsManager.SkyLightingHdri;
            if (hdri)
            {
                RenderSettings.ambientMode = _defaultAmbientMode;
                RenderSettings.ambientSkyColor = _defaultAmbientSkyColor;
                RenderSettings.reflectionIntensity = _defaultReflectionIntensity;
            }
            else
            {
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientSkyColor = new Color(0.55f, 0.56f, 0.58f, 1f);
                RenderSettings.reflectionIntensity = 0.08f;
            }

            if (_motionBlurVolume != null)
            {
                _motionBlurVolume.enabled = GameSettingsManager.MotionBlur;
            }
        }

        private void ApplyFpsVisibility(bool show)
        {
            if (_fpsOverlayRoot != null)
            {
                _fpsOverlayRoot.SetActive(show);
            }
            else if (_fpsOverlayText != null)
            {
                _fpsOverlayText.gameObject.SetActive(show);
            }

            if (show)
            {
                _fpsTimer = 0f;
                _fpsFrames = 0;
                _lastDisplayedFps = -1;
            }
        }

        private void ApplyTouchControls()
        {
            float scale = GameSettingsManager.TouchScaleFactor;
            float alpha = GameSettingsManager.TouchOpacityAlpha;
            bool leftHanded = GameSettingsManager.TouchLeftHanded;

            if (_touchControlsCanvasGroup != null)
            {
                _touchControlsCanvasGroup.alpha = alpha;
            }

            if (_touchSteerCluster != null)
            {
                _touchSteerCluster.localScale = new Vector3(scale, scale, 1f);
                if (_cachedTouchAnchors)
                {
                    ApplyMirrorX(_touchSteerCluster, _defaultSteerAnchorMin, _defaultSteerAnchorMax, _defaultSteerPos, leftHanded);
                }
            }

            if (_touchForwardCluster != null)
            {
                _touchForwardCluster.localScale = new Vector3(scale, scale, 1f);
                if (_cachedTouchAnchors)
                {
                    ApplyMirrorX(_touchForwardCluster, _defaultFwdAnchorMin, _defaultFwdAnchorMax, _defaultFwdPos, leftHanded);
                }
                // Hide manual Forward pedal during Auto-gas
                _touchForwardCluster.gameObject.SetActive(GameSettingsManager.TouchDriving != TouchDrivingMode.AutoGas);
            }

            if (_touchBackDriftCluster != null)
            {
                _touchBackDriftCluster.localScale = new Vector3(scale, scale, 1f);
                if (_cachedTouchAnchors)
                {
                    ApplyMirrorX(_touchBackDriftCluster, _defaultBackAnchorMin, _defaultBackAnchorMax, _defaultBackPos, leftHanded);
                }
            }

            if (_localInput != null)
            {
                _localInput.SetAutoAccelerate(GameSettingsManager.TouchDriving == TouchDrivingMode.AutoGas);
            }
        }

        private static void ApplyMirrorX(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, bool mirror)
        {
            if (!mirror)
            {
                rt.anchorMin = anchorMin;
                rt.anchorMax = anchorMax;
                rt.anchoredPosition = anchoredPos;
                return;
            }

            rt.anchorMin = new Vector2(1f - anchorMax.x, anchorMin.y);
            rt.anchorMax = new Vector2(1f - anchorMin.x, anchorMax.y);
            rt.anchoredPosition = new Vector2(-anchoredPos.x, anchoredPos.y);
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
