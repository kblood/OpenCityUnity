using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.Session;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>
    /// BACKLOG 65: the controls sheet (F1) fits every screen: the whole sheet inside the panel (shrunk on a wide screen's shorter
    /// panel at its own size: its panel expands to at least 1920x1080 logical pixels), no text outside its row, no two rows on top of each other.
    /// </summary>
    public class ControlsSheetLayoutTests
    {
        static readonly Vector2Int[] Sizes = { new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(2560, 1440), new Vector2Int(2560, 1080), new Vector2Int(3440, 1440), new Vector2Int(1280, 1024) };

        [UnityTest]
        public IEnumerator TheSheetFitsAndNothingSpills([ValueSource(nameof(Sizes))] Vector2Int size)
        {
            var rt = new RenderTexture(size.x, size.y, 0) { name = $"Controls{size.x}x{size.y}" };
            rt.Create();
            var sheet = ControlsSheet.Create(null, null);
            try
            {
                sheet.RenderInto(rt);
                for (int i = 0; i < 6; i++) yield return null;
                var panel = sheet.Root.worldBound;
                var box = sheet.Box.worldBound;
                var failures = new List<string>();
                if (box.xMin < panel.xMin - 0.5f || box.yMin < panel.yMin - 0.5f || box.xMax > panel.xMax + 0.5f || box.yMax > panel.yMax + 0.5f)
                    failures.Add($"the sheet {box} leaves the {panel.width}x{panel.height} panel (fit x{sheet.Fit:0.00})");
                Assert.AreEqual(1f, sheet.Fit, 0.001f, "the sheet shows at its own size (its panel is at least 1920x1080 logical)");
                Assert.GreaterOrEqual(panel.width, 1919f, "panel width");
                Assert.GreaterOrEqual(panel.height, 1079f, "panel height");
                var rows = new List<(string name, Rect at)>();
                foreach (var label in sheet.Labels)
                {
                    var at = label.worldBound;
                    Assert.Greater(at.width, 1f, label.name);
                    Assert.Greater(at.height, 1f, label.name);
                    var parent = label.parent.worldBound;
                    if (at.xMin < parent.xMin - 0.5f || at.xMax > parent.xMax + 0.5f || at.yMin < parent.yMin - 0.5f || at.yMax > parent.yMax + 0.5f)
                        failures.Add($"{label.name} '{label.text}' {at} leaves its row {parent}");
                    var content = label.contentRect;
                    var wrapped = label.MeasureTextSize(label.text, content.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined);
                    if (wrapped.y > content.height + 0.5f) failures.Add($"{label.name} '{label.text}' needs {wrapped.y:0.0} high, has {content.height:0.0}");
                    if (label.resolvedStyle.whiteSpace == WhiteSpace.NoWrap)
                    {
                        var natural = label.MeasureTextSize(label.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                        // the layout rounds a one-line label to whole pixels (251 for a measured 252.0): a pixel is no spill
                        if (natural.x > content.width + 1.5f) failures.Add($"{label.name} '{label.text}' is {natural.x:0.0} wide, has {content.width:0.0}");
                    }
                    if (label.name == label.parent.name + "-keys") rows.Add((label.name, label.parent.worldBound));
                }
                for (int i = 0; i < rows.Count; i++)
                    for (int j = i + 1; j < rows.Count; j++)
                        if (rows[i].at.Overlaps(rows[j].at) && Rect.MinMaxRect(Mathf.Max(rows[i].at.xMin, rows[j].at.xMin), Mathf.Max(rows[i].at.yMin, rows[j].at.yMin), Mathf.Min(rows[i].at.xMax, rows[j].at.xMax), Mathf.Min(rows[i].at.yMax, rows[j].at.yMax)).height > 0.5f)
                            failures.Add($"rows {rows[i].name} {rows[i].at} and {rows[j].name} {rows[j].at} overlap");
                Assert.AreEqual(ControlsTable.Load().RowCount, rows.Count);
                Assert.IsEmpty(failures, string.Join("\n", failures));
            }
            finally
            {
                Object.Destroy(sheet.gameObject);
                rt.Release();
                Object.Destroy(rt);
            }
        }
    }
}
