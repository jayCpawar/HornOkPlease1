using KalyanRush.Presentation.Audio;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KalyanRush.Presentation.Polish
{
    /// <summary>
    /// Explicit zero-GC UI sound hook attached to a <see cref="Button"/>, <see cref="Toggle"/>, or <see cref="Slider"/>.
    /// Caches delegates in Awake, throttles slider ticks to 0.06s, supports optional hover SFX,
    /// and explicitly refuses to bind to gameplay touch driving controls.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UiSfxHook : MonoBehaviour, IPointerEnterHandler
    {
        private const float SliderTickThrottleSeconds = 0.06f;
        private const float HoverThrottleSeconds = 0.05f;

        private static float _lastSliderTickTime = -10f;
        private static float _lastHoverTime = -10f;

        [SerializeField] private AudioManager.UiSfxType _role = AudioManager.UiSfxType.Click;
        [SerializeField] private bool _playHoverSfx = false;
        [SerializeField] private float _pitchScale = 1f;

        private Button _button;
        private Toggle _toggle;
        private Slider _slider;
        private Selectable _selectable;

        private UnityAction _cachedClickAction;
        private UnityAction<bool> _cachedToggleAction;
        private UnityAction<float> _cachedSliderAction;
        private bool _isGameplayTouchControl;
        private bool _isSubscribed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _lastSliderTickTime = -10f;
            _lastHoverTime = -10f;
        }

        public AudioManager.UiSfxType Role => _role;

        public void Configure(AudioManager.UiSfxType role, bool playHoverSfx = false, float pitchScale = 1f)
        {
            _role = role;
            _playHoverSfx = playHoverSfx;
            _pitchScale = pitchScale > 0.05f ? pitchScale : 1f;
            ResolveComponents();
            if (isActiveAndEnabled && !_isSubscribed)
            {
                Subscribe();
            }
        }

        private void Awake()
        {
            ResolveComponents();
            EnsureDelegates();
        }

        private void OnEnable()
        {
            ResolveComponents();
            EnsureDelegates();
            Subscribe();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_isGameplayTouchControl) return;
            if (!_playHoverSfx && _role != AudioManager.UiSfxType.Hover) return;
            if (_selectable != null && !_selectable.IsInteractable()) return;
            if (AudioManager.Instance == null || !AudioManager.Instance.IsAudioUnlocked) return;

            float now = Time.unscaledTime;
            if (now - _lastHoverTime < HoverThrottleSeconds) return;
            _lastHoverTime = now;

            AudioManager.Instance.PlayUiSfx(AudioManager.UiSfxType.Hover, 1f);
        }

        public static void PlayModalOpenIfUnlocked()
        {
            if (AudioManager.Instance != null && AudioManager.Instance.IsAudioUnlocked)
            {
                AudioManager.Instance.PlayUiSfx(AudioManager.UiSfxType.ModalOpen, 1f);
            }
        }

        public static void PlayModalCloseIfUnlocked()
        {
            if (AudioManager.Instance != null && AudioManager.Instance.IsAudioUnlocked)
            {
                AudioManager.Instance.PlayUiSfx(AudioManager.UiSfxType.ModalClose, 1f);
            }
        }

        private void ResolveComponents()
        {
            _isGameplayTouchControl =
                GetComponentInParent<TouchSteerZone>(true) != null ||
                GetComponentInParent<TouchForwardBoostButton>(true) != null ||
                GetComponentInParent<TouchBackDriftButton>(true) != null;

            if (_button == null) _button = GetComponent<Button>();
            if (_toggle == null) _toggle = GetComponent<Toggle>();
            if (_slider == null) _slider = GetComponent<Slider>();
            if (_selectable == null) _selectable = GetComponent<Selectable>();
        }

        private void EnsureDelegates()
        {
            if (_cachedClickAction == null)
            {
                _cachedClickAction = HandleClickOrSubmit;
            }
            if (_cachedToggleAction == null)
            {
                _cachedToggleAction = HandleToggleChanged;
            }
            if (_cachedSliderAction == null)
            {
                _cachedSliderAction = HandleSliderChanged;
            }
        }

        private void Subscribe()
        {
            if (_isSubscribed || _isGameplayTouchControl) return;

            if (_button != null)
            {
                _button.onClick.AddListener(_cachedClickAction);
            }
            else if (_toggle != null)
            {
                _toggle.onValueChanged.AddListener(_cachedToggleAction);
            }
            else if (_slider != null)
            {
                _slider.onValueChanged.AddListener(_cachedSliderAction);
            }

            _isSubscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_isSubscribed) return;

            if (_button != null && _cachedClickAction != null)
            {
                _button.onClick.RemoveListener(_cachedClickAction);
            }
            if (_toggle != null && _cachedToggleAction != null)
            {
                _toggle.onValueChanged.RemoveListener(_cachedToggleAction);
            }
            if (_slider != null && _cachedSliderAction != null)
            {
                _slider.onValueChanged.RemoveListener(_cachedSliderAction);
            }

            _isSubscribed = false;
        }

        private void HandleClickOrSubmit()
        {
            if (_isGameplayTouchControl) return;
            if (_role == AudioManager.UiSfxType.Hover) return;

            if (_role == AudioManager.UiSfxType.ModalOpen)
            {
                PlayModalOpenIfUnlocked();
                return;
            }
            if (_role == AudioManager.UiSfxType.ModalClose)
            {
                PlayModalCloseIfUnlocked();
                return;
            }

            if (_role == AudioManager.UiSfxType.SliderTick)
            {
                PlayThrottledSliderTick();
                return;
            }

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayUiSfx(_role, _pitchScale);
            }
        }

        private void HandleToggleChanged(bool _)
        {
            if (_isGameplayTouchControl) return;
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayUiSfx(_role == AudioManager.UiSfxType.Click ? AudioManager.UiSfxType.Toggle : _role, _pitchScale);
            }
        }

        private void HandleSliderChanged(float _)
        {
            if (_isGameplayTouchControl) return;
            PlayThrottledSliderTick();
        }

        private void PlayThrottledSliderTick()
        {
            float now = Time.unscaledTime;
            if (now - _lastSliderTickTime < SliderTickThrottleSeconds)
            {
                return;
            }

            _lastSliderTickTime = now;
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayUiSfx(AudioManager.UiSfxType.SliderTick, _pitchScale);
            }
        }
    }
}
