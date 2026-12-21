using System.Collections;
using System.Collections.Generic;
using GameSystems.TwoWheel;
using NUnit.Framework;
using OpenCity.Audio;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// The engines are CC0 recordings (tools/vehicles/engine-recordings.py, 2026-12-16): the car's layered loops rise through idle,
    /// low, mid and high as the rpm climbs, never played beyond -23..+30 % of the speed they were recorded at, on/off load by the
    /// throttle; a real car idles on its idle loop and plays the shutdown when switched off; the motorcycle's loops are the
    /// recordings; a bicycle has no engine source at all. Every source is muted and an automated run stays at volume 0.
    /// </summary>
    public class EngineAudioTests
    {
        readonly List<Object> made = new List<Object>();

        [TearDown]
        public void Clear()
        {
            foreach (var o in made) if (o != null) Object.Destroy(o);
            made.Clear();
        }

        static void Silent()
        {
            foreach (var s in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None)) s.mute = true;
            if (AutomationMute.Active) Assert.AreEqual(0f, AudioListener.volume, "an automated run is silent");
        }

        [Test]
        public void TheTableNamesRecordedLoopsThatLoad()
        {
            var t = CarEngineAudio.Load();
            Assert.IsNotNull(t, "Resources/CarAudio/car-engine.json");
            Assert.AreEqual(0.77f, t.PitchMin, 1e-4);
            Assert.AreEqual(1.3f, t.PitchMax, 1e-4);
            Assert.AreEqual(3, t.On.Length);
            Assert.AreEqual(3, t.Off.Length);
            var all = new List<CarEngineAudio.Layer>(t.Idle);
            all.AddRange(t.On);
            all.AddRange(t.Off);
            foreach (var l in all)
            {
                var clip = Resources.Load<AudioClip>("CarAudio/" + l.Clip);
                Assert.IsNotNull(clip, l.Clip);
                Assert.That(clip.length, Is.GreaterThan(0.15f), l.Clip);
            }
            Assert.IsNotNull(Resources.Load<AudioClip>("CarAudio/" + t.Starter));
            Assert.IsNotNull(Resources.Load<AudioClip>("CarAudio/" + t.Shutdown));
            for (int i = 1; i < t.On.Length; i++) Assert.Greater(t.On[i].NativeRpm, t.On[i - 1].NativeRpm);
            // per car: the models do not sound the same
            foreach (var id in CarCatalog.Slice) Assert.IsTrue(t.Cars.ContainsKey(id), id);
            Assert.Less(t.For("halden_suv").PitchScale, t.For("mote_hatch").PitchScale, "the SUV a tone lower");
            Assert.AreNotEqual(t.For("vireo_coupe").Idle, t.For("mote_hatch").Idle, "the coupe has its own idle");
            Assert.AreEqual("truck_idle", t.For("tolvan_box").Idle, "the box truck has the truck recording for its idle");
            Assert.Less(t.For("tolvan_box").Pitch, 1f, "and the car recordings above it pitched down");
            Assert.AreEqual(1f, t.For("halden_suv").Pitch, "the cars' as recorded");
            Assert.Greater(t.For("skarv_gt").PitchScale, t.For("mote_hatch").PitchScale, "the GT revs higher");
            Assert.IsNull(Resources.Load<AudioClip>("CarAudio/engine-loop"), "the synthesised loop is gone");
        }

        [Test]
        public void ChainWeightsAreEqualPowerAndFollowRpm()
        {
            var natives = new[] { 820f, 2500f, 3500f, 4800f };
            var w = new float[4];
            CarEngineAudio.ChainWeights(600f, natives, w);
            Assert.AreEqual(1f, w[0]);
            CarEngineAudio.ChainWeights(3000f, natives, w);
            Assert.AreEqual(1f, w[1] * w[1] + w[2] * w[2], 1e-4);
            Assert.AreEqual(0f, w[0]);
            CarEngineAudio.ChainWeights(7000f, natives, w);
            Assert.AreEqual(1f, w[3]);
        }

        [UnityTest]
        public IEnumerator PitchAndLayerRiseWithRpm()
        {
            var host = new GameObject("engine audio test");
            made.Add(host);
            var engine = new CarEngineAudio(host, CarEngineAudio.Load(), "mote_hatch");
            float t = 0f;
            int rank = 0, ranks = 0;
            float lastRecRpm = 0f;
            for (float rpm = 850f; rpm <= 6300f; rpm += 50f)
            {
                t += 0.05f;
                engine.Update(0.4f, rpm, 1f, true, 0.05f, t + 5f);
                Silent();
                Assert.GreaterOrEqual(engine.LayerRank, rank, $"the layer fell back at {rpm} rpm ({engine.LayerClip})");
                if (engine.LayerRank > rank) ranks++;
                rank = engine.LayerRank;
                foreach (var s in engine.Sources)
                    Assert.That(s.pitch, Is.InRange(0.77f - 1e-4f, 1.3f + 1e-4f), $"{s.clip.name} at {rpm} rpm");
                Assert.Greater(engine.Voices, 0, $"{rpm} rpm");
                // the loudest layer plays at the engine's speed (rpm / native) wherever its clamp allows
                float rec = engine.Pitch * NativeOf(engine.LayerClip);
                Assert.GreaterOrEqual(rec + 1f, lastRecRpm, $"the engine's note fell at {rpm} rpm");
                lastRecRpm = rec;
                if (((int)rpm) % 1000 == 0) yield return null;
            }
            Assert.AreEqual(3, rank, "6300 rpm is the high layer");
            Assert.AreEqual(3, ranks, "idle -> low -> mid -> high");
            Assert.That(engine.LayerClip, Does.StartWith("car_on_"), "full throttle is on load");

            // throttle closed at 4000 rpm: the off-load loops take over
            for (int i = 0; i < 30; i++) engine.Update(0.4f, 4000f, 0f, true, 0.05f, t + 6f + i * 0.05f);
            Assert.That(engine.LayerClip, Does.StartWith("car_off_"), "a closed throttle is off load");
            Assert.Less(engine.LoadLevel, 0.05f);

            // gain 0: every loop stops
            engine.Update(0f, 4000f, 0f, true, 0.05f, t + 8f);
            Assert.IsFalse(engine.Audible);
            Assert.AreEqual(0, engine.Voices);
            yield return null;
        }

        static float NativeOf(string clip)
        {
            var t = CarEngineAudio.Load();
            foreach (var group in new[] { t.Idle, t.On, t.Off })
                foreach (var l in group) if (l.Clip == clip) return l.NativeRpm;
            return float.NaN;
        }

        [UnityTest]
        public IEnumerator ARunningCarIdlesAndShutsDown()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = Vector3.one * 10f;
            made.Add(ground);
            var car = PlayerCar.Spawn("vireo_coupe", new Vector3(0f, 0.2f, 0f), Quaternion.identity);
            made.Add(car.gameObject);
            car.AcceptInput = false;
            car.Running = true;
            for (int i = 0; i < 90; i++) { Silent(); yield return null; }
            Assert.Greater(car.EngineAudio.Voices, 0, "a running car is heard");
            Assert.AreEqual(0, car.EngineLayerRank, $"at idle the idle loop leads ({car.EngineLayer})");
            Assert.AreEqual("car_idle_b", car.EngineLayer, "the coupe's own idle");
            Assert.That(car.EnginePitch, Is.InRange(0.77f, 1.3f));
            car.Running = false;
            for (int i = 0; i < 5; i++) { Silent(); yield return null; }
            Assert.IsFalse(car.EngineAudible, "switched off: no loop plays");
            Assert.AreEqual(0f, car.EngineGain);
            Assert.AreEqual(CarEngineAudio.Load().Shutdown, car.EngineAudio.LastOneShot, "the shutdown plays");
            car.Running = true;
            for (int i = 0; i < 3; i++) { Silent(); yield return null; }
            Assert.AreEqual(CarEngineAudio.Load().Starter, car.EngineAudio.LastOneShot, "the starter plays");
        }

        [Test]
        public void TheMotorcycleHasTheRecordedLoopsAndTheBicycleNoEngine()
        {
            var config = TwoWheelAudioConfig.Load();
            var motoHost = new GameObject("motorcycle audio");
            var bikeHost = new GameObject("bicycle audio");
            made.Add(motoHost);
            made.Add(bikeHost);
            var moto = new BikeAudio(motoHost, BikeCatalog.Load(BikeCatalog.Motorcycle), config);
            var bicycle = new BikeAudio(bikeHost, BikeCatalog.Load(BikeCatalog.Bicycle), config);
            Assert.AreEqual(0, moto.Missing, moto.Problem);
            CollectionAssert.IsSubsetOf(new[] { "mc_engine_idle.ogg", "mc_engine_low.ogg", "mc_engine_high.ogg", "mc_engine_overrun.ogg" }, new List<string>(moto.Files));
            foreach (var f in bicycle.Files) Assert.That(f, Does.Not.StartWith("mc_engine"), "a bicycle has no engine loop");
            foreach (var s in bikeHost.GetComponents<AudioSource>()) Assert.That(s.clip != null ? s.clip.name : "", Does.Not.Contain("engine"));

            // the motorcycle: idle at idle, high at the redline, each within -23..+30 % of its recording
            var o = new TwoWheelOutput { State = GameSystems.TwoWheel.RiderState.Riding, SpeedMps = 10 };
            o.Rpm = 1250;
            moto.Update(o, 0, 0, true, 0.02f);
            Silent();
            Assert.Greater(moto.GainOf("mc_engine_idle.ogg"), 0.9f);
            Assert.AreEqual(1f, moto.PitchOf("mc_engine_idle.ogg"), 0.01f);
            Assert.AreEqual(0f, moto.GainOf("mc_engine_high.ogg"));
            o.Rpm = 9500;
            moto.Update(o, 1, 0, true, 0.02f);
            Assert.Greater(moto.GainOf("mc_engine_high.ogg"), 0.9f);
            Assert.AreEqual(0f, moto.GainOf("mc_engine_idle.ogg"), 1e-4);
            Assert.That(moto.PitchOf("mc_engine_high.ogg"), Is.InRange(1.2f, 1.3f));
            float last = 0f;
            for (double rpm = 1250; rpm <= 9500; rpm += 250)
            {
                o.Rpm = rpm;
                moto.Update(o, 1, 0, true, 0.02f);
                foreach (var f in moto.Files)
                    if (f.StartsWith("mc_engine") && moto.GainOf(f) > 0f) Assert.That(moto.PitchOf(f), Is.InRange(0.77f - 1e-4f, 1.3f + 1e-4f), $"{f} at {rpm}");
                if (moto.GainOf("mc_engine_low.ogg") <= 0f) continue;
                float low = moto.PitchOf("mc_engine_low.ogg");
                Assert.GreaterOrEqual(low + 1e-4f, last, $"mc_engine_low pitch fell at {rpm}");
                last = low;
            }
            moto.Silence();
            bicycle.Silence();
        }
    }
}
