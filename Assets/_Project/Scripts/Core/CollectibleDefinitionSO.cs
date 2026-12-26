using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Data-driven collectible definition supporting Currency, Boost, Health, and Weapon pickups.
    /// </summary>
    [CreateAssetMenu(fileName = "Collectible_New", menuName = "Kalyan Rush/Collectibles/Collectible Definition")]
    public sealed class CollectibleDefinitionSO : ScriptableObject
    {
        [Header("Identity & Category")]
        [SerializeField] private string _collectibleId = "coin_standard";
        [SerializeField] private string _displayName = "Gold Coin";
        [SerializeField] private CollectibleCategory _category = CollectibleCategory.Currency;

        [Header("Effect & Respawn")]
        [Tooltip("Coins granted for Currency, 0..1 energy for Boost, HP for Health, or ammo/tier for Weapon.")]
        [Min(0f)] [SerializeField] private float _value = 10f;
        [Tooltip("Optional weapon identifier used when Category is Weapon.")]
        [SerializeField] private string _weaponId = string.Empty;
        [Min(0f)] [SerializeField] private float _respawnCooldown = 12f;
        [SerializeField] private bool _allowAICollection = false;

        [Header("Presentation (VFX / SFX / Prefab)")]
        [SerializeField] private Color _pickupColor = new Color32(0xF5, 0xB8, 0x2E, 0xFF);
        [SerializeField] private AudioClip _pickupSFX;
        [SerializeField] private string _pickupVFXKey = "CoinBurst";
        [SerializeField] private GameObject _visualPrefab;

        public string CollectibleId => _collectibleId;
        public string DisplayName => _displayName;
        public CollectibleCategory Category => _category;
        public float Value => _value;
        public string WeaponId => _weaponId;
        public float RespawnCooldown => _respawnCooldown;
        public bool AllowAICollection => _allowAICollection;
        public Color PickupColor => _pickupColor;
        public AudioClip PickupSFX => _pickupSFX;
        public string PickupVFXKey => _pickupVFXKey;
        public GameObject VisualPrefab => _visualPrefab;
    }
}
