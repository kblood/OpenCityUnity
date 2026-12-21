using GameSystems.Bindings;
using GameSystems.Vehicles;
using OpenCity.Player;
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
    /// <para>BACKLOG 76: those are the default bindings; every button is read through <see cref="KeyBindings"/> in the car's context
    /// (the triggers' travel through <see cref="KeyBindings.ValueOn"/>); the sticks and the mouse stay raw.</para>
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

            bool leftUsed, rightUsed;

            /// <summary>The frame's buttons held; what they set.</summary>
            public void Step(bool leftHeld, bool rightHeld, out bool indicateLeft, out bool indicateRight, out bool hazards) =>
                Step(leftHeld, rightHeld, false, false, out indicateLeft, out indicateRight, out hazards);

            /// <summary>As above, with whether each shoulder was used as a chord's modifier since it went down (LB + d-pad up
            /// quick-saves): a used shoulder sets nothing when let go, nor makes the hazard chord.</summary>
            public void Step(bool leftHeld, bool rightHeld, bool leftModifier, bool rightModifier, out bool indicateLeft, out bool indicateRight, out bool hazards)
            {
                indicateLeft = indicateRight = hazards = false;
                leftUsed |= leftHeld && leftModifier;
                rightUsed |= rightHeld && rightModifier;
                if (leftHeld && rightHeld && !chord && (!left || !right) && !leftUsed && !rightUsed) { chord = true; hazards = true; }
                if (left && !leftHeld && !chord && !leftUsed && !leftModifier) indicateLeft = true;
                if (right && !rightHeld && !chord && !rightUsed && !rightModifier) indicateRight = true;
                left = leftHeld;
                right = rightHeld;
                if (!left) leftUsed = false;
                if (!right) rightUsed = false;
                if (!left && !right) chord = false;
            }
        }

        Shoulders shoulders;

        public DrivingIntent Read(float dt)
        {
            var i = new DrivingIntent();
            const string car = Ctx.Car;
            const BindingSide keys = BindingSide.Keys, padSide = BindingSide.Pad;
            float steer = 0f;
            // keys held, pad triggers by their travel (a rebound pad button reads 0 or 1)
            i.Forward |= KeyBindings.HeldOn(keys, Act.Throttle, car) || KeyBindings.ValueOn(padSide, Act.Throttle, car) > TriggerOn;
            i.Brake |= KeyBindings.HeldOn(keys, Act.Brake, car) || KeyBindings.ValueOn(padSide, Act.Brake, car) > TriggerOn;
            i.Reverse |= KeyBindings.Held(Act.Reverse, car);
            i.Handbrake |= KeyBindings.Held(Act.Handbrake, car);
            i.LookBack |= KeyBindings.Held(Act.LookBack, car);
            i.Enter |= KeyBindings.Pressed(Act.Enter, car);
            i.ToggleLights |= KeyBindings.Pressed(Act.Lights, car); // pad: d-pad up, as on a bike (BikeInput); the pause help always said so (BACKLOG 65)
            i.Horn |= KeyBindings.Held(Act.Horn, car);
            i.IndicateLeft |= KeyBindings.PressedOn(keys, Act.IndicateLeft, car);
            i.IndicateRight |= KeyBindings.PressedOn(keys, Act.IndicateRight, car);
            i.ToggleHazards |= KeyBindings.PressedOn(keys, Act.Hazards, car);
            if (KeyBindings.Held(Act.SteerLeft, car)) steer += 1f;
            if (KeyBindings.Held(Act.SteerRight, car)) steer -= 1f;
            var pad = Gamepad.current;
            if (pad != null)
            {
                // a shoulder that was a chord's modifier (LB + d-pad up quick-saves) blinks nothing
                shoulders.Step(KeyBindings.HeldOn(padSide, Act.IndicateLeft, car), KeyBindings.HeldOn(padSide, Act.IndicateRight, car),
                    KeyBindings.UsedAsModifier(padSide, Act.IndicateLeft), KeyBindings.UsedAsModifier(padSide, Act.IndicateRight),
                    out bool padLeft, out bool padRight, out bool padHazards);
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
