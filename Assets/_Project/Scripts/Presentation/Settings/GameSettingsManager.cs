using System;
using UnityEngine;

namespace KalyanRush.Presentation
{
    public enum CameraViewPreset : byte
    {
        Low = 0,
        Normal = 1,
        High = 2,
        Roof = 3
    }

    public enum SettingsControlsTab : byte
    {
        Keyboard = 0,
        Touch = 1
    }

    public enum TouchDrivingMode : byte
    {
        ArrowsPlusGas = 0,
        AutoGas = 1,
        Tilt = 2
    }

    public enum TouchControlSize : byte
    {
        Small = 0,
        Medium = 1,
        Large = 2
    }

    /// <summary>
    /// Single persistent settings store (PlayerPrefs-backed) firing live zero-GC C# events.
    /// Deliberately excludes Guide, Guide Language, and Controller/Gamepad options.
    /// </summary>
    public static class GameSettingsManager
    {
        private const string PrefPrefix = "KSR_Settings_";
        private const string KeyMusicPct = PrefPrefix + "MusicPct";
        private const string KeyEffectsPct = PrefPrefix + "EffectsPct";
        private const string KeyCameraPreset = PrefPrefix + "CameraPreset";
        private const string KeySkyHdri = PrefPrefix + "SkyHdri";
        private const string KeyMotionBlur = PrefPrefix + "MotionBlur";
        private const string KeyShowFps = PrefPrefix + "ShowFps";
        private const string KeyControlsTab = PrefPrefix + "ControlsTab";
        private const string KeyTouchDriving = PrefPrefix + "TouchDriving";
        private const string KeyTouchSize = PrefPrefix + "TouchSize";
        private const string KeyTouchOpacityPct = PrefPrefix + "TouchOpacityPct";
        private const string KeyTouchLeftHanded = PrefPrefix + "TouchLeftHanded";

        private static bool _initialized;

        private static int _musicVolumePct = 80;
        private static int _effectsVolumePct = 80;
        private static CameraViewPreset _cameraPreset = CameraViewPreset.High;
        private static bool _skyLightingHdri = true;
        private static bool _motionBlur = true;
        private static bool _showFrameRate;
        private static SettingsControlsTab _controlsTab = SettingsControlsTab.Touch;
        private static TouchDrivingMode _touchDrivingMode = TouchDrivingMode.ArrowsPlusGas;
        private static TouchControlSize _touchControlSize = TouchControlSize.Medium;
        private static int _touchOpacityPct = 40;
        private static bool _touchLeftHanded;
        private static bool _isMuted;

        public static event Action OnSettingsChanged;
        public static event Action<CameraViewPreset> OnCameraPresetChanged;
        public static event Action<bool> OnShowFrameRateChanged;
        public static event Action OnTouchLayoutChanged;
        public static event Action OnAudioSettingsChanged;
        public static event Action OnGraphicsSettingsChanged;

        public static int MusicVolumePct => EnsureLoaded(_musicVolumePct);
        public static int EffectsVolumePct => EnsureLoaded(_effectsVolumePct);
        public static CameraViewPreset CameraPreset => EnsureLoaded(_cameraPreset);
        public static bool SkyLightingHdri => EnsureLoaded(_skyLightingHdri);
        public static bool MotionBlur => EnsureLoaded(_motionBlur);
        public static bool ShowFrameRate => EnsureLoaded(_showFrameRate);
        public static SettingsControlsTab ControlsTab => EnsureLoaded(_controlsTab);
        public static TouchDrivingMode TouchDriving => EnsureLoaded(_touchDrivingMode);
        public static TouchControlSize TouchSize => EnsureLoaded(_touchControlSize);
        public static int TouchOpacityPct => EnsureLoaded(_touchOpacityPct);
        public static bool TouchLeftHanded => EnsureLoaded(_touchLeftHanded);
        public static bool IsMuted => _isMuted;

        public static float TouchScaleFactor
        {
            get
            {
                EnsureInitialized();
                switch (_touchControlSize)
                {
                    case TouchControlSize.Small: return 0.80f;
                    case TouchControlSize.Large: return 1.20f;
                    default: return 1.00f;
                }
            }
        }

        public static float TouchOpacityAlpha
        {
            get
            {
                EnsureInitialized();
                return Mathf.Clamp(_touchOpacityPct / 100f, 0.25f, 0.80f);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticEvents()
        {
            _initialized = false;
            _isMuted = false;
            OnSettingsChanged = null;
            OnCameraPresetChanged = null;
            OnShowFrameRateChanged = null;
            OnTouchLayoutChanged = null;
            OnAudioSettingsChanged = null;
            OnGraphicsSettingsChanged = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;
            LoadFromPlayerPrefs();
        }

        private static T EnsureLoaded<T>(T value)
        {
            if (!_initialized)
            {
                EnsureInitialized();
            }
            return value;
        }

        public static void LoadFromPlayerPrefs()
        {
            _musicVolumePct = ClampStep10(PlayerPrefs.GetInt(KeyMusicPct, 80));
            _effectsVolumePct = ClampStep10(PlayerPrefs.GetInt(KeyEffectsPct, 80));
            _cameraPreset = (CameraViewPreset)Mathf.Clamp(PlayerPrefs.GetInt(KeyCameraPreset, (int)CameraViewPreset.High), 0, 3);
            _skyLightingHdri = PlayerPrefs.GetInt(KeySkyHdri, 1) != 0;
            _motionBlur = PlayerPrefs.GetInt(KeyMotionBlur, 1) != 0;
            _showFrameRate = PlayerPrefs.GetInt(KeyShowFps, 0) != 0;
            _controlsTab = (SettingsControlsTab)Mathf.Clamp(PlayerPrefs.GetInt(KeyControlsTab, (int)SettingsControlsTab.Touch), 0, 1);
            _touchDrivingMode = (TouchDrivingMode)Mathf.Clamp(PlayerPrefs.GetInt(KeyTouchDriving, (int)TouchDrivingMode.ArrowsPlusGas), 0, 2);
            _touchControlSize = (TouchControlSize)Mathf.Clamp(PlayerPrefs.GetInt(KeyTouchSize, (int)TouchControlSize.Medium), 0, 2);
            _touchOpacityPct = ClampOpacityPreset(PlayerPrefs.GetInt(KeyTouchOpacityPct, 40));
            _touchLeftHanded = PlayerPrefs.GetInt(KeyTouchLeftHanded, 0) != 0;
            _initialized = true;
        }

        public static void SaveToPlayerPrefs()
        {
            EnsureInitialized();
            PlayerPrefs.SetInt(KeyMusicPct, _musicVolumePct);
            PlayerPrefs.SetInt(KeyEffectsPct, _effectsVolumePct);
            PlayerPrefs.SetInt(KeyCameraPreset, (int)_cameraPreset);
            PlayerPrefs.SetInt(KeySkyHdri, _skyLightingHdri ? 1 : 0);
            PlayerPrefs.SetInt(KeyMotionBlur, _motionBlur ? 1 : 0);
            PlayerPrefs.SetInt(KeyShowFps, _showFrameRate ? 1 : 0);
            PlayerPrefs.SetInt(KeyControlsTab, (int)_controlsTab);
            PlayerPrefs.SetInt(KeyTouchDriving, (int)_touchDrivingMode);
            PlayerPrefs.SetInt(KeyTouchSize, (int)_touchControlSize);
            PlayerPrefs.SetInt(KeyTouchOpacityPct, _touchOpacityPct);
            PlayerPrefs.SetInt(KeyTouchLeftHanded, _touchLeftHanded ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static void SetMusicVolumePct(int pct)
        {
            EnsureInitialized();
            int clamped = ClampStep10(pct);
            if (_musicVolumePct == clamped) return;
            _musicVolumePct = clamped;
            if (clamped > 0) _isMuted = false;
            OnAudioSettingsChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        public static void SetEffectsVolumePct(int pct)
        {
            EnsureInitialized();
            int clamped = ClampStep10(pct);
            if (_effectsVolumePct == clamped) return;
            _effectsVolumePct = clamped;
            if (clamped > 0) _isMuted = false;
            OnAudioSettingsChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        public static void ToggleMute()
        {
            EnsureInitialized();
            _isMuted = !_isMuted;
            OnAudioSettingsChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        public static void SetCameraPreset(CameraViewPreset preset)
        {
            EnsureInitialized();
            if (_cameraPreset == preset) return;
            _cameraPreset = preset;
            OnCameraPresetChanged?.Invoke(_cameraPreset);
            OnSettingsChanged?.Invoke();
        }

        public static CameraViewPreset CycleCameraPreset()
        {
            EnsureInitialized();
            CameraViewPreset next = (CameraViewPreset)(((int)_cameraPreset + 1) % 4);
            SetCameraPreset(next);
            SaveToPlayerPrefs();
            return next;
        }

        public static void SetSkyLightingHdri(bool enabled)
        {
            EnsureInitialized();
            if (_skyLightingHdri == enabled) return;
            _skyLightingHdri = enabled;
            OnGraphicsSettingsChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        public static void SetMotionBlur(bool enabled)
        {
            EnsureInitialized();
            if (_motionBlur == enabled) return;
            _motionBlur = enabled;
            OnGraphicsSettingsChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        public static void SetShowFrameRate(bool enabled)
        {
            EnsureInitialized();
            if (_showFrameRate == enabled) return;
            _showFrameRate = enabled;
            OnShowFrameRateChanged?.Invoke(_showFrameRate);
            OnGraphicsSettingsChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        public static void SetControlsTab(SettingsControlsTab tab)
        {
            EnsureInitialized();
            if (_controlsTab == tab) return;
            _controlsTab = tab;
            OnSettingsChanged?.Invoke();
        }

        public static void SetTouchDrivingMode(TouchDrivingMode mode)
        {
            EnsureInitialized();
            if (_touchDrivingMode == mode) return;
            _touchDrivingMode = mode;
            OnTouchLayoutChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        public static void SetTouchControlSize(TouchControlSize size)
        {
            EnsureInitialized();
            if (_touchControlSize == size) return;
            _touchControlSize = size;
            OnTouchLayoutChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        public static void SetTouchOpacityPct(int pct)
        {
            EnsureInitialized();
            int clamped = ClampOpacityPreset(pct);
            if (_touchOpacityPct == clamped) return;
            _touchOpacityPct = clamped;
            OnTouchLayoutChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        public static void SetTouchLeftHanded(bool leftHanded)
        {
            EnsureInitialized();
            if (_touchLeftHanded == leftHanded) return;
            _touchLeftHanded = leftHanded;
            OnTouchLayoutChanged?.Invoke();
            OnSettingsChanged?.Invoke();
        }

        /// <summary>
        /// Converts a 0..100 volume percentage to proper logarithmic decibels (0% = -80 dB mute).
        /// </summary>
        public static float VolumePctToDecibels(int pct)
        {
            float linear = Mathf.Clamp01(pct / 100f);
            if (linear <= 0.0001f) return -80f;
            return Mathf.Clamp(20f * Mathf.Log10(linear), -80f, 0f);
        }

        public static string GetTouchDrivingHint()
        {
            EnsureInitialized();
            string steerSide = _touchLeftHanded ? "right" : "left";
            string pedalSide = _touchLeftHanded ? "left" : "right";

            switch (_touchDrivingMode)
            {
                case TouchDrivingMode.AutoGas:
                    return $"Auto-gas active. Steer on the {steerSide}; BRAKE/DRIFT on the {pedalSide}.";
                case TouchDrivingMode.Tilt:
                    return $"Tilt device to steer (safe fallback if unsupported). Pedals on the {pedalSide}.";
                default:
                    return $"◄ ► steer on the {steerSide}. GAS and BRAKE on the {pedalSide}.";
            }
        }

        private static int ClampStep10(int pct)
        {
            return Mathf.Clamp(Mathf.RoundToInt(pct / 10f) * 10, 0, 100);
        }

        private static int ClampOpacityPreset(int pct)
        {
            if (pct <= 32) return 25;
            if (pct <= 50) return 40;
            if (pct <= 70) return 60;
            return 80;
        }
    }
}
