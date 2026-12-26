using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using KalyanRush.Presentation.VFX;
using UnityEngine;

namespace KalyanRush.Presentation.Collectibles
{
    /// <summary>
    /// Pooled, reusable track pickup supporting Currency, Boost, Health, and Weapon definitions.
    /// Zero runtime Instantiate/Destroy; animates cleanly via lightweight transform bob + Y-spin.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CollectibleItem : MonoBehaviour
    {
        private const float CoinStreakResetSeconds = 1.6f;
        private const float CoinPitchStep = 0.055f;
        private const int MaxCoinStreakSteps = 7;

        private static float _lastCoinPickupTime = -10f;
        private static int _coinStreakCount;

        [Header("Definition & Visuals")]
        [SerializeField] private CollectibleDefinitionSO _definition;
        [SerializeField] private GameObject _visualRoot;
        [SerializeField] private Collider _triggerCollider;

        [Header("Lightweight Idle Motion")]
        [SerializeField] private float _spinSpeedDegPerSec = 115f;
        [SerializeField] private float _bobAmplitude = 0.14f;
        [SerializeField] private float _bobFrequency = 2.6f;

        private Vector3 _baseLocalPosition;
        private float _bobPhase;
        private float _respawnTimer;
        private bool _isAvailable = true;
        private Transform _visualTransform;

        public CollectibleDefinitionSO Definition => _definition;
        public bool IsAvailable => _isAvailable && gameObject.activeInHierarchy;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _lastCoinPickupTime = -10f;
            _coinStreakCount = 0;
        }

        public void SetDefinition(CollectibleDefinitionSO definition)
        {
            _definition = definition;
        }

        private void Awake()
        {
            if (_triggerCollider == null)
            {
                _triggerCollider = GetComponent<Collider>();
            }
            if (_triggerCollider != null)
            {
                _triggerCollider.isTrigger = true;
            }

            if (_visualRoot == null && transform.childCount > 0)
            {
                _visualRoot = transform.GetChild(0).gameObject;
            }

            if (_visualRoot != null)
            {
                _visualTransform = _visualRoot.transform;
                _baseLocalPosition = _visualTransform.localPosition;
            }

            _bobPhase = (transform.position.x * 0.37f + transform.position.z * 0.23f);
        }

        private void OnEnable()
        {
            TrackPickupScanner.RegisterItem(this);
            SetAvailable(true);
        }

        private void OnDisable()
        {
            TrackPickupScanner.UnregisterItem(this);
        }

        private void Update()
        {
            if (!_isAvailable)
            {
                _respawnTimer -= Time.deltaTime;
                if (_respawnTimer <= 0f)
                {
                    SetAvailable(true);
                }
                return;
            }

            if (_visualTransform != null)
            {
                float dt = Time.deltaTime;
                _bobPhase += dt * _bobFrequency;
                float yOffset = Mathf.Sin(_bobPhase) * _bobAmplitude;
                _visualTransform.localPosition = new Vector3(_baseLocalPosition.x, _baseLocalPosition.y + yOffset, _baseLocalPosition.z);
                _visualTransform.Rotate(0f, _spinSpeedDegPerSec * dt, 0f, Space.Self);
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!_isAvailable || _definition == null || other == null)
            {
                return;
            }

            ICollectibleReceiver receiver = other.GetComponentInParent<ICollectibleReceiver>();
            if (receiver == null || !receiver.CanCollect(_definition))
            {
                return;
            }

            receiver.OnCollect(_definition);
            PlayPickupFeedback(receiver.IsPlayerReceiver);

            float cooldown = _definition.RespawnCooldown;
            if (cooldown > 0.05f)
            {
                _respawnTimer = cooldown;
                SetAvailable(false);
            }
        }

        public void ForceRespawnNow()
        {
            _respawnTimer = 0f;
            SetAvailable(true);
        }

        private void SetAvailable(bool available)
        {
            _isAvailable = available;
            if (_visualRoot != null && _visualRoot.activeSelf != available)
            {
                _visualRoot.SetActive(available);
            }
            if (_triggerCollider != null)
            {
                _triggerCollider.enabled = available;
            }
        }

        private void PlayPickupFeedback(bool isPlayer)
        {
            Vector3 pos = transform.position;

            // Pooled VFX burst
            if (VFXPoolManager.Instance != null)
            {
                ExtendedVfxKind kind = _definition.Category == CollectibleCategory.Boost
                    ? ExtendedVfxKind.BoostPickupBurst
                    : ExtendedVfxKind.CoinPickupBurst;
                VFXPoolManager.Instance.Spawn(kind, pos, Quaternion.identity, 1f);
            }

            // Pooled SFX (player only for coin chimes / crisp pickup)
            if (AudioManager.Instance != null && isPlayer)
            {
                float pitch = 1f;
                if (_definition.Category == CollectibleCategory.Currency)
                {
                    float now = Time.unscaledTime;
                    if (now - _lastCoinPickupTime <= CoinStreakResetSeconds)
                    {
                        _coinStreakCount = Mathf.Min(MaxCoinStreakSteps, _coinStreakCount + 1);
                    }
                    else
                    {
                        _coinStreakCount = 0;
                    }
                    _lastCoinPickupTime = now;
                    pitch = 1f + _coinStreakCount * CoinPitchStep;
                }

                AudioManager.Instance.PlayPickupSfx(
                    _definition.PickupSFX,
                    _definition.Category == CollectibleCategory.Boost,
                    pitch);
            }
        }
    }
}
