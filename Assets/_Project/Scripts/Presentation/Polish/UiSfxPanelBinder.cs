using System.Reflection;
using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace KalyanRush.Presentation.Polish
{
    /// <summary>
    /// Explicit zero-GC panel binder that attaches <see cref="UiSfxHook"/> by semantic role across
    /// <see cref="RacingUIController"/> and <see cref="SettingsPanelUI"/> button groups while
    /// explicitly excluding gameplay touch driving controls, and handles unlocked ModalOpen/ModalClose cues.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UiSfxPanelBinder : MonoBehaviour
    {
        private const BindingFlags PrivateInstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        [Header("Target Panels (Auto-Resolved if Unassigned)")]
        [SerializeField] private RacingUIController _racingUI;
        [SerializeField] private SettingsPanelUI _settingsUI;
        [SerializeField] private Button[] _settingsOpenButtons;

        [Header("Options")]
        [SerializeField] private bool _enableHoverSfx = true;

        private IRaceFlowState _boundFlow;
        private RaceState _lastRaceState = RaceState.Home;
        private bool _hasRaceState;
        private bool _boundPanels;

        private Button _boundSettingsDoneButton;
        private Button[] _boundSettingsOpenButtons;
        private UnityAction _cachedModalOpenAction;
        private UnityAction _cachedModalCloseAction;

        private void Awake()
        {
            _cachedModalOpenAction = UiSfxHook.PlayModalOpenIfUnlocked;
            _cachedModalCloseAction = UiSfxHook.PlayModalCloseIfUnlocked;
            BindAllPanelsOnce();
        }

        private void OnEnable()
        {
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            BindFlow(RaceFlowHub.Flow);
            BindAllPanelsOnce();
            SubscribeModalButtons();
        }

        private void OnDisable()
        {
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            UnbindFlow();
            UnsubscribeModalButtons();
        }

        public void Configure(RacingUIController racingUI, SettingsPanelUI settingsUI, Button[] settingsOpenButtons = null)
        {
            UnsubscribeModalButtons();
            _racingUI = racingUI;
            _settingsUI = settingsUI;
            if (settingsOpenButtons != null)
            {
                _settingsOpenButtons = settingsOpenButtons;
            }
            _boundPanels = false;
            BindAllPanelsOnce();
            if (isActiveAndEnabled)
            {
                SubscribeModalButtons();
            }
        }

        private void BindAllPanelsOnce()
        {
            if (_boundPanels) return;

            if (_racingUI == null)
            {
                _racingUI = FindFirstObjectByType<RacingUIController>();
            }
            if (_settingsUI == null)
            {
                _settingsUI = FindFirstObjectByType<SettingsPanelUI>(FindObjectsInactive.Include);
            }

            if (_racingUI != null)
            {
                BindRacingUiButtons(_racingUI);
            }

            if (_settingsUI != null)
            {
                BindSettingsUiButtons(_settingsUI);
            }

            ResolveSettingsOpenButtons();
            _boundPanels = true;
        }

        private void BindRacingUiButtons(RacingUIController ui)
        {
            // Pill selects (lap counts)
            AttachButtonField(ui, "_lap1Button", AudioManager.UiSfxType.PillSelect);
            AttachButtonField(ui, "_lap3Button", AudioManager.UiSfxType.PillSelect);
            AttachButtonField(ui, "_lap5Button", AudioManager.UiSfxType.PillSelect);

            // Primary action clicks
            AttachButtonField(ui, "_startGameButton", AudioManager.UiSfxType.Click);
            AttachButtonField(ui, "_testModeButton", AudioManager.UiSfxType.Click);
            AttachButtonField(ui, "_pauseButton", AudioManager.UiSfxType.Click);
            AttachButtonField(ui, "_resumeButton", AudioManager.UiSfxType.Click);
            AttachButtonField(ui, "_restartButton", AudioManager.UiSfxType.Click);
            AttachButtonField(ui, "_switchModeButton", AudioManager.UiSfxType.Click);
            AttachButtonField(ui, "_raceAgainButton", AudioManager.UiSfxType.Click);

            // Controls toggle
            AttachButtonField(ui, "_controlsToggleButton", AudioManager.UiSfxType.Toggle);

            // Back / Home navigation
            AttachButtonField(ui, "_pauseHomeButton", AudioManager.UiSfxType.Back);
            AttachButtonField(ui, "_victoryHomeButton", AudioManager.UiSfxType.Back);
        }

        private void BindSettingsUiButtons(SettingsPanelUI ui)
        {
            // Volume +/- and bar buttons -> SliderTick
            AttachButtonField(ui, "_musicMinusBtn", AudioManager.UiSfxType.SliderTick);
            AttachButtonField(ui, "_musicPlusBtn", AudioManager.UiSfxType.SliderTick);
            AttachButtonField(ui, "_effectsMinusBtn", AudioManager.UiSfxType.SliderTick);
            AttachButtonField(ui, "_effectsPlusBtn", AudioManager.UiSfxType.SliderTick);
            AttachButtonArrayField(ui, "_musicBarButtons", AudioManager.UiSfxType.SliderTick);
            AttachButtonArrayField(ui, "_effectsBarButtons", AudioManager.UiSfxType.SliderTick);

            // Off / On toggles & Credits drawer toggle
            AttachButtonField(ui, "_skyOffBtn", AudioManager.UiSfxType.Toggle);
            AttachButtonField(ui, "_skyOnBtn", AudioManager.UiSfxType.Toggle);
            AttachButtonField(ui, "_blurOffBtn", AudioManager.UiSfxType.Toggle);
            AttachButtonField(ui, "_blurOnBtn", AudioManager.UiSfxType.Toggle);
            AttachButtonField(ui, "_fpsOffBtn", AudioManager.UiSfxType.Toggle);
            AttachButtonField(ui, "_fpsOnBtn", AudioManager.UiSfxType.Toggle);
            AttachButtonField(ui, "_leftHandedOffBtn", AudioManager.UiSfxType.Toggle);
            AttachButtonField(ui, "_leftHandedOnBtn", AudioManager.UiSfxType.Toggle);
            AttachButtonField(ui, "_creditsToggleButton", AudioManager.UiSfxType.Toggle);

            // Segmented pills (Camera, Tabs, Driving Mode, Touch Size, Touch Opacity)
            AttachButtonArrayField(ui, "_cameraButtons", AudioManager.UiSfxType.PillSelect);
            AttachButtonField(ui, "_tabKeyboardBtn", AudioManager.UiSfxType.PillSelect);
            AttachButtonField(ui, "_tabTouchBtn", AudioManager.UiSfxType.PillSelect);
            AttachButtonArrayField(ui, "_drivingModeButtons", AudioManager.UiSfxType.PillSelect);
            AttachButtonArrayField(ui, "_touchSizeButtons", AudioManager.UiSfxType.PillSelect);
            AttachButtonArrayField(ui, "_touchOpacityButtons", AudioManager.UiSfxType.PillSelect);

            // Done / Close button -> Back (+ explicit ModalClose listener)
            _boundSettingsDoneButton = GetFieldValue<Button>(ui, "_doneButton");
            AttachHook(_boundSettingsDoneButton, AudioManager.UiSfxType.Back);
        }

        private void ResolveSettingsOpenButtons()
        {
            if (_settingsOpenButtons != null && _settingsOpenButtons.Length > 0)
            {
                _boundSettingsOpenButtons = _settingsOpenButtons;
                for (int i = 0; i < _boundSettingsOpenButtons.Length; i++)
                {
                    AttachHook(_boundSettingsOpenButtons[i], AudioManager.UiSfxType.Click);
                }
                return;
            }

            Button homeSettings = FindButtonByName("Btn_HomeSettings");
            Button pauseSettings = FindButtonByName("Btn_PauseSettings");
            if (homeSettings != null && pauseSettings != null)
            {
                _boundSettingsOpenButtons = new[] { homeSettings, pauseSettings };
            }
            else if (homeSettings != null)
            {
                _boundSettingsOpenButtons = new[] { homeSettings };
            }
            else if (pauseSettings != null)
            {
                _boundSettingsOpenButtons = new[] { pauseSettings };
            }

            if (_boundSettingsOpenButtons != null)
            {
                for (int i = 0; i < _boundSettingsOpenButtons.Length; i++)
                {
                    AttachHook(_boundSettingsOpenButtons[i], AudioManager.UiSfxType.Click);
                }
            }
        }

        private void SubscribeModalButtons()
        {
            if (_cachedModalOpenAction == null) _cachedModalOpenAction = UiSfxHook.PlayModalOpenIfUnlocked;
            if (_cachedModalCloseAction == null) _cachedModalCloseAction = UiSfxHook.PlayModalCloseIfUnlocked;

            if (_boundSettingsOpenButtons != null)
            {
                for (int i = 0; i < _boundSettingsOpenButtons.Length; i++)
                {
                    Button btn = _boundSettingsOpenButtons[i];
                    if (btn == null || IsGameplayTouchControl(btn)) continue;
                    btn.onClick.RemoveListener(_cachedModalOpenAction);
                    btn.onClick.AddListener(_cachedModalOpenAction);
                }
            }

            if (_boundSettingsDoneButton != null && !IsGameplayTouchControl(_boundSettingsDoneButton))
            {
                _boundSettingsDoneButton.onClick.RemoveListener(_cachedModalCloseAction);
                _boundSettingsDoneButton.onClick.AddListener(_cachedModalCloseAction);
            }
        }

        private void UnsubscribeModalButtons()
        {
            if (_boundSettingsOpenButtons != null && _cachedModalOpenAction != null)
            {
                for (int i = 0; i < _boundSettingsOpenButtons.Length; i++)
                {
                    Button btn = _boundSettingsOpenButtons[i];
                    if (btn != null)
                    {
                        btn.onClick.RemoveListener(_cachedModalOpenAction);
                    }
                }
            }

            if (_boundSettingsDoneButton != null && _cachedModalCloseAction != null)
            {
                _boundSettingsDoneButton.onClick.RemoveListener(_cachedModalCloseAction);
            }
        }

        private void AttachButtonField(object target, string fieldName, AudioManager.UiSfxType role)
        {
            Button btn = GetFieldValue<Button>(target, fieldName);
            AttachHook(btn, role);
        }

        private void AttachButtonArrayField(object target, string fieldName, AudioManager.UiSfxType role)
        {
            Button[] arr = GetFieldValue<Button[]>(target, fieldName);
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                AttachHook(arr[i], role);
            }
        }

        private void AttachHook(Button btn, AudioManager.UiSfxType role)
        {
            if (btn == null || IsGameplayTouchControl(btn)) return;

            UiSfxHook hook = btn.GetComponent<UiSfxHook>();
            if (hook == null)
            {
                hook = btn.gameObject.AddComponent<UiSfxHook>();
            }
            hook.Configure(role, _enableHoverSfx, 1f);
        }

        private static bool IsGameplayTouchControl(Component comp)
        {
            if (comp == null) return true;
            return comp.GetComponentInParent<TouchSteerZone>(true) != null ||
                   comp.GetComponentInParent<TouchForwardBoostButton>(true) != null ||
                   comp.GetComponentInParent<TouchBackDriftButton>(true) != null;
        }

        private static T GetFieldValue<T>(object target, string fieldName) where T : class
        {
            if (target == null) return null;
            FieldInfo fi = target.GetType().GetField(fieldName, PrivateInstanceFlags);
            return fi != null ? fi.GetValue(target) as T : null;
        }

        private Button FindButtonByName(string goName)
        {
            GameObject go = GameObject.Find(goName);
            if (go != null)
            {
                Button activeBtn = go.GetComponent<Button>();
                if (activeBtn != null) return activeBtn;
            }

            if (_racingUI != null)
            {
                Button[] uiButtons = _racingUI.GetComponentsInChildren<Button>(true);
                for (int i = 0; i < uiButtons.Length; i++)
                {
                    if (uiButtons[i] != null && uiButtons[i].gameObject.name == goName)
                    {
                        return uiButtons[i];
                    }
                }
            }

            Button[] allButtons = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < allButtons.Length; i++)
            {
                if (allButtons[i] != null && allButtons[i].gameObject.name == goName)
                {
                    return allButtons[i];
                }
            }

            return null;
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_boundFlow, flow)) return;

            UnbindFlow();
            _boundFlow = flow;
            if (_boundFlow == null) return;

            _boundFlow.OnRaceStateChanged += HandleRaceStateChanged;
            _lastRaceState = _boundFlow.CurrentState;
            _hasRaceState = true;
        }

        private void UnbindFlow()
        {
            if (_boundFlow == null) return;
            _boundFlow.OnRaceStateChanged -= HandleRaceStateChanged;
            _boundFlow = null;
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            if (!_hasRaceState)
            {
                _lastRaceState = newState;
                _hasRaceState = true;
                return;
            }

            RaceState prev = _lastRaceState;
            _lastRaceState = newState;

            if (AudioManager.Instance == null || !AudioManager.Instance.IsAudioUnlocked)
            {
                return;
            }

            if (newState == RaceState.Paused && (prev == RaceState.Racing || prev == RaceState.Countdown))
            {
                AudioManager.Instance.PlayUiSfx(AudioManager.UiSfxType.ModalOpen, 1f);
            }
            else if (prev == RaceState.Paused && (newState == RaceState.Racing || newState == RaceState.Countdown))
            {
                AudioManager.Instance.PlayUiSfx(AudioManager.UiSfxType.ModalClose, 1f);
            }
        }
    }
}
