using System;
using System.Collections.Generic;
using OpenCity.Hud;
using OpenCity.Radio;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>What the session's full-screen pages share: a HUD-styled UI Toolkit panel over the game.</summary>
    static class Page
    {
        public static readonly Color Ink = (Color)new Color32(0xf7, 0xf5, 0xef, 255), Caption = (Color)new Color32(0xbd, 0xc9, 0xc5, 255), Accent = (Color)new Color32(0xf0, 0xc7, 0x7e, 255);
        public static readonly Color Box = new Color(20f / 255f, 30f / 255f, 33f / 255f, 0.94f), Rule = new Color(230f / 255f, 235f / 255f, 220f / 255f, 0.22f), Back = (Color)new Color32(0x0e, 0x16, 0x1a, 255);

        public static (UIDocument document, PanelSettings settings) Panel(GameObject go, int order)
        {
            // Every page owns its panel, so it must not sit under another UIDocument (that one's panel would claim it).
            for (var up = go.transform.parent; up != null; up = up.parent)
                if (up.GetComponent<UIDocument>() != null)
                    throw new InvalidOperationException($"{go.name}: a page may not sit under the UIDocument of {up.name}");
            var asset = Resources.Load<PanelSettings>(HudPanel.SettingsResource);
            var settings = asset != null ? UnityEngine.Object.Instantiate(asset) : ScriptableObject.CreateInstance<PanelSettings>();
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = HudPanel.Reference;
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0.5f;
            settings.sortingOrder = order;
            settings.clearColor = false;
            var document = go.AddComponent<UIDocument>();
            document.panelSettings = settings;
            var root = document.rootVisualElement;
            root.style.position = Position.Absolute;
            root.style.left = root.style.right = root.style.top = root.style.bottom = 0;
            return (document, settings);
        }

        public static Label Text(VisualElement parent, string name, string text, float size, Color color, bool bold = false, float spacing = 0f)
        {
            var l = new Label(text) { name = name, pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.letterSpacing = spacing;
            l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0;
            l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            parent.Add(l);
            return l;
        }

        public static void Frame(VisualElement e, Color c, float width = 1f)
        {
            e.style.borderTopWidth = e.style.borderRightWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = width;
            e.style.borderTopColor = e.style.borderRightColor = e.style.borderBottomColor = e.style.borderLeftColor = c;
        }
    }

    /// <summary>The screen over the city while it loads: the name, a bar, what is being done; or why the game cannot start.</summary>
    public sealed class LoadingScreen : MonoBehaviour
    {
        PanelSettings settings;
        VisualElement bar, track;
        Label note;
        bool failed;

        public static LoadingScreen Create(Transform parent)
        {
            var go = new GameObject("Loading screen");
            go.transform.SetParent(parent, false);
            var screen = go.AddComponent<LoadingScreen>();
            screen.Build();
            return screen;
        }

        void Build()
        {
            UIDocument document;
            (document, settings) = Page.Panel(gameObject, 100);
            var root = document.rootVisualElement;
            root.style.backgroundColor = Page.Back;
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;
            var box = new VisualElement { name = "loading" };
            box.style.width = 560;
            root.Add(box);
            Page.Text(box, "loading-title", "OPENCITY", 54, Page.Ink, true, 10);
            track = new VisualElement { name = "loading-track" };
            track.style.height = 4;
            track.style.marginTop = 26;
            track.style.marginBottom = 14;
            track.style.backgroundColor = Page.Rule;
            box.Add(track);
            bar = new VisualElement { name = "loading-bar" };
            bar.style.height = 4;
            bar.style.width = Length.Percent(0);
            bar.style.backgroundColor = Page.Accent;
            track.Add(bar);
            note = Page.Text(box, "loading-note", "Starting", 18, Page.Caption);
            note.style.whiteSpace = WhiteSpace.Normal;
        }

        public void Progress(float share, string what)
        {
            if (failed) return;
            bar.style.width = Length.Percent(Mathf.Clamp01(share) * 100f);
            if (note.text != what) note.text = what;
        }

        public void ShowProblem(string problem)
        {
            failed = true;
            track.style.display = DisplayStyle.None;
            note.text = "The game could not start: " + problem + "\n\nEsc quits. The details are in Player.log.";
            note.style.color = Page.Ink;
            note.style.marginTop = 26;
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;
        }

        void Update()
        {
            if (failed && (Keyboard.current?.escapeKey.wasPressedThisFrame == true || Gamepad.current?.startButton.wasPressedThisFrame == true)) Application.Quit(1);
        }

        public void Close() => Destroy(gameObject);

        void OnDestroy()
        {
            if (settings != null) Destroy(settings);
        }
    }

    /// <summary>
    /// The pause menu: Esc, P or the gamepad's Start opens and closes it, and it opens by itself when the game's window loses the focus. While
    /// it is up time stands still (physics, traffic, people, missions) and nothing but the menu reads the devices. Resume, the quality
    /// tier, the master and music volumes, quit; the arrow keys or the d-pad and Enter or A, or the mouse. It reads the Input System's devices itself, so it needs no
    /// event system in the scene. Save game and Load game open the slot pages (<see cref="SlotMenu"/>, lane saves-title).
    /// </summary>
    public sealed class PauseMenu : MonoBehaviour
    {
        public const string ResumeItem = "resume", TierItem = "tier", MasterItem = "master", MusicItem = "music", QuitItem = "quit";
        public const string SaveItem = "save", LoadItem = "load";
        static readonly string[] Items = { ResumeItem, SaveItem, LoadItem, TierItem, MasterItem, MusicItem, QuitItem };

        public bool Open { get; private set; }
        /// <summary>The item the keys act on.</summary>
        public string Selected => Items[selected];
        /// <summary>Set by a smoke to see Quit without leaving; null quits the game.</summary>
        public Action Quit;
        /// <summary>The Save game and Load game pages.</summary>
        public SlotMenu Slots { get; private set; }

        PlaySession session;
        PanelSettings settings;
        VisualElement root;
        readonly VisualElement[] rows = new VisualElement[Items.Length];
        readonly Label[] values = new Label[Items.Length];
        int selected;
        Vector2 pointer;
        VisualElement box;

        static readonly (string keys, string pad, string what)[] Help =
        {
            ("W A S D, mouse", "left stick, right stick", "walk, look; steer, throttle and brake in a vehicle"),
            ("Shift / Space", "L3 / A", "on foot: run / jump"),
            ("F", "X", "get in, get on, get out"),
            ("Space", "A", "in a vehicle: handbrake"),
            ("R / C / L", "Y / R3 / d-pad up", "reverse (a fallen bike: upright) / look back / lights"),
            ("J", "d-pad right", "start the mission at a ring (in a car: J)"),
            (", / .", "d-pad left / right", "in a car: radio, previous / next station (and off)"),
            ("M", "Back", "the city map: waypoint, GPS route"),
            ("F5 / F9", "", "quick-save (not while wanted or on a mission) / quick-load"),
            ("Esc or P", "Start", "pause"),
        };

        public static PauseMenu Create(PlaySession session)
        {
            var go = new GameObject("Pause menu");
            go.transform.SetParent(session.transform, false);
            var menu = go.AddComponent<PauseMenu>();
            menu.session = session;
            menu.Build();
            return menu;
        }

        void Build()
        {
            UIDocument document;
            (document, settings) = Page.Panel(gameObject, 90);
            root = document.rootVisualElement;
            root.style.backgroundColor = new Color(0.03f, 0.05f, 0.06f, 0.55f);
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;
            box = new VisualElement { name = "pause" };
            box.style.width = 700;
            box.style.paddingTop = box.style.paddingBottom = 30;
            box.style.paddingLeft = box.style.paddingRight = 36;
            box.style.backgroundColor = Page.Box;
            Page.Frame(box, Page.Rule);
            root.Add(box);
            Page.Text(box, "pause-title", "PAUSED", 30, Page.Ink, true, 5).style.marginBottom = 20;
            for (int i = 0; i < Items.Length; i++)
            {
                var row = new VisualElement { name = "pause-" + Items[i] };
                row.style.flexDirection = FlexDirection.Row;
                row.style.justifyContent = Justify.SpaceBetween;
                row.style.paddingTop = row.style.paddingBottom = 11;
                row.style.paddingLeft = row.style.paddingRight = 14;
                row.style.marginBottom = 6;
                Page.Frame(row, Color.clear);
                box.Add(row);
                rows[i] = row;
                Page.Text(row, row.name + "-label", Label(Items[i]), 21, Page.Ink, true);
                if (Stepped(Items[i])) values[i] = Page.Text(row, "pause-" + Items[i] + "-value", "", 21, Page.Accent, true);
            }
            var rule = new VisualElement();
            rule.style.height = 1;
            rule.style.marginTop = 14;
            rule.style.marginBottom = 16;
            rule.style.backgroundColor = Page.Rule;
            box.Add(rule);
            foreach (var (keys, pad, what) in Help)
            {
                var line = new VisualElement();
                line.style.flexDirection = FlexDirection.Row;
                line.style.marginBottom = 6;
                box.Add(line);
                Page.Text(line, "", keys, 14, Page.Accent, true).style.width = 130;
                Page.Text(line, "", pad, 14, Page.Caption).style.width = 170;
                Page.Text(line, "", what, 14, Page.Ink);
            }
            root.style.display = DisplayStyle.None;
            // A sibling, not a child: a UIDocument under another UIDocument joins its parent's panel, and giving it panel
            // settings of its own then fails an assertion in the player (UIDocument.set_panelSettings), which stopped the
            // session on start in the IL2CPP build (smoke jmxtqc1clca78).
            Slots = SlotMenu.Create(transform.parent, session);
            Mark();
        }

        static string Label(string item) => item switch
        {
            ResumeItem => "Resume", SaveItem => "Save game", LoadItem => "Load game", TierItem => "Quality", MasterItem => "Master volume", MusicItem => "Music (radio)", _ => "Quit to desktop",
        };

        static bool Stepped(string item) => item == TierItem || item == MasterItem || item == MusicItem;

        /// <summary>The value a stepped row shows ("&lt;   HIGH   &gt;", "&lt;   70 %   &gt;").</summary>
        public string Value(string item)
        {
            int i = Array.IndexOf(Items, item);
            return i >= 0 && values[i] != null ? values[i].text : null;
        }

        void Mark()
        {
            for (int i = 0; i < Items.Length; i++)
            {
                if (values[i] == null) continue;
                string v = Items[i] == TierItem ? QualityTiers.Current : Items[i] == MasterItem ? Percent(RadioVolume.Master) : Percent(RadioVolume.Music);
                values[i].text = "<   " + v + "   >";
            }
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i].style.backgroundColor = i == selected ? new Color(240f / 255f, 199f / 255f, 126f / 255f, 0.16f) : Color.clear;
                Page.Frame(rows[i], i == selected ? Page.Accent : Color.clear);
            }
        }

        bool MapBusy => session != null && session.Map != null && (session.Map.Open || session.Map.ClosedFrame == Time.frameCount);

        /// <summary>The frame the menu last shut (-1: never): the key that shut it does nothing else that frame (B, a witness's E).</summary>
        public int ClosedFrame { get; private set; } = -1;

        public void Show(bool on)
        {
            if (Open == on || session == null || !session.Ready) return;
            if (on && session.Saves != null && session.Saves.Loading) return;
            Open = on;
            if (!on) Slots.Hide();
            if (!on) ClosedFrame = Time.frameCount;
            selected = 0;
            session.Hold(on);
            Time.timeScale = on ? 0f : 1f;
            AudioListener.pause = on;
            root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (on) Mark();
        }

        void Update()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            bool Hit(UnityEngine.InputSystem.Controls.ButtonControl a) => a != null && a.wasPressedThisFrame;
            if (MapBusy) return; // the map pauses on its own; its Esc / B shut it, not open the menu
            if (Open && Slots.Open)
            {
                // a slot page: P or Start shut the menu; Esc or B go back to it (the page's own keys)
                if (Hit(kb?.pKey) || Hit(pad?.startButton)) Show(false);
                else if (Slots.Tick() is string load) { Show(false); session.Saves.LoadFrom(load); }
                return;
            }
            if (Hit(kb?.escapeKey) || Hit(kb?.pKey) || Hit(pad?.startButton) || (Open && Hit(pad?.buttonEast))) { Show(!Open); return; }
            if (!Open) return;
            if (Hit(kb?.downArrowKey) || Hit(kb?.sKey) || Hit(pad?.dpad.down) || Hit(pad?.leftStick.down)) Move(1);
            if (Hit(kb?.upArrowKey) || Hit(kb?.wKey) || Hit(pad?.dpad.up) || Hit(pad?.leftStick.up)) Move(-1);
            if (Hit(kb?.leftArrowKey) || Hit(kb?.aKey) || Hit(pad?.dpad.left) || Hit(pad?.leftStick.left)) Step(-1);
            if (Hit(kb?.rightArrowKey) || Hit(kb?.dKey) || Hit(pad?.dpad.right) || Hit(pad?.leftStick.right)) Step(1);
            if (Hit(kb?.enterKey) || Hit(kb?.numpadEnterKey) || Hit(kb?.spaceKey) || Hit(pad?.buttonSouth)) { Do(0f); return; }

            var mouse = Mouse.current;
            if (mouse == null || root.panel == null) return;
            Vector2 at = mouse.position.ReadValue();
            Vector2 panel = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(at.x, Screen.height - at.y));
            bool click = mouse.leftButton.wasPressedThisFrame;
            if (at == pointer && !click) return;
            pointer = at;
            for (int i = 0; i < rows.Length; i++)
            {
                if (!rows[i].worldBound.Contains(panel)) continue;
                if (selected != i) { selected = i; Mark(); }
                if (click) Do(values[i] != null && panel.x < values[i].worldBound.center.x ? -1f : 1f);
                return;
            }
        }

        // A slot page stands in for the menu's box rather than over it (its rows read through the page's translucent box,
        // play-session 03d/03e); after the frame's input and the route's coroutines, so a page opened or shut this frame counts.
        void LateUpdate()
        {
            if (box != null) box.style.visibility = Open && Slots.Open ? Visibility.Hidden : Visibility.Visible;
        }

        void Move(int by)
        {
            selected = (selected + by + Items.Length) % Items.Length;
            Mark();
        }

        static string Percent(float v) => Mathf.RoundToInt(v * 100f) + " %";

        /// <summary>The selected row one step left (-1) or right (+1): the tier, or a volume by 10 %.</summary>
        public void Step(int by)
        {
            if (Selected == MasterItem) { RadioVolume.Master += by * RadioVolume.Step; Mark(); return; }
            if (Selected == MusicItem) { RadioVolume.Music += by * RadioVolume.Step; Mark(); return; }
            if (Selected != TierItem) return;
            int at = Mathf.Max(0, Array.IndexOf(QualityTiers.Names, QualityTiers.Current));
            session.SetTier(QualityTiers.Names[(at + by + QualityTiers.Names.Length) % QualityTiers.Names.Length]);
            Mark();
        }

        /// <summary>The selected item; <paramref name="side"/> is where the mouse clicked the tier (left of it is lower, right is higher).</summary>
        void Do(float side)
        {
            switch (Selected)
            {
                case ResumeItem: Show(false); break;
                case SaveItem: case LoadItem: Slots.Show(Selected == SaveItem); break;
                case TierItem: case MasterItem: case MusicItem: Step(side < 0f ? -1 : 1); break;
                case QuitItem:
                    if (Quit != null) Quit(); else Application.Quit(0);
                    break;
            }
        }

        void OnApplicationFocus(bool focus)
        {
            if (!focus && session != null && !session.Setup.Unattended && !MapBusy) Show(true);
        }

        void OnDestroy()
        {
            if (Open) { Time.timeScale = 1f; AudioListener.pause = false; }
            if (settings != null) Destroy(settings);
        }
    }
}
