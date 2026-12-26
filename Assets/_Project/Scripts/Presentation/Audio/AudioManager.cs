using System;
using KalyanRush.Core;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.InputSystem;

namespace KalyanRush.Presentation.Audio
{
    /// <summary>
    /// Centralized zero-GC Audio Manager running on <see cref="SimulationRunner"/> ITickable.
    /// Manages pre-warmed 2D/3D AudioSource pools, dual-source BGM crossfades, adaptive pause
    /// lowpass/ducking, WebGL gesture unlock + tab-focus auto-mute, and nearest-3 AI voice capping.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AudioManager : MonoBehaviour, ITickable
    {
        public enum UiSfxType : byte
        {
            Hover = 0,
            Click = 1,
            PillSelect = 2,
            Toggle = 3,
            SliderTick = 4,
            Back = 5,
            ModalOpen = 6,
            ModalClose = 7
        }

        public enum RaceSfxType : byte
        {
            CountdownTick = 0,
            CountdownGo = 1,
            LapComplete = 2,
            FinalLapStinger = 3,
            VictoryFanfare = 4,
            RespawnChime = 5,
            NearMissWhoosh = 6
        }

        private const int UiPoolSize = 8;
        private const int SpatialPoolSize = 16;
        private const int MaxScootyEmitters = 16;
        private const int MaxActiveAiEngineVoices = 3;
        private const float MaxAiAudibleDistanceMeters = 55f;
        private const int CollisionCooldownSlots = 16;
        private const float CollisionCooldownSeconds = 0.15f;

        private const float BgmCrossfadeSeconds = 1.1f;
        private const float NormalLowpassCutoffHz = 22000f;
        private const float PausedLowpassCutoffHz = 650f;
        private const float PausedMusicScale = 0.55f;
        private const float FinalLapPitchTarget = 1.07f;
        private const float FinalLapPitchRampSeconds = 0.6f;

        private const string ParamMusicVolume = "MusicVolume";
        private const string ParamEffectsVolume = "EffectsVolume";
        private const string ParamMusicLowpass = "MusicLowPassCutoff";

        public static AudioManager Instance { get; private set; }

        [Header("Core Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private AudioCueLibrarySO _cueLibrary;
        [SerializeField] private AudioMixer _audioMixer;
        [SerializeField] private Transform _listenerTarget;
        [SerializeField] private WebBridge _webBridge;

        private AudioMixerGroup _musicGroup;
        private AudioMixerGroup _sfxGroup;
        private AudioMixerGroup _ambienceGroup;

        private AudioSource _bgmA;
        private AudioSource _bgmB;
        private AudioSource _ambienceSource;
        private AudioSource[] _uiPool;
        private AudioSource[] _spatialPool;
        private int _uiPoolCursor;
        private int _spatialPoolCursor;
        private bool _poolsCreated;

        private bool _isRegistered;
        private bool _isAudioUnlocked;
        private bool _isAppFocused = true;
        private bool _hasLastListenerPause;
        private bool _lastListenerPause;

        private IRaceFlowState _subscribedFlow;
        private RaceState _desiredRaceState = RaceState.Home;

        // Dual BGM crossfade state (false => A is primary, true => B is primary)
        private bool _bgmBActive;
        private float _bgmBlend = 1f; // 1 = active target fully faded in
        private AudioClip _desiredBgmClip;
        private float _desiredBgmBaseGain = 0.82f;
        private float _activeBgmGainA;
        private float _activeBgmGainB;

        // Adaptive BGM modulation
        private float _pauseScale = 1f;
        private float _targetPauseScale = 1f;
        private float _currentLowpassHz = NormalLowpassCutoffHz;
        private float _targetLowpassHz = NormalLowpassCutoffHz;
        private bool _supportsLowpassParam = true;
        private float _currentBgmPitch = 1f;
        private float _targetBgmPitch = 1f;

        // Ducking envelope: 0=Idle, 1=RampingDown, 2=Holding, 3=Recovering
        private byte _duckPhase;
        private float _musicDuckScale = 1f;
        private float _duckStartScale = 1f;
        private float _duckTargetScale = 1f;
        private float _duckHoldTimer;
        private float _duckRecoverSeconds = 0.45f;
        private float _duckRampTimer;

        // Cached fallback linear scales (only used when _audioMixer == null)
        private float _fallbackMusicLinear = 0.8f;
        private float _fallbackEffectsLinear = 0.8f;

        // AI engine voice capping (zero-GC fixed buffers)
        private readonly ScootyAudioEmitter[] _emitters = new ScootyAudioEmitter[MaxScootyEmitters];
        private int _emitterCount;
        private readonly int[] _aiIndices = new int[MaxScootyEmitters];
        private readonly float[] _aiDistSq = new float[MaxScootyEmitters];

        // Per-target collision cooldown ring
        private readonly int[] _collisionTargetIds = new int[CollisionCooldownSlots];
        private readonly float[] _collisionTimestamps = new float[CollisionCooldownSlots];
        private int _collisionWriteCursor;
        private bool _crashClipToggle;

        public bool IsAudioUnlocked => _isAudioUnlocked;
        public AudioCueLibrarySO Library => _cueLibrary;
        internal AudioMixerGroup SfxGroup => _sfxGroup;
        internal bool HasAudioMixer => _audioMixer != null;
        internal float EffectsFallbackLinear => _fallbackEffectsLinear;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = null;
        }

        public void Initialize(
            SimulationRunner runner,
            AudioCueLibrarySO library,
            AudioMixer mixer,
            Transform listenerTarget,
            WebBridge webBridge = null)
        {
            if (runner != null && runner != _simulationRunner)
            {
                UnregisterFromRunner();
                _simulationRunner = runner;
            }

            if (library != null) _cueLibrary = library;
            if (mixer != null) _audioMixer = mixer;
            if (listenerTarget != null) _listenerTarget = listenerTarget;
            if (webBridge != null) _webBridge = webBridge;

            ResolveMixerGroups();
            EnsurePoolsCreated();
            ApplyPoolMixerGroups();
            ApplyUserAudioSettings();

            if (isActiveAndEnabled)
            {
                RegisterWithRunner();
            }

            SyncStateWithFlow();
            UpdateAudioListenerPause();
        }

        public void PlayUiSfx(UiSfxType type, float pitchScale = 1f)
        {
            if (_cueLibrary == null) return;

            if (!_isAudioUnlocked && type != UiSfxType.Hover && HasUserGestureThisFrame())
            {
                UnlockAudio();
            }

            if (!_isAudioUnlocked || AudioListener.pause) return;

            AudioClip clip = null;
            float baseGain = _cueLibrary.uiSfxGain;
            switch (type)
            {
                case UiSfxType.Hover:
                    clip = _cueLibrary.uiHover;
                    baseGain = _cueLibrary.uiHoverGain;
                    break;
                case UiSfxType.Click:
                    clip = _cueLibrary.uiClick;
                    break;
                case UiSfxType.PillSelect:
                    clip = _cueLibrary.uiPillSelect;
                    break;
                case UiSfxType.Toggle:
                    clip = _cueLibrary.uiToggle;
                    break;
                case UiSfxType.SliderTick:
                    clip = _cueLibrary.uiSliderTick;
                    break;
                case UiSfxType.Back:
                    clip = _cueLibrary.uiBack;
                    break;
                case UiSfxType.ModalOpen:
                    clip = _cueLibrary.uiModalOpen;
                    break;
                case UiSfxType.ModalClose:
                    clip = _cueLibrary.uiModalClose;
                    break;
            }

            if (clip == null) return;
            Play2DOneShot(clip, baseGain, pitchScale);
        }

        public void PlayRaceSfx(RaceSfxType type)
        {
            if (_cueLibrary == null || !_isAudioUnlocked || AudioListener.pause) return;

            AudioClip clip = null;
            float gain = 0.85f;

            switch (type)
            {
                case RaceSfxType.CountdownTick:
                    clip = _cueLibrary.countdownTick;
                    gain = _cueLibrary.countdownGain;
                    break;
                case RaceSfxType.CountdownGo:
                    clip = _cueLibrary.countdownGo;
                    gain = _cueLibrary.countdownGain;
                    break;
                case RaceSfxType.LapComplete:
                    clip = _cueLibrary.lapComplete;
                    gain = _cueLibrary.lapStingerGain;
                    break;
                case RaceSfxType.FinalLapStinger:
                    clip = _cueLibrary.finalLapStinger;
                    gain = _cueLibrary.lapStingerGain;
                    break;
                case RaceSfxType.VictoryFanfare:
                    clip = _cueLibrary.victoryFanfare;
                    gain = _cueLibrary.victoryFanfareGain;
                    break;
                case RaceSfxType.RespawnChime:
                    clip = _cueLibrary.respawnChime;
                    gain = _cueLibrary.respawnGain;
                    break;
                case RaceSfxType.NearMissWhoosh:
                    clip = _cueLibrary.nearMissWhoosh;
                    gain = _cueLibrary.nearMissGain;
                    break;
            }

            if (clip == null) return;
            Play2DOneShot(clip, gain, 1f);
        }

        public void PlayPickupSfx(AudioClip overrideClip, bool isBoost, float pitch = 1f)
        {
            if (!_isAudioUnlocked || AudioListener.pause) return;

            AudioClip clip = overrideClip;
            float gain = _cueLibrary != null ? _cueLibrary.pickupSfxGain : 0.85f;
            if (clip == null && _cueLibrary != null)
            {
                clip = isBoost ? _cueLibrary.boostPickupChime : _cueLibrary.coinPickupChime;
                if (clip == null)
                {
                    clip = isBoost ? _cueLibrary.boostIgnition : _cueLibrary.uiPillSelect;
                }
            }

            if (clip != null)
            {
                Play2DOneShot(clip, gain, Mathf.Clamp(pitch, 0.7f, 1.6f));
            }
        }

        public void PlaySpatialOneShot(
            AudioClip clip,
            Vector3 worldPos,
            float volume = 1f,
            float pitch = 1f,
            float minDist = 4f,
            float maxDist = 55f)
        {
            if (clip == null || !_isAudioUnlocked || AudioListener.pause) return;
            EnsurePoolsCreated();
            if (_spatialPool == null || _spatialPool.Length == 0) return;

            AudioSource src = _spatialPool[_spatialPoolCursor];
            _spatialPoolCursor = (_spatialPoolCursor + 1) % _spatialPool.Length;
            if (src == null) return;

            src.Stop();
            src.transform.position = worldPos;
            src.clip = clip;
            src.minDistance = Mathf.Max(0.5f, minDist);
            src.maxDistance = Mathf.Max(src.minDistance + 1f, maxDist);
            src.pitch = Mathf.Clamp(pitch, 0.25f, 2.5f);
            src.volume = ScaleEffectsGain(volume);
            src.Play();
        }

        public void PlayCollisionImpact(Vector3 worldPos, float impactSpeedMps, bool isHeavyWipeout, int targetId)
        {
            if (_cueLibrary == null || !_isAudioUnlocked || AudioListener.pause) return;

            float now = Time.unscaledTime;
            if (IsTargetOnCollisionCooldown(targetId, now))
            {
                return;
            }
            RecordCollisionTimestamp(targetId, now);

            AudioClip[] variations = isHeavyWipeout ? _cueLibrary.crashHeavyVariations : _cueLibrary.crashScrapeVariations;
            if (variations == null || variations.Length == 0)
            {
                variations = isHeavyWipeout ? _cueLibrary.crashScrapeVariations : _cueLibrary.crashHeavyVariations;
            }
            if (variations == null || variations.Length == 0) return;

            _crashClipToggle = !_crashClipToggle;
            int idx = variations.Length == 1 ? 0 : (_crashClipToggle ? 0 : 1 % variations.Length);
            AudioClip clip = variations[idx];
            if (clip == null) clip = variations[0];
            if (clip == null) return;

            float speedNorm = Mathf.Clamp01(impactSpeedMps / 16f);
            float baseGain = isHeavyWipeout
                ? _cueLibrary.heavyCrashGain
                : Mathf.Lerp(0.35f, 1.0f, speedNorm) * _cueLibrary.lightScrapeGain;

            float jitter = _cueLibrary.impactPitchJitter;
            float pitch = jitter > 0.0001f ? 1f + UnityEngine.Random.Range(-jitter, jitter) : 1f;

            PlaySpatialOneShot(clip, worldPos, baseGain, pitch, 4f, 55f);

            if (isHeavyWipeout)
            {
                DuckMusic(0.40f, 0.35f, 0.45f);
            }
        }

        public void DuckMusic(float targetScale, float holdSeconds, float recoverSeconds)
        {
            _duckStartScale = _musicDuckScale;
            _duckTargetScale = Mathf.Clamp01(targetScale);
            _duckHoldTimer = Mathf.Max(0f, holdSeconds);
            _duckRecoverSeconds = Mathf.Max(0.05f, recoverSeconds);
            _duckRampTimer = 0f;
            _duckPhase = 1;
        }

        public void ResetForRaceTransition()
        {
            if (_spatialPool != null)
            {
                for (int i = 0; i < _spatialPool.Length; i++)
                {
                    if (_spatialPool[i] != null) _spatialPool[i].Stop();
                }
            }

            if (_uiPool != null)
            {
                for (int i = 0; i < _uiPool.Length; i++)
                {
                    if (_uiPool[i] != null) _uiPool[i].Stop();
                }
            }

            for (int i = 0; i < CollisionCooldownSlots; i++)
            {
                _collisionTargetIds[i] = 0;
                _collisionTimestamps[i] = -10f;
            }

            _duckPhase = 0;
            _musicDuckScale = 1f;
            _targetBgmPitch = 1f;
            _currentBgmPitch = 1f;
            ApplyBgmPitch();

            if (_desiredRaceState != RaceState.Paused)
            {
                _targetPauseScale = 1f;
                _pauseScale = 1f;
                _targetLowpassHz = NormalLowpassCutoffHz;
                _currentLowpassHz = NormalLowpassCutoffHz;
                PushLowpassCutoff(_currentLowpassHz);
            }

            for (int i = 0; i < _emitterCount; i++)
            {
                if (_emitters[i] != null)
                {
                    _emitters[i].SilenceAll();
                }
            }
        }

        internal void RegisterEmitter(ScootyAudioEmitter emitter)
        {
            if (emitter == null) return;
            for (int i = 0; i < _emitterCount; i++)
            {
                if (ReferenceEquals(_emitters[i], emitter)) return;
            }

            if (_emitterCount < MaxScootyEmitters)
            {
                _emitters[_emitterCount++] = emitter;
            }
        }

        internal void UnregisterEmitter(ScootyAudioEmitter emitter)
        {
            if (emitter == null) return;
            for (int i = 0; i < _emitterCount; i++)
            {
                if (ReferenceEquals(_emitters[i], emitter))
                {
                    int last = _emitterCount - 1;
                    _emitters[i] = _emitters[last];
                    _emitters[last] = null;
                    _emitterCount--;
                    return;
                }
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            if (_simulationRunner == null) _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            if (_webBridge == null) _webBridge = FindFirstObjectByType<WebBridge>();
            if (_listenerTarget == null && Camera.main != null) _listenerTarget = Camera.main.transform;

            _isAppFocused = Application.isFocused;
            for (int i = 0; i < CollisionCooldownSlots; i++)
            {
                _collisionTimestamps[i] = -10f;
            }

            ResolveMixerGroups();
            EnsurePoolsCreated();
            ApplyPoolMixerGroups();
            ApplyUserAudioSettings();
            UpdateAudioListenerPause();
        }

        private void OnEnable()
        {
            _isAppFocused = Application.isFocused;
            Application.focusChanged += HandleApplicationFocusChanged;
            GameSettingsManager.OnAudioSettingsChanged += HandleAudioSettingsChanged;
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;

            if (RaceFlowHub.Flow != null)
            {
                SubscribeToFlow(RaceFlowHub.Flow);
            }

            RegisterWithRunner();
            ApplyUserAudioSettings();
            SyncStateWithFlow();
            UpdateAudioListenerPause();
        }

        private void OnDisable()
        {
            Application.focusChanged -= HandleApplicationFocusChanged;
            GameSettingsManager.OnAudioSettingsChanged -= HandleAudioSettingsChanged;
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;

            UnsubscribeFromFlow();
            UnregisterFromRunner();
        }

        private void OnDestroy()
        {
            Application.focusChanged -= HandleApplicationFocusChanged;
            GameSettingsManager.OnAudioSettingsChanged -= HandleAudioSettingsChanged;
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            UnsubscribeFromFlow();

            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            _isAppFocused = hasFocus;
            UpdateAudioListenerPause();
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            _isAppFocused = !pauseStatus;
            UpdateAudioListenerPause();
        }

        public void Tick(float dt)
        {
            if (!_isAudioUnlocked)
            {
                if (HasUserGestureThisFrame())
                {
                    UnlockAudio();
                }
            }

            UpdateAudioListenerPause();

            if (_isAudioUnlocked && !AudioListener.pause)
            {
                EnsureLoopsPlayingIfDesired();
            }

            StepPauseModulation(dt);
            StepDuckEnvelope(dt);
            StepBgmCrossfadeAndPitch(dt);
            StepAmbienceGain();
            StepAiVoiceCapping();
        }

        private void HandleApplicationFocusChanged(bool hasFocus)
        {
            _isAppFocused = hasFocus;
            UpdateAudioListenerPause();
        }

        private void HandleAudioSettingsChanged()
        {
            ApplyUserAudioSettings();
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            SubscribeToFlow(flow);
            SyncStateWithFlow();
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            _desiredRaceState = newState;

            if (newState == RaceState.Home)
            {
                SetDesiredBgm(_cueLibrary != null ? _cueLibrary.menuGrooveBgm : null,
                    _cueLibrary != null ? _cueLibrary.menuBgmGain : 0.82f);
                _targetPauseScale = 1f;
                _targetLowpassHz = NormalLowpassCutoffHz;
                _targetBgmPitch = 1f;
            }
            else if (newState == RaceState.Paused)
            {
                SetDesiredBgm(_cueLibrary != null ? _cueLibrary.arcadeRaceBgm : null,
                    _cueLibrary != null ? _cueLibrary.raceBgmGain : 0.82f);
                _targetPauseScale = PausedMusicScale;
                _targetLowpassHz = PausedLowpassCutoffHz;
                // Apply immediately as well so muffling is audible even if SimulationRunner pauses
                _pauseScale = PausedMusicScale;
                _currentLowpassHz = PausedLowpassCutoffHz;
                PushLowpassCutoff(_currentLowpassHz);
                ApplyBgmVolumes();
            }
            else
            {
                SetDesiredBgm(_cueLibrary != null ? _cueLibrary.arcadeRaceBgm : null,
                    _cueLibrary != null ? _cueLibrary.raceBgmGain : 0.82f);
                _targetPauseScale = 1f;
                _targetLowpassHz = NormalLowpassCutoffHz;
                if (newState == RaceState.Countdown || newState == RaceState.Finished)
                {
                    _targetBgmPitch = 1f;
                }
            }
        }

        private void HandleFinalLapStarted()
        {
            _targetBgmPitch = FinalLapPitchTarget;
        }

        private void HandleRaceFinished(RaceResultSummary summary)
        {
            _targetBgmPitch = 1f;
            DuckMusic(0.22f, 3.0f, 0.8f);
        }

        private void SubscribeToFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_subscribedFlow, flow)) return;
            UnsubscribeFromFlow();

            _subscribedFlow = flow;
            if (_subscribedFlow == null) return;

            _subscribedFlow.OnRaceStateChanged += HandleRaceStateChanged;
            _subscribedFlow.OnFinalLapStarted += HandleFinalLapStarted;
            _subscribedFlow.OnRaceFinished += HandleRaceFinished;
        }

        private void UnsubscribeFromFlow()
        {
            if (_subscribedFlow == null) return;
            _subscribedFlow.OnRaceStateChanged -= HandleRaceStateChanged;
            _subscribedFlow.OnFinalLapStarted -= HandleFinalLapStarted;
            _subscribedFlow.OnRaceFinished -= HandleRaceFinished;
            _subscribedFlow = null;
        }

        private void SyncStateWithFlow()
        {
            RaceState state = _subscribedFlow != null ? _subscribedFlow.CurrentState : RaceState.Home;
            HandleRaceStateChanged(state);
        }

        private void UnlockAudio()
        {
            if (_isAudioUnlocked) return;
            _isAudioUnlocked = true;
            UpdateAudioListenerPause();
            EnsureLoopsPlayingIfDesired();
        }

        private static bool HasUserGestureThisFrame()
        {
            Pointer pointer = Pointer.current;
            if (pointer != null && pointer.press.wasPressedThisFrame)
            {
                return true;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null &&
                (mouse.leftButton.wasPressedThisFrame ||
                 mouse.rightButton.wasPressedThisFrame ||
                 mouse.middleButton.wasPressedThisFrame))
            {
                return true;
            }

            Touchscreen touch = Touchscreen.current;
            if (touch != null && touch.primaryTouch.press.wasPressedThisFrame)
            {
                return true;
            }

            Keyboard kb = Keyboard.current;
            if (kb != null && kb.anyKey.wasPressedThisFrame)
            {
                return true;
            }

            return false;
        }

        private void UpdateAudioListenerPause()
        {
            bool isPortraitPaused = _webBridge != null && _webBridge.IsPortraitPaused;
            bool shouldPause = !(_isAudioUnlocked && _isAppFocused && !isPortraitPaused);
            if (!_hasLastListenerPause || _lastListenerPause != shouldPause)
            {
                _hasLastListenerPause = true;
                _lastListenerPause = shouldPause;
                AudioListener.pause = shouldPause;
            }
        }

        private void EnsureLoopsPlayingIfDesired()
        {
            if (_desiredBgmClip != null)
            {
                AudioSource activeBgm = _bgmBActive ? _bgmB : _bgmA;
                if (activeBgm != null && activeBgm.clip != null && !activeBgm.isPlaying)
                {
                    activeBgm.Play();
                }

                if (_bgmBlend < 1f)
                {
                    AudioSource fadingOut = _bgmBActive ? _bgmA : _bgmB;
                    if (fadingOut != null && fadingOut.clip != null && !fadingOut.isPlaying)
                    {
                        fadingOut.Play();
                    }
                }
            }

            if (_ambienceSource != null && _cueLibrary != null && _cueLibrary.urbanTrafficAmbience != null)
            {
                if (_ambienceSource.clip != _cueLibrary.urbanTrafficAmbience)
                {
                    _ambienceSource.clip = _cueLibrary.urbanTrafficAmbience;
                }
                if (!_ambienceSource.isPlaying)
                {
                    _ambienceSource.Play();
                }
            }
        }

        private void SetDesiredBgm(AudioClip clip, float baseGain)
        {
            _desiredBgmBaseGain = Mathf.Clamp(baseGain, 0f, 1.5f);
            if (clip == null)
            {
                _desiredBgmClip = null;
                return;
            }

            if (ReferenceEquals(_desiredBgmClip, clip))
            {
                return;
            }

            _desiredBgmClip = clip;
            EnsurePoolsCreated();

            AudioSource currentActive = _bgmBActive ? _bgmB : _bgmA;
            if (currentActive != null && currentActive.clip == null)
            {
                currentActive.clip = clip;
                _bgmBlend = 1f;
                if (_isAudioUnlocked && !AudioListener.pause && !currentActive.isPlaying)
                {
                    currentActive.Play();
                }
                ApplyBgmVolumes();
                return;
            }

            // Flip target source for 1.1s crossfade
            _bgmBActive = !_bgmBActive;
            AudioSource nextActive = _bgmBActive ? _bgmB : _bgmA;
            if (nextActive != null)
            {
                nextActive.Stop();
                nextActive.clip = clip;
                nextActive.pitch = _currentBgmPitch;
                if (_isAudioUnlocked && !AudioListener.pause)
                {
                    nextActive.Play();
                }
            }

            _bgmBlend = 0f;
            ApplyBgmVolumes();
        }

        private void StepPauseModulation(float dt)
        {
            float safeDt = Mathf.Max(0f, dt);
            float step = safeDt * 5.0f;

            _pauseScale = Mathf.MoveTowards(_pauseScale, _targetPauseScale, step);
            float prevLp = _currentLowpassHz;
            _currentLowpassHz = Mathf.MoveTowards(_currentLowpassHz, _targetLowpassHz, safeDt * 85000f);

            if (Mathf.Abs(_currentLowpassHz - prevLp) > 0.5f)
            {
                PushLowpassCutoff(_currentLowpassHz);
            }
        }

        private void StepDuckEnvelope(float dt)
        {
            if (_duckPhase == 0) return;

            if (_duckPhase == 1)
            {
                _duckRampTimer += dt;
                float t = Mathf.Clamp01(_duckRampTimer / 0.06f);
                _musicDuckScale = Mathf.Lerp(_duckStartScale, _duckTargetScale, t);
                if (t >= 1f)
                {
                    _duckPhase = 2;
                }
            }
            else if (_duckPhase == 2)
            {
                _duckHoldTimer -= dt;
                if (_duckHoldTimer <= 0f)
                {
                    _duckPhase = 3;
                    _duckRampTimer = 0f;
                }
            }
            else if (_duckPhase == 3)
            {
                _duckRampTimer += dt;
                float t = Mathf.Clamp01(_duckRampTimer / _duckRecoverSeconds);
                _musicDuckScale = Mathf.Lerp(_duckTargetScale, 1f, t);
                if (t >= 1f)
                {
                    _musicDuckScale = 1f;
                    _duckPhase = 0;
                }
            }
        }

        private void StepBgmCrossfadeAndPitch(float dt)
        {
            if (_bgmBlend < 1f)
            {
                _bgmBlend = Mathf.Min(1f, _bgmBlend + (dt / BgmCrossfadeSeconds));
                if (_bgmBlend >= 1f)
                {
                    AudioSource fadedOut = _bgmBActive ? _bgmA : _bgmB;
                    if (fadedOut != null && fadedOut.isPlaying)
                    {
                        fadedOut.Stop();
                    }
                }
            }

            if (Mathf.Abs(_currentBgmPitch - _targetBgmPitch) > 0.0005f)
            {
                float rate = Mathf.Abs(FinalLapPitchTarget - 1f) / FinalLapPitchRampSeconds;
                _currentBgmPitch = Mathf.MoveTowards(_currentBgmPitch, _targetBgmPitch, rate * dt);
                ApplyBgmPitch();
            }

            ApplyBgmVolumes();
        }

        private void ApplyBgmVolumes()
        {
            float mod = _musicDuckScale * _pauseScale;
            float musicScale = _audioMixer == null ? _fallbackMusicLinear : 1f;
            float targetVol = _desiredBgmClip != null ? _desiredBgmBaseGain * mod * musicScale : 0f;

            float fadeIn = Mathf.Clamp01(_bgmBlend);
            float fadeOut = 1f - fadeIn;

            _activeBgmGainA = _bgmBActive ? targetVol * fadeOut : targetVol * fadeIn;
            _activeBgmGainB = _bgmBActive ? targetVol * fadeIn : targetVol * fadeOut;

            if (_bgmA != null) _bgmA.volume = _activeBgmGainA;
            if (_bgmB != null) _bgmB.volume = _activeBgmGainB;
        }

        private void ApplyBgmPitch()
        {
            if (_bgmA != null) _bgmA.pitch = _currentBgmPitch;
            if (_bgmB != null) _bgmB.pitch = _currentBgmPitch;
        }

        private void StepAmbienceGain()
        {
            if (_ambienceSource == null || _cueLibrary == null) return;
            float gain = _cueLibrary.ambienceGain;
            if (_desiredRaceState == RaceState.Paused)
            {
                gain *= 0.6f;
            }
            _ambienceSource.volume = ScaleEffectsGain(gain);
        }

        private void StepAiVoiceCapping()
        {
            if (_emitterCount <= 0) return;

            Transform listenerTf = _listenerTarget;
            if (listenerTf == null && Camera.main != null)
            {
                listenerTf = Camera.main.transform;
                _listenerTarget = listenerTf;
            }

            Vector3 listenerPos = listenerTf != null ? listenerTf.position : Vector3.zero;
            int aiCount = 0;

            for (int i = 0; i < _emitterCount; i++)
            {
                ScootyAudioEmitter emitter = _emitters[i];
                if (emitter == null) continue;

                if (!emitter.IsAI)
                {
                    emitter.SetVoiceAudible(true, 1f);
                    continue;
                }

                Vector3 delta = emitter.transform.position - listenerPos;
                _aiIndices[aiCount] = i;
                _aiDistSq[aiCount] = delta.sqrMagnitude;
                aiCount++;
            }

            // Zero-GC insertion sort on up to 16 AI emitters
            for (int i = 1; i < aiCount; i++)
            {
                float keyDist = _aiDistSq[i];
                int keyIdx = _aiIndices[i];
                int j = i - 1;
                while (j >= 0 && _aiDistSq[j] > keyDist)
                {
                    _aiDistSq[j + 1] = _aiDistSq[j];
                    _aiIndices[j + 1] = _aiIndices[j];
                    j--;
                }
                _aiDistSq[j + 1] = keyDist;
                _aiIndices[j + 1] = keyIdx;
            }

            float maxDistSq = MaxAiAudibleDistanceMeters * MaxAiAudibleDistanceMeters;
            for (int k = 0; k < aiCount; k++)
            {
                ScootyAudioEmitter aiEmitter = _emitters[_aiIndices[k]];
                if (aiEmitter == null) continue;

                float distSq = _aiDistSq[k];
                bool withinCap = k < MaxActiveAiEngineVoices && distSq <= maxDistSq;
                if (withinCap)
                {
                    float distNorm = Mathf.Clamp01(Mathf.Sqrt(distSq) / MaxAiAudibleDistanceMeters);
                    float distScale = 1f - distNorm * 0.65f;
                    aiEmitter.SetVoiceAudible(true, distScale);
                }
                else
                {
                    aiEmitter.SetVoiceAudible(false, 0f);
                }
            }
        }

        private void Play2DOneShot(AudioClip clip, float gain, float pitchScale)
        {
            EnsurePoolsCreated();
            if (_uiPool == null || _uiPool.Length == 0) return;

            AudioSource src = _uiPool[_uiPoolCursor];
            _uiPoolCursor = (_uiPoolCursor + 1) % _uiPool.Length;
            if (src == null) return;

            src.Stop();
            src.clip = clip;
            src.pitch = Mathf.Clamp(pitchScale, 0.5f, 2f);
            src.volume = ScaleEffectsGain(gain);
            src.Play();
        }

        private float ScaleEffectsGain(float normalizedGain)
        {
            float clamped = Mathf.Clamp(normalizedGain, 0f, 1.5f);
            return _audioMixer == null ? clamped * _fallbackEffectsLinear : clamped;
        }

        private void ApplyUserAudioSettings()
        {
            bool muted = GameSettingsManager.IsMuted;
            int musicPct = muted ? 0 : GameSettingsManager.MusicVolumePct;
            int effectsPct = muted ? 0 : GameSettingsManager.EffectsVolumePct;

            _fallbackMusicLinear = Mathf.Clamp01(musicPct / 100f);
            _fallbackEffectsLinear = Mathf.Clamp01(effectsPct / 100f);

            if (_audioMixer != null)
            {
                _audioMixer.SetFloat(ParamMusicVolume, GameSettingsManager.VolumePctToDecibels(musicPct));
                _audioMixer.SetFloat(ParamEffectsVolume, GameSettingsManager.VolumePctToDecibels(effectsPct));
            }

            ApplyBgmVolumes();
            StepAmbienceGain();
        }

        private void PushLowpassCutoff(float cutoffHz)
        {
            if (_audioMixer != null && _supportsLowpassParam)
            {
                if (!_audioMixer.SetFloat(ParamMusicLowpass, cutoffHz))
                {
                    _supportsLowpassParam = false;
                }
            }
        }

        private void ResolveMixerGroups()
        {
            if (_audioMixer == null)
            {
                _musicGroup = null;
                _sfxGroup = null;
                _ambienceGroup = null;
                return;
            }

            _musicGroup = FindFirstGroup("Master/Music");
            _sfxGroup = FindFirstGroup("Master/Effects/SFX");
            _ambienceGroup = FindFirstGroup("Master/Effects/Ambience");
        }

        private AudioMixerGroup FindFirstGroup(string path)
        {
            AudioMixerGroup[] groups = _audioMixer.FindMatchingGroups(path);
            return groups != null && groups.Length > 0 ? groups[0] : null;
        }

        private void EnsurePoolsCreated()
        {
            if (_poolsCreated) return;
            _poolsCreated = true;

            _bgmA = CreateChildAudioSource("BGM_Source_A", _musicGroup, loop: true, spatialBlend: 0f, 1f, 500f);
            _bgmB = CreateChildAudioSource("BGM_Source_B", _musicGroup, loop: true, spatialBlend: 0f, 1f, 500f);
            _ambienceSource = CreateChildAudioSource("Ambience_Source", _ambienceGroup, loop: true, spatialBlend: 0f, 1f, 500f);

            _uiPool = new AudioSource[UiPoolSize];
            for (int i = 0; i < UiPoolSize; i++)
            {
                _uiPool[i] = CreateChildAudioSource($"UI_Pool_{i}", _sfxGroup, loop: false, spatialBlend: 0f, 1f, 500f);
            }

            _spatialPool = new AudioSource[SpatialPoolSize];
            for (int i = 0; i < SpatialPoolSize; i++)
            {
                AudioSource src = CreateChildAudioSource($"Spatial_Pool_{i}", _sfxGroup, loop: false, spatialBlend: 1f, 4f, 55f);
                src.rolloffMode = AudioRolloffMode.Linear;
                src.dopplerLevel = 0.2f;
                _spatialPool[i] = src;
            }
        }

        private void ApplyPoolMixerGroups()
        {
            if (!_poolsCreated) return;

            if (_bgmA != null) _bgmA.outputAudioMixerGroup = _musicGroup;
            if (_bgmB != null) _bgmB.outputAudioMixerGroup = _musicGroup;
            if (_ambienceSource != null) _ambienceSource.outputAudioMixerGroup = _ambienceGroup;

            if (_uiPool != null)
            {
                for (int i = 0; i < _uiPool.Length; i++)
                {
                    if (_uiPool[i] != null) _uiPool[i].outputAudioMixerGroup = _sfxGroup;
                }
            }

            if (_spatialPool != null)
            {
                for (int i = 0; i < _spatialPool.Length; i++)
                {
                    if (_spatialPool[i] != null) _spatialPool[i].outputAudioMixerGroup = _sfxGroup;
                }
            }
        }

        private AudioSource CreateChildAudioSource(
            string childName,
            AudioMixerGroup group,
            bool loop,
            float spatialBlend,
            float minDist,
            float maxDist)
        {
            GameObject child = new GameObject(childName);
            child.transform.SetParent(transform, false);

            AudioSource src = child.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = spatialBlend;
            src.minDistance = minDist;
            src.maxDistance = maxDist;
            src.outputAudioMixerGroup = group;
            return src;
        }

        private bool IsTargetOnCollisionCooldown(int targetId, float now)
        {
            for (int i = 0; i < CollisionCooldownSlots; i++)
            {
                if (_collisionTargetIds[i] == targetId && (now - _collisionTimestamps[i]) < CollisionCooldownSeconds)
                {
                    return true;
                }
            }
            return false;
        }

        private void RecordCollisionTimestamp(int targetId, float now)
        {
            for (int i = 0; i < CollisionCooldownSlots; i++)
            {
                if (_collisionTargetIds[i] == targetId)
                {
                    _collisionTimestamps[i] = now;
                    return;
                }
            }

            _collisionTargetIds[_collisionWriteCursor] = targetId;
            _collisionTimestamps[_collisionWriteCursor] = now;
            _collisionWriteCursor = (_collisionWriteCursor + 1) % CollisionCooldownSlots;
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
