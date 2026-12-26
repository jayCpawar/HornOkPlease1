using System;
using System.Collections.Generic;
using KalyanRush.Core;
using KalyanRush.Presentation;
using KalyanRush.Presentation.Audio;
using KalyanRush.Presentation.Collectibles;
using KalyanRush.Presentation.VFX;
using KalyanRush.Simulation;
using TMPro;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace KalyanRush.Networking
{
    /// <summary>
    /// Networked scooty racer component for Distributed Authority (owner-authoritative).
    /// Local owner drives <see cref="ScootyMotor"/> with <see cref="LocalScootyInput"/> and pushes
    /// visual telemetry + metadata. Remote peers follow <see cref="NetworkTransform"/> kinematically
    /// with local physics/input/audio-listener disabled and show a floating name tag.
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    [RequireComponent(typeof(NetworkTransform))]
    [RequireComponent(typeof(Rigidbody))]
    public sealed class NetworkRacerAvatar : NetworkBehaviour
    {
        private static readonly List<NetworkRacerAvatar> s_activeAvatars = new List<NetworkRacerAvatar>(MultiplayerConstants.MaxPlayers);

        public static IReadOnlyList<NetworkRacerAvatar> ActiveAvatars => s_activeAvatars;
        public static NetworkRacerAvatar LocalAvatar { get; private set; }
        public static event Action OnActiveAvatarsChanged;
        public static event Action<NetworkRacerAvatar> OnAvatarMetadataChanged;
        public static event Action<NetworkRacerAvatar> OnAvatarDespawned;

        [Header("Floating Name Tag (Remote Players)")]
        [SerializeField] private Vector3 _nameTagLocalOffset = new Vector3(0f, 2.05f, 0f);
        [SerializeField] private float _nameTagFontSize = 3.2f;

        // Owner-writable state synced automatically under Distributed Authority.
        public readonly NetworkVariable<FixedString32Bytes> DisplayName = new NetworkVariable<FixedString32Bytes>(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<byte> ColorIndex = new NetworkVariable<byte>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<byte> SlotIndex = new NetworkVariable<byte>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<bool> IsFinished = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<float> FinishTimeSeconds = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<bool> IsBoostingVisual = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        private sealed class LockedInputProvider : IInputProvider
        {
            public static readonly LockedInputProvider Instance = new LockedInputProvider();
            public bool IsAIControlled => false;
            public ScootyInputState SampleInput() => default;
        }

        private Rigidbody _rigidbody;
        private ScootyMotor _motor;
        private ScootyView _view;
        private LocalScootyInput _localInput;
        private VehicleAppearanceController _appearance;
        private TextMeshPro _nameTag;
        private bool _isInputLocked = true;
        private float _telemetrySyncTimer;
        private SimulationRunner _simulationRunner;
        private Camera _sceneCamera;
        private ScootyVfxRig _vfxRig;
        private ScootyAudioEmitter _audioEmitter;

        public Rigidbody Body => _rigidbody;
        public ScootyMotor Motor => _motor;
        public ScootyView View => _view;
        public LocalScootyInput LocalInput => _localInput;
        public int RacerId => 100 + (int)(NetworkObjectId % 10000);
        public string ResolvedDisplayName => DisplayName.Value.Length > 0 ? DisplayName.Value.ToString() : (IsOwner ? "YOU" : $"RIDER-{SlotIndex.Value + 1}");
        public Color ResolvedBodyColor => MultiplayerConstants.GetRacerColor(ColorIndex.Value);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            s_activeAvatars.Clear();
            LocalAvatar = null;
            OnActiveAvatarsChanged = null;
            OnAvatarMetadataChanged = null;
            OnAvatarDespawned = null;
        }

        private void Awake()
        {
            _rigidbody = GetComponent<Rigidbody>();
            _motor = GetComponent<ScootyMotor>();
            _view = GetComponent<ScootyView>();
            _localInput = GetComponent<LocalScootyInput>();
            _appearance = GetComponent<VehicleAppearanceController>();
            _vfxRig = GetComponent<ScootyVfxRig>();
            _audioEmitter = GetComponent<ScootyAudioEmitter>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            _sceneCamera = Camera.main;

            if (!s_activeAvatars.Contains(this))
            {
                s_activeAvatars.Add(this);
            }

            DisplayName.OnValueChanged += HandleDisplayNameChanged;
            ColorIndex.OnValueChanged += HandleColorIndexChanged;
            IsBoostingVisual.OnValueChanged += HandleIsBoostingVisualChanged;

            if (IsOwner)
            {
                LocalAvatar = this;
                ConfigureAsLocalOwner();
            }
            else
            {
                ConfigureAsRemotePeer();
            }

            ApplyBodyColor(ColorIndex.Value);
            UpdateNameTagText();
            OnActiveAvatarsChanged?.Invoke();
        }

        public override void OnNetworkDespawn()
        {
            DisplayName.OnValueChanged -= HandleDisplayNameChanged;
            ColorIndex.OnValueChanged -= HandleColorIndexChanged;
            IsBoostingVisual.OnValueChanged -= HandleIsBoostingVisualChanged;

            s_activeAvatars.Remove(this);
            if (LocalAvatar == this)
            {
                LocalAvatar = null;
            }

            OnAvatarDespawned?.Invoke(this);
            OnActiveAvatarsChanged?.Invoke();
            base.OnNetworkDespawn();
        }

        private void Update()
        {
            if (!IsSpawned)
            {
                return;
            }

            if (IsOwner)
            {
                _telemetrySyncTimer += Time.deltaTime;
                if (_telemetrySyncTimer >= 0.1f && _motor != null)
                {
                    _telemetrySyncTimer = 0f;
                    bool boosting = _motor.Telemetry.IsBoosting;
                    if (IsBoostingVisual.Value != boosting)
                    {
                        IsBoostingVisual.Value = boosting;
                    }
                }
            }
            else if (_nameTag != null)
            {
                Camera cam = _sceneCamera != null ? _sceneCamera : Camera.main;
                if (cam != null)
                {
                    _sceneCamera = cam;
                    Transform tagTransform = _nameTag.transform;
                    tagTransform.rotation = Quaternion.LookRotation(tagTransform.position - cam.transform.position, Vector3.up);
                }
            }
        }

        public void SetOwnerMetadata(string displayName, int colorIndex, int slotIndex)
        {
            if (!IsOwner)
            {
                return;
            }

            string safeName = MultiplayerConstants.SanitizePlayerName(displayName, $"RIDER-{slotIndex + 1}");
            DisplayName.Value = new FixedString32Bytes(safeName);
            ColorIndex.Value = (byte)Mathf.Clamp(colorIndex, 0, MultiplayerConstants.RacerColors.Length - 1);
            SlotIndex.Value = (byte)Mathf.Clamp(slotIndex, 0, MultiplayerConstants.MaxPlayers - 1);
            IsFinished.Value = false;
            FinishTimeSeconds.Value = 0f;
            ApplyBodyColor(ColorIndex.Value);
            OnAvatarMetadataChanged?.Invoke(this);
        }

        public void SnapToPose(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
            if (_motor != null && IsOwner)
            {
                _motor.SyncPoseState(position, rotation);
            }
            if (_rigidbody != null)
            {
                bool wasKinematic = _rigidbody.isKinematic;
                _rigidbody.isKinematic = false;
                _rigidbody.position = position;
                _rigidbody.rotation = rotation;
                _rigidbody.linearVelocity = Vector3.zero;
                _rigidbody.angularVelocity = Vector3.zero;
                _rigidbody.isKinematic = !IsOwner || wasKinematic;
            }
        }

        public void SetInputLocked(bool locked)
        {
            if (!IsOwner)
            {
                return;
            }

            _isInputLocked = locked;

            if (_localInput != null)
            {
                if (_simulationRunner == null)
                {
                    _simulationRunner = FindFirstObjectByType<SimulationRunner>();
                }
                _localInput.Initialize(_simulationRunner, _motor);
                if (locked)
                {
                    _localInput.ClearTouchState();
                }
                _localInput.enabled = !locked;
            }

            if (_motor != null)
            {
                IScootyInput provider = locked
                    ? LockedInputProvider.Instance
                    : (_localInput != null ? (IScootyInput)_localInput : LockedInputProvider.Instance);
                _motor.Initialize(provider, _simulationRunner);
            }

            if (locked && _rigidbody != null && !_rigidbody.isKinematic)
            {
                Vector3 v = _rigidbody.linearVelocity;
                _rigidbody.linearVelocity = new Vector3(0f, Mathf.Min(0f, v.y), 0f);
                _rigidbody.angularVelocity = Vector3.zero;
            }
        }

        public void MarkLocalFinished(float finishTimeSeconds)
        {
            if (!IsOwner)
            {
                return;
            }

            IsFinished.Value = true;
            FinishTimeSeconds.Value = Mathf.Max(0f, finishTimeSeconds);
            SetInputLocked(true);
        }

        public void BindSceneCamera(Camera sceneCamera)
        {
            if (!IsOwner || _view == null)
            {
                return;
            }

            _sceneCamera = sceneCamera != null ? sceneCamera : Camera.main;
            _view.Initialize(_simulationRunner, _motor, _sceneCamera);
        }

        private void ConfigureAsLocalOwner()
        {
            gameObject.name = "LocalNetworkRacer";

            if (_rigidbody != null)
            {
                _rigidbody.isKinematic = false;
            }

            if (_localInput != null)
            {
                _localInput.Initialize(_simulationRunner, _motor);
                _localInput.enabled = !_isInputLocked;
            }

            if (_motor != null)
            {
                _motor.enabled = true;
                _motor.Initialize(_isInputLocked ? LockedInputProvider.Instance : (IScootyInput)_localInput, _simulationRunner);
            }

            if (_view != null)
            {
                _view.enabled = true;
                _view.Initialize(_simulationRunner, _motor, _sceneCamera);
            }

            ScootyCollectibleReceiver collectible = GetComponent<ScootyCollectibleReceiver>();
            if (collectible != null)
            {
                collectible.enabled = true;
                collectible.Configure(isPlayer: true, motor: _motor);
            }

            if (_audioEmitter == null) _audioEmitter = GetComponent<ScootyAudioEmitter>();
            if (_audioEmitter != null)
            {
                _audioEmitter.SetRemoteNetworkMode(false);
                _audioEmitter.Configure(false, _simulationRunner);
            }

            CollisionVfxRelay collisionRelay = GetComponent<CollisionVfxRelay>();
            if (collisionRelay != null)
            {
                collisionRelay.enabled = true;
                collisionRelay.Configure(false, _simulationRunner);
            }

            if (_vfxRig == null) _vfxRig = GetComponent<ScootyVfxRig>();
            if (_vfxRig != null)
            {
                _vfxRig.SetRemoteNetworkMode(false);
                _vfxRig.Configure(false, _simulationRunner);
            }

            if (_nameTag != null)
            {
                _nameTag.gameObject.SetActive(false);
            }
        }

        private void ConfigureAsRemotePeer()
        {
            gameObject.name = $"RemoteRacer_{OwnerClientId}";

            // Disable local controls, duplicate listeners, and local physics so NetworkTransform drives pose smoothly.
            if (_localInput != null)
            {
                _localInput.enabled = false;
            }

            if (_motor != null)
            {
                _motor.enabled = false;
            }

            if (_rigidbody != null)
            {
                _rigidbody.useGravity = false;
                _rigidbody.isKinematic = true;
            }

            AudioListener[] listeners = GetComponentsInChildren<AudioListener>(true);
            for (int i = 0; i < listeners.Length; i++)
            {
                if (listeners[i] != null) listeners[i].enabled = false;
            }

            Camera[] cameras = GetComponentsInChildren<Camera>(true);
            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] != null) cameras[i].enabled = false;
            }

            if (_view != null)
            {
                // Detach chase camera so remote peers never hijack Camera.main.
                _view.Initialize(_simulationRunner, null, chaseCamera: null);
                _view.enabled = false;
            }

            ScootyCollectibleReceiver collectible = GetComponent<ScootyCollectibleReceiver>();
            if (collectible != null)
            {
                collectible.Configure(isPlayer: false, motor: null);
                collectible.enabled = false;
            }

            CollisionVfxRelay collisionRelay = GetComponent<CollisionVfxRelay>();
            if (collisionRelay != null)
            {
                collisionRelay.Configure(true, _simulationRunner);
                collisionRelay.enabled = false;
            }

            if (_vfxRig == null) _vfxRig = GetComponent<ScootyVfxRig>();
            if (_vfxRig != null)
            {
                _vfxRig.Configure(true, _simulationRunner);
                _vfxRig.SetRemoteNetworkMode(true);
                _vfxRig.SetRemoteBoosting(IsBoostingVisual.Value);
            }

            if (_audioEmitter == null) _audioEmitter = GetComponent<ScootyAudioEmitter>();
            if (_audioEmitter != null)
            {
                _audioEmitter.Configure(true, _simulationRunner);
                _audioEmitter.SetRemoteNetworkMode(true);
                _audioEmitter.SetRemoteBoosting(IsBoostingVisual.Value);
            }

            EnsureNameTag();
        }

        private void EnsureNameTag()
        {
            if (_nameTag != null)
            {
                _nameTag.gameObject.SetActive(true);
                return;
            }

            GameObject tagGo = new GameObject("RemoteNameTag");
            tagGo.transform.SetParent(transform, false);
            tagGo.transform.localPosition = _nameTagLocalOffset;

            _nameTag = tagGo.AddComponent<TextMeshPro>();
            _nameTag.alignment = TextAlignmentOptions.Center;
            _nameTag.fontSize = _nameTagFontSize;
            _nameTag.fontStyle = FontStyles.Bold;
            _nameTag.color = new Color32(0xE6, 0xD5, 0xB8, 0xFF);
            _nameTag.outlineWidth = 0.22f;
            _nameTag.outlineColor = new Color32(0x12, 0x16, 0x1C, 0xFF);
            _nameTag.textWrappingMode = TextWrappingModes.NoWrap;
            _nameTag.rectTransform.sizeDelta = new Vector2(6f, 1.2f);
        }

        private void HandleDisplayNameChanged(FixedString32Bytes previousValue, FixedString32Bytes newValue)
        {
            UpdateNameTagText();
            OnAvatarMetadataChanged?.Invoke(this);
        }

        private void HandleColorIndexChanged(byte previousValue, byte newValue)
        {
            ApplyBodyColor(newValue);
            UpdateNameTagText();
            OnAvatarMetadataChanged?.Invoke(this);
        }

        private void HandleIsBoostingVisualChanged(bool previousValue, bool newValue)
        {
            if (IsOwner)
            {
                return;
            }

            if (_vfxRig != null)
            {
                _vfxRig.SetRemoteBoosting(newValue);
            }

            if (_audioEmitter != null)
            {
                _audioEmitter.SetRemoteBoosting(newValue);
            }
        }

        private void UpdateNameTagText()
        {
            if (_nameTag != null)
            {
                _nameTag.text = ResolvedDisplayName;
                _nameTag.color = ResolvedBodyColor;
            }
        }

        private void ApplyBodyColor(byte colorIndex)
        {
            if (_appearance == null)
            {
                _appearance = GetComponent<VehicleAppearanceController>();
            }

            if (_appearance == null)
            {
                return;
            }

            Color paint = MultiplayerConstants.GetRacerColor(colorIndex);
            _appearance.ApplyBodyColor(paint);
        }
    }
}
