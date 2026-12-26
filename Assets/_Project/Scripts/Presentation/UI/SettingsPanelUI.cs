using KalyanRush.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Event-driven, zero-GC two-column Settings Panel controller.
    /// Excludes Guide, Guide Language, and Controller tab per specification.
    /// </summary>
    public sealed class SettingsPanelUI : MonoBehaviour
    {
        [Header("Root & Controls")]
        [SerializeField] private GameObject _rootPanel;
        [SerializeField] private Button _doneButton;
        [SerializeField] private Button _creditsToggleButton;
        [SerializeField] private GameObject _creditsDrawer;
        [SerializeField] private TMP_Text _creditsArrowText;

        [Header("Sound — Music")]
        [SerializeField] private Button _musicMinusBtn;
        [SerializeField] private Button _musicPlusBtn;
        [SerializeField] private Button[] _musicBarButtons;
        [SerializeField] private Image[] _musicBarImages;
        [SerializeField] private TMP_Text _musicPctText;

        [Header("Sound — Effects")]
        [SerializeField] private Button _effectsMinusBtn;
        [SerializeField] private Button _effectsPlusBtn;
        [SerializeField] private Button[] _effectsBarButtons;
        [SerializeField] private Image[] _effectsBarImages;
        [SerializeField] private TMP_Text _effectsPctText;

        [Header("Camera Presets (Low / Normal / High / Roof)")]
        [SerializeField] private Button[] _cameraButtons;
        [SerializeField] private Image[] _cameraButtonBgs;
        [SerializeField] private TMP_Text[] _cameraButtonLabels;

        [Header("Graphics Toggles")]
        [SerializeField] private TMP_Text _gpuSubtext;
        [SerializeField] private Button _skyOffBtn, _skyOnBtn;
        [SerializeField] private Image _skyOffBg, _skyOnBg;
        [SerializeField] private Button _blurOffBtn, _blurOnBtn;
        [SerializeField] private Image _blurOffBg, _blurOnBg;
        [SerializeField] private Button _fpsOffBtn, _fpsOnBtn;
        [SerializeField] private Image _fpsOffBg, _fpsOnBg;

        [Header("Controls Tabs (Keyboard | Touch ONLY)")]
        [SerializeField] private Button _tabKeyboardBtn;
        [SerializeField] private Button _tabTouchBtn;
        [SerializeField] private Image _tabKeyboardBg;
        [SerializeField] private Image _tabTouchBg;
        [SerializeField] private GameObject _keyboardTabContent;
        [SerializeField] private GameObject _touchTabContent;

        [Header("Touch Options")]
        [SerializeField] private Button[] _drivingModeButtons;
        [SerializeField] private Image[] _drivingModeBgs;
        [SerializeField] private TMP_Text _drivingHintText;
        [SerializeField] private Button[] _touchSizeButtons;
        [SerializeField] private Image[] _touchSizeBgs;
        [SerializeField] private Button[] _touchOpacityButtons;
        [SerializeField] private Image[] _touchOpacityBgs;
        [SerializeField] private Button _leftHandedOffBtn, _leftHandedOnBtn;
        [SerializeField] private Image _leftHandedOffBg, _leftHandedOnBg;

        [Header("Palette (from UIThemeConfig)")]
        [SerializeField] private Color _activeCyan = new Color32(0x00, 0xE5, 0xFF, 0xFF);
        [SerializeField] private Color _activeOrange = new Color32(0xFF, 0x6B, 0x1A, 0xFF);
        [SerializeField] private Color _activeGold = new Color32(0xF5, 0xB8, 0x2E, 0xFF);
        [SerializeField] private Color _inactiveFill = new Color32(0x1B, 0x1F, 0x26, 0xEE);
        [SerializeField] private Color _inactiveBarFill = new Color32(0x3D, 0x44, 0x50, 0xAA);
        [SerializeField] private Color _activeText = new Color32(0x12, 0x16, 0x1C, 0xFF);
        [SerializeField] private Color _inactiveText = new Color32(0xE6, 0xD5, 0xB8, 0xFF);

        private bool _creditsExpanded;
        private bool _wired;
        private static readonly int[] OpacityValues = { 25, 40, 60, 80 };

        public bool IsOpen => _rootPanel != null ? _rootPanel.activeSelf : gameObject.activeSelf;

        private void Awake()
        {
            WireListeners();
            if (_gpuSubtext != null)
            {
                string gpu = string.IsNullOrEmpty(SystemInfo.graphicsDeviceName) ? "Unknown GPU" : SystemInfo.graphicsDeviceName;
                _gpuSubtext.text = $"Real-sky light and reflections. This device ({gpu}): on to start with.";
            }
            if (_creditsDrawer != null) _creditsDrawer.SetActive(false);
        }

        private void OnEnable()
        {
            GameSettingsManager.EnsureInitialized();
            GameSettingsManager.OnSettingsChanged += RefreshAll;
            RefreshAll();
        }

        private void OnDisable()
        {
            GameSettingsManager.OnSettingsChanged -= RefreshAll;
        }

        public void Open()
        {
            GameSettingsManager.EnsureInitialized();
            if (_rootPanel != null) _rootPanel.SetActive(true);
            else gameObject.SetActive(true);
            RefreshAll();
        }

        public void CloseAndSave()
        {
            GameSettingsManager.SaveToPlayerPrefs();
            if (_rootPanel != null) _rootPanel.SetActive(false);
            else gameObject.SetActive(false);
        }

        public void RefreshAll()
        {
            // Sound
            int mPct = GameSettingsManager.MusicVolumePct;
            int ePct = GameSettingsManager.EffectsVolumePct;
            if (_musicPctText != null) _musicPctText.SetText("{0}%", mPct);
            if (_effectsPctText != null) _effectsPctText.SetText("{0}%", ePct);
            PaintBars(_musicBarImages, mPct / 10);
            PaintBars(_effectsBarImages, ePct / 10);

            // Camera
            int camIdx = (int)GameSettingsManager.CameraPreset;
            PaintSegments(_cameraButtonBgs, _cameraButtonLabels, camIdx, _activeOrange);

            // Graphics
            PaintToggle(_skyOffBg, _skyOnBg, GameSettingsManager.SkyLightingHdri, _activeOrange);
            PaintToggle(_blurOffBg, _blurOnBg, GameSettingsManager.MotionBlur, _activeOrange);
            PaintToggle(_fpsOffBg, _fpsOnBg, GameSettingsManager.ShowFrameRate, _activeCyan);

            // Controls Tab
            bool isTouch = GameSettingsManager.ControlsTab == SettingsControlsTab.Touch;
            if (_keyboardTabContent != null) _keyboardTabContent.SetActive(!isTouch);
            if (_touchTabContent != null) _touchTabContent.SetActive(isTouch);
            if (_tabKeyboardBg != null) _tabKeyboardBg.color = !isTouch ? _activeOrange : _inactiveFill;
            if (_tabTouchBg != null) _tabTouchBg.color = isTouch ? _activeOrange : _inactiveFill;

            // Touch options
            PaintSegments(_drivingModeBgs, null, (int)GameSettingsManager.TouchDriving, _activeOrange);
            if (_drivingHintText != null) _drivingHintText.text = GameSettingsManager.GetTouchDrivingHint();
            PaintSegments(_touchSizeBgs, null, (int)GameSettingsManager.TouchSize, _activeOrange);

            int opIdx = 1;
            for (int i = 0; i < OpacityValues.Length; i++)
            {
                if (GameSettingsManager.TouchOpacityPct == OpacityValues[i]) { opIdx = i; break; }
            }
            PaintSegments(_touchOpacityBgs, null, opIdx, _activeOrange);
            PaintToggle(_leftHandedOffBg, _leftHandedOnBg, GameSettingsManager.TouchLeftHanded, _activeOrange);
        }

        private void PaintBars(Image[] bars, int activeCount)
        {
            if (bars == null) return;
            for (int i = 0; i < bars.Length; i++)
            {
                if (bars[i] == null) continue;
                if (i < activeCount)
                {
                    float t = bars.Length > 1 ? i / (float)(bars.Length - 1) : 1f;
                    bars[i].color = Color.Lerp(_activeGold, _activeOrange, t * 0.45f);
                }
                else
                {
                    bars[i].color = _inactiveBarFill;
                }
            }
        }

        private void PaintSegments(Image[] bgs, TMP_Text[] labels, int activeIdx, Color activeColor)
        {
            if (bgs == null) return;
            for (int i = 0; i < bgs.Length; i++)
            {
                bool active = i == activeIdx;
                if (bgs[i] != null) bgs[i].color = active ? activeColor : _inactiveFill;
                if (labels != null && i < labels.Length && labels[i] != null)
                {
                    labels[i].color = active ? _activeText : _inactiveText;
                }
            }
        }

        private void PaintToggle(Image offBg, Image onBg, bool isOn, Color activeColor)
        {
            if (offBg != null) offBg.color = !isOn ? activeColor : _inactiveFill;
            if (onBg != null) onBg.color = isOn ? activeColor : _inactiveFill;
        }

        private void WireListeners()
        {
            if (_wired) return;
            _wired = true;

            if (_doneButton != null) _doneButton.onClick.AddListener(CloseAndSave);
            if (_creditsToggleButton != null)
            {
                _creditsToggleButton.onClick.AddListener(() =>
                {
                    _creditsExpanded = !_creditsExpanded;
                    if (_creditsDrawer != null) _creditsDrawer.SetActive(_creditsExpanded);
                    if (_creditsArrowText != null) _creditsArrowText.text = _creditsExpanded ? "▼ CREDITS" : "► CREDITS";
                });
            }

            if (_musicMinusBtn != null) _musicMinusBtn.onClick.AddListener(() => GameSettingsManager.SetMusicVolumePct(GameSettingsManager.MusicVolumePct - 10));
            if (_musicPlusBtn != null) _musicPlusBtn.onClick.AddListener(() => GameSettingsManager.SetMusicVolumePct(GameSettingsManager.MusicVolumePct + 10));
            if (_effectsMinusBtn != null) _effectsMinusBtn.onClick.AddListener(() => GameSettingsManager.SetEffectsVolumePct(GameSettingsManager.EffectsVolumePct - 10));
            if (_effectsPlusBtn != null) _effectsPlusBtn.onClick.AddListener(() => GameSettingsManager.SetEffectsVolumePct(GameSettingsManager.EffectsVolumePct + 10));

            if (_musicBarButtons != null)
            {
                for (int i = 0; i < _musicBarButtons.Length; i++)
                {
                    int pct = (i + 1) * 10;
                    if (_musicBarButtons[i] != null) _musicBarButtons[i].onClick.AddListener(() => GameSettingsManager.SetMusicVolumePct(pct));
                }
            }

            if (_effectsBarButtons != null)
            {
                for (int i = 0; i < _effectsBarButtons.Length; i++)
                {
                    int pct = (i + 1) * 10;
                    if (_effectsBarButtons[i] != null) _effectsBarButtons[i].onClick.AddListener(() => GameSettingsManager.SetEffectsVolumePct(pct));
                }
            }

            if (_cameraButtons != null)
            {
                for (int i = 0; i < _cameraButtons.Length; i++)
                {
                    CameraViewPreset preset = (CameraViewPreset)i;
                    if (_cameraButtons[i] != null) _cameraButtons[i].onClick.AddListener(() => GameSettingsManager.SetCameraPreset(preset));
                }
            }

            if (_skyOffBtn != null) _skyOffBtn.onClick.AddListener(() => GameSettingsManager.SetSkyLightingHdri(false));
            if (_skyOnBtn != null) _skyOnBtn.onClick.AddListener(() => GameSettingsManager.SetSkyLightingHdri(true));
            if (_blurOffBtn != null) _blurOffBtn.onClick.AddListener(() => GameSettingsManager.SetMotionBlur(false));
            if (_blurOnBtn != null) _blurOnBtn.onClick.AddListener(() => GameSettingsManager.SetMotionBlur(true));
            if (_fpsOffBtn != null) _fpsOffBtn.onClick.AddListener(() => GameSettingsManager.SetShowFrameRate(false));
            if (_fpsOnBtn != null) _fpsOnBtn.onClick.AddListener(() => GameSettingsManager.SetShowFrameRate(true));

            if (_tabKeyboardBtn != null) _tabKeyboardBtn.onClick.AddListener(() => GameSettingsManager.SetControlsTab(SettingsControlsTab.Keyboard));
            if (_tabTouchBtn != null) _tabTouchBtn.onClick.AddListener(() => GameSettingsManager.SetControlsTab(SettingsControlsTab.Touch));

            if (_drivingModeButtons != null)
            {
                for (int i = 0; i < _drivingModeButtons.Length; i++)
                {
                    TouchDrivingMode mode = (TouchDrivingMode)i;
                    if (_drivingModeButtons[i] != null) _drivingModeButtons[i].onClick.AddListener(() => GameSettingsManager.SetTouchDrivingMode(mode));
                }
            }

            if (_touchSizeButtons != null)
            {
                for (int i = 0; i < _touchSizeButtons.Length; i++)
                {
                    TouchControlSize sz = (TouchControlSize)i;
                    if (_touchSizeButtons[i] != null) _touchSizeButtons[i].onClick.AddListener(() => GameSettingsManager.SetTouchControlSize(sz));
                }
            }

            if (_touchOpacityButtons != null)
            {
                for (int i = 0; i < _touchOpacityButtons.Length && i < OpacityValues.Length; i++)
                {
                    int op = OpacityValues[i];
                    if (_touchOpacityButtons[i] != null) _touchOpacityButtons[i].onClick.AddListener(() => GameSettingsManager.SetTouchOpacityPct(op));
                }
            }

            if (_leftHandedOffBtn != null) _leftHandedOffBtn.onClick.AddListener(() => GameSettingsManager.SetTouchLeftHanded(false));
            if (_leftHandedOnBtn != null) _leftHandedOnBtn.onClick.AddListener(() => GameSettingsManager.SetTouchLeftHanded(true));
        }
    }
}
