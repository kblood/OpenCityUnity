using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenCity.EditorTools.Characters;
using OpenCity.Vehicles;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane U5e: the car entry data (Resources/CarEntry/&lt;id&gt;.json from tools/vehicles/export-entry.mjs) against the imported
    /// car models, and the shape of the vehicle clips' sidecar (Resources/player-vehicles.json from
    /// tools/character/bake-vehicle-clips.mjs). Both files are read into the test-local types of <see cref="EntryTestData"/>,
    /// not the runtime's loader, so these tests build without the runtime side.
    /// </summary>
    public class CarEntryDataTests
    {
        static string[] Cars() => CarCatalog.Slice;

        [Test]
        public void CarEntryFilesLoad([ValueSource(nameof(Cars))] string id)
        {
            var car = EntryTestData.Car(id);
            Assert.AreEqual(id, car.id);
            Assert.AreEqual(40, car.source?.commit?.Length ?? 0, "source.commit: the pinned GameSystems commit");
            Assert.AreEqual(2.45f, car.entryRange, 1e-4f, "browser nearestEntry range");
            CollectionAssert.AreEquivalent(new[] { "handle", "innerHandle" }, car.doorMounted);
            Assert.IsNotEmpty(car.doors, "doors");
            foreach (var d in car.doors)
            {
                Assert.IsFalse(string.IsNullOrEmpty(d.node), $"{d.id} node");
                Assert.AreEqual(3, d.pivot?.Length ?? 0, $"{d.id} pivot");
                CollectionAssert.AreEqual(new[] { 0f, 1f, 0f }, d.axis, $"{d.id} hinge axis");
                Assert.Greater(Mathf.Abs(d.openAngle), 0.5f, $"{d.id} openAngle");
                Assert.Greater(d.openSeconds, 0f, $"{d.id} openSeconds");
            }
            Assert.GreaterOrEqual(car.seats.Length, 2, "seats");
            CollectionAssert.AreEqual(new[] { "driver", "front-passenger" }, car.seats.Take(2).Select(s => s.id).ToArray(), "seats.json order");
            foreach (var s in car.seats)
            {
                foreach (var (name, v) in new[] { ("position", s.position), ("entry", s.entry), ("exit", s.exit) })
                    Assert.AreEqual(3, v?.Length ?? 0, $"{s.id} {name}");
                var a = s.anchors;
                Assert.IsNotNull(a, $"{s.id} anchors");
                foreach (var (name, v) in new[] { ("handle", a.handle), ("innerHandle", a.innerHandle), ("sill", a.sill), ("floor", a.floor),
                             ("seat", a.seat), ("roofEdge", a.roofEdge), ("approach", a.approach), ("exitPoint", a.exitPoint), ("hinge", a.hinge) })
                    Assert.AreEqual(3, v?.Length ?? 0, $"{s.id} anchors.{name}");
                var door = car.doors.FirstOrDefault(d => d.id == s.door);
                Assert.IsNotNull(door, $"{s.id}: door {s.door} is in doors");
                Assert.AreEqual(door.node, s.node, $"{s.id} door node");
                Assert.AreEqual(door.openAngle, a.openAngle, 1e-6f, $"{s.id}: anchors openAngle = the door's");
                for (int i = 0; i < 3; i++) Assert.AreEqual(door.pivot[i], a.hinge[i], 0.002f, $"{s.id}: hinge = door pivot");
            }
            var driver = car.GetSeat("driver");
            Assert.AreEqual(("door_fl", "Door_FL", -1), (driver.door, driver.node, driver.side), "driver door");
            Assert.Less(driver.anchors.hinge[0], 0f, "driver door at JS -X");
            Assert.Greater(driver.anchors.openAngle, 0f, "driver door opens with a positive JS angle");
            Assert.AreEqual(Mathf.PI / 2, driver.anchors.approachYaw, 0.35f, "the driver approach faces the car (+X in JS)");
            var passenger = car.GetSeat("front-passenger");
            Assert.AreEqual(1, passenger.side, "passenger side");
            Assert.Greater(passenger.anchors.hinge[0], 0f, "passenger door at JS +X");
            Assert.Less(passenger.anchors.openAngle, 0f, "passenger door opens with a negative JS angle");
        }

        /// <summary>The door nodes of the imported model sit on the hinges of the entry data after the JS -> Unity mirror
        /// (x negated), measured in the model root's frame: this is the frame CarEntry parents the player to.</summary>
        [Test]
        public void DoorNodesSitOnTheConvertedHinges([ValueSource(nameof(Cars))] string id)
        {
            var car = EntryTestData.Car(id);
            var prefab = CarCatalog.Model(id);
            Assert.IsNotNull(prefab, $"Resources/CarModels/{id} (run tools/fetch-vehicles.mjs)");
            var model = Object.Instantiate(prefab);
            try
            {
                var nodes = model.GetComponentsInChildren<Transform>(true);
                foreach (var d in car.doors)
                {
                    var node = nodes.FirstOrDefault(t => t.name == d.node);
                    Assert.IsNotNull(node, $"{id}: node {d.node}");
                    var local = model.transform.InverseTransformPoint(node.position);
                    var hinge = EntryTestData.ToUnity(d.pivot);
                    Assert.Less(Vector3.Distance(local, hinge), 0.002f, $"{id} {d.node} at {local:F4}, hinge {hinge:F4}");
                }
                var fl = nodes.FirstOrDefault(t => t.name == "Door_FL");
                Assert.IsNotNull(fl, $"{id}: Door_FL");
                var flLocal = model.transform.InverseTransformPoint(fl.position);
                var driverHinge = EntryTestData.ToUnity(car.GetSeat("driver").anchors.hinge);
                Assert.Less(Vector3.Distance(flLocal, driverHinge), 0.002f, $"{id} Door_FL at {flLocal:F4}, driver hinge {driverHinge:F4}");
                Assert.Greater(flLocal.x, 0.5f, "the driver door is at Unity +X");
            }
            finally { Object.DestroyImmediate(model); }
        }

        [Test]
        public void SidecarHasTheFifteenTakesWithConsistentTracks()
        {
            var v = EntryTestData.Vehicles();
            Assert.AreEqual(EntryTestData.SidecarSchema, v.schema);
            Assert.AreEqual(60, v.fps);
            Assert.That(v.clips.Select(c => c.name), Is.EquivalentTo(PlayerAssetBuilder.VehicleTakes), "the 15 vehicle takes");
            var ids = new Dictionary<string, string> { ["mote"] = "mote_hatch", ["vireo"] = "vireo_coupe", ["halden"] = "halden_suv" };
            foreach (var c in v.clips)
            {
                string n = c.name;
                string shortName = n.Split('_')[1], kind = n.Substring(("veh_" + shortName + "_").Length);
                Assert.AreEqual(ids[shortName], c.car, $"{n} car");
                Assert.AreEqual(kind.StartsWith("enter") ? "enter" : kind.StartsWith("exit") ? "exit" : "idle", c.kind, $"{n} kind");
                Assert.AreEqual(kind.EndsWith("_p") ? "front-passenger" : "driver", c.seat, $"{n} seat");
                Assert.AreEqual(kind == "idle", c.loop, $"{n}: only the seated idle loops");
                Assert.AreEqual(kind.StartsWith("enter") ? 1.45f : kind.StartsWith("exit") ? 1.5f : 1f, c.speed, 1e-4f, $"{n} speed");
                Assert.AreEqual(kind == "idle" ? "" : kind.EndsWith("_p") ? "Door_FR" : "Door_FL", c.doorNode ?? "", $"{n} doorNode");
                StringAssert.StartsWith(PlayerImport.VehicleClipPrefix + shortName + "_", c.fbx, $"{n} fbx");
                Assert.Greater(c.duration, 0.5f, $"{n} duration");
                int expected = c.loop ? (int)Math.Round(c.duration * 60.0) : (int)Math.Ceiling(c.duration * 60.0 - 1e-3) + 1;
                Assert.AreEqual(expected, c.frames, $"{n}: frames for {c.duration} s (loop {c.loop})");
                int f = c.frames;
                foreach (var (track, values, per) in new[]
                         {
                             ("root", c.root, 4), ("door", c.door, 1), ("handL", c.handL, 3), ("handR", c.handR, 3), ("handLW", c.handLW, 1),
                             ("handRW", c.handRW, 1), ("handLDoor", c.handLDoor, 1), ("handRDoor", c.handRDoor, 1), ("hips", c.hips, 3),
                         })
                    Assert.AreEqual(f * per, values?.Length ?? 0, $"{n} {track}: {per} per frame x {f} frames");
                Assert.AreEqual(4, c.startRoot?.Length ?? 0, $"{n} startRoot");
                for (int i = 0; i < 4; i++) Assert.AreEqual(c.root[i], c.startRoot[i], 1e-4f, $"{n}: startRoot is the root track's first sample");
                foreach (var w in c.handLW.Concat(c.handRW).Concat(c.door)) Assert.That(w, Is.InRange(0f, 1f), $"{n} weights and door fraction in 0..1");
                foreach (var (side, windows) in new[] { ("contactsLeft", c.contactsLeft), ("contactsRight", c.contactsRight) })
                {
                    Assert.IsNotNull(windows, $"{n} {side}");
                    Assert.AreEqual(0, windows.Length % 2, $"{n} {side}: flat [start, end, ...] pairs");
                    for (int i = 0; i + 1 < windows.Length; i += 2)
                    {
                        Assert.That(windows[i], Is.InRange(0f, 1f), $"{n} {side} start (normalized)");
                        Assert.That(windows[i + 1], Is.InRange(windows[i], 1f), $"{n} {side} end (normalized)");
                    }
                }
                foreach (var e in c.events ?? Array.Empty<EntryTestData.ClipEvent>())
                    Assert.That(e.t, Is.InRange(0f, c.duration + 1e-3f), $"{n} event {e.name} in clip seconds");
                if (c.kind == "enter")
                {
                    var seat = EntryTestData.Car(c.car).GetSeat(c.seat);
                    float dx = c.startRoot[0] - seat.anchors.approach[0], dz = c.startRoot[2] - seat.anchors.approach[2];
                    Assert.Less(Mathf.Sqrt(dx * dx + dz * dz), 0.01f, $"{n}: starts at the seat's approach point");
                    Assert.AreEqual(0f, Mathf.DeltaAngle(c.startRoot[3] * Mathf.Rad2Deg, seat.anchors.approachYaw * Mathf.Rad2Deg), 1f, $"{n}: starts at approachYaw");
                    Assert.IsTrue(c.events.Any(e => e.name == "door_open"), $"{n} door_open event");
                }
            }
        }
    }

    /// <summary>
    /// Test-local readers for the U5e data files (JsonUtility, flat arrays; the files stay in the JS car frame: +Z forward,
    /// driver door at -X). <see cref="ToUnity(float[], int)"/> is the one conversion: Unity car-local = (-x, y, z).
    /// </summary>
    internal static class EntryTestData
    {
        public const string EntrySchema = "opencity-unity.car-entry.v1";
        public const string SidecarSchema = "opencity-unity.player-vehicles.v1";

        public static Vector3 ToUnity(float[] js, int offset = 0) => new Vector3(-js[offset], js[offset + 1], js[offset + 2]);

        /// <summary>Unity local yaw in degrees of a JS yaw in radians.</summary>
        public static float UnityYaw(float jsYawRad) => -jsYawRad * Mathf.Rad2Deg;

        public static EntryDoc Car(string id)
        {
            var text = Resources.Load<TextAsset>("CarEntry/" + id);
            Assert.IsNotNull(text, $"Resources/CarEntry/{id}.json (tools/vehicles/export-entry.mjs)");
            var doc = JsonUtility.FromJson<EntryDoc>(text.text);
            Assert.IsNotNull(doc, $"CarEntry/{id}.json parses");
            Assert.AreEqual(EntrySchema, doc.schema, $"CarEntry/{id}.json schema");
            Assert.IsNotNull(doc.seats, $"CarEntry/{id}.json seats");
            Assert.IsNotNull(doc.doors, $"CarEntry/{id}.json doors");
            return doc;
        }

        /// <summary>Resources/player-vehicles.json, or the per-car parts Resources/PlayerVehicles/*.json when it was split.</summary>
        public static SidecarDoc Vehicles()
        {
            var text = Resources.Load<TextAsset>("player-vehicles");
            if (text != null)
            {
                var doc = JsonUtility.FromJson<SidecarDoc>(text.text);
                Assert.IsNotNull(doc?.clips, "player-vehicles.json parses");
                return doc;
            }
            var parts = Resources.LoadAll<TextAsset>("PlayerVehicles").OrderBy(t => t.name, StringComparer.Ordinal).Select(t => JsonUtility.FromJson<SidecarDoc>(t.text)).ToList();
            Assert.IsNotEmpty(parts, "Resources/player-vehicles.json or Resources/PlayerVehicles/*.json (tools/character/bake-vehicle-clips.mjs)");
            Assert.IsTrue(parts.All(p => p?.clips != null), "PlayerVehicles/*.json parse");
            return new SidecarDoc { schema = parts[0].schema, fps = parts[0].fps, clips = parts.SelectMany(p => p.clips).ToArray() };
        }

        public static SidecarClip Clip(string take)
        {
            var clip = Vehicles().clips.FirstOrDefault(c => c.name == take);
            Assert.IsNotNull(clip, $"player-vehicles.json has {take}");
            return clip;
        }

        [Serializable]
        public sealed class EntryDoc
        {
            public string schema, id, frame;
            public Source source;
            public float entryRange;
            public string[] doorMounted;
            public Door[] doors;
            public Seat[] seats;

            public Seat GetSeat(string seatId)
            {
                var s = seats.FirstOrDefault(x => x.id == seatId);
                Assert.IsNotNull(s, $"{id}: seat {seatId}");
                return s;
            }
        }

        [Serializable] public sealed class Source { public string repo, commit, licence; public string[] files; }

        [Serializable]
        public sealed class Door
        {
            public string id, node;
            public float[] pivot, axis;
            public float openAngle, openSeconds;
        }

        [Serializable]
        public sealed class Seat
        {
            public string id, role, door, node;
            public int side;
            public float[] position, quaternion, entry, exit;
            public Anchors anchors;
        }

        [Serializable]
        public sealed class Anchors
        {
            public float[] handle, innerHandle, sill, floor, seat, roofEdge, approach, exitPoint, hinge, hingeAxis, pedals;
            public float approachYaw, openAngle;
        }

        [Serializable]
        public sealed class SidecarDoc
        {
            public string schema;
            public int fps;
            public SidecarClip[] clips;
        }

        [Serializable] public sealed class ClipEvent { public string name; public float t; }

        [Serializable]
        public sealed class SidecarClip
        {
            public string name, car, kind, seat, endSeat, doorNode, source, fbx;
            public bool loop, mirrored;
            public float duration, speed, openAngle;
            public int frames;
            public float[] contactsLeft, contactsRight;
            public ClipEvent[] events;
            public float[] root, door, handL, handR, handLW, handRW, handLDoor, handRDoor, hips, startRoot;
        }
    }
}
