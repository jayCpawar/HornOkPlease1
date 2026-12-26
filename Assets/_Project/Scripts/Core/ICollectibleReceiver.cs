namespace KalyanRush.Core
{
    /// <summary>
    /// Implemented by Player and AI vehicles to receive modular track collectibles
    /// (Currency, Boost, Health [reserved], Weapon [reserved]).
    /// </summary>
    public interface ICollectibleReceiver
    {
        bool IsPlayerReceiver { get; }
        bool CanCollect(CollectibleDefinitionSO item);
        void OnCollect(CollectibleDefinitionSO item);

        void OnReceiveBoost(float amount);
        void OnReceiveCoins(int amount);
        void OnReceiveHealth(float amount);
        void OnReceiveWeapon(string weaponId);
    }
}
