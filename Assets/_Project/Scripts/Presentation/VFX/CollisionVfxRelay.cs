using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation.VFX
{
    /// <summary>
    /// Zero-GC exact-contact collision relay attached to each scooty (player and AI).
    /// Scans <see cref="Collision.GetContact"/> without allocations, enforces a 0.15s per-target
    /// cooldown table, classifies Tier 1 Light Scrape vs Tier 2 Heavy Crash, aligns pooled VFX
    /// to contact normal/tangent, triggers 3D collision audio, and forwards true player impact
    /// vectors to <see cref="RacerFeedbackBridge"/>.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-10)]
    public sealed class CollisionVfxRelay : MonoBehaviour
    {
        private const int CooldownTableSize = 8;
        private const float DefaultHeavyCrashClosingSpeedMps = 16f;
        private const float DefaultContactCooldownSeconds = 0.15f;
        private const float MinEnterRelSpeedSqr = 0.25f;
        private const float MinStayRelSpeedSqr = 1.0f;

        [Header("Dependencies")]
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private RacerFeedbackBridge _feedbackBridge;
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private bool _isAI;

        [Header("Impact Classification")]
        [SerializeField] private float _heavyCrashClosingSpeedMps = DefaultHeavyCrashClosingSpeedMps;
        [SerializeField] private float _contactCooldownSeconds = DefaultContactCooldownSeconds;

        // Pre-allocated fixed per-target cooldown table (zero GC).
        private readonly int[] _cooldownTargetIds = new int[CooldownTableSize];
        private readonly float[] _cooldownTimestamps = new float[CooldownTableSize];
        private int _cooldownCursor;

        private int _trackRoadLayer = -1;
        private int _scootyLayer = -1;
        private int _scootyGhostedLayer = -1;
        private bool _isMotorSubscribed;
        private float _lastHeavyImpactTime = -10f;
        private float _lastWipeoutTime = -10f;

        public bool IsAI => _isAI;

        public void Configure(bool isAI, SimulationRunner runner)
        {
            _isAI = isAI;
            if (runner != null)
            {
                _simulationRunner = runner;
            }

            if (_isAI)
            {
                _feedbackBridge = null;
            }
            else if (_feedbackBridge == null)
            {
                _feedbackBridge = GetComponent<RacerFeedbackBridge>();
                if (_feedbackBridge == null)
                {
                    _feedbackBridge = FindFirstObjectByType<RacerFeedbackBridge>();
                }
            }
        }

        private void Awake()
        {
            if (_motor == null)
            {
                _motor = GetComponent<ScootyMotor>();
            }

            _trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            _scootyLayer = LayerMask.NameToLayer("Scooty");
            _scootyGhostedLayer = LayerMask.NameToLayer("ScootyGhosted");
        }

        private void Start()
        {
            if (!_isAI && GetComponent<AIInputProvider>() != null)
            {
                _isAI = true;
                _feedbackBridge = null;
            }
            else if (!_isAI && _feedbackBridge == null)
            {
                _feedbackBridge = GetComponent<RacerFeedbackBridge>();
                if (_feedbackBridge == null)
                {
                    _feedbackBridge = FindFirstObjectByType<RacerFeedbackBridge>();
                }
            }
        }

        private void OnEnable()
        {
            ClearCooldownTable();
            SubscribeToMotor();
        }

        private void OnDisable()
        {
            UnsubscribeFromMotor();
        }

        private void OnCollisionEnter(Collision col)
        {
            ProcessCollision(col, isStay: false);
        }

        private void OnCollisionStay(Collision col)
        {
            ProcessCollision(col, isStay: true);
        }

        private void ProcessCollision(Collision col, bool isStay)
        {
            if (!isActiveAndEnabled || col == null) return;
            int contactCount = col.contactCount;
            if (contactCount <= 0) return;

            if (_motor != null && _motor.Telemetry.LifeState == ScootyLifeState.Wipeout)
            {
                return;
            }

            float now = Time.time;
            if (now - _lastWipeoutTime < 0.25f)
            {
                return;
            }

            GameObject otherGo = col.gameObject;
            int otherLayer = otherGo.layer;
            if (_trackRoadLayer >= 0 && otherLayer == _trackRoadLayer)
            {
                return;
            }

            Vector3 relVel = col.relativeVelocity;
            float minVelSqr = isStay ? MinStayRelSpeedSqr : MinEnterRelSpeedSqr;
            if (relVel.sqrMagnitude < minVelSqr)
            {
                return;
            }

            // Zero-GC contact scan via col.GetContact(i) ignoring vertical-only floor contacts.
            bool found = false;
            Vector3 bestPoint = Vector3.zero;
            Vector3 bestNormal = Vector3.zero;
            float bestClosingSpeed = float.MinValue;

            for (int i = 0; i < contactCount; i++)
            {
                ContactPoint cp = col.GetContact(i);
                Vector3 horizNormal = new Vector3(cp.normal.x, 0f, cp.normal.z);
                float nSq = horizNormal.sqrMagnitude;
                if (nSq < 0.01f)
                {
                    continue;
                }

                horizNormal /= Mathf.Sqrt(nSq);
                float contactClosing = isStay
                    ? Vector3.Dot(-relVel, horizNormal)
                    : Mathf.Abs(Vector3.Dot(relVel, horizNormal));
                if (!found || contactClosing > bestClosingSpeed)
                {
                    found = true;
                    bestClosingSpeed = contactClosing;
                    bestNormal = horizNormal;
                    bestPoint = cp.point;
                }
            }

            if (!found)
            {
                return;
            }

            int targetId = col.collider != null ? col.collider.GetInstanceID() : otherGo.GetInstanceID();
            if (!TryConsumeTargetCooldown(targetId, now))
            {
                return;
            }

            float closingSpeed = isStay
                ? Mathf.Max(0f, Vector3.Dot(-relVel, bestNormal))
                : Mathf.Abs(Vector3.Dot(relVel, bestNormal));
            bool isHeavy = !isStay && closingSpeed >= _heavyCrashClosingSpeedMps;
            bool hitCompetitor = _scootyLayer >= 0 && (otherLayer == _scootyLayer || otherLayer == _scootyGhostedLayer);

            if (isHeavy)
            {
                Quaternion normalRot = Quaternion.LookRotation(bestNormal, Vector3.up);
                float heavyScale = Mathf.Lerp(1.0f, 1.35f, Mathf.Clamp01((closingSpeed - _heavyCrashClosingSpeedMps) / 18f));
                VFXPoolManager.Instance?.Spawn(ExtendedVfxKind.HeavyCrashImpact, bestPoint, normalRot, heavyScale, _isAI);
                _lastHeavyImpactTime = now;
            }
            else
            {
                Vector3 tangent = Vector3.ProjectOnPlane(relVel, bestNormal);
                Vector3 sprayDir = tangent.sqrMagnitude > 0.01f
                    ? tangent.normalized
                    : Vector3.Cross(Vector3.up, bestNormal).normalized;
                if (sprayDir.sqrMagnitude < 0.001f)
                {
                    sprayDir = bestNormal;
                }

                Quaternion scrapeRot = Quaternion.LookRotation(sprayDir, Vector3.up);
                float scrapeScale = hitCompetitor
                    ? 1.1f
                    : Mathf.Lerp(0.75f, 1.15f, Mathf.Clamp01(closingSpeed / Mathf.Max(1f, _heavyCrashClosingSpeedMps)));
                VFXPoolManager.Instance?.Spawn(ExtendedVfxKind.LightScrapeSparks, bestPoint, scrapeRot, scrapeScale, _isAI);
            }

            AudioManager.Instance?.PlayCollisionImpact(bestPoint, closingSpeed, isHeavy, targetId);

            if (!_isAI && _feedbackBridge != null)
            {
                _feedbackBridge.NotifyCollisionImpact(bestPoint, bestNormal, closingSpeed, hitCompetitor);
            }
        }

        private void HandleMotorWipeout(float tiltSide, Vector3 hitPoint)
        {
            float now = Time.time;
            _lastWipeoutTime = now;
            if (now - _lastHeavyImpactTime < 0.25f)
            {
                return;
            }

            _lastHeavyImpactTime = now;

            Vector3 approxNormal = transform.position - hitPoint;
            approxNormal.y = 0f;
            if (approxNormal.sqrMagnitude < 0.0001f)
            {
                approxNormal = -transform.forward;
                approxNormal.y = 0f;
            }
            approxNormal = approxNormal.sqrMagnitude > 0.0001f ? approxNormal.normalized : Vector3.forward;

            Quaternion rot = Quaternion.LookRotation(approxNormal, Vector3.up);
            float impactSpeed = _motor != null
                ? Mathf.Max(_heavyCrashClosingSpeedMps, Mathf.Abs(_motor.ForwardSpeedMps))
                : _heavyCrashClosingSpeedMps;

            VFXPoolManager.Instance?.Spawn(ExtendedVfxKind.HeavyCrashImpact, hitPoint, rot, 1.15f, _isAI);
            AudioManager.Instance?.PlayCollisionImpact(hitPoint, impactSpeed, true, gameObject.GetInstanceID());
        }

        private bool TryConsumeTargetCooldown(int targetId, float now)
        {
            int freeSlot = -1;
            for (int i = 0; i < CooldownTableSize; i++)
            {
                int storedId = _cooldownTargetIds[i];
                if (storedId == targetId)
                {
                    if (now - _cooldownTimestamps[i] < _contactCooldownSeconds)
                    {
                        return false;
                    }

                    _cooldownTimestamps[i] = now;
                    return true;
                }

                if (freeSlot < 0 && (storedId == 0 || now - _cooldownTimestamps[i] >= _contactCooldownSeconds))
                {
                    freeSlot = i;
                }
            }

            if (freeSlot < 0)
            {
                freeSlot = _cooldownCursor;
                _cooldownCursor = (_cooldownCursor + 1) % CooldownTableSize;
            }

            _cooldownTargetIds[freeSlot] = targetId;
            _cooldownTimestamps[freeSlot] = now;
            return true;
        }

        private void ClearCooldownTable()
        {
            for (int i = 0; i < CooldownTableSize; i++)
            {
                _cooldownTargetIds[i] = 0;
                _cooldownTimestamps[i] = -10f;
            }
            _cooldownCursor = 0;
            _lastHeavyImpactTime = -10f;
            _lastWipeoutTime = -10f;
        }

        private void SubscribeToMotor()
        {
            if (_isMotorSubscribed || _motor == null) return;
            _motor.OnWipeout += HandleMotorWipeout;
            _isMotorSubscribed = true;
        }

        private void UnsubscribeFromMotor()
        {
            if (!_isMotorSubscribed || _motor == null)
            {
                _isMotorSubscribed = false;
                return;
            }

            _motor.OnWipeout -= HandleMotorWipeout;
            _isMotorSubscribed = false;
        }
    }
}
