namespace KalyanRush.Core
{
    /// <summary>
    /// Fixed-timestep physics/simulation tick contract driven by <see cref="SimulationRunner"/>.
    /// </summary>
    public interface IFixedTickable
    {
        void FixedTick(float fixedDt);
    }
}
