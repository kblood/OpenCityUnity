using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using OpenCity.Hud;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>
    /// The U8 start prompt wrap ("J · Start mission · Corner Courier" drawn with "Courier" below a one-line box, 928f024 hud-02 at
    /// 2560x1440). Root cause: in Unity 6.3 a text measure that adds a glyph to the dynamic font atlas only queues its kerning, which
    /// the next text generation loads, so the first layout of a new text is a fraction narrower than its generated mesh. On a cold
    /// atlas (a fresh player: the font asset is cleared on build) the prompt measured 291.81 px, its pixel-snapped box was 292 px,
    /// and the kerned line was 292.02 px, so the wrapping label broke it. The layout checks in HudLayoutTests cannot see this (layout
    /// is one line); this test reads the generated text itself: with the atlas cleared first, every HUD text set by Apply must
    /// generate as many lines as it was laid out for, and no generated line may be longer than its element's content box.
    /// It fails with the pre-fix HudView (lines = 2 at 2560x1440 and 2560x1080) and with the U8-fix one (the unwrapped line runs
    /// 0.02 px past its box); HudView holding its font asset and loading each new text's glyphs with their kerning first makes them agree. Uses no HudView API newer than 928f024, so the
    /// old view can be dropped in to prove it.
    /// </summary>
    public class HudTextMeasureTests
    {
        static readonly Vector2Int[] Sizes = { new Vector2Int(2560, 1440), new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(2560, 1080), new Vector2Int(3840, 2160) };
        public const string Prompt = "J · Start mission · Corner Courier";
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator ANewTextOnAColdAtlasGeneratesTheLinesItWasLaidOutFor([ValueSource(nameof(Sizes))] Vector2Int size)
        {
            var rt = new RenderTexture(size.x, size.y, 0) { name = $"HudMeasure{size.x}x{size.y}" };
            rt.Create();
            var panel = HudPanel.Create(rt);
            try
            {
                var m = new HudModel { Fps = 144, Quality = "high", Position = "1 / 2 / 3" };
                panel.View.Apply(m);
                for (int i = 0; i < 3; i++) yield return null;
                var root = panel.View.Root;
                var prompt = root.Q("mission-hud").Q<Label>();
                // The asset the prompt is drawn with: the HUD's own (HudView.Font) since the fix; before it, the one UI Toolkit made
                // of the theme's Font, which only its internals reach.
                var own = prompt.resolvedStyle.unityFontDefinition.fontAsset;
                var font = own != null ? own : DrawnWith(prompt);
                Assert.IsNotNull(font, "no font asset found for the HUD text");
                // A cold atlas, as in a fresh player: none of the prompt's glyphs, nor their kerning, are loaded yet.
                font.ClearFontAssetData(true);
                Assert.AreEqual(0, font.characterTable.Count, "the font atlas did not clear");
                m = new HudModel { Fps = 599, Quality = "medium", Clock = "18:48", Position = "310.1 / 0.2 / 270.2", District = "Downtown", MissionText = Prompt, Report = "Mission passed · Corner Courier · $250" };
                panel.View.Apply(m);
                for (int i = 0; i < 4; i++) yield return null;

                var check = new List<(string name, TextElement el)>
                {
                    ("mission-hud", prompt), ("mission-report", root.Q("mission-report").Q<Label>()), ("district-label", root.Q<Label>("district-label")),
                    ("telemetry-fps", (TextElement)root.Q("telemetry-fps")[1]), ("telemetry-quality", (TextElement)root.Q("telemetry-quality")[1]),
                    ("telemetry-clock", (TextElement)root.Q("telemetry-clock")[1]), ("telemetry-position", (TextElement)root.Q("telemetry-position")[1]),
                };
                float scale = root.panel.scaledPixelsPerPoint;
                var failures = new List<string>();
                var report = new List<string>();
                foreach (var (name, el) in check)
                {
                    Assert.AreNotEqual(DisplayStyle.None, el.resolvedStyle.display, name + " is hidden");
                    var (lines, longest) = Generate(el);
                    float box = el.contentRect.width * scale;
                    float lineHeight = el.MeasureTextSize("X", 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).y;
                    int laidOut = Mathf.Max(1, Mathf.RoundToInt(el.contentRect.height / lineHeight));
                    report.Add($"{name} \"{el.text}\": {lines} line(s) generated, {laidOut} laid out, longest {longest:0.000} px in a {box:0.000} px box");
                    if (lines != laidOut) failures.Add($"{name} \"{el.text}\" is laid out for {laidOut} line(s) ({el.contentRect.height:0.00} high) but generates {lines} (box {box:0.000} px, longest line {longest:0.000} px)");
                    if (longest > box + 0.01f) failures.Add($"{name} \"{el.text}\": the generated line is {longest:0.000} px, longer than its {box:0.000} px box");
                }
                Debug.Log($"[HudTextMeasure] {size.x}x{size.y} ({(own != null ? "the HUD's own font asset" : "UI Toolkit's font asset")}): " + string.Join("; ", report));
                Assert.IsEmpty(failures, string.Join("\n", failures));
                Assert.IsNotNull(own, "the HUD's text is not drawn with a font asset the HUD holds, so nothing loads glyphs and kerning before a measure");
            }
            finally { UnityEngine.Object.Destroy(panel.gameObject); rt.Release(); UnityEngine.Object.Destroy(rt); }
        }

        /// <summary>Generates the element's text as it is drawn (its internal text handle) and returns the line count and the longest line in pixels.</summary>
        static (int lines, float longest) Generate(TextElement el)
        {
            var handle = Member(el, "uitkTextHandle");
            Assert.IsNotNull(handle, "TextElement.uitkTextHandle not found (Unity changed its text internals; update this test)");
            var update = handle.GetType().GetMethod("UpdateMesh", Any, null, Type.EmptyTypes, null);
            Assert.IsNotNull(update, "UITKTextHandle.UpdateMesh() not found");
            update.Invoke(handle, null);
            // The text info is read straight after the generation: other elements' generations reuse it.
            var info = Member(handle, "textInfo");
            Assert.IsNotNull(info, "UITKTextHandle.textInfo not found");
            int lines = (int)Member(info, "lineCount");
            float longest = 0;
            var arr = (Array)Member(info, "lineInfo");
            for (int i = 0; i < lines && i < arr.Length; i++) longest = Mathf.Max(longest, (float)Member(arr.GetValue(i), "length"));
            return (lines, longest);
        }

        /// <summary>The font asset UI Toolkit resolves for the element (internal TextUtilities.GetFontAsset).</summary>
        static UnityEngine.TextCore.Text.FontAsset DrawnWith(VisualElement el)
        {
            var utilities = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.TextUtilities");
            var get = utilities?.GetMethod("GetFontAsset", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(VisualElement) }, null);
            return get?.Invoke(null, new object[] { el }) as UnityEngine.TextCore.Text.FontAsset;
        }

        static object Member(object o, string name)
        {
            for (var t = o?.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
                var p = t.GetProperty(name, Any | BindingFlags.DeclaredOnly);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o);
            }
            return null;
        }
    }
}
