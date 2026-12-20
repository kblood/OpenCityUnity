using System.Collections;
using System.Collections.Generic;
using GameSystems.Vehicles;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Polish: a flat tyre on a real car is drawn flat (the wheel low with its rim round, the tyre off its spinning wheel in a frame
    /// that holds its squash at the road while the wheel turns inside it, the rubber squeezed out at the contact on HIGH, all of it
    /// back on a repair); the police helicopter's main rotor is built with four blades out from the hub. Game time (60 frames a
    /// second captured), every source muted.
    /// </summary>
    public class TyreAndRotorPlayTests
    {
        readonly List<Object> made = new List<Object>();

        [SetUp]
        public void Clock() => Time.captureFramerate = 60;

        [TearDown]
        public void Clear()
        {
            Time.captureFramerate = 0;
            foreach (var o in made) if (o != null) Object.Destroy(o);
            made.Clear();
        }

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++)
            {
                foreach (var s in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None)) s.mute = true;
                yield return null;
            }
        }

        static Transform Node(PlayerCar car, string name)
        {
            foreach (var t in car.Model.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        /// <summary>
        /// The tyre's outer circle (<paramref name="radius"/> round its axle in its own frame) as drawn: its height along the steer
        /// node's up and its length along the steer node's forward (m). The whole transform chain, squash and spin included.
        /// </summary>
        static (float tall, float length) Outline(Transform tyre, Transform steer, float radius)
        {
            // the wheel spins about its x; the tyre's own turn on the wheel is the same on the spin node
            Vector3 axle = Quaternion.Inverse(tyre.localRotation) * Vector3.right;
            Vector3 u = Vector3.Cross(axle, Mathf.Abs(axle.y) < 0.9f ? Vector3.up : Vector3.forward).normalized, v = Vector3.Cross(axle, u).normalized;
            Matrix4x4 m = tyre.localToWorldMatrix;
            float top = float.MinValue, bottom = float.MaxValue, front = float.MinValue, back = float.MaxValue;
            for (int k = 0; k < 720; k++)
            {
                float a = k * Mathf.PI / 360f;
                Vector3 p = m.MultiplyPoint3x4(radius * (Mathf.Cos(a) * u + Mathf.Sin(a) * v));
                float y = Vector3.Dot(p, steer.up), z = Vector3.Dot(p, steer.forward);
                top = Mathf.Max(top, y); bottom = Mathf.Min(bottom, y);
                front = Mathf.Max(front, z); back = Mathf.Min(back, z);
            }
            return (top - bottom, front - back);
        }

        [UnityTest]
        public IEnumerator AFlatTyreIsDrawnFlatAndHoldsItWhileTheWheelTurns()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = Vector3.one * 10f;
            made.Add(ground);
            var flat = PlayerCar.Spawn("halden_suv", new Vector3(-3f, 0.2f, 0f), Quaternion.identity, "HIGH");
            var whole = PlayerCar.Spawn("halden_suv", new Vector3(3f, 0.2f, 0f), Quaternion.identity, "HIGH");
            made.Add(flat.gameObject);
            made.Add(whole.gameObject);
            flat.AcceptInput = whole.AcceptInput = false;
            flat.Running = whole.Running = false;
            yield return Frames(60);
            Transform steer = Node(flat, "Steer_FL"), wheel = Node(flat, "Wheel_FL"), tyre = Node(flat, "Tire_FL");
            Assert.IsNotNull(steer, "Steer_FL");
            Assert.IsNotNull(wheel, "Wheel_FL");
            Assert.IsNotNull(tyre, "the carkit's own tyre, Tire_FL");
            float radius = (float)flat.Rig.Tuning.RadiusM;
            var (tall, length) = Outline(tyre, steer, radius);
            Assert.AreEqual(2f * radius, tall, 0.003f, "whole: round");
            Assert.AreSame(wheel, tyre.parent);

            flat.Tyres.Spiked(0);
            yield return Frames(90);
            Assert.AreEqual(TireCondition.Flat, flat.Tyres.Condition(0));
            var look = CarTyres.Look(flat.Tyres.RadiusScale(0), radius);
            float drop = whole.Tyres.Hub(0).y - flat.Tyres.Hub(0).y;
            TestContext.WriteLine($"flat FL: hub {drop * 100f:0.0} cm lower, bulge x{look.Bulge:0.00}, squash x{look.Squash:0.000}");
            // the solver runs it on its smaller radius: the wheel's centre, with its round rim, sits lower
            Assert.That(drop, Is.InRange(0.05f, 0.11f), "the flat wheel sits low");
            Assert.AreEqual(Node(whole, "Steer_FL").localScale, steer.localScale, "the rim is not squashed with the tyre");
            Assert.AreNotSame(wheel, tyre.parent, "the tyre is drawn in a frame that does not spin");
            (tall, length) = Outline(tyre, steer, radius);
            Assert.AreEqual(2f * look.Squash * radius, tall, 0.003f, "a little flatter");
            Assert.AreEqual(2f * radius, length, 0.003f);
            Transform patch = Node(flat, "Tyre bulge FL");
            Assert.IsNotNull(patch, "the rubber squeezed out at the road (HIGH)");
            Assert.IsTrue(patch.gameObject.activeInHierarchy, "standing on the road");
            Assert.AreEqual(0f, Vector3.Dot(patch.position - (flat.Tyres.Hub(0) - steer.up * (radius - look.HubDropM)), steer.up), 0.002f, "at the road under the hub");

            // rolled on: the wheel turns inside the frame, the squash stays at the road
            double angle = flat.Rig.WheelAngle;
            flat.Rig.Body.linearVelocity = Vector3.forward * 3f;
            yield return Frames(20);
            Assert.Greater(System.Math.Abs(flat.Rig.WheelAngle - angle), 0.5, "the wheel turned");
            (tall, length) = Outline(tyre, steer, radius);
            Assert.AreEqual(2f * look.Squash * radius, tall, 0.003f, "still flatter up and down, not turned with the wheel");
            Assert.AreEqual(2f * radius, length, 0.003f);

            // four new tyres: back on the wheel, round
            flat.Tyres.Repair();
            yield return Frames(2);
            Assert.AreSame(wheel, tyre.parent);
            Assert.IsFalse(patch.gameObject.activeInHierarchy);
            (tall, length) = Outline(tyre, steer, radius);
            Assert.AreEqual(2f * radius, tall, 0.003f, "round again");
        }

        [UnityTest]
        public IEnumerator TheHelicoptersMainRotorHasFourBlades()
        {
            var host = new GameObject("Helicopter test");
            made.Add(host);
            var heli = host.AddComponent<PoliceHelicopter>();
            heli.Call(new WantedPoint(0, 0, 0), 60);
            yield return Frames(1);
            Assert.IsNotNull(heli.Model, "built");
            Transform rotor = heli.Model.Find("Main rotor");
            Assert.IsNotNull(rotor, "Main rotor");
            Assert.AreEqual(4, rotor.childCount, "four blades (four bars through the hub read as eight)");
            foreach (Transform blade in rotor)
            {
                float reach = blade.localPosition.magnitude, half = blade.localScale.z / 2f;
                Assert.Greater(reach - half, 0.1f, $"{blade.name}: out from the hub, not through it");
                Assert.AreEqual(4.8f, reach + half, 0.01f, $"{blade.name}: 9.6 m across");
            }
            heli.Dismiss();
        }
    }
}
