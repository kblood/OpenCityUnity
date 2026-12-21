using GameSystems.Bindings;
using GameSystems.TwoWheel;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>One frame of what the rider holds, before <see cref="BikeControls"/> turns it into the core's controls.</summary>
    public struct BikeIntent
    {
        /// <summary>Throttle or pedal effort 0..1 (W/Up: 1; right trigger: analogue).</summary>
        public float Throttle;
        /// <summary>Both brakes 0..1 (S/Down: 1; left trigger: analogue). Held at a stop it walks the bike back.</summary>
        public float Brake;
        /// <summary>The rear brake alone 0..1 (Space, south button).</summary>
        public float RearBrake;
        /// <summary>Lean command -1..1, the core's sign: +1 is left (A, Left arrow, stick left).</summary>
        public float Lean;
        /// <summary>The lean comes from a stick: the lean target is Lean x maxLean at once. Otherwise keys ramp it (1.7 rad/s).</summary>
        public bool Analogue;
        public bool Sprint, Enter, ToggleLights, Reset, LookBack, GearUp, GearDown;
        /// <summary>Camera orbit input in mouse pixels (a stick is scaled to pixels per frame).</summary>
        public Vector2 Look;
    }

    /// <summary>
    /// The bike keys, in the car's conventions (<see cref="DrivingInput"/>): W or Up throttles (pedals on the bicycle), S or Down
    /// brakes both wheels and walks the bike back from a stop, A/D or Left/Right lean (the core ramps the lean target at
    /// 1.7 rad/s), Space is the rear brake, Shift sprints on the bicycle, Q/E shift down/up on the motorcycle (manual gears
    /// from the first shift until R), L the lamps, F gets on and off, R puts the bike back upright, C looks back.
    /// Gamepad (standard mapping): right trigger throttles and left trigger brakes, both analogue past
    /// <see cref="DrivingInput.TriggerOn"/>; left stick X leans analogue (lean target = stick x maxLean) past
    /// <see cref="DrivingInput.StickDeadzone"/>; south button rear brake, west button F, north button R, left stick press
    /// sprint, shoulders shift, d-pad up lamps, right stick looks and its press looks back.
    /// <para>BACKLOG 76: those are the default bindings; every button is read through <see cref="KeyBindings"/> in the bike's context
    /// (the triggers' travel through <see cref="KeyBindings.ValueOn"/>); the sticks and the mouse stay raw. LB is the modifier of
    /// the pad's chords (LB + d-pad up quick-saves), so it shifts down when let go unless a chord used it.</para>
    /// </summary>
    public sealed class BikeInput
    {
        public BikeIntent Read(float dt)
        {
            var i = new BikeIntent();
            const string bike = Ctx.Bike;
            float lean = 0f;
            // keys full on, pad triggers analogue (a rebound pad button reads 0 or 1)
            if (KeyBindings.HeldOn(BindingSide.Keys, Act.Throttle, bike)) i.Throttle = 1f;
            if (KeyBindings.HeldOn(BindingSide.Keys, Act.Brake, bike)) i.Brake = 1f;
            i.Throttle = Mathf.Max(i.Throttle, Trigger(KeyBindings.ValueOn(BindingSide.Pad, Act.Throttle, bike)));
            i.Brake = Mathf.Max(i.Brake, Trigger(KeyBindings.ValueOn(BindingSide.Pad, Act.Brake, bike)));
            if (KeyBindings.Held(Act.Handbrake, bike)) i.RearBrake = 1f;
            i.Sprint |= KeyBindings.Held(Act.Sprint, bike);
            i.Enter |= KeyBindings.Pressed(Act.Enter, bike);
            i.ToggleLights |= KeyBindings.Pressed(Act.Lights, bike);
            i.Reset |= KeyBindings.Pressed(Act.BikeUp, bike);
            i.LookBack |= KeyBindings.Held(Act.LookBack, bike);
            i.GearUp |= KeyBindings.Pressed(Act.GearUp, bike);
            i.GearDown |= KeyBindings.Pressed(Act.GearDown, bike); // pad LB: on release, unless a chord used it
            if (KeyBindings.Held(Act.SteerLeft, bike)) lean += 1f;
            if (KeyBindings.Held(Act.SteerRight, bike)) lean -= 1f;
            var pad = Gamepad.current;
            if (pad != null)
            {
                float x = pad.leftStick.ReadValue().x;
                // keys win over the stick; a stick past the deadzone leans analogue
                if (lean == 0f && Mathf.Abs(x) > DrivingInput.StickDeadzone)
                {
                    lean = -x;
                    i.Analogue = true;
                }
                i.Look += pad.rightStick.ReadValue() * DrivingInput.StickLookPixelsPerSecond * dt;
            }
            var mouse = Mouse.current;
            if (mouse != null) i.Look += mouse.delta.ReadValue();
            i.Look = OpenCity.Player.ViewSettings.Shape(i.Look);
            i.Lean = Mathf.Clamp(lean, -1f, 1f);
            return i;
        }

        /// <summary>A trigger past <see cref="DrivingInput.TriggerOn"/>, rescaled to 0..1.</summary>
        public static float Trigger(float value) =>
            value <= DrivingInput.TriggerOn ? 0f : Mathf.Clamp01((value - DrivingInput.TriggerOn) / (1f - DrivingInput.TriggerOn));
    }

    /// <summary>What the rider holds to the core's <see cref="TwoWheelControls"/> (sign: the core's, +steer is left).</summary>
    public static class BikeControls
    {
        /// <summary>Under this forward speed (m/s) a held brake walks the bike back instead of braking.</summary>
        public const double WalkBackBelowMps = 0.3;

        public static TwoWheelControls From(in BikeIntent i, double signedSpeed, bool manualGears, int shift)
        {
            bool walkBack = i.Brake > 0f && i.Throttle <= 0f && signedSpeed < WalkBackBelowMps;
            return new TwoWheelControls
            {
                Steer = i.Lean,
                Keyboard = !i.Analogue,
                Throttle = i.Throttle,
                FrontBrake = walkBack ? 0 : i.Brake,
                RearBrake = walkBack ? i.RearBrake : Mathf.Max(i.Brake, i.RearBrake),
                WalkBack = walkBack,
                Sprint = i.Sprint,
                ManualGears = manualGears,
                Shift = shift,
            };
        }
    }
}
