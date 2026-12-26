using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KalyanRush.Core;
using KalyanRush.Presentation;
using KalyanRush.Presentation.Collectibles;
using KalyanRush.Presentation.Economy;
using KalyanRush.Presentation.Polish;
using KalyanRush.Presentation.VFX;
using KalyanRush.Simulation;
using Unity.Netcode;
using UnityEngine;

namespace KalyanRush.Networking
{
    /// <summary>
    /// Coordinates synchronized 5-9 player multiplayer races using <see cref="MultiplayerSessionService"/>
    /// session properties for race start/countdown/slot order and <see cref="NetworkRacerAvatar"/>
    /// for Relay WebSockets (ClientServer) or Distributed Authority gameplay sync inside 02_KalyanLoop.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MultiplayerRaceCoordinator : MonoBehaviour, ITickable
    {
        [Header("Core Dependencies")]
        [SerializeField] private MultiplayerSessionService _sessionService;
        [SerializeField] private NetworkManager _networkManager;
        [SerializeField] private GameObject _networkRacerPrefab;
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private RaceStateManager _raceStateManager;
        [SerializeField] private LapTracker _lapTracker;
        [SerializeField] private StartingPositionArea _startingPosition;
        [SerializeField] private BakedSplineAsset _bakedSpline;

        [Header("Single-Player Vehicle To Hide During MP")]
        [SerializeField] private GameObject _singlePlayerScooty;

        private bool _isRegistered;
        private bool _isRaceSessionActive;
        private bool _isCountdownRunning;
        private bool _hasRaceStarted;
        private bool _localAvatarConfiguredForCurrentRace;
        private bool _isTransitioningRoomState;
        private long _countdownTargetUtcMs;
        private int _lastCountdownSecond = -1;
        private int _activeLapCount = MultiplayerConstants.DefaultLapCount;
        private string _lastAppliedRaceState = string.Empty;
        private long _lastAppliedStartUtcMs;
        private NetworkRacerAvatar _localSpawnedAvatar;
        private ulong _lastConfiguredLocalAvatarNetId;
        private ulong _retiredLocalAvatarNetworkObjectId;
        private Camera _mainCamera;

        // Cached player-dependent scene systems (rebound MP <-> SP)
        private RaceContextProvider _raceContextProvider;
        private RaceCameraDirector _cameraDirector;
        private GameFeelController _gameFeelController;
        private NearMissDetector _nearMissDetector;
        private BoostSpeedLinesOverlay _boostSpeedLinesOverlay;
        private RacingVfxController _racingVfxController;
        private MinimapController _minimapController;
        private RaceCoinCalculator _coinCalculator;
        private GameSettingsApplier _settingsApplier;
        private WebBridge _webBridge;
        private TouchSteerZone _touchSteerZone;
        private TouchForwardBoostButton _touchForwardButton;
        private TouchBackDriftButton _touchBackButton;

        // Pre-allocated buffers (zero-GC in Tick and despawn)
        private readonly List<NetworkRacerAvatar> _tempDespawnBuffer = new List<NetworkRacerAvatar>(MultiplayerConstants.MaxPlayers);
        private readonly NetworkRacerAvatar[] _minimapAvatars = new NetworkRacerAvatar[MultiplayerConstants.MaxPlayers];
        private readonly int[] _minimapMarkerHandles = new int[MultiplayerConstants.MaxPlayers];
        private bool _minimapHandlesInitialized;

        public bool IsMultiplayerRaceActive => _isRaceSessionActive;
        public event Action OnMultiplayerRaceStarted;
        public event Action OnMultiplayerReturnedToLobby;

        private void Awake()
        {
            InitializeMinimapBuffers();
            ResolveDependencies();
        }

        private void OnEnable()
        {
            InitializeMinimapBuffers();
            ResolveDependencies();
            RegisterWithRunner();
            SubscribeEvents();
        }

        private void OnDisable()
        {
            UnregisterFromRunner();
            UnsubscribeEvents();
        }

        public void Tick(float dt)
        {
            if (_isRaceSessionActive)
            {
                UpdateMultiplayerMinimapPositions();
            }

            if (!_isCountdownRunning)
            {
                return;
            }

            long nowUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long remainingMs = _countdownTargetUtcMs - nowUtcMs;

            if (remainingMs > 0L)
            {
                int sec = Mathf.Clamp(Mathf.CeilToInt(remainingMs / 1000f), 1, MultiplayerConstants.CountdownSeconds);
                if (sec != _lastCountdownSecond)
                {
                    _lastCountdownSecond = sec;
                    if (_raceStateManager != null)
                    {
                        _raceStateManager.EmitMultiplayerCountdownTick(sec);
                    }
                }
                return;
            }

            // Countdown hit zero -> GO!
            _isCountdownRunning = false;
            _hasRaceStarted = true;
            _lastCountdownSecond = 0;

            ConfigureLocalAvatarIfReady();
            RefreshLapTrackerRegistrations();
            RefreshRaceContextRegistrations();

            if (_localSpawnedAvatar != null)
            {
                _localSpawnedAvatar.SetInputLocked(false);
            }

            if (_raceStateManager != null)
            {
                _raceStateManager.BeginMultiplayerRacing();
            }

            OnMultiplayerRaceStarted?.Invoke();
        }

        /// <summary>
        /// Called by Session Owner's "START RACE" button inside the room lobby.
        /// Publishes ordered grid slots and a UTC-synced countdown timestamp to all 5-9 clients.
        /// </summary>
        public async Task<bool> HostStartRaceAsync(int lapCount)
        {
            if (_sessionService == null || !_sessionService.IsInRoom || !_sessionService.IsSessionOwner)
            {
                return false;
            }

            int clampedLaps = (lapCount == 1 || lapCount == 3 || lapCount == 5)
                ? lapCount
                : MultiplayerConstants.DefaultLapCount;

            string slotOrderCsv = _sessionService.BuildSlotOrderCsv();
            _sessionService.SetRaceLocked(true);
            await _sessionService.SetRoomLockedAsync(true);
            if (this == null)
            {
                return false;
            }

            long startUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                              + MultiplayerConstants.CountdownSeconds * 1000L
                              + MultiplayerConstants.CountdownSyncLeadMs;

            bool published = await _sessionService.SetRaceStatePropertiesAsync(
                MultiplayerConstants.RaceStateCountdown,
                clampedLaps,
                startUtcMs,
                slotOrderCsv);

            if (this == null)
            {
                return false;
            }

            if (!published)
            {
                _sessionService.SetRaceLocked(false);
                await _sessionService.SetRoomLockedAsync(false);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Returns from an active or finished multiplayer race cleanly back to single-player Home.
        /// </summary>
        public async Task ExitMultiplayerToHomeAsync()
        {
            _lastConfiguredLocalAvatarNetId = 0;
            _retiredLocalAvatarNetworkObjectId = 0;
            CleanupMultiplayerRaceObjects();

            if (_sessionService != null && _sessionService.IsInRoom)
            {
                if (_sessionService.IsSessionOwner)
                {
                    _sessionService.SetRaceLocked(false);
                    await _sessionService.SetRoomLockedAsync(false);
                }

                if (this == null)
                {
                    return;
                }

                await _sessionService.LeaveRoomAsync();
            }

            if (this == null)
            {
                return;
            }

            RestoreSinglePlayerScooty();

            if (_raceStateManager != null)
            {
                _raceStateManager.ReturnToHome();
            }

            OnMultiplayerReturnedToLobby?.Invoke();
        }

        private async void HandleMultiplayerRestartRequested()
        {
            if (_isTransitioningRoomState)
            {
                return;
            }

            _isTransitioningRoomState = true;
            try
            {
                if (_sessionService == null || !_sessionService.IsInRoom)
                {
                    await ExitMultiplayerToHomeAsync();
                    return;
                }

                if (_sessionService.IsSessionOwner)
                {
                    await HostStartRaceAsync(_activeLapCount);
                }
                else
                {
                    // Non-host waits for host to start the next race; return cleanly to lobby without despawning replicated objects.
                    CleanupMultiplayerRaceObjects();
                    RestoreSinglePlayerScooty();
                    if (_raceStateManager != null && _raceStateManager.CurrentState != RaceState.Home)
                    {
                        _raceStateManager.ReturnToHome();
                    }
                    OnMultiplayerReturnedToLobby?.Invoke();
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MultiplayerRaceCoordinator] Restart error: {ex.Message}");
            }
            finally
            {
                if (this != null)
                {
                    _isTransitioningRoomState = false;
                }
            }
        }

        private async void HandleMultiplayerHomeRequested()
        {
            if (_isTransitioningRoomState)
            {
                return;
            }

            _isTransitioningRoomState = true;
            try
            {
                await ExitMultiplayerToHomeAsync();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MultiplayerRaceCoordinator] Home exit error: {ex.Message}");
            }
            finally
            {
                if (this != null)
                {
                    _isTransitioningRoomState = false;
                }
            }
        }

        /// <summary>
        /// Returns all room members from a finished race back to the room lobby without disconnecting.
        /// </summary>
        public async Task<bool> ReturnRoomToLobbyAsync()
        {
            if (_sessionService == null || !_sessionService.IsInRoom || !_sessionService.IsSessionOwner)
            {
                return false;
            }

            _sessionService.SetRaceLocked(false);
            await _sessionService.SetRoomLockedAsync(false);
            if (this == null)
            {
                return false;
            }

            return await _sessionService.SetRaceStatePropertiesAsync(
                MultiplayerConstants.RaceStateLobby,
                _activeLapCount,
                0L,
                _sessionService.BuildSlotOrderCsv());
        }

        private void HandleRaceStateUpdated(RoomRaceStateSnapshot snapshot)
        {
            if (snapshot.RaceState == MultiplayerConstants.RaceStateCountdown)
            {
                if (_lastAppliedRaceState == MultiplayerConstants.RaceStateCountdown
                    && _lastAppliedStartUtcMs == snapshot.StartUtcMs)
                {
                    return;
                }

                _lastAppliedRaceState = snapshot.RaceState;
                _lastAppliedStartUtcMs = snapshot.StartUtcMs;
                BeginLocalCountdownSequence(snapshot);
            }
            else if (snapshot.RaceState == MultiplayerConstants.RaceStateLobby)
            {
                _lastAppliedRaceState = snapshot.RaceState;
                _lastAppliedStartUtcMs = 0L;
                if (_isRaceSessionActive)
                {
                    CleanupMultiplayerRaceObjects();
                    RestoreSinglePlayerScooty();
                    if (_raceStateManager != null && _raceStateManager.CurrentState != RaceState.Home)
                    {
                        _raceStateManager.ReturnToHome();
                    }
                    OnMultiplayerReturnedToLobby?.Invoke();
                }
            }
        }

        private void BeginLocalCountdownSequence(RoomRaceStateSnapshot snapshot)
        {
            ResolveDependencies();

            bool isClientServer = _sessionService == null || _sessionService.TopologyMode != MultiplayerTopologyMode.DistributedAuthority;
            NetworkRacerAvatar activeLocal = _localSpawnedAvatar != null ? _localSpawnedAvatar : NetworkRacerAvatar.LocalAvatar;
            if (isClientServer
                && _lastConfiguredLocalAvatarNetId != 0
                && activeLocal != null
                && activeLocal.IsSpawned
                && activeLocal.NetworkObjectId == _lastConfiguredLocalAvatarNetId)
            {
                _retiredLocalAvatarNetworkObjectId = _lastConfiguredLocalAvatarNetId;
            }
            else if (!isClientServer)
            {
                _retiredLocalAvatarNetworkObjectId = 0;
            }

            _activeLapCount = snapshot.LapCount;
            _countdownTargetUtcMs = snapshot.StartUtcMs;
            _isRaceSessionActive = true;
            _isCountdownRunning = true;
            _hasRaceStarted = false;
            _localAvatarConfiguredForCurrentRace = false;
            _localSpawnedAvatar = null;
            _lastCountdownSecond = MultiplayerConstants.CountdownSeconds + 1;

            ClearMultiplayerMinimapMarkers();

            if (_singlePlayerScooty != null)
            {
                _singlePlayerScooty.SetActive(false);
            }

            if (CurrencyManager.Instance != null)
            {
                CurrencyManager.Instance.ResetSessionCoins();
            }

            TrackPickupScanner.RespawnAllItems();

            if (_lapTracker != null)
            {
                _lapTracker.SetSpline(_bakedSpline);
                _lapTracker.ResetTracker(_activeLapCount);
                _lapTracker.ClearWrongWay();
            }

            if (_raceContextProvider != null)
            {
                _raceContextProvider.ResetRaceContext();
            }

            if (_raceStateManager != null)
            {
                _raceStateManager.SetMultiplayerMode(true);
            }

            SpawnOrResetRaceAvatars();
            ConfigureLocalAvatarIfReady();
            RefreshLapTrackerRegistrations();
            RefreshRaceContextRegistrations();
            SyncMultiplayerMinimapMarkers();

            if (_raceStateManager != null)
            {
                _raceStateManager.BeginMultiplayerCountdown(_activeLapCount, MultiplayerConstants.CountdownSeconds);
            }
        }

        private void SpawnOrResetRaceAvatars()
        {
            if (_sessionService == null || _networkManager == null || !_networkManager.IsListening)
            {
                Debug.LogWarning("[MultiplayerRaceCoordinator] NetworkManager is not listening yet; cannot spawn racer.");
                return;
            }

            if (_sessionService.TopologyMode == MultiplayerTopologyMode.RelayWebSockets
                && _networkManager.NetworkConfig != null
                && _networkManager.NetworkConfig.NetworkTopology == NetworkTopologyTypes.ClientServer)
            {
                if (_networkManager.IsServer)
                {
                    DespawnAllServerAvatars();
                    var clientIds = _networkManager.ConnectedClientsIds;
                    for (int i = 0; i < clientIds.Count; i++)
                    {
                        ulong clientId = clientIds[i];
                        int slotIndex = ResolveSlotIndexForClient(clientId, i);
                        SpawnAvatarForClient(clientId, slotIndex);
                    }
                }
                return;
            }

            // DistributedAuthority fallback: client spawns/resets its own local player object.
            SpawnOrResetDistributedAuthorityLocalAvatar();
        }

        private void SpawnOrResetDistributedAuthorityLocalAvatar()
        {
            int slotIndex = _sessionService.GetAssignedSlotForPlayer(_sessionService.LocalPlayerId);
            ComputeGridPose(slotIndex, out Vector3 spawnPos, out Quaternion spawnRot);

            if (_localSpawnedAvatar == null)
            {
                _localSpawnedAvatar = NetworkRacerAvatar.LocalAvatar;
            }

            if (_localSpawnedAvatar == null && _networkRacerPrefab != null)
            {
                GameObject instance = Instantiate(_networkRacerPrefab, spawnPos, spawnRot);
                NetworkObject netObj = instance.GetComponent<NetworkObject>();
                if (netObj != null)
                {
                    netObj.SpawnAsPlayerObject(_networkManager.LocalClientId, destroyWithScene: false);
                    _localSpawnedAvatar = instance.GetComponent<NetworkRacerAvatar>();
                }
                else
                {
                    Debug.LogError("[MultiplayerRaceCoordinator] Scooty_NetworkRacer prefab is missing NetworkObject!");
                    Destroy(instance);
                }
            }
        }

        private void SpawnAvatarForClient(ulong clientId, int slotIndex)
        {
            if (_networkManager == null || !_networkManager.IsServer || _networkRacerPrefab == null)
            {
                return;
            }

            if (HasSpawnedAvatarForClient(clientId))
            {
                return;
            }

            ComputeGridPose(slotIndex, out Vector3 spawnPos, out Quaternion spawnRot);
            GameObject instance = Instantiate(_networkRacerPrefab, spawnPos, spawnRot);
            NetworkObject netObj = instance.GetComponent<NetworkObject>();
            if (netObj == null)
            {
                Debug.LogError("[MultiplayerRaceCoordinator] Scooty_NetworkRacer prefab is missing NetworkObject!");
                Destroy(instance);
                return;
            }

            netObj.SpawnAsPlayerObject(clientId, destroyWithScene: false);
            if (clientId == _networkManager.LocalClientId)
            {
                _localSpawnedAvatar = instance.GetComponent<NetworkRacerAvatar>();
            }
        }

        private bool HasSpawnedAvatarForClient(ulong clientId)
        {
            var avatars = NetworkRacerAvatar.ActiveAvatars;
            for (int i = 0; i < avatars.Count; i++)
            {
                NetworkRacerAvatar avatar = avatars[i];
                if (avatar != null && avatar.IsSpawned && avatar.OwnerClientId == clientId)
                {
                    return true;
                }
            }

            return false;
        }

        private int ResolveSlotIndexForClient(ulong clientId, int fallbackIndex)
        {
            if (_sessionService != null && _sessionService.TryGetPlayerIdForClient(clientId, out string playerId) && !string.IsNullOrEmpty(playerId))
            {
                return _sessionService.GetAssignedSlotForPlayer(playerId);
            }

            return Mathf.Clamp(fallbackIndex, 0, MultiplayerConstants.MaxPlayers - 1);
        }

        private void ConfigureLocalAvatarIfReady()
        {
            if (!_isRaceSessionActive || _localAvatarConfiguredForCurrentRace)
            {
                return;
            }

            NetworkRacerAvatar candidate = _localSpawnedAvatar != null ? _localSpawnedAvatar : NetworkRacerAvatar.LocalAvatar;
            if (candidate == null || !candidate.IsSpawned)
            {
                return;
            }

            if (_retiredLocalAvatarNetworkObjectId != 0 && candidate.NetworkObjectId == _retiredLocalAvatarNetworkObjectId)
            {
                return;
            }

            if (_retiredLocalAvatarNetworkObjectId != 0 && candidate.NetworkObjectId != _retiredLocalAvatarNetworkObjectId)
            {
                _retiredLocalAvatarNetworkObjectId = 0;
            }

            _localSpawnedAvatar = candidate;
            _localAvatarConfiguredForCurrentRace = true;
            _lastConfiguredLocalAvatarNetId = candidate.NetworkObjectId;

            int slotIndex = _sessionService != null
                ? _sessionService.GetAssignedSlotForPlayer(_sessionService.LocalPlayerId)
                : 0;
            int colorIndex = _sessionService != null
                ? _sessionService.GetAssignedColorForPlayer(_sessionService.LocalPlayerId)
                : 0;
            string localName = _sessionService != null ? _sessionService.LocalPlayerName : "YOU";

            ComputeGridPose(slotIndex, out Vector3 spawnPos, out Quaternion spawnRot);

            _localSpawnedAvatar.SetOwnerMetadata(localName, colorIndex, slotIndex);
            _localSpawnedAvatar.SnapToPose(spawnPos, spawnRot);
            if (_localSpawnedAvatar.Motor != null)
            {
                _localSpawnedAvatar.Motor.SetBakedSpline(_bakedSpline);
                _localSpawnedAvatar.Motor.ResetBoostToEmpty();
            }
            _localSpawnedAvatar.SetInputLocked(!_hasRaceStarted);
            _localSpawnedAvatar.BindSceneCamera(_mainCamera != null ? _mainCamera : Camera.main);

            RebindSceneSystemsToPlayer(_localSpawnedAvatar);
        }

        private void HandleServerClientConnected(ulong clientId)
        {
            if (!_isRaceSessionActive || _networkManager == null || !_networkManager.IsServer)
            {
                return;
            }

            if (_sessionService == null || _sessionService.TopologyMode != MultiplayerTopologyMode.RelayWebSockets)
            {
                return;
            }

            int fallbackIndex = _networkManager.ConnectedClientsIds != null ? Mathf.Max(0, _networkManager.ConnectedClientsIds.Count - 1) : 0;
            int slotIndex = ResolveSlotIndexForClient(clientId, fallbackIndex);
            SpawnAvatarForClient(clientId, slotIndex);
        }

        private void RefreshLapTrackerRegistrations()
        {
            if (_lapTracker == null)
            {
                return;
            }

            var avatars = NetworkRacerAvatar.ActiveAvatars;
            for (int i = 0; i < avatars.Count; i++)
            {
                NetworkRacerAvatar avatar = avatars[i];
                if (avatar == null || !avatar.IsSpawned)
                {
                    continue;
                }

                _lapTracker.RegisterRacer(
                    racerId: avatar.RacerId,
                    displayName: avatar.ResolvedDisplayName,
                    bodyColor: avatar.ResolvedBodyColor,
                    isPlayer: avatar.IsOwner,
                    racerTransform: avatar.transform,
                    rb: avatar.Body);
            }
        }

        private void RefreshRaceContextRegistrations()
        {
            if (_raceContextProvider == null)
            {
                return;
            }

            var avatars = NetworkRacerAvatar.ActiveAvatars;
            for (int i = 0; i < avatars.Count; i++)
            {
                NetworkRacerAvatar avatar = avatars[i];
                if (avatar == null || !avatar.IsSpawned)
                {
                    continue;
                }

                _raceContextProvider.RegisterRacer(
                    racerId: avatar.RacerId,
                    isPlayer: avatar.IsOwner,
                    racerTransform: avatar.transform,
                    rb: avatar.Body,
                    motor: avatar.Motor,
                    archetypeIndex: avatar.SlotIndex.Value);
            }
        }

        private void HandleActiveAvatarsChanged()
        {
            if (!_isRaceSessionActive)
            {
                return;
            }

            ConfigureLocalAvatarIfReady();
            RefreshLapTrackerRegistrations();
            RefreshRaceContextRegistrations();
            SyncMultiplayerMinimapMarkers();
        }

        private void HandleAvatarMetadataChanged(NetworkRacerAvatar avatar)
        {
            if (!_isRaceSessionActive || avatar == null || !avatar.IsSpawned)
            {
                return;
            }

            if (_lapTracker != null)
            {
                _lapTracker.UpdateRacerMetadata(avatar.RacerId, avatar.ResolvedDisplayName, avatar.ResolvedBodyColor);
            }

            if (_minimapController != null && !avatar.IsOwner)
            {
                for (int i = 0; i < _minimapAvatars.Length; i++)
                {
                    if (_minimapAvatars[i] == avatar && _minimapMarkerHandles[i] >= 0)
                    {
                        _minimapController.UpdateMarkerColor(_minimapMarkerHandles[i], avatar.ResolvedBodyColor);
                        break;
                    }
                }
            }
        }

        private void HandleAvatarDespawned(NetworkRacerAvatar avatar)
        {
            if (avatar == null)
            {
                return;
            }

            if (avatar.NetworkObjectId == _retiredLocalAvatarNetworkObjectId)
            {
                _retiredLocalAvatarNetworkObjectId = 0;
            }

            if (avatar.NetworkObjectId == _lastConfiguredLocalAvatarNetId)
            {
                _lastConfiguredLocalAvatarNetId = 0;
            }

            if (_localSpawnedAvatar == avatar || avatar.IsOwner)
            {
                _localSpawnedAvatar = null;
                _localAvatarConfiguredForCurrentRace = false;
            }

            if (_lapTracker != null)
            {
                _lapTracker.UnregisterRacer(avatar.RacerId);
            }

            if (_raceContextProvider != null)
            {
                _raceContextProvider.UnregisterRacer(avatar.RacerId);
            }

            UnregisterMinimapMarkerForAvatar(avatar);
        }

        private void HandlePlayerFinished(int finalRank)
        {
            if (!_isRaceSessionActive || _localSpawnedAvatar == null || _lapTracker == null)
            {
                return;
            }

            _localSpawnedAvatar.MarkLocalFinished(_lapTracker.RaceElapsedTime);
        }

        private void HandleRoomLeft()
        {
            _lastAppliedRaceState = string.Empty;
            _lastAppliedStartUtcMs = 0L;
            _lastConfiguredLocalAvatarNetId = 0;
            _retiredLocalAvatarNetworkObjectId = 0;
            CleanupMultiplayerRaceObjects();
            RestoreSinglePlayerScooty();

            if (_raceStateManager != null && _raceStateManager.CurrentState != RaceState.Home)
            {
                _raceStateManager.ReturnToHome();
            }
        }

        private void DespawnAllServerAvatars()
        {
            if (_networkManager == null || !_networkManager.IsServer)
            {
                return;
            }

            _tempDespawnBuffer.Clear();
            var avatars = NetworkRacerAvatar.ActiveAvatars;
            for (int i = 0; i < avatars.Count; i++)
            {
                if (avatars[i] != null)
                {
                    _tempDespawnBuffer.Add(avatars[i]);
                }
            }

            for (int i = 0; i < _tempDespawnBuffer.Count; i++)
            {
                NetworkRacerAvatar avatar = _tempDespawnBuffer[i];
                if (avatar == null) continue;
                NetworkObject netObj = avatar.GetComponent<NetworkObject>();
                if (netObj != null && netObj.IsSpawned)
                {
                    netObj.Despawn(destroy: true);
                }
            }
            _tempDespawnBuffer.Clear();
        }

        private void CleanupMultiplayerRaceObjects()
        {
            _isRaceSessionActive = false;
            _isCountdownRunning = false;
            _hasRaceStarted = false;
            _localAvatarConfiguredForCurrentRace = false;

            ClearMultiplayerMinimapMarkers();

            bool isListening = _networkManager != null && _networkManager.IsListening;
            bool isServer = isListening && _networkManager.IsServer;
            bool isDistributedAuthority = _networkManager != null
                && _networkManager.NetworkConfig != null
                && _networkManager.NetworkConfig.NetworkTopology == NetworkTopologyTypes.DistributedAuthority;

            if (isServer)
            {
                DespawnAllServerAvatars();
            }
            else if (isDistributedAuthority && isListening && _localSpawnedAvatar != null && _localSpawnedAvatar.IsOwner)
            {
                NetworkObject netObj = _localSpawnedAvatar.GetComponent<NetworkObject>();
                if (netObj != null && netObj.IsSpawned)
                {
                    netObj.Despawn(destroy: true);
                }
            }
            else if (!isListening && _localSpawnedAvatar != null)
            {
                NetworkObject netObj = _localSpawnedAvatar.GetComponent<NetworkObject>();
                if (netObj == null || !netObj.IsSpawned)
                {
                    Destroy(_localSpawnedAvatar.gameObject);
                }
            }

            _localSpawnedAvatar = null;

            if (_lapTracker != null)
            {
                _lapTracker.ResetTracker(_activeLapCount);
                _lapTracker.ClearWrongWay();
            }

            if (_raceContextProvider != null)
            {
                _raceContextProvider.ResetRaceContext();
            }

            if (_raceStateManager != null)
            {
                _raceStateManager.SetMultiplayerMode(false);
            }
        }

        private void RebindSceneSystemsToPlayer(NetworkRacerAvatar localAvatar)
        {
            if (localAvatar == null)
            {
                return;
            }

            ResolveDependencies();

            Transform t = localAvatar.transform;
            Rigidbody rb = localAvatar.Body;
            ScootyMotor motor = localAvatar.Motor;
            ScootyView view = localAvatar.View;
            LocalScootyInput input = localAvatar.LocalInput;
            Transform visualPivot = view != null && view.VisualPivot != null ? view.VisualPivot : t;

            if (_raceStateManager != null)
            {
                _raceStateManager.BindActivePlayer(t, rb, motor, input);
            }
            if (_cameraDirector != null)
            {
                _cameraDirector.BindPlayerTarget(t, view);
            }
            if (_gameFeelController != null)
            {
                _gameFeelController.BindPlayerTarget(t, visualPivot, localAvatar.RacerId);
            }
            if (_nearMissDetector != null)
            {
                _nearMissDetector.BindPlayerTarget(t, rb, localAvatar.RacerId);
            }
            if (_boostSpeedLinesOverlay != null)
            {
                _boostSpeedLinesOverlay.BindPlayerMotor(motor);
            }
            if (_racingVfxController != null)
            {
                _racingVfxController.BindPlayerAnchor(t);
            }
            if (_minimapController != null)
            {
                _minimapController.BindPlayerTarget(t, motor);
            }
            if (_coinCalculator != null)
            {
                _coinCalculator.BindPlayerMotor(motor);
            }
            if (_webBridge != null)
            {
                _webBridge.BindLocalInput(input);
            }
            if (_settingsApplier != null)
            {
                _settingsApplier.BindPlayerTargets(view, input);
            }
            if (_touchSteerZone != null)
            {
                _touchSteerZone.BindInput(input);
            }
            if (_touchForwardButton != null)
            {
                _touchForwardButton.BindInput(input, motor);
            }
            if (_touchBackButton != null)
            {
                _touchBackButton.BindInput(input, motor);
            }
        }

        private void RestoreSinglePlayerScooty()
        {
            ResolveDependencies();
            ClearMultiplayerMinimapMarkers();

            if (_raceStateManager != null)
            {
                _raceStateManager.RestoreDefaultPlayer();
            }

            if (_singlePlayerScooty != null)
            {
                _singlePlayerScooty.SetActive(true);

                Transform t = _singlePlayerScooty.transform;
                Rigidbody rb = _singlePlayerScooty.GetComponent<Rigidbody>();
                ScootyMotor spMotor = _singlePlayerScooty.GetComponent<ScootyMotor>();
                ScootyView spView = _singlePlayerScooty.GetComponent<ScootyView>();
                LocalScootyInput spInput = _singlePlayerScooty.GetComponent<LocalScootyInput>();
                Transform visualPivot = spView != null && spView.VisualPivot != null ? spView.VisualPivot : t;

                if (_raceStateManager != null && spMotor != null)
                {
                    _raceStateManager.BindActivePlayer(t, rb, spMotor, spInput);
                }
                if (_cameraDirector != null)
                {
                    _cameraDirector.BindPlayerTarget(t, spView);
                }
                if (_gameFeelController != null)
                {
                    _gameFeelController.BindPlayerTarget(t, visualPivot, 0);
                }
                if (_nearMissDetector != null)
                {
                    _nearMissDetector.BindPlayerTarget(t, rb, 0);
                }
                if (_boostSpeedLinesOverlay != null)
                {
                    _boostSpeedLinesOverlay.BindPlayerMotor(spMotor);
                }
                if (_racingVfxController != null)
                {
                    _racingVfxController.BindPlayerAnchor(t);
                }
                if (_minimapController != null)
                {
                    _minimapController.BindPlayerTarget(t, spMotor);
                }
                if (_coinCalculator != null)
                {
                    _coinCalculator.BindPlayerMotor(spMotor);
                }
                if (_webBridge != null)
                {
                    _webBridge.BindLocalInput(spInput);
                }
                if (_settingsApplier != null)
                {
                    _settingsApplier.BindPlayerTargets(spView, spInput);
                }
                if (_touchSteerZone != null)
                {
                    _touchSteerZone.BindInput(spInput);
                }
                if (_touchForwardButton != null)
                {
                    _touchForwardButton.BindInput(spInput, spMotor);
                }
                if (_touchBackButton != null)
                {
                    _touchBackButton.BindInput(spInput, spMotor);
                }
            }
        }

        private void InitializeMinimapBuffers()
        {
            if (_minimapHandlesInitialized)
            {
                return;
            }

            for (int i = 0; i < _minimapMarkerHandles.Length; i++)
            {
                _minimapMarkerHandles[i] = -1;
                _minimapAvatars[i] = null;
            }
            _minimapHandlesInitialized = true;
        }

        private void SyncMultiplayerMinimapMarkers()
        {
            if (_minimapController == null || !_isRaceSessionActive)
            {
                return;
            }

            InitializeMinimapBuffers();
            var avatars = NetworkRacerAvatar.ActiveAvatars;
            for (int i = 0; i < avatars.Count; i++)
            {
                NetworkRacerAvatar avatar = avatars[i];
                if (avatar == null || !avatar.IsSpawned || avatar.IsOwner)
                {
                    continue;
                }

                bool alreadyTracked = false;
                int freeSlot = -1;
                for (int j = 0; j < _minimapAvatars.Length; j++)
                {
                    if (_minimapAvatars[j] == avatar && _minimapMarkerHandles[j] >= 0)
                    {
                        alreadyTracked = true;
                        break;
                    }
                    if (freeSlot < 0 && _minimapAvatars[j] == null)
                    {
                        freeSlot = j;
                    }
                }

                if (!alreadyTracked && freeSlot >= 0)
                {
                    int handle = _minimapController.RegisterMarker(avatar.ResolvedBodyColor, 11f);
                    if (handle >= 0)
                    {
                        _minimapAvatars[freeSlot] = avatar;
                        _minimapMarkerHandles[freeSlot] = handle;
                        _minimapController.UpdateMarkerPosition(handle, avatar.transform.position);
                    }
                }
            }
        }

        private void UpdateMultiplayerMinimapPositions()
        {
            if (_minimapController == null)
            {
                return;
            }

            for (int i = 0; i < _minimapAvatars.Length; i++)
            {
                NetworkRacerAvatar avatar = _minimapAvatars[i];
                int handle = _minimapMarkerHandles[i];
                if (avatar != null && avatar.IsSpawned && handle >= 0)
                {
                    _minimapController.UpdateMarkerPosition(handle, avatar.transform.position);
                }
            }
        }

        private void UnregisterMinimapMarkerForAvatar(NetworkRacerAvatar avatar)
        {
            if (avatar == null)
            {
                return;
            }

            for (int i = 0; i < _minimapAvatars.Length; i++)
            {
                if (_minimapAvatars[i] == avatar)
                {
                    if (_minimapController != null && _minimapMarkerHandles[i] >= 0)
                    {
                        _minimapController.UnregisterMarker(_minimapMarkerHandles[i]);
                    }
                    _minimapAvatars[i] = null;
                    _minimapMarkerHandles[i] = -1;
                }
            }
        }

        private void ClearMultiplayerMinimapMarkers()
        {
            InitializeMinimapBuffers();
            for (int i = 0; i < _minimapAvatars.Length; i++)
            {
                if (_minimapController != null && _minimapMarkerHandles[i] >= 0)
                {
                    _minimapController.UnregisterMarker(_minimapMarkerHandles[i]);
                }
                _minimapAvatars[i] = null;
                _minimapMarkerHandles[i] = -1;
            }
        }

        private void ComputeGridPose(int slotIndex, out Vector3 worldPos, out Quaternion worldRot)
        {
            if (_startingPosition != null)
            {
                _startingPosition.GetSlotPose(slotIndex, out worldPos, out worldRot);
                return;
            }

            int row = slotIndex / 2;
            int col = slotIndex % 2;
            float x = (col == 0 ? -1.4f : 1.4f);
            float z = -row * 4.4f - (col == 1 ? 1.6f : 0f);
            worldPos = new Vector3(x, 0.55f, z);
            worldRot = Quaternion.identity;
        }

        private void ResolveDependencies()
        {
            if (_simulationRunner == null) _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            if (_sessionService == null) _sessionService = FindFirstObjectByType<MultiplayerSessionService>();
            if (_networkManager == null) _networkManager = FindFirstObjectByType<NetworkManager>();
            if (_raceStateManager == null) _raceStateManager = FindFirstObjectByType<RaceStateManager>();
            if (_lapTracker == null) _lapTracker = FindFirstObjectByType<LapTracker>();
            if (_startingPosition == null) _startingPosition = FindFirstObjectByType<StartingPositionArea>();
            if (_mainCamera == null) _mainCamera = Camera.main;

            if (_raceContextProvider == null) _raceContextProvider = FindFirstObjectByType<RaceContextProvider>(FindObjectsInactive.Include);
            if (_cameraDirector == null) _cameraDirector = FindFirstObjectByType<RaceCameraDirector>(FindObjectsInactive.Include);
            if (_gameFeelController == null) _gameFeelController = FindFirstObjectByType<GameFeelController>(FindObjectsInactive.Include);
            if (_nearMissDetector == null) _nearMissDetector = FindFirstObjectByType<NearMissDetector>(FindObjectsInactive.Include);
            if (_boostSpeedLinesOverlay == null) _boostSpeedLinesOverlay = FindFirstObjectByType<BoostSpeedLinesOverlay>(FindObjectsInactive.Include);
            if (_racingVfxController == null) _racingVfxController = FindFirstObjectByType<RacingVfxController>(FindObjectsInactive.Include);
            if (_minimapController == null) _minimapController = FindFirstObjectByType<MinimapController>(FindObjectsInactive.Include);
            if (_coinCalculator == null) _coinCalculator = FindFirstObjectByType<RaceCoinCalculator>(FindObjectsInactive.Include);
            if (_settingsApplier == null) _settingsApplier = FindFirstObjectByType<GameSettingsApplier>(FindObjectsInactive.Include);
            if (_webBridge == null) _webBridge = FindFirstObjectByType<WebBridge>(FindObjectsInactive.Include);
            if (_touchSteerZone == null) _touchSteerZone = FindFirstObjectByType<TouchSteerZone>(FindObjectsInactive.Include);
            if (_touchForwardButton == null) _touchForwardButton = FindFirstObjectByType<TouchForwardBoostButton>(FindObjectsInactive.Include);
            if (_touchBackButton == null) _touchBackButton = FindFirstObjectByType<TouchBackDriftButton>(FindObjectsInactive.Include);

            if (_singlePlayerScooty == null)
            {
                LocalScootyInput localInput = FindFirstObjectByType<LocalScootyInput>(FindObjectsInactive.Include);
                if (localInput != null && localInput.GetComponent<NetworkRacerAvatar>() == null)
                {
                    _singlePlayerScooty = localInput.gameObject;
                }
            }
        }

        private void SubscribeEvents()
        {
            if (_sessionService != null)
            {
                _sessionService.OnRaceStateUpdated -= HandleRaceStateUpdated;
                _sessionService.OnRaceStateUpdated += HandleRaceStateUpdated;
                _sessionService.OnRoomLeft -= HandleRoomLeft;
                _sessionService.OnRoomLeft += HandleRoomLeft;
            }

            if (_networkManager != null)
            {
                _networkManager.OnClientConnectedCallback -= HandleServerClientConnected;
                _networkManager.OnClientConnectedCallback += HandleServerClientConnected;
            }

            if (_lapTracker != null)
            {
                _lapTracker.OnPlayerFinished -= HandlePlayerFinished;
                _lapTracker.OnPlayerFinished += HandlePlayerFinished;
            }

            if (_raceStateManager != null)
            {
                _raceStateManager.OnMultiplayerRestartRequested -= HandleMultiplayerRestartRequested;
                _raceStateManager.OnMultiplayerRestartRequested += HandleMultiplayerRestartRequested;
                _raceStateManager.OnMultiplayerHomeRequested -= HandleMultiplayerHomeRequested;
                _raceStateManager.OnMultiplayerHomeRequested += HandleMultiplayerHomeRequested;
            }

            NetworkRacerAvatar.OnActiveAvatarsChanged -= HandleActiveAvatarsChanged;
            NetworkRacerAvatar.OnActiveAvatarsChanged += HandleActiveAvatarsChanged;
            NetworkRacerAvatar.OnAvatarMetadataChanged -= HandleAvatarMetadataChanged;
            NetworkRacerAvatar.OnAvatarMetadataChanged += HandleAvatarMetadataChanged;
            NetworkRacerAvatar.OnAvatarDespawned -= HandleAvatarDespawned;
            NetworkRacerAvatar.OnAvatarDespawned += HandleAvatarDespawned;
        }

        private void UnsubscribeEvents()
        {
            if (_sessionService != null)
            {
                _sessionService.OnRaceStateUpdated -= HandleRaceStateUpdated;
                _sessionService.OnRoomLeft -= HandleRoomLeft;
            }

            if (_networkManager != null)
            {
                _networkManager.OnClientConnectedCallback -= HandleServerClientConnected;
            }

            if (_lapTracker != null)
            {
                _lapTracker.OnPlayerFinished -= HandlePlayerFinished;
            }

            if (_raceStateManager != null)
            {
                _raceStateManager.OnMultiplayerRestartRequested -= HandleMultiplayerRestartRequested;
                _raceStateManager.OnMultiplayerHomeRequested -= HandleMultiplayerHomeRequested;
            }

            NetworkRacerAvatar.OnActiveAvatarsChanged -= HandleActiveAvatarsChanged;
            NetworkRacerAvatar.OnAvatarMetadataChanged -= HandleAvatarMetadataChanged;
            NetworkRacerAvatar.OnAvatarDespawned -= HandleAvatarDespawned;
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
