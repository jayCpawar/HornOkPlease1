using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Networking
{
    [Serializable]
    public sealed class LobbyPlayerRowUI
    {
        public GameObject Root;
        public Image ColorSwatch;
        public TMP_Text SlotText;
        public TMP_Text NameText;
        public TMP_Text StatusText;
    }

    /// <summary>
    /// Controls the Multiplayer Room-Code UI panel for 5-9 player sessions.
    /// Switches cleanly between Entry (Create Room / Join by Code) and In-Room Lobby (player list, Ready, Start Race).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MultiplayerRoomUIController : MonoBehaviour
    {
        private static readonly Color ActivePillColor = new Color32(0x00, 0xE5, 0xFF, 0xFF);
        private static readonly Color InactivePillColor = new Color32(0x2D, 0x32, 0x3A, 0xE6);
        private static readonly Color GoldColor = new Color32(0xF5, 0xB8, 0x2E, 0xFF);
        private static readonly Color ReadyGreen = new Color32(0x4C, 0xF0, 0x6E, 0xFF);
        private static readonly Color WaitingMuted = new Color32(0xE6, 0xD5, 0xB8, 0xAA);
        private static readonly Color ErrorCoral = new Color32(0xFF, 0x6B, 0x1A, 0xFF);

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void KalyanCopyToClipboard(string text);
#endif

        [Header("Dependencies")]
        [SerializeField] private MultiplayerSessionService _sessionService;
        [SerializeField] private MultiplayerRaceCoordinator _raceCoordinator;
        [SerializeField] private GameObject _homePanel;
        [SerializeField] private GameObject _multiplayerPanel;
        [SerializeField] private Button _openMultiplayerButton;

        [Header("Sub-Views")]
        [SerializeField] private GameObject _entryView;
        [SerializeField] private GameObject _lobbyView;

        [Header("Entry View Controls")]
        [SerializeField] private TMP_InputField _playerNameInput;
        [SerializeField] private TMP_InputField _joinCodeInput;
        [SerializeField] private Button _createRoomButton;
        [SerializeField] private Button _joinRoomButton;
        [SerializeField] private Button _backButton;
        [SerializeField] private Button[] _maxPlayerButtons; // Index 0..4 => 5..9 players
        [SerializeField] private Image[] _maxPlayerButtonBgs;
        [SerializeField] private Button[] _lapButtons; // Index 0..2 => 1, 3, 5 laps
        [SerializeField] private Image[] _lapButtonBgs;

        [Header("Lobby View Controls")]
        [SerializeField] private TMP_Text _roomCodeText;
        [SerializeField] private Button _copyCodeButton;
        [SerializeField] private TMP_Text _playerCountText;
        [SerializeField] private TMP_Text _lobbyHintText;
        [SerializeField] private LobbyPlayerRowUI[] _playerRows;
        [SerializeField] private Button _readyToggleButton;
        [SerializeField] private TMP_Text _readyButtonText;
        [SerializeField] private Button _startRaceButton;
        [SerializeField] private Button _leaveRoomButton;

        [Header("Status Feedback")]
        [SerializeField] private TMP_Text _statusText;

        private int _selectedMaxPlayers = MultiplayerConstants.DefaultMaxPlayers;
        private int _selectedLaps = MultiplayerConstants.DefaultLapCount;
        private string _pendingErrorMessage;

        private void Awake()
        {
            ResolveDependencies();
            WireButtons();

            if (_playerNameInput != null && string.IsNullOrEmpty(_playerNameInput.text))
            {
                _playerNameInput.text = $"RIDER-{UnityEngine.Random.Range(100, 999)}";
            }

            if (_multiplayerPanel != null)
            {
                _multiplayerPanel.SetActive(false);
            }

            RefreshSelectionVisuals();
        }

        private void OnEnable()
        {
            SubscribeServiceEvents();
        }

        private void OnDisable()
        {
            UnsubscribeServiceEvents();
        }

        public void OpenPanel()
        {
            if (_homePanel != null)
            {
                _homePanel.SetActive(false);
            }

            if (_multiplayerPanel != null)
            {
                _multiplayerPanel.SetActive(true);
            }

            bool inRoom = _sessionService != null && _sessionService.IsInRoom;
            ShowSubView(inRoom);
            SetInteractable(true);

            if (!inRoom && !string.IsNullOrEmpty(_pendingErrorMessage))
            {
                SetStatus(_pendingErrorMessage, true);
                _pendingErrorMessage = null;
            }
            else
            {
                SetStatus(
                    inRoom
                        ? $"In room {_sessionService.JoinCode}"
                        : $"Create a room or enter a {MultiplayerConstants.RoomCodeLength}-character code.",
                    false);
            }

            RefreshSelectionVisuals();
        }

        public void ClosePanelToHome()
        {
            _pendingErrorMessage = null;

            if (_multiplayerPanel != null)
            {
                _multiplayerPanel.SetActive(false);
            }

            if (_homePanel != null)
            {
                _homePanel.SetActive(true);
            }
        }

        private void ShowSubView(bool showLobby)
        {
            if (_entryView != null) _entryView.SetActive(!showLobby);
            if (_lobbyView != null) _lobbyView.SetActive(showLobby);
        }

        private void SelectMaxPlayers(int count)
        {
            _selectedMaxPlayers = Mathf.Clamp(count, MultiplayerConstants.RecommendedMinPlayers, MultiplayerConstants.MaxPlayers);
            RefreshSelectionVisuals();
        }

        private void SelectLaps(int laps)
        {
            _selectedLaps = (laps == 1 || laps == 3 || laps == 5) ? laps : MultiplayerConstants.DefaultLapCount;
            RefreshSelectionVisuals();
        }

        private void RefreshSelectionVisuals()
        {
            if (_maxPlayerButtonBgs != null)
            {
                for (int i = 0; i < _maxPlayerButtonBgs.Length; i++)
                {
                    if (_maxPlayerButtonBgs[i] == null) continue;
                    int val = MultiplayerConstants.RecommendedMinPlayers + i;
                    _maxPlayerButtonBgs[i].color = val == _selectedMaxPlayers ? ActivePillColor : InactivePillColor;
                }
            }

            int[] lapVals = { 1, 3, 5 };
            if (_lapButtonBgs != null)
            {
                for (int i = 0; i < _lapButtonBgs.Length && i < lapVals.Length; i++)
                {
                    if (_lapButtonBgs[i] == null) continue;
                    _lapButtonBgs[i].color = lapVals[i] == _selectedLaps ? ActivePillColor : InactivePillColor;
                }
            }
        }

        private async void HandleCreateRoomClicked()
        {
            if (_sessionService == null)
            {
                SetStatus("Multiplayer service is unavailable.", true);
                return;
            }

            _pendingErrorMessage = null;
            SetInteractable(false);
            try
            {
                string playerName = _playerNameInput != null ? _playerNameInput.text : string.Empty;
                bool ok = await _sessionService.CreateRoomAsync(playerName, _selectedMaxPlayers, _selectedLaps);
                if (this == null) return;

                if (ok)
                {
                    ShowSubView(true);
                }
            }
            catch (Exception ex)
            {
                if (this == null) return;
                Debug.LogError($"[MultiplayerRoomUIController] Create room error: {ex.Message}");
                SetStatus($"Could not create room: {ex.Message}", true);
            }
            finally
            {
                if (this != null)
                {
                    SetInteractable(true);
                }
            }
        }

        private async void HandleJoinRoomClicked()
        {
            if (_sessionService == null)
            {
                SetStatus("Multiplayer service is unavailable.", true);
                return;
            }

            string rawCode = _joinCodeInput != null ? _joinCodeInput.text : string.Empty;
            if (!MultiplayerSessionService.TryValidateJoinCode(rawCode, out string normalizedCode, out string validationError))
            {
                SetStatus(validationError, true);
                return;
            }

            if (_joinCodeInput != null)
            {
                _joinCodeInput.text = normalizedCode;
            }

            _pendingErrorMessage = null;
            SetInteractable(false);
            try
            {
                string playerName = _playerNameInput != null ? _playerNameInput.text : string.Empty;
                bool ok = await _sessionService.JoinRoomByCodeAsync(normalizedCode, playerName);
                if (this == null) return;

                if (ok)
                {
                    ShowSubView(true);
                }
            }
            catch (Exception ex)
            {
                if (this == null) return;
                Debug.LogError($"[MultiplayerRoomUIController] Join room error: {ex.Message}");
                SetStatus($"Could not join room: {ex.Message}", true);
            }
            finally
            {
                if (this != null)
                {
                    SetInteractable(true);
                }
            }
        }

        private void HandleCopyCodeClicked()
        {
            if (_sessionService == null || string.IsNullOrEmpty(_sessionService.JoinCode))
            {
                return;
            }

            string code = _sessionService.JoinCode;
            try
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                KalyanCopyToClipboard(code);
#else
                GUIUtility.systemCopyBuffer = code;
#endif
                SetStatus("Room code copied!", false);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MultiplayerRoomUIController] Clipboard copy failed: {ex.Message}");
                SetStatus($"Copy failed. Share code: {code}", true);
            }
        }

        private async void HandleReadyToggleClicked()
        {
            if (_sessionService == null || !_sessionService.IsInRoom)
            {
                return;
            }

            if (_readyToggleButton != null)
            {
                _readyToggleButton.interactable = false;
            }

            try
            {
                await _sessionService.SetLocalReadyAsync(!_sessionService.LocalReady);
            }
            catch (Exception ex)
            {
                if (this == null) return;
                Debug.LogError($"[MultiplayerRoomUIController] Ready toggle error: {ex.Message}");
                SetStatus($"Could not update ready state: {ex.Message}", true);
            }
            finally
            {
                if (this != null)
                {
                    SetInteractable(true);
                }
            }
        }

        private async void HandleStartRaceClicked()
        {
            if (_raceCoordinator == null || _sessionService == null || !_sessionService.IsSessionOwner)
            {
                return;
            }

            SetInteractable(false);
            try
            {
                bool started = await _raceCoordinator.HostStartRaceAsync(_selectedLaps);
                if (this == null) return;

                if (started)
                {
                    SetStatus("Starting race countdown...", false);
                }
            }
            catch (Exception ex)
            {
                if (this == null) return;
                Debug.LogError($"[MultiplayerRoomUIController] Start race error: {ex.Message}");
                SetStatus($"Could not start race: {ex.Message}", true);
            }
            finally
            {
                if (this != null)
                {
                    SetInteractable(true);
                }
            }
        }

        private async void HandleLeaveRoomClicked()
        {
            if (_sessionService == null)
            {
                return;
            }

            _pendingErrorMessage = null;
            SetInteractable(false);
            try
            {
                await _sessionService.LeaveRoomAsync();
                if (this == null) return;

                ShowSubView(false);
            }
            catch (Exception ex)
            {
                if (this == null) return;
                Debug.LogError($"[MultiplayerRoomUIController] Leave room error: {ex.Message}");
                ShowSubView(false);
                SetStatus($"Left room with warning: {ex.Message}", true);
            }
            finally
            {
                if (this != null)
                {
                    SetInteractable(true);
                }
            }
        }

        private void HandleRoomEntered(string code)
        {
            if (_roomCodeText != null)
            {
                _roomCodeText.text = code;
            }

            ShowSubView(true);
        }

        private void HandleRoomLeft()
        {
            ShowSubView(false);
            SetInteractable(true);
        }

        private void HandlePlayersUpdated(IReadOnlyList<RoomPlayerInfo> players)
        {
            if (_sessionService == null)
            {
                return;
            }

            int count = players != null ? players.Count : 0;
            int max = _sessionService.MaxPlayers;

            if (_roomCodeText != null)
            {
                _roomCodeText.text = string.IsNullOrEmpty(_sessionService.JoinCode) ? "------" : _sessionService.JoinCode;
            }

            if (_playerCountText != null)
            {
                _playerCountText.text = $"PLAYERS: {count} / {max}";
            }

            if (_lobbyHintText != null)
            {
                _lobbyHintText.text = count < MultiplayerConstants.RecommendedMinPlayers
                    ? $"Share the code! ({MultiplayerConstants.RecommendedMinPlayers}-{max} players recommended — you can still test now.)"
                    : "All set! Host can start the race.";
            }

            if (_playerRows != null)
            {
                for (int i = 0; i < _playerRows.Length; i++)
                {
                    LobbyPlayerRowUI row = _playerRows[i];
                    if (row == null || row.Root == null) continue;

                    bool slotVisible = i < max;
                    row.Root.SetActive(slotVisible);
                    if (!slotVisible) continue;

                    if (i < count)
                    {
                        RoomPlayerInfo p = players[i];
                        if (row.SlotText != null) row.SlotText.text = $"{i + 1}";
                        if (row.ColorSwatch != null) row.ColorSwatch.color = MultiplayerConstants.GetRacerColor(p.ColorIndex);
                        if (row.NameText != null)
                        {
                            row.NameText.text = p.DisplayName;
                            row.NameText.color = Color.white;
                        }
                        if (row.StatusText != null)
                        {
                            if (p.IsHost)
                            {
                                row.StatusText.text = "HOST";
                                row.StatusText.color = GoldColor;
                            }
                            else if (p.IsReady)
                            {
                                row.StatusText.text = "READY";
                                row.StatusText.color = ReadyGreen;
                            }
                            else
                            {
                                row.StatusText.text = "WAIT";
                                row.StatusText.color = WaitingMuted;
                            }
                        }
                    }
                    else
                    {
                        if (row.SlotText != null) row.SlotText.text = $"{i + 1}";
                        if (row.ColorSwatch != null) row.ColorSwatch.color = new Color(0.25f, 0.28f, 0.34f, 0.6f);
                        if (row.NameText != null)
                        {
                            row.NameText.text = "Open slot";
                            row.NameText.color = WaitingMuted;
                        }
                        if (row.StatusText != null)
                        {
                            row.StatusText.text = "---";
                            row.StatusText.color = WaitingMuted;
                        }
                    }
                }
            }

            bool isOwner = _sessionService.IsSessionOwner;
            if (_startRaceButton != null)
            {
                _startRaceButton.gameObject.SetActive(isOwner);
            }

            if (_readyToggleButton != null)
            {
                _readyToggleButton.gameObject.SetActive(!isOwner);
            }

            if (_readyButtonText != null)
            {
                _readyButtonText.text = _sessionService.LocalReady ? "UNREADY" : "READY UP";
            }
        }

        private void HandleReturnedToLobby()
        {
            if (_sessionService != null && _sessionService.IsInRoom)
            {
                if (_homePanel != null) _homePanel.SetActive(false);
                if (_multiplayerPanel != null) _multiplayerPanel.SetActive(true);
                ShowSubView(true);
                SetInteractable(true);
                SetStatus("Returned to room lobby.", false);
            }
            else
            {
                ClosePanelToHome();
            }
        }

        private void HandleRaceStarted()
        {
            if (_multiplayerPanel != null)
            {
                _multiplayerPanel.SetActive(false);
            }
        }

        private void HandleRaceStateUpdated(RoomRaceStateSnapshot snapshot)
        {
            if (snapshot.RaceState == MultiplayerConstants.RaceStateCountdown
                || snapshot.RaceState == MultiplayerConstants.RaceStateRacing)
            {
                if (_multiplayerPanel != null)
                {
                    _multiplayerPanel.SetActive(false);
                }
            }
        }

        private void HandleStatusChanged(string message)
        {
            SetStatus(message, false);
        }

        private void HandleError(string message)
        {
            if (_multiplayerPanel == null || !_multiplayerPanel.activeInHierarchy)
            {
                _pendingErrorMessage = message;
            }

            SetStatus(message, true);
        }

        private void SetStatus(string message, bool isError)
        {
            if (_statusText == null) return;
            _statusText.text = message;
            _statusText.color = isError ? ErrorCoral : WaitingMuted;
        }

        private void SetInteractable(bool interactable)
        {
            if (_createRoomButton != null) _createRoomButton.interactable = interactable;
            if (_joinRoomButton != null) _joinRoomButton.interactable = interactable;
            if (_startRaceButton != null) _startRaceButton.interactable = interactable;
            if (_readyToggleButton != null) _readyToggleButton.interactable = interactable;
            if (_leaveRoomButton != null) _leaveRoomButton.interactable = interactable;
        }

        private void WireButtons()
        {
            if (_openMultiplayerButton != null)
            {
                _openMultiplayerButton.onClick.RemoveAllListeners();
                _openMultiplayerButton.onClick.AddListener(OpenPanel);
            }
            if (_backButton != null)
            {
                _backButton.onClick.RemoveAllListeners();
                _backButton.onClick.AddListener(ClosePanelToHome);
            }
            if (_createRoomButton != null)
            {
                _createRoomButton.onClick.RemoveAllListeners();
                _createRoomButton.onClick.AddListener(HandleCreateRoomClicked);
            }
            if (_joinRoomButton != null)
            {
                _joinRoomButton.onClick.RemoveAllListeners();
                _joinRoomButton.onClick.AddListener(HandleJoinRoomClicked);
            }
            if (_copyCodeButton != null)
            {
                _copyCodeButton.onClick.RemoveAllListeners();
                _copyCodeButton.onClick.AddListener(HandleCopyCodeClicked);
            }
            if (_readyToggleButton != null)
            {
                _readyToggleButton.onClick.RemoveAllListeners();
                _readyToggleButton.onClick.AddListener(HandleReadyToggleClicked);
            }
            if (_startRaceButton != null)
            {
                _startRaceButton.onClick.RemoveAllListeners();
                _startRaceButton.onClick.AddListener(HandleStartRaceClicked);
            }
            if (_leaveRoomButton != null)
            {
                _leaveRoomButton.onClick.RemoveAllListeners();
                _leaveRoomButton.onClick.AddListener(HandleLeaveRoomClicked);
            }

            if (_maxPlayerButtons != null)
            {
                for (int i = 0; i < _maxPlayerButtons.Length; i++)
                {
                    if (_maxPlayerButtons[i] == null) continue;
                    int val = MultiplayerConstants.RecommendedMinPlayers + i;
                    _maxPlayerButtons[i].onClick.RemoveAllListeners();
                    _maxPlayerButtons[i].onClick.AddListener(() => SelectMaxPlayers(val));
                }
            }

            int[] lapVals = { 1, 3, 5 };
            if (_lapButtons != null)
            {
                for (int i = 0; i < _lapButtons.Length && i < lapVals.Length; i++)
                {
                    if (_lapButtons[i] == null) continue;
                    int val = lapVals[i];
                    _lapButtons[i].onClick.RemoveAllListeners();
                    _lapButtons[i].onClick.AddListener(() => SelectLaps(val));
                }
            }
        }

        private void SubscribeServiceEvents()
        {
            if (_sessionService != null)
            {
                _sessionService.OnRoomEntered -= HandleRoomEntered;
                _sessionService.OnRoomEntered += HandleRoomEntered;
                _sessionService.OnRoomLeft -= HandleRoomLeft;
                _sessionService.OnRoomLeft += HandleRoomLeft;
                _sessionService.OnPlayersUpdated -= HandlePlayersUpdated;
                _sessionService.OnPlayersUpdated += HandlePlayersUpdated;
                _sessionService.OnRaceStateUpdated -= HandleRaceStateUpdated;
                _sessionService.OnRaceStateUpdated += HandleRaceStateUpdated;
                _sessionService.OnStatusChanged -= HandleStatusChanged;
                _sessionService.OnStatusChanged += HandleStatusChanged;
                _sessionService.OnError -= HandleError;
                _sessionService.OnError += HandleError;
            }

            if (_raceCoordinator != null)
            {
                _raceCoordinator.OnMultiplayerRaceStarted -= HandleRaceStarted;
                _raceCoordinator.OnMultiplayerRaceStarted += HandleRaceStarted;
                _raceCoordinator.OnMultiplayerReturnedToLobby -= HandleReturnedToLobby;
                _raceCoordinator.OnMultiplayerReturnedToLobby += HandleReturnedToLobby;
            }
        }

        private void UnsubscribeServiceEvents()
        {
            if (_sessionService != null)
            {
                _sessionService.OnRoomEntered -= HandleRoomEntered;
                _sessionService.OnRoomLeft -= HandleRoomLeft;
                _sessionService.OnPlayersUpdated -= HandlePlayersUpdated;
                _sessionService.OnRaceStateUpdated -= HandleRaceStateUpdated;
                _sessionService.OnStatusChanged -= HandleStatusChanged;
                _sessionService.OnError -= HandleError;
            }

            if (_raceCoordinator != null)
            {
                _raceCoordinator.OnMultiplayerRaceStarted -= HandleRaceStarted;
                _raceCoordinator.OnMultiplayerReturnedToLobby -= HandleReturnedToLobby;
            }
        }

        private void ResolveDependencies()
        {
            if (_sessionService == null) _sessionService = FindFirstObjectByType<MultiplayerSessionService>();
            if (_raceCoordinator == null) _raceCoordinator = FindFirstObjectByType<MultiplayerRaceCoordinator>();
        }
    }
}
