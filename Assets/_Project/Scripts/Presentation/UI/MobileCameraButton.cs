using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Mobile-only camera preset toggle button mirroring keyboard [C].
    /// Calls <see cref="GameSettingsManager.CycleCameraPreset"/> and keeps its label synced with Settings.
    /// Zero per-frame GC allocations.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Button))]
    public sealed class MobileCameraButton : MonoBehaviour
    {
        private static readonly string[] PresetLabels =
        {
            "CAM: LOW",
            "CAM: NORM",
            "CAM: HIGH",
            "CAM: ROOF"
        };

        [SerializeField] private Button _button;
        [SerializeField] private TMP_Text _label;

        private void Awake()
        {
            if (_button == null) _button = GetComponent<Button>();
            if (_label == null) _label = GetComponentInChildren<TMP_Text>(true);
        }

        private void OnEnable()
        {
            if (_button != null)
            {
                _button.onClick.RemoveListener(HandleClick);
                _button.onClick.AddListener(HandleClick);
            }

            GameSettingsManager.OnCameraPresetChanged -= HandleCameraPresetChanged;
            GameSettingsManager.OnCameraPresetChanged += HandleCameraPresetChanged;
            HandleCameraPresetChanged(GameSettingsManager.CameraPreset);
        }

        private void OnDisable()
        {
            if (_button != null)
            {
                _button.onClick.RemoveListener(HandleClick);
            }

            GameSettingsManager.OnCameraPresetChanged -= HandleCameraPresetChanged;
        }

        private void HandleClick()
        {
            if (RaceCameraDirector.Instance == null || RaceCameraDirector.Instance.IsGameplayFollowActive)
            {
                GameSettingsManager.CycleCameraPreset();
            }
        }

        private void HandleCameraPresetChanged(CameraViewPreset preset)
        {
            if (_label == null) return;
            int idx = (int)preset;
            if ((uint)idx >= (uint)PresetLabels.Length) idx = 1;
            _label.text = PresetLabels[idx];
        }
    }
}
