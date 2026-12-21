using System.Collections;
using System.Collections.Generic;
using GameSystems.Bindings;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Session;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>
    /// BACKLOG 76: the pause menu's Controls page draws every action with its name and both bindings, each row a full line of text
    /// (a smoke once showed only the group headings: the rows were squeezed to nothing inside the scrolling view), the box inside
    /// the panel, no two rows on top of each other.
    /// </summary>
    public class ControlsPageLayoutTests
    {
        static readonly Vector2Int[] Sizes = { new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(2560, 1440) };

        /// <summary>Lane perf-dealer: the list scrolled down to its end and back up a row at a time never starts half way into a line
        /// (the owner build's top row was cut), and the selected row is always whole inside the view.</summary>
        [UnityTest]
        public IEnumerator TheTopLineIsWholeWhereverTheListIsScrolled()
        {
            var rt = new RenderTexture(1920, 1080, 0) { name = "RebindScroll" };
            rt.Create();
            var page = ControlsPage.Create(null, null);
            try
            {
                page.RenderInto(rt);
                for (int i = 0; i < 6; i++) yield return null;
                var ids = new List<string>();
                foreach (var a in KeyBindings.Set.Actions) if (page.Root.Q("rebind-" + a.Id) != null) ids.Add(a.Id);
                ids.Add(ControlsPage.ResetRow);
                ids.Add(ControlsPage.BackRow);
                var list = page.Root.Q("rebind-" + ids[0]).parent;
                var view = list.parent;
                var failures = new List<string>();
                bool scrolled = false;
                var walk = new List<string>(ids);
                for (int i = ids.Count - 2; i >= 0; i--) walk.Add(ids[i]);
                foreach (string id in walk)
                {
                    Assert.IsTrue(ControlsPage.Select(id, BindingSide.Keys), id);
                    yield return null;
                    yield return null;
                    var v = view.worldBound;
                    scrolled |= list.worldBound.yMin < v.yMin - 1f;
                    var row = page.Root.Q("rebind-" + id).worldBound;
                    if (row.yMin < v.yMin - 0.5f || row.yMax > v.yMax + 0.5f) failures.Add($"{id}: selected at {row.yMin:0.0}-{row.yMax:0.0}, the view is {v.yMin:0.0}-{v.yMax:0.0}");
                    foreach (var line in list.Children())
                    {
                        var at = line.worldBound;
                        if (at.yMin < v.yMin - 0.6f && at.yMax > v.yMin + 1.1f) failures.Add($"{id} selected: {line.name} is cut at the top ({at.yMin:0.0}-{at.yMax:0.0}, the view from {v.yMin:0.0})");
                    }
                }
                Assert.IsTrue(scrolled, "the list is longer than its view");
                Assert.IsEmpty(failures, string.Join("\n", failures));
            }
            finally { Object.Destroy(page.gameObject); rt.Release(); Object.Destroy(rt); }
        }

        [UnityTest]
        public IEnumerator EveryRowShowsItsNameAndBindings([ValueSource(nameof(Sizes))] Vector2Int size)
        {
            var rt = new RenderTexture(size.x, size.y, 0) { name = $"Rebind{size.x}x{size.y}" };
            rt.Create();
            var page = ControlsPage.Create(null, null);
            try
            {
                page.RenderInto(rt);
                for (int i = 0; i < 6; i++) yield return null;
                var panel = page.Root.worldBound;
                var box = page.Box.worldBound;
                var failures = new List<string>();
                if (box.xMin < panel.xMin - 0.5f || box.yMin < panel.yMin - 0.5f || box.xMax > panel.xMax + 0.5f || box.yMax > panel.yMax + 0.5f)
                    failures.Add($"the page {box} leaves the {panel.width}x{panel.height} panel");
                var rows = new List<(string name, Rect at)>();
                foreach (var a in KeyBindings.Set.Actions)
                {
                    var row = page.Root.Q<VisualElement>("rebind-" + a.Id);
                    if (row == null) { failures.Add($"no row for {a.Id}"); continue; }
                    var name = row.Q<Label>(row.name + "-name");
                    var keys = row.Q<Label>(row.name + "-keys");
                    var pad = row.Q<Label>(row.name + "-pad");
                    if (name == null || keys == null || pad == null) { failures.Add($"{a.Id}: a label is missing"); continue; }
                    if (row.layout.height < 20f) failures.Add($"{a.Id}: the row is {row.layout.height:0.0} high");
                    if (name.text != a.Name) failures.Add($"{a.Id}: name '{name.text}', not '{a.Name}'");
                    if (keys.text != KeyBindings.Shown(a.Id, BindingSide.Keys)) failures.Add($"{a.Id}: keys '{keys.text}'");
                    if (pad.text != KeyBindings.Shown(a.Id, BindingSide.Pad)) failures.Add($"{a.Id}: pad '{pad.text}'");
                    foreach (var l in new[] { name, keys, pad })
                    {
                        var content = l.contentRect;
                        var need = l.MeasureTextSize(l.text, content.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined);
                        if (need.y > content.height + 0.5f) failures.Add($"{l.name} '{l.text}' needs {need.y:0.0} high, has {content.height:0.0}");
                    }
                    rows.Add((row.name, row.layout));
                }
                for (int i = 1; i < rows.Count; i++)
                    if (rows[i].at.yMin < rows[i - 1].at.yMax - 0.5f && rows[i].at.yMin >= rows[i - 1].at.yMin)
                        failures.Add($"rows {rows[i - 1].name} {rows[i - 1].at} and {rows[i].name} {rows[i].at} overlap");
                Assert.AreEqual(KeyBindings.Set.Actions.Count, rows.Count);
                Assert.IsEmpty(failures, string.Join("\n", failures));
            }
            finally
            {
                Object.Destroy(page.gameObject);
                rt.Release();
                Object.Destroy(rt);
            }
        }
    }
}
