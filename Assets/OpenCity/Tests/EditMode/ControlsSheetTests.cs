using System;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Bindings;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>BACKLOG 65: the controls table the F1 sheet and the README are made from, the sheet's own panel, the first-run tips' order.
    /// BACKLOG 76: its rows and the tips are templates the current bindings fill in.</summary>
    public class ControlsSheetTests
    {
        GameObject holder;

        [TearDown]
        public void Clean()
        {
            if (holder != null) UnityEngine.Object.DestroyImmediate(holder);
            KeyBindings.Set.ResetAll();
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
                    foreach (string cell in new[] { row.Keys, row.Pad, row.What })
                        foreach (var (id, _) in BindingText.Ids(cell))
                            Assert.IsNotNull(KeyBindings.Set.Find(id), $"{section.Id}: '{cell}' names no action '{id}'");
                }
            }
            Assert.GreaterOrEqual(table.RowCount, 40);
        }

        [Test]
        public void TheTableNamesTheKeysTheGameReads()
        {
            KeyBindings.Set.ResetAll(); // the defaults
            string all = string.Join("\n", ControlsTable.Load().Sections.SelectMany(s => s.Rows).Select(r => r.KeysText + " | " + r.PadText + " | " + r.WhatText));
            foreach (string key in new[] { "F1", "F5", "F9", "Esc", "Caps Lock", "Shift+F", "Space", "M", "J", "Y", "L", "H", "Backspace" })
                StringAssert.Contains(key, all, key);
            StringAssert.Contains("d-pad up", all, "the lamps' pad button");
            StringAssert.Contains("LB + X", all, "the passenger's pad chord");
            StringAssert.Contains("LT + X", all, "the reload's pad chord");
            StringAssert.DoesNotContain("Tab", all, "Tab does nothing in play");
            StringAssert.DoesNotContain("{", all, "every template filled in");
            StringAssert.DoesNotContain(KeyBindings.Unbound, all, "every action the table names is bound by default");
        }

        [Test]
        public void ARebindShowsOnTheSheetAndInTheTips()
        {
            KeyBindings.Set.ResetAll();
            var mapRow = ControlsTable.Load().Find("map").Rows[0];
            Assert.AreEqual("M", mapRow.KeysText);
            Assert.AreEqual("Back", mapRow.PadText);
            StringAssert.StartsWith("M opens", SessionTips.Texts[SessionTips.MapTip].text);
            Assert.AreEqual("Backspace or d-pad down: hide  ·  F1: every control", SessionTips.Hint);
            holder = new GameObject("session");
            var sheet = ControlsSheet.Create(holder.transform, null);
            var mapKeys = sheet.Labels.First(l => l.name == "controls-map-0-keys");
            Assert.AreEqual("M", mapKeys.text);
            Assert.IsTrue(KeyBindings.Set.Set(Act.Map, BindingSide.Keys, Chord.Parse("N")));
            Assert.AreEqual("N", mapRow.KeysText);
            sheet.Redraw();
            Assert.AreEqual("N", mapKeys.text, "the sheet redraws on a new binding");
            StringAssert.Contains("N, Esc, B or Start shut it", mapRow.WhatText);
            StringAssert.StartsWith("N opens", SessionTips.Texts[SessionTips.MapTip].text);
            Assert.IsTrue(KeyBindings.Set.Set(Act.HideTip, BindingSide.Keys, Chord.Parse("Shift+H")));
            StringAssert.StartsWith("Shift+H or d-pad down: hide", SessionTips.Hint);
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
                StringAssert.DoesNotContain("{", t.text, $"tip {id} has its keys filled in");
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
