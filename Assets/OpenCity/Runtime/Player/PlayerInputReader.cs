using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Player
{
    /// <summary>One frame of player intent, read from the Input System devices (keyboard + mouse, gamepad).</summary>
    public struct PlayerIntent
    {
        /// <summary>Camera-relative move, x right, y forward; magnitude 0..1 (a stick can be partial).</summary>
        public Vector2 Move;
        /// <summary>Target ground speed for the move magnitude, m/s (walk, jog, sprint, or a stick in between).</summary>
        public float Speed;
        public bool Sprint, Jog, JumpPressed;
        /// <summary>Look input in mouse pixels (a stick is scaled to pixels per frame).</summary>
        public Vector2 Look;
        /// <summary>Standing still: turn round on the spot to this yaw (degrees, world) with steps of the feet; null: stay.</summary>
        public float? Face;
        /// <summary>Step length over the gait's own, for walking close up to something (0: the gait's own).</summary>
        public float Stride;
    }

    /// <summary>
    /// Reads the player controls straight from the devices, like the browser build's keyboard map: W/A/S/D move, Shift sprints,
    /// Space jumps, the mouse looks. Caps Lock toggles jog (a key the browser build leaves free; jog is the Unity client's third
    /// gait). Gamepad: left stick moves (half tilt walks, full tilt jogs), left stick press sprints, south button jumps, right
    /// stick looks. The smoke route drives the same devices with queued Input System state events.
    /// </summary>
    public sealed class PlayerInputReader
    {
        public const float WalkSpeed = 1.95f;   // OpenCity src/game/player-speeds.js WALK_SPEED
        public const float JogSpeed = 3.0f;
        public const float SprintSpeed = 4.55f; // OpenCity src/game/player-speeds.js RUN_SPEED
        const float StickLookPixelsPerSecond = 900f;

        public bool JogToggled { get; set; }

        public PlayerIntent Read(float dt)
        {
            var intent = new PlayerIntent();
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            var pad = Gamepad.current;
            Vector2 move = Vector2.zero;
            bool sprint = false, jump = false;
            if (kb != null)
            {
                if (kb.wKey.isPressed) move.y += 1f;
                if (kb.sKey.isPressed) move.y -= 1f;
                if (kb.dKey.isPressed) move.x += 1f;
                if (kb.aKey.isPressed) move.x -= 1f;
                sprint |= kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                jump |= kb.spaceKey.wasPressedThisFrame;
                if (kb.capsLockKey.wasPressedThisFrame) JogToggled = !JogToggled;
            }
            if (move.sqrMagnitude > 1f) move.Normalize();
            float speed = move.sqrMagnitude > 0f ? (sprint ? SprintSpeed : JogToggled ? JogSpeed : WalkSpeed) : 0f;
            if (pad != null)
            {
                Vector2 stick = pad.leftStick.ReadValue();
                float m = Mathf.Clamp01(stick.magnitude);
                if (m > 0.15f && m > move.magnitude)
                {
                    bool padSprint = pad.leftStickButton.isPressed;
                    move = stick / Mathf.Max(m, 1e-4f) * m;
                    speed = padSprint ? SprintSpeed : m < 0.6f ? WalkSpeed * Mathf.InverseLerp(0.15f, 0.6f, m) : Mathf.Lerp(WalkSpeed, JogSpeed, Mathf.InverseLerp(0.6f, 1f, m));
                    sprint |= padSprint;
                }
                jump |= pad.buttonSouth.wasPressedThisFrame;
                intent.Look += pad.rightStick.ReadValue() * new Vector2(1f, 1f) * StickLookPixelsPerSecond * dt;
            }
            if (mouse != null) intent.Look += mouse.delta.ReadValue();
            intent.Look = ViewSettings.Shape(intent.Look);
            intent.Move = move;
            intent.Speed = speed;
            intent.Sprint = sprint;
            intent.Jog = JogToggled && !sprint;
            intent.JumpPressed = jump;
            return intent;
        }
    }
}
