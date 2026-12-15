using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.Missions;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>
    /// U8 acceptance: with every part of the HUD showing at once (a long objective with the contact's line, the result banner, the
    /// speedometer, the district label, the minimap with blips) no two UI Toolkit element rectangles intersect at 1080p and 1440p,
    /// and every element lies inside the panel.
    /// </summary>
    public class HudLayoutTests
    {
        static readonly Vector2Int[] Sizes = { new Vector2Int(1920, 1080), new Vector2Int(2560, 1440), new Vector2Int(1280, 720), new Vector2Int(2560, 1080), new Vector2Int(3840, 2160) };

        static HudModel Everything()
        {
            var m = new HudModel
            {
                Fps = 144, Quality = "medium", Position = "-1234.5 / 0.2 / -1234.5", Driving = true, SpeedKmh = 188, Gear = "R",
                MissionText = "Stay alive while the police close in. · 25s",
                Dialogue = "Neri: That siren is looking for us. Start driving. And keep your head down, because they will not stop at the junction.",
                Report = "Mission passed · Last Known Address · $1,050", District = "Ledger Heights", VehiclePrompt = "Both exits are blocked.", MapX = 300, MapZ = 270, Heading = 0.7, MapSpeed = 30,
            };
            for (int i = 0; i < 12; i++) m.Blips.Add(new MapBlip { X = 300 + i * 9 - 50, Z = 270 + (i % 3) * 20 - 20, Kind = (BlipKind)(i % 5) });
            return m;
        }

        [UnityTest]
        public IEnumerator NoTwoHudElementsIntersectAtAnyResolution([ValueSource(nameof(Sizes))] Vector2Int size)
        {
            var rt = new RenderTexture(size.x, size.y, 0) { name = $"HudTest{size.x}x{size.y}" };
            rt.Create();
            var panel = HudPanel.Create(rt);
            try
            {
                var model = Everything();
                panel.View.Apply(model);
                for (int i = 0; i < 4; i++) yield return null;
                var bound = panel.View.Root.worldBound;
                // ScaleWithScreenSize, match 0.5: the panel is size / mean(w/1920, h/1080) logical pixels (as Unity 6.3 measures it).
                float scale = 0.5f * (size.x / 1920f + size.y / 1080f);
                Assert.AreEqual(size.x / scale, bound.width, 1.5f, $"panel width at {size.x}x{size.y}");
                var list = panel.View.LayoutElements;
                Assert.GreaterOrEqual(list.Count, 9);
                var failures = new List<string>();
                for (int i = 0; i < list.Count; i++)
                {
                    var a = list[i].element;
                    Assert.AreNotEqual(DisplayStyle.None, a.resolvedStyle.display, list[i].name + " is hidden");
                    var ra = a.worldBound;
                    Assert.Greater(ra.width, 1f, list[i].name); Assert.Greater(ra.height, 1f, list[i].name);
                    if (ra.xMin < bound.xMin - 0.5f || ra.yMin < bound.yMin - 0.5f || ra.xMax > bound.xMax + 0.5f || ra.yMax > bound.yMax + 0.5f)
                        failures.Add($"{list[i].name} {ra} leaves the {bound.width}x{bound.height} panel");
                    for (int j = i + 1; j < list.Count; j++)
                        if (MissionRoute.Intersect(ra, list[j].element.worldBound) > 0.5f)
                            failures.Add($"{list[i].name} {ra} x {list[j].name} {list[j].element.worldBound}");
                }
                // The minimap's blips stay inside its rim (they may overlap each other: they are marks on one map).
                var map = panel.View.Minimap.worldBound;
                int blips = 0;
                foreach (var b in panel.View.Minimap.VisibleBlips())
                {
                    blips++;
                    var rb = b.worldBound;
                    if (rb.xMin < map.xMin - 0.5f || rb.yMin < map.yMin - 0.5f || rb.xMax > map.xMax + 0.5f || rb.yMax > map.yMax + 0.5f) failures.Add($"a blip {rb} leaves the minimap {map}");
                }
                Assert.AreEqual(model.Blips.Count, blips);
                Assert.IsEmpty(failures, string.Join("\n", failures));
            }
            finally
            {
                Object.Destroy(panel.gameObject);
                rt.Release();
                Object.Destroy(rt);
            }
        }

        /// <summary>The start prompt alone (the browser draws it on one line): it must not wrap or draw outside its box.</summary>
        [UnityTest]
        public IEnumerator TheStartPromptIsOneLineInsideItsBox([ValueSource(nameof(Sizes))] Vector2Int size)
        {
            var rt = new RenderTexture(size.x, size.y, 0) { name = $"HudPrompt{size.x}x{size.y}" };
            rt.Create();
            var panel = HudPanel.Create(rt);
            try
            {
                var m = new HudModel { Fps = 144, Quality = "high", Position = "310.1 / 0.2 / 270.2", District = "Ledger Heights", MissionText = "J \u00b7 Start mission \u00b7 Corner Courier" };
                panel.View.Apply(m);
                for (int i = 0; i < 4; i++) yield return null;
                TextElement prompt = null;
                foreach (var t in panel.View.TextElements) if (t.name == "mission-hud") prompt = t.element;
                Assert.IsNotNull(prompt);
                var one = prompt.MeasureTextSize(prompt.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                Assert.Less(prompt.worldBound.height, one.y * 1.5f, $"the prompt wrapped: label {prompt.worldBound.size}, one line is {one}");
                Assert.GreaterOrEqual(prompt.contentRect.width, one.x - 0.5f, "the prompt's box is narrower than its text");
                Assert.IsEmpty(panel.View.TextOverflows(), string.Join("\n", panel.View.TextOverflows()));
            }
            finally { Object.Destroy(panel.gameObject); rt.Release(); Object.Destroy(rt); }
        }

        /// <summary>A single line too long for the banner (no line breaks) wraps inside its 608 px maximum instead of running out of the box.</summary>
        [UnityTest]
        public IEnumerator ALongObjectiveWrapsInsideItsBox()
        {
            var rt = new RenderTexture(1920, 1080, 0);
            rt.Create();
            var panel = HudPanel.Create(rt);
            try
            {
                var m = new HudModel { Fps = 60, Quality = "high", Position = "1 / 2 / 3", District = "Ledger Heights",
                    MissionText = "Take the envelope to the courier drop on the far side of the river and do not stop for anything or anyone on the way there. \u00b7 118s" };
                panel.View.Apply(m);
                for (int i = 0; i < 6; i++) yield return null;
                var box = panel.View.Root.Q("mission-hud");
                Assert.LessOrEqual(box.worldBound.width, 608f * 1.2f, "the banner grew past its maximum width (scaled)");
                var label = box.Q<Label>();
                Assert.Greater(label.contentRect.height, label.MeasureTextSize("x", 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).y * 1.5f, "a text this long wraps onto a second line");
                Assert.IsEmpty(panel.View.TextOverflows(), string.Join("\n", panel.View.TextOverflows()));
            }
            finally { Object.Destroy(panel.gameObject); rt.Release(); Object.Destroy(rt); }
        }

        [UnityTest]
        public IEnumerator TheSpeedometerIsHiddenOnFoot()
        {
            var rt = new RenderTexture(1920, 1080, 0);
            rt.Create();
            var panel = HudPanel.Create(rt);
            try
            {
                var m = Everything();
                m.Driving = false;
                panel.View.Apply(m);
                for (int i = 0; i < 3; i++) yield return null;
                var drive = panel.View.Root.Q("drive-hud");
                Assert.AreEqual(DisplayStyle.None, drive.resolvedStyle.display);
                m.Driving = true;
                panel.View.Apply(m);
                for (int i = 0; i < 3; i++) yield return null;
                Assert.AreEqual(DisplayStyle.Flex, drive.resolvedStyle.display);
                Assert.Greater(drive.worldBound.width, 100f);
            }
            finally { Object.Destroy(panel.gameObject); rt.Release(); Object.Destroy(rt); }
        }
    }
}
