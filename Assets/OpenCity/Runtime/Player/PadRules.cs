using UnityEngine.InputSystem;

namespace OpenCity.Player
{
    /// <summary>
    /// One pad button, one action in each context (lane pad-indicators, found by the controls sheet): on foot X is the car or bike
    /// door, the window to break and the driver to pull out, but with LT held (aiming) it is the reload and nothing else. Every on-foot
    /// reader of X asks here, so the rule lives in one place. In a car or on a bike LT is the brake and X still gets out.
    /// </summary>
    public static class PadRules
    {
        /// <summary>LT past this is held (aim on foot, brake in a car).</summary>
        public const float TriggerHeld = 0.4f;

        /// <summary>What pad X does on foot.</summary>
        public enum XAction { None, Door, Reload }

        /// <summary>X on foot: nothing unless pressed; with LT (<paramref name="leftTrigger"/>) held the reload, else the door.</summary>
        public static XAction FootXAction(bool pressed, float leftTrigger) => !pressed ? XAction.None : leftTrigger > TriggerHeld ? XAction.Reload : XAction.Door;

        /// <summary>LT held on <paramref name="pad"/>.</summary>
        public static bool AimHeld(Gamepad pad) => pad != null && pad.leftTrigger.ReadValue() > TriggerHeld;

        /// <summary>X pressed this frame on foot, LT not held: a door, a bike, a window, a driver.</summary>
        public static bool FootX(Gamepad pad) => pad != null && FootXAction(pad.buttonWest.wasPressedThisFrame, pad.leftTrigger.ReadValue()) == XAction.Door;

        /// <summary>X pressed this frame with LT held: the reload.</summary>
        public static bool ReloadX(Gamepad pad) => pad != null && FootXAction(pad.buttonWest.wasPressedThisFrame, pad.leftTrigger.ReadValue()) == XAction.Reload;
    }
}
