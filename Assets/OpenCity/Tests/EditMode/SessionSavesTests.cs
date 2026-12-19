using System;
using System.IO;
using GameSystems.Saves;
using NUnit.Framework;
using OpenCity.Session;

namespace OpenCity.Tests
{
    /// <summary>BACKLOG 28, 70, 72: the title screen only for a person, the save folders, the save store under Unity's runtime, and how a slot reads in a menu.</summary>
    public class SessionSavesTests
    {
        static Func<string, string> Env(string desktop = null) => name => name == PlayBoot.DesktopVariable ? desktop : null;

        [Test]
        public void APersonGetsTheTitleScreen()
        {
            Assert.IsFalse(PlayBoot.Automated(new[] { "OpenCity.exe" }, Env(), false));
            Assert.IsFalse(PlayBoot.Automated(new[] { "OpenCity.exe", "-screen-fullscreen", "1" }, Env(""), false));
            Assert.IsFalse(PlayBoot.Automated(null, null, false));
        }

        [Test]
        public void AutomatedRunsSkipTheTitleScreen()
        {
            Assert.IsTrue(PlayBoot.Automated(new[] { "OpenCity.exe" }, Env(), true), "batch mode");
            Assert.IsTrue(PlayBoot.Automated(new[] { "Unity.exe", "-batchmode" }, Env(), false), "-batchmode");
            Assert.IsTrue(PlayBoot.Automated(new[] { "Unity.exe", "-nographics" }, Env(), false), "-nographics");
            Assert.IsTrue(PlayBoot.Automated(new[] { "Unity.exe", "-runTests", "-testPlatform", "PlayMode" }, Env(), false), "-runTests");
            Assert.IsTrue(PlayBoot.Automated(new[] { "OpenCity.exe", "--", "--smoke", "play-session" }, Env(), false), "--smoke");
            Assert.IsTrue(PlayBoot.Automated(new[] { "OpenCity.exe", "--smoke=plain-start" }, Env(), false), "--smoke=");
            Assert.IsTrue(PlayBoot.Automated(new[] { "OpenCity.exe" }, Env("OpenCitySmoke-3"), false), "OPENCITY_DESKTOP");
            Assert.IsFalse(PlayBoot.Automated(new[] { "OpenCity.exe", "--smoker" }, Env(), false), "only --smoke itself");
        }

        [Test]
        public void AutomatedRunsNeverUseThePlayersSaves()
        {
            Assert.AreEqual(GameSaves.PlayerFolder, GameSaves.FolderFor(null, false));
            Assert.AreEqual(GameSaves.AutomationFolder, GameSaves.FolderFor(null, true));
            Assert.AreEqual("C:/x/saves", GameSaves.FolderFor("C:/x/saves", true));
            Assert.AreNotEqual(GameSaves.PlayerFolder, GameSaves.AutomationFolder);
            StringAssert.EndsWith("saves", GameSaves.PlayerFolder);
        }

        static SaveGame Sample(DateTime utc) => new SaveGame
        {
            Made = SaveGame.ByMission, Note = "Mission passed: Corner Courier", SavedUtc = utc, PlaySeconds = 795, Area = "Ledger Heights",
            Player = new SavedPlace(295.6, 2.1, 291, Math.PI), Health = 94.75, Armour = 30.25, Cash = 465,
            Missions = { new SavedMission { Id = "corner-courier", Passes = 1 } },
        };

        [Test]
        public void ASlotReadsAsWhereWhatAndWhen()
        {
            var now = new DateTime(2026, 12, 18, 21, 0, 0, DateTimeKind.Local);
            var saved = new DateTime(2026, 12, 18, 20, 41, 0, DateTimeKind.Local).ToUniversalTime();
            var (label, value, note) = GameSaves.Describe(new SaveSlot(SaveStore.Auto, SaveStatus.Ok, Sample(saved), null), now);
            Assert.AreEqual("Autosave", label);
            Assert.AreEqual("Today 20:41", value);
            Assert.AreEqual("Ledger Heights · $465 · 1 mission · 0:13 played · Mission passed: Corner Courier", note);
            (_, value, _) = GameSaves.Describe(new SaveSlot("slot2", SaveStatus.Ok, Sample(saved), null), now.AddDays(3));
            Assert.AreEqual("18 Dec 20:41", value);
            Assert.AreEqual(("Slot 1", "Empty", ""), GameSaves.Describe(new SaveSlot("slot1", SaveStatus.Missing, null, null)));
            Assert.AreEqual(("Slot 3", "Unreadable", "bad json"), GameSaves.Describe(new SaveSlot("slot3", SaveStatus.Corrupt, null, "bad json")));
            Assert.AreEqual("0:00", GameSaves.Played(-4));
            Assert.AreEqual("2:05", GameSaves.Played(2 * 3600 + 5 * 60 + 59));
        }

        string folder;

        [SetUp]
        public void MakeFolder() => folder = Path.Combine(Path.GetTempPath(), "opencity-saves-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void RemoveFolder()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [Test]
        public void TheStoreRoundTripsListsAndSurvivesABadFile()
        {
            var store = new SaveStore(folder);
            Assert.IsTrue(store.List().TrueForAll(s => s.Empty), "a new folder: every slot empty");
            Assert.IsFalse(store.Latest(out _));
            var save = Sample(new DateTime(2026, 12, 18, 19, 0, 0, DateTimeKind.Utc));
            save.Weapons.Add(new SavedWeapon { Slot = 1, Id = "kestrel", Rounds = 9, Reserve = 30 });
            save.Cars.Add(new SavedCar { Model = "vireo_coupe", Paint = "#396c6b", Place = new SavedPlace(298.65, 2, 290.5, 0) });
            store.Write("slot2", save);
            var read = store.Read("slot2");
            Assert.IsTrue(read.Ok, read.Problem);
            Assert.AreEqual(save.ToJson(), read.Save.ToJson(), "round trip");
            File.WriteAllText(store.PathOf("slot3"), "{ \"schema\": \"gamesystems.save\", \"version\": 1, \"player\": ");
            Assert.AreEqual(SaveStatus.Corrupt, store.Read("slot3").Status);
            var list = store.List();
            CollectionAssert.AreEqual(SaveStore.Slots, list.ConvertAll(s => s.Id));
            CollectionAssert.AreEqual(new[] { SaveStatus.Missing, SaveStatus.Missing, SaveStatus.Ok, SaveStatus.Corrupt }, list.ConvertAll(s => s.Status));
            Assert.IsTrue(store.Latest(out var latest));
            Assert.AreEqual("slot2", latest.Id);
        }

        [Test]
        public void VitalsArePutBackExactly()
        {
            var v = new GameSystems.PlayerState.Vitals();
            v.Damage(50);
            SessionSaves.Put(v, 94.75, 30.25);
            Assert.AreEqual(94.75, v.Health, 1e-9);
            Assert.AreEqual(30.25, v.Armour, 1e-9);
            SessionSaves.Put(v, 100, 0);
            Assert.AreEqual(100, v.Health, 1e-9);
            Assert.AreEqual(0, v.Armour, 1e-9);
            SessionSaves.Put(v, 12, 40);
            Assert.AreEqual(12, v.Health, 1e-9);
            Assert.AreEqual(40, v.Armour, 1e-9);
        }
    }
}
