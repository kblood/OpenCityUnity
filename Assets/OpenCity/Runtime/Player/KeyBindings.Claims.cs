using System.Collections.Generic;
using GameSystems.Bindings;
using UnityEngine.InputSystem.Controls;

namespace OpenCity.Player
{
    /// <summary>
    /// Lane phone (BACKLOG 71): a thing that is up while the game goes on (the phone) borrows a few controls for itself. While a
    /// control is claimed a plain press or hold of it reads as nothing to every action (the d-pad works the phone and does not step
    /// the gun or turn the dial); a chord with a modifier on it still counts (LB + d-pad up quick-saves). Two edges are kept clean: a
    /// control already down when it is claimed stays the game's until it is let go (a driver holding Up keeps going), and one still
    /// down when the claim ends stays claimed until it is let go (the Left that shut the phone does not steer).
    /// </summary>
    public static partial class KeyBindings
    {
        // claimed controls, and whether the claim ends once the control is up
        static readonly Dictionary<ButtonControl, bool> claims = new Dictionary<ButtonControl, bool>();
        // claimed while down: the game's until let go
        static readonly HashSet<ButtonControl> before = new HashSet<ButtonControl>();
        static readonly List<ButtonControl> claimKeys = new List<ButtonControl>();

        /// <summary>Whether any control is claimed now.</summary>
        public static bool AnyClaimed => claims.Count > 0;

        /// <summary>Takes control <paramref name="name"/> from the actions until <see cref="Unclaim"/>. False when there is no such control or device.</summary>
        public static bool Claim(BindingSide side, string name)
        {
            var control = Control(side, name);
            if (control == null) return false;
            if (!claims.ContainsKey(control) && IsDown(control)) before.Add(control);
            claims[control] = false;
            return true;
        }

        /// <summary>Gives every claimed control back: the ones up now at the end of this frame, the others when they are let go.</summary>
        public static void Unclaim()
        {
            claimKeys.Clear();
            claimKeys.AddRange(claims.Keys);
            foreach (var c in claimKeys) claims[c] = true;
        }

        /// <summary>A claimed control pressed this frame, for the one that claimed it: not as part of a chord (LB + d-pad left).</summary>
        public static bool PressedClaimed(BindingSide side, string name)
        {
            Sweep();
            var control = Control(side, name);
            return control != null && claims.TryGetValue(control, out bool ending) && !ending && Hit(control) && !taken.Contains(control);
        }

        static bool Claimed(ButtonControl control) => claims.Count > 0 && claims.ContainsKey(control) && !before.Contains(control);

        /// <summary>Once a frame, before the reads: forgets ended claims whose control is up, and what was down before a claim and is up now.</summary>
        static void SweepClaims()
        {
            if (claims.Count == 0) return;
            claimKeys.Clear();
            foreach (var kv in claims)
            {
                var c = kv.Key;
                bool gone = c.device == null || !c.device.added;
                bool up = gone || !IsDown(c) && !c.wasReleasedThisFrame;
                if (up) before.Remove(c);
                if (gone || kv.Value && up) claimKeys.Add(c);
            }
            foreach (var c in claimKeys) { claims.Remove(c); before.Remove(c); }
        }
    }
}
