namespace KalyanRush.Core
{
    /// <summary>
    /// Shared racer input provider contract implemented by both player input and AI drivers.
    /// Extends <see cref="IScootyInput"/> so existing vehicle controllers stay decoupled and compatible.
    /// </summary>
    public interface IInputProvider : IScootyInput
    {
        /// <summary>
        /// True when driven by an AI controller rather than local/remote human input.
        /// </summary>
        bool IsAIControlled { get; }
    }
}
