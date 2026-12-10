using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace OpenCity.City
{
    /// <summary>
    /// A minimal walker for the rebase route: reads a Move action bound to the keyboard (W/A/S/D) through the Input System and
    /// sets its Rigidbody's horizontal velocity along its heading. <see cref="Press"/> queues real keyboard state events.
    /// </summary>
    public sealed class Walker : MonoBehaviour
    {
        public float speed = 6f;
        public Rigidbody Body { get; private set; }
        public bool Pressed { get; private set; }
        public double Travelled { get; private set; }
        /// <summary>Distance the body was moved by physics since the route last read it (sum of fixed steps).</summary>
        public double StepThisFrame;
        InputAction move;

        void Awake()
        {
            Body = GetComponent<Rigidbody>();
            move = new InputAction("Move", InputActionType.Value);
            move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            move.Enable();
        }

        void OnDestroy() => move?.Dispose();

        public void Press(bool down)
        {
            var keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
            InputSystem.QueueStateEvent(keyboard, down ? new KeyboardState(Key.W) : new KeyboardState());
            Pressed = down;
        }

        void FixedUpdate()
        {
            Vector2 m = move.ReadValue<Vector2>();
            Vector3 v = (transform.forward * m.y + transform.right * m.x) * speed;
            Body.linearVelocity = new Vector3(v.x, Body.linearVelocity.y, v.z);
            // Physics moves the body by its velocity this step; record the horizontal distance it will cover.
            double step = new Vector2(v.x, v.z).magnitude * Time.fixedDeltaTime;
            StepThisFrame += step;
            Travelled += step;
        }
    }
}
