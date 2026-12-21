using System;
using System.Collections.Generic;
using GameSystems.Bindings;
using GameSystems.Phone;
using OpenCity.Player;

namespace OpenCity.Session
{
    /// <summary>
    /// The keys that work the phone while it is up (lane phone, BACKLOG 71). Walking and driving go on meanwhile, so it takes only keys
    /// neither needs: the arrows, Enter and Backspace, and the pad's d-pad, claimed from the other actions while it is up (<see
    /// cref="KeyBindings.Claim"/>). A key the player put on an action of their own is left to that action; someone who drives with
    /// the arrows keeps them too, and has Page Up, Page Down, Enter and Backspace for the phone.
    /// </summary>
    public sealed class PhoneKeys
    {
        static readonly PhoneKey[] All = { PhoneKey.Up, PhoneKey.Down, PhoneKey.Open, PhoneKey.Back };
        static readonly string[][] Keyboard =
        {
            new[] { "UpArrow", "PageUp" }, new[] { "DownArrow", "PageDown" },
            new[] { "RightArrow", "Enter", "NumpadEnter", "End" }, new[] { "LeftArrow", "Backspace", "Home" },
        };
        static readonly string[] Pad = { "DpadUp", "DpadDown", "DpadRight", "DpadLeft" };

        readonly List<(PhoneKey key, BindingSide side, string name)> taken = new List<(PhoneKey, BindingSide, string)>();
        /// <summary>What the phone shows under its pages, for the keyboard and for the pad.</summary>
        public string KeyHint { get; private set; } = "";
        public string PadHint { get; private set; } = "";
        public bool Active { get; private set; }

        /// <summary>The keyboard keys for <paramref name="key"/> that no action of the player's is on.</summary>
        public static IEnumerable<string> Free(PhoneKey key, bool arrowsDrive)
        {
            foreach (string name in Keyboard[(int)key])
                if (!(arrowsDrive && name.EndsWith("Arrow", StringComparison.Ordinal)) && !Used(name)) yield return name;
        }

        /// <summary>An action's own key (the tip's hide key aside: it waits while the phone is up). Fixed alternates, the arrows beside
        /// W A S D, do not count: they are claimed.</summary>
        static bool Used(string name)
        {
            foreach (var a in KeyBindings.Set.Actions)
            {
                if (a.Id == Act.HideTip) continue;
                var c = KeyBindings.Set.Get(a.Id, BindingSide.Keys);
                if (!c.IsNone && !c.HasModifier && c.Control == name) return true;
            }
            return false;
        }

        /// <summary>Takes the keys; <paramref name="arrowsDrive"/>: the arrows are steering.</summary>
        public void Take(bool arrowsDrive)
        {
            Release();
            Active = true;
            var first = new string[All.Length];
            foreach (var key in All)
            {
                foreach (string name in Free(key, arrowsDrive))
                {
                    if (first[(int)key] == null) first[(int)key] = name;
                    KeyBindings.Claim(BindingSide.Keys, name);
                    taken.Add((key, BindingSide.Keys, name));
                }
                string button = Pad[(int)key];
                var own = KeyBindings.Set.Get(Act.Phone, BindingSide.Pad);
                if (!own.HasModifier && own.Control == button) continue; // the button that shuts the phone
                KeyBindings.Claim(BindingSide.Pad, button);
                taken.Add((key, BindingSide.Pad, button));
            }
            string L(PhoneKey k) => first[(int)k] == null ? KeyBindings.Unbound : KeyBindings.ChordLabel(Chord.Parse(first[(int)k]), BindingSide.Keys);
            KeyHint = $"{L(PhoneKey.Up)} / {L(PhoneKey.Down)}   {L(PhoneKey.Open)}: open   {L(PhoneKey.Back)}: back";
            PadHint = "d-pad   right: open   left: back";
        }

        public void Release()
        {
            if (!Active) return;
            Active = false;
            taken.Clear();
            KeyBindings.Unclaim();
        }

        /// <summary>The key pressed this frame, or null.</summary>
        public PhoneKey? Pressed()
        {
            if (!Active) return null;
            foreach (var (key, side, name) in taken) if (KeyBindings.PressedClaimed(side, name)) return key;
            return null;
        }
    }
}
