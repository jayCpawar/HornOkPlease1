using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;

namespace KalyanRush.Networking
{
    public readonly struct RoomPlayerInfo
    {
        public readonly string PlayerId;
        public readonly string DisplayName;
        public readonly bool IsReady;
        public readonly bool IsHost;
        public readonly int ColorIndex;
        public readonly int SlotIndex;

        public RoomPlayerInfo(
            string playerId,
            string displayName,
            bool isReady,
            bool isHost,
            int colorIndex,
            int slotIndex)
        {
            PlayerId = playerId;
            DisplayName = displayName;
            IsReady = isReady;
            IsHost = isHost;
            ColorIndex = colorIndex;
            SlotIndex = slotIndex;
        }
    }

    public readonly struct RoomRaceStateSnapshot
    {
        public readonly string RaceState;
        public readonly int LapCount;
        public readonly long StartUtcMs;
        public readonly string SlotOrderCsv;

        public RoomRaceStateSnapshot(string raceState, int lapCount, long startUtcMs, string slotOrderCsv)
        {
            RaceState = string.IsNullOrEmpty(raceState) ? MultiplayerConstants.RaceStateLobby : raceState;
            LapCount = lapCount > 0 ? lapCount : MultiplayerConstants.DefaultLapCount;
            StartUtcMs = startUtcMs;
            SlotOrderCsv = slotOrderCsv ?? string.Empty;
        }
    }

    public enum MultiplayerTopologyMode
    {
        RelayWebSockets = 0,
        DistributedAuthority = 1
    }

    /// <summary>
    /// Manages Unity Gaming Services initialization, anonymous sign-in, and
    /// 5-9 player private room-code sessions using Unity Relay or Distributed Authority over WebSockets (WSS).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MultiplayerSessionService : MonoBehaviour
    {
        private const int MaxConnectionPayloadBytes = 128;
        private const int MaxJoinCodeLength = 8;
        private const int MaxShutdownWaitFrames = 120;
        private const int MaxLeaveBusyWaitFrames = 600;

        [Header("References")]
        [SerializeField] private NetworkManager _networkManager;

        [Header("Topology")]
        [Tooltip("RelayWebSockets works in BOTH Unity Editor (WebGL target) and real WebGL builds. DistributedAuthority works in real WebGL builds and non-WebGL Editor targets (com.unity.services.multiplayer 2.6.0 has an internal UseWebSockets bug when testing DA in Editor with WebGL target active).")]
        [SerializeField] private MultiplayerTopologyMode _topologyMode = MultiplayerTopologyMode.RelayWebSockets;

        [Header("Defaults")]
        [Range(MultiplayerConstants.RecommendedMinPlayers, MultiplayerConstants.MaxPlayers)]
        [SerializeField] private int _defaultMaxPlayers = MultiplayerConstants.DefaultMaxPlayers;

        private ISession _currentSession;
        private readonly List<RoomPlayerInfo> _players = new List<RoomPlayerInfo>(MultiplayerConstants.MaxPlayers);
        private readonly Dictionary<ulong, string> _clientToPlayerId = new Dictionary<ulong, string>(MultiplayerConstants.MaxPlayers);
        private bool _isInitializing;
        private bool _isServicesReady;
        private bool _isBusy;
        private bool _isIntentionalLeave;
        private bool _isTerminatingSession;
        private bool _leaveRequested;
        private bool _isNetworkCallbacksRegistered;
        private Task _leaveTask;
        private string _localPlayerName = "RIDER";
        private int _localColorIndex;
        private bool _localReady;

        public ISession CurrentSession => _currentSession;
        public bool IsInRoom => _currentSession != null;
        public bool IsSessionOwner => _currentSession != null && _currentSession.IsHost;
        public bool IsBusy => _isBusy;
        public bool IsServicesReady => _isServicesReady;
        public bool IsRaceLocked { get; private set; }
        public MultiplayerTopologyMode TopologyMode => _topologyMode;
        public string JoinCode => _currentSession != null ? _currentSession.Code : string.Empty;
        public int MaxPlayers => _currentSession != null ? _currentSession.MaxPlayers : _defaultMaxPlayers;
        public string LocalPlayerId => _isServicesReady && AuthenticationService.Instance.IsSignedIn
            ? AuthenticationService.Instance.PlayerId
            : string.Empty;
        public string LocalPlayerName => _localPlayerName;
        public bool LocalReady => _localReady;
        public IReadOnlyList<RoomPlayerInfo> Players => _players;

        public event Action<string> OnStatusChanged;
        public event Action<string> OnError;
        public event Action<string> OnRoomEntered;
        public event Action OnRoomLeft;
        public event Action<IReadOnlyList<RoomPlayerInfo>> OnPlayersUpdated;
        public event Action<RoomRaceStateSnapshot> OnRaceStateUpdated;

        private void Awake()
        {
            ResolveAndValidateNetworkManager(logError: true);
            ConfigureNetworkManagerForWebGLDistributedAuthority();
        }

        private void OnDestroy()
        {
            UnsubscribeSessionEvents(_currentSession);
            UnregisterNetworkCallbacks();
            _clientToPlayerId.Clear();
        }

        /// <summary>
        /// Ensures NGO is configured for WebSockets (WSS) and the active topology mode.
        /// Safe to call repeatedly.
        /// </summary>
        public void ConfigureNetworkManagerForWebGLDistributedAuthority()
        {
            if (_networkManager == null)
            {
                ResolveAndValidateNetworkManager(logError: false);
                if (_networkManager == null)
                {
                    return;
                }
            }

            bool isClientServer = _topologyMode == MultiplayerTopologyMode.RelayWebSockets;

            if (_networkManager.NetworkConfig != null)
            {
                _networkManager.NetworkConfig.NetworkTopology = isClientServer
                    ? NetworkTopologyTypes.ClientServer
                    : NetworkTopologyTypes.DistributedAuthority;
                _networkManager.NetworkConfig.EnableSceneManagement = false;
                _networkManager.NetworkConfig.ConnectionApproval = isClientServer;
            }

            EnforceWebSocketsOnAllTransports(assignPrimaryTransport: true);
            RegisterNetworkCallbacks(isClientServer);
        }

        /// <summary>
        /// Validates user-entered join codes against UGS session code formatting before making network calls.
        /// </summary>
        public static bool TryValidateJoinCode(string rawCode, out string normalizedCode, out string errorMessage)
        {
            normalizedCode = MultiplayerConstants.NormalizeRoomCode(rawCode);
            if (string.IsNullOrEmpty(normalizedCode))
            {
                errorMessage = $"Please enter a {MultiplayerConstants.RoomCodeLength}-character room code.";
                return false;
            }

            for (int i = 0; i < normalizedCode.Length; i++)
            {
                char c = normalizedCode[i];
                bool isAlphaNum = (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                if (!isAlphaNum)
                {
                    errorMessage = "Room code must contain only letters and numbers.";
                    return false;
                }
            }

            if (normalizedCode.Length < MultiplayerConstants.RoomCodeLength || normalizedCode.Length > MaxJoinCodeLength)
            {
                errorMessage = $"Room code must be {MultiplayerConstants.RoomCodeLength} characters.";
                return false;
            }

            errorMessage = string.Empty;
            return true;
        }

        public bool TryGetPlayerIdForClient(ulong clientId, out string playerId)
        {
            return _clientToPlayerId.TryGetValue(clientId, out playerId);
        }

        public void SetRaceLocked(bool locked)
        {
            IsRaceLocked = locked;
        }

        public async Task<bool> SetRoomLockedAsync(bool locked)
        {
            IsRaceLocked = locked;

            if (_currentSession == null || !_currentSession.IsHost)
            {
                return false;
            }

            IHostSession hostSession = _currentSession.AsHost();
            if (hostSession == null)
            {
                return false;
            }

            try
            {
                hostSession.IsLocked = locked;
                await hostSession.SavePropertiesAsync();
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MultiplayerSessionService] SetRoomLockedAsync({locked}) warning: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> EnsureInitializedAsync()
        {
            if (_isServicesReady && AuthenticationService.Instance.IsSignedIn)
            {
                return true;
            }

            if (_isInitializing)
            {
                while (_isInitializing)
                {
                    await Task.Yield();
                }

                return _isServicesReady;
            }

            _isInitializing = true;
            try
            {
                OnStatusChanged?.Invoke("Connecting to Unity Services...");

                if (UnityServices.State != ServicesInitializationState.Initialized)
                {
                    await UnityServices.InitializeAsync();
                }

                if (!AuthenticationService.Instance.IsSignedIn)
                {
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
                }

                _isServicesReady = true;
                OnStatusChanged?.Invoke("Ready to create or join a room.");
                return true;
            }
            catch (Exception ex)
            {
                _isServicesReady = false;
                string message = $"Services error: {ex.Message}";
                Debug.LogError($"[MultiplayerSessionService] {message}");
                OnError?.Invoke(message);
                return false;
            }
            finally
            {
                _isInitializing = false;
            }
        }

        public async Task<bool> CreateRoomAsync(string playerName, int maxPlayers, int lapCount)
        {
            if (_isBusy)
            {
                return false;
            }

            if (!ValidateNetworkManagerSingleton(logError: true, out string singletonError))
            {
                OnError?.Invoke(singletonError);
                return false;
            }

            _isBusy = true;
            _leaveRequested = false;
            try
            {
                ConfigureNetworkManagerForWebGLDistributedAuthority();

                bool ready = await EnsureInitializedAsync();
                if (!ready || _leaveRequested)
                {
                    return false;
                }

                if (_currentSession != null)
                {
                    await LeaveRoomInternalAsync();
                }
                else
                {
                    await EnsureNetworkManagerIdleAsync();
                }

                if (_leaveRequested)
                {
                    return false;
                }

                ConfigureNetworkManagerForWebGLDistributedAuthority();
                PrepareConnectionDataForSession();

                int clampedMax = Mathf.Clamp(
                    maxPlayers,
                    MultiplayerConstants.RecommendedMinPlayers,
                    MultiplayerConstants.MaxPlayers);

                int clampedLaps = (lapCount == 1 || lapCount == 3 || lapCount == 5)
                    ? lapCount
                    : MultiplayerConstants.DefaultLapCount;

                string fallbackName = BuildDefaultName();
                _localPlayerName = MultiplayerConstants.SanitizePlayerName(playerName, fallbackName);
                _localReady = true; // Host starts ready.
                _localColorIndex = 0;

                OnStatusChanged?.Invoke("Creating room...");

                var baseOptions = new SessionOptions
                {
                    Name = $"KalyanRush-{UnityEngine.Random.Range(1000, 9999)}",
                    MaxPlayers = clampedMax,
                    IsPrivate = true,
                    IsLocked = false,
                    PlayerProperties = BuildLocalPlayerProperties(),
                    SessionProperties = new Dictionary<string, SessionProperty>
                    {
                        { MultiplayerConstants.SessionRaceState, new SessionProperty(MultiplayerConstants.RaceStateLobby, VisibilityPropertyOptions.Member) },
                        { MultiplayerConstants.SessionLapCount, new SessionProperty(clampedLaps.ToString(), VisibilityPropertyOptions.Member) },
                        { MultiplayerConstants.SessionStartUtcMs, new SessionProperty("0", VisibilityPropertyOptions.Member) },
                        { MultiplayerConstants.SessionSlotOrder, new SessionProperty(string.Empty, VisibilityPropertyOptions.Member) }
                    }
                };

                var options = _topologyMode == MultiplayerTopologyMode.DistributedAuthority
                    ? baseOptions.WithDistributedAuthorityNetwork()
                    : baseOptions.WithRelayNetwork();

                options = options.WithNetworkOptions(new NetworkOptions { RelayProtocol = GetPlatformRelayProtocol() });

                IHostSession hostSession = await MultiplayerService.Instance.CreateSessionAsync(options);
                EnforceWebSocketsOnAllTransports(assignPrimaryTransport: false);
                AttachSession(hostSession);

                if (_leaveRequested)
                {
                    await LeaveRoomInternalAsync();
                    return false;
                }

                OnStatusChanged?.Invoke($"Room created! Code: {hostSession.Code}");
                OnRoomEntered?.Invoke(hostSession.Code);
                RefreshSnapshotFromSession();
                return true;
            }
            catch (Exception ex)
            {
                string message = $"Could not create room: {ex.Message}";
                Debug.LogError($"[MultiplayerSessionService] {message}");
                OnError?.Invoke(message);
                return false;
            }
            finally
            {
                _isBusy = false;
            }
        }

        public async Task<bool> JoinRoomByCodeAsync(string rawCode, string playerName)
        {
            if (_isBusy)
            {
                return false;
            }

            if (!TryValidateJoinCode(rawCode, out string code, out string validationError))
            {
                OnError?.Invoke(validationError);
                return false;
            }

            if (!ValidateNetworkManagerSingleton(logError: true, out string singletonError))
            {
                OnError?.Invoke(singletonError);
                return false;
            }

            _isBusy = true;
            _leaveRequested = false;
            try
            {
                ConfigureNetworkManagerForWebGLDistributedAuthority();

                bool ready = await EnsureInitializedAsync();
                if (!ready || _leaveRequested)
                {
                    return false;
                }

                if (_currentSession != null)
                {
                    await LeaveRoomInternalAsync();
                }
                else
                {
                    await EnsureNetworkManagerIdleAsync();
                }

                if (_leaveRequested)
                {
                    return false;
                }

                ConfigureNetworkManagerForWebGLDistributedAuthority();
                PrepareConnectionDataForSession();

                string fallbackName = BuildDefaultName();
                _localPlayerName = MultiplayerConstants.SanitizePlayerName(playerName, fallbackName);
                _localReady = false;
                _localColorIndex = UnityEngine.Random.Range(1, MultiplayerConstants.RacerColors.Length);

                OnStatusChanged?.Invoke($"Joining room {code}...");

                var joinOptions = new JoinSessionOptions
                {
                    PlayerProperties = BuildLocalPlayerProperties()
                }.WithNetworkOptions(new NetworkOptions { RelayProtocol = GetPlatformRelayProtocol() });

                ISession session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code, joinOptions);
                EnforceWebSocketsOnAllTransports(assignPrimaryTransport: false);
                AttachSession(session);

                if (_leaveRequested)
                {
                    await LeaveRoomInternalAsync();
                    return false;
                }

                OnStatusChanged?.Invoke($"Joined room {session.Code}!");
                OnRoomEntered?.Invoke(session.Code);
                RefreshSnapshotFromSession();
                return true;
            }
            catch (SessionException ex)
            {
                string message = FormatJoinSessionErrorMessage(code, ex);
                Debug.Log($"[MultiplayerSessionService] {message} ({ex.Error}: {ex.Message})");
                OnError?.Invoke(message);
                return false;
            }
            catch (Exception ex)
            {
                string message = $"Could not join room '{code}': {ex.Message}";
                Debug.LogError($"[MultiplayerSessionService] {message}");
                OnError?.Invoke(message);
                return false;
            }
            finally
            {
                _isBusy = false;
            }
        }

        public async Task<bool> SetLocalReadyAsync(bool ready)
        {
            if (_currentSession == null || _isBusy)
            {
                return false;
            }

            _isBusy = true;
            try
            {
                _localReady = ready;
                _currentSession.CurrentPlayer.SetProperty(
                    MultiplayerConstants.PropPlayerReady,
                    new PlayerProperty(ready ? "1" : "0", VisibilityPropertyOptions.Member));
                await _currentSession.SaveCurrentPlayerDataAsync();
                RefreshSnapshotFromSession();
                return true;
            }
            catch (Exception ex)
            {
                OnError?.Invoke($"Could not update ready state: {ex.Message}");
                return false;
            }
            finally
            {
                _isBusy = false;
            }
        }

        public async Task<bool> SetRaceStatePropertiesAsync(
            string raceState,
            int lapCount,
            long startUtcMs,
            string slotOrderCsv)
        {
            if (_currentSession == null || !_currentSession.IsHost)
            {
                return false;
            }

            IHostSession hostSession = _currentSession.AsHost();
            if (hostSession == null)
            {
                return false;
            }

            try
            {
                hostSession.SetProperty(
                    MultiplayerConstants.SessionRaceState,
                    new SessionProperty(raceState, VisibilityPropertyOptions.Member));
                hostSession.SetProperty(
                    MultiplayerConstants.SessionLapCount,
                    new SessionProperty(lapCount.ToString(), VisibilityPropertyOptions.Member));
                hostSession.SetProperty(
                    MultiplayerConstants.SessionStartUtcMs,
                    new SessionProperty(startUtcMs.ToString(), VisibilityPropertyOptions.Member));
                hostSession.SetProperty(
                    MultiplayerConstants.SessionSlotOrder,
                    new SessionProperty(slotOrderCsv ?? string.Empty, VisibilityPropertyOptions.Member));

                await hostSession.SavePropertiesAsync();
                RefreshSnapshotFromSession();
                return true;
            }
            catch (Exception ex)
            {
                OnError?.Invoke($"Could not sync race state: {ex.Message}");
                return false;
            }
        }

        public async Task LeaveRoomAsync()
        {
            if (_leaveTask != null)
            {
                await _leaveTask;
                return;
            }

            _leaveTask = ExecuteLeaveRoomAsync();
            try
            {
                await _leaveTask;
            }
            finally
            {
                _leaveTask = null;
            }
        }

        private async Task ExecuteLeaveRoomAsync()
        {
            _leaveRequested = true;

            int waitFrames = 0;
            while (_isBusy && waitFrames < MaxLeaveBusyWaitFrames)
            {
                waitFrames++;
                await Task.Yield();
            }

            _isBusy = true;
            try
            {
                _leaveRequested = false;
                await LeaveRoomInternalAsync();
            }
            finally
            {
                _leaveRequested = false;
                _isBusy = false;
            }
        }

        public int GetAssignedSlotForPlayer(string playerId)
        {
            for (int i = 0; i < _players.Count; i++)
            {
                if (_players[i].PlayerId == playerId)
                {
                    return _players[i].SlotIndex;
                }
            }

            return 0;
        }

        public int GetAssignedColorForPlayer(string playerId)
        {
            for (int i = 0; i < _players.Count; i++)
            {
                if (_players[i].PlayerId == playerId)
                {
                    return _players[i].ColorIndex;
                }
            }

            return 0;
        }

        public RoomRaceStateSnapshot GetCurrentRaceStateSnapshot()
        {
            if (_currentSession == null || _currentSession.Properties == null)
            {
                return new RoomRaceStateSnapshot(MultiplayerConstants.RaceStateLobby, MultiplayerConstants.DefaultLapCount, 0L, string.Empty);
            }

            string state = ReadSessionString(MultiplayerConstants.SessionRaceState, MultiplayerConstants.RaceStateLobby);
            string lapStr = ReadSessionString(MultiplayerConstants.SessionLapCount, MultiplayerConstants.DefaultLapCount.ToString());
            string startStr = ReadSessionString(MultiplayerConstants.SessionStartUtcMs, "0");
            string slots = ReadSessionString(MultiplayerConstants.SessionSlotOrder, string.Empty);

            int.TryParse(lapStr, out int laps);
            long.TryParse(startStr, out long startUtcMs);
            return new RoomRaceStateSnapshot(state, laps, startUtcMs, slots);
        }

        public string BuildSlotOrderCsv()
        {
            RefreshPlayerList();
            if (_players.Count == 0)
            {
                return string.Empty;
            }

            string[] ids = new string[_players.Count];
            for (int i = 0; i < _players.Count; i++)
            {
                ids[i] = _players[i].PlayerId;
            }

            return string.Join(",", ids);
        }

        private async Task LeaveRoomInternalAsync()
        {
            _isIntentionalLeave = true;
            try
            {
                ISession session = _currentSession;
                _currentSession = null;
                _players.Clear();
                _clientToPlayerId.Clear();
                _localReady = false;
                IsRaceLocked = false;

                if (session != null)
                {
                    UnsubscribeSessionEvents(session);
                    try
                    {
                        await session.LeaveAsync();
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[MultiplayerSessionService] LeaveAsync warning: {ex.Message}");
                    }
                }

                await EnsureNetworkManagerIdleAsync();

                OnPlayersUpdated?.Invoke(_players);
                OnRoomLeft?.Invoke();
                OnStatusChanged?.Invoke("Left room.");
            }
            finally
            {
                _isIntentionalLeave = false;
            }
        }

        private async Task EnsureNetworkManagerIdleAsync()
        {
            if (_networkManager == null)
            {
                return;
            }

            if (_networkManager.IsListening && !_networkManager.ShutdownInProgress)
            {
                _networkManager.Shutdown();
            }

            int frames = 0;
            while ((_networkManager.IsListening || _networkManager.ShutdownInProgress) && frames < MaxShutdownWaitFrames)
            {
                frames++;
                await Task.Yield();
            }
        }

        private void PrepareConnectionDataForSession()
        {
            _clientToPlayerId.Clear();
            IsRaceLocked = false;

            if (_networkManager == null || _networkManager.NetworkConfig == null)
            {
                return;
            }

            if (_topologyMode == MultiplayerTopologyMode.RelayWebSockets)
            {
                string playerId = LocalPlayerId;
                _networkManager.NetworkConfig.ConnectionData = !string.IsNullOrEmpty(playerId)
                    ? Encoding.UTF8.GetBytes(playerId)
                    : Array.Empty<byte>();
            }
            else
            {
                _networkManager.NetworkConfig.ConnectionData = Array.Empty<byte>();
            }
        }

        private void ResolveAndValidateNetworkManager(bool logError)
        {
            if (_networkManager == null)
            {
                _networkManager = NetworkManager.Singleton != null
                    ? NetworkManager.Singleton
                    : FindFirstObjectByType<NetworkManager>();
            }

            ValidateNetworkManagerSingleton(logError, out _);
        }

        private bool ValidateNetworkManagerSingleton(bool logError, out string errorMessage)
        {
            if (_networkManager == null)
            {
                errorMessage = "Multiplayer NetworkManager is missing from the scene.";
                if (logError)
                {
                    Debug.LogError($"[MultiplayerSessionService] {errorMessage}");
                }
                return false;
            }

            if (NetworkManager.Singleton != null && NetworkManager.Singleton != _networkManager)
            {
                errorMessage = "NetworkManager.Singleton does not match MultiplayerSessionService's NetworkManager.";
                if (logError)
                {
                    Debug.LogError($"[MultiplayerSessionService] {errorMessage}");
                }
                return false;
            }

            errorMessage = string.Empty;
            return true;
        }

        private void EnforceWebSocketsOnAllTransports(bool assignPrimaryTransport)
        {
            if (_networkManager == null)
            {
                return;
            }

            UnityTransport[] transports = _networkManager.GetComponents<UnityTransport>();
            if (transports == null || transports.Length == 0)
            {
                return;
            }

            UnityTransport primaryTransport = null;
            bool wantDistributedAuthority = _topologyMode == MultiplayerTopologyMode.DistributedAuthority;

            for (int i = 0; i < transports.Length; i++)
            {
                UnityTransport transport = transports[i];
                if (transport == null)
                {
                    continue;
                }

                transport.UseWebSockets = true;

                bool isBaseUnityTransport = transport.GetType() == typeof(UnityTransport);
                if (wantDistributedAuthority)
                {
                    if (!isBaseUnityTransport || primaryTransport == null)
                    {
                        primaryTransport = transport;
                    }
                }
                else
                {
                    if (isBaseUnityTransport || primaryTransport == null)
                    {
                        primaryTransport = transport;
                    }
                }
            }

            if (assignPrimaryTransport && primaryTransport != null && _networkManager.NetworkConfig != null)
            {
                _networkManager.NetworkConfig.NetworkTransport = primaryTransport;
            }
        }

        private void RegisterNetworkCallbacks(bool isClientServer)
        {
            if (_networkManager == null)
            {
                return;
            }

            if (isClientServer)
            {
                _networkManager.ConnectionApprovalCallback = HandleConnectionApproval;
            }
            else if (_networkManager.ConnectionApprovalCallback == HandleConnectionApproval)
            {
                _networkManager.ConnectionApprovalCallback = null;
            }

            if (!_isNetworkCallbacksRegistered)
            {
                _networkManager.OnClientDisconnectCallback -= HandleNetworkClientDisconnect;
                _networkManager.OnClientDisconnectCallback += HandleNetworkClientDisconnect;
                _networkManager.OnClientStopped -= HandleNetworkClientStopped;
                _networkManager.OnClientStopped += HandleNetworkClientStopped;
                _isNetworkCallbacksRegistered = true;
            }
        }

        private void UnregisterNetworkCallbacks()
        {
            if (_networkManager == null)
            {
                return;
            }

            if (_networkManager.ConnectionApprovalCallback == HandleConnectionApproval)
            {
                _networkManager.ConnectionApprovalCallback = null;
            }

            if (_isNetworkCallbacksRegistered)
            {
                _networkManager.OnClientDisconnectCallback -= HandleNetworkClientDisconnect;
                _networkManager.OnClientStopped -= HandleNetworkClientStopped;
                _isNetworkCallbacksRegistered = false;
            }
        }

        private void HandleConnectionApproval(
            NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = false;
            response.Pending = false;

            if (_topologyMode != MultiplayerTopologyMode.RelayWebSockets)
            {
                response.Approved = true;
                return;
            }

            byte[] payload = request.Payload;
            if (payload == null || payload.Length == 0 || payload.Length > MaxConnectionPayloadBytes)
            {
                response.Approved = false;
                response.Reason = "Invalid player connection payload.";
                return;
            }

            string playerId;
            try
            {
                playerId = Encoding.UTF8.GetString(payload).Trim();
            }
            catch (Exception)
            {
                response.Approved = false;
                response.Reason = "Malformed player connection payload.";
                return;
            }

            if (string.IsNullOrEmpty(playerId))
            {
                response.Approved = false;
                response.Reason = "Missing player identifier.";
                return;
            }

            bool isLocalHost = _networkManager != null && request.ClientNetworkId == _networkManager.LocalClientId;
            if (IsRaceLocked && !isLocalHost && !_clientToPlayerId.ContainsKey(request.ClientNetworkId))
            {
                bool isActiveSessionMember = false;
                if (_currentSession != null && _currentSession.Players != null)
                {
                    for (int i = 0; i < _currentSession.Players.Count; i++)
                    {
                        IReadOnlyPlayer sessionPlayer = _currentSession.Players[i];
                        if (sessionPlayer != null && sessionPlayer.Id == playerId)
                        {
                            isActiveSessionMember = true;
                            break;
                        }
                    }
                }

                if (!isActiveSessionMember)
                {
                    response.Approved = false;
                    response.Reason = "Race already in progress.";
                    return;
                }
            }

            _clientToPlayerId[request.ClientNetworkId] = playerId;
            response.Approved = true;
        }

        private void HandleNetworkClientDisconnect(ulong clientId)
        {
            _clientToPlayerId.Remove(clientId);
        }

        private void HandleNetworkClientStopped(bool isHost)
        {
            if (_isIntentionalLeave || _isTerminatingSession || _currentSession == null)
            {
                return;
            }

            HandleUnexpectedSessionTermination("Host disconnected. Room closed.", leaveUgsSession: true);
        }

        private void AttachSession(ISession session)
        {
            UnsubscribeSessionEvents(_currentSession);
            _currentSession = session;
            if (_currentSession == null)
            {
                return;
            }

            _currentSession.Changed += HandleSessionChanged;
            _currentSession.PlayerJoined += HandlePlayerChanged;
            _currentSession.PlayerHasLeft += HandlePlayerChanged;
            _currentSession.PlayerPropertiesChanged += HandleSessionChanged;
            _currentSession.SessionPropertiesChanged += HandleSessionChanged;
            _currentSession.SessionHostChanged += HandleSessionHostChanged;
            _currentSession.Deleted += HandleSessionDeleted;
            _currentSession.RemovedFromSession += HandleRemovedFromSession;
        }

        private void UnsubscribeSessionEvents(ISession session)
        {
            if (session == null)
            {
                return;
            }

            session.Changed -= HandleSessionChanged;
            session.PlayerJoined -= HandlePlayerChanged;
            session.PlayerHasLeft -= HandlePlayerChanged;
            session.PlayerPropertiesChanged -= HandleSessionChanged;
            session.SessionPropertiesChanged -= HandleSessionChanged;
            session.SessionHostChanged -= HandleSessionHostChanged;
            session.Deleted -= HandleSessionDeleted;
            session.RemovedFromSession -= HandleRemovedFromSession;
        }

        private void HandlePlayerChanged(string playerId)
        {
            RefreshSnapshotFromSession();
        }

        private void HandleSessionChanged()
        {
            RefreshSnapshotFromSession();
        }

        private void HandleSessionHostChanged(string newHostId)
        {
            if (_currentSession == null || _isIntentionalLeave || _isTerminatingSession)
            {
                return;
            }

            // Host migration is disabled in RelayWebSockets (ClientServer), so a host change means the original host left.
            if (_topologyMode == MultiplayerTopologyMode.RelayWebSockets)
            {
                HandleUnexpectedSessionTermination("Host disconnected. Room closed.", leaveUgsSession: true);
                return;
            }

            RefreshSnapshotFromSession();
        }

        private void HandleSessionDeleted()
        {
            HandleUnexpectedSessionTermination("Host disconnected. Room closed.", leaveUgsSession: false);
        }

        private void HandleRemovedFromSession()
        {
            HandleUnexpectedSessionTermination("Removed from room.", leaveUgsSession: false);
        }

        private void HandleUnexpectedSessionTermination(string errorMessage, bool leaveUgsSession)
        {
            if (_currentSession == null || _isTerminatingSession)
            {
                return;
            }

            _isTerminatingSession = true;
            _isIntentionalLeave = true;
            try
            {
                ISession detachedSession = _currentSession;
                UnsubscribeSessionEvents(detachedSession);
                _currentSession = null;
                _players.Clear();
                _clientToPlayerId.Clear();
                _localReady = false;
                IsRaceLocked = false;

                if (leaveUgsSession && detachedSession != null)
                {
                    _ = LeaveDetachedSessionSafelyAsync(detachedSession);
                }

                if (_networkManager != null && _networkManager.IsListening && !_networkManager.ShutdownInProgress)
                {
                    _networkManager.Shutdown();
                }

                OnPlayersUpdated?.Invoke(_players);
                OnRoomLeft?.Invoke();
                OnError?.Invoke(errorMessage);
            }
            finally
            {
                _isIntentionalLeave = false;
                _isTerminatingSession = false;
            }
        }

        private static async Task LeaveDetachedSessionSafelyAsync(ISession session)
        {
            try
            {
                await session.LeaveAsync();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MultiplayerSessionService] Detached LeaveAsync warning: {ex.Message}");
            }
        }

        private void RefreshSnapshotFromSession()
        {
            RefreshPlayerList();
            OnPlayersUpdated?.Invoke(_players);
            OnRaceStateUpdated?.Invoke(GetCurrentRaceStateSnapshot());
        }

        private void RefreshPlayerList()
        {
            _players.Clear();
            if (_currentSession == null || _currentSession.Players == null)
            {
                return;
            }

            string hostId = _currentSession.Host;
            var snapshot = GetCurrentRaceStateSnapshot();
            string[] explicitSlots = string.IsNullOrEmpty(snapshot.SlotOrderCsv)
                ? Array.Empty<string>()
                : snapshot.SlotOrderCsv.Split(',');

            for (int i = 0; i < _currentSession.Players.Count; i++)
            {
                IReadOnlyPlayer player = _currentSession.Players[i];
                if (player == null)
                {
                    continue;
                }

                string name = ReadPlayerProperty(player, MultiplayerConstants.PropPlayerName, $"RIDER-{i + 1}");
                bool isReady = ReadPlayerProperty(player, MultiplayerConstants.PropPlayerReady, "0") == "1";
                int slotIndex = FindSlotIndex(player.Id, explicitSlots, i);
                int colorIndex = slotIndex % MultiplayerConstants.RacerColors.Length;
                bool isHost = !string.IsNullOrEmpty(hostId) && player.Id == hostId;

                _players.Add(new RoomPlayerInfo(
                    playerId: player.Id,
                    displayName: name,
                    isReady: isReady || isHost,
                    isHost: isHost,
                    colorIndex: colorIndex,
                    slotIndex: slotIndex));
            }
        }

        private static int FindSlotIndex(string playerId, string[] explicitOrder, int fallbackIndex)
        {
            if (explicitOrder != null)
            {
                for (int i = 0; i < explicitOrder.Length; i++)
                {
                    if (explicitOrder[i] == playerId)
                    {
                        return i;
                    }
                }
            }

            return fallbackIndex;
        }

        private Dictionary<string, PlayerProperty> BuildLocalPlayerProperties()
        {
            return new Dictionary<string, PlayerProperty>
            {
                { MultiplayerConstants.PropPlayerName, new PlayerProperty(_localPlayerName, VisibilityPropertyOptions.Member) },
                { MultiplayerConstants.PropPlayerReady, new PlayerProperty(_localReady ? "1" : "0", VisibilityPropertyOptions.Member) },
                { MultiplayerConstants.PropPlayerColorIndex, new PlayerProperty(_localColorIndex.ToString(), VisibilityPropertyOptions.Member) }
            };
        }

        private string ReadSessionString(string key, string fallback)
        {
            if (_currentSession != null
                && _currentSession.Properties != null
                && _currentSession.Properties.TryGetValue(key, out SessionProperty prop)
                && prop != null
                && !string.IsNullOrEmpty(prop.Value))
            {
                return prop.Value;
            }

            return fallback;
        }

        private static string ReadPlayerProperty(IReadOnlyPlayer player, string key, string fallback)
        {
            if (player != null
                && player.Properties != null
                && player.Properties.TryGetValue(key, out PlayerProperty prop)
                && prop != null
                && !string.IsNullOrEmpty(prop.Value))
            {
                return prop.Value;
            }

            return fallback;
        }

        private static string FormatJoinSessionErrorMessage(string code, SessionException ex)
        {
            switch (ex.Error)
            {
                case SessionError.SessionNotFound:
                case SessionError.SessionDeleted:
                case SessionError.InvalidSessionIdentifier:
                    return $"Room '{code}' was not found or has ended.";
                case SessionError.InvalidParameter:
                    return $"Invalid room code '{code}'.";
                case SessionError.Forbidden:
                    return $"Room '{code}' is locked or full.";
                case SessionError.RateLimitExceeded:
                    return "Too many join attempts. Please wait a moment and try again.";
                default:
                    return $"Could not join room '{code}': {ex.Message}";
            }
        }

        private static RelayProtocol GetPlatformRelayProtocol()
        {
            // Match UnityTransport.UseWebSockets = true across both Editor (WebGL target) and WebGL builds.
            return RelayProtocol.WSS;
        }

        private string BuildDefaultName()
        {
            string id = LocalPlayerId;
            string suffix = !string.IsNullOrEmpty(id) && id.Length >= 4
                ? id.Substring(id.Length - 4).ToUpperInvariant()
                : UnityEngine.Random.Range(1000, 9999).ToString();
            return $"RIDER-{suffix}";
        }
    }
}
