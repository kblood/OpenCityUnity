using System.Collections.Generic;
using GameSystems.Phone;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// The phone as drawn (lane phone, BACKLOG 71): a dark slab at the left edge between the district label and the top left, clear of the
    /// car in the middle, the mission text, the subtitles and the map. Its look is the game's own: one big rounded corner, an
    /// amber strip down the left side, the city's clock large with the district beside it, and plain rows with their value on the right.
    /// It has no pointer: the keys at its foot work it while the mouse goes on looking about. The same corner shows a one-line note
    /// for a moment when a message comes while the phone is away.
    /// </summary>
    public sealed class PhoneView : MonoBehaviour
    {
        /// <summary>Over the HUD (10), under the shops (80), the map (88) and the menu (90).</summary>
        public const int Order = 20;
        public const float Width = 330f, Height = 560f, Left = 36f, Bottom = 112f, SlideSeconds = 0.18f;

        static readonly Color Slab = new Color(13f / 255f, 20f / 255f, 23f / 255f, 0.97f), Glass = new Color(24f / 255f, 36f / 255f, 40f / 255f, 1f);
        static readonly Color Picked = new Color(240f / 255f, 199f / 255f, 126f / 255f, 0.18f), Bad = new Color32(0xef, 0x88, 0x7f, 255), Live = new Color32(0x8f, 0xd6, 0xb4, 255);

        sealed class Row
        {
            public VisualElement Box;
            public Label Label, Value, Note;
        }

        readonly List<Row> rows = new List<Row>();
        VisualElement slab, chip;
        ScrollView list;
        Label clock, district, title, text, empty, message, keys, pad, chipText;
        PanelSettings settings;
        float slide, chipSlide;
        bool up;
        string shownPage;
        int shownIndex = -1;

        public VisualElement Root { get; private set; }
        /// <summary>The phone, and the note beside it when it is away (tests measure them).</summary>
        public VisualElement Body => slab;
        public VisualElement ChipBox => chip;
        public PanelSettings Panel => settings;
        public bool Up => up;
        public string ChipShown => chip.style.display == DisplayStyle.Flex ? chipText.text : "";

        public static PhoneView Create(GameObject go)
        {
            var view = go.AddComponent<PhoneView>();
            view.Build();
            return view;
        }

        void Build()
        {
            UIDocument document;
            (document, settings) = Page.Panel(gameObject, Order);
            Root = document.rootVisualElement;
            Root.pickingMode = PickingMode.Ignore;

            slab = new VisualElement { name = "phone", pickingMode = PickingMode.Ignore };
            var s = slab.style;
            s.position = Position.Absolute;
            s.left = Left; s.bottom = Bottom; s.width = Width; s.height = Height;
            s.backgroundColor = Slab;
            s.paddingTop = 16; s.paddingBottom = 12; s.paddingLeft = 18; s.paddingRight = 12;
            s.borderTopRightRadius = 46; s.borderTopLeftRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = 10;
            Page.Frame(slab, Page.Rule);
            s.borderLeftWidth = 5;
            s.borderLeftColor = Page.Accent;
            s.display = DisplayStyle.None;
            Root.Add(slab);

            var head = new VisualElement { name = "phone-head", pickingMode = PickingMode.Ignore };
            head.style.flexDirection = FlexDirection.Row;
            head.style.alignItems = Align.FlexEnd;
            head.style.marginBottom = 10;
            head.style.flexShrink = 0;
            slab.Add(head);
            clock = Page.Text(head, "phone-clock", "12:00", 38, Page.Ink, true);
            district = Page.Text(head, "phone-district", "", 14, Page.Caption);
            district.style.marginLeft = 12;
            district.style.marginBottom = 7;
            district.style.flexShrink = 1;

            title = Page.Text(slab, "phone-title", "", 21, Page.Accent, true);
            title.style.flexShrink = 0;
            title.style.marginBottom = 6;
            text = Page.Text(slab, "phone-text", "", 16, Page.Ink);
            text.style.whiteSpace = WhiteSpace.Normal;
            text.style.flexShrink = 0;
            text.style.marginBottom = 10;
            text.style.marginRight = 6;

            list = new ScrollView(ScrollViewMode.Vertical) { name = "phone-rows", pickingMode = PickingMode.Ignore };
            list.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            list.style.flexGrow = 1;
            list.style.flexShrink = 1;
            slab.Add(list);
            empty = Page.Text(list.contentContainer, "phone-empty", "", 16, Page.Caption);

            message = Page.Text(slab, "phone-message", "", 16, Page.Accent, true);
            message.style.whiteSpace = WhiteSpace.Normal;
            message.style.flexShrink = 0;
            message.style.marginTop = 8;
            message.style.marginRight = 6;
            var foot = new VisualElement { name = "phone-foot", pickingMode = PickingMode.Ignore };
            foot.style.flexShrink = 0;
            foot.style.marginTop = 8;
            foot.style.paddingTop = 8;
            foot.style.borderTopWidth = 1;
            foot.style.borderTopColor = Page.Rule;
            slab.Add(foot);
            keys = Page.Text(foot, "phone-keys", "", 13, Page.Caption);
            keys.style.whiteSpace = WhiteSpace.Normal;
            pad = Page.Text(foot, "phone-pad", "", 13, Page.Caption);
            pad.style.whiteSpace = WhiteSpace.Normal;
            pad.style.marginTop = 3;

            chip = new VisualElement { name = "phone-chip", pickingMode = PickingMode.Ignore };
            chip.style.position = Position.Absolute;
            chip.style.left = Left; chip.style.bottom = Bottom;
            chip.style.maxWidth = Width;
            chip.style.backgroundColor = Slab;
            chip.style.paddingTop = chip.style.paddingBottom = 10;
            chip.style.paddingLeft = 14; chip.style.paddingRight = 18;
            chip.style.borderTopRightRadius = 18; chip.style.borderTopLeftRadius = chip.style.borderBottomLeftRadius = chip.style.borderBottomRightRadius = 6;
            Page.Frame(chip, Page.Rule);
            chip.style.borderLeftWidth = 5;
            chip.style.borderLeftColor = Page.Accent;
            chip.style.display = DisplayStyle.None;
            chipText = Page.Text(chip, "phone-chip-text", "", 16, Page.Ink, true);
            chipText.style.whiteSpace = WhiteSpace.Normal;
            Root.Add(chip);
        }

        Row Add()
        {
            var r = new Row { Box = new VisualElement { name = "phone-row", pickingMode = PickingMode.Ignore } };
            var b = r.Box.style;
            b.paddingTop = b.paddingBottom = 9; b.paddingLeft = 11; b.paddingRight = 11;
            b.marginBottom = 5;
            b.backgroundColor = Glass;
            b.borderTopRightRadius = 12; b.borderTopLeftRadius = b.borderBottomLeftRadius = b.borderBottomRightRadius = 4;
            b.flexShrink = 0;
            Page.Frame(r.Box, Color.clear);
            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.flexDirection = FlexDirection.Row;
            line.style.justifyContent = Justify.SpaceBetween;
            r.Box.Add(line);
            r.Label = Page.Text(line, "phone-row-label", "", 18, Page.Ink, true);
            r.Label.style.flexShrink = 1;
            r.Label.style.whiteSpace = WhiteSpace.Normal;
            r.Value = Page.Text(line, "phone-row-value", "", 16, Page.Accent, true);
            r.Value.style.marginLeft = 8;
            r.Value.style.flexShrink = 0;
            r.Note = Page.Text(r.Box, "phone-row-note", "", 14, Page.Caption);
            r.Note.style.whiteSpace = WhiteSpace.Normal;
            r.Note.style.marginTop = 2;
            list.Add(r.Box);
            rows.Add(r);
            return r;
        }

        static void Say(Label l, string value)
        {
            bool any = !string.IsNullOrEmpty(value);
            l.style.display = any ? DisplayStyle.Flex : DisplayStyle.None;
            if (any && l.text != value) l.text = value;
        }

        public void Draw(PhoneMenu menu, string time, string where, string keyHint, string padHint, string key)
        {
            clock.text = time;
            district.text = where;
            var page = menu.Page;
            title.text = page.Title;
            Say(text, page.Text);
            Say(empty, page.Rows.Count == 0 ? page.Empty : null);
            while (rows.Count < page.Rows.Count) Add();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                bool on = i < page.Rows.Count;
                r.Box.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                if (!on) continue;
                var row = page.Rows[i];
                bool picked = i == menu.Index;
                bool off = row.Why != null;
                r.Label.text = row.Label;
                r.Label.style.color = off ? Page.Caption : row.Tone == "bad" ? Bad : Page.Ink;
                Say(r.Value, row.Value);
                Say(r.Note, off ? row.Why : row.Note);
                r.Note.style.color = off || row.Tone == "bad" ? Bad : row.Tone == "live" ? Live : Page.Caption;
                r.Box.style.backgroundColor = picked ? Picked : Glass;
                Page.Frame(r.Box, picked ? Page.Accent : Color.clear);
            }
            bool asked = menu.Question != null;
            Say(message, asked ? menu.Question : menu.Message);
            message.style.color = asked || !menu.MessageBad ? Page.Accent : Bad;
            keys.text = asked ? keyHint.Replace(": open", ": yes").Replace(": back", ": no") : keyHint + "   " + key + ": close";
            pad.text = asked ? padHint.Replace("open", "yes").Replace("back", "no") : padHint;
            if (shownPage != menu.PageId || shownIndex != menu.Index)
            {
                shownPage = menu.PageId;
                shownIndex = menu.Index;
                if (menu.Index < page.Rows.Count)
                {
                    var target = rows[menu.Index].Box;
                    // once the rows have their sizes
                    list.schedule.Execute(() => { if (target.resolvedStyle.display != DisplayStyle.None) list.ScrollTo(target); });
                }
            }
        }

        public void Show(bool on)
        {
            if (on == up) return;
            up = on;
            if (on) { slide = 0f; shownPage = null; chip.style.display = DisplayStyle.None; }
            Place();
        }

        /// <summary>What the note says; null takes it away.</summary>
        public void Chip(string says)
        {
            chipText.text = says ?? "";
            if (says == null) chipSlide = 0f;
        }

        /// <summary>One frame of the slide in and out (it runs on unscaled time).</summary>
        public void Step(float dt, bool chipOn)
        {
            slide = Mathf.MoveTowards(slide, up ? 1f : 0f, dt / SlideSeconds);
            chipSlide = Mathf.MoveTowards(chipSlide, chipOn && !up && chipText.text.Length > 0 ? 1f : 0f, dt / SlideSeconds);
            if (dt <= 0f && !up) { slide = 0f; chipSlide = 0f; } // a page is over it
            Place();
        }

        void Place()
        {
            slab.style.display = up || slide > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            float e = 1f - (1f - slide) * (1f - slide);
            slab.style.translate = new Translate(0, (1f - e) * 60f);
            slab.style.opacity = e;
            chip.style.display = !up && chipSlide > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            chip.style.opacity = chipSlide;
        }

        void OnDestroy()
        {
            if (settings != null) Destroy(settings);
        }
    }
}
