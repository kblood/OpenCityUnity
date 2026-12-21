using System;
using System.Collections.Generic;
using GameSystems.Saves;
using OpenCity.Hud;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    /// <summary>
    /// BACKLOG 65: first-run tips under the context prompt, each once per save (the save's flags, <see cref="FirstRunTips"/>): all the
    /// controls (F1), getting into or stealing a car (at a car's prompt), guns (on foot after a while), the wanted level (the first
    /// stars or witness call), the map (after a while, or on a drive) and the shops (at a shop's or a wardrobe's prompt). The
    /// prompts themselves stay as they were. Backspace or the d-pad's down hides the one showing; doing what a tip teaches marks it
    /// unshown. Never in an automated run (smokes, tests, batch mode, a private desktop): they would land in every shot.
    /// </summary>
    public sealed class SessionTips
    {
        public const string ControlsTip = "controls", CarsTip = "cars", WeaponsTip = "weapons", WantedTip = "wanted", MapTip = "map", ShopsTip = "shops";
        public const string Hint = "Backspace or d-pad down: hide  ·  F1: every control";

        /// <summary>Play time on foot before the gun tip wants to show (s), and before the map tip (s).</summary>
        public const double WeaponsAfter = 45, MapAfter = 100, DriveFor = 12;

        public static readonly IReadOnlyDictionary<string, (string title, string text)> Texts = new Dictionary<string, (string, string)>
        {
            [ControlsTip] = ("CONTROLS", "F1 shows every key and pad button (on a pad: Start, then Controls)."),
            [CarsTip] = ("CARS", "F at a door gets in; at a locked car F breaks the window, at slow traffic F pulls the driver out (both crimes). Shift+F rides as a passenger. Pad: X (hold: passenger)."),
            [WeaponsTip] = ("GUNS", "1, 2, 3 draw the pistol, shotgun and rifle (again: holster). Hold right mouse to aim, left mouse fires, R reloads. Pad: LT, RT, X while aiming."),
            [WantedTip] = ("WANTED", "A witness on the phone calls the police: E near them (pad B) or a gun aimed stops it. Out of sight and out of the minimap's circle, the stars cool."),
            [MapTip] = ("MAP", "M opens the city map (pad: Back). Click a spot for a waypoint; the GPS line on the minimap leads there."),
            [ShopsTip] = ("SHOPS", "E at Wren Corner Market buys first aid and a vest, E at a wardrobe changes clothes. Drive into Slant Motor Works' bay to repair or respray."),
        };

        public FirstRunTips Book { get; }
        /// <summary>Tips show in this run (not an automated one).</summary>
        public bool Enabled => Book.Enabled;
        /// <summary>A tip forced up for a shot (<see cref="Preview"/>), shown however the run started, until <see cref="EndPreview"/>.</summary>
        public string Previewing { get; private set; }

        readonly PlaySession s;
        readonly List<string> wanted = new List<string>(6);
        double played, drove;

        public SessionTips(PlaySession session, ISet<string> flags, bool enabled)
        {
            s = session;
            Book = new FirstRunTips(flags) { Enabled = enabled };
        }

        /// <summary>Whether this run is one of our tools' (no tips): unattended, started by a smoke, a test or batch mode, or muted for automation.</summary>
        public static bool Automated(PlaySession session) =>
            session != null && session.Setup != null && session.Setup.Unattended
            || PlayBoot.Automated(Environment.GetCommandLineArgs(), Environment.GetEnvironmentVariable, Application.isBatchMode)
            || OpenCity.Audio.AutomationMute.Active;

        /// <summary>The player did what tip <paramref name="id"/> teaches.</summary>
        public void Done(string id) => Book.Done(id);

        /// <summary>A save was loaded: its marks count from now (<see cref="SessionSaves.Flags"/> was refilled).</summary>
        public void Loaded(ISet<string> flags)
        {
            Book.Use(flags);
            played = drove = 0;
        }

        /// <summary>Shows tip <paramref name="id"/> now, for a smoke's shot; nothing is marked.</summary>
        public void Preview(string id) => Previewing = Texts.ContainsKey(id) ? id : null;
        public void EndPreview() => Previewing = null;

        /// <summary>What the moment calls for, most pressing first (pure, for the tests).</summary>
        public static void Wanted(List<string> into, string prompt, bool onFoot, bool wantedLevel, double played, double drove)
        {
            into.Clear();
            prompt = prompt ?? "";
            if (wantedLevel) into.Add(WantedTip);
            into.Add(ControlsTip);
            if (onFoot && (prompt.StartsWith(CarEntry.EnterPrompt, StringComparison.Ordinal) || prompt.StartsWith(CarJack.StealPrompt, StringComparison.Ordinal) || prompt.StartsWith(CarJack.HoldPrompt, StringComparison.Ordinal) || prompt.StartsWith(CarBreakIn.BreakPrompt, StringComparison.Ordinal)))
                into.Add(CarsTip);
            if (prompt.StartsWith(ShopHost.CounterPrompt, StringComparison.Ordinal) || prompt.StartsWith(ShopHost.GaragePrompt, StringComparison.Ordinal) || prompt.StartsWith(PlayerOutfit.Prompt, StringComparison.Ordinal))
                into.Add(ShopsTip);
            if (wantedLevel) return; // the rest waits for a calm moment
            if (onFoot && played >= WeaponsAfter) into.Add(WeaponsTip);
            if (played >= MapAfter || drove >= DriveFor) into.Add(MapTip);
        }

        bool Quiet(HudModel m) =>
            !s.Ready || s.Paused || s.Held || s.ScreenShut // the Backspace that shut the sheet hides no tip
            || s.Downed != null && s.Downed.Down
            || s.Shops != null && s.Shops.Busy
            || s.Saves != null && s.Saves.Loading
            || !string.IsNullOrEmpty(m.Report);

        /// <summary>The HUD hook: marks what the player did, steps the tips and writes the one showing into the model.</summary>
        public void Fill(HudModel m)
        {
            if (Previewing != null) { Write(m, Previewing, 1f); return; }
            if (!Book.Enabled) { Write(m, null, 0f); return; }
            bool quiet = Quiet(m);
            float dt = quiet ? 0f : Time.deltaTime;
            bool onFoot = s.CarEntry != null && s.CarEntry.State == CarEntry.Phase.OnFoot && s.Bike == null;
            bool seated = s.CarEntry != null && s.CarEntry.State == CarEntry.Phase.Seated;
            if (seated) Book.Done(CarsTip);
            if (s.Weapons != null && s.Weapons.Shown) Book.Done(WeaponsTip);
            if (s.Map != null && s.Map.Open) Book.Done(MapTip);
            if (s.Shops != null && s.Shops.Busy) Book.Done(ShopsTip);
            if (onFoot) played += dt;
            if (seated || s.Bike != null) drove += dt;
            Wanted(wanted, m.VehiclePrompt, onFoot, m.WantedStars > 0 || m.WantedReporting, played, drove);
            string id = Book.Tick(dt, quiet, wanted);
            if (id != null && !quiet && Dismissed()) { Book.Dismiss(); id = null; }
            Write(m, quiet ? null : id, (float)Book.Alpha);
        }

        static bool Dismissed()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            return kb != null && kb.backspaceKey.wasPressedThisFrame || pad != null && pad.dpad.down.wasPressedThisFrame;
        }

        static void Write(HudModel m, string id, float alpha)
        {
            if (id == null || !Texts.TryGetValue(id, out var t)) { m.Tip = m.TipTitle = m.TipHint = ""; m.TipAlpha = 0f; return; }
            m.TipTitle = "TIP  ·  " + t.title;
            m.Tip = t.text;
            m.TipHint = Hint;
            m.TipAlpha = alpha;
        }
    }
}
