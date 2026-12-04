using KalyanRush.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Temporary keyboard debug input provider using Unity Input System (zero GC).
    /// </summary>
    public sealed class KeyboardDebugInput : MonoBehaviour, IScootyInput
    {
        public ScootyInputState SampleInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return default;
            }

            float throttle = 0f;
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed)
            {
                throttle += 1f;
            }
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed)
            {
                throttle -= 1f;
            }

            float steer = 0f;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
            {
                steer += 1f;
            }
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
            {
                steer -= 1f;
            }

            bool isDrifting = keyboard.spaceKey.isPressed;
            bool boostPressed = keyboard.leftShiftKey.isPressed;

            return new ScootyInputState(throttle, steer, isDrifting, boostPressed);
        }
    }
}
