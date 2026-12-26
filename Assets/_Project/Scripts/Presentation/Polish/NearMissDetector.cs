using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using KalyanRush.Presentation.VFX;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Presentation.Polish
{
    /// <summary>
    /// Zero-GC high-speed near-miss detector driven via <see cref="SimulationRunner"/> (<see cref="ITickable"/>).
    /// Scans nearby AI competitors via <see cref="IRaceContext.GetNearbyCompetitorsNonAlloc"/> and
    /// solid traffic obstacles strictly on the <c>TrafficSolid</c> layer (never <c>TrackWall</c>).
    /// Enforces 0.35s post-collision suppression, per-target exit/re-arm tracking, and 0.65s global cooldown.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NearMissDetector : MonoBehaviour, ITickable
    {
        private const int BufferCapacity = 8;
        private const int CompetitorIdBase = 1000000000;
        private const string TrafficSolidLayerName = "TrafficSolid";
        private const string DefaultCalloutLabel = "NEAR MISS!";

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private RaceContextProvider _raceContextProvider;
        [SerializeField] private GameFeelController _gameFeelController;
        [SerializeField] private Transform _playerTransform;
        [SerializeField] private Rigidbody _playerRigidbody;
        [SerializeField] private int _playerRacerId = 0;

        [Header("Detection Tuning")]
        [Min(20f)]
        [SerializeField] private float _minSpeedKmh = 65f;
        [Min(1f)]
        [SerializeField] private float _nearMissRadius = 3.2f;
        [Min(0f)]
        [SerializeField] private float _postCollisionSuppressionSeconds = 0.35f;
        [Min(0.1f)]
        [SerializeField] private float _globalCooldownSeconds = 0.65f;

        [Header("HUD Callout (Canvas_GameFeel)")]
        [SerializeField] private CanvasGroup _calloutCanvasGroup;
        [SerializeField] private TMP_Text _calloutText;
        [SerializeField] private RectTransform _calloutRect;
        [Min(0.15f)]
        [SerializeField] private float _calloutDuration = 0.75f;

        // Pre-allocated zero-GC buffers
        private readonly CompetitorSnapshot[] _competitorBuffer = new CompetitorSnapshot[BufferCapacity];
        private readonly Collider[] _trafficColliderBuffer = new Collider[BufferCapacity];
        private readonly int[] _activeNearbyIds = new int[BufferCapacity];
        private readonly int[] _nextActiveNearbyIds = new int[BufferCapacity];
        private int _activeNearbyCount;

        private IRaceFlowState _boundFlow;
        private IRacerFeedbackEvents _boundFeedback;
        private IRaceContext _raceContext;
        private int _trafficSolidLayerMask;
        private bool _isRegistered;
        private bool _hasStarted;
        private RaceState _currentState = RaceState.Home;

        private float _postCollisionSuppressTimer;
        private float _globalCooldownTimer;
        private float _calloutTimer;
        private float _lastAppliedCalloutAlpha = -1f;

        public event System.Action OnNearMissTriggered;

        public void Configure(
            SimulationRunner runner,
            RaceContextProvider raceContextProvider,
            GameFeelController gameFeelController,
            Transform playerTransform,
            CanvasGroup calloutCanvasGroup,
            TMP_Text calloutText,
            RectTransform calloutRect)
        {
            _simulationRunner = runner;
            _raceContextProvider = raceContextProvider;
            _raceContext = raceContextProvider;
            _gameFeelController = gameFeelController;
            _playerTransform = playerTransform;
            if (playerTransform != null && _playerRigidbody == null)
            {
                _playerRigidbody = playerTransform.GetComponent<Rigidbody>();
            }
            _calloutCanvasGroup = calloutCanvasGroup;
            _calloutText = calloutText;
            _calloutRect = calloutRect;

            EnforceCalloutRaycastFalse();
            ResetState();
        }

        public void BindPlayerTarget(Transform playerTransform, Rigidbody playerRigidbody, int playerRacerId = 0)
        {
            _playerTransform = playerTransform;
            _playerRigidbody = playerRigidbody != null
                ? playerRigidbody
                : (playerTransform != null ? playerTransform.GetComponent<Rigidbody>() : null);
            _playerRacerId = playerRacerId;
            ResetState();
        }

        private void Awake()
        {
            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            }
            if (_raceContextProvider == null)
            {
                _raceContextProvider = FindFirstObjectByType<RaceContextProvider>();
            }
            _raceContext = _raceContextProvider;

            if (_gameFeelController == null)
            {
                _gameFeelController = FindFirstObjectByType<GameFeelController>();
            }
            if (_playerTransform == null)
            {
                LocalScootyInput localInput = FindFirstObjectByType<LocalScootyInput>();
                if (localInput != null)
                {
                    _playerTransform = localInput.transform;
                    _playerRigidbody = localInput.GetComponent<Rigidbody>();
                }
            }
            else if (_playerRigidbody == null)
            {
                _playerRigidbody = _playerTransform.GetComponent<Rigidbody>();
            }

            int trafficLayer = LayerMask.NameToLayer(TrafficSolidLayerName);
            _trafficSolidLayerMask = trafficLayer >= 0 ? (1 << trafficLayer) : 0;

            EnforceCalloutRaycastFalse();
            HideCalloutImmediate();
        }

        private void Start()
        {
            _hasStarted = true;
            RegisterWithRunner();
            BindHubEvents();
        }

        private void OnEnable()
        {
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered += HandleFeedbackRegistered;

            if (_hasStarted)
            {
                RegisterWithRunner();
                BindHubEvents();
            }
        }

        private void OnDisable()
        {
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            RaceFlowHub.OnPlayerFeedbackRegistered -= HandleFeedbackRegistered;
            UnbindHubEvents();
            UnregisterFromRunner();
            ResetState();
        }

        /// <summary>
        /// Clears active tracking, cooldowns, and HUD callout state cleanly.
        /// </summary>
        public void ResetState()
        {
            _activeNearbyCount = 0;
            _postCollisionSuppressTimer = 0f;
            _globalCooldownTimer = 0f;
            _calloutTimer = 0f;
            for (int i = 0; i < BufferCapacity; i++)
            {
                _activeNearbyIds[i] = 0;
                _nextActiveNearbyIds[i] = 0;
            }
            HideCalloutImmediate();
        }

        public void Tick(float dt)
        {
            if (dt <= 0f)
            {
                return;
            }

            if (!ReferenceEquals(_boundFlow, RaceFlowHub.Flow))
            {
                BindFlow(RaceFlowHub.Flow);
            }
            if (!ReferenceEquals(_boundFeedback, RaceFlowHub.PlayerFeedback))
            {
                BindFeedback(RaceFlowHub.PlayerFeedback);
            }

            if (_currentState == RaceState.Paused)
            {
                return;
            }

            float safeDt = dt > 0.05f ? 0.05f : dt;
            UpdateCalloutAnimation(safeDt);

            if (_currentState != RaceState.Racing)
            {
                if (_activeNearbyCount > 0)
                {
                    _activeNearbyCount = 0;
                }
                return;
            }

            if (_postCollisionSuppressTimer > 0f)
            {
                _postCollisionSuppressTimer = Mathf.Max(0f, _postCollisionSuppressTimer - safeDt);
            }
            if (_globalCooldownTimer > 0f)
            {
                _globalCooldownTimer = Mathf.Max(0f, _globalCooldownTimer - safeDt);
            }

            if (_playerTransform == null || _boundFeedback == null)
            {
                return;
            }

            float speedKmh = _boundFeedback.SpeedKmh;
            Vector3 origin = _playerTransform.position;

            // Scan nearby competitors + TrafficSolid colliders (NEVER TrackWall) to maintain exit/re-arm set
            int nextCount = 0;
            bool hasNewTarget = false;
            Vector3 bestTargetPos = origin + _playerTransform.forward;
            float bestDistSqr = float.MaxValue;

            if (_raceContext != null)
            {
                int compCount = _raceContext.GetNearbyCompetitorsNonAlloc(
                    _playerRacerId,
                    origin,
                    _nearMissRadius,
                    _competitorBuffer);

                for (int i = 0; i < compCount; i++)
                {
                    int targetId = CompetitorIdBase + _competitorBuffer[i].RacerId;
                    if (ContainsId(_nextActiveNearbyIds, nextCount, targetId))
                    {
                        continue;
                    }

                    if (nextCount < BufferCapacity)
                    {
                        _nextActiveNearbyIds[nextCount++] = targetId;
                    }

                    if (!ContainsId(_activeNearbyIds, _activeNearbyCount, targetId))
                    {
                        Vector3 candidatePos = _competitorBuffer[i].Position;
                        float dSqr = (candidatePos - origin).sqrMagnitude;
                        if (dSqr < bestDistSqr)
                        {
                            bestDistSqr = dSqr;
                            bestTargetPos = candidatePos;
                        }
                        hasNewTarget = true;
                    }
                }
            }

            if (_trafficSolidLayerMask != 0)
            {
                int colCount = Physics.OverlapSphereNonAlloc(
                    origin,
                    _nearMissRadius,
                    _trafficColliderBuffer,
                    _trafficSolidLayerMask,
                    QueryTriggerInteraction.Ignore);

                for (int i = 0; i < colCount; i++)
                {
                    Collider col = _trafficColliderBuffer[i];
                    if (col == null) continue;
                    if (col.transform == _playerTransform || col.transform.IsChildOf(_playerTransform)) continue;
                    if (_playerRigidbody != null && col.attachedRigidbody == _playerRigidbody) continue;

                    int targetId = col.attachedRigidbody != null
                        ? col.attachedRigidbody.GetInstanceID()
                        : col.GetInstanceID();

                    if (ContainsId(_nextActiveNearbyIds, nextCount, targetId))
                    {
                        continue;
                    }

                    if (nextCount < BufferCapacity)
                    {
                        _nextActiveNearbyIds[nextCount++] = targetId;
                    }

                    if (!ContainsId(_activeNearbyIds, _activeNearbyCount, targetId))
                    {
                        // Bounds.ClosestPoint avoids MeshCollider non-convex warnings cleanly
                        Vector3 candidatePos = col.bounds.ClosestPoint(origin);
                        float dSqr = (candidatePos - origin).sqrMagnitude;
                        if (dSqr < bestDistSqr)
                        {
                            bestDistSqr = dSqr;
                            bestTargetPos = candidatePos;
                        }
                        hasNewTarget = true;
                    }
                }
            }

            for (int i = 0; i < nextCount; i++)
            {
                _activeNearbyIds[i] = _nextActiveNearbyIds[i];
            }
            _activeNearbyCount = nextCount;

            if (!hasNewTarget ||
                speedKmh < _minSpeedKmh ||
                _postCollisionSuppressTimer > 0f ||
                _globalCooldownTimer > 0f)
            {
                return;
            }

            TriggerNearMiss(origin, bestTargetPos);
        }

        private void TriggerNearMiss(Vector3 playerPos, Vector3 targetPos)
        {
            _globalCooldownTimer = _globalCooldownSeconds;
            OnNearMissTriggered?.Invoke();

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayRaceSfx(AudioManager.RaceSfxType.NearMissWhoosh);
            }

            Vector3 midpoint = (playerPos + targetPos) * 0.5f + Vector3.up * 0.55f;
            Vector3 awayDir = playerPos - targetPos;
            awayDir.y = 0f;
            Quaternion sparkRot = awayDir.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(awayDir.normalized, Vector3.up)
                : (_playerTransform != null ? _playerTransform.rotation : Quaternion.identity);

            if (VFXPoolManager.Instance != null)
            {
                VFXPoolManager.Instance.Spawn(ExtendedVfxKind.NearMissSpark, midpoint, sparkRot, 1f, false);
            }

            if (_gameFeelController != null)
            {
                _gameFeelController.TriggerNearMissPulse();
            }

            StartCalloutPulse();
        }

        private void StartCalloutPulse()
        {
            _calloutTimer = _calloutDuration;
            if (_calloutText != null)
            {
                _calloutText.text = DefaultCalloutLabel;
            }
            if (_calloutCanvasGroup != null)
            {
                if (!_calloutCanvasGroup.gameObject.activeSelf)
                {
                    _calloutCanvasGroup.gameObject.SetActive(true);
                }
                ApplyCalloutAlpha(1f);
            }
            if (_calloutRect != null)
            {
                _calloutRect.localScale = new Vector3(1.22f, 1.22f, 1f);
            }
        }

        private void UpdateCalloutAnimation(float dt)
        {
            if (_calloutTimer <= 0f)
            {
                if (_lastAppliedCalloutAlpha > 0f)
                {
                    HideCalloutImmediate();
                }
                return;
            }

            _calloutTimer = Mathf.Max(0f, _calloutTimer - dt);
            float norm = _calloutDuration > 0.001f ? (_calloutTimer / _calloutDuration) : 0f;

            // Quick hold then smooth fade
            float alpha = norm > 0.45f ? 1f : Mathf.Clamp01(norm / 0.45f);
            ApplyCalloutAlpha(alpha);

            if (_calloutRect != null)
            {
                float progress = 1f - norm;
                float popT = Mathf.Clamp01(progress / 0.25f);
                float scale = Mathf.Lerp(1.22f, 1.0f, popT);
                _calloutRect.localScale = new Vector3(scale, scale, 1f);
            }

            if (_calloutTimer <= 0f)
            {
                HideCalloutImmediate();
            }
        }

        private void ApplyCalloutAlpha(float alpha)
        {
            float clamped = Mathf.Clamp01(alpha);
            _lastAppliedCalloutAlpha = clamped;
            if (_calloutCanvasGroup != null)
            {
                _calloutCanvasGroup.alpha = clamped;
            }
        }

        private void HideCalloutImmediate()
        {
            _lastAppliedCalloutAlpha = 0f;
            if (_calloutCanvasGroup != null)
            {
                _calloutCanvasGroup.alpha = 0f;
                if (_calloutCanvasGroup.gameObject.activeSelf)
                {
                    _calloutCanvasGroup.gameObject.SetActive(false);
                }
            }
            if (_calloutRect != null)
            {
                _calloutRect.localScale = Vector3.one;
            }
        }

        private void EnforceCalloutRaycastFalse()
        {
            if (_calloutText != null)
            {
                _calloutText.raycastTarget = false;
            }

            if (_calloutCanvasGroup == null) return;
            _calloutCanvasGroup.blocksRaycasts = false;
            _calloutCanvasGroup.interactable = false;

            Graphic[] graphics = _calloutCanvasGroup.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                if (graphics[i] != null)
                {
                    graphics[i].raycastTarget = false;
                }
            }
        }

        private static bool ContainsId(int[] buffer, int count, int id)
        {
            for (int i = 0; i < count; i++)
            {
                if (buffer[i] == id)
                {
                    return true;
                }
            }
            return false;
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void HandleFeedbackRegistered(IRacerFeedbackEvents feedback)
        {
            BindFeedback(feedback);
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            _currentState = newState;
            if (newState == RaceState.Home || newState == RaceState.Countdown || newState == RaceState.Finished)
            {
                ResetState();
            }
        }

        private void HandleCollisionImpact(Vector3 contactPoint, Vector3 contactNormal, float impactSpeed, bool hitCompetitor)
        {
            _postCollisionSuppressTimer = _postCollisionSuppressionSeconds;
        }

        private void HandleRespawnTriggered()
        {
            _postCollisionSuppressTimer = _postCollisionSuppressionSeconds;
            _activeNearbyCount = 0;
        }

        private void BindHubEvents()
        {
            BindFlow(RaceFlowHub.Flow);
            BindFeedback(RaceFlowHub.PlayerFeedback);
        }

        private void UnbindHubEvents()
        {
            BindFlow(null);
            BindFeedback(null);
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_boundFlow, flow)) return;

            if (_boundFlow != null)
            {
                _boundFlow.OnRaceStateChanged -= HandleRaceStateChanged;
            }

            _boundFlow = flow;
            if (_boundFlow != null)
            {
                _boundFlow.OnRaceStateChanged += HandleRaceStateChanged;
                _currentState = _boundFlow.CurrentState;
            }
        }

        private void BindFeedback(IRacerFeedbackEvents feedback)
        {
            if (ReferenceEquals(_boundFeedback, feedback)) return;

            if (_boundFeedback != null)
            {
                _boundFeedback.OnCollisionImpact -= HandleCollisionImpact;
                _boundFeedback.OnRespawnTriggered -= HandleRespawnTriggered;
            }

            _boundFeedback = feedback;
            if (_boundFeedback != null)
            {
                _boundFeedback.OnCollisionImpact += HandleCollisionImpact;
                _boundFeedback.OnRespawnTriggered += HandleRespawnTriggered;
            }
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
