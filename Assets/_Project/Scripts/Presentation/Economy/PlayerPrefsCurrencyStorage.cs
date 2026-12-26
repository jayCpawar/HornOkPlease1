using KalyanRush.Core;
using UnityEngine;

namespace KalyanRush.Presentation.Economy
{
    /// <summary>
    /// Default local persistence backend for <see cref="CurrencyManager"/>.
    /// Swap this implementation for PlayFab/Firebase/CloudSave later without touching gameplay or UI.
    /// </summary>
    public sealed class PlayerPrefsCurrencyStorage : ICurrencyStorage
    {
        private const string TotalCoinsKey = "KSR_Wallet_TotalCoins";

        public int LoadTotalCoins()
        {
            return Mathf.Max(0, PlayerPrefs.GetInt(TotalCoinsKey, 0));
        }

        public void SaveTotalCoins(int totalCoins)
        {
            PlayerPrefs.SetInt(TotalCoinsKey, Mathf.Max(0, totalCoins));
            PlayerPrefs.Save();
        }
    }
}
