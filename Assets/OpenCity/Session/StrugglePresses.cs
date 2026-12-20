using System;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane smoke-flakes: the presses of the struggle key (F, or the pad's south button) counted by input event, not by frame.
    /// <c>wasPressedThisFrame</c> counts one press a frame at most: at 15 fps a player mashing eight a second lost half of them
    /// and was cuffed (the play-session smoke on HIGH: "mashing F did not break free"). An input action sees every press the
    /// Input System delivers, however many come inside one frame. <see cref="Take"/> hands over the presses since it was last called.
    /// </summary>
    public sealed class StrugglePresses : IDisposable
    {
        readonly InputAction action;
        int count;

        public StrugglePresses()
        {
            action = new InputAction("struggle", InputActionType.Button);
            action.AddBinding("<Keyboard>/f");
            action.AddBinding("<Gamepad>/buttonSouth");
            action.performed += OnPressed;
            action.Enable();
        }

        /// <summary>Presses counted in all (tests, logs).</summary>
        public int Total { get; private set; }

        void OnPressed(InputAction.CallbackContext _)
        {
            count++;
            Total++;
        }

        /// <summary>The presses since the last call (0 when none).</summary>
        public int Take()
        {
            int n = count;
            count = 0;
            return n;
        }

        public void Dispose()
        {
            action.performed -= OnPressed;
            action.Disable();
            action.Dispose();
        }
    }
}
