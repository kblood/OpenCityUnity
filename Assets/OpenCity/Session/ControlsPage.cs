using System.Collections.Generic;
using GameSystems.Bindings;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// BACKLOG 76: the pause menu's Controls page, where the player rebinds. Every action of <see cref="KeyBindings"/> in the order
    /// of Resources/OpenCityControls.json, grouped by where it applies, with its keyboard and its gamepad binding; up and down pick
    /// an action, left and right the side, Enter or A takes the next key or button pressed for it (<see cref="ChordCapture"/>: hold
    /// Shift, Ctrl or Alt, or LB, RB or LT, first for a chord; Esc or Start cancel), Delete, Backspace or X put a binding back to its
    /// default, and the last rows reset everything or go back; Esc or B go back to the menu. A fixed side is shown dimmed and cannot be
    /// chosen; two actions on the same chord where both apply are shown red, and the note under the list names the other. Changes are
    /// kept in the settings file (<see cref="KeyBindings.Save"/>; never in a smoke). F1 keeps opening the read-only sheet
    /// (<see cref="ControlsSheet"/>). Its own panel, a sibling of the pause menu's; it ticks before the menu, which leaves the keys
    /// to it while it is open.
    /// </summary>
    [DefaultExecutionOrder(-5)]
    public sealed class ControlsPage : MonoBehaviour
    {
        /// <summary>Over the pause menu (90) and the sheet (93), under the slot pages (95): it is never open with them.</summary>
        public const int Order = 94;
        /// <summary>The rows after the actions.</summary>
        public const string ResetRow = "reset-all", BackRow = "back";
        public static readonly Color Clash = new Color32(0xff, 0x7b, 0x6b, 255);

        static readonly string[] KeyModifiers = { "Shift", "Ctrl", "Alt" }, KeyCancel = { "Escape" };
        static readonly string[] PadModifiers = { "LeftShoulder", "RightShoulder", "LeftTrigger" }, PadCancel = { "Start" };
        static readonly string[] MouseButtons = { "Mouse.Left", "Mouse.Right", "Mouse.Middle", "Mouse.Forward", "Mouse.Back" };
        // GamepadButton names, one per button (the enum's aliases A / Cross / South would name it three ways)
        static readonly string[] PadButtons = { "DpadUp", "DpadDown", "DpadLeft", "DpadRight", "North", "East", "South", "West", "LeftStick", "RightStick", "LeftShoulder", "RightShoulder", "LeftTrigger", "RightTrigger", "Start", "Select" };
        static readonly Color Selection = new Color(240f / 255f, 199f / 255f, 126f / 255f, 0.16f);
        const float CellWidth = 290f, ViewHeight = 640f, Margin = 44f;
        const string BrowseHint = "Up and down: action   Left and right: keyboard or gamepad   Enter or A: change   Delete or X: default   Y: all controls   Esc or B: back";
        const string KeysHint = "Press the new key or mouse button; hold Shift, Ctrl or Alt first for a chord.   Esc: cancel";
        const string PadHint = "Press the new button; hold LB, RB or LT first for a chord.   Start: cancel";

        sealed class Item
        {
            public string Id;
            /// <summary>Null on the reset and back rows.</summary>
            public BindingAction Action;
            public VisualElement Row;
            public readonly Label[] Cells = new Label[2];
        }

        static ControlsPage current;

        /// <summary>The page of the session (null before one starts).</summary>
        public static ControlsPage Current => current;
        public static bool IsOpen => current != null && current.Shown;
        /// <summary>Waiting for the key or button of a binding: no other screen reads the devices.</summary>
        public static bool Capturing => current != null && current.capture != null;
        /// <summary>The frame the page last shut (-1: never): the key that shut it does nothing else that frame.</summary>
        public static int ClosedFrame { get; private set; } = -1;
        /// <summary>The selected cell: an action id (or <see cref="ResetRow"/>, <see cref="BackRow"/>) and the side.</summary>
        public static (string Id, BindingSide Side) Selected => current != null ? current.Cell : (null, BindingSide.Keys);
        /// <summary>The note under the list (a clash: "G is also: Push a car upright").</summary>
        public static string Note => current != null ? current.note.text : "";

        /// <summary>Opens the page over the pause menu (the menu opens first when it is shut).</summary>
        public static bool Open()
        {
            if (current == null) return false;
            if (current.menu != null && !current.menu.Open) current.menu.Show(true);
            if (current.menu != null && !current.menu.Open) return false;
            return current.Show();
        }

        public static void Close() => current?.Hide();

        /// <summary>Selects the cell of <paramref name="id"/> on <paramref name="side"/> (false: no such row, or a capture is on).</summary>
        public static bool Select(string id, BindingSide side) => current != null && current.SelectCell(id, side);

        public bool Shown { get; private set; }
        public (string Id, BindingSide Side) Cell => (index >= 0 && index < items.Count ? items[index].Id : null, side);
        /// <summary>A capture is on or ended this frame: the key pressed for it is the page's alone (the menu does not shut on P or Start).</summary>
        public bool Swallowing => capture != null || capturedFrame == Time.frameCount;
        public VisualElement Root => root;
        public VisualElement Box => box;
        /// <summary>Every label of the page (a layout test checks none overflows).</summary>
        public IReadOnlyList<Label> Labels => labels;

        PauseMenu menu;
        PanelSettings settings;
        VisualElement root, box, viewport, content, thumb;
        Label note, hint;
        readonly List<Item> items = new List<Item>();
        readonly List<Label> labels = new List<Label>();
        string[] shown;
        bool[] clash;
        int index, shownVersion = -1, shownFrame = -1, captureFrame = -1, capturedFrame = -1, firstAction;
        BindingSide side;
        ChordCapture capture;
        string holding;
        float offset;
        Vector2 pointer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            current = null;
            ClosedFrame = -1;
        }

        public static ControlsPage Create(Transform parent, PauseMenu menu)
        {
            var go = new GameObject("Controls page");
            go.transform.SetParent(parent, false);
            var page = go.AddComponent<ControlsPage>();
            page.menu = menu;
            page.Build();
            current = page;
            return page;
        }

        Label Text(VisualElement parent, string name, string text, float size, Color color, bool bold = false, float spacing = 0f)
        {
            var l = Page.Text(parent, name, text, size, color, bold, spacing);
            labels.Add(l);
            return l;
        }

        void Build()
        {
            UIDocument document;
            (document, settings) = Page.Panel(gameObject, Order);
            // as the sheet: the panel is never under 1920x1080 logical pixels, so the page fits whole on any screen
            settings.screenMatchMode = PanelScreenMatchMode.Expand;
            root = document.rootVisualElement;
            root.style.backgroundColor = new Color(0.03f, 0.05f, 0.06f, 0.45f);
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;

            box = new VisualElement { name = "rebind" };
            box.style.width = 1300;
            box.style.paddingTop = 26; box.style.paddingBottom = 22;
            box.style.paddingLeft = box.style.paddingRight = 34;
            box.style.backgroundColor = Page.Box;
            Page.Frame(box, Page.Rule);
            root.Add(box);

            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.style.flexDirection = FlexDirection.Row;
            head.style.justifyContent = Justify.SpaceBetween;
            head.style.alignItems = Align.FlexEnd;
            head.style.marginBottom = 14;
            box.Add(head);
            Text(head, "rebind-title", "CONTROLS", 30, Page.Ink, true, 5);
            Text(head, "rebind-kept", "KEPT FOR THE NEXT GAME", 14, Page.Caption, true, 1.5f).style.marginBottom = 4;

            var columns = new VisualElement { pickingMode = PickingMode.Ignore };
            columns.style.flexDirection = FlexDirection.Row;
            columns.style.paddingLeft = 14; columns.style.paddingRight = 18;
            columns.style.paddingBottom = 6;
            columns.style.borderBottomWidth = 1; columns.style.borderBottomColor = Page.Rule;
            box.Add(columns);
            Text(columns, "rebind-legend-what", "ACTION", 14, Page.Ink, true, 1.5f).style.flexGrow = 1;
            Column(Text(columns, "rebind-legend-keys", "KEYBOARD AND MOUSE", 14, Page.Accent, true, 1.5f));
            Column(Text(columns, "rebind-legend-pad", "GAMEPAD", 14, ControlsSheet.Pad, true, 1.5f));

            viewport = new VisualElement { name = "rebind-view", pickingMode = PickingMode.Ignore };
            viewport.style.height = ViewHeight;
            viewport.style.overflow = Overflow.Hidden;
            viewport.style.marginTop = 6;
            box.Add(viewport);
            content = new VisualElement { name = "rebind-rows", pickingMode = PickingMode.Ignore };
            content.style.flexShrink = 0; // its own height, taller than the viewport: it scrolls, its rows are never squeezed
            viewport.Add(content);
            var track = new VisualElement { pickingMode = PickingMode.Ignore };
            track.style.position = Position.Absolute;
            track.style.right = 0; track.style.top = 0; track.style.bottom = 0; track.style.width = 4;
            track.style.backgroundColor = Page.Rule;
            viewport.Add(track);
            thumb = new VisualElement { pickingMode = PickingMode.Ignore };
            thumb.style.position = Position.Absolute;
            thumb.style.left = 0; thumb.style.right = 0;
            thumb.style.backgroundColor = Page.Accent;
            track.Add(thumb);

            string group = null;
            foreach (var a in KeyBindings.Set.Actions)
            {
                string g = a.Contexts.Length > 0 ? a.Contexts[0] : "";
                if (g != group) { Group(g, group == null); group = g; }
                var it = new Item { Id = a.Id, Action = a, Row = Row("rebind-" + a.Id) };
                var name = Text(it.Row, it.Row.name + "-name", a.Name, 18, Page.Ink);
                name.style.flexGrow = 1; name.style.flexShrink = 1;
                name.style.overflow = Overflow.Hidden;
                name.style.textOverflow = TextOverflow.Ellipsis;
                it.Cells[0] = MakeCell(it.Row, it.Row.name + "-keys", Page.Ink);
                it.Cells[1] = MakeCell(it.Row, it.Row.name + "-pad", ControlsSheet.Pad);
                items.Add(it);
            }
            firstAction = 0;
            var reset = new Item { Id = ResetRow, Row = Row("rebind-" + ResetRow) };
            reset.Row.style.marginTop = 14;
            reset.Row.style.paddingTop = reset.Row.style.paddingBottom = 8;
            Text(reset.Row, reset.Row.name + "-label", "Reset to defaults", 20, Page.Ink, true);
            items.Add(reset);
            var back = new Item { Id = BackRow, Row = Row("rebind-" + BackRow) };
            back.Row.style.paddingTop = back.Row.style.paddingBottom = 8;
            Text(back.Row, back.Row.name + "-label", "Back", 20, Page.Ink, true);
            items.Add(back);
            shown = new string[items.Count * 2];
            clash = new bool[items.Count * 2];

            var foot = new VisualElement { pickingMode = PickingMode.Ignore };
            foot.style.marginTop = 10;
            foot.style.paddingTop = 10;
            foot.style.borderTopWidth = 1; foot.style.borderTopColor = Page.Rule;
            box.Add(foot);
            note = Text(foot, "rebind-note", "", 17, Page.Caption, true);
            note.style.minHeight = 24;
            hint = Text(foot, "rebind-hint", BrowseHint, 15, Page.Caption);
            hint.style.marginTop = 6;

            root.style.display = DisplayStyle.None;
            content.RegisterCallback<GeometryChangedEvent>(_ => Scroll());
        }

        static void Column(Label l)
        {
            l.style.width = CellWidth;
            l.style.flexShrink = 0;
            l.style.marginLeft = 8;
            l.style.paddingLeft = 10;
        }

        void Group(string context, bool first)
        {
            string title = context switch
            {
                Ctx.Foot => "ON FOOT", Ctx.Cuffed => "IN CUFFS", Ctx.Car => "DRIVING AND RIDING", Ctx.Bike => "ON A BIKE", Ctx.Global => "ANYWHERE",
                _ => context.ToUpperInvariant(),
            };
            var l = Text(content, "rebind-group-" + context, title, 14, Page.Accent, true, 2);
            l.style.flexShrink = 0;
            l.style.marginTop = first ? 6 : 14;
            l.style.marginBottom = 3;
            l.style.marginLeft = 14;
        }

        VisualElement Row(string name)
        {
            var row = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexShrink = 0;
            row.style.alignItems = Align.Center;
            row.style.paddingTop = row.style.paddingBottom = 2;
            row.style.paddingLeft = 14; row.style.paddingRight = 18;
            row.style.marginBottom = 1;
            Page.Frame(row, Color.clear);
            content.Add(row);
            return row;
        }

        Label MakeCell(VisualElement row, string name, Color color)
        {
            var c = Text(row, name, "", 18, color, true);
            Column(c);
            c.style.paddingRight = 10;
            c.style.paddingTop = c.style.paddingBottom = 4;
            c.style.overflow = Overflow.Hidden;
            c.style.textOverflow = TextOverflow.Ellipsis;
            Page.Frame(c, Color.clear);
            return c;
        }

        /// <summary>A panel of its own for a test or a shot (rendered into <paramref name="target"/>), open.</summary>
        public void RenderInto(RenderTexture target)
        {
            settings.targetTexture = target;
            Show();
        }

        /// <summary>Opens the page on its first action's keyboard binding.</summary>
        public bool Show()
        {
            if (Shown) return false;
            Shown = true;
            shownFrame = Time.frameCount;
            capture = null;
            index = firstAction;
            side = BindingSide.Keys;
            offset = 0f;
            content.style.top = 0f;
            var mouse = Mouse.current;
            pointer = mouse != null ? mouse.position.ReadValue() : default;
            root.style.display = DisplayStyle.Flex;
            Refresh();
            Scroll();
            return true;
        }

        public void Hide()
        {
            if (!Shown) return;
            Shown = false;
            capture = null;
            ClosedFrame = Time.frameCount;
            root.style.display = DisplayStyle.None;
        }

        bool SelectCell(string id, BindingSide on)
        {
            if (capture != null) return false;
            int i = items.FindIndex(x => x.Id == id);
            if (i < 0) return false;
            index = i;
            side = on;
            Mark();
            Scroll();
            return true;
        }

        static bool Hit(ButtonControl b) => b != null && b.wasPressedThisFrame;
        static bool Let(ButtonControl b) => b != null && b.wasReleasedThisFrame;

        void Update()
        {
            if (!Shown) return;
            if (KeyBindings.Version != shownVersion) Refresh();
            int frame = Time.frameCount;
            if (capture != null)
            {
                if (frame != captureFrame) Feed(); // not the Enter or A that started it
                return;
            }
            if (frame == shownFrame || frame == capturedFrame) return; // the Enter that opened it; the key that was just bound
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            if (Hit(kb?.escapeKey) || Hit(pad?.buttonEast)) { Hide(); return; }
            if (Hit(pad?.buttonNorth) && menu != null) { Hide(); menu.Controls.Show(true); return; } // the whole sheet, for a pad
            var keys = MenuKeys.Read();
            if (keys.Down) Move(1);
            if (keys.Up) Move(-1);
            if (keys.Left) Side(BindingSide.Keys);
            if (keys.Right) Side(BindingSide.Pad);
            if (keys.Accept) { Activate(); return; }
            if (Hit(kb?.deleteKey) || Hit(kb?.backspaceKey) || Hit(pad?.buttonWest)) { ResetCell(); return; }
            Pointer();
        }

        void Move(int by)
        {
            index = (index + by + items.Count) % items.Count;
            Mark();
            Scroll();
        }

        void Side(BindingSide to)
        {
            if (side == to || items[index].Action == null) return;
            side = to;
            Mark();
        }

        void Activate()
        {
            var it = items[index];
            if (it.Id == ResetRow)
            {
                KeyBindings.Set.ResetAll();
                KeyBindings.Save();
                Refresh();
                return;
            }
            if (it.Id == BackRow) { Hide(); return; }
            if (it.Action.IsFixed(side)) return;
            capture = side == BindingSide.Keys ? new ChordCapture(KeyModifiers, KeyCancel) : new ChordCapture(PadModifiers, PadCancel);
            captureFrame = Time.frameCount;
            holding = null;
            hint.text = side == BindingSide.Keys ? KeysHint : PadHint;
            Mark();
        }

        void ResetCell()
        {
            var a = items[index].Action;
            if (a == null || a.IsFixed(side) || KeyBindings.Set.IsDefault(a.Id, side)) return;
            KeyBindings.Set.Reset(a.Id, side);
            KeyBindings.Save();
            Refresh();
        }

        /// <summary>The frame's presses and releases to the capture: the keyboard and the mouse's buttons, or the pad's buttons.
        /// Esc (keys) or Start (pad) cancel; the other device's own cancel key does too.</summary>
        void Feed()
        {
            var c = capture;
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            bool cancel;
            if (side == BindingSide.Keys)
            {
                if (kb != null)
                {
                    var all = kb.allKeys;
                    for (int i = 0; i < all.Count; i++) if (all[i].wasPressedThisFrame) c.Down(KeyBindings.NameOf(all[i].keyCode));
                }
                foreach (string n in MouseButtons) if (Hit(KeyBindings.KeyControl(n))) c.Down(n);
                if (kb != null)
                {
                    var all = kb.allKeys;
                    for (int i = 0; i < all.Count; i++) if (all[i].wasReleasedThisFrame) c.Up(KeyBindings.NameOf(all[i].keyCode));
                }
                foreach (string n in MouseButtons) if (Let(KeyBindings.KeyControl(n))) c.Up(n);
                cancel = Hit(pad?.startButton);
            }
            else
            {
                foreach (string n in PadButtons) if (Hit(KeyBindings.PadControl(n))) c.Down(n);
                foreach (string n in PadButtons) if (Let(KeyBindings.PadControl(n))) c.Up(n);
                cancel = Hit(kb?.escapeKey);
            }
            if (c.Done || cancel)
            {
                capture = null;
                capturedFrame = Time.frameCount;
                hint.text = BrowseHint;
                if (c.Done && !c.Cancelled && !c.Result.IsNone && KeyBindings.Set.Set(items[index].Id, side, c.Result)) KeyBindings.Save();
                Refresh();
                return;
            }
            if (c.Holding != holding)
            {
                holding = c.Holding;
                Mark();
            }
        }

        /// <summary>The mouse: the cell under it is selected when it moves, a click changes it (or takes the row); the wheel moves the selection.</summary>
        void Pointer()
        {
            var mouse = Mouse.current;
            if (mouse == null || root.panel == null) return;
            float wheel = mouse.scroll.ReadValue().y;
            if (wheel > 0.01f) Move(-1);
            else if (wheel < -0.01f) Move(1);
            Vector2 at = mouse.position.ReadValue();
            bool click = mouse.leftButton.wasPressedThisFrame;
            if (at == pointer && !click) return;
            pointer = at;
            Vector2 p = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(at.x, Screen.height - at.y));
            if (!viewport.worldBound.Contains(p)) return;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (!it.Row.worldBound.Contains(p)) continue;
                var to = side;
                bool onCell = false;
                if (it.Action != null)
                {
                    if (it.Cells[0].worldBound.Contains(p)) { to = BindingSide.Keys; onCell = true; }
                    else if (it.Cells[1].worldBound.Contains(p)) { to = BindingSide.Pad; onCell = true; }
                }
                if (i != index || to != side)
                {
                    index = i;
                    side = to;
                    Mark();
                }
                if (click && (it.Action == null || onCell)) Activate();
                return;
            }
        }

        /// <summary>The bindings and the clashes anew (on a change only: a read of every cell allocates).</summary>
        void Refresh()
        {
            shownVersion = KeyBindings.Version;
            var set = KeyBindings.Set;
            for (int i = 0; i < items.Count; i++)
            {
                var a = items[i].Action;
                for (int s = 0; s < 2; s++)
                {
                    shown[i * 2 + s] = a != null ? KeyBindings.Shown(a.Id, (BindingSide)s) : "";
                    clash[i * 2 + s] = a != null && set.ConflictsOf(a.Id, (BindingSide)s).Count > 0;
                }
            }
            Mark();
        }

        string CaptureText()
        {
            if (holding == null) return side == BindingSide.Keys ? "press a key…" : "press a button…";
            return KeyBindings.ChordLabel(new Chord(holding), side) + (side == BindingSide.Pad ? BindingText.PadJoin : BindingText.KeysJoin) + "…";
        }

        /// <summary>The selection, the cells' texts and colours and the note drawn again.</summary>
        void Mark()
        {
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                bool row = i == index;
                it.Row.style.backgroundColor = row ? Selection : Color.clear;
                if (it.Action == null)
                {
                    Page.Frame(it.Row, row ? Page.Accent : Color.clear);
                    continue;
                }
                for (int s = 0; s < 2; s++)
                {
                    var cell = it.Cells[s];
                    bool on = row && s == (int)side;
                    bool locked = it.Action.IsFixed((BindingSide)s);
                    bool capturing = on && capture != null;
                    string text = capturing ? CaptureText() : shown[i * 2 + s];
                    if (cell.text != text) cell.text = text;
                    Color color = clash[i * 2 + s] ? Clash : locked ? Page.Caption : s == 0 ? Page.Ink : ControlsSheet.Pad;
                    cell.style.color = capturing ? Page.Accent : color;
                    cell.style.opacity = locked ? 0.45f : 1f;
                    cell.style.backgroundColor = capturing ? new Color(240f / 255f, 199f / 255f, 126f / 255f, 0.22f) : Color.clear;
                    Page.Frame(cell, on ? Page.Accent : Color.clear);
                }
            }
            Describe();
        }

        /// <summary>The note under the list for the selected cell: its clash, that it is fixed, its default, its fixed alternate.</summary>
        void Describe()
        {
            var it = items[index];
            string text = "";
            Color color = Page.Caption;
            if (it.Id == ResetRow) text = "Every key and button back to the game's own.";
            else if (it.Id == BackRow) text = "Back to the pause menu.";
            else if (capture != null) text = it.Action.Name;
            else
            {
                var a = it.Action;
                var set = KeyBindings.Set;
                string label = shown[index * 2 + (int)side];
                if (clash[index * 2 + (int)side])
                {
                    var names = new List<string>();
                    foreach (string other in set.ConflictsOf(a.Id, side))
                    {
                        var b = set.Find(other);
                        names.Add(b != null ? b.Name : other);
                    }
                    text = label + " is also: " + string.Join(", ", names);
                    color = Clash;
                }
                else if (a.IsFixed(side)) text = label + ": fixed, it is not rebound.";
                else if (!set.IsDefault(a.Id, side))
                {
                    var d = a.Default(side);
                    text = "Default: " + (d.IsNone ? KeyBindings.Unbound : KeyBindings.ChordLabel(d, side)) + (side == BindingSide.Keys ? ".   Delete puts it back." : ".   X puts it back.");
                }
                else if (!a.Alternate(side).IsNone) text = KeyBindings.ChordLabel(a.Alternate(side), side) + " works too (fixed).";
            }
            if (note.text != text) note.text = text;
            note.style.color = color;
        }

        readonly List<float> tops = new List<float>();

        /// <summary>The line top (<paramref name="tops"/>, ascending) nearest <paramref name="want"/> at or before it (<paramref name="up"/>),
        /// or at or after it; the first line stands for the list's own top, 0.</summary>
        public static float Stop(IReadOnlyList<float> tops, float want, bool up)
        {
            if (tops.Count == 0 || want <= 0f) return 0f;
            float at = 0f;
            for (int i = 1; i < tops.Count; i++)
            {
                if (tops[i] > want + 0.5f) return up ? at : tops[i];
                at = tops[i];
                if (Mathf.Abs(at - want) <= 0.5f) return at;
            }
            return at;
        }

        /// <summary>The list scrolled so the selected row shows with a little of what is round it.</summary>
        void Scroll()
        {
            if (items.Count == 0) return;
            var row = items[index].Row.layout;
            float view = viewport.layout.height, total = content.layout.height;
            if (float.IsNaN(row.y) || float.IsNaN(view) || float.IsNaN(total) || view <= 0f) return;
            float want = offset;
            if (index == firstAction) want = 0f;
            else if (row.y - Margin < want) want = row.y - Margin;
            else if (row.yMax + Margin > want + view) want = row.yMax + Margin - view;
            // whole lines at the top: the list stops at the top of a row or a heading, never half way into one (lane perf-dealer). The
            // end of the list may leave a little room under it for that
            tops.Clear();
            foreach (var line in content.Children()) if (line.resolvedStyle.display != DisplayStyle.None) tops.Add(line.layout.y);
            float last = Stop(tops, Mathf.Max(0f, total - view), false);
            if (want != offset) want = Stop(tops, want, want < offset);
            want = Mathf.Clamp(want, 0f, last);
            if (Mathf.Abs(want - offset) > 0.01f)
            {
                offset = want;
                content.style.top = -offset;
            }
            if (total <= view) { thumb.style.display = DisplayStyle.None; return; }
            thumb.style.display = DisplayStyle.Flex;
            thumb.style.top = offset / total * view;
            thumb.style.height = view * view / total;
        }

        void OnDestroy()
        {
            if (current == this) current = null;
            if (settings != null) Destroy(settings);
        }
    }
}
