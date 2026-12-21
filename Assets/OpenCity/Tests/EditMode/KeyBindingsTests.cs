using System;
using System.Collections.Generic;
using System.IO;
using GameSystems.Bindings;
using GameSystems.Saves;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;

namespace OpenCity.Tests
{
    /// <summary>
    /// BACKLOG 76: the shipped bindings table, the player's own in the settings file (a temporary one, never persistentDataPath),
    /// conflicts by context, and prompts and help text that name the current keys. The device-level run is the PlayMode
    /// RebindPlayTests.
    /// </summary>
    public class KeyBindingsTests
    {
        string dir;

        [SetUp]
        public void Defaults()
        {
            KeyBindings.Set.ResetAll();
            dir = Path.Combine(Path.GetTempPath(), "opencity-keybindings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            KeyBindings.SettingsPath = Path.Combine(dir, KeyBindings.SettingsFileName);
        }

        [TearDown]
        public void Clean()
        {
            KeyBindings.Set.ResetAll();
            KeyBindings.SettingsPath = null;
            if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        static Chord Get(string id, BindingSide side) => KeyBindings.Set.Get(id, side);

        [Test]
        public void TheShippedTableLoadsWithoutConflicts()
        {
            var set = KeyBindings.Set;
            Assert.AreEqual(47, set.Actions.Count);
            foreach (var a in set.Actions)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(a.Name), $"{a.Id} has no name");
                Assert.IsNotEmpty(a.Contexts, $"{a.Id} has no context");
            }
            var conflicts = set.Conflicts();
            Assert.IsEmpty(conflicts, "the defaults clash: " + string.Join("; ", conflicts));
            Assert.IsFalse(set.AnyChanged);
        }

        [Test]
        public void ThePadHasTheNewChordsAndEveryActionAButtonOrANote()
        {
            Assert.AreEqual(Chord.Parse("LeftShoulder+West"), Get(Act.Ride, BindingSide.Pad));
            Assert.AreEqual(Chord.Parse("LeftShoulder+North"), Get(Act.Weather, BindingSide.Pad));
            Assert.AreEqual(Chord.Parse("LeftShoulder+DpadUp"), Get(Act.QuickSave, BindingSide.Pad));
            Assert.AreEqual(Chord.Parse("LeftShoulder+DpadDown"), Get(Act.QuickLoad, BindingSide.Pad));
            Assert.AreEqual(Chord.Parse("LeftShoulder+DpadRight"), Get(Act.Mission, BindingSide.Pad));
            Assert.AreEqual(Chord.Parse("DpadRight"), KeyBindings.Set.Find(Act.Mission).Alternate(BindingSide.Pad), "d-pad right alone still starts a mission");
            Assert.AreEqual("LB + X", KeyBindings.Label(Act.Ride, BindingSide.Pad));
            Assert.AreEqual("Shift+F", KeyBindings.Label(Act.Ride));

            // no action is keyboard-only: each has a pad chord or a pad note (left stick, the gun steps, Start's Controls page)
            var keysOnly = new string[0];
            foreach (var a in KeyBindings.Set.Actions)
            {
                if (Array.IndexOf(keysOnly, a.Id) >= 0) continue;
                Assert.AreNotEqual(KeyBindings.Unbound, KeyBindings.Shown(a.Id, BindingSide.Pad), $"{a.Id} has no pad button and no pad note");
                Assert.AreNotEqual(KeyBindings.Unbound, KeyBindings.Shown(a.Id, BindingSide.Keys), $"{a.Id} has no key and no keys note");
            }
        }

        [Test]
        public void TheSettingsFileRoundTripsAndKeepsItsOtherSettings()
        {
            string path = KeyBindings.SettingsPath;
            File.WriteAllText(path, "{\"audio\": {\"volume\": 0.5}}");
            var g = Chord.Parse("G");
            var rb = Chord.Parse("RightShoulder+West");
            int version = KeyBindings.Version;
            Assert.IsTrue(KeyBindings.Set.Set(Act.Enter, BindingSide.Keys, g));
            Assert.IsTrue(KeyBindings.Set.Set(Act.Ride, BindingSide.Pad, rb));
            Assert.Greater(KeyBindings.Version, version, "a change bumps the version");
            KeyBindings.SaveTo(path);

            KeyBindings.Set.ResetAll();
            Assert.AreEqual(Chord.Parse("F"), Get(Act.Enter, BindingSide.Keys));
            var problems = new List<string>();
            Assert.IsTrue(KeyBindings.LoadFrom(path, problems));
            Assert.IsEmpty(problems, string.Join("; ", problems));
            Assert.AreEqual(g, Get(Act.Enter, BindingSide.Keys));
            Assert.AreEqual(rb, Get(Act.Ride, BindingSide.Pad));
            Assert.AreEqual(Chord.Parse("West"), Get(Act.Enter, BindingSide.Pad), "an untouched side stays the default");
            Assert.IsTrue(KeyBindings.Set.IsDefault(Act.Use, BindingSide.Keys));

            var root = (Dictionary<string, object>)SaveJson.Parse(File.ReadAllText(path));
            Assert.AreEqual(KeyBindings.SettingsSchema, root["schema"]);
            Assert.IsTrue(root.TryGetValue("audio", out object audio) && audio is Dictionary<string, object> a && a.ContainsKey("volume"), "the other settings are kept");
            var keys = (Dictionary<string, object>)((Dictionary<string, object>)root["controls"])["keys"];
            Assert.AreEqual("G", keys[Act.Enter]);

            // back to the default: the override goes, from the set and from the file
            Assert.IsTrue(KeyBindings.Set.Set(Act.Enter, BindingSide.Keys, Chord.Parse("F")));
            Assert.IsTrue(KeyBindings.Set.IsDefault(Act.Enter, BindingSide.Keys));
            KeyBindings.SaveTo(path);
            root = (Dictionary<string, object>)SaveJson.Parse(File.ReadAllText(path));
            keys = (Dictionary<string, object>)((Dictionary<string, object>)root["controls"])["keys"];
            Assert.IsFalse(keys.ContainsKey(Act.Enter), "a default is not written");
            Assert.IsTrue(root.ContainsKey("audio"));
        }

        [Test]
        public void ABrokenSettingsFileLeavesTheDefaults()
        {
            string path = KeyBindings.SettingsPath;
            KeyBindings.Set.Set(Act.Enter, BindingSide.Keys, Chord.Parse("G"));
            File.WriteAllText(path, "{\"controls\": {\"keys\": ");
            var problems = new List<string>();
            Assert.IsFalse(KeyBindings.LoadFrom(path, problems));
            Assert.IsNotEmpty(problems, "the broken file is reported");
            Assert.AreEqual(Chord.Parse("F"), Get(Act.Enter, BindingSide.Keys));
            Assert.IsFalse(KeyBindings.Set.AnyChanged);

            problems.Clear();
            File.WriteAllText(path, "{\"controls\": {\"schema\": \"other\", \"keys\": {\"enter\": \"G\"}}}");
            KeyBindings.LoadFrom(path, problems);
            Assert.IsNotEmpty(problems, "another schema is reported");
            Assert.AreEqual(Chord.Parse("F"), Get(Act.Enter, BindingSide.Keys));

            Assert.IsFalse(KeyBindings.LoadFrom(Path.Combine(dir, "missing.json")), "no file: nothing read");
            Assert.IsFalse(KeyBindings.Set.AnyChanged);
        }

        [Test]
        public void ConflictsFollowTheContexts()
        {
            Assert.IsEmpty(KeyBindings.Set.ConflictsOf(Act.Enter, BindingSide.Keys));
            KeyBindings.Set.Set(Act.Enter, BindingSide.Keys, Chord.Parse("E"));
            CollectionAssert.Contains(KeyBindings.Set.ConflictsOf(Act.Enter, BindingSide.Keys), Act.Use, "E is use on foot and in a car");
            CollectionAssert.Contains(KeyBindings.Set.ConflictsOf(Act.Use, BindingSide.Keys), Act.Enter);
            Assert.IsEmpty(KeyBindings.Set.ConflictsOf(Act.Enter, BindingSide.Pad), "the pad side is its own");
            Assert.IsNotEmpty(KeyBindings.Set.Conflicts());
            KeyBindings.Set.Reset(Act.Enter, BindingSide.Keys);
            Assert.IsEmpty(KeyBindings.Set.Conflicts());

            // the horn is a car's, G (push upright) is on foot: no clash
            KeyBindings.Set.Set(Act.Horn, BindingSide.Keys, Chord.Parse("G"));
            Assert.IsEmpty(KeyBindings.Set.ConflictsOf(Act.Horn, BindingSide.Keys), "car and foot never meet");
            Assert.IsEmpty(KeyBindings.Set.Conflicts());

            // the map is global: G clashes with the on-foot action on it
            KeyBindings.Set.Set(Act.Map, BindingSide.Keys, Chord.Parse("G"));
            var of = KeyBindings.Set.ConflictsOf(Act.Map, BindingSide.Keys);
            CollectionAssert.Contains(of, Act.Upright);
            CollectionAssert.Contains(of, Act.Horn);
        }

        [Test]
        public void PromptsAndTextNameTheCurrentBindings()
        {
            Assert.AreEqual("F  Enter", KeyBindings.Prompt(Act.Enter, "Enter"));
            Assert.AreEqual("F / X", KeyBindings.Text("{enter} / {pad:enter}"));
            Assert.AreEqual(KeyBindings.Prompt(Act.Enter, "Enter"), CarEntry.EnterPrompt);

            KeyBindings.Set.Set(Act.Enter, BindingSide.Keys, Chord.Parse("G"));
            KeyBindings.Set.Set(Act.Enter, BindingSide.Pad, Chord.Parse("North"));
            Assert.AreEqual("G  Enter", KeyBindings.Prompt(Act.Enter, "Enter"));
            Assert.AreEqual("G / Y", KeyBindings.Text("{enter} / {pad:enter}"));
            Assert.AreEqual("G  Enter", CarEntry.EnterPrompt, "the car's prompt follows the rebinding");

            KeyBindings.Set.Set(Act.Enter, BindingSide.Keys, Chord.None);
            Assert.AreEqual(KeyBindings.Unbound + "  Enter", KeyBindings.Prompt(Act.Enter, "Enter"), "unbound shows a dash");
            Assert.AreEqual(KeyBindings.Unbound + " / Y", KeyBindings.Text("{enter} / {pad:enter}"));

            KeyBindings.Set.ResetAll();
            Assert.AreEqual("F  Enter", CarEntry.EnterPrompt);
        }

        [Test]
        public void AFixedSideCannotBeRebound()
        {
            int version = KeyBindings.Version;
            Assert.IsFalse(KeyBindings.Set.Set(Act.Pause, BindingSide.Pad, Chord.Parse("Select")), "Start pauses");
            Assert.IsFalse(KeyBindings.Set.Set(Act.WalkForward, BindingSide.Pad, Chord.Parse("DpadUp")), "the stick walks");
            Assert.IsFalse(KeyBindings.Set.Set(Act.GunPrev, BindingSide.Keys, Chord.Parse("Q")), "the mouse wheel steps the guns");
            Assert.IsFalse(KeyBindings.Set.Set("no-such-action", BindingSide.Keys, Chord.Parse("Q")));
            Assert.AreEqual(Chord.Parse("Start"), Get(Act.Pause, BindingSide.Pad));
            Assert.IsTrue(KeyBindings.Set.Find(Act.Pause).IsFixed(BindingSide.Pad));
            Assert.IsFalse(KeyBindings.Set.Find(Act.Pause).IsFixed(BindingSide.Keys), "P is the player's to move");
            Assert.AreEqual(version, KeyBindings.Version, "a refused change changes nothing");
            Assert.IsFalse(KeyBindings.Set.AnyChanged);
        }
    }
}
