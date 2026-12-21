using System.Collections.Generic;
using System.Linq;
using GameSystems.Bindings;
using GameSystems.Missions;
using GameSystems.Phone;
using GameSystems.PlayerState;
using NUnit.Framework;
using OpenCity.Missions;
using OpenCity.Player;
using OpenCity.Session;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>Lane phone (BACKLOG 71): the phone's pages and jobs over the real missions, with the game's state made up. The keys and the look are the PlayMode PhonePlayTests'.</summary>
    public class PhoneHostTests
    {
        const string Courier = "corner-courier", Invoice = "glass-invoice";

        MissionContent content;
        MissionDirector director;
        PhoneHost phone;
        PhoneFacts facts;
        JsPoint me;
        double speed;
        bool wanted;
        string saveRefusal;
        int saves, maps, settings, holsters, cleared;
        readonly List<string> notices = new List<string>();

        [SetUp]
        public void Make()
        {
            KeyBindings.Set.ResetAll();
            content = MissionContent.Load();
            var ring = content.Place(content.Catalog.Find(Courier).Start);
            me = new JsPoint(ring.X + 300, ring.Y, ring.Z + 200);
            director = new MissionDirector(content, () => me, null, new Wallet());
            facts = default;
            speed = 0; wanted = false; saveRefusal = null;
            saves = maps = settings = holsters = cleared = 0;
            notices.Clear();
            phone = PhoneHost.Create(null);
            phone.Director = director;
            phone.Content = content;
            phone.Player = () => me;
            phone.Speed = () => speed;
            phone.Wanted = () => wanted;
            phone.Facts = () => facts;
            phone.SaveRefusal = () => saveRefusal;
            phone.QuickSave = () => { saves++; return true; };
            phone.ShowMap = () => maps++;
            phone.ShowSettings = () => settings++;
            phone.Holster = () => holsters++;
            phone.ClearWaypoint = () => cleared++;
            phone.Hour = () => 23.999;
            phone.District = () => "Ledger Heights";
            phone.Notice = (text, bad) => notices.Add(text);
            phone.Begin();
        }

        [TearDown]
        public void Clean()
        {
            phone.Hide();
            Object.DestroyImmediate(phone.gameObject);
            director.Dispose();
            KeyBindings.Set.ResetAll();
        }

        void Choose(string row)
        {
            Assert.IsTrue(phone.Menu.Select(row), $"page {phone.Menu.PageId} has no row {row}: {string.Join(", ", phone.Menu.Page.Rows.Select(r => r.Id))}");
            phone.Press(PhoneKey.Open);
        }

        void Job(string id)
        {
            Assert.IsTrue(phone.Show());
            Choose(PhoneHost.Jobs);
            Choose(id);
            Assert.AreEqual(PhoneHost.JobPage + id, phone.Menu.PageId);
        }

        [Test]
        public void AJobFarAwayIsAGpsTripAndStartsInItsRing()
        {
            Job(Courier);
            Choose(PhoneHost.Go);
            Assert.IsFalse(phone.Open, "taken: the phone goes away");
            Assert.IsNull(director.Mission, "nothing starts away from the ring");
            Assert.AreEqual(Courier, phone.Trip.Taken);
            Assert.AreEqual(1, cleared, "the player's own waypoint gives way");
            var ring = content.Place(content.Catalog.Find(Courier).Start);
            var at = me;
            Assert.AreEqual(ring.X, phone.Goal().Value.X, 1e-6);
            phone.Travel();
            Assert.IsNull(director.Mission);
            Assert.AreEqual(at.X, me.X, "nobody is moved");

            me = ring;
            speed = 14;
            phone.Travel();
            Assert.IsNull(director.Mission, "driving through the ring starts nothing");
            speed = 1;
            phone.Travel();
            Assert.AreEqual(Courier, director.Mission?.Id);
            Assert.IsNull(phone.Trip.Taken);
            Assert.IsNull(phone.Goal(), "the mission's own goal leads from here");
        }

        [Test]
        public void AJobTakenInItsRingStartsAtOnce()
        {
            me = content.Place(content.Catalog.Find(Courier).Start);
            Job(Courier);
            Assert.AreEqual("Start now", phone.Menu.Selected.Label);
            Choose(PhoneHost.Go);
            Assert.AreEqual(Courier, director.Mission?.Id);
            Assert.IsFalse(phone.Open);
        }

        [Test]
        public void WantedTheContactSaysNoAndTheTripWaits()
        {
            wanted = true;
            Job(Courier);
            Choose(PhoneHost.Go);
            Assert.AreEqual(PhoneHost.WantedAnswer, phone.Menu.Message);
            Assert.IsTrue(phone.Menu.MessageBad);
            Assert.IsNull(phone.Trip.Taken);
            wanted = false;
            phone.Press(PhoneKey.Open);
            Assert.AreEqual(Courier, phone.Trip.Taken);

            me = content.Place(content.Catalog.Find(Courier).Start);
            wanted = true;
            notices.Clear();
            phone.Travel();
            phone.Travel();
            Assert.IsNull(director.Mission);
            Assert.AreEqual(1, notices.Count, "said once: " + string.Join(" / ", notices));
            wanted = false;
            facts.Down = true;
            phone.Travel();
            Assert.IsNull(director.Mission, "not while down");
            facts.Down = false;
            phone.Travel();
            Assert.AreEqual(Courier, director.Mission?.Id);
        }

        [Test]
        public void WithAMissionRunningTheOthersWaitAndItCanBeAbandoned()
        {
            me = content.Place(content.Catalog.Find(Courier).Start);
            Assert.IsTrue(director.Interact());
            int cash = director.Wallet;
            Job(Invoice);
            Choose(PhoneHost.Go);
            StringAssert.Contains("Corner Courier", phone.Menu.Message);
            Assert.AreEqual(Courier, director.Mission.Id);
            phone.Press(PhoneKey.Back);
            Assert.AreEqual("running", phone.Menu.Page.Rows.First(r => r.Id == Courier).Note);
            phone.Press(PhoneKey.Back);
            Choose(PhoneHost.Abandon);
            StringAssert.Contains("Corner Courier", phone.Menu.Question);
            Assert.IsNotNull(director.Mission, "it asks first");
            phone.Press(PhoneKey.Back);
            Assert.IsNotNull(director.Mission, "no keeps it");
            Choose(PhoneHost.Abandon);
            phone.Press(PhoneKey.Open);
            Assert.IsNull(director.Mission);
            Assert.AreEqual(cash, director.Wallet);
            Assert.IsTrue(phone.Open);
            Assert.IsFalse(phone.Menu.Page.Rows.Any(r => r.Id == PhoneHost.Abandon), "nothing left to abandon");
            Assert.AreEqual("Pax Reed", phone.Inbox.Messages[0].From);
        }

        [Test]
        public void ATripCanBeCalledOff()
        {
            Assert.AreEqual(JobAnswer.Guide, phone.Call(Courier));
            Job(Courier);
            Choose(PhoneHost.Go);
            Assert.IsNull(phone.Trip.Taken);
            Assert.IsNull(phone.Goal());
            Assert.AreEqual("Take the job", phone.Menu.Page.Rows[0].Label);
        }

        [Test]
        public void SaveMapAndSettings()
        {
            Assert.IsTrue(phone.Show());
            Assert.AreEqual(1, holsters);
            saveRefusal = "Can't save while wanted";
            Choose(PhoneHost.Save);
            Assert.AreEqual(0, saves);
            Assert.AreEqual(saveRefusal, phone.Menu.Message);
            saveRefusal = null;
            Choose(PhoneHost.Save);
            Assert.AreEqual(1, saves);
            Assert.IsTrue(phone.Open);
            Choose(PhoneHost.Map);
            Assert.AreEqual(1, maps);
            Assert.IsFalse(phone.Open, "the map takes its place");
            Assert.IsTrue(phone.Show());
            Choose(PhoneHost.Settings);
            Assert.AreEqual(1, settings);
            Assert.IsFalse(phone.Open);
        }

        [Test]
        public void ItDoesNotOpenInTheMiddleOfAnything()
        {
            var bad = new[]
            {
                new PhoneFacts { Loading = true }, new PhoneFacts { Screen = true }, new PhoneFacts { Held = true }, new PhoneFacts { Down = true },
                new PhoneFacts { Arrest = true }, new PhoneFacts { Entering = true }, new PhoneFacts { Armed = true },
            };
            for (int i = 0; i < bad.Length; i++)
            {
                facts = bad[i];
                Assert.IsFalse(phone.Show(), "state " + i);
            }
            Assert.AreEqual(0, holsters, "a refusal puts no gun away");
            facts = default;
            Assert.IsTrue(phone.Show());
        }

        [Test]
        public void ItsKeysAreFreeAndLeaveTheDriversOwnAlone()
        {
            foreach (PhoneKey k in System.Enum.GetValues(typeof(PhoneKey)))
            {
                Assert.GreaterOrEqual(PhoneKeys.Free(k, false).Count(), 2, k.ToString());
                Assert.GreaterOrEqual(PhoneKeys.Free(k, true).Count(), 1, k + " for one who drives with the arrows");
                Assert.IsFalse(PhoneKeys.Free(k, true).Any(n => n.EndsWith("Arrow")), k.ToString());
            }
            Assert.IsTrue(KeyBindings.Set.Set(Act.Horn, BindingSide.Keys, Chord.Parse("PageUp")));
            CollectionAssert.AreEqual(new[] { "UpArrow" }, PhoneKeys.Free(PhoneKey.Up, false).ToArray(), "a key the player bound stays that action's");
        }

        [Test]
        public void EveryContactHasALineWithoutTheirNameInFront()
        {
            foreach (var m in content.Catalog.Missions)
            {
                string line = PhoneHost.Line(m);
                Assert.IsNotEmpty(line, m.Id);
                StringAssert.DoesNotStartWith(m.Contact.Split(' ')[0] + ":", line);
            }
        }
    }
}
