using System.Collections;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane doors-passengers (BACKLOG 44, 45) with the real player and car on a flat floor: E opens and shuts the bonnet and a door
    /// (CarPanelUse, CarPanels), F through a door opened by hand, driving off fast swings open panels shut; Shift+F into a rear seat
    /// (a two-seater's passenger seat) and out again; out of a car lying on its side through the side that faces up.
    /// </summary>
    public class CarDoorsPassengersTests
    {
        GameObject floor, player;
        PlayerCar car;
        CarEntry entry;
        CarPanelUse panels;

        /// <summary>The door as drawn (after CarEntry's and CarPanels' LateUpdate) early in the enter take: its least opening.</summary>
        [DefaultExecutionOrder(1000)]
        sealed class DoorWatch : MonoBehaviour
        {
            public CarEntry entry;
            public Transform door;
            public Quaternion closed;
            public float Least = 999f;

            void LateUpdate()
            {
                if (entry.State == CarEntry.Phase.Entering && entry.ClipT < 1.2f) Least = Mathf.Min(Least, Turned(door, closed));
            }
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureDeltaTime = 0f;
            if (car != null) { CarEntry.Unregister(car); if (car.Model != null) Object.Destroy(car.Model.gameObject); Object.Destroy(car.gameObject); }
            foreach (var o in new[] { player, floor }) if (o != null) Object.Destroy(o);
            yield return null;
        }

        static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        IEnumerator Setup(string id, Vector3 playerAt)
        {
            Time.captureDeltaTime = 1f / 60f;
            floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(60f, 1f, 60f);
            car = PlayerCar.Spawn(id, Vector3.up * 0.1f, Quaternion.identity);
            car.AcceptInput = false;
            car.Parked = true;
            car.Running = false;
            CarEntry.Register(car);
            yield return Wait(1.2f);
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), playerAt, Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            player.GetComponent<PlayerMotor>().readDevices = false;
            entry = player.AddComponent<CarEntry>();
            entry.readKeys = false;
            panels = player.AddComponent<CarPanelUse>();
            panels.readKeys = false;
            yield return Wait(0.5f);
        }

        /// <summary>Feet at a panel's anchor (on the floor).</summary>
        void StandAt(string panelId)
        {
            var set = CarPanels.Layout(car.Data.Id);
            var p = set.Find(panelId);
            Assert.IsNotNull(p, $"{car.Data.Id} has a {panelId}");
            Vector3 at = CarPanels.World(car, p.Anchor);
            at.y = 0.02f;
            Vector3 toCar = car.Model.position - at;
            toCar.y = 0f;
            player.GetComponent<PlayerMotor>().Teleport(at, Mathf.Atan2(toCar.x, toCar.z) * Mathf.Rad2Deg);
        }

        static float Turned(Transform node, Quaternion closed) => Quaternion.Angle(node.localRotation, closed);

        [UnityTest, Timeout(300000)]
        public IEnumerator EOpensAndShutsTheBonnetAndADoor([Values("mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box")] string id)
        {
            yield return Setup(id, new Vector3(5f, 0.02f, 0f));
            var data = CarEntryData.Car(id);
            var hoodData = System.Array.Find(data.panels, p => p.kind == "hood");
            Assert.IsNotNull(hoodData, "a bonnet");
            var hood = CarEntry.FindDeep(car.Model, hoodData.node);
            Quaternion hoodClosed = hood.localRotation;

            StandAt(hoodData.id);
            yield return Wait(0.3f);
            Assert.AreEqual("E  Open hood", panels.Prompt, $"at the nose of {id}");
            panels.Press();
            yield return Wait(Mathf.Max(0.5f, hoodData.openSeconds) + 0.5f);
            var worked = CarPanels.Find(car);
            Assert.IsNotNull(worked);
            Assert.Greater(worked.Shown(hoodData.id), 0.95f, "the bonnet is open");
            Assert.AreEqual(Mathf.Abs(hoodData.openAngle) * Mathf.Rad2Deg, Turned(hood, hoodClosed), 3f, "the bonnet turned its whole angle");
            Assert.AreEqual("E  Close hood", panels.Prompt);

            // the driver's door: open by hand, then F gets in through it and it ends shut
            var doorData = System.Array.Find(data.panels, p => p.id == "door_fl");
            var door = CarEntry.FindDeep(car.Model, doorData.node);
            Quaternion doorClosed = door.localRotation;
            StandAt("door_fl");
            yield return Wait(0.3f);
            Assert.AreEqual("E  Open door", panels.Prompt);
            panels.Press();
            yield return Wait(doorData.openSeconds + 0.5f);
            Assert.Greater(worked.Shown("door_fl"), 0.95f, "the door is open");
            float open = Turned(door, doorClosed);
            Assert.AreEqual(Mathf.Abs(doorData.openAngle) * Mathf.Rad2Deg, open, 3f, "the door turned its whole angle");

            var watch = player.AddComponent<DoorWatch>();
            watch.entry = entry;
            watch.door = door;
            watch.closed = doorClosed;
            entry.Press();
            yield return null;
            float end = Time.time + 15f;
            while (entry.State != CarEntry.Phase.Seated && entry.State != CarEntry.Phase.OnFoot && Time.time < end) yield return null;
            float least = watch.Least;
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            Assert.Greater(least, open * 0.6f, "the take did not slam the open door before swinging it open again");
            yield return Wait(1f);
            Assert.Less(Turned(door, doorClosed), 1f, "seated, the door is shut");
            Assert.AreEqual(0f, worked.Shown("door_fl"), 0.02f, "and the panels know it");
            Assert.Greater(worked.Shown(hoodData.id), 0.95f, "the bonnet stays open while parked");
            Assert.IsNull(panels.Prompt, "no E prompt from the driver's seat");

            // driving off fast swings the bonnet shut
            car.Parked = false;
            var body = car.Rig.Body;
            end = Time.time + 3f;
            while (Time.time < end && worked.Shown(hoodData.id) > 0.01f)
            {
                body.linearVelocity = car.Model.forward * 8f;
                yield return null;
            }
            Assert.Less(worked.Shown(hoodData.id), 0.01f, "the bonnet swung shut at speed");
            Assert.GreaterOrEqual(worked.Set.Slammed, 1, "counted as slammed");
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator ShiftFTakesARearSeatAndFGetsOut([Values("mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon")] string id, [Values("rear-left", "rear-right")] string seatId)
        {
            var data = CarEntryData.Car(id);
            var seat = data.Seat(seatId);
            float side = seat.side < 0 ? 1f : -1f; // Unity +X is the driver's side
            yield return Setup(id, new Vector3(0f, 0.02f, -8f));
            Vector3 at = car.Model.TransformPoint(CarFrame.Point(seat.entry)) + new Vector3(side * 0.6f, 0f, -0.6f);
            at.y = 0.02f;
            player.GetComponent<PlayerMotor>().Teleport(at, 0f);
            yield return Wait(0.4f);
            StringAssert.Contains(CarEntry.BackSeatPrompt, entry.Prompt ?? "", "Shift+F offers the back seat");

            entry.PressRide();
            yield return null;
            float mostDoor = 0f, end = Time.time + 15f;
            while (entry.State != CarEntry.Phase.Seated && entry.State != CarEntry.Phase.OnFoot && Time.time < end)
            {
                mostDoor = Mathf.Max(mostDoor, entry.DoorFraction);
                yield return null;
            }
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            Assert.IsTrue(entry.Riding, "a passenger");
            Assert.AreEqual(seatId, entry.ClaimSeat.id);
            Assert.Greater(mostDoor, 0.5f, $"the seat's own door ({seat.door}) opened");
            Assert.IsFalse(car.AcceptInput, "a passenger does not drive");
            Assert.IsFalse(car.Running, "nor start the engine");
            yield return Wait(0.6f);
            TestContext.WriteLine($"[ride] {id} {seatId}: seat {entry.Log.Enter.SeatErrM * 100f:0.0} cm, hands {entry.Log.HandMaxErrM * 100f:0.0} cm");
            Assert.LessOrEqual(entry.Log.Enter.SeatErrM, CarEntryRoute.SeatLimitM, "hips on the rear seat");
            Vector3 hips = player.GetComponent<PlayerMotor>().Animator.GetBoneTransform(HumanBodyBones.Hips).position;
            Vector3 local = car.Model.InverseTransformPoint(hips);
            Assert.Less(local.z, CarFrame.Point(data.Seat(CarEntry.Driver).anchors.seat).z - 0.4f, "behind the front seats");
            Assert.AreEqual(Mathf.Sign(side), Mathf.Sign(local.x), "on its own side");

            entry.Press();
            yield return null;
            yield return null;
            Assert.AreEqual(CarEntry.Phase.Exiting, entry.State, entry.Message);
            end = Time.time + 10f;
            while (entry.State == CarEntry.Phase.Exiting && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State);
            Assert.IsFalse(entry.Riding);
            Assert.AreEqual(seatId, entry.Log.ExitSeat);
            TestContext.WriteLine($"[ride] {id} {seatId}: hand-back {entry.Log.Exit.HandBackErrM * 100f:0.0} cm");
            Assert.LessOrEqual(entry.Log.Exit.HandBackErrM, CarEntryRoute.HandBackLimitM, "hand-back");
            Vector3 feet = car.Model.InverseTransformPoint(player.transform.position);
            Assert.Greater(Mathf.Abs(feet.x), car.Data.DimensionsM.x * 0.5f, "standing beside the car");
        }

        /// <summary>BACKLOG 24's two-seaters (no back seat): Shift+F at the passenger's door takes the passenger seat as a rider, F gets out.</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator ShiftFTakesTheFrontSeatOfATwoSeater([Values("skarv_gt", "tolvan_box")] string id)
        {
            var data = CarEntryData.Car(id);
            var seat = data.Seat(CarEntry.Passenger);
            Assert.IsNull(System.Array.Find(data.seats, s => s.role == CarEntry.Rear), $"{id} has no back seat");
            yield return Setup(id, new Vector3(0f, 0.02f, -8f));
            Vector3 at = car.Model.TransformPoint(CarFrame.Point(seat.entry)) + new Vector3(-0.6f, 0f, -0.6f); // Unity -X: the passenger's side
            at.y = 0.02f;
            player.GetComponent<PlayerMotor>().Teleport(at, 0f);
            yield return Wait(0.4f);
            StringAssert.Contains(CarEntry.PassengerPrompt, entry.Prompt ?? "", "Shift+F offers the passenger seat");

            entry.PressRide();
            yield return null;
            float end = Time.time + 15f;
            while (entry.State != CarEntry.Phase.Seated && entry.State != CarEntry.Phase.OnFoot && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            Assert.IsTrue(entry.Riding, "a passenger");
            Assert.AreEqual(CarEntry.Passenger, entry.ClaimSeat.id);
            Assert.IsFalse(car.AcceptInput, "a passenger does not drive");
            yield return Wait(0.6f);
            TestContext.WriteLine($"[ride] {id} front-passenger: seat {entry.Log.Enter.SeatErrM * 100f:0.0} cm");
            Assert.LessOrEqual(entry.Log.Enter.SeatErrM, CarEntryRoute.SeatLimitM, "hips on the passenger seat");

            entry.Press();
            yield return null;
            yield return null;
            Assert.AreEqual(CarEntry.Phase.Exiting, entry.State, entry.Message);
            end = Time.time + 10f;
            while (entry.State == CarEntry.Phase.Exiting && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State);
            Assert.AreEqual(CarEntry.Passenger, entry.Log.ExitSeat);
            Vector3 feet = car.Model.InverseTransformPoint(player.transform.position);
            Assert.Greater(Mathf.Abs(feet.x), car.Data.DimensionsM.x * 0.5f, "standing beside the car");
        }

        /// <summary>The back seat's own door blocked (a wall against it): F slides across to the other side's door, as the browser.</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator ABlockedBackDoorSlidesAcross([Values("mote_hatch", "halden_suv", "linden_saloon")] string id)
        {
            var data = CarEntryData.Car(id);
            var seat = data.Seat("rear-left");
            yield return Setup(id, new Vector3(0f, 0.02f, -8f));
            Vector3 at = car.Model.TransformPoint(CarFrame.Point(seat.entry)) + new Vector3(0.6f, 0f, -0.6f);
            at.y = 0.02f;
            player.GetComponent<PlayerMotor>().Teleport(at, 0f);
            yield return Wait(0.4f);
            entry.PressRide();
            yield return null;
            float end = Time.time + 15f;
            while (entry.State != CarEntry.Phase.Seated && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            Assert.AreEqual("rear-left", entry.ClaimSeat.id);
            yield return Wait(0.5f);
            // a wall along the whole driver's side
            float x = car.Model.TransformPoint(CarFrame.Point(seat.exit)).x;
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.position = new Vector3(x, 1f, 0f);
            wall.transform.localScale = new Vector3(0.4f, 2f, 8f);
            Physics.SyncTransforms();
            yield return null;
            entry.Press();
            yield return null;
            yield return null;
            Assert.AreEqual(CarEntry.Phase.Exiting, entry.State, entry.Message);
            Assert.AreEqual(1, data.Seat(entry.Log.ExitSeat).side, $"out on the far side (through {entry.Log.ExitSeat})");
            end = Time.time + 10f;
            while (entry.State == CarEntry.Phase.Exiting && Time.time < end) yield return null;
            Object.Destroy(wall);
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State);
            TestContext.WriteLine($"[ride] {id} rear-left blocked: out through {entry.Log.ExitSeat}, hand-back {entry.Log.Exit.HandBackErrM * 100f:0.0} cm");
            Assert.LessOrEqual(entry.Log.Exit.HandBackErrM, CarEntryRoute.HandBackLimitM, "hand-back");
            Assert.Less(player.transform.position.x, car.Model.position.x - car.Data.DimensionsM.x * 0.5f, "standing on the far side");
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator OutOfACarOnItsSideThroughTheTopSide([Values("mote_hatch", "halden_suv", "linden_saloon")] string id, [Values(90f, -90f)] float roll)
        {
            var data = CarEntryData.Car(id);
            yield return Setup(id, new Vector3(0f, 0.02f, -8f));
            Vector3 at = car.Model.TransformPoint(CarFrame.Point(data.Seat(CarEntry.Driver).entry)) + new Vector3(0.6f, 0f, -0.6f);
            at.y = 0.02f;
            player.GetComponent<PlayerMotor>().Teleport(at, 0f);
            yield return Wait(0.3f);
            entry.Press();
            yield return null;
            float end = Time.time + 15f;
            while (entry.State != CarEntry.Phase.Seated && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            yield return Wait(0.5f);

            // on its flank, held there
            float width = car.Data.DimensionsM.x;
            var q = Quaternion.Euler(0f, 0f, roll);
            car.Place(new Vector3(0f, width * 0.5f + 0.05f, 0f), q);
            car.Rig.Body.isKinematic = true;
            yield return Wait(0.3f);
            Assert.Less(car.Model.up.y, CarEntry.UprightY, "tipped");
            entry.Press();
            yield return null;
            yield return null;
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State, entry.Message);
            // roll +90 turns the car's right (+X) up, -90 its left
            int up = roll > 0f ? 1 : 0;
            Assert.AreEqual(up, entry.EscapeSide, "out through the side facing up");
            Assert.AreEqual(1, entry.Escapes);
            yield return Wait(0.5f);
            Vector3 feet = player.transform.position;
            Assert.Less(Mathf.Abs(feet.y), 0.2f, "on the ground");
            Vector3 centre = car.Model.TransformPoint(0f, car.Data.DimensionsM.y * 0.5f, 0f);
            Vector2 flat = new Vector2(feet.x - centre.x, feet.z - centre.z);
            Assert.Greater(flat.magnitude, car.Data.DimensionsM.y * 0.5f, "clear of the car");
            Assert.AreEqual(-Mathf.Sign(roll), Mathf.Sign(feet.x - centre.x), "on the roof's side, where the top side drops");
            car.Rig.Body.isKinematic = false;
        }
    }
}
