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

        [UnityTest]
        public IEnumerator TurnInPlaceSteps()
        {
            feet.Segment = "turn";
            int before = feet.Steps;
            motor.Intent = new PlayerIntent { Move = Vector2.down, Speed = PlayerInputReader.WalkSpeed };
            bool turned = false;
            for (int i = 0; i < 40; i++) { yield return null; turned |= motor.TurningInPlace; }
            motor.Intent = default;
            for (int i = 0; i < 90; i++) yield return null;
            Assert.IsTrue(turned, "turned in place");
            Assert.Greater(feet.Steps, before, "the stepper moved a foot");
            Assert.AreEqual(180f, Mathf.Abs(Mathf.DeltaAngle(0f, motor.Yaw)), 15f);
            AssertDrift("turn", 1);
        }

        [UnityTest]
        public IEnumerator RampsAndStairs()
        {
            motor.Teleport(new Vector3(0f, 0.02f, LocomotionStub.SlopeUpStart - 3f), 0f);
            feet.ResetFeet();
            for (int i = 0; i < 10; i++) yield return null;
            motor.Intent = new PlayerIntent { Move = Vector2.up, Speed = PlayerInputReader.WalkSpeed };
            float maxY = 0f;
            for (int i = 0; i < 60 * 24 && motor.transform.position.z < LocomotionStub.StairsEnd + 2f; i++)
            {
                string seg = LocomotionStub.SegmentAt(motor.transform.position.z);
                if (seg != feet.Segment) { feet.FlushStances(); feet.Segment = seg; }
                maxY = Mathf.Max(maxY, motor.transform.position.y);
                yield return null;
            }
            Assert.Greater(motor.transform.position.z, LocomotionStub.StairsEnd + 1.5f, "got over the course");
            Assert.Greater(maxY, LocomotionStub.SlopeTop - 0.05f, "climbed the ramp");
            foreach (var seg in new[] { "slope-up", "slope-down", "stairs-up", "stairs-down" }) AssertDrift(seg, 1);
        }
    }
}
