using GameSystems.Bindings;
using UnityEngine.InputSystem;

namespace OpenCity.Player
{
    /// <summary>
    /// One pad button, one action in each context (lane pad-indicators, found by the controls sheet): on foot X is the car or bike
    /// door, the window to break and the driver to pull out, but with LT held (aiming) it is the reload and nothing else. Every on-foot
    /// reader of X asks here, so the rule lives in one place. In a car or on a bike LT is the brake and X still gets out.
    /// <para>BACKLOG 76: the buttons are the player's bindings (<see cref="KeyBindings"/>: aim, reload, enter and ride in
    /// <see cref="Ctx.Foot"/>); the reload's chord (LT + X by default) takes the press from the door by the chord rules.</para>
    /// </summary>
    public static class PadRules
    {
        /// <summary>LT past this is held (aim on foot, brake in a car).</summary>
        public const float TriggerHeld = 0.4f;

        /// <summary>What pad X does on foot.</summary>
        public enum XAction { None, Door, Reload }

        /// <summary>X on foot: nothing unless pressed; with LT (<paramref name="leftTrigger"/>) held the reload, else the door.</summary>
        public static XAction FootXAction(bool pressed, float leftTrigger) => !pressed ? XAction.None : leftTrigger > TriggerHeld ? XAction.Reload : XAction.Door;

        /// <summary>The aim binding (LT) held on <paramref name="pad"/>: a trigger past <see cref="TriggerHeld"/>.</summary>
        public static bool AimHeld(Gamepad pad) => pad != null && KeyBindings.ValueOn(BindingSide.Pad, Act.Aim, Ctx.Foot) > TriggerHeld;

        /// <summary>Get-in pressed this frame on foot (X, or LB + X), the reload's chord not taking it: a door, a bike, a window, a driver.</summary>
        public static bool FootX(Gamepad pad) => pad != null && KeyBindings.EnterOnFoot(BindingSide.Pad);

        /// <summary>The reload pressed this frame on the pad (LT + X).</summary>
        public static bool ReloadX(Gamepad pad) => pad != null && KeyBindings.PressedOn(BindingSide.Pad, Act.Reload, Ctx.Foot);
    }
}
