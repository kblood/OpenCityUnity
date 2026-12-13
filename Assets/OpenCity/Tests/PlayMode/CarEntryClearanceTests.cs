using System.Collections;
using System.Linq;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane U5e: every baked take, four poses to a frame, on the real player body and car model, with the door where the take has it: the
    /// body goes at most 2 cm into the car's outside, measured with the smoke's own probe (<see cref="CarOverlapProbe"/>).
    /// </summary>
    public class CarEntryClearanceTests
    {
        static string[] Takes() => new[] { "mote", "vireo", "halden" }.SelectMany(c => new[] { "enter_d", "enter_p", "idle", "exit_d", "exit_p" }.Select(k => $"veh_{c}_{k}")).ToArray();

        /// <summary>Poses per baked frame: a hand does 5 cm in one, enough to pass a door's edge between two clear frames.</summary>
        const int Between = 4;
        /// <summary>The furthest an elbow or a wrist goes in one baked frame (m): a jump of the arm shows as a flicker.</summary>
        const float StepLimitM = 0.12f;

        static Transform Find(Transform node, string name)
        {
            foreach (var t in node.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        [UnityTest]
        public IEnumerator TheBodyStaysOutOfTheCar([ValueSource(nameof(Takes))] string take)
        {
            var clip = VehicleClips.Get(take);
            Assert.IsNotNull(clip, take);
            var player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource));
            foreach (var b in player.GetComponentsInChildren<Behaviour>(true)) b.enabled = false;
            var model = Object.Instantiate(CarCatalog.Model(clip.car)).transform;
            model.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var pose = new VehiclePose(player.GetComponentInChildren<Animator>(true), player.transform);
            Assert.IsTrue(pose.Ready, pose.Problem);
            using var probe = new CarOverlapProbe(player.transform, model);
            Assert.Greater(probe.CapsuleCount, 50, "body capsules");
            Assert.Greater(probe.PartCount, 10, "car parts");
            Assert.AreEqual(0, probe.SkippedMeshes, "unreadable car meshes");
            var door = string.IsNullOrEmpty(clip.doorNode) ? null : Find(model, clip.doorNode);
            Quaternion closed = door != null ? door.localRotation : Quaternion.identity;
            var worst = new CarOverlapProbe.Result();
            var perBone = new System.Collections.Generic.Dictionary<string, (float M, string At)>();
            int over = 0;
            var animator = player.GetComponentInChildren<Animator>(true);
            var arms = new[] { HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightHand }.Select(animator.GetBoneTransform).ToArray();
            var last = new Vector3[arms.Length];
            float step = 0f;
            string stepAt = "";
            int steps = clip.loop ? clip.frames : (clip.frames - 1) * Between + 1;
            for (int k = 0; k < steps; k++)
            {
                float t = clip.loop ? k / clip.Fps : Mathf.Min(clip.duration, k / (clip.Fps * Between));
                clip.Root(t, out Vector3 js, out float yaw);
                player.transform.SetPositionAndRotation(CarFrame.Point(js), CarFrame.YawRotation(yaw));
                pose.Apply(clip, t, null, 0f, 1f, 1f);
                if (clip.loop || k % Between == 0)
                    for (int i = 0; i < arms.Length; i++)
                    {
                        float moved = k > 0 ? Vector3.Distance(arms[i].position, last[i]) : 0f;
                        if (moved > step) { step = moved; stepAt = $"{arms[i].name} at {t:0.00} s"; }
                        last[i] = arms[i].position;
                    }
                if (door != null) door.localRotation = CarFrame.Door(closed, clip.openAngle, clip.Float(clip.door, t));
                var now = new CarOverlapProbe.Result();
                probe.Sample(now, t);
                if (now.MaxM > CarOverlapProbe.LimitM) over++;
                if (now.MaxM > 0f && (!perBone.TryGetValue(now.Bone, out var b) || now.MaxM > b.M)) perBone[now.Bone] = (now.MaxM, $"{now.Part} at {t:0.00} s");
                if (now.MaxM > worst.MaxM) worst = now;
            }
            TestContext.WriteLine($"[clearance] {take}: worst {worst.MaxM * 100f:0.0} cm ({worst.Bone} in {worst.Part} at {worst.T:0.00} s), {over} of {steps} poses over 2 cm; fastest arm {step * 100f:0.0} cm a frame ({stepAt})");
            foreach (var b in perBone.OrderByDescending(x => x.Value.M).Take(6)) TestContext.WriteLine($"[clearance]   {b.Key}: {b.Value.M * 100f:0.0} cm, {b.Value.At}");
            Object.Destroy(player);
            Object.Destroy(model.gameObject);
            yield return null;
            Assert.LessOrEqual(worst.MaxM, CarOverlapProbe.LimitM, $"{take}: {worst.Bone} in {worst.Part} at {worst.T:0.00} s");
            Assert.LessOrEqual(step, StepLimitM, $"{take}: {stepAt} jumps");
        }
    }
}
