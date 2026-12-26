namespace KalyanRush.Core
{
    /// <summary>
    /// Extensible collectible categories. Health and Weapon are supported in the
    /// core pipeline so future power-ups require zero changes to spawners or triggers.
    /// </summary>
    public enum CollectibleCategory : byte
    {
        Currency = 0,
        Boost = 1,
        Health = 2,
        Weapon = 3
    }
}
