using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.City;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// U1 acceptance (docs/SLICE_PLAN.md 6): crossing a 768 m rebase leaves no position jump over 1 mm on the player or on
    /// Rigidbodies. World positions are engine positions plus the origin, in doubles; each step's world displacement must
    /// equal velocity times the step, and a resting body must not move in world space, across the shift.
    /// </summary>
    public class FloatingOriginTests
    {
        readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void Clean()
        {
            foreach (var go in made) if (go != null) UnityEngine.Object.Destroy(go);
            made.Clear();
        }

        GameObject Make(string name, PrimitiveType? shape = null)
        {
            var go = shape.HasValue ? GameObject.CreatePrimitive(shape.Value) : new GameObject(name);
            go.name = name;
            made.Add(go);
            return go;
        }

        /// <summary>A stand-in player moved by its own Update (like a character controller), velocity in m/s.</summary>
        sealed class Mover : MonoBehaviour
        {
            public Vector3 velocity;
            void Update() => transform.position += velocity * Time.deltaTime;
        }

        /// <summary>Runs after FloatingOrigin each frame: world positions (engine + origin) against what the velocities predict.</summary>
        [DefaultExecutionOrder(20000)]
        sealed class Probe : MonoBehaviour
        {
            public FloatingOrigin origin;
            public Rigidbody body, rest;
            public Transform kinematic, player;
            public Vector3 velocity;
            public readonly List<string> log = new List<string>();
            public double worstBody, worstShown, worstPlayer, worstRest, lastBody;
            double lastShown, lastPlayer, restStart, kinStart;
            int fixedSteps;
            bool started;

            double World(float x) => x + origin.OriginX;

            void FixedUpdate() { if (started) fixedSteps++; }

            void LateUpdate()
            {
                double b = World(body.position.x), shown = World(body.transform.position.x), p = World(player.position.x);
                if (!started)
                {
                    started = true;
                    restStart = World(rest.position.x);
                    kinStart = World(kinematic.position.x);
                }
                else
                {
                    worstBody = Math.Max(worstBody, Math.Abs((b - lastBody) - velocity.x * Time.fixedDeltaTime * fixedSteps));
                    // The interpolated transform trails the physics pose by between 0 and one fixed step of travel (batchmode
                    // test players do not interpolate, so it may sit on the pose); any shift artefact lands outside that window.
                    double lag = (b - shown) / velocity.x, window = Time.fixedDeltaTime;
                    double shownError = lag < 0 ? -lag * Math.Abs(velocity.x) : lag > window ? (lag - window) * Math.Abs(velocity.x) : 0;
                    if (shownError > 0.001 && log.Count < 12)
                        log.Add($"frame {Time.frameCount} shifts {origin.ShiftCount}: transform trails the body by {lag * 1000:0.000} ms of travel");
                    worstShown = Math.Max(worstShown, shownError);
                    worstPlayer = Math.Max(worstPlayer, Math.Abs((p - lastPlayer) - velocity.x * Time.deltaTime));
                    worstRest = Math.Max(worstRest, Math.Abs(World(rest.position.x) - restStart));
                    worstRest = Math.Max(worstRest, Math.Abs(World(kinematic.position.x) - kinStart));
                }
                lastBody = b;
                lastShown = shown;
                lastPlayer = p;
                fixedSteps = 0;
            }
        }

        [UnityTest]
        public IEnumerator CrossingTheRebaseMovesNothingInWorldSpace()
        {
            var origin = Make("Origin").AddComponent<FloatingOrigin>();
            int shifts = 0;
            origin.Shifted += _ => shifts++;

            // Moving dynamic body heading out along Unity -x (JS +x), interpolated like a vehicle would be.
            var bodyGo = Make("Body", PrimitiveType.Capsule);
            bodyGo.transform.position = new Vector3(-420f, 1f, 5f);
            var body = bodyGo.AddComponent<Rigidbody>();
            body.useGravity = false;
            body.linearDamping = 0f;
            body.angularDamping = 0f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            var v = new Vector3(-40f, 0f, 0f);
            body.linearVelocity = v;

            // A body at rest near the rebase line, and a kinematic one.
            var restGo = Make("Rest", PrimitiveType.Cube);
            restGo.transform.position = new Vector3(-470.25f, 0.5f, -3f);
            var rest = restGo.AddComponent<Rigidbody>();
            rest.useGravity = false;
            rest.isKinematic = false;
            var kinGo = Make("Kinematic", PrimitiveType.Sphere);
            kinGo.transform.position = new Vector3(-455.5f, 2f, 9f);
            kinGo.AddComponent<Rigidbody>().isKinematic = true;

            // The player: transform-driven, followed by the origin.
            var player = Make("Player", PrimitiveType.Capsule);
            player.transform.position = new Vector3(-430f, 1f, 0f);
            UnityEngine.Object.Destroy(player.GetComponent<Collider>());
            var mover = player.AddComponent<Mover>();
            mover.velocity = v;
            origin.focus = player.transform;

            var probe = Make("Probe").AddComponent<Probe>();
            probe.origin = origin; probe.body = body; probe.rest = rest; probe.kinematic = kinGo.transform; probe.player = player.transform; probe.velocity = v;
            float until = Time.time + 4f;
            while (Time.time < until) yield return null;
            double worstBody = probe.worstBody, worstShown = probe.worstShown, worstPlayer = probe.worstPlayer, worstRest = probe.worstRest, lastBody = probe.lastBody;
            Debug.Log($"[u1] rebase: {shifts} shift(s), origin x {origin.OriginX}, body world x {lastBody:0.000}; worst step error body {worstBody * 1000:0.0000} mm (interpolated transform outside its lag window by {worstShown * 1000:0.0000} mm), player {worstPlayer * 1000:0.0000} mm, resting bodies {worstRest * 1000:0.0000} mm");
            foreach (var line in probe.log) Debug.Log("[u1] " + line);
            Assert.That(shifts, Is.GreaterThanOrEqualTo(1), "the walk should cross the rebase line (384 + 64 m)");
            Assert.That(worstBody, Is.LessThanOrEqualTo(0.001));
            Assert.That(worstShown, Is.LessThanOrEqualTo(0.001));
            Assert.That(worstPlayer, Is.LessThanOrEqualTo(0.001));
            Assert.That(worstRest, Is.LessThanOrEqualTo(0.001));
        }
    }
}
