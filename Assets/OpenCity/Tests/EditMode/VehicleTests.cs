using System.Linq;
using GameSystems.Vehicles;
using GameSystems.Vehicles.Unity;
using NUnit.Framework;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>Lane U5: the drive controls, the slice cars' data and imported models (GlbImporter), the dent binding on them.</summary>
    public class VehicleTests
    {
        static DrivingIntent Held(bool w = false, bool s = false, bool r = false) => new DrivingIntent { Forward = w, Brake = s, Reverse = r };

        [Test]
        public void ControlsFollowTheBrowsersDrivingControls()
        {
            var drive = DrivingControls.From(Held(w: true), 3);
            Assert.AreEqual((1.0, 0.0, 1), (drive.Throttle, drive.Brake, drive.Gear));
            var braking = DrivingControls.From(Held(s: true), 5);
            Assert.AreEqual((0.0, 1.0, 1), (braking.Throttle, braking.Brake, braking.Gear), "S brakes while rolling forward");
            var reverse = DrivingControls.From(Held(s: true), 0.5);
            Assert.AreEqual((0.6, 0.0, -1), (reverse.Throttle, reverse.Brake, reverse.Gear), "S reverses below 1 m/s");
            var alias = DrivingControls.From(Held(r: true), 0);
            Assert.AreEqual(-1, alias.Gear, "R is S");
            var change = DrivingControls.From(Held(w: true), -2);
            Assert.AreEqual((0.0, 1.0, 1), (change.Throttle, change.Brake, change.Gear), "W brakes while rolling backwards");
            var both = DrivingControls.From(Held(w: true, s: true), 4);
            Assert.AreEqual((0.0, 1.0), (both.Throttle, both.Brake), "S and W together brake");
        }

        [Test]
        public void SliceCarsHaveDataAndModels([ValueSource(nameof(Cars))] string id)
        {
            var data = CarCatalog.Load(id);
            Assert.AreEqual(id, data.Id);
            Assert.Greater(data.Tuning.MassKg, 500);
            Assert.Greater(data.DimensionsM.z, 3f);
            var prefab = CarCatalog.Model(id);
            Assert.IsNotNull(prefab, $"Resources/CarModels/{id} (run tools/fetch-vehicles.mjs)");
            var model = Object.Instantiate(prefab);
            try
            {
                var visual = new CarkitVisual(model.transform);
                Assert.IsTrue(visual.HasWheels, "Steer_/Wheel_ nodes");
                Assert.Greater(visual.LampCount, 4, "lamp materials");
                // glTF is right-handed: the importer mirrors x, so the browser's front-left wheel (JS x < 0) is at Unity x > 0
                var fl = model.GetComponentsInChildren<Transform>().First(t => t.name == "Steer_FL");
                Assert.Greater(model.transform.InverseTransformPoint(fl.position).x, 0.3f);
                Assert.Greater(model.transform.InverseTransformPoint(fl.position).z, 0.5f, "front wheels ahead (+z)");
                foreach (var f in model.GetComponentsInChildren<MeshFilter>()) Assert.IsTrue(f.sharedMesh.isReadable, f.name);
                // the browser's damage rig names nodes this GLB carries: bumpers, doors, bonnet, rear opening, panes, lamps
                var parts = new DamagePartsBinding(model.transform, CarDamageRigs.For(id));
                Assert.GreaterOrEqual(parts.Count, 10, "damage rig nodes");
                var dents = new DentBinding(model.transform, CrumpleTier.High);
                Assert.Greater(dents.DeformableVertices, 1000);
                Vector3 front = model.transform.TransformPoint(0f, 0.6f, data.DimensionsM.z * 0.5f);
                var (point, normal) = dents.ToModel(front, model.transform.forward);
                var hit = dents.Hit(new DentHit { LocalPoint = point, LocalNormal = normal, DeltaV = 6, Damage = 0.2, Crash = 1 });
                Assert.IsTrue(hit.HasValue, "a frontal hit dents the car");
                Assert.Greater(dents.MaxDisplacementM, 0.03);
                // a light 6 m/s knock may leave every part on; a wall-speed hit (the lap's wall is ~13 m/s) at head lamp height
                // must open or tear one (the Halden has no bumper node and its lamps and bonnet sit above the first knock)
                var lamp = model.GetComponentsInChildren<Renderer>().First(r => r.name.StartsWith("Lamp_Head_L") || r.transform.parent.name == "Lamp_Head_L");
                float lampY = model.transform.InverseTransformPoint(lamp.bounds.center).y;
                (point, normal) = dents.ToModel(model.transform.TransformPoint(0f, lampY, data.DimensionsM.z * 0.5f), model.transform.forward);
                for (int i = 0; i < 4 && parts.Sync(new double[4], dents.Crumple.CrushAt) == 0; i++)
                    dents.Hit(new DentHit { LocalPoint = point, LocalNormal = normal, DeltaV = 13, Damage = 0.4, Crash = 1 });
                parts.Sync(new double[4], dents.Crumple.CrushAt);
                Assert.Greater(parts.Opened + parts.Detached + parts.Cracked, 0, $"a frontal crush opens or tears off a part (max dent {dents.MaxDisplacementM:0.000} m)");
                parts.Reset();
                dents.Reset();
            }
            finally { Object.DestroyImmediate(model); }
        }

        static string[] Cars() => CarCatalog.Slice;

        /// <summary>
        /// The Linden's and Skarv's boot-lid tail lamps (Lamp_TailLid_L/R) light with the tail lamps, and their daytime running
        /// strips (Lamp_DRL_L/R) with the engine (GameSystems vehicles 0.10.0): before, CarkitVisual held both dark.
        /// </summary>
        [TestCase("linden_saloon")]
        [TestCase("skarv_gt")]
        public void TailLidAndDaytimeLampsLight(string id)
        {
            var model = Object.Instantiate(CarCatalog.Model(id));
            try
            {
                var visual = new CarkitVisual(model.transform);
                Assert.IsTrue(visual.LampNodes.ContainsKey("taillid"), "Lamp_TailLid_* nodes");
                Assert.IsTrue(visual.LampNodes.ContainsKey("drl"), "Lamp_DRL_* nodes");
                var block = new MaterialPropertyBlock();
                int emissionId = Shader.PropertyToID("_EmissionColor");
                float Glow(string kind)
                {
                    float most = 0f;
                    foreach (Transform node in visual.LampNodes[kind])
                        foreach (var r in node.GetComponentsInChildren<Renderer>(true))
                            for (int m = 0; m < r.sharedMaterials.Length; m++)
                            {
                                if (r.sharedMaterials[m] == null || !r.sharedMaterials[m].name.StartsWith("Lamp_")) continue;
                                r.GetPropertyBlock(block, m);
                                most = Mathf.Max(most, block.GetColor(emissionId).maxColorComponent);
                            }
                    return most;
                }
                visual.SetLamps(default);
                Assert.AreEqual(0f, Glow("taillid"), "dark with the lights off");
                Assert.AreEqual(0f, Glow("drl"), "dark with the engine off");
                visual.SetLamps(LampChannels.From(true, 0, 1, false, false, 0));
                Assert.Greater(Glow("taillid"), 0.5f, "the boot-lid lamps light with the tail lamps");
                Assert.AreEqual(0f, Glow("drl"), "the running lamps follow the engine, not the light switch");
                visual.SetLamps(LampChannels.From(false, 0, 1, false, false, 0, true));
                Assert.Greater(Glow("drl"), 0.5f, "the running lamps light while the engine runs");
                Assert.AreEqual(0f, Glow("taillid"));
            }
            finally { Object.DestroyImmediate(model); }
        }

        /// <summary>
        /// BACKLOG 24: the places the car-entry route and CarEntrySkinTests press F from (CarEntryRoute.StartAt) are in the
        /// 2.45 m reach of every slice car's front doors, and the Mote, Vireo and Halden keep the fixed starts they were drawn on.
        /// </summary>
        [Test]
        public void EntryStartsAreInReachOfTheFrontDoors([ValueSource(nameof(Cars))] string id)
        {
            var car = CarEntryData.Car(id);
            float width = CarCatalog.Load(id).DimensionsM.x;
            bool first = new[] { "mote_hatch", "vireo_coupe", "halden_suv" }.Contains(id);
            foreach (var seatId in new[] { CarEntry.Driver, CarEntry.Passenger })
            {
                Vector3 door = CarFrame.Point(car.Seat(seatId).entry);
                foreach (var start in CarEntryRoute.Starts)
                {
                    Vector2 at = CarEntryRoute.StartAt(start, door, width);
                    float reach = Vector2.Distance(at, new Vector2(Mathf.Abs(door.x), door.z));
                    Assert.LessOrEqual(reach, car.entryRange, $"{id} {seatId} from {start.name}: {reach:0.00} m from the door");
                    if (first) Assert.AreEqual(new Vector2(start.x, start.z), at, $"{id} from {start.name}: the fixed start");
                }
            }
        }

        [Test]
        public void LapIsTheBrowsersDowntownLap()
        {
            var text = Resources.Load<TextAsset>("CarLaps/downtown");
            Assert.IsNotNull(text);
            var root = (System.Collections.Generic.Dictionary<string, object>)OpenCity.CityData.MiniJson.Parse(text.text);
            Assert.AreEqual("opencity-unity.car-lap.v1", root["schema"]);
            Assert.Greater((double)root["metres"], 100);
        }
    }
}
