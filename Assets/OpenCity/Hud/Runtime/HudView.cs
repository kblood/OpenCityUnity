using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;
using UnityEngine.UIElements;

namespace OpenCity.Hud
{
    /// <summary>
    /// The HUD as a UI Toolkit tree, in the browser build's style (OpenCity src/game/style.css and navigation/style.css): the panel
    /// colour rgb(20 30 33 / 90%), the 1 px rule rgb(230 235 220 / 22%), the accent #f0c77e, uppercase letter-spaced captions over
    /// monospace values. Top right: the FPS, Quality and Position strip. Bottom left: the speedometer (km/h and gear), only while
    /// driving. Bottom centre, 24% up: the mission box (prompt, or objective with seconds left, and the contact's line). Top, 16%
    /// down: the result banner. Bottom right: the round minimap with the district label over it. All positions are in reference
    /// pixels of a 1920x1080 panel (the PanelSettings scale mode keeps the proportions at any resolution).
    /// </summary>
    public sealed class HudView
    {
        public const float Inset = 36f;
        static readonly Color Panel = new Color(20f / 255f, 30f / 255f, 33f / 255f, 0.9f);
        static readonly Color Rule = new Color(230f / 255f, 235f / 255f, 220f / 255f, 0.22f);
        static readonly Color Accent = (Color)new Color32(0xf0, 0xc7, 0x7e, 255);
        static readonly Color Caption = (Color)new Color32(0xbd, 0xc9, 0xc5, 255);
        static readonly Color Ink = (Color)new Color32(0xf7, 0xf5, 0xef, 255);

        public readonly VisualElement Root;
        public readonly Minimap Minimap = new Minimap();
        readonly Label fps, quality, position, speed, gear, mission, report, district, vehicle;
        readonly VisualElement telemetry, drive, missionBox, reportBox, vehicleBox;
        readonly List<(string name, VisualElement element)> rects = new List<(string, VisualElement)>();
        readonly List<(string name, TextElement element)> texts = new List<(string, TextElement)>();
        /// <summary>The HUD's own dynamic SDF font asset of the theme's font, one per font (shared by every HUD), see <see cref="Prewarm"/>.</summary>
        static readonly Dictionary<Font, FontAsset> OwnFonts = new Dictionary<Font, FontAsset>();
        /// <summary>Printable ASCII and the HUD's punctuation: warmed with their kerning when the HUD takes its font.</summary>
        const string Charset = " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~·–—°";
        FontAsset font;

        public HudView(VisualElement root)
        {
            Root = root;
            root.name = "oc-hud";
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute;
            root.style.left = 0; root.style.top = 0; root.style.right = 0; root.style.bottom = 0;

            // Top right: FPS, Quality, Position.
            telemetry = Strip("telemetry");
            telemetry.style.top = Inset; telemetry.style.right = Inset;
            fps = Cell(telemetry, "telemetry-fps", "FPS", 62f, out _);
            quality = Cell(telemetry, "telemetry-quality", "Quality", 62f, out _);
            quality.style.color = Accent;
            position = Cell(telemetry, "telemetry-position", "Position", 134f, out _);
            root.Add(telemetry);

            // Bottom left: the speedometer, only while driving.
            drive = Strip("drive-hud");
            drive.style.left = Inset; drive.style.bottom = Inset;
            speed = Cell(drive, "drive-speed", "km/h", 62f, out _);
            speed.style.color = Accent; speed.style.fontSize = 18.4f;
            gear = Cell(drive, "drive-gear", "Gear", 62f, out _);
            root.Add(drive);

            // Bottom centre: the mission box.
            var lower = new VisualElement { name = "mission-hud-row", pickingMode = PickingMode.Ignore };
            lower.style.position = Position.Absolute;
            lower.style.left = 0; lower.style.right = 0; lower.style.bottom = Length.Percent(24);
            lower.style.alignItems = Align.Center;
            missionBox = Banner("mission-hud", 10.4f, 16f, out mission);
            lower.Add(missionBox);
            root.Add(lower);

            // Under it: the car line (door prompt or the car's message).
            var car = new VisualElement { name = "vehicle-prompt-row", pickingMode = PickingMode.Ignore };
            car.style.position = Position.Absolute;
            car.style.left = 0; car.style.right = 0; car.style.bottom = Length.Percent(14);
            car.style.alignItems = Align.Center;
            vehicleBox = Banner("vehicle-prompt", 6f, 12f, out vehicle);
            car.Add(vehicleBox);
            root.Add(car);

            // Top, 16% down: the result banner.
            var upper = new VisualElement { name = "mission-report-row", pickingMode = PickingMode.Ignore };
            upper.style.position = Position.Absolute;
            upper.style.left = 0; upper.style.right = 0; upper.style.top = Length.Percent(16);
            upper.style.alignItems = Align.Center;
            reportBox = Banner("mission-report", 12.8f, 22.4f, out report);
            report.style.fontSize = 28.8f;
            upper.Add(reportBox);
            root.Add(upper);

            // Bottom right: the district label over the minimap.
            district = new Label { name = "district-label", pickingMode = PickingMode.Ignore };
            district.style.position = Position.Absolute;
            district.style.right = Inset; district.style.bottom = Inset + Minimap.Diameter + 10f;
            district.style.paddingTop = district.style.paddingBottom = 4; district.style.paddingLeft = district.style.paddingRight = 8;
            district.style.borderTopLeftRadius = district.style.borderTopRightRadius = district.style.borderBottomLeftRadius = district.style.borderBottomRightRadius = 3;
            district.style.backgroundColor = (Color)new Color32(0x17, 0x23, 0x28, 0xec);
            district.style.color = (Color)new Color32(0xe7, 0xee, 0xe8, 255);
            district.style.fontSize = 12; district.style.unityFontStyleAndWeight = FontStyle.Bold;
            Zero(district);
            root.Add(district);
            Minimap.style.position = Position.Absolute;
            Minimap.style.right = Inset; Minimap.style.bottom = Inset;
            root.Add(Minimap);

            foreach (var e in telemetry.Children()) rects.Add((e.name, e));
            foreach (var e in drive.Children()) rects.Add((e.name, e));
            rects.Add(("mission-hud", missionBox));
            rects.Add(("mission-report", reportBox));
            rects.Add(("vehicle-prompt", vehicleBox));
            rects.Add(("district-label", district));
            rects.Add(("minimap", Minimap));
            foreach (var e in telemetry.Children()) texts.Add((e.name + " caption", (TextElement)e[0]));
            foreach (var e in telemetry.Children()) texts.Add((e.name, (TextElement)e[1]));
            foreach (var e in drive.Children()) texts.Add((e.name + " caption", (TextElement)e[0]));
            foreach (var e in drive.Children()) texts.Add((e.name, (TextElement)e[1]));
            texts.Add(("mission-hud", mission));
            texts.Add(("mission-report", report));
            texts.Add(("vehicle-prompt", vehicle));
            texts.Add(("district-label", district));
            Apply(new HudModel());
            root.RegisterCallback<GeometryChangedEvent>(TakeFont);
        }

        /// <summary>The font asset the HUD's text is measured and drawn with, once the theme's style is resolved (null before).</summary>
        public FontAsset Font => font;

        /// <summary>
        /// After the first layout (the theme's font is resolved): the HUD draws with a font asset it holds, so it can load glyphs and
        /// kerning before a text is measured (<see cref="Prewarm"/>). A theme that gives a font asset is used as it is; a theme that
        /// gives a Font (the default runtime theme) gets the same asset UI Toolkit would make of it (sampling 90, padding 9, 1024 atlas,
        /// multi-atlas), made public here. Every text is warmed before the switch re-measures it.
        /// </summary>
        void TakeFont(GeometryChangedEvent _)
        {
            if (font != null) return;
            var rs = Root.resolvedStyle;
            var asset = rs.unityFontDefinition.fontAsset;
            if (asset == null)
            {
                var source = rs.unityFontDefinition.font != null ? rs.unityFontDefinition.font : rs.unityFont;
                if (source == null) return;
                if (!OwnFonts.TryGetValue(source, out asset) || asset == null)
                {
                    asset = FontAsset.CreateFontAsset(source, 90, 9, GlyphRenderMode.DEFAULT, 1024, 1024);
                    if (asset == null) return;
                    asset.isMultiAtlasTexturesEnabled = true;
                    asset.hideFlags = HideFlags.DontSave;
                    OwnFonts[source] = asset;
                }
            }
            font = asset;
            Root.UnregisterCallback<GeometryChangedEvent>(TakeFont);
            Prewarm(Charset);
            foreach (var (_, el) in texts) Prewarm(el.text);
            var definition = FontDefinition.FromSDFFont(asset);
            Root.style.unityFontDefinition = definition;
            foreach (var (_, el) in texts) el.style.unityFontDefinition = definition;
        }

        /// <summary>Every text element of the HUD (the district label is its own box, every other one sits in its parent box); HudLayoutTests measures each against its rect.</summary>
        public IReadOnlyList<(string name, TextElement element)> TextElements => texts;

        /// <summary>
        /// Text against its box, not only box against box (HudLayoutTests and the mission smoke): for every shown text element the text must fit its box (the widest line,
        /// measured unwrapped, is inside the element's content rect unless the box is at its max width and the text is meant to wrap),
        /// the wrapped height at the element's width must not exceed the element's height (a wrapped last word drawn below its box),
        /// and the element lies inside its parent box.
        /// </summary>
        public List<string> TextOverflows()
        {
            var failures = new List<string>();
            foreach (var (name, el) in texts)
            {
                bool hidden = false;
                for (var a = (VisualElement)el; a != null && a != Root.parent; a = a.parent) if (a.resolvedStyle.display == DisplayStyle.None) { hidden = true; break; }
                if (hidden) continue;
                if (string.IsNullOrEmpty(el.text)) continue;
                var box = name == "district-label" ? el : el.parent;
                var rb = box.worldBound; var re = el.worldBound;
                if (re.xMin < rb.xMin - 0.5f || re.xMax > rb.xMax + 0.5f || re.yMin < rb.yMin - 0.5f || re.yMax > rb.yMax + 0.5f)
                    failures.Add($"{name}: text element {re} leaves its box {rb}");
                var content = el.contentRect;
                var natural = el.MeasureTextSize(el.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                var wrapped = el.MeasureTextSize(el.text, content.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined);
                // Wrapping is expected for text with line breaks, or a line longer than the box's max width allows after its padding and border.
                var rs = box.resolvedStyle; var es = el.resolvedStyle;
                float room = rs.maxWidth.value > 0 ? rs.maxWidth.value - rs.paddingLeft - rs.paddingRight - rs.borderLeftWidth - rs.borderRightWidth - es.paddingLeft - es.paddingRight : float.PositiveInfinity;
                bool mayWrap = es.whiteSpace == WhiteSpace.Normal && (el.text.Contains("\n") || natural.x > room + 0.5f);
                if (!mayWrap && natural.x > content.width + 0.5f) failures.Add($"{name}: \"{el.text}\" is {natural.x:0.0} wide but its box has {content.width:0.0}");
                // An unwrapped element is one line by construction (its box needs the line's height); a wrapping one needs its wrapped height.
                bool unwrapped = el.resolvedStyle.whiteSpace == WhiteSpace.NoWrap;
                float need = unwrapped ? natural.y : wrapped.y;
                if (need > content.height + 0.5f) failures.Add($"{name}: \"{el.text}\" needs {need:0.0} high but its box has {content.height:0.0} (white-space {el.resolvedStyle.whiteSpace}, natural {natural.x:0.0}x{natural.y:0.0}, wrapped {wrapped.y:0.0}, content {content.width:0.0})");
                if (!mayWrap && !el.text.Contains("\n") && content.height > natural.y * 1.5f) failures.Add($"{name}: \"{el.text}\" is drawn on {content.height / natural.y:0.0} lines, one line is {natural.y:0.0} high");
            }
            return failures;
        }

        /// <summary>The elements that must never overlap one another, by name: every cell and box, not their containers.</summary>
        public IReadOnlyList<(string name, VisualElement element)> LayoutElements => rects;

        public void Apply(HudModel m)
        {
            SetText(fps, m.Fps.ToString());
            SetText(quality, m.Quality.ToUpperInvariant());
            SetText(position, m.Position);
            Show(drive, m.Driving);
            SetText(speed, m.SpeedKmh.ToString());
            SetText(gear, m.Gear);
            string text = m.MissionText ?? "";
            if (!string.IsNullOrEmpty(m.Dialogue)) text = text.Length > 0 ? text + "\n" + m.Dialogue : m.Dialogue;
            SetText(mission, text);
            FitLine(mission);
            Show(missionBox, text.Length > 0);
            SetText(vehicle, m.VehiclePrompt ?? "");
            FitLine(vehicle);
            Show(vehicleBox, !string.IsNullOrEmpty(m.VehiclePrompt));
            SetText(report, m.Report ?? "");
            FitLine(report);
            Show(reportBox, !string.IsNullOrEmpty(m.Report));
            reportBox.style.borderLeftColor = m.ReportFailed ? (Color)new Color32(0xef, 0x88, 0x7f, 255) : (Color)new Color32(0xef, 0xbc, 0x65, 255);
            SetText(district, m.District ?? "");
            Show(district, !string.IsNullOrEmpty(m.District));
            Minimap.Apply(m);
        }

        /// <summary>
        /// A single line of text is drawn unwrapped: Unity 6.3 wrapped such lines at some panel scales (the shrink-to-fit width was the
        /// measured width, a fraction short of the kerned line; see Prewarm), leaving the last word below the box. Text with line breaks wraps inside the max width.
        /// A line that turns out wider than the banner allows (checked after layout, since measuring a label before layout gives NaN) wraps again.
        /// </summary>
        static void FitLine(Label l)
        {
            if (l.userData is string done && done == l.text) return;
            l.userData = l.text;
            var wrap = string.IsNullOrEmpty(l.text) || l.text.IndexOf('\n') >= 0 ? WhiteSpace.Normal : WhiteSpace.NoWrap;
            if (l.style.whiteSpace != wrap) l.style.whiteSpace = wrap;
        }

        static void WrapIfTooWide(Label l, float maxContent)
        {
            if (l.resolvedStyle.whiteSpace == WhiteSpace.NoWrap && l.layout.width - 6f >= maxContent - 0.5f) l.style.whiteSpace = WhiteSpace.Normal;
        }

        void SetText(Label l, string s)
        {
            if (l.text == s) return;
            Prewarm(s);
            l.text = s;
        }

        /// <summary>
        /// Adds the text's glyphs, with their kerning, to the HUD's font atlas before the text is measured. Root cause of the U8 start
        /// prompt wrapping ("Courier" drawn below a one-line box): in Unity 6.3 TextCore, a measure that meets a glyph not yet in the
        /// dynamic atlas adds the glyph but only queues its font features (FontAsset.RegisterFontAssetForFontFeatureUpdate); the pair
        /// adjustments are loaded by the next text generation. So the first layout of a new text is measured without kerning, a
        /// fraction of a pixel narrower than the mesh then generated with kerning (291.81 against 292.02 px for the prompt at
        /// 2560x1440), the generated line overruns its pixel-snapped box, and a wrapping label breaks it (it is not measured again while
        /// its text is unchanged). Adding the characters with includeFontFeatures loads those pairs at once, so measure and mesh
        /// agree. HudTextMeasureTests guards it on a cold atlas.
        /// </summary>
        void Prewarm(string s)
        {
            if (font == null || string.IsNullOrEmpty(s) || font.atlasPopulationMode == UnityEngine.TextCore.Text.AtlasPopulationMode.Static) return;
            var known = font.characterLookupTable;
            foreach (char c in s)
                if (!char.IsControl(c) && !known.ContainsKey(c)) { font.TryAddCharacters(s, out _, includeFontFeatures: true); return; }
        }

        static void Show(VisualElement e, bool on)
        {
            var d = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != d) e.style.display = d;
        }

        static void Zero(VisualElement e)
        {
            e.style.marginTop = e.style.marginBottom = e.style.marginLeft = e.style.marginRight = 0;
        }

        static VisualElement Strip(string name)
        {
            var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.flexDirection = FlexDirection.Row;
            e.style.backgroundColor = Panel;
            e.style.borderTopWidth = e.style.borderRightWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = 1;
            e.style.borderTopColor = e.style.borderRightColor = e.style.borderBottomColor = e.style.borderLeftColor = Rule;
            return e;
        }

        /// <summary>One caption-over-value cell of a strip; returns the value label.</summary>
        static Label Cell(VisualElement strip, string name, string caption, float minWidth, out Label dt)
        {
            var cell = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            cell.style.minWidth = minWidth;
            cell.style.paddingTop = cell.style.paddingBottom = 8; cell.style.paddingLeft = cell.style.paddingRight = 12;
            if (strip.childCount > 0) { cell.style.borderLeftWidth = 1; cell.style.borderLeftColor = Rule; }
            dt = new Label(caption.ToUpperInvariant()) { pickingMode = PickingMode.Ignore };
            dt.style.fontSize = 10.5f; dt.style.letterSpacing = 1.26f; dt.style.color = Caption;
            dt.style.unityFontStyleAndWeight = FontStyle.Bold; Zero(dt); dt.style.paddingTop = dt.style.paddingBottom = dt.style.paddingLeft = dt.style.paddingRight = 0;
            var dd = new Label("") { pickingMode = PickingMode.Ignore };
            dd.style.fontSize = 13.8f; dd.style.color = Ink; dd.style.marginTop = 2;
            dd.style.unityFontStyleAndWeight = FontStyle.Bold; dd.style.marginBottom = dd.style.marginLeft = dd.style.marginRight = 0;
            dd.style.paddingTop = dd.style.paddingBottom = dd.style.paddingLeft = dd.style.paddingRight = 0;
            cell.Add(dt); cell.Add(dd);
            strip.Add(cell);
            return dd;
        }

        static VisualElement Banner(string name, float padV, float padH, out Label label)
        {
            var box = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            // The box grows to its text up to the browser's max-width (min(38rem, 75vw) = 608 px); the text wraps only beyond that.
            box.style.maxWidth = 608; box.style.flexShrink = 0; box.style.paddingTop = box.style.paddingBottom = padV; box.style.paddingLeft = box.style.paddingRight = padH;
            box.style.backgroundColor = (Color)new Color32(0x10, 0x19, 0x1d, 0xec);
            box.style.borderLeftWidth = 3; box.style.borderLeftColor = (Color)new Color32(0xef, 0xbc, 0x65, 255);
            label = new Label { pickingMode = PickingMode.Ignore };
            label.style.color = (Color)new Color32(0xff, 0xf0, 0xc8, 255);
            label.style.fontSize = 14; label.style.whiteSpace = WhiteSpace.Normal; label.style.unityTextAlign = TextAnchor.UpperCenter;
            // 3 px of slack either side: the shrink-to-fit width is the text's measured width, and the first measure of new glyphs
            // misses their kerning (Prewarm has the root cause), so the one-line prompt once wrapped "Courier" below the box.
            Zero(label); label.style.paddingTop = label.style.paddingBottom = 0; label.style.paddingLeft = label.style.paddingRight = 3;
            label.style.flexShrink = 0;
            label.style.alignSelf = Align.FlexStart; // its width is its text (not the box), so an unwrapped line too long for the banner is clamped to the full box width, which WrapIfTooWide reads
            // A one-line label that lays out wider than the banner allows wraps again (WrapIfTooWide).
            float maxContent = 608f - 2 * padH - 3f - 6f;
            var fitted = label;
            fitted.RegisterCallback<GeometryChangedEvent>(_ => WrapIfTooWide(fitted, maxContent));
            box.Add(label);
            return box;
        }
    }
}
