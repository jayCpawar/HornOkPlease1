using System;
using KalyanRush.Core;
using KalyanRush.Presentation.VFX;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Decoupled read-only bridge implementing <see cref="IRacerFeedbackEvents"/> for the player
    /// <see cref="ScootyMotor"/>. Registers with <see cref="RaceFlowHub"/> so VFX and Game Feel
    /// systems consume telemetry and impact events without touching core vehicle physics.
    /// Zero per-frame GC and zero Update/FixedUpdate overhead.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RacerFeedbackBridge : MonoBehaviour, IRacerFeedbackEvents
    {
        [Header("Dependencies")]
        [SerializeField] private ScootyMotor _playerMotor;
        [SerializeField] private Transform _playerTransform;

        [Header("Collision Relay Coordination")]
        [SerializeField] private bool _useCollisionRelayForBearable = true;

        private bool _isSubscribed;
        private bool _wasInRespawn;
        private bool _hasCollisionRelay;
        private float _lastImpactTime = -10f;

        public ScootyMotor PlayerMotor => _playerMotor;

        public float SpeedNormalized => _playerMotor != null ? _playerMotor.Telemetry.NormalizedSpeed : 0f;
        public float SpeedKmh => _playerMotor != null ? _playerMotor.Telemetry.SpeedKmh : 0f;
        public bool IsDrifting => _playerMotor != null && _playerMotor.Telemetry.IsDrifting;

        public float DriftDirection
        {
            get
            {
                if (_playerMotor == null) return 0f;
                ref readonly ScootyTelemetry t = ref _playerMotor.Telemetry;
                if (!t.IsDrifting) return 0f;

                float slip = t.DriftSlipAngle;
                if (Mathf.Abs(slip) > 0.5f)
                {
                    return slip > 0f ? 1f : -1f;
                }

                float steer = t.SteerVisualAngle;
                if (Mathf.Abs(steer) > 0.5f)
                {
                    return steer > 0f ? 1f : -1f;
                }

                return 0f;
            }
        }

        public bool IsBoosting => _playerMotor != null && _playerMotor.Telemetry.IsBoosting;
        public bool IsGrounded => _playerMotor != null && _playerMotor.Telemetry.IsGrounded;
        public float BoostAmount => _playerMotor != null ? _playerMotor.Telemetry.BoostAmount : 0f;

        /// <summary>
        /// Fired on wall/barrier/competitor impacts: (contactPoint, contactNormal, impactSpeed, hitCompetitor).
        /// </summary>
        public event Action<Vector3, Vector3, float, bool> OnCollisionImpact;

        /// <summary>
        /// Fired when high-speed crash or manual reset triggers a respawn.
        /// </summary>
        public event Action OnRespawnTriggered;

        public void Initialize(ScootyMotor playerMotor)
        {
            if (_playerMotor == playerMotor && _isSubscribed)
            {
                return;
            }

            UnsubscribeFromMotor();
            _playerMotor = playerMotor;
            _playerTransform = playerMotor != null ? playerMotor.transform : null;
            RefreshCollisionRelayCache();

            if (isActiveAndEnabled)
            {
                SubscribeToMotor();
                RaceFlowHub.RegisterPlayerFeedback(this);
            }
        }

        /// <summary>
        /// Raises a collision impact event directly (e.g. from competitor-to-player contact or test harnesses).
        /// </summary>
        public void NotifyCollisionImpact(Vector3 contactPoint, Vector3 contactNormal, float impactSpeed, bool hitCompetitor)
        {
            _lastImpactTime = Time.unscaledTime;
            OnCollisionImpact?.Invoke(contactPoint, contactNormal, impactSpeed, hitCompetitor);
        }

        private void Awake()
        {
            if (_playerMotor == null)
            {
                LocalScootyInput localInput = FindFirstObjectByType<LocalScootyInput>();
                if (localInput != null)
                {
                    _playerMotor = localInput.GetComponent<ScootyMotor>();
                }
            }

            if (_playerTransform == null && _playerMotor != null)
            {
                _playerTransform = _playerMotor.transform;
            }

            RefreshCollisionRelayCache();
        }

        private void RefreshCollisionRelayCache()
        {
            _hasCollisionRelay = GetComponent<CollisionVfxRelay>() != null
                || (_playerMotor != null && _playerMotor.GetComponent<CollisionVfxRelay>() != null)
                || (_playerTransform != null && _playerTransform.GetComponent<CollisionVfxRelay>() != null);
        }

        private void OnEnable()
        {
            RefreshCollisionRelayCache();
            SubscribeToMotor();
            RaceFlowHub.RegisterPlayerFeedback(this);
        }

        private void OnDisable()
        {
            UnsubscribeFromMotor();
            RaceFlowHub.UnregisterPlayerFeedback(this);
        }

        private void SubscribeToMotor()
        {
            if (_isSubscribed || _playerMotor == null)
            {
                return;
            }

            _playerMotor.OnBearableImpact += HandleBearableImpact;
            _playerMotor.OnWipeout += HandleWipeout;
            _playerMotor.OnRespawnComplete += HandleRespawnComplete;
            _isSubscribed = true;
        }

        private void UnsubscribeFromMotor()
        {
            if (!_isSubscribed || _playerMotor == null)
            {
                _isSubscribed = false;
                return;
            }

            _playerMotor.OnBearableImpact -= HandleBearableImpact;
            _playerMotor.OnWipeout -= HandleWipeout;
            _playerMotor.OnRespawnComplete -= HandleRespawnComplete;
            _isSubscribed = false;
        }

        private void HandleBearableImpact(float intensity, Vector3 contactPoint)
        {
            if (_useCollisionRelayForBearable && _hasCollisionRelay)
            {
                return;
            }

            Vector3 normal = ComputeApproxNormal(contactPoint);
            float approxSpeed = Mathf.Max(intensity * 25f, SpeedKmh * 0.27778f);
            bool hitCompetitor = IsLikelyCompetitorContact(contactPoint);
            OnCollisionImpact?.Invoke(contactPoint, normal, approxSpeed, hitCompetitor);
        }

        private void HandleWipeout(float tiltSide, Vector3 hitPoint)
        {
            _wasInRespawn = true;
            if (Time.unscaledTime - _lastImpactTime >= 0.05f)
            {
                Vector3 normal = ComputeApproxNormal(hitPoint);
                float impactSpeed = Mathf.Max(18f, SpeedKmh * 0.27778f);
                bool hitCompetitor = IsLikelyCompetitorContact(hitPoint);
                OnCollisionImpact?.Invoke(hitPoint, normal, impactSpeed, hitCompetitor);
            }
            OnRespawnTriggered?.Invoke();
        }

        private void HandleRespawnComplete()
        {
            if (!_wasInRespawn)
            {
                // Manual respawn (without preceding wipeout) still notifies listeners.
                OnRespawnTriggered?.Invoke();
            }

            _wasInRespawn = false;
        }

        private Vector3 ComputeApproxNormal(Vector3 contactPoint)
        {
            Transform refTransform = _playerTransform != null
                ? _playerTransform
                : (_playerMotor != null ? _playerMotor.transform : null);

            if (refTransform == null)
            {
                return Vector3.up;
            }

            Vector3 delta = refTransform.position - contactPoint;
            if (delta.sqrMagnitude > 0.0001f)
            {
                return delta.normalized;
            }

            return -refTransform.forward;
        }

        private bool IsLikelyCompetitorContact(Vector3 contactPoint)
        {
            RaceContextProvider ctx = RaceContextProviderCache.Instance;
            if (ctx == null)
            {
                return false;
            }

            CompetitorSnapshot[] buffer = RaceContextProviderCache.NearbyBuffer;
            int count = ctx.GetNearbyCompetitorsNonAlloc(0, contactPoint, 2.2f, buffer);
            return count > 0;
        }

        private static class RaceContextProviderCache
        {
            private static RaceContextProvider _instance;
            public static readonly CompetitorSnapshot[] NearbyBuffer = new CompetitorSnapshot[4];

            public static RaceContextProvider Instance
            {
                get
                {
                    if (_instance == null)
                    {
                        _instance = FindFirstObjectByType<RaceContextProvider>();
                    }
                    return _instance;
                }
            }

            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
            private static void ResetCache()
            {
                _instance = null;
            }
        }
    }
}
