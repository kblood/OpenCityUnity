using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane U5e: whole entries and exits with the real player, car and <see cref="CarEntry"/> on a flat floor, at 20 to 200 frames
    /// a second: the walk, the fades between the takes, the hand IK and the door as the game plays them. What
    /// <see cref="CarEntryClearanceTests"/> cannot see, it plays the bare takes. The limits are the smoke's.
    /// </summary>
    public class CarEntryRunTests
    {
        GameObject floor, wall, player;
        PlayerCar car;
        CarEntry entry;

        static readonly string[] Cars = { "mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box" };

        /// <summary>The overlap while he sits (every tenth of a second), after CarEntry (-50) wrote the pose. The walk and the takes, every
        /// frame, are in the entry's own log (<see cref="CarEntry.measureOverlap"/>): measuring them here again doubled the test's time.</summary>
        sealed class Watch : MonoBehaviour
        {
            public CarEntry entry;
            public CarOverlapProbe probe;
            public readonly CarOverlapProbe.Result Seated = new CarOverlapProbe.Result();
            float next;

            void LateUpdate()
            {
                if (entry == null || entry.ClipKind != "idle" || Time.time < next) return;
                next = Time.time + 0.1f;
                probe.Sample(Seated, entry.ClipT);
            }
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureDeltaTime = 0f;
            if (car != null) { CarEntry.Unregister(car); if (car.Model != null) Object.Destroy(car.Model.gameObject); Object.Destroy(car.gameObject); }
            foreach (var o in new[] { player, floor, wall }) if (o != null) Object.Destroy(o);
            yield return null;
        }

        static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        static GameObject Box(Vector3 at, Vector3 size)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.position = at;
            box.transform.localScale = size;
            return box;
        }

        /// <summary>Every car and seat once; of its two seats one at 20 and one at 60 frames a second, in turn over the cars.</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator InAndOut([ValueSource(nameof(Cars))] string id, [Values(CarEntry.Driver, CarEntry.Passenger)] string seatId) =>
            Ride(id, seatId, (System.Array.IndexOf(Cars, id) % 2 == 0) == (seatId == CarEntry.Driver) ? 60 : 20);

        /// <summary>Full, because 36 rides, a third of them at 200 measured frames a second, are many minutes.</summary>
        [UnityTest, Timeout(900000), Category("Full")]
        public IEnumerator InAndOutAtEveryRate([ValueSource(nameof(Cars))] string id, [Values(CarEntry.Driver, CarEntry.Passenger)] string seatId, [Values(20, 60, 200)] int fps) => Ride(id, seatId, fps);

        IEnumerator Ride(string id, string seatId, int fps)
        {
            Time.captureDeltaTime = 1f / fps;
            floor = Box(new Vector3(0f, -0.5f, 0f), new Vector3(60f, 1f, 60f));
            car = PlayerCar.Spawn(id, Vector3.up * 0.1f, Quaternion.identity);
            car.AcceptInput = false;
            car.Parked = true;
            CarEntry.Register(car);
            yield return Wait(1.2f);

            var anchors = CarEntryData.Car(id).Seat(seatId);
            float side = seatId == CarEntry.Driver ? 1f : -1f;
            Vector3 at = car.Model.TransformPoint(CarFrame.Point(anchors.entry)) + new Vector3(side * 0.9f, 0f, -1f);
            at.y = 0.02f;
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), at, Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            player.GetComponent<PlayerMotor>().readDevices = false;
            entry = player.AddComponent<CarEntry>();
            entry.readKeys = false;
            entry.measureOverlap = true;
            yield return Wait(0.5f);
            using var probe = new CarOverlapProbe(player.transform, car.Model);
            var watch = player.AddComponent<Watch>();
            watch.entry = entry;
            watch.probe = probe;

            entry.Press();
            yield return null;
            float end = Time.time + 15f;
            while (entry.State != CarEntry.Phase.Seated && entry.State != CarEntry.Phase.OnFoot && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            Assert.AreEqual(seatId, entry.Log.EnterSeat);
            yield return Wait(0.9f);
            if (seatId == CarEntry.Passenger)
            {
                // something stands against the driver's door
                var d = car.Model.TransformPoint(CarFrame.Point(CarEntryData.Car(id).Seat(CarEntry.Driver).exit));
                wall = Box(new Vector3(d.x, 1f, d.z), new Vector3(0.6f, 2f, 2f));
                Physics.SyncTransforms();
                yield return null;
            }
            entry.Press();
            yield return null;
            yield return null;
            Assert.AreEqual(CarEntry.Phase.Exiting, entry.State, entry.Message);
            Assert.AreEqual(seatId, entry.Log.ExitSeat);
            end = Time.time + 10f;
            while (entry.State == CarEntry.Phase.Exiting && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State);

            string name = $"{id} {seatId} {fps} fps";
            var warp = entry.Log.Enter.StartErr;
            Assert.Greater(entry.Log.Enter.Overlap.Frames, 20, name + ": the way in was not measured");
            Assert.Greater(entry.Log.Exit.Overlap.Frames, 20, name + ": the way out was not measured");
            Assert.Greater(watch.Seated.Frames, 4, name + ": sitting was not measured");
            var (take, worst) = new[] { (entry.Log.Enter.Take, entry.Log.Enter.Overlap), ("seated", watch.Seated), (entry.Log.Exit.Take, entry.Log.Exit.Overlap) }.OrderByDescending(x => x.Item2.MaxM).First();
            string worstAt = $"{take} {worst.MaxM * 100f:0.0} cm {worst.Bone} in {worst.Part} at {worst.T:0.000}";
            TestContext.WriteLine($"[run] {name}: worst {worstAt}; hands {entry.Log.HandMaxErrM * 100f:0.00} cm; walk {entry.Log.Walk.MaxM * 100f:0.0} cm {entry.Log.Walk.Bone} in {entry.Log.Walk.Part} at {entry.Log.Walk.T:0.00} s; seat {entry.Log.Enter.SeatErrM * 100f:0.0} cm; hand-back {entry.Log.Exit.HandBackErrM * 100f:0.0} cm; start error ({warp.x * 100f:0.0}, {warp.y * 100f:0.0}, {warp.z * 100f:0.0}) cm");
            foreach (var h in entry.Log.Hands.Where(h => h.MaxErrM > 0.005f)) TestContext.WriteLine($"[run]   {h.Clip} {h.Hand} {h.Contact}: {h.MaxErrM * 100f:0.0} cm at {h.MaxErrT:0.00}, out of reach {h.OutOfReach} of {h.Frames}");
            Assert.LessOrEqual(worst.MaxM, CarEntryRoute.OverlapLimitM, $"{name}: {worstAt}");
            Assert.LessOrEqual(entry.Log.Walk.MaxM, CarEntryRoute.OverlapLimitM, $"{name}: {entry.Log.Walk.Bone} in {entry.Log.Walk.Part} on the walk");
            Assert.LessOrEqual(Mathf.Abs(entry.Log.ApproachEndYawErrDeg), CarEntryRoute.FacingLimitDeg, name + ": facing");
            Assert.GreaterOrEqual(entry.Log.TipMaxM, 0f, name + ": fingertips not measured");
            Assert.LessOrEqual(entry.Log.TipMaxM, CarEntryRoute.TipLimitM, name + ": fingertips on the handle and the lever");
            Assert.LessOrEqual(entry.Log.HandMaxErrM, CarEntryRoute.HandLimitM, name + ": hands");
            Assert.LessOrEqual(entry.Log.Enter.SeatErrM, CarEntryRoute.SeatLimitM, name + ": seat");
            Assert.LessOrEqual(entry.Log.Exit.HandBackErrM, CarEntryRoute.HandBackLimitM, name + ": hand-back");
        }

        /// <summary>The walk to the driver's door, many times over, from 1.9 to 2.4 m off: the prompt comes up there when walking to
        /// the car, and each distance ends the walk in another part of the step. Each start at 60 and at 20 frames a second and as on
        /// a busy PC (16 to 60 ms a frame, every eighth 100 to 250 ms). The smoke's one "live" walk met the bad part of the step only
        /// now and then: the foot in the air jumped ahead as he stopped, the thigh up to 4 cm into the Mote's side.</summary>
        [UnityTest, Timeout(900000), Category("Full")]
        public IEnumerator WalkToTheDoorFromAnyStep([ValueSource(nameof(Cars))] string id) => Walks(id, 60);

        /// <summary>The first nine of those walks (three distances, each at the three rates). Sixty are minutes a car, hence Full; a fault
        /// that only one walk in twenty meets is left to that run.</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator WalkToTheDoor([ValueSource(nameof(Cars))] string id) => Walks(id, 9);

        IEnumerator Walks(string id, int walks)
        {
            Time.captureDeltaTime = 1f / 60f;
            floor = Box(new Vector3(0f, -0.5f, 0f), new Vector3(60f, 1f, 60f));
            car = PlayerCar.Spawn(id, Vector3.up * 0.1f, Quaternion.identity);
            car.AcceptInput = false;
            car.Parked = true;
            CarEntry.Register(car);
            yield return Wait(1.2f);
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(6f, 0.02f, 0f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            var motor = player.GetComponent<PlayerMotor>();
            var feet = player.GetComponentInChildren<FootIK>();
            motor.readDevices = false;
            entry = player.AddComponent<CarEntry>();
            entry.readKeys = false;
            entry.measureOverlap = true;
            yield return Wait(0.5f);

            Vector3 door = CarFrame.Point(CarEntryData.Car(id).Seat(CarEntry.Driver).entry);
            Vector3 from = car.Model.TransformPoint(new Vector3(car.Data.DimensionsM.x * 0.5f + 1.9f, 0f, door.z - 3f)), to = car.Model.TransformPoint(door);
            var random = new System.Random(1214);
            float Between(float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());
            var deep = new List<string>();
            float worst = 0f;
            Vector3 way = to - from, at = from;
            way.y = 0f;
            way.Normalize();
            for (int i = 0; i < walks; i++)
            {
                if (i % 3 == 0) at = to - way * Between(1.9f, 2.4f);
                at.y = 0.02f;
                string rate = i % 3 == 0 ? "60 fps" : i % 3 == 1 ? "20 fps" : "unsteady";
                Time.captureDeltaTime = 1f / 60f;
                motor.Teleport(at, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg);
                feet.ResetFeet();
                yield return Wait(0.5f);
                entry.Press();
                yield return null;
                Assert.AreEqual(CarEntry.Phase.Approach, entry.State, $"walk {i}: {entry.Message}");
                float end = Time.time + 12f, longest = 0f;
                int frames = 0;
                while (entry.State == CarEntry.Phase.Approach && Time.time < end)
                {
                    float dt = i % 3 == 0 ? 1f / 60f : i % 3 == 1 ? 0.05f : random.NextDouble() < 0.12 ? Between(0.1f, 0.25f) : Between(0.016f, 0.06f);
                    longest = Mathf.Max(longest, dt);
                    Time.captureDeltaTime = dt;
                    frames++;
                    yield return null;
                }
                var walk = entry.Log.Walk;
                string line = $"{id} walk {i} from {Vector3.Distance(at, to):0.00} m, {rate}, longest frame {longest * 1000f:0} ms: {frames} frames, {walk.MaxM * 100f:0.0} cm {walk.Bone} in {walk.Part} at {walk.T:0.00} of {entry.Log.ApproachSeconds:0.00} s, end {entry.Log.ApproachEndErrM * 100f:0.0} cm";
                TestContext.WriteLine("[walk] " + line);
                worst = Mathf.Max(worst, walk.MaxM);
                if (walk.MaxM > CarEntryRoute.OverlapLimitM) deep.Add(line);
                Assert.AreEqual(CarEntry.Phase.Entering, entry.State, line);
                Time.captureDeltaTime = 1f / 60f;
                entry.Cancel();
                yield return Wait(0.5f);
            }
            TestContext.WriteLine($"[walk] {id}: worst {worst * 100f:0.0} cm of {walks} walks, {deep.Count} over the limit");
            Assert.IsEmpty(deep, string.Join("\n", deep));
        }
    }
}
