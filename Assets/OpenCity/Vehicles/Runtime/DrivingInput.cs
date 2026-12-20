using GameSystems.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Vehicles
{
    /// <summary>One frame of what the driver holds (the browser's raw drive keys, before <see cref="DrivingControls"/>).</summary>
    public struct DrivingIntent
    {
        public bool Forward, Brake, Reverse, Handbrake, LookBack, Enter, ToggleLights;
        /// <summary>The horn, held (H, or the left stick's press).</summary>
        public bool Horn;
        /// <summary>
        /// The indicator stalk, this frame: left (Z, pad LB), right (X, pad RB), the hazard switch (B, pad LB + RB together).
        /// A pad shoulder sets its side when it is let go without the other having joined it; both together are the hazards.
        /// </summary>
        public bool IndicateLeft, IndicateRight, ToggleHazards;
        /// <summary>Steer, JS sign: +1 is left (A, Left arrow, stick left).</summary>
        public float Steer;
        /// <summary>Camera orbit input in mouse pixels (a stick is scaled to pixels per frame).</summary>
        public Vector2 Look;
    }

    /// <summary>
    /// The browser build's drive keys (OpenCity src/game/input.js): W or Up drives, S or Down brakes (and reverses from a stop),
    /// A/D or Left/Right steer, R reverses, Space is the handbrake, C looks back, F gets in and out (here: the temporary spawn
    /// key, U5e does the real entry), L (pad: d-pad up) toggles the lamps, H holds the horn, Z / X
    /// set the indicator left / right and B the hazards (pad: LB / RB, both together the hazards; see <see cref="Shoulders"/>). Gamepad (standard mapping): right trigger drives
    /// (over 0.13), left trigger brakes, left stick steers and its press is the horn, south button is the handbrake, west
    /// button is F, north button is R, right stick looks and its press looks back. The look input takes the player's
    /// sensitivity and Y inversion (<see cref="OpenCity.Player.ViewSettings"/>).
    /// </summary>
    public sealed class DrivingInput
    {
        public const float TriggerOn = 0.13f, StickDeadzone = 0.12f, StickLookPixelsPerSecond = 900f;

        /// <summary>
        /// The pad's shoulders as the indicator stalk: a shoulder let go sets its side, unless the other was pressed while it was
        /// held (then the two were the hazard chord, switched the moment the second went down). Device-free so it tests in EditMode.
        /// </summary>
        public struct Shoulders
        {
            bool left, right, chord;

            /// <summary>The frame's buttons held; what they set.</summary>
            public void Step(bool leftHeld, bool rightHeld, out bool indicateLeft, out bool indicateRight, out bool hazards)
            {
                indicateLeft = indicateRight = hazards = false;
                if (leftHeld && rightHeld && !chord && (!left || !right)) { chord = true; hazards = true; }
                if (left && !leftHeld && !chord) indicateLeft = true;
                if (right && !rightHeld && !chord) indicateRight = true;
                left = leftHeld;
                right = rightHeld;
                if (!left && !right) chord = false;
            }
        }

        Shoulders shoulders;

        public DrivingIntent Read(float dt)
        {
            var i = new DrivingIntent();
            var kb = Keyboard.current;
            float steer = 0f;
            if (kb != null)
            {
                i.Forward |= kb.wKey.isPressed || kb.upArrowKey.isPressed;
                i.Brake |= kb.sKey.isPressed || kb.downArrowKey.isPressed;
                i.Reverse |= kb.rKey.isPressed;
                i.Handbrake |= kb.spaceKey.isPressed;
                i.LookBack |= kb.cKey.isPressed;
                i.Enter |= kb.fKey.wasPressedThisFrame;
                i.ToggleLights |= kb.lKey.wasPressedThisFrame;
                i.Horn |= kb.hKey.isPressed;
                i.IndicateLeft |= kb.zKey.wasPressedThisFrame;
                i.IndicateRight |= kb.xKey.wasPressedThisFrame;
                i.ToggleHazards |= kb.bKey.wasPressedThisFrame;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steer += 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steer -= 1f;
            }
            var pad = Gamepad.current;
            if (pad != null)
            {
                i.Forward |= pad.rightTrigger.ReadValue() > TriggerOn;
                i.Brake |= pad.leftTrigger.ReadValue() > TriggerOn;
                i.Handbrake |= pad.buttonSouth.isPressed;
                i.Reverse |= pad.buttonNorth.isPressed;
                i.LookBack |= pad.rightStickButton.isPressed;
                i.Enter |= pad.buttonWest.wasPressedThisFrame;
                i.Horn |= pad.leftStickButton.isPressed;
                i.ToggleLights |= pad.dpad.up.wasPressedThisFrame; // as on a bike (BikeInput); the pause help always said so (BACKLOG 65)
                shoulders.Step(pad.leftShoulder.isPressed, pad.rightShoulder.isPressed, out bool padLeft, out bool padRight, out bool padHazards);
                i.IndicateLeft |= padLeft;
                i.IndicateRight |= padRight;
                i.ToggleHazards |= padHazards;
                float x = pad.leftStick.ReadValue().x;
                if (Mathf.Abs(x) > StickDeadzone) steer -= x;
                i.Look += pad.rightStick.ReadValue() * StickLookPixelsPerSecond * dt;
            }
            var mouse = Mouse.current;
            if (mouse != null) i.Look += mouse.delta.ReadValue();
            i.Look = OpenCity.Player.ViewSettings.Shape(i.Look);
            i.Steer = Mathf.Clamp(steer, -1f, 1f);
            return i;
        }
    }

    /// <summary>OpenCity src/game/vehicles/index.js drivingControls: the held keys and the signed speed to the vehicle controls.</summary>
    public static class DrivingControls
    {
        public static VehicleControls From(in DrivingIntent i, double signedSpeed)
        {
            bool reverse = (i.Brake || i.Reverse) && !i.Forward;
            bool changeDirection = reverse ? signedSpeed > 1 : i.Forward && signedSpeed < -0.35;
            bool braking = (i.Brake && i.Forward) || changeDirection;
            double throttle = braking ? 0 : reverse ? 0.6 : i.Forward ? 1 : 0;
            int gear = reverse && !changeDirection ? -1 : 1;
            return new VehicleControls(throttle, braking ? 1 : 0, i.Steer, gear, i.Handbrake);
        }
    }
}
