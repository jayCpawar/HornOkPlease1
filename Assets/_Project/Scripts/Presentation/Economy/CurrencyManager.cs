using System;
using KalyanRush.Core;
using UnityEngine;

namespace KalyanRush.Presentation.Economy
{
    /// <summary>
    /// Persistent IAP-ready coin wallet & race session currency manager.
    /// Lives in 01_Managers, decoupled from persistence via <see cref="ICurrencyStorage"/>.
    /// Zero per-frame allocations; notifies HUD & menus strictly via events.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CurrencyManager : MonoBehaviour
    {
        public static CurrencyManager Instance { get; private set; }

        private ICurrencyStorage _storage;
        private int _totalCoins;
        private int _sessionCoins;
        private bool _sessionCommitted;

        public int TotalCoins => _totalCoins;
        public int SessionCoins => _sessionCoins;
        public int LastCommittedSessionCoins { get; private set; }

        public event Action<int> OnSessionCoinsChanged;
        public event Action<int> OnTotalCoinsChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            EnsureInitialized();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void SetStorageBackend(ICurrencyStorage storage)
        {
            _storage = storage ?? new PlayerPrefsCurrencyStorage();
            _totalCoins = Mathf.Max(0, _storage.LoadTotalCoins());
            OnTotalCoinsChanged?.Invoke(_totalCoins);
        }

        public void AddCoins(int amount, string source)
        {
            if (amount <= 0) return;
            EnsureInitialized();

            if (string.Equals(source, "track_pickup", StringComparison.Ordinal))
            {
                _sessionCoins += amount;
                OnSessionCoinsChanged?.Invoke(_sessionCoins);
                return;
            }

            _totalCoins += amount;
            _storage.SaveTotalCoins(_totalCoins);
            OnTotalCoinsChanged?.Invoke(_totalCoins);
        }

        public bool TrySpendCoins(int amount, string reason)
        {
            if (amount <= 0) return false;
            EnsureInitialized();

            if (_totalCoins < amount)
            {
                return false;
            }

            _totalCoins -= amount;
            _storage.SaveTotalCoins(_totalCoins);
            OnTotalCoinsChanged?.Invoke(_totalCoins);
            return true;
        }

        public void CommitSessionCoins()
        {
            EnsureInitialized();
            if (_sessionCommitted)
            {
                return;
            }

            _sessionCommitted = true;
            LastCommittedSessionCoins = _sessionCoins;

            if (_sessionCoins > 0)
            {
                _totalCoins += _sessionCoins;
                _storage.SaveTotalCoins(_totalCoins);
                OnTotalCoinsChanged?.Invoke(_totalCoins);
            }
        }

        public void ResetSessionCoins()
        {
            EnsureInitialized();
            _sessionCoins = 0;
            _sessionCommitted = false;
            LastCommittedSessionCoins = 0;
            OnSessionCoinsChanged?.Invoke(_sessionCoins);
        }

        private void EnsureInitialized()
        {
            if (_storage != null) return;
            _storage = new PlayerPrefsCurrencyStorage();
            _totalCoins = Mathf.Max(0, _storage.LoadTotalCoins());
        }
    }
}
