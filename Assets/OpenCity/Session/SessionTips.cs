using System;
using System.Collections.Generic;
using GameSystems.Saves;
using OpenCity.Hud;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// BACKLOG 65: first-run tips under the context prompt, each once per save (the save's flags, <see cref="FirstRunTips"/>): all the
    /// controls (F1), getting into or stealing a car (at a car's prompt), guns (on foot after a while), the wanted level (the first
    /// stars or witness call), the map (after a while, or on a drive) and the shops (at a shop's or a wardrobe's prompt). The
    /// prompts themselves stay as they were. Backspace or the d-pad's down hides the one showing; doing what a tip teaches marks it
    /// unshown. Never in an automated run (smokes, tests, batch mode, a private desktop): they would land in every shot.
    /// <para>BACKLOG 76: the texts are templates that name the player's own keys and buttons (<see cref="KeyBindings.Text"/>);
    /// <see cref="Texts"/> has them rendered, <see cref="Templates"/> as written. The hide key is the hide-tip binding.</para>
    /// </summary>
    public sealed class SessionTips
    {
        public const string ControlsTip = "controls", CarsTip = "cars", WeaponsTip = "weapons", WantedTip = "wanted", MapTip = "map", ShopsTip = "shops";
        public const string HintTemplate = "{hide-tip} or {pad:hide-tip}: hide  ·  {controls}: every control";
        /// <summary>The line under a tip: "Backspace or d-pad down: hide  ·  F1: every control" on the defaults.</summary>
        public static string Hint => Rendered().hint;

        /// <summary>Play time on foot before the gun tip wants to show (s), and before the map tip (s).</summary>
        public const double WeaponsAfter = 45, MapAfter = 100, DriveFor = 12;

        /// <summary>The tips as written: {id} is the keys bound to an action, {pad:id} its pad button.</summary>
        public static readonly IReadOnlyDictionary<string, (string title, string text)> Templates = new Dictionary<string, (string, string)>
        {
            [ControlsTip] = ("CONTROLS", "{controls} shows every key and pad button (on a pad: {pad:pause}, Controls, Y)."),
            [CarsTip] = ("CARS", "{enter} at a door gets in; at a locked car {enter} breaks the window, at slow traffic {enter} pulls the driver out (both crimes). {ride} rides as a passenger. Pad: {pad:enter} (hold: passenger)."),
            [WeaponsTip] = ("GUNS", "{pistol}, {shotgun}, {rifle} draw the pistol, shotgun and rifle (again: holster). Hold {aim} to aim, {fire} fires, {reload} reloads. Pad: {pad:aim}, {pad:fire}, {pad:reload}."),
            [WantedTip] = ("WANTED", "A witness on the phone calls the police: {use} near them (pad {pad:use}) or a gun aimed stops it. Out of sight and out of the minimap's circle, the stars cool."),
            [MapTip] = ("MAP", "{map} opens the city map (pad: {pad:map}). Click a spot for a waypoint; the GPS line on the minimap leads there."),
            [ShopsTip] = ("SHOPS", "{use} at Wren Corner Market buys first aid and a vest, {use} at a wardrobe changes clothes. Drive into Slant Motor Works' bay to repair or respray."),
        };

        /// <summary>The tips with the current bindings in (redone when they change).</summary>
        public static IReadOnlyDictionary<string, (string title, string text)> Texts => Rendered().texts;

        static Dictionary<string, (string, string)> texts;
        static string hint;
        static int textsVersion = -1;
        static object textsSet; // a test's own catalog counts its versions afresh

        static (IReadOnlyDictionary<string, (string title, string text)> texts, string hint) Rendered()
        {
            if (texts == null || textsVersion != KeyBindings.Version || !ReferenceEquals(textsSet, KeyBindings.Set))
            {
                var next = new Dictionary<string, (string, string)>();
                foreach (var kv in Templates) next[kv.Key] = (kv.Value.title, KeyBindings.Text(kv.Value.text));
                hint = KeyBindings.Text(HintTemplate);
                texts = next;
                textsVersion = KeyBindings.Version;
                textsSet = KeyBindings.Set;
            }
            return (texts, hint);
        }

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
        public void Preview(string id) => Previewing = Templates.ContainsKey(id) ? id : null;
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
            if (prompt.StartsWith(ShopHost.CounterPrompt, StringComparison.Ordinal) || prompt.StartsWith(ShopHost.GaragePrompt, StringComparison.Ordinal) || prompt.StartsWith(PlayerOutfit.Prompt, StringComparison.Ordinal)
                || prompt.StartsWith(CarDealerHost.BuyPrompt, StringComparison.Ordinal) || prompt.StartsWith(CarDealerHost.SellPrompt, StringComparison.Ordinal))
                into.Add(ShopsTip);
            if (wantedLevel) return; // the rest waits for a calm moment
            if (onFoot && played >= WeaponsAfter) into.Add(WeaponsTip);
            if (played >= MapAfter || drove >= DriveFor) into.Add(MapTip);
        }

        bool Quiet(HudModel m) =>
            !s.Ready || s.Paused || s.Held || s.ScreenShut // the Backspace that shut the sheet hides no tip
            || s.Downed != null && s.Downed.Down
            || s.Shops != null && s.Shops.Busy
            || s.Garages != null && s.Garages.Busy
            || s.Dealer != null && s.Dealer.Busy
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
            if (s.Shops != null && s.Shops.Busy || s.Dealer != null && s.Dealer.Busy) Book.Done(ShopsTip);
            if (onFoot) played += dt;
            if (seated || s.Bike != null) drove += dt;
            Wanted(wanted, m.VehiclePrompt, onFoot, m.WantedStars > 0 || m.WantedReporting, played, drove);
            string id = Book.Tick(dt, quiet, wanted);
            if (id != null && !quiet && Dismissed()) { Book.Dismiss(); id = null; }
            Write(m, quiet ? null : id, (float)Book.Alpha);
        }

        static bool Dismissed() => KeyBindings.Pressed(Act.HideTip, Ctx.Global);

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
