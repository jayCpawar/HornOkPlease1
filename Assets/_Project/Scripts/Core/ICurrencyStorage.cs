namespace KalyanRush.Core
{
    /// <summary>
    /// Persistence abstraction for the coin wallet so local PlayerPrefs can be
    /// swapped for cloud/IAP backends (PlayFab, Firebase, etc.) without touching UI or gameplay.
    /// </summary>
    public interface ICurrencyStorage
    {
        int LoadTotalCoins();
        void SaveTotalCoins(int totalCoins);
    }
}
