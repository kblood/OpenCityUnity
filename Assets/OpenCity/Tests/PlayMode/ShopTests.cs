using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.PlayerState;
using GameSystems.Shops;
using GameSystems.Vehicles;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.MissionCars;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane respray-shop (BACKLOG 55, 62, 67): Slant Motor Works' bay and Wren Corner Market's counter on the dialog kit, without a city.
    /// A car stopped in the bay opens the garage; the repair takes a shot-up car (smoke, dents, a burst tyre) back to new; a respray out of
    /// the police's sight breaks their description (the real wanted level's) and clears the stars; seen, the garage refuses; the money is
    /// checked; the counter sells first aid and a vest by the keyboard and is shut while wanted. Silent, no window.
    /// </summary>
    public class ShopTests
    {
        readonly List<Object> made = new List<Object>();
        GameObject ground, cameraObject;
        Keyboard keyboard;
        CarWrecks wrecks;
        ShopHost host;
        Wallet wallet;
        Vitals vitals;
        WantedLevel level;
        PlayerCar car;
        bool held, seen;
        Vector3 player;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        static readonly WantedPoint Bay = new WantedPoint(ShopHost.BayX, 0, ShopHost.BayZ);

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            keyboard = InputSystem.AddDevice<Keyboard>();
            EntryClaims.Reset();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, -1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            cameraObject.transform.SetPositionAndRotation(Engine(ShopHost.BayX, 6, ShopHost.BayZ + 14), Quaternion.Euler(18f, 180f, 0f));
            wrecks = new GameObject("Car wrecks").AddComponent<CarWrecks>();
            wrecks.View = cam;
            made.Add(wrecks.gameObject);
            wallet = new Wallet();
            vitals = new Vitals();
            level = new WantedLevel();
            held = seen = false;
            player = Engine(0, 0, 0);
            host = ShopHost.Create(null);
            made.Add(host.gameObject);
            host.Wallet = wallet;
            host.Vitals = vitals;
            host.Car = () => car;
            host.OnFoot = () => car == null;
            host.Player = () => car != null ? car.Model.position : player;
            host.Stars = () => level.Stars;
            host.Seen = () => seen;
            host.Matches = c => level.Matches(Describe(c), null);
            host.LoseTrail = level.Clear;
            host.Hold = on => held = on;
            host.Held = () => held;
            host.Repaired = wrecks.Repaired;
            host.Build();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            foreach (var o in made)
            {
                if (o == null) continue;
                if (o is PlayerCar c) { CarEntry.Unregister(c); Object.Destroy(c.gameObject); }
                else Object.Destroy(o);
            }
            made.Clear();
            car = null;
            foreach (var fx in Object.FindObjectsByType<CarFireEffects>(FindObjectsSortMode.None)) Object.Destroy(fx.gameObject);
            foreach (var a in Object.FindObjectsByType<CarFireAudio>(FindObjectsSortMode.None)) Object.Destroy(a.gameObject);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
        }

        static Vector3 Engine(double x, double y, double z) => new Vector3((float)-x, (float)y, (float)z);

        static VehicleDescription Describe(PlayerCar c) => c == null ? null : VehicleDescription.Of("car-" + c.GetInstanceID(), c.Data.Id, c.Data.Name, c.Paint);

        /// <summary>A car standing in the bay, along the street.</summary>
        IEnumerator CarInTheBay(string id = "mote_hatch")
        {
            var c = PlayerCar.Spawn(id, Engine(ShopHost.BayX, 0.1, ShopHost.BayZ), Quaternion.Euler(0f, 90f, 0f));
            CarVehicleLeg.Park(c);
            CarEntry.Register(c);
            made.Add(c);
            yield return Seconds(0.3f);
            Assert.IsTrue(host.InBay(c), "the car stands in the bay");
            car = c;
        }

        static void Silent()
        {
            foreach (var s in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None)) s.mute = true;
        }

        static IEnumerator Seconds(float s)
        {
            for (int i = Mathf.CeilToInt(s * 60f); i > 0; i--) { Silent(); yield return null; }
        }

        static IEnumerator Until(Func<bool> done, float seconds, Func<string> what)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !done(); i--) { Silent(); yield return null; }
            Assert.IsTrue(done(), what());
        }

        void Keys(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

        IEnumerator Tap(Key key)
        {
            Keys(key);
            yield return null;
            yield return null;
            Keys();
            yield return null;
        }

        string Where => FormattableString.Invariant($"open {host.Screen.Open} ({host.Showing}), working {host.Working}, latched {host.Latched}, message '{host.Screen.Dialog?.Message}', stars {level.Stars}, seen {seen}, cash {wallet.Cash}, paint {car?.Paint}, damaged {ShopHost.Damaged(car)}");

        /// <summary>The car is shot up: smoke from the engine bay, dents from the rounds, a burst front tyre.</summary>
        IEnumerator ShootUp()
        {
            Physics.SyncTransforms();
            Vector3 bonnet = car.Model.TransformPoint(0f, car.Data.DimensionsM.y * 0.6f, car.Data.DimensionsM.z * 0.45f);
            for (int i = 0; i < 5; i++) { Assert.IsTrue(wrecks.Hit(bonnet, 0.105, true), "a round hits the bonnet"); yield return Seconds(0.1f); }
            car.Tyres.Spiked(0);
            car.Dents.Hit(new DentHit { LocalPoint = car.Rig.LocalModelPoint(bonnet), Damage = 0.06 });
            yield return null;
            yield return Seconds(0.5f);
        }

        IEnumerator Buy(string id)
        {
            Assert.IsTrue(host.Screen.Select(id), $"the row {id}: {Where}");
            Assert.AreEqual(ShopResult.Confirm, host.Screen.Press("accept"), "Enter asks first: " + Where);
            StringAssert.Contains("?", host.Screen.Dialog.Question);
            yield return null;
            Assert.AreEqual(ShopResult.Bought, host.Screen.Press("accept"), "Enter again buys: " + Where);
        }

        /// <summary>The parked-car fill keeps the kerb in front of Slant's bay and the run-up east of it free (a parked car there
        /// would block the way in).</summary>
        [Test]
        public void SlantsKerbIsKeptFreeOfParkedCars()
        {
            var circles = new List<Vector3>(ShopHost.ParkingReserved());
            bool Free(double x, double z) => circles.Exists(c => (c.x - x) * (c.x - x) + (c.y - z) * (c.y - z) < c.z * c.z);
            for (double x = ShopHost.BayX - 6; x <= ShopHost.BayX + 24; x += 1)
                Assert.IsTrue(Free(x, 126.4), FormattableString.Invariant($"the kerb lane at JS ({x:0}, 126.4) is kept free"));
        }

        [UnityTest]
        public IEnumerator TheRepairTakesAShotUpCarBackToNew()
        {
            yield return CarInTheBay();
            host.enabled = false; // shot up first, then stopped in the bay
            yield return ShootUp();
            host.enabled = true;
            TestContext.WriteLine(FormattableString.Invariant($"shot up: {car.Burn.Stage}, health {car.Burn.State.Health:0.00}, engine {car.Burn.State.Engine:0.00}, tyre {car.Tyres.Condition(0)}, dent {car.Dents.MaxDisplacementM:0.000} m, panes {car.Dents.CrackedPanes}, parts {car.Parts.Opened}/{car.Parts.Cracked}/{car.Parts.Detached}"));
            Assert.AreNotEqual(EngineStage.Clean, car.Burn.Stage, "the engine bay smokes");
            Assert.AreNotEqual(TireCondition.Intact, car.Tyres.Condition(0), "the front tyre is burst");
            Assert.Greater(car.Dents.MaxDisplacementM, 0.003, "the body is dented");
            Assert.IsTrue(ShopHost.Damaged(car));

            yield return Until(() => host.Screen.Open, 2f, () => "stopped in the bay, the garage opens: " + Where);
            Assert.AreEqual(ShopHost.Kind.Garage, host.Showing);
            Assert.IsTrue(held, "the dialog takes the controls");
            Assert.AreEqual(1f, Time.timeScale, "but not the world");
            Assert.AreEqual(ShopHost.GarageName.ToUpperInvariant(), host.Screen.Dialog.Title);
            var repair = host.Screen.Dialog.Items[0];
            Assert.AreEqual(GarageRules.RepairId, repair.Id);
            Assert.AreEqual(90, repair.Price);
            Assert.IsNull(host.Screen.Dialog.Why(repair), "a damaged car can be repaired");
            string paint = car.Paint;
            int cash = wallet.Cash;
            yield return Buy(GarageRules.RepairId);
            Assert.IsFalse(host.Screen.Open, "the dialog shuts for the work");
            Assert.IsTrue(host.Working);
            yield return Until(() => host.Fade > 0.99f, 1f, () => "the fade: " + Where);
            yield return Until(() => !host.Working, 4f, () => "the work is done: " + Where);
            Assert.IsFalse(held, "the controls are back");
            Assert.AreEqual(cash - GarageRules.RepairPrice, wallet.Cash, "$90");
            Assert.AreEqual(EngineStage.Clean, car.Burn.Stage, "no smoke");
            Assert.AreEqual(1.0, car.Burn.State.Health, 1e-9);
            Assert.AreEqual(0.0, car.Burn.State.Engine, 1e-9);
            Assert.IsFalse(car.Burn.Leaking);
            for (int i = 0; i < 4; i++) Assert.AreEqual(TireCondition.Intact, car.Tyres.Condition(i), $"tyre {i} renewed");
            Assert.AreEqual(0.0, car.Dents.MaxDisplacementM, "the dents are out");
            Assert.AreEqual(0, car.Dents.CrackedPanes + car.Dents.BrokenLamps, "glass and lamps whole");
            Assert.AreEqual(0, car.Parts.Opened + car.Parts.Cracked + car.Parts.Detached, "panels on and shut");
            Assert.IsFalse(ShopHost.Damaged(car));
            Assert.AreEqual(paint, car.Paint, "a repair keeps the paint");
            Assert.IsTrue(car.Running);
            Assert.AreEqual(1, host.Repairs);
            Assert.AreEqual(ShopHost.RepairedBanner, host.Banner);
            // left, the bay does not open it again until the car has gone; E does
            yield return Seconds(1f);
            Assert.IsFalse(host.Screen.Open, "not again while it stands there");
            Assert.AreEqual(ShopHost.GaragePrompt, host.PromptNow);
            yield return Tap(Key.E);
            Assert.IsTrue(host.Screen.Open, "E in the bay opens it again");
            Assert.AreEqual(GarageRules.NothingToFix, host.Screen.Dialog.Why(host.Screen.Dialog.Items[0]), "nothing to fix now");
            yield return Tap(Key.Escape);
            Assert.IsFalse(host.Screen.Open, "Esc leaves");
            Assert.IsFalse(held);
        }

        [UnityTest]
        public IEnumerator AResprayOutOfSightLosesThePolice()
        {
            yield return CarInTheBay();
            level.Witnessed(Crimes.Carjack, Bay, Time.time, atLeastStars: 2, officer: "test-officer");
            level.Identify("test-officer", Bay, Describe(car), null, null, Time.time);
            Assert.GreaterOrEqual(level.Stars, 2);
            Assert.IsTrue(level.Matches(Describe(car), null), "the police know the car");
            seen = false;
            yield return Until(() => host.Screen.Open, 2f, () => "the garage opens: " + Where);
            var brick = GarageRules.Paints[4];
            Assert.AreEqual("Brick", brick.Name);
            var row = host.Screen.Dialog.Items[1 + 4];
            Assert.AreEqual(brick.Id, row.Id);
            StringAssert.Contains("loses the police", row.Note);
            string was = car.Paint;
            int cash = wallet.Cash;
            yield return Buy(brick.Id);
            yield return Until(() => !host.Working, 4f, () => "the work is done: " + Where);
            Assert.AreEqual(brick.Hex, car.Paint, "the new paint");
            Assert.AreNotEqual(was, car.Paint);
            Assert.IsTrue(host.LastBrokeDescription, "the paint broke the police's description of the car");
            Assert.AreEqual(0, level.Stars, "the stars are gone");
            Assert.IsTrue(host.LastLostPolice);
            Assert.AreEqual(cash - GarageRules.ResprayPrice, wallet.Cash, "$120");
            Assert.AreEqual(1, host.Resprays);
            Assert.AreEqual(ShopHost.LostBanner, host.Banner);
        }

        [UnityTest]
        public IEnumerator WithTheCopsWatchingTheGarageRefuses()
        {
            yield return CarInTheBay();
            level.Witnessed(Crimes.Carjack, Bay, Time.time, atLeastStars: 2, officer: "test-officer");
            seen = true;
            yield return Until(() => host.Screen.Open, 2f, () => "the garage opens: " + Where);
            foreach (var item in host.Screen.Dialog.Items)
                if (!item.Leave) Assert.AreEqual(GarageRules.CopsWatching, host.Screen.Dialog.Why(item), item.Id);
            string paint = car.Paint;
            int cash = wallet.Cash, stars = level.Stars;
            Assert.IsTrue(host.Screen.Select(GarageRules.Paints[0].Id));
            Assert.AreEqual(ShopResult.Refused, host.Screen.Press("accept"));
            Assert.AreEqual(GarageRules.CopsWatching, host.Screen.Dialog.Message);
            Assert.IsTrue(host.Screen.Open, "the dialog stays");
            Assert.IsFalse(host.Working);
            Assert.AreEqual(paint, car.Paint);
            Assert.AreEqual(cash, wallet.Cash);
            Assert.AreEqual(stars, level.Stars);
            // out of their sight, the same dialog offers it
            seen = false;
            yield return null;
            Assert.IsNull(host.Screen.Dialog.Why(host.Screen.Dialog.Selected), "unseen: it can be had");
        }

        [UnityTest]
        public IEnumerator TheMoneyIsChecked()
        {
            wallet.Restore(50);
            yield return CarInTheBay();
            car.Tyres.Spiked(1);
            yield return Until(() => host.Screen.Open, 2f, () => "the garage opens: " + Where);
            foreach (var item in host.Screen.Dialog.Items)
                if (!item.Leave) Assert.AreEqual(ShopDialog.NoCash, host.Screen.Dialog.Why(item), item.Id);
            Assert.IsTrue(host.Screen.Select(GarageRules.RepairId));
            Assert.AreEqual(ShopResult.Refused, host.Screen.Press("accept"));
            Assert.AreEqual(ShopDialog.NoCash, host.Screen.Dialog.Message);
            Assert.AreEqual(50, wallet.Cash);
            Assert.AreNotEqual(TireCondition.Intact, car.Tyres.Condition(1), "nothing done");
            // enough now (a payout while it is open): the row says so and the repair goes through
            wallet.Credit(100);
            yield return null;
            Assert.IsNull(host.Screen.Dialog.Why(host.Screen.Dialog.Selected));
            yield return Buy(GarageRules.RepairId);
            yield return Until(() => !host.Working, 4f, () => "the work is done: " + Where);
            Assert.AreEqual(60, wallet.Cash);
            Assert.AreEqual(TireCondition.Intact, car.Tyres.Condition(1));
        }

        [UnityTest]
        public IEnumerator TheCounterSellsByTheKeysAndShutsWhileWanted()
        {
            car = null;
            player = Engine(ShopHost.DoorX, 0, ShopHost.DoorZ - 0.8);
            wallet.Restore(90);
            vitals.Damage(120, "test");
            double armour = vitals.Armour, health = vitals.Health;
            yield return null;
            Assert.IsTrue(host.AtDoor());
            Assert.AreEqual(ShopHost.CounterPrompt, host.PromptNow);
            yield return Tap(Key.E);
            Assert.IsTrue(host.Screen.Open, "E at the door opens the counter: " + Where);
            Assert.AreEqual(ShopHost.Kind.Counter, host.Showing);
            Assert.IsTrue(held);
            Assert.AreEqual(1f, Time.timeScale);
            var d = host.Screen.Dialog;
            Assert.AreEqual(CounterRules.FirstAidId, d.Items[0].Id);
            Assert.AreEqual(25, d.Items[0].Price);
            Assert.AreEqual(CounterRules.VestId, d.Items[1].Id);
            Assert.AreEqual(60, d.Items[1].Price);
            Assert.AreEqual(ShopDialog.LeaveId, d.Items[2].Id);
            // first aid: Enter, Enter
            Assert.AreEqual(0, d.Index);
            yield return Tap(Key.Enter);
            Assert.AreEqual(ShopPhase.Confirming, d.Phase, Where);
            yield return Tap(Key.Enter);
            Assert.AreEqual(Math.Min(vitals.MaxHealth, health + 50), vitals.Health, 1e-9, "+50 health");
            Assert.Greater(vitals.Health, health);
            Assert.AreEqual(65, wallet.Cash);
            Assert.IsTrue(host.Screen.Open, "the counter stays open");
            // the vest: down, Enter, Enter
            yield return Tap(Key.DownArrow);
            Assert.AreEqual(1, d.Index);
            yield return Tap(Key.Enter);
            yield return Tap(Key.Enter);
            Assert.AreEqual(vitals.MaxArmour, vitals.Armour, 1e-9, "full armour");
            Assert.Greater(vitals.Armour, armour);
            Assert.AreEqual(5, wallet.Cash);
            Assert.AreEqual(2, host.CounterSales);
            // more first aid with $5: can't afford
            yield return Tap(Key.UpArrow);
            Assert.AreEqual(ShopDialog.NoCash, d.Why(d.Selected));
            yield return Tap(Key.Enter);
            Assert.AreEqual(ShopDialog.NoCash, d.Message);
            Assert.AreEqual(5, wallet.Cash);
            yield return Tap(Key.Escape);
            Assert.IsFalse(host.Screen.Open, "Esc leaves");
            Assert.IsFalse(held);
            // wanted: shut
            wallet.Restore(200);
            level.Witnessed(Crimes.Carjack, new WantedPoint(ShopHost.DoorX, 0, ShopHost.DoorZ), Time.time, atLeastStars: 1, officer: "test-officer");
            yield return Seconds(0.1f);
            Assert.AreEqual(ShopHost.CounterShut, host.PromptNow);
            yield return Tap(Key.E);
            Assert.IsFalse(host.Screen.Open, "the counter is shut while he is wanted");
            Assert.IsTrue(host.OpenCounter());
            foreach (var item in host.Screen.Dialog.Items)
                if (!item.Leave) Assert.AreEqual(CounterRules.Closed, host.Screen.Dialog.Why(item), item.Id);
            host.Screen.Hide();
        }
    }
}
