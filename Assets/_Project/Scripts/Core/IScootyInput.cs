namespace KalyanRush.Core
{
    /// <summary>
    /// Abstraction for sampling racer control inputs without allocating memory.
    /// </summary>
    public interface IScootyInput
    {
        ScootyInputState SampleInput();
    }
}
