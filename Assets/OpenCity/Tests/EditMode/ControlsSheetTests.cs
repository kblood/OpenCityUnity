using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>BACKLOG 65: the controls table the F1 sheet and the README are made from, the sheet's own panel, the first-run tips' order.</summary>
    public class ControlsSheetTests
    {
        GameObject holder;

        [TearDown]
        public void Clean()
        {
            if (holder != null) UnityEngine.Object.DestroyImmediate(holder);
        }

        [Test]
        public void TheShippedTableHasEveryGroupAndNoEmptyRow()
        {
            var table = ControlsTable.Load();
            string[] groups = { "foot", "weapons", "doors", "car", "bike", "police", "shops", "map", "world", "game" };
            CollectionAssert.AreEqual(groups, table.Sections.Select(s => s.Id).ToArray());
            foreach (var section in table.Sections)
            {
                Assert.IsNotEmpty(section.Title, section.Id);
                Assert.IsNotEmpty(section.Rows, section.Id);
                foreach (var row in section.Rows)
                {
                    Assert.IsFalse(string.IsNullOrWhiteSpace(row.What), $"{section.Id}: a row without what it does ({row.Keys})");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(row.Keys) && string.IsNullOrWhiteSpace(row.Pad), $"{section.Id}: '{row.What}' has no key and no button");
                }
            }
            Assert.GreaterOrEqual(table.RowCount, 40);
        }

        [Test]
        public void TheTableNamesTheKeysTheGameReads()
        {
            string all = string.Join("\n", ControlsTable.Load().Sections.SelectMany(s => s.Rows).Select(r => r.Keys + " | " + r.Pad + " | " + r.What));
            foreach (string key in new[] { "F1", "F5", "F9", "Esc", "Caps Lock", "Shift+F", "Space", "M", "J", "Y", "L", "H", "Backspace" })
                StringAssert.Contains(key, all, key);
            StringAssert.Contains("d-pad up", all, "the lamps' pad button");
            StringAssert.DoesNotContain("Tab", all, "Tab does nothing in play");
        }

        [Test]
        public void ABadTableIsRefused()
        {
            Assert.Throws<FormatException>(() => ControlsTable.Parse("[]"));
            Assert.Throws<FormatException>(() => ControlsTable.Parse("{\"schema\":\"other\",\"sections\":[]}"));
            Assert.Throws<FormatException>(() => ControlsTable.Parse("{\"schema\":\"" + ControlsTable.Schema + "\"}"));
            Assert.Throws<FormatException>(() => ControlsTable.Parse("{\"schema\":\"" + ControlsTable.Schema + "\",\"sections\":[{\"id\":\"a\",\"title\":\"A\",\"rows\":[[\"W\",\"LS\"]]}]}"));
            var one = ControlsTable.Parse("{\"schema\":\"" + ControlsTable.Schema + "\",\"sections\":[{\"id\":\"a\",\"title\":\"A\",\"rows\":[[\"W\",\"LS\",\"walk\"]]}]}");
            Assert.AreEqual(1, one.RowCount);
            Assert.AreEqual("walk", one.Find("a").Rows[0].What);
        }

        [Test]
        public void TheGroupsSplitIntoEvenColumnsInTheirOrder()
        {
            CollectionAssert.AreEqual(new[] { 0, 2, 4 }, ControlsTable.Split(new float[] { 1, 1, 1, 1, 1, 1 }, 3));
            CollectionAssert.AreEqual(new[] { 0, 1, 3 }, ControlsTable.Split(new float[] { 5, 1, 1, 1, 1, 1 }, 3), "a tall group stands alone, no column empty");
            CollectionAssert.AreEqual(new[] { 0, 1 }, ControlsTable.Split(new float[] { 2, 2 }, 3), "fewer groups than columns");
            var shipped = ControlsTable.Load().Sections.Select(s => (float)s.Rows.Count + 2f).ToList();
            int[] starts = ControlsTable.Split(shipped, ControlsSheet.Columns);
            Assert.AreEqual(ControlsSheet.Columns, starts.Length);
            for (int c = 1; c < starts.Length; c++) Assert.Greater(starts[c], starts[c - 1], "every column has a group");
        }

        [Test]
        public void TheSheetUnderAnotherDocumentIsRefused()
        {
            holder = new GameObject("menu with a document");
            holder.AddComponent<UIDocument>();
            Assert.Throws<InvalidOperationException>(() => ControlsSheet.Create(holder.transform, null));
        }

        [Test]
        public void TheSheetGetsItsOwnPanelAndStartsShut()
        {
            holder = new GameObject("session");
            var sheet = ControlsSheet.Create(holder.transform, null);
            var document = sheet.GetComponent<UIDocument>();
            Assert.IsNotNull(document);
            Assert.IsNotNull(document.panelSettings);
            Assert.AreEqual(ControlsSheet.Order, document.panelSettings.sortingOrder);
            Assert.IsFalse(sheet.Open);
            Assert.AreEqual(DisplayStyle.None, sheet.Root.style.display.value);
            Assert.IsFalse(sheet.Show(false), "no session: nothing to pause, the sheet stays shut");
            Assert.Greater(sheet.Labels.Count, ControlsTable.Load().RowCount * 3);
        }

        [Test]
        public void TipsComeInTheirOrder()
        {
            var want = new List<string>();
            SessionTips.Wanted(want, "", true, false, 0, 0);
            CollectionAssert.AreEqual(new[] { SessionTips.ControlsTip }, want);
            SessionTips.Wanted(want, CarEntry.EnterPrompt, true, false, 0, 0);
            CollectionAssert.AreEqual(new[] { SessionTips.ControlsTip, SessionTips.CarsTip }, want);
            SessionTips.Wanted(want, CarJack.StealPrompt + "  (crime)", true, false, 0, 0);
            CollectionAssert.Contains(want, SessionTips.CarsTip);
            SessionTips.Wanted(want, CarBreakIn.BreakPrompt, false, false, 0, 0);
            CollectionAssert.DoesNotContain(want, SessionTips.CarsTip, "a car's prompt seen from a seat");
            SessionTips.Wanted(want, ShopHost.CounterPrompt, true, false, 0, 0);
            CollectionAssert.Contains(want, SessionTips.ShopsTip);
            SessionTips.Wanted(want, PlayerOutfit.Prompt, true, false, 0, 0);
            CollectionAssert.Contains(want, SessionTips.ShopsTip);
            SessionTips.Wanted(want, "", true, false, SessionTips.WeaponsAfter, 0);
            CollectionAssert.AreEqual(new[] { SessionTips.ControlsTip, SessionTips.WeaponsTip }, want);
            SessionTips.Wanted(want, "", false, false, 0, SessionTips.DriveFor);
            CollectionAssert.AreEqual(new[] { SessionTips.ControlsTip, SessionTips.MapTip }, want);
            SessionTips.Wanted(want, "", true, true, 500, 500);
            CollectionAssert.AreEqual(new[] { SessionTips.WantedTip, SessionTips.ControlsTip }, want, "wanted first, nothing else while the stars are up");
            foreach (string id in new[] { SessionTips.ControlsTip, SessionTips.CarsTip, SessionTips.WeaponsTip, SessionTips.WantedTip, SessionTips.MapTip, SessionTips.ShopsTip })
            {
                Assert.IsTrue(SessionTips.Texts.TryGetValue(id, out var t), id);
                Assert.LessOrEqual(t.text.Length, 170, $"tip {id} is short");
            }
        }

        [Test]
        public void TipsNeverShowInAnAutomatedRun()
        {
            // under unity-run the editor is batch mode and muted for automation; an editor a person runs the tests in is not
            if (!PlayBoot.Automated(Environment.GetCommandLineArgs(), Environment.GetEnvironmentVariable, Application.isBatchMode) && !OpenCity.Audio.AutomationMute.Active)
                Assert.Ignore("not an automated run");
            Assert.IsTrue(SessionTips.Automated(null));
        }
    }
}
