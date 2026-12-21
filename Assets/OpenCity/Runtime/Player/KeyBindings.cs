using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GameSystems.Bindings;
using GameSystems.Saves;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace OpenCity.Player
{
    /// <summary>The ids of the rebindable actions (Resources/OpenCityControls.json "actions").</summary>
    public static class Act
    {
        public const string WalkForward = "walk-forward", WalkBack = "walk-back", WalkLeft = "walk-left", WalkRight = "walk-right";
        public const string Sprint = "sprint", Jog = "jog", Jump = "jump", Upright = "upright";
        public const string Fire = "fire", Aim = "aim", Reload = "reload", Shoulder = "shoulder";
        public const string Pistol = "pistol", Shotgun = "shotgun", Rifle = "rifle", GunPrev = "gun-prev", GunNext = "gun-next";
        public const string Enter = "enter", Ride = "ride", Use = "use", Struggle = "struggle";
        public const string Throttle = "throttle", Brake = "brake", SteerLeft = "steer-left", SteerRight = "steer-right";
        public const string Reverse = "reverse", Handbrake = "handbrake", Horn = "horn", LookBack = "look-back";
        public const string RadioPrev = "radio-prev", RadioNext = "radio-next", IndicateLeft = "indicate-left", IndicateRight = "indicate-right";
        public const string Hazards = "hazards", Lights = "lights", GearDown = "gear-down", GearUp = "gear-up", BikeUp = "bike-up";
        public const string Map = "map", Mission = "mission", Weather = "weather", Pause = "pause", Controls = "controls";
        public const string QuickSave = "quicksave", QuickLoad = "quickload", HideTip = "hide-tip", Phone = "phone";
    }

    /// <summary>The contexts an action applies in (a read names where the player is, so a chord of another context never takes the press).</summary>
    public static class Ctx
    {
        public const string Foot = "foot", Car = "car", Bike = "bike", Cuffed = "cuffed", Global = BindingSet.Global;
    }

    /// <summary>
    /// BACKLOG 76: the player's key and button bindings and every read of them. The defaults are the actions of
    /// Resources/OpenCityControls.json (the table the F1 sheet, the README and the pause menu's Controls page show); the player's
    /// own are kept in the settings file (&lt;persistentDataPath&gt;/settings.json, "controls"; never the save game) when <see
    /// cref="Begin"/> is told so. An unattended session plays on the defaults and writes nothing.
    /// <para>The reads follow GameSystems Bindings' chord rules: a plain press yields to a chord of the same control whose modifier is
    /// held (LT + X reloads and opens no door, LB + d-pad right starts a mission and does not turn the dial), and a plain tap on a
    /// control that is a chord's modifier counts on its release when no chord used it meanwhile (LB shifts a motorcycle down when
    /// let go, so LB + d-pad up quick-saves without a gear change). A fixed alternate (Up beside W, Esc beside P) always works.</para>
    /// <para>Prompts and help text name the current keys through <see cref="Prompt"/> and <see cref="Text"/> ("{enter}  Enter").</para>
    /// </summary>
    public static partial class KeyBindings
    {
        public const string Resource = "OpenCityControls";
        public const string SettingsFileName = "settings.json";
        public const string SettingsSchema = "opencity.settings.v1";
        /// <summary>What a side with nothing bound shows.</summary>
        public const string Unbound = "–";

        static BindingCatalog catalog;
        static Dictionary<string, string>[] notes;
        static string settingsPath;
        static readonly Dictionary<string, Key> keyNames = new Dictionary<string, Key>(StringComparer.Ordinal);
        static readonly Dictionary<string, GamepadButton> padNames = new Dictionary<string, GamepadButton>(StringComparer.Ordinal);
        static readonly HashSet<string> badNames = new HashSet<string>(StringComparer.Ordinal);
        static readonly HashSet<ButtonControl> consumed = new HashSet<ButtonControl>();
        // controls that went down while a modifier of one of their chords was held: a plain hold of them gives way until let go
        static readonly HashSet<ButtonControl> taken = new HashSet<ButtonControl>();
        static readonly List<ButtonControl> drop = new List<ButtonControl>();
        static int swept = -1, chordsVersion = -1;
        static List<Chord>[] modifierChords;
        // one delegate per side, so a read allocates nothing
        static readonly Func<string, bool>[] heldBy = { n => IsDown(KeyControl(n)), n => IsDown(PadControl(n)) };
        static readonly Func<string, bool> anyModifier = _ => true;
        static readonly Func<string, string> keyFallback = KeyFallback;
        static readonly Dictionary<(string, string), string> prompts = new Dictionary<(string, string), string>();
        static int promptsVersion = -1;
        static BindingSet promptsSet;

        /// <summary>The actions, their names and the display names of the controls.</summary>
        public static BindingCatalog Catalog => catalog ??= LoadCatalog();
        public static BindingSet Set => Catalog.Set;
        /// <summary>Counts binding changes (the sheet and the page redraw on a new one).</summary>
        public static int Version => Set.Version;
        /// <summary>Whether a change is written to the settings file.</summary>
        public static bool Persist { get; private set; }

        /// <summary>The settings file: &lt;persistentDataPath&gt;/settings.json unless a test sets its own.</summary>
        public static string SettingsPath
        {
            get => settingsPath ?? Path.Combine(Application.persistentDataPath, SettingsFileName);
            set => settingsPath = value;
        }

        /// <summary>Domain reload is off: a new Play Mode session starts on the defaults and writes nothing until <see cref="Begin"/>.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Persist = false;
            settingsPath = null;
            catalog?.Set.ResetAll();
            consumed.Clear();
            taken.Clear();
            claims.Clear();
            before.Clear();
            swept = -1;
            modifierChords = null;
        }

        static BindingCatalog LoadCatalog()
        {
            var asset = Resources.Load<TextAsset>(Resource);
            if (asset == null) throw new InvalidOperationException($"Resources/{Resource}.json is missing");
            string text = asset.text;
            Resources.UnloadAsset(asset);
            return Parse(text);
        }

        /// <summary>The catalog of a controls table's text (the shipped one, or a test's); its notes become the ones shown.</summary>
        public static BindingCatalog Parse(string json)
        {
            object tree = SaveJson.Parse(json);
            var c = BindingCatalog.Parse(tree);
            var n = new[] { new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal) };
            if (tree is Dictionary<string, object> root && root.TryGetValue("actions", out object a) && a is List<object> list)
                foreach (object item in list)
                    if (item is Dictionary<string, object> o && o.TryGetValue("id", out object id) && id is string s)
                    {
                        if (o.TryGetValue("keysNote", out object k) && k is string ks) n[0][s] = ks;
                        if (o.TryGetValue("padNote", out object p) && p is string ps) n[1][s] = ps;
                    }
            notes = n;
            return c;
        }

        /// <summary>Uses <paramref name="table"/> (a test's) as the catalog; null goes back to the shipped one.</summary>
        public static void UseCatalog(BindingCatalog table, string json = null)
        {
            if (table == null) { catalog = null; notes = null; return; }
            if (json != null) Parse(json);
            catalog = table;
        }

        // ---- the settings file ----

        /// <summary>The player's bindings from the settings file when <paramref name="persist"/>, else the defaults; changes are
        /// written from then on only when it persists.</summary>
        public static void Begin(bool persist)
        {
            Persist = false;
            Set.ResetAll();
            if (persist) LoadFrom(SettingsPath);
            Persist = persist;
        }

        /// <summary>The bindings of a settings file over the defaults (a missing or broken file leaves the defaults). Returns
        /// whether a file was read; <paramref name="problems"/> gets what was skipped.</summary>
        public static bool LoadFrom(string path, List<string> problems = null)
        {
            Set.ResetAll();
            try
            {
                if (!File.Exists(path)) return false;
                if (!(SaveJson.Parse(File.ReadAllText(path, Encoding.UTF8)) is Dictionary<string, object> root)) { problems?.Add("the settings file is not a JSON object"); return false; }
                if (!root.TryGetValue("controls", out object controls)) return true;
                Set.ReadOverrides(controls, problems);
                return true;
            }
            catch (Exception e) when (e is IOException || e is FormatException || e is UnauthorizedAccessException)
            {
                problems?.Add(e.Message);
                Set.ResetAll();
                return false;
            }
        }

        /// <summary>Writes the bindings into the settings file at <paramref name="path"/> (its other settings kept), through a
        /// temporary file.</summary>
        public static void SaveTo(string path)
        {
            Dictionary<string, object> root = null;
            try
            {
                if (File.Exists(path)) root = SaveJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
            }
            catch (FormatException) { root = null; }
            root ??= new Dictionary<string, object>();
            root["schema"] = SettingsSchema;
            root["controls"] = Set.OverridesTree();
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = path + ".tmp";
            File.WriteAllText(temp, SaveJson.Write(root), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }

        /// <summary>Keeps the bindings in the settings file when the session persists (never in a test or a smoke).</summary>
        public static void Save()
        {
            if (!Persist || OpenCity.Audio.AutomationMute.Active) return;
            try { SaveTo(SettingsPath); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogWarning($"[controls] could not write {SettingsPath}: {e.Message}"); }
        }

        // ---- controls by name ----

        /// <summary>A keys-side control: a keyboard key by its Input System name, Shift / Ctrl / Alt (either side), or a mouse
        /// button ("Mouse.Left"). Null when the device is missing or the name is no control.</summary>
        public static ButtonControl KeyControl(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (name.StartsWith("Mouse.", StringComparison.Ordinal))
            {
                var m = Mouse.current;
                if (m == null) return null;
                switch (name)
                {
                    case "Mouse.Left": return m.leftButton;
                    case "Mouse.Right": return m.rightButton;
                    case "Mouse.Middle": return m.middleButton;
                    case "Mouse.Forward": return m.forwardButton;
                    case "Mouse.Back": return m.backButton;
                    default: return null;
                }
            }
            var kb = Keyboard.current;
            if (kb == null) return null;
            switch (name)
            {
                case "Shift": return kb.shiftKey;
                case "Ctrl": return kb.ctrlKey;
                case "Alt": return kb.altKey;
            }
            return TryKey(name, out Key key) ? kb[key] : null;
        }

        /// <summary>A pad button by its GamepadButton name ("West", "LeftShoulder", "DpadUp"); null when there is no pad.</summary>
        public static ButtonControl PadControl(string name, Gamepad pad = null)
        {
            pad ??= Gamepad.current;
            if (pad == null || string.IsNullOrEmpty(name)) return null;
            return TryPad(name, out GamepadButton b) ? pad[b] : null;
        }

        public static ButtonControl Control(BindingSide side, string name) => side == BindingSide.Keys ? KeyControl(name) : PadControl(name);

        public static bool TryKey(string name, out Key key)
        {
            if (keyNames.TryGetValue(name, out key)) return true;
            if (badNames.Contains(name)) return false;
            if (Enum.TryParse(name, false, out key) && key != Key.None && key != Key.IMESelected) { keyNames[name] = key; return true; }
            badNames.Add(name);
            return false;
        }

        public static bool TryPad(string name, out GamepadButton button)
        {
            if (padNames.TryGetValue(name, out button)) return true;
            if (badNames.Contains("pad:" + name)) return false;
            if (Enum.TryParse(name, false, out button)) { padNames[name] = button; return true; }
            badNames.Add("pad:" + name);
            return false;
        }

        /// <summary>The keys-side name of an Input System key ("F", "Digit1"; Shift, Ctrl and Alt for either side).</summary>
        public static string NameOf(Key key)
        {
            switch (key)
            {
                case Key.LeftShift: case Key.RightShift: return "Shift";
                case Key.LeftCtrl: case Key.RightCtrl: return "Ctrl";
                case Key.LeftAlt: case Key.RightAlt: return "Alt";
                default: return key.ToString();
            }
        }

        // ---- reads ----

        /// <summary>A trigger counts as down from this travel (the reads before rebinding used 0.4, the Input System's own press
        /// point is 0.5): LT at 0.45 aims and makes X reload, as it did.</summary>
        public const float TriggerDown = 0.4f;

        static bool IsTrigger(ButtonControl c)
        {
            var pad = c.device as Gamepad;
            return pad != null && (c == pad.leftTrigger || c == pad.rightTrigger);
        }

        static bool IsDown(ButtonControl c) => c != null && (IsTrigger(c) ? c.ReadValue() >= TriggerDown : c.isPressed);
        static bool Hit(ButtonControl c) => c != null && c.wasPressedThisFrame;

        /// <summary>
        /// Once a frame: marks the modifiers a chord used (their own tap is then not counted when they are let go) and forgets the
        /// ones let go before this frame. Every read calls it; <see cref="BindingsDriver"/> calls it each frame in play anyway.
        /// </summary>
        public static void Sweep()
        {
            int frame = Time.frameCount;
            if (frame == swept) return;
            swept = frame;
            drop.Clear();
            foreach (var c in consumed) if (c == null || c.device == null || !c.device.added || !IsDown(c) && !c.wasReleasedThisFrame) drop.Add(c);
            foreach (var c in drop) consumed.Remove(c);
            drop.Clear();
            foreach (var c in taken) if (c == null || c.device == null || !c.device.added || !IsDown(c)) drop.Add(c);
            foreach (var c in drop) taken.Remove(c);
            SweepClaims();
            if (chordsVersion != Set.Version || modifierChords == null)
            {
                modifierChords = new[] { Set.ModifierChords(BindingSide.Keys), Set.ModifierChords(BindingSide.Pad) };
                chordsVersion = Set.Version;
            }
            for (int s = 0; s < 2; s++)
            {
                var side = (BindingSide)s;
                foreach (var chord in modifierChords[s])
                {
                    var mod = Control(side, chord.Modifier);
                    if (!IsDown(mod)) continue;
                    var control = Control(side, chord.Control);
                    if (!Hit(control)) continue;
                    consumed.Add(mod);
                    taken.Add(control);
                }
            }
        }

        /// <summary>Whether <paramref name="chord"/> was pressed this frame on <paramref name="side"/> by the chord rules in <paramref name="context"/>.</summary>
        public static bool ChordPressed(Chord chord, BindingSide side, string context)
        {
            if (chord.IsNone) return false;
            Sweep();
            var control = Control(side, chord.Control);
            if (control == null) return false;
            if (chord.HasModifier) return Hit(control) && IsDown(Control(side, chord.Modifier));
            if (!control.wasPressedThisFrame && !control.wasReleasedThisFrame) return false; // most frames: no scan
            if (Claimed(control)) return false;
            if (Set.Yields(chord, side, context, heldBy[(int)side])) return false;
            if (Set.IsModifier(chord.Control, side, context)) return control.wasReleasedThisFrame && !consumed.Contains(control);
            return Hit(control);
        }

        /// <summary>Whether <paramref name="chord"/> is held on <paramref name="side"/>. A plain one gives way only when its control
        /// went down as a chord in <paramref name="context"/> (LB then Y changes the weather and does not reverse; Y held, then LB
        /// to signal, keeps reversing).</summary>
        public static bool ChordHeld(Chord chord, BindingSide side, string context)
        {
            if (chord.IsNone) return false;
            var control = Control(side, chord.Control);
            if (!IsDown(control)) return false;
            if (chord.HasModifier) return IsDown(Control(side, chord.Modifier));
            return !Claimed(control) && !TakenByChord(chord, control, side, context);
        }

        static bool TakenByChord(Chord plain, ButtonControl control, BindingSide side, string context)
        {
            Sweep();
            return taken.Contains(control) && Set.Yields(plain, side, context, anyModifier);
        }

        /// <summary>How far <paramref name="chord"/> is in (a trigger's travel, a button 0 or 1).</summary>
        public static float ChordValue(Chord chord, BindingSide side, string context)
        {
            if (chord.IsNone) return 0f;
            var control = Control(side, chord.Control);
            if (control == null) return 0f;
            float value = control.ReadValue();
            if (value <= 0f) return 0f;
            if (chord.HasModifier ? !IsDown(Control(side, chord.Modifier)) : Claimed(control) || TakenByChord(chord, control, side, context)) return 0f;
            return value;
        }

        /// <summary>The bound chord of <paramref name="id"/> on a side pressed this frame (the alternate left out).</summary>
        public static bool PressedBound(BindingSide side, string id, string context = null) => ChordPressed(Set.Get(id, side), side, context ?? First(id));
        /// <summary>The fixed alternate of <paramref name="id"/> on a side pressed this frame.</summary>
        public static bool PressedAlternate(BindingSide side, string id, string context = null) => ChordPressed(AlternateOf(id, side), side, context ?? First(id));
        /// <summary>Pressed this frame on <paramref name="side"/>, the bound chord or the alternate.</summary>
        public static bool PressedOn(BindingSide side, string id, string context = null) => PressedBound(side, id, context) || PressedAlternate(side, id, context);
        /// <summary>Pressed this frame on the keys or the pad.</summary>
        public static bool Pressed(string id, string context = null) => PressedOn(BindingSide.Keys, id, context) || PressedOn(BindingSide.Pad, id, context);

        public static bool HeldOn(BindingSide side, string id, string context = null)
        {
            string ctx = context ?? First(id);
            return ChordHeld(Set.Get(id, side), side, ctx) || ChordHeld(AlternateOf(id, side), side, ctx);
        }

        /// <summary>Held on the keys or the pad.</summary>
        public static bool Held(string id, string context = null) => HeldOn(BindingSide.Keys, id, context) || HeldOn(BindingSide.Pad, id, context);

        /// <summary>How far in on <paramref name="side"/>: a trigger's travel, a key or button 0 or 1.</summary>
        public static float ValueOn(BindingSide side, string id, string context = null)
        {
            string ctx = context ?? First(id);
            return Mathf.Max(ChordValue(Set.Get(id, side), side, ctx), ChordValue(AlternateOf(id, side), side, ctx));
        }

        /// <summary>Whether the pad button of <paramref name="id"/> was used as a chord's modifier since it went down (the car's
        /// indicator on LB does not blink after LB + d-pad up).</summary>
        public static bool UsedAsModifier(BindingSide side, string id)
        {
            Sweep();
            var chord = Set.Get(id, side);
            if (chord.IsNone || chord.HasModifier) return false;
            var c = Control(side, chord.Control);
            return c != null && consumed.Contains(c);
        }

        /// <summary>A press of get-in on foot: F, or Shift+F (and the pad's LB + X), which only the car's own passenger seat takes
        /// apart; a bike, a carjack and a break-in take it as F, as they always did. LT + X (reload) is not one.</summary>
        public static bool EnterOnFoot() => EnterOnFoot(BindingSide.Keys) || EnterOnFoot(BindingSide.Pad);
        /// <summary><see cref="EnterOnFoot"/> on one side.</summary>
        public static bool EnterOnFoot(BindingSide side) =>
            (PressedOn(side, Act.Enter, Ctx.Foot) || PressedOn(side, Act.Ride, Ctx.Foot)) && !PressedOn(side, Act.Reload, Ctx.Foot);

        static Chord AlternateOf(string id, BindingSide side)
        {
            var a = Set.Find(id);
            return a != null ? a.Alternate(side) : Chord.None;
        }

        static string First(string id)
        {
            var a = Set.Find(id);
            return a != null && a.Contexts.Length == 1 ? a.Contexts[0] : null;
        }

        // ---- what the player sees ----

        /// <summary>"F", "Shift+F", "LB + X"; "" when nothing is bound.</summary>
        public static string Label(string id, BindingSide side = BindingSide.Keys)
        {
            var c = Set.Get(id, side);
            return c.IsNone ? "" : ChordLabel(c, side);
        }

        public static string ChordLabel(Chord chord, BindingSide side) => BindingText.Label(chord, side, Catalog.Names(side), side == BindingSide.Keys ? keyFallback : null);

        /// <summary>What a side shows on the controls page: its label, or its note ("left stick", "LB + RB") where it has no chord.</summary>
        public static string Shown(string id, BindingSide side)
        {
            string l = Label(id, side);
            if (l.Length > 0) return l;
            _ = Catalog;
            return notes != null && notes[(int)side].TryGetValue(id, out string note) ? Text(note) : Unbound;
        }

        /// <summary>A template with {id} and {pad:id} replaced by the current bindings ("–" for one unbound).</summary>
        public static string Text(string template) => BindingText.Render(template, (id, side) => { string l = Label(id, side); return l.Length > 0 ? l : Unbound; });

        /// <summary>A HUD prompt: the action's key, two spaces, the words ("F  Enter").</summary>
        public static string Prompt(string id, string words)
        {
            if (promptsVersion != Set.Version || !ReferenceEquals(promptsSet, Set))
            {
                prompts.Clear();
                promptsVersion = Set.Version;
                promptsSet = Set;
            }
            if (prompts.TryGetValue((id, words), out string text)) return text;
            string l = Label(id);
            text = (l.Length > 0 ? l : Unbound) + "  " + words;
            if (prompts.Count < 256) prompts[(id, words)] = text; // the words are a few fixed phrases; a stray dynamic one is not kept forever
            return text;
        }

        /// <summary>Key names the table does not have: "NumpadPlus" to "Numpad Plus", "F12" and "Q" as they are.</summary>
        static string KeyFallback(string name)
        {
            if (name.Length <= 3) return name;
            var sb = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1])) sb.Append(' ');
                sb.Append(name[i]);
            }
            return sb.ToString();
        }
    }

    /// <summary>Sweeps <see cref="KeyBindings"/> first thing every frame in play, so a chord's modifier is marked even on a frame
    /// no reader asked.</summary>
    [DefaultExecutionOrder(-10000)]
    public sealed class BindingsDriver : MonoBehaviour
    {
        static BindingsDriver instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (instance != null) return;
            var go = new GameObject("Key bindings") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            instance = go.AddComponent<BindingsDriver>();
        }

        void Update() => KeyBindings.Sweep();
    }
}
