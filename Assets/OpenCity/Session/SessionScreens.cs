using System;
using System.Collections.Generic;
using GameSystems.Bindings;
using GameSystems.Soundscape;
using OpenCity.Audio;
using OpenCity.Hud;
using OpenCity.Player;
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
    /// The pause menu: Esc, P or the gamepad's Start (the pause binding, BACKLOG 76) opens and closes it, and it opens by itself when the game's window loses the focus. While
    /// it is up time stands still (physics, traffic, people, missions) and nothing but the menu reads the devices. Resume, the quality
    /// tier, Settings, Controls (the rebind page, <see cref="ControlsPage"/>; F1 in the menu opens the read-only controls sheet, BACKLOG 65), quit; the arrow keys or the d-pad and Enter or A, or the mouse. Settings (lane audio-mix) is a second page: a
    /// level bar per bus of the mix (<see cref="AudioMix"/>: master, music and radio, effects, vehicles, city ambience, voices), mute all,
    /// look sensitivity, invert Y and the field of view (<see cref="ViewSettings"/>), the day's length and the weather (<see cref="ClockSettings"/>), kept in PlayerPrefs in a person's session; Esc, B or
    /// Back return to the first page. It reads the Input System's devices itself, so it needs no event system in the scene. Save game
    /// and Load game open the slot pages (<see cref="SlotMenu"/>, lane saves-title).
    /// </summary>
    public sealed class PauseMenu : MonoBehaviour
    {
        public const string ResumeItem = "resume", TierItem = "tier", SettingsItem = "settings", QuitItem = "quit";
        public const string SaveItem = "save", LoadItem = "load", ControlsItem = "controls";
        public const string MuteItem = "mute", SensitivityItem = "sensitivity", InvertItem = "invertY", FovItem = "fov", BackItem = "back";
        public const string DayItem = "dayLength", WeatherItem = "weather";
        /// <summary>The settings row of a bus of the mix ("bus-Music").</summary>
        public static string BusItem(string bus) => "bus-" + bus;
        static readonly string[] MainItems = { ResumeItem, SaveItem, LoadItem, TierItem, SettingsItem, ControlsItem, QuitItem };
        static readonly string[] SettingsItems = Settings();

        static string[] Settings()
        {
            var list = new List<string>();
            foreach (string bus in MixBus.All) list.Add(BusItem(bus));
            list.AddRange(new[] { MuteItem, SensitivityItem, InvertItem, FovItem, DayItem, WeatherItem, BackItem });
            return list.ToArray();
        }

        public bool Open { get; private set; }
        /// <summary>The settings page is showing (else the first page).</summary>
        public bool OnSettings => page == 1;
        /// <summary>The item the keys act on.</summary>
        public string Selected => Items[selected];
        /// <summary>Set by a smoke to see Quit without leaving; null quits the game.</summary>
        public Action Quit;
        /// <summary>The Save game and Load game pages.</summary>
        public SlotMenu Slots { get; private set; }
        /// <summary>The controls sheet (BACKLOG 65): F1 in the menu opens it over the menu; F1 in play opens it alone.</summary>
        public ControlsSheet Controls { get; private set; }
        /// <summary>The rebind page (BACKLOG 76): the Controls row opens it over the menu.</summary>
        public ControlsPage Rebind { get; private set; }

        string[] Items => page == 0 ? MainItems : SettingsItems;

        PlaySession session;
        PanelSettings settings;
        VisualElement root;
        readonly VisualElement[] boxes = new VisualElement[2];
        readonly VisualElement[][] rows = { new VisualElement[MainItems.Length], new VisualElement[SettingsItems.Length] };
        readonly Label[][] values = { new Label[MainItems.Length], new Label[SettingsItems.Length] };
        readonly VisualElement[][] fills = { new VisualElement[MainItems.Length], new VisualElement[SettingsItems.Length] };
        readonly VisualElement[][] bars = { new VisualElement[MainItems.Length], new VisualElement[SettingsItems.Length] };
        int selected, page, hintVersion = -1;
        Vector2 pointer;
        Label hint;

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
            boxes[0] = Box("pause", "PAUSED", 0, 11f);
            var rule = new VisualElement();
            rule.style.height = 1;
            rule.style.marginTop = 14;
            rule.style.marginBottom = 16;
            rule.style.backgroundColor = Page.Rule;
            boxes[0].Add(rule);
            // the keys live on the controls sheet now (one table, BACKLOG 65), not in this box; the hint names the current F1 (BACKLOG 76)
            hint = Page.Text(boxes[0], "pause-hint", "", 15, Page.Caption);
            Hint();
            boxes[1] = Box("settings", "SETTINGS", 1, 6f);
            var note = Page.Text(boxes[1], "settings-note", "Left and right change a setting; it is kept for the next game.", 14, Page.Caption);
            note.style.marginTop = 10;
            boxes[1].style.display = DisplayStyle.None;
            root.style.display = DisplayStyle.None;
            // A sibling, not a child: a UIDocument under another UIDocument joins its parent's panel, and giving it panel
            // settings of its own then fails an assertion in the player (UIDocument.set_panelSettings), which stopped the
            // session on start in the IL2CPP build (smoke jmxtqc1clca78).
            Slots = SlotMenu.Create(transform.parent, session);
            Controls = ControlsSheet.Create(transform.parent, session);
            Rebind = ControlsPage.Create(transform.parent, this);
            Mark();
        }

        VisualElement Box(string name, string title, int which, float pad)
        {
            var box = new VisualElement { name = name };
            box.style.width = 700;
            box.style.paddingTop = box.style.paddingBottom = which == 0 ? 30 : 24;
            box.style.paddingLeft = box.style.paddingRight = 36;
            box.style.backgroundColor = Page.Box;
            Page.Frame(box, Page.Rule);
            root.Add(box);
            Page.Text(box, name + "-title", title, 30, Page.Ink, true, 5).style.marginBottom = which == 0 ? 20 : 14;
            string[] items = which == 0 ? MainItems : SettingsItems;
            for (int i = 0; i < items.Length; i++)
            {
                if (which == 1 && i == 0) Section(box, "Sound", true);
                if (which == 1 && items[i] == SensitivityItem) Section(box, "View and controls", true);
                if (which == 1 && items[i] == DayItem) Section(box, "Time and weather", true);
                var row = new VisualElement { name = "pause-" + items[i] };
                row.style.flexDirection = FlexDirection.Row;
                row.style.justifyContent = Justify.SpaceBetween;
                row.style.alignItems = Align.Center;
                row.style.paddingTop = row.style.paddingBottom = pad;
                row.style.paddingLeft = row.style.paddingRight = 14;
                row.style.marginBottom = which == 0 ? 6 : 3;
                Page.Frame(row, Color.clear);
                box.Add(row);
                rows[which][i] = row;
                Page.Text(row, row.name + "-label", Label(items[i]), which == 0 ? 21 : 19, Page.Ink, true);
                if (!Stepped(items[i])) continue;
                var right = new VisualElement();
                right.style.flexDirection = FlexDirection.Row;
                right.style.alignItems = Align.Center;
                row.Add(right);
                if (items[i].StartsWith("bus-", StringComparison.Ordinal))
                {
                    var bar = new VisualElement { name = row.name + "-bar", pickingMode = PickingMode.Ignore };
                    bar.style.width = 170;
                    bar.style.height = 8;
                    bar.style.marginRight = 14;
                    bar.style.backgroundColor = Page.Rule;
                    var fill = new VisualElement { pickingMode = PickingMode.Ignore };
                    fill.style.height = Length.Percent(100);
                    fill.style.backgroundColor = Page.Accent;
                    bar.Add(fill);
                    right.Add(bar);
                    bars[which][i] = bar;
                    fills[which][i] = fill;
                }
                var value = Page.Text(right, "pause-" + items[i] + "-value", "", which == 0 ? 21 : 19, Page.Accent, true);
                value.style.minWidth = which == 0 ? 0 : 150;
                value.style.unityTextAlign = TextAnchor.MiddleRight;
                values[which][i] = value;
            }
            return box;
        }

        /// <summary>The first page's hint with the current controls-sheet key (drawn again only after a binding changed).</summary>
        void Hint()
        {
            if (hint == null || hintVersion == KeyBindings.Version) return;
            hintVersion = KeyBindings.Version;
            hint.text = KeyBindings.Text("Controls: change any key or pad button. {controls} at any time in play: the controls sheet.");
        }

        static void Section(VisualElement box, string text, bool show)
        {
            if (!show) return;
            var l = Page.Text(box, "", text.ToUpperInvariant(), 13, Page.Caption, true, 2);
            l.style.marginTop = 6;
            l.style.marginBottom = 4;
            l.style.marginLeft = 14;
        }

        static string Label(string item)
        {
            if (item.StartsWith("bus-", StringComparison.Ordinal)) return MixBus.Label(item.Substring(4));
            return item switch
            {
                ResumeItem => "Resume", SaveItem => "Save game", LoadItem => "Load game", TierItem => "Quality", SettingsItem => "Settings", ControlsItem => "Controls", QuitItem => "Quit to desktop",
                MuteItem => "Mute all sound", SensitivityItem => "Look sensitivity", InvertItem => "Invert look Y", FovItem => "Field of view",
                DayItem => "Day length", WeatherItem => "Weather",
                _ => "Back",
            };
        }

        static bool Stepped(string item) => item != ResumeItem && item != SaveItem && item != LoadItem && item != SettingsItem && item != ControlsItem && item != QuitItem && item != BackItem;

        /// <summary>The value a stepped row shows ("&lt;   HIGH   &gt;", "&lt;   70 %   &gt;"), on either page.</summary>
        public string Value(string item)
        {
            for (int p = 0; p < 2; p++)
            {
                int i = Array.IndexOf(p == 0 ? MainItems : SettingsItems, item);
                if (i >= 0) return values[p][i] != null ? values[p][i].text : null;
            }
            return null;
        }

        string Text(string item)
        {
            if (item == TierItem) return QualityTiers.Current;
            if (item.StartsWith("bus-", StringComparison.Ordinal)) return Percent((float)AudioMix.Levels.Level(item.Substring(4)));
            return item switch
            {
                MuteItem => AudioMix.Levels.Muted ? "On" : "Off",
                SensitivityItem => ViewSettings.Sensitivity.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " x",
                InvertItem => ViewSettings.InvertY ? "On" : "Off",
                FovItem => Mathf.RoundToInt(ViewSettings.Fov) + "°",
                DayItem => ClockSettings.DayText, WeatherItem => ClockSettings.WeatherText,
                _ => "",
            };
        }

        void Mark()
        {
            for (int p = 0; p < 2; p++)
            {
                string[] items = p == 0 ? MainItems : SettingsItems;
                for (int i = 0; i < items.Length; i++)
                {
                    if (values[p][i] != null) values[p][i].text = "<   " + Text(items[i]) + "   >";
                    if (fills[p][i] != null)
                    {
                        float level = (float)AudioMix.Levels.Level(items[i].Substring(4));
                        fills[p][i].style.width = Length.Percent(level * 100f);
                        fills[p][i].style.opacity = AudioMix.Levels.Muted ? 0.35f : 1f;
                    }
                    bool on = p == page && i == selected;
                    rows[p][i].style.backgroundColor = on ? new Color(240f / 255f, 199f / 255f, 126f / 255f, 0.16f) : Color.clear;
                    Page.Frame(rows[p][i], on ? Page.Accent : Color.clear);
                }
                if (boxes[p] != null) boxes[p].style.display = p == page ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        bool MapBusy => session != null && session.Map != null && (session.Map.Open || session.Map.ClosedFrame == Time.frameCount);
        /// <summary>A shop dialog is up or shut this frame: its Esc / B go back and close it, not open the menu (lane respray-shop).</summary>
        bool ShopBusy => session != null && (session.Shops != null && session.Shops.Busy || session.Garages != null && session.Garages.Busy || session.Dealer != null && session.Dealer.Busy);
        /// <summary>The controls sheet is up over the game (F1) or shut this frame: its Esc / B / Start go back, not open the menu.</summary>
        bool SheetBusy => Controls != null && (Controls.Open || Controls.ClosedFrame == Time.frameCount);

        /// <summary>The frame the menu last shut (-1: never): the key that shut it does nothing else that frame (B, a witness's E).</summary>
        public int ClosedFrame { get; private set; } = -1;

        public void Show(bool on)
        {
            if (Open == on || session == null || !session.Ready) return;
            if (on && session.Saves != null && session.Saves.Loading) return;
            Open = on;
            if (!on) Slots.Hide();
            if (!on) Controls.Hide();
            if (!on) Rebind.Hide();
            if (!on) ClosedFrame = Time.frameCount;
            selected = 0;
            page = 0;
            session.Hold(on);
            Time.timeScale = on ? 0f : 1f;
            AudioListener.pause = on;
            root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            Mark();
        }

        /// <summary>Opens the settings page (true) or goes back to the first one; the selection goes to its top (or back to Settings).</summary>
        public void ShowSettings(bool on)
        {
            if (!Open || OnSettings == on) return;
            page = on ? 1 : 0;
            selected = on ? 0 : Array.IndexOf(MainItems, SettingsItem);
            Mark();
        }

        /// <summary>Selects an item of the page showing (false if it has none such).</summary>
        public bool Select(string item)
        {
            int i = Array.IndexOf(Items, item);
            if (i < 0) return false;
            selected = i;
            Mark();
            return true;
        }

        void Update()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            bool Hit(UnityEngine.InputSystem.Controls.ButtonControl a) => a != null && a.wasPressedThisFrame;
            if (MapBusy) return; // the map pauses on its own; its Esc / B shut it, not open the menu
            if (!Open && ShopBusy) return;
            if (!Open && SheetBusy) return;
            // BACKLOG 76: the pause binding (P, Esc beside it, Start) and the sheet's (F1) are the player's; the menu's own keys are not
            bool shut = KeyBindings.PressedBound(BindingSide.Keys, Act.Pause) || KeyBindings.PressedOn(BindingSide.Pad, Act.Pause); // P or Start, not Esc
            if (Open && (Rebind.Shown || ControlsPage.ClosedFrame == Time.frameCount))
            {
                // the rebind page has the keys (it ticks before the menu): P or Start shut the menu, but not the press a capture took
                // (Esc cancels a capture and nothing else); the Esc or B that shut the page this frame does nothing here
                if (Rebind.Shown && !Rebind.Swallowing && shut) Show(false);
                return;
            }
            if (Open && Slots.Open)
            {
                // a slot page: P or Start shut the menu; Esc or B go back to it (the page's own keys)
                if (shut) Show(false);
                else if (Slots.Tick() is string load) { Show(false); session.Saves.LoadFrom(load); }
                return;
            }
            if (Open && Controls.Open)
            {
                // the controls sheet: P or Start shut the menu; F1, Esc, Backspace or B go back to it
                if (shut) Show(false);
                else Controls.Tick();
                return;
            }
            if (Open && !OnSettings && KeyBindings.Pressed(Act.Controls)) { Controls.Show(true); return; }
            bool back = Hit(kb?.escapeKey) || KeyBindings.PressedOn(BindingSide.Pad, Act.Pause) || (Open && Hit(pad?.buttonEast));
            if (Open && OnSettings && (back || Hit(kb?.backspaceKey))) { ShowSettings(false); return; }
            if (back || KeyBindings.Pressed(Act.Pause)) { Show(!Open); return; }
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
            var here = rows[page];
            for (int i = 0; i < here.Length; i++)
            {
                if (!here[i].worldBound.Contains(panel)) continue;
                if (selected != i) { selected = i; Mark(); }
                if (!click) return;
                var bar = bars[page][i];
                if (bar != null && panel.x >= bar.worldBound.xMin - 6f && panel.x <= bar.worldBound.xMax + 6f)
                {
                    // a click on a level bar sets the level there
                    AudioMix.Set(Items[i].Substring(4), Mathf.InverseLerp(bar.worldBound.xMin, bar.worldBound.xMax, panel.x));
                    Mark();
                    return;
                }
                var value = values[page][i];
                Do(value != null && panel.x < value.worldBound.center.x ? -1f : 1f);
                return;
            }
        }

        // A slot page stands in for the menu's box rather than over it (its rows read through the page's translucent box,
        // play-session 03d/03e); after the frame's input and the route's coroutines, so a page opened or shut this frame counts.
        void LateUpdate()
        {
            if (boxes[0] != null) boxes[0].style.visibility = Open && (Slots.Open || Controls.Open || Rebind.Shown) ? Visibility.Hidden : Visibility.Visible;
            if (Open) Hint();
        }

        void Move(int by)
        {
            selected = (selected + by + Items.Length) % Items.Length;
            Mark();
        }

        static string Percent(float v) => Mathf.RoundToInt(v * 100f) + " %";

        /// <summary>The selected row one step left (-1) or right (+1): the tier, a level by 10 %, a switch, the sensitivity or the field of view.</summary>
        public void Step(int by)
        {
            string item = Selected;
            if (item.StartsWith("bus-", StringComparison.Ordinal)) AudioMix.Levels.Step(item.Substring(4), by);
            else if (item == MuteItem) AudioMix.Levels.SetMuted(!AudioMix.Levels.Muted);
            else if (item == SensitivityItem) ViewSettings.Sensitivity += by * ViewSettings.SensitivityStep;
            else if (item == InvertItem) ViewSettings.InvertY = !ViewSettings.InvertY;
            else if (item == FovItem) ViewSettings.Fov += by * ViewSettings.FovStep;
            else if (item == DayItem) ClockSettings.StepDay(by);
            else if (item == WeatherItem) ClockSettings.StepWeather(by);
            else if (item == TierItem)
            {
                int at = Mathf.Max(0, Array.IndexOf(QualityTiers.Names, QualityTiers.Current));
                session.SetTier(QualityTiers.Names[(at + by + QualityTiers.Names.Length) % QualityTiers.Names.Length]);
            }
            else return;
            Mark();
        }

        /// <summary>The selected item; <paramref name="side"/> is where the mouse clicked a value (left of it is lower, right is higher).</summary>
        void Do(float side)
        {
            switch (Selected)
            {
                case ResumeItem: Show(false); break;
                case SaveItem: case LoadItem: Slots.Show(Selected == SaveItem); break;
                case ControlsItem: Rebind.Show(); break;
                case SettingsItem: ShowSettings(true); break;
                case BackItem: ShowSettings(false); break;
                case QuitItem:
                    if (Quit != null) Quit(); else Application.Quit(0);
                    break;
                default: Step(side < 0f ? -1 : 1); break;
            }
        }

        void OnApplicationFocus(bool focus)
        {
            if (!focus && session != null && !session.Setup.Unattended && !MapBusy && !SheetBusy) Show(true);
        }

        void OnDestroy()
        {
            if (Open) { Time.timeScale = 1f; AudioListener.pause = false; }
            if (settings != null) Destroy(settings);
        }
    }
}
