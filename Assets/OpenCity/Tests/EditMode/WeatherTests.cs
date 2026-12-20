using System;
using System.Collections.Generic;
using GameSystems.Vehicles;
using GameSystems.Weather;
using NUnit.Framework;
using OpenCity.Look;
using OpenCity.Vehicles;

namespace OpenCity.Tests
{
    /// <summary>Lane weather (BACKLOG 36, 37, 39): the play cycle's schedule, the lamps' switch, the wet road's grip and a car's stop on it.</summary>
    public class WeatherTests
    {
        static List<(double at, string kind)> Changes(int seed, double seconds, double dt)
        {
            var w = new WeatherSystem(PlayWeather.Options(seed));
            var changes = new List<(double, string)>();
            string kind = w.Kind;
            for (double t = 0; t < seconds; t += dt)
            {
                w.Step(dt);
                if (w.Kind != kind) { changes.Add((t, w.Kind)); kind = w.Kind; }
            }
            return changes;
        }

        [Test]
        public void ScheduleCyclesClearOvercastRain()
        {
            var changes = Changes(1704, 4 * 3600, 0.5);
            Assert.Greater(changes.Count, 8, "four hours of play see the weather change");
            string kind = "clear";
            bool rained = false;
            foreach (var (at, next) in changes)
            {
                CollectionAssert.Contains(PlayWeather.Kinds, next);
                Assert.IsFalse(kind == "clear" && next == "rain" || kind == "rain" && next == "clear", $"{kind} to {next} at {at:0} s skips the overcast sky");
                rained |= next == "rain";
                kind = next;
            }
            Assert.IsTrue(rained, "it rains in four hours");
            Assert.That(changes[0].at, Is.InRange(300, 600), "a clear start holds five to ten minutes");
            Assert.AreEqual(changes, Changes(1704, 4 * 3600, 0.5), "a seed gives the same weather");
            Assert.AreEqual(changes.ConvertAll(c => c.kind), Changes(1704, 4 * 3600, 0.25).ConvertAll(c => c.kind), "the frame rate does not change it");
            Assert.AreNotEqual(changes, Changes(99, 4 * 3600, 0.5), "another seed, other weather");
        }

        [Test]
        public void RainBlendsInAndTheLampsSwitchOn()
        {
            var w = new WeatherSystem(PlayWeather.Options(7));
            w.SetAuto(false);
            var lamps = new LampSwitch();
            lamps.Reset(PlayWeather.Sky(w).Gloom);
            Assert.IsFalse(lamps.On, "a clear day has its lamps off");
            Assert.AreEqual(1.0, PlayWeather.Sky(w).Sun, 1e-9, "a clear day keeps the whole sun");
            w.SetWeather("rain", 10, double.PositiveInfinity);
            double gloom = 0, maxStep = 0;
            for (int i = 0; i < 12 * 30; i++)
            {
                w.Step(1 / 30.0);
                var sky = PlayWeather.Sky(w);
                maxStep = Math.Max(maxStep, Math.Abs(sky.Gloom - gloom));
                gloom = sky.Gloom;
                lamps.Step(1 / 30.0, LampSwitch.Darkness(0, gloom));
            }
            Assert.Less(maxStep, 0.02, "the sky darkens smoothly");
            Assert.That(w.RainIntensity, Is.EqualTo(PlayWeather.RainPreset).Within(1e-6));
            Assert.Greater(gloom, lamps.OnAbove, "rain darkens the day past the lamps' switch");
            Assert.IsTrue(lamps.On);
            Assert.AreEqual(1f, (float)lamps.Level, 1e-4f, "the lamps fade fully on");
            Assert.AreEqual(1, lamps.Flips, "the switch flips once, not back and forth");
            Assert.Less(PlayWeather.Sky(w).Sun, 0.4, "the sun is behind the rain cloud");
        }

        [Test]
        public void WetRoadGripCurve()
        {
            Assert.AreEqual(1.0, WetRoad.Grip(0, 0, 0), 1e-9, "a dry road keeps all its grip");
            double last = 1;
            for (int i = 1; i <= 10; i++)
            {
                double g = WetRoad.Grip(i / 10.0, i / 10.0, i / 10.0 * PlayWeather.RainPreset);
                Assert.Less(g, last, "more rain, less grip");
                last = g;
            }
            Assert.That(last, Is.InRange(0.7, 0.8), "a soaked, puddled road in rain: noticeable but not ice");
            Assert.GreaterOrEqual(WetRoad.Grip(1, 1, 1), WetRoad.MinGrip);
        }

        /// <summary>A slice car braking hard from 50 km/h on the game's chassis solver: dry, then on the soaked road's grip.</summary>
        static double StopDistance(DynamicsTuning tuning, double surfaceGrip)
        {
            var physics = ReferencePhysics.Flat();
            var car = new VehicleChassis(tuning.Clone(), DynamicsTier.High);
            Quat q = Quat.Yaw(0);
            Vec3 forward = Vec3.Horizontal(q.Heading());
            double v0 = 50 / 3.6;
            car.Body = physics.AddBody(tuning.MassKg, new BodyPose(q.Rotate(tuning.CenterM), q), forward * v0, Vec3.Zero);
            car.WheelRay = new RayFilter { Mask = 1 };
            car.ImpactRay = new RayFilter { Group = 8, Mask = -1, Ignore = car.Body };
            var events = new List<TireEvent>();
            var brake = new VehicleControls(0, 1, 0, 1, false);
            Vec3 start = physics.Pose(car.Body).Position;
            for (long tick = 0; tick < 20 / VehicleDynamics.Step; tick++)
            {
                BodyPose pose = physics.Pose(car.Body);
                BodyVelocity velocity = physics.Velocity(car.Body);
                car.SignedSpeed = VehicleDynamics.LongitudinalSpeed(velocity.Linear, pose.Rotation);
                if (tick > 10 && Math.Abs(car.SignedSpeed) < 0.05) break;
                ChassisSolver.StepChassis(car, pose, velocity, physics, brake, true, 0, VehicleDynamics.Step, tick, surfaceGrip);
                physics.StepFixed(VehicleDynamics.Step);
                if (car.ActiveTires) TireModel.Advance(car, VehicleDynamics.Step, events);
            }
            Vec3 d = physics.Pose(car.Body).Position - start;
            return Math.Sqrt(d.X * d.X + d.Z * d.Z);
        }

        [Test]
        public void CarsBrakeLongerOnAWetRoad()
        {
            var tuning = CarCatalog.Load(CarCatalog.Slice[0]).Tuning;
            double dry = StopDistance(tuning, 1);
            double wet = StopDistance(tuning, WetRoad.Grip(1, 1, PlayWeather.RainPreset));
            UnityEngine.Debug.Log(FormattableString.Invariant($"[weather] {CarCatalog.Slice[0]} from 50 km/h: dry {dry:0.0} m, wet {wet:0.0} m"));
            Assert.That(dry, Is.InRange(6, 25), "a dry stop from 50 km/h");
            Assert.That(wet / dry, Is.InRange(1.15, 1.6), "the wet stop is longer, not silly");
        }

        [Test]
        public void CityWeatherResetsDry()
        {
            CityWeather.Reset();
            Assert.AreEqual(1f, CityWeather.Grip);
            Assert.IsFalse(CityWeather.LampsOn);
            Assert.AreEqual(0f, CityWeather.LampLevel);
        }
    }
}
