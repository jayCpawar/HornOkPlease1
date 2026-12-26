using KalyanRush.Core;
using KalyanRush.Presentation.Economy;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation.Collectibles
{
    /// <summary>
    /// Attached to Player and AI scooters to receive modular track collectibles.
    /// Supports Currency, Boost, Health (reserved), and Weapon (reserved).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ScootyCollectibleReceiver : MonoBehaviour, ICollectibleReceiver
    {
        [SerializeField] private ScootyMotor _motor;
        [SerializeField] private bool _isPlayerReceiver = true;

        public bool IsPlayerReceiver => _isPlayerReceiver;

        public void Configure(bool isPlayer, ScootyMotor motor = null)
        {
            _isPlayerReceiver = isPlayer;
            if (motor != null || !isPlayer)
            {
                _motor = motor;
            }
        }

        private void Awake()
        {
            if (_motor == null)
            {
                _motor = GetComponent<ScootyMotor>();
            }
        }

        public bool CanCollect(CollectibleDefinitionSO item)
        {
            if (!isActiveAndEnabled || item == null) return false;
            if (!_isPlayerReceiver && !item.AllowAICollection) return false;

            switch (item.Category)
            {
                case CollectibleCategory.Currency:
                    return _isPlayerReceiver;
                case CollectibleCategory.Boost:
                    return _motor != null && !_motor.IsDebugUnlimitedBoostActive && _motor.Telemetry.BoostAmount < 0.995f;
                case CollectibleCategory.Health:
                case CollectibleCategory.Weapon:
                    return true;
                default:
                    return false;
            }
        }

        public void OnCollect(CollectibleDefinitionSO item)
        {
            if (!isActiveAndEnabled || item == null) return;

            switch (item.Category)
            {
                case CollectibleCategory.Currency:
                    OnReceiveCoins(Mathf.RoundToInt(item.Value));
                    break;
                case CollectibleCategory.Boost:
                    OnReceiveBoost(item.Value);
                    break;
                case CollectibleCategory.Health:
                    OnReceiveHealth(item.Value);
                    break;
                case CollectibleCategory.Weapon:
                    OnReceiveWeapon(item.WeaponId);
                    break;
            }
        }

        public void OnReceiveBoost(float amount)
        {
            if (_motor != null)
            {
                _motor.AddBoostEnergy(amount);
            }
        }

        public void OnReceiveCoins(int amount)
        {
            if (!_isPlayerReceiver || amount <= 0) return;

            if (CurrencyManager.Instance != null)
            {
                CurrencyManager.Instance.AddCoins(amount, "track_pickup");
            }
        }

        public void OnReceiveHealth(float amount)
        {
            // Reserved for future Health Bar system.
        }

        public void OnReceiveWeapon(string weaponId)
        {
            // Reserved for future Combat / Weapon system.
        }
    }
}
