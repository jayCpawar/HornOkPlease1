namespace KalyanRush.Core
{
    /// <summary>
    /// Frame-rate tick contract driven by <see cref="SimulationRunner"/>.
    /// </summary>
    public interface ITickable
    {
        void Tick(float dt);
    }
}
