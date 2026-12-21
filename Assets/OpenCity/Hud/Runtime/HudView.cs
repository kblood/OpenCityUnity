using System;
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
    /// monospace values. Top right: the FPS, Quality and Position strip, under it the cash (the browser's wallet-cash: 22 px bold
    /// white with a shadow, a "+$115" popup beside it) and the health and armour bars. Bottom left: the speedometer (km/h and gear),
    /// only while driving, with the car's health, engine and four tyres in a car. Bottom centre, 24% up: the mission box (prompt, or objective with seconds left, and the contact's line). Top, 16%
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
        static readonly Color Good = (Color)new Color32(0x8d, 0xf8, 0xae, 255), Bad = (Color)new Color32(0xef, 0x88, 0x7f, 255);
        static readonly Color HealthFill = (Color)new Color32(0x79, 0xc9, 0x7f, 255), ArmourFill = (Color)new Color32(0x6f, 0xa8, 0xdc, 255);
        static readonly Color Track = new Color(1f, 1f, 1f, 0.08f);
        /// <summary>The tyre squares by state: intact, punctured, flat or on the rim, gone.</summary>
        static readonly Color[] TyreColours = { (Color)new Color32(0x9f, 0xd8, 0xa4, 255), Accent, Bad, new Color(1f, 1f, 1f, 0.06f) };
        public const float BarWidth = 150f;

        public readonly VisualElement Root;
        public readonly Minimap Minimap = new Minimap();
        /// <summary>The wanted stars under the vitals (hidden while nobody is after the player).</summary>
        public readonly WantedStars Wanted = new WantedStars();
        readonly Label fps, quality, position, speed, gear, mission, report, district, vehicle;
        readonly Label cash, cashDelta, healthValue, armourValue, carHealth, engine;
        readonly VisualElement telemetry, drive, missionBox, reportBox, vehicleBox;
        readonly VisualElement topRight, walletRow, vitals, healthRow, armourRow, healthFill, armourFill, carCell, engineCell, tyreCell;
        readonly VisualElement[] tyres = new VisualElement[4];
        /// <summary>The witness call under the stars: caption, bar and seconds left (lane witness-stop).</summary>
        readonly VisualElement callBox, callFill;
        /// <summary>Lane police-perception: the police's recognition under the stars, and the short line about the description.</summary>
        public readonly DetectionEye Eye = new DetectionEye();
        readonly VisualElement toastBox;
        readonly Label toast;
        /// <summary>BACKLOG 65: the first-run tip under the car line: heading, text and the hide hint.</summary>
        readonly VisualElement tipBox;
        readonly Label tipTitle, tip, tipHint;
        readonly Label callCaption, callValue;
        static readonly Color CallRed = (Color)new Color32(0xff, 0x5a, 0x4f, 255);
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

            // Top right, one column: FPS, Quality, Position; the cash; health and armour; the wanted stars.
            topRight = new VisualElement { name = "top-right", pickingMode = PickingMode.Ignore };
            topRight.style.position = Position.Absolute;
            topRight.style.top = Inset; topRight.style.right = Inset;
            topRight.style.alignItems = Align.FlexEnd;
            root.Add(topRight);
            telemetry = Strip("telemetry");
            telemetry.style.position = Position.Relative;
            fps = Cell(telemetry, "telemetry-fps", "FPS", 62f, out _);
            quality = Cell(telemetry, "telemetry-quality", "Quality", 62f, out _);
            quality.style.color = Accent;
            position = Cell(telemetry, "telemetry-position", "Position", 134f, out _);
            topRight.Add(telemetry);

            walletRow = new VisualElement { name = "wallet-row", pickingMode = PickingMode.Ignore };
            walletRow.style.flexDirection = FlexDirection.Row; walletRow.style.alignItems = Align.Center;
            walletRow.style.marginTop = 12;
            cashDelta = Shadowed("wallet-delta", 16f);
            cashDelta.style.marginRight = 12;
            cash = Shadowed("wallet-cash", 22f);
            cash.style.color = Color.white;
            walletRow.Add(cashDelta); walletRow.Add(cash);
            topRight.Add(walletRow);

            vitals = Strip("vitals");
            vitals.style.position = Position.Relative;
            vitals.style.flexDirection = FlexDirection.Column;
            vitals.style.marginTop = 8;
            vitals.style.paddingTop = vitals.style.paddingBottom = 7; vitals.style.paddingLeft = vitals.style.paddingRight = 12;
            healthRow = Bar(vitals, "vitals-health", "Health", HealthFill, out healthFill, out healthValue);
            armourRow = Bar(vitals, "vitals-armour", "Armour", ArmourFill, out armourFill, out armourValue);
            armourRow.style.marginTop = 5;
            topRight.Add(vitals);
            Wanted.style.marginTop = 8;
            topRight.Add(Wanted);
            callBox = CallStrip(out callCaption, out callFill, out callValue);
            topRight.Add(callBox);
            Eye.style.marginTop = 6;
            Eye.style.display = DisplayStyle.None;
            topRight.Add(Eye);
            toastBox = Strip("wanted-toast");
            toastBox.style.position = Position.Relative;
            toastBox.style.marginTop = 6;
            toastBox.style.paddingTop = toastBox.style.paddingBottom = 5; toastBox.style.paddingLeft = toastBox.style.paddingRight = 10;
            toast = new Label("") { name = "wanted-toast-text", pickingMode = PickingMode.Ignore };
            toast.style.fontSize = 12f; toast.style.color = Ink; toast.style.unityFontStyleAndWeight = FontStyle.Bold;
            toast.style.whiteSpace = WhiteSpace.NoWrap;
            Zero(toast); toast.style.paddingTop = toast.style.paddingBottom = toast.style.paddingLeft = toast.style.paddingRight = 0;
            toastBox.Add(toast);
            toastBox.style.display = DisplayStyle.None;
            topRight.Add(toastBox);

            // Bottom left: the speedometer, only while driving; in a car its health, engine and tyres.
            drive = Strip("drive-hud");
            drive.style.left = Inset; drive.style.bottom = Inset;
            speed = Cell(drive, "drive-speed", "km/h", 62f, out _);
            speed.style.color = Accent; speed.style.fontSize = 18.4f;
            gear = Cell(drive, "drive-gear", "Gear", 62f, out _);
            carHealth = Cell(drive, "drive-car", "Car", 62f, out _);
            carCell = carHealth.parent;
            engine = Cell(drive, "drive-engine", "Engine", 76f, out _);
            engineCell = engine.parent;
            tyreCell = TyreCell(drive, "drive-tyres", "Tyres", tyres);
            root.Add(drive);

            // Bottom centre: the mission box.
            lower = new VisualElement { name = "mission-hud-row", pickingMode = PickingMode.Ignore };
            lower.style.position = Position.Absolute;
            lower.style.left = 0; lower.style.right = 0; lower.style.bottom = Length.Percent(MissionBottom);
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

            // Under the car line, 4% up: a first-run tip (BACKLOG 65), the prompts above it stay where they are.
            tipRow = new VisualElement { name = "tip-row", pickingMode = PickingMode.Ignore };
            tipRow.style.position = Position.Absolute;
            tipRow.style.left = 0; tipRow.style.right = 0; tipRow.style.bottom = Length.Percent(TipEdge);
            tipRow.style.alignItems = Align.Center;
            tipBox = TipBox(out tipTitle, out tip, out tipHint);
            tipRow.Add(tipBox);
            root.Add(tipRow);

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
            rects.Add(("wallet-delta", cashDelta));
            rects.Add(("wallet-cash", cash));
            rects.Add(("vitals-health", healthRow));
            rects.Add(("vitals-armour", armourRow));
            rects.Add(("wanted-stars", Wanted));
            rects.Add(("wanted-call", callBox));
            rects.Add(("wanted-eye", Eye));
            rects.Add(("wanted-toast", toastBox));
            foreach (var e in drive.Children()) rects.Add((e.name, e));
            rects.Add(("mission-hud", missionBox));
            rects.Add(("mission-report", reportBox));
            rects.Add(("vehicle-prompt", vehicleBox));
            rects.Add(("tip", tipBox));
            rects.Add(("district-label", district));
            rects.Add(("minimap", Minimap));
            foreach (var e in telemetry.Children()) texts.Add((e.name + " caption", (TextElement)e[0]));
            foreach (var e in telemetry.Children()) texts.Add((e.name, (TextElement)e[1]));
            texts.Add(("wallet-delta", cashDelta));
            texts.Add(("wallet-cash", cash));
            texts.Add(("wanted-call caption", callCaption));
            texts.Add(("wanted-call", callValue));
            texts.Add(("wanted-toast", toast));
            foreach (var row in new[] { healthRow, armourRow }) { texts.Add((row.name + " caption", (TextElement)row[0])); texts.Add((row.name, (TextElement)row[2])); }
            foreach (var e in drive.Children()) texts.Add((e.name + " caption", (TextElement)e[0]));
            foreach (var e in drive.Children()) if (e[1] is TextElement value) texts.Add((e.name, value));
            texts.Add(("mission-hud", mission));
            texts.Add(("mission-report", report));
            texts.Add(("vehicle-prompt", vehicle));
            texts.Add(("tip title", tipTitle));
            texts.Add(("tip", tip));
            texts.Add(("tip hint", tipHint));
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

        /// <summary>Where the mission box stands (percent up from the bottom): on foot, and while driving, under the chase camera's car,
        /// which the box used to cover (lane perf-dealer). The first-run tip has that place without a mission; with one it goes to
        /// the top while driving.</summary>
        const float MissionBottom = 24f, MissionBottomDriving = 3f, TipEdge = 4f;
        VisualElement lower, tipRow;
        int placed = -1;

        void Place(bool driving, bool mission)
        {
            int place = !driving ? 0 : mission ? 2 : 1;
            if (place == placed) return;
            placed = place;
            lower.style.bottom = Length.Percent(driving ? MissionBottomDriving : MissionBottom);
            tipRow.style.bottom = place == 2 ? new StyleLength(StyleKeyword.Auto) : Length.Percent(TipEdge);
            tipRow.style.top = place == 2 ? Length.Percent(TipEdge) : new StyleLength(StyleKeyword.Auto);
        }

        public void Apply(HudModel m)
        {
            SetText(fps, m.Fps.ToString());
            SetText(quality, m.Quality.ToUpperInvariant());
            SetText(position, m.Position);
            Show(drive, m.Driving);
            SetText(speed, m.SpeedKmh.ToString());
            SetText(gear, m.Gear);
            ApplyVitals(m);
            Show(Wanted, Wanted.Apply(m.WantedStars, m.WantedPending, m.WantedReporting, m.WantedCooling, Time.unscaledTime, m.WantedSearching));
            ApplyCall(m);
            Show(Eye, Eye.Apply(m.Detection, m.DetectionIdentified) && m.WantedStars > 0);
            bool toastOn = !string.IsNullOrEmpty(m.WantedToast) && m.WantedToastAlpha > 0.01f;
            Show(toastBox, toastOn);
            if (toastOn) { SetText(toast, m.WantedToast); toastBox.style.opacity = Mathf.Clamp01(m.WantedToastAlpha); }
            ApplyCar(m);
            string text = m.MissionText ?? "";
            if (!string.IsNullOrEmpty(m.Dialogue)) text = text.Length > 0 ? text + "\n" + m.Dialogue : m.Dialogue;
            if (m.PageOpen) text = ""; // no "J · Start mission" under a page
            SetText(mission, text);
            FitLine(mission);
            Show(missionBox, text.Length > 0);
            Place(m.Driving, text.Length > 0);
            string prompt = m.ShownPrompt;
            SetText(vehicle, prompt);
            FitLine(vehicle);
            Show(vehicleBox, prompt.Length > 0);
            ApplyTip(m);
            SetText(report, m.Report ?? "");
            FitLine(report);
            Show(reportBox, !string.IsNullOrEmpty(m.Report));
            reportBox.style.borderLeftColor = m.ReportFailed ? (Color)new Color32(0xef, 0x88, 0x7f, 255) : (Color)new Color32(0xef, 0xbc, 0x65, 255);
            SetText(district, m.District ?? "");
            Show(district, !string.IsNullOrEmpty(m.District));
            Minimap.Apply(m);
        }

        void ApplyVitals(HudModel m)
        {
            SetText(cash, m.Cash ?? "");
            Show(cash, !string.IsNullOrEmpty(m.Cash));
            float flash = Mathf.Clamp01(m.CashFlash);
            cash.style.color = Color.Lerp(Color.white, m.CashGain ? Good : Bad, flash);
            SetText(cashDelta, m.CashDelta ?? "");
            Show(cashDelta, !string.IsNullOrEmpty(m.CashDelta) && m.CashDeltaAlpha > 0.001f);
            cashDelta.style.color = m.CashDelta != null && m.CashDelta.StartsWith("-") ? Bad : Good;
            cashDelta.style.opacity = Mathf.Clamp01(m.CashDeltaAlpha);

            float h = m.HealthMax > 0 ? Mathf.Clamp01((float)(m.Health / m.HealthMax)) : 0f;
            float a = m.ArmourMax > 0 ? Mathf.Clamp01((float)(m.Armour / m.ArmourMax)) : 0f;
            healthFill.style.width = Length.Percent(h * 100f);
            healthFill.style.backgroundColor = h <= 0.25f ? Bad : HealthFill;
            armourFill.style.width = Length.Percent(a * 100f);
            SetText(healthValue, Math.Ceiling(Math.Max(0, m.Health)).ToString(System.Globalization.CultureInfo.InvariantCulture));
            SetText(armourValue, Math.Ceiling(Math.Max(0, m.Armour)).ToString(System.Globalization.CultureInfo.InvariantCulture));
            healthRow.style.backgroundColor = new Color(Bad.r, Bad.g, Bad.b, 0.45f * Mathf.Clamp01(m.Hurt));
        }

        void ApplyCall(HudModel m)
        {
            bool on = !string.IsNullOrEmpty(m.WantedCall);
            Show(callBox, on);
            if (!on) return;
            SetText(callCaption, m.WantedCall);
            callCaption.style.color = m.WantedCallStopped ? Good : CallRed;
            callFill.style.width = Length.Percent(Mathf.Clamp01(m.WantedCallProgress) * 100f);
            // the bar blinks while the call goes on, steady once it was stopped
            bool blink = !m.WantedCallStopped && Mathf.Repeat(Time.unscaledTime * WantedStars.BlinkHz, 1f) < 0.5f;
            callFill.style.backgroundColor = m.WantedCallStopped ? Good : blink ? CallRed : new Color(CallRed.r, CallRed.g, CallRed.b, 0.55f);
            SetText(callValue, m.WantedCallStopped ? "" : Mathf.CeilToInt(Mathf.Max(0f, m.WantedCallSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "s");
        }

        /// <summary>The witness-call strip: a caption over a bar and the seconds left.</summary>
        static VisualElement CallStrip(out Label caption, out VisualElement fill, out Label value)
        {
            var box = Strip("wanted-call");
            box.style.position = Position.Relative;
            box.style.flexDirection = FlexDirection.Column;
            box.style.marginTop = 6;
            box.style.paddingTop = box.style.paddingBottom = 6; box.style.paddingLeft = box.style.paddingRight = 12;
            caption = new Label("WITNESS CALLING") { name = "wanted-call-caption", pickingMode = PickingMode.Ignore };
            caption.style.fontSize = 10.5f; caption.style.letterSpacing = 1.26f; caption.style.color = CallRed;
            caption.style.unityFontStyleAndWeight = FontStyle.Bold; caption.style.whiteSpace = WhiteSpace.NoWrap;
            Zero(caption); caption.style.paddingTop = caption.style.paddingBottom = caption.style.paddingLeft = caption.style.paddingRight = 0;
            var row = new VisualElement { name = "wanted-call-row", pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row; row.style.alignItems = Align.Center; row.style.marginTop = 4;
            var track = new VisualElement { name = "wanted-call-track", pickingMode = PickingMode.Ignore };
            track.style.width = BarWidth; track.style.height = 6;
            track.style.backgroundColor = Track;
            track.style.borderTopWidth = track.style.borderRightWidth = track.style.borderBottomWidth = track.style.borderLeftWidth = 1;
            track.style.borderTopColor = track.style.borderRightColor = track.style.borderBottomColor = track.style.borderLeftColor = Rule;
            fill = new VisualElement { name = "wanted-call-fill", pickingMode = PickingMode.Ignore };
            fill.style.height = Length.Percent(100); fill.style.width = Length.Percent(0);
            fill.style.backgroundColor = CallRed;
            track.Add(fill);
            value = new Label("") { name = "wanted-call-seconds", pickingMode = PickingMode.Ignore };
            value.style.fontSize = 12f; value.style.color = Ink; value.style.unityFontStyleAndWeight = FontStyle.Bold;
            value.style.minWidth = 30; value.style.unityTextAlign = TextAnchor.MiddleRight; value.style.whiteSpace = WhiteSpace.NoWrap;
            Zero(value); value.style.marginLeft = 8; value.style.paddingTop = value.style.paddingBottom = value.style.paddingLeft = value.style.paddingRight = 0;
            row.Add(track); row.Add(value);
            box.Add(caption); box.Add(row);
            box.style.display = DisplayStyle.None;
            return box;
        }

        void ApplyCar(HudModel m)
        {
            bool on = m.Driving && m.CarStatus;
            Show(carCell, on); Show(engineCell, on); Show(tyreCell, on);
            if (!on) return;
            float health = Mathf.Clamp01(m.CarHealth);
            SetText(carHealth, Mathf.CeilToInt(health * 100f).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%");
            carHealth.style.color = health > 0.6f ? Ink : health > 0.3f ? Accent : Bad;
            SetText(engine, m.Engine ?? "");
            engine.style.color = m.EngineLevel <= 0 ? Ink : m.EngineLevel == 1 ? Accent : Bad;
            for (int i = 0; i < 4; i++) tyres[i].style.backgroundColor = TyreColours[HudModel.Tyre(m.Tyres, i)];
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

        /// <summary>A bold label with the browser's wallet shadow (0 1px 5px black).</summary>
        static Label Shadowed(string name, float size)
        {
            var l = new Label("") { name = name, pickingMode = PickingMode.Ignore };
            l.style.fontSize = size; l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.textShadow = new TextShadow { offset = new Vector2(0f, 1f), blurRadius = 5f, color = Color.black };
            l.style.whiteSpace = WhiteSpace.NoWrap;
            Zero(l); l.style.paddingTop = l.style.paddingBottom = 0; l.style.paddingLeft = l.style.paddingRight = 2;
            return l;
        }

        /// <summary>One row of the vitals strip: caption, bar (track and fill) and the value; returns the row.</summary>
        static VisualElement Bar(VisualElement strip, string name, string caption, Color colour, out VisualElement fill, out Label value)
        {
            var row = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row; row.style.alignItems = Align.Center;
            var dt = new Label(caption.ToUpperInvariant()) { pickingMode = PickingMode.Ignore };
            dt.style.fontSize = 10.5f; dt.style.letterSpacing = 1.26f; dt.style.color = Caption; dt.style.unityFontStyleAndWeight = FontStyle.Bold;
            dt.style.width = 64; Zero(dt); dt.style.paddingTop = dt.style.paddingBottom = dt.style.paddingLeft = dt.style.paddingRight = 0;
            var track = new VisualElement { name = name + "-track", pickingMode = PickingMode.Ignore };
            track.style.width = BarWidth; track.style.height = 8;
            track.style.backgroundColor = Track;
            track.style.borderTopWidth = track.style.borderRightWidth = track.style.borderBottomWidth = track.style.borderLeftWidth = 1;
            track.style.borderTopColor = track.style.borderRightColor = track.style.borderBottomColor = track.style.borderLeftColor = Rule;
            fill = new VisualElement { name = name + "-fill", pickingMode = PickingMode.Ignore };
            fill.style.height = Length.Percent(100); fill.style.width = Length.Percent(100);
            fill.style.backgroundColor = colour;
            track.Add(fill);
            value = new Label("") { pickingMode = PickingMode.Ignore };
            value.style.fontSize = 13.8f; value.style.color = Ink; value.style.unityFontStyleAndWeight = FontStyle.Bold;
            value.style.minWidth = 34; value.style.unityTextAlign = TextAnchor.MiddleRight; value.style.whiteSpace = WhiteSpace.NoWrap;
            Zero(value); value.style.marginLeft = 8; value.style.paddingTop = value.style.paddingBottom = value.style.paddingLeft = value.style.paddingRight = 0;
            row.Add(dt); row.Add(track); row.Add(value);
            strip.Add(row);
            return row;
        }

        /// <summary>The tyres cell: the caption over the car seen from above, four squares (front pair on top).</summary>
        static VisualElement TyreCell(VisualElement strip, string name, string caption, VisualElement[] squares)
        {
            var cell = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            cell.style.minWidth = 62f;
            cell.style.paddingTop = cell.style.paddingBottom = 8; cell.style.paddingLeft = cell.style.paddingRight = 12;
            cell.style.borderLeftWidth = 1; cell.style.borderLeftColor = Rule;
            var dt = new Label(caption.ToUpperInvariant()) { pickingMode = PickingMode.Ignore };
            dt.style.fontSize = 10.5f; dt.style.letterSpacing = 1.26f; dt.style.color = Caption;
            dt.style.unityFontStyleAndWeight = FontStyle.Bold; Zero(dt); dt.style.paddingTop = dt.style.paddingBottom = dt.style.paddingLeft = dt.style.paddingRight = 0;
            var car = new VisualElement { name = name + "-grid", pickingMode = PickingMode.Ignore };
            car.style.marginTop = 3; car.style.width = 30;
            for (int r = 0; r < 2; r++)
            {
                var axle = new VisualElement { pickingMode = PickingMode.Ignore };
                axle.style.flexDirection = FlexDirection.Row; axle.style.justifyContent = Justify.SpaceBetween;
                if (r == 1) axle.style.marginTop = 3;
                for (int c = 0; c < 2; c++)
                {
                    var sq = new VisualElement { name = name + "-" + (r * 2 + c), pickingMode = PickingMode.Ignore };
                    sq.style.width = 9; sq.style.height = 6;
                    sq.style.borderTopLeftRadius = sq.style.borderTopRightRadius = sq.style.borderBottomLeftRadius = sq.style.borderBottomRightRadius = 1;
                    sq.style.backgroundColor = TyreColours[0];
                    squares[r * 2 + c] = sq;
                    axle.Add(sq);
                }
                car.Add(axle);
            }
            cell.Add(dt); cell.Add(car);
            strip.Add(cell);
            return cell;
        }

        void ApplyTip(HudModel m)
        {
            bool on = !string.IsNullOrEmpty(m.Tip) && m.TipAlpha > 0.01f;
            Show(tipBox, on);
            if (!on) return;
            SetText(tipTitle, m.TipTitle ?? "");
            SetText(tip, m.Tip);
            SetText(tipHint, m.TipHint ?? "");
            Show(tipHint, !string.IsNullOrEmpty(m.TipHint));
            tipBox.style.opacity = Mathf.Clamp01(m.TipAlpha);
        }

        /// <summary>The tip: a narrow panel with the accent rule on its left, a letter-spaced heading over the wrapped text and a small hint.</summary>
        static VisualElement TipBox(out Label title, out Label text, out Label hint)
        {
            // Wide and low (a heading row with the hint on its right, then two lines of text): it fits under the car line's
            // banner at 14% even on an ultrawide panel (about 920 logical px high).
            var box = new VisualElement { name = "tip", pickingMode = PickingMode.Ignore };
            box.style.width = 780; box.style.maxWidth = 780; box.style.flexShrink = 0;
            box.style.paddingTop = 7; box.style.paddingBottom = 8; box.style.paddingLeft = 14; box.style.paddingRight = 14;
            box.style.backgroundColor = (Color)new Color32(0x10, 0x19, 0x1d, 0xe6);
            box.style.borderLeftWidth = 3; box.style.borderLeftColor = (Color)new Color32(0x8f, 0xc7, 0xdf, 255);
            var head = new VisualElement { name = "tip-head", pickingMode = PickingMode.Ignore };
            head.style.flexDirection = FlexDirection.Row; head.style.justifyContent = Justify.SpaceBetween; head.style.alignItems = Align.FlexEnd;
            head.style.marginBottom = 3;
            title = new Label { name = "tip-title", pickingMode = PickingMode.Ignore };
            title.style.fontSize = 12; title.style.color = (Color)new Color32(0x9f, 0xc6, 0xd8, 255); title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.letterSpacing = 1.5f; title.style.whiteSpace = WhiteSpace.NoWrap; title.style.flexShrink = 0;
            Zero(title); title.style.paddingTop = title.style.paddingBottom = title.style.paddingLeft = title.style.paddingRight = 0;
            hint = new Label { name = "tip-hint", pickingMode = PickingMode.Ignore };
            hint.style.fontSize = 11; hint.style.color = Caption; hint.style.whiteSpace = WhiteSpace.NoWrap; hint.style.flexShrink = 0;
            Zero(hint); hint.style.paddingTop = hint.style.paddingBottom = hint.style.paddingLeft = hint.style.paddingRight = 0;
            hint.style.marginLeft = 16;
            head.Add(title); head.Add(hint);
            text = new Label { name = "tip-text", pickingMode = PickingMode.Ignore };
            text.style.fontSize = 15; text.style.color = Ink; text.style.whiteSpace = WhiteSpace.Normal;
            Zero(text); text.style.paddingTop = text.style.paddingBottom = text.style.paddingLeft = text.style.paddingRight = 0;
            box.Add(head); box.Add(text);
            box.style.display = DisplayStyle.None;
            return box;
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
