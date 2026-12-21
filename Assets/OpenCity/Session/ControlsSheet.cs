using System.Collections.Generic;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// BACKLOG 65: the controls sheet, every key and pad button the game reads (<see cref="ControlsTable"/>) on one page in three
    /// columns. F1 opens it over the game (paused, like the map); the pause menu's Controls row opens it over the menu (Start or a
    /// pad: there is no free pad button for a sheet of its own). F1, Esc, Backspace or B go back (to the game, or to the menu); P or
    /// Start from the menu shut the menu. Its own panel, a sibling of the pause menu's (<see cref="Page.Panel"/>).
    /// <para>BACKLOG 76: the rows name the player's own bindings (<see cref="KeyBindings.Text"/>), redrawn when they change; F1 and
    /// P are the controls and pause bindings, Esc, Backspace and B stay the menus' own keys.</para>
    /// </summary>
    public sealed class ControlsSheet : MonoBehaviour
    {
        /// <summary>Between the pause menu (90) and the slot pages (95): it is never open with them.</summary>
        public const int Order = 93;
        public const int Columns = 3;

        public bool Open { get; private set; }
        /// <summary>Opened from the pause menu (it hands the keys back to the menu), else by F1 over the game.</summary>
        public bool FromMenu { get; private set; }
        /// <summary>The frame it last shut (-1: never): the key that shut it does nothing else that frame (Esc does not pause).</summary>
        public int ClosedFrame { get; private set; } = -1;
        /// <summary>The table drawn.</summary>
        public ControlsTable Table { get; private set; }
        /// <summary>The scale the sheet is drawn at: below 1 only where the panel is too short for it (wide screens, 3440x1440).</summary>
        public float Fit { get; private set; } = 1f;
        public VisualElement Root => root;
        public VisualElement Box => box;
        /// <summary>Every label of the sheet (the layout test checks none overflows).</summary>
        public IReadOnlyList<Label> Labels => labels;

        PlaySession session;
        PanelSettings settings;
        VisualElement root, box;
        readonly List<Label> labels = new List<Label>();
        // the labels that name bindings, with their templates, redrawn on a new KeyBindings.Version
        readonly List<(Label label, string template, bool pad)> bound = new List<(Label, string, bool)>();
        int shownFrame = -1, drawn = -1;

        public static readonly Color Pad = new Color32(0x9f, 0xc6, 0xd8, 255);
        const float KeysWidth = 178f, PadWidth = 150f, Gap = 34f;

        public static ControlsSheet Create(Transform parent, PlaySession session, ControlsTable table = null)
        {
            var go = new GameObject("Controls sheet");
            go.transform.SetParent(parent, false);
            var sheet = go.AddComponent<ControlsSheet>();
            sheet.session = session;
            sheet.Table = table ?? ControlsTable.Load();
            sheet.Build();
            return sheet;
        }

        /// <summary>A panel of its own for a test or a shot (rendered into <paramref name="target"/>), open.</summary>
        public void RenderInto(RenderTexture target)
        {
            settings.targetTexture = target;
            Open = true;
            root.style.display = DisplayStyle.Flex;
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
            // Expand: the panel is never under 1920x1080 logical pixels, so the 1780-wide sheet fits whole at its own size on a wide
            // screen (whose panel would be about 920 high under the HUD's match 0.5) and on a 4:3 or 5:4 one (narrower than 1780).
            settings.screenMatchMode = PanelScreenMatchMode.Expand;
            root = document.rootVisualElement;
            root.style.backgroundColor = new Color(0.03f, 0.05f, 0.06f, 0.8f);
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;

            box = new VisualElement { name = "controls" };
            box.style.width = 1780;
            box.style.paddingTop = 26; box.style.paddingBottom = 22;
            box.style.paddingLeft = box.style.paddingRight = 34;
            box.style.backgroundColor = Page.Box;
            Page.Frame(box, Page.Rule);
            root.Add(box);

            var head = new VisualElement { name = "controls-head", pickingMode = PickingMode.Ignore };
            head.style.flexDirection = FlexDirection.Row;
            head.style.justifyContent = Justify.SpaceBetween;
            head.style.alignItems = Align.FlexEnd;
            head.style.marginBottom = 14;
            box.Add(head);
            Text(head, "controls-title", "CONTROLS", 30, Page.Ink, true, 5);
            var legend = new VisualElement { pickingMode = PickingMode.Ignore };
            legend.style.flexDirection = FlexDirection.Row;
            legend.style.marginBottom = 4;
            head.Add(legend);
            Text(legend, "controls-legend-keys", "KEYBOARD AND MOUSE", 14, Page.Accent, true, 1.5f).style.marginRight = 22;
            Text(legend, "controls-legend-pad", "GAMEPAD", 14, Pad, true, 1.5f).style.marginRight = 22;
            Text(legend, "controls-legend-what", "WHAT IT DOES", 14, Page.Ink, true, 1.5f);

            var columns = new VisualElement { name = "controls-columns", pickingMode = PickingMode.Ignore };
            columns.style.flexDirection = FlexDirection.Row;
            columns.style.alignItems = Align.FlexStart;
            box.Add(columns);
            var weights = new List<float>();
            drawn = KeyBindings.Version;
            foreach (var s in Table.Sections) weights.Add(2.2f + s.Rows.Count + Wraps(s) + (string.IsNullOrEmpty(s.Note) ? 0f : 1.4f));
            int[] starts = ControlsTable.Split(weights, Columns);
            for (int c = 0; c < starts.Length; c++)
            {
                var column = new VisualElement { name = "controls-column-" + c, pickingMode = PickingMode.Ignore };
                column.style.flexGrow = 1; column.style.flexShrink = 1; column.style.flexBasis = 0;
                if (c > 0) column.style.marginLeft = Gap;
                columns.Add(column);
                int end = c + 1 < starts.Length ? starts[c + 1] : Table.Sections.Count;
                for (int i = starts[c]; i < end; i++) Section(column, Table.Sections[i], i == starts[c]);
            }

            var foot = new VisualElement { pickingMode = PickingMode.Ignore };
            foot.style.flexDirection = FlexDirection.Row;
            foot.style.justifyContent = Justify.SpaceBetween;
            foot.style.marginTop = 12;
            foot.style.paddingTop = 10;
            foot.style.borderTopWidth = 1; foot.style.borderTopColor = Page.Rule;
            box.Add(foot);
            Bound(Text(foot, "controls-back", "", 15, Page.Caption), "{controls}, Esc or B: back");
            Bound(Text(foot, "controls-pad", "", 15, Page.Caption), "On a gamepad: {pad:pause}, Controls, then Y");

            root.style.display = DisplayStyle.None;
            root.RegisterCallback<GeometryChangedEvent>(_ => FitToPanel());
            box.RegisterCallback<GeometryChangedEvent>(_ => FitToPanel());
        }

        /// <summary>Rough extra lines a section's rows take where the text is longer than its column (for the split only).</summary>
        static float Wraps(ControlsTable.Section s)
        {
            float extra = 0f;
            foreach (var r in s.Rows) extra += Mathf.Max(0, Mathf.Ceil(r.WhatText.Length / 30f) - 1, Mathf.Ceil(r.KeysText.Length / 19f) - 1);
            return extra;
        }

        void Section(VisualElement column, ControlsTable.Section s, bool first)
        {
            var title = Text(column, "controls-" + s.Id, s.Title.ToUpperInvariant(), 15, Page.Accent, true, 2);
            title.style.marginTop = first ? 0 : 14;
            title.style.marginBottom = 5;
            title.style.paddingBottom = 4;
            title.style.borderBottomWidth = 1; title.style.borderBottomColor = Page.Rule;
            for (int i = 0; i < s.Rows.Count; i++)
            {
                var r = s.Rows[i];
                var row = new VisualElement { name = $"controls-{s.Id}-{i}", pickingMode = PickingMode.Ignore };
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.FlexStart;
                row.style.paddingTop = row.style.paddingBottom = 2.5f;
                column.Add(row);
                var keys = Bound(Text(row, row.name + "-keys", "", 16, Page.Ink, true), r.Keys);
                keys.style.width = KeysWidth; keys.style.flexShrink = 0; keys.style.whiteSpace = WhiteSpace.Normal; keys.style.paddingRight = 8;
                var pad = Bound(Text(row, row.name + "-pad", "", 15, Pad, true), r.Pad, true);
                pad.style.width = PadWidth; pad.style.flexShrink = 0; pad.style.whiteSpace = WhiteSpace.Normal; pad.style.paddingRight = 8;
                var what = Bound(Text(row, row.name + "-what", "", 15, Page.Caption), r.What);
                what.style.flexGrow = 1; what.style.flexShrink = 1; what.style.whiteSpace = WhiteSpace.Normal;
            }
            if (!string.IsNullOrEmpty(s.Note))
            {
                var note = Bound(Text(column, "controls-" + s.Id + "-note", "", 14, Page.Caption), s.Note);
                note.style.whiteSpace = WhiteSpace.Normal;
                note.style.marginTop = 4;
                note.style.unityFontStyleAndWeight = FontStyle.Italic;
            }
        }

        /// <summary>Draws <paramref name="label"/> from <paramref name="template"/> now and on every new binding.</summary>
        Label Bound(Label label, string template, bool pad = false)
        {
            bound.Add((label, template ?? "", pad));
            Draw(label, template ?? "", pad);
            return label;
        }

        /// <summary>A pad cell with nothing to press ("" or an unbound action) shows a dim dash.</summary>
        static void Draw(Label label, string template, bool pad)
        {
            string text = KeyBindings.Text(template);
            if (!pad) { label.text = text; return; }
            bool none = text.Length == 0 || text == KeyBindings.Unbound;
            label.text = none ? KeyBindings.Unbound : text;
            label.style.color = none ? Page.Rule : Pad;
            label.style.unityFontStyleAndWeight = none ? FontStyle.Normal : FontStyle.Bold;
        }

        /// <summary>The bindings' text again when they changed since it was drawn (a rebind on the pause menu's Controls page).</summary>
        public void Redraw()
        {
            if (drawn == KeyBindings.Version) return;
            drawn = KeyBindings.Version;
            foreach (var (label, template, pad) in bound) Draw(label, template, pad);
        }

        /// <summary>Shrinks the sheet to the panel where the panel is shorter than the sheet (a wide screen's panel is under 1080 high).</summary>
        void FitToPanel()
        {
            float h = root.layout.height, w = root.layout.width, bh = box.layout.height, bw = box.layout.width;
            if (float.IsNaN(h) || float.IsNaN(bh) || h <= 0f || bh <= 0f) return;
            float fit = Mathf.Min(1f, (h - 24f) / bh, (w - 24f) / bw);
            if (Mathf.Abs(fit - Fit) < 0.002f) return;
            Fit = fit;
            box.style.scale = new Scale(new Vector3(fit, fit, 1f));
        }

        bool Busy => session == null || !session.Ready || session.Held
            || session.Menu != null && (session.Menu.Open || session.Menu.ClosedFrame == Time.frameCount)
            || session.Map != null && (session.Map.Open || session.Map.ClosedFrame == Time.frameCount)
            || session.Shops != null && session.Shops.Busy
            || session.Garages != null && session.Garages.Busy
            || session.Dealer != null && session.Dealer.Busy
            || session.Saves != null && session.Saves.Loading
            || session.Downed != null && session.Downed.Down;

        /// <summary>Opens the sheet: over the game (<paramref name="fromMenu"/> false: the game pauses, as for the map) or over the menu.</summary>
        public bool Show(bool fromMenu)
        {
            if (Open) return false;
            if (!fromMenu && Busy) return false;
            Open = true;
            FromMenu = fromMenu;
            shownFrame = Time.frameCount;
            Redraw();
            if (!fromMenu)
            {
                session.Hold(true);
                Time.timeScale = 0f;
                AudioListener.pause = true;
            }
            root.style.display = DisplayStyle.Flex;
            if (session != null && session.Tips != null) session.Tips.Done(SessionTips.ControlsTip);
            return true;
        }

        public void Hide()
        {
            if (!Open) return;
            Open = false;
            ClosedFrame = Time.frameCount;
            if (!FromMenu && session != null)
            {
                session.Hold(false);
                Time.timeScale = 1f;
                AudioListener.pause = false;
            }
            FromMenu = false;
            root.style.display = DisplayStyle.None;
        }

        static bool Hit(UnityEngine.InputSystem.Controls.ButtonControl b) => b != null && b.wasPressedThisFrame;

        /// <summary>The page's frame while the pause menu shows it: true when F1, Esc, Backspace or B went back to the menu.</summary>
        public bool Tick()
        {
            if (!Open || shownFrame == Time.frameCount) return false; // the Enter that opened it
            Redraw();
            if (MenuKeys.Read().Back || KeyBindings.Pressed(Act.Controls)) { Hide(); return true; }
            return false;
        }

        void Update()
        {
            if (FromMenu) return; // the menu drives it
            if (!Open)
            {
                if (KeyBindings.Pressed(Act.Controls)) Show(false);
                return;
            }
            if (shownFrame == Time.frameCount) return;
            Redraw();
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            // the pause binding (P, Esc, Start) shuts it too; Esc, Backspace and B stay the menus' own back keys
            if (KeyBindings.Pressed(Act.Controls) || KeyBindings.Pressed(Act.Pause) || Hit(kb?.escapeKey) || Hit(kb?.backspaceKey) || Hit(pad?.buttonEast) || Hit(pad?.startButton)) Hide();
        }

        void OnDestroy()
        {
            if (Open && !FromMenu) { Time.timeScale = 1f; AudioListener.pause = false; }
            if (settings != null) Destroy(settings);
        }
    }
}
