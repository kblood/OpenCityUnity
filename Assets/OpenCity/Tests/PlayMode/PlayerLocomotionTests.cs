using System.Collections;
using System.Linq;
using NUnit.Framework;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// The player on the locomotion stub at a fixed 60 fps (Time.captureFramerate): walking on the flat and over the ramps and
    /// stairs keeps planted feet within 5 cm (FootIK's drift log), and the gaits reach their speeds. The intent is set directly
    /// (the device path is the smoke route's job).
    /// </summary>
    public class PlayerLocomotionTests
    {
        GameObject stub, player;
        PlayerMotor motor;
        FootIK feet;

        [UnitySetUp]
        public IEnumerator Spawn()
        {
            Time.captureFramerate = 60;
            stub = LocomotionStub.Build();
            var prefab = Resources.Load<GameObject>(PlayerRoute.PrefabResource);
            Assert.IsNotNull(prefab, "Resources/" + PlayerRoute.PrefabResource);
            player = Object.Instantiate(prefab, new Vector3(0f, 0.02f, 2f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            feet = player.GetComponentInChildren<FootIK>();
            motor.readDevices = false;
            motor.Intent = default;
            yield return null;
            Physics.SyncTransforms();
            for (int i = 0; i < 20; i++) yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            Object.Destroy(player);
            Object.Destroy(stub);
            yield return null;
        }

        IEnumerator Go(float speed, float seconds, string segment)
        {
            feet.FlushStances();
            feet.Segment = segment;
            motor.Intent = new PlayerIntent { Move = speed > 0f ? Vector2.up : Vector2.zero, Speed = speed };
            int frames = Mathf.RoundToInt(seconds * 60f);
            for (int i = 0; i < frames; i++) yield return null;
        }

        void AssertDrift(string segment, int minStances)
        {
            feet.FlushStances();
            var s = feet.Drift.Stances.Where(x => x.Segment == segment).ToList();
            Assert.GreaterOrEqual(s.Count, minStances, $"{segment}: stances");
            float worst = s.Max(x => x.FinalM);
            TestContext.WriteLine($"[drift] {feet.quality} {segment}: {s.Count} stances, worst {worst * 100:0.00} cm (animation alone {s.Max(x => x.RawM) * 100:0.00} cm), straightest leg {s.Max(x => x.Stretch):0.000}, speed {motor.PlanarSpeed:0.000} m/s");
            foreach (var x in s.Where(x => x.FinalM > 0.02f))
                TestContext.WriteLine($"[drift]   {x.Foot} {x.FinalM * 100:0.00} cm over {x.Frames} frames, leg {x.Stretch:0.000}");
            Assert.LessOrEqual(worst, PlayerRoute.DriftLimit, $"{segment}: worst planted-foot drift {worst * 100:0.0} cm");
        }

        [UnityTest]
        public IEnumerator GaitsOnTheFlatKeepFeetPlanted()
        {
            yield return Go(PlayerInputReader.WalkSpeed, 3f, "walk");
            Assert.AreEqual(PlayerInputReader.WalkSpeed, motor.PlanarSpeed, 0.05f);
            AssertDrift("walk", 4);
            yield return Go(PlayerInputReader.JogSpeed, 2f, "jog");
            Assert.AreEqual(PlayerInputReader.JogSpeed, motor.PlanarSpeed, 0.05f);
            AssertDrift("jog", 3);
            yield return Go(PlayerInputReader.SprintSpeed, 2f, "sprint");
            Assert.AreEqual(PlayerInputReader.SprintSpeed, motor.PlanarSpeed, 0.05f);
            AssertDrift("sprint", 3);
            yield return Go(0f, 2f, "stop");
            Assert.Less(motor.PlanarSpeed, 0.01f);
            AssertDrift("stop", 1);
        }

        static readonly FootIK.Quality[] Qualities = { FootIK.Quality.Minimal, FootIK.Quality.Low, FootIK.Quality.Medium, FootIK.Quality.High };

        [UnityTest]
        public IEnumerator TurnInPlaceSteps([ValueSource(nameof(Qualities))] FootIK.Quality quality)
        {
            feet.quality = quality;
            feet.Segment = "turn";
            feet.ReachTrace = new System.Collections.Generic.List<string>();
            int before = feet.Steps;
            motor.Intent = new PlayerIntent { Move = Vector2.down, Speed = PlayerInputReader.WalkSpeed };
            bool turned = false;
            for (int i = 0; i < 40; i++) { yield return null; turned |= motor.TurningInPlace; }
            motor.Intent = default;
            for (int i = 0; i < 90; i++) yield return null;
            Assert.IsTrue(turned, "turned in place");
            Assert.Greater(feet.Steps, before, "the stepper moved a foot");
            Assert.AreEqual(180f, Mathf.Abs(Mathf.DeltaAngle(0f, motor.Yaw)), 15f);
            // As the smoke route does: walk toward the camera, stop, back (W, another 180), stop, then 90 degrees right (D).
            foreach (var (move, frames) in new[] { (Vector2.down, 57), (Vector2.zero, 60), (Vector2.up, 57), (Vector2.zero, 60), (Vector2.right, 36), (Vector2.zero, 60) })
            {
                motor.Intent = new PlayerIntent { Move = move, Speed = move == Vector2.zero ? 0f : PlayerInputReader.WalkSpeed };
                for (int i = 0; i < frames; i++) yield return null;
            }
            Assert.AreEqual(90f, Mathf.DeltaAngle(0f, motor.Yaw), 15f);
            foreach (var line in feet.ReachTrace) TestContext.WriteLine("[reach] " + line);
            AssertDrift("turn", 1);
        }

        [UnityTest]
        public IEnumerator RampsAndStairs([ValueSource(nameof(Qualities))] FootIK.Quality quality)
        {
            feet.quality = quality;
            feet.ReachTrace = new System.Collections.Generic.List<string>();
            motor.Teleport(new Vector3(0f, 0.02f, LocomotionStub.SlopeUpStart - 3f), 0f);
            feet.ResetFeet();
            for (int i = 0; i < 10; i++) yield return null;
            motor.Intent = new PlayerIntent { Move = Vector2.up, Speed = PlayerInputReader.WalkSpeed };
            float maxY = 0f;
            var pelvis = new System.Collections.Generic.Dictionary<string, (float sum, float min, int n)>();
            for (int i = 0; i < 60 * 24 && motor.transform.position.z < LocomotionStub.StairsEnd + 2f; i++)
            {
                string seg = LocomotionStub.SegmentAt(motor.transform.position.z);
                if (seg != feet.Segment) { feet.FlushStances(); feet.Segment = seg; }
                maxY = Mathf.Max(maxY, motor.transform.position.y);
                yield return null;
                pelvis.TryGetValue(seg, out var p);
                pelvis[seg] = (p.sum + feet.PelvisOffset, Mathf.Min(p.min, feet.PelvisOffset), p.n + 1);
            }
            foreach (var kv in pelvis) TestContext.WriteLine($"[pelvis] {quality} {kv.Key}: mean {kv.Value.sum / kv.Value.n * 100:0.0} cm, lowest {kv.Value.min * 100:0.0} cm");
            TestContext.WriteLine($"[pelvis] {quality} releases {feet.Releases} (straight leg {feet.ReachReleases}), steps {feet.Steps}");
            Assert.Greater(motor.transform.position.z, LocomotionStub.StairsEnd + 1.5f, "got over the course");
            Assert.Greater(maxY, LocomotionStub.SlopeTop - 0.05f, "climbed the ramp");
            foreach (var line in feet.ReachTrace) TestContext.WriteLine("[reach] " + line);
            foreach (var seg in new[] { "slope-up", "slope-down", "stairs-up", "stairs-down" }) AssertDrift(seg, 1);
        }
    }
}
