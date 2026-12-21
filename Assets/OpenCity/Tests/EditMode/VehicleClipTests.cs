using System.Linq;
using NUnit.Framework;
using OpenCity.EditorTools.Characters;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane U5e: the vehicle takes on the player prefab through our own pose player (<see cref="VehiclePose"/>), with the player
    /// root placed from the sidecar's root track and the car at the origin. The skeleton must come out where the tool put it:
    /// hips and both wrists on the sidecar's tracks in every frame of all 30 takes, the hips on the seat anchors of the CarEntry
    /// data when the enter ends and in the seated idle. Seat contact comes from 0.15 s before the browser's 3.05 s (the Linden)
    /// to 0.55 s after it: the cleared takes duck under the roof before they sit (the browser's go through it), and the
    /// Tolvan's climb waits on the ground while its door swings full open. It always comes before the door closes (4.15 s).
    /// </summary>
    public class VehicleClipTests
    {
        static string[] Cars() => new[] { "mote", "vireo", "halden", "linden", "skarv", "tolvan" };
        static string[] Takes() => Cars().SelectMany(c => new[] { "enter_d", "enter_p", "idle", "exit_d", "exit_p" }.Select(k => $"veh_{c}_{k}")).ToArray();

        sealed class Stage : System.IDisposable
        {
            public readonly GameObject Player;
            public readonly Animator Anim;
            public readonly VehiclePose Pose;

            public Stage()
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerAssetBuilder.PrefabPath);
                Assert.IsNotNull(prefab, PlayerAssetBuilder.PrefabPath);
                Player = Object.Instantiate(prefab);
                Anim = Player.GetComponentInChildren<Animator>();
                Pose = new VehiclePose(Anim, Player.transform);
                Assert.IsTrue(Pose.Ready, Pose.Problem);
            }

            public void Sample(VehicleClip clip, float t)
            {
                clip.Root(t, out Vector3 js, out float yaw);
                Player.transform.SetPositionAndRotation(CarFrame.Point(js), CarFrame.YawRotation(yaw));
                Pose.Apply(clip, t, null, 0f, 1f, 1f);
            }

            public Vector3 At(HumanBodyBones bone) => Anim.GetBoneTransform(bone).position;
            public void Dispose() => Object.DestroyImmediate(Player);
        }

        static VehicleClip Clip(string take)
        {
            var clip = VehicleClips.Get(take);
            Assert.IsNotNull(clip, $"player-vehicles.json has {take}");
            return clip;
        }

        static float Time(VehicleClip clip, int frame) => clip.loop ? frame / clip.Fps : Mathf.Min(clip.duration, frame / clip.Fps);

        [Test]
        public void PoseFileMatchesTheSidecar()
        {
            var data = VehiclePoseData.Load();
            Assert.IsNotNull(data, "Resources/player-vehicles-pose.bytes (tools/character/bake-vehicle-clips.mjs)");
            Assert.AreEqual(60, data.Fps);
            Assert.That(data.Takes.Select(t => t.Name), Is.EquivalentTo(Takes()));
            foreach (var t in data.Takes) Assert.AreEqual(Clip(t.Name).frames, t.Frames, t.Name);
        }

        [Test]
        public void HipsAndWristsLandOnTheSidecarTracks([ValueSource(nameof(Takes))] string take)
        {
            var clip = Clip(take);
            using var stage = new Stage();
            float hips = 0f, left = 0f, right = 0f;
            for (int k = 0; k < clip.frames; k++)
            {
                float t = Time(clip, k);
                stage.Sample(clip, t);
                hips = Mathf.Max(hips, Vector3.Distance(stage.At(HumanBodyBones.Hips), EntryTestData.ToUnity(clip.hips, k * 3)));
                left = Mathf.Max(left, Vector3.Distance(stage.At(HumanBodyBones.LeftHand), EntryTestData.ToUnity(clip.handL, k * 3)));
                right = Mathf.Max(right, Vector3.Distance(stage.At(HumanBodyBones.RightHand), EntryTestData.ToUnity(clip.handR, k * 3)));
            }
            TestContext.WriteLine($"{take}: hips {hips * 1000f:0.00} mm, left wrist {left * 1000f:0.00} mm, right wrist {right * 1000f:0.00} mm over {clip.frames} frames");
            Assert.Less(hips, 0.001f, "hips (m)");
            Assert.Less(Mathf.Max(left, right), 0.005f, "wrists (m)");
        }

        /// <summary>Lane night-manifest: he shuts the door with the elbow under the shoulder and the wrist at the chest or lower (the
        /// Tolvan's door ends 1.2 m up; its takes had the elbow over the shoulder and the wrist level with it).</summary>
        [Test]
        public void PushesTheDoorShutWithTheElbowDown([ValueSource(nameof(Cars))] string car, [Values("exit_d", "exit_p")] string way)
        {
            var clip = Clip($"veh_{car}_{way}");
            var push = clip.holds.Last();
            Assert.AreEqual("door-push", push.what);
            bool left = push.hand == "L";
            using var stage = new Stage();
            float wrist = 9f, elbow = 9f;
            for (float t = push.from; t <= push.to; t += 1f / 60f)
            {
                stage.Sample(clip, t);
                float shoulder = stage.At(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm).y;
                wrist = Mathf.Min(wrist, shoulder - stage.At(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand).y);
                elbow = Mathf.Min(elbow, shoulder - stage.At(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm).y);
            }
            TestContext.WriteLine($"{clip.name}: at least {wrist * 100f:0} cm from the shoulder down to the wrist, {elbow * 100f:0} to the elbow");
            Assert.Greater(elbow, 0.15f, "the elbow hangs under the shoulder (m)");
            Assert.Greater(wrist, 0.1f, "the hand pushes under shoulder height (m)");
        }

        [Test]
        public void EnterReachesTheSeat([ValueSource(nameof(Cars))] string car)
        {
            var clip = Clip($"veh_{car}_enter_d");
            CheckHipsOnSeat(clip.name, clip.EventTime("seat_contact"), 0.1f);
            CheckHipsOnSeat(clip.name, clip.duration, 0.03f);
        }

        /// <summary>The passenger side: onto its own seat, then over the console into the driver's, in the idle's first pose (no
        /// slide through the car in the cross-fade); the exit starts there.</summary>
        [Test]
        public void PassengerTakesMeetTheDriverIdle([ValueSource(nameof(Cars))] string car)
        {
            CheckHipsOnSeat($"veh_{car}_enter_p", Clip($"veh_{car}_enter_p").EventTime("seat_contact"), 0.1f);
            using var stage = new Stage();
            var enter = Clip($"veh_{car}_enter_p");
            var exit = Clip($"veh_{car}_exit_p");
            Assert.AreEqual("driver", enter.endSeat);
            Assert.AreEqual("driver", exit.startSeat);
            stage.Sample(Clip($"veh_{car}_idle"), 0f);
            var bones = new[] { HumanBodyBones.Hips, HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg };
            var idle = bones.Select(b => stage.At(b)).ToArray();
            foreach (var (clip, t) in new[] { (enter, enter.duration), (exit, 0f) })
            {
                stage.Sample(clip, t);
                for (int i = 0; i < bones.Length; i++) Assert.Less(Vector3.Distance(stage.At(bones[i]), idle[i]), 0.01f, $"{clip.name} t={t:0.00}: {bones[i]} against the idle's first frame");
            }
        }

        /// <summary>The hand-back keeps the take's last place only within NearFloor of the seat's exit point; further off the player
        /// would be moved.</summary>
        [Test]
        public void ExitEndsByTheExitPoint([ValueSource(nameof(Cars))] string car, [Values("exit_d", "exit_p")] string kind)
        {
            var clip = Clip($"veh_{car}_{kind}");
            clip.Root(clip.duration, out Vector3 js, out _);
            var exit = CarEntryData.Car(clip.car).Seat(clip.seat).exit;
            Assert.Less(new Vector2(js.x - exit[0], js.z - exit[2]).magnitude, CarEntry.NearFloor, $"{clip.name} ends at {js:F3}");
        }

        [Test]
        public void SeatedIdleStartsOnTheSeat([ValueSource(nameof(Cars))] string car) => CheckHipsOnSeat($"veh_{car}_idle", 0f, 0.03f);

        static void CheckHipsOnSeat(string take, float t, float within)
        {
            var clip = Clip(take);
            using var stage = new Stage();
            stage.Sample(clip, t);
            Vector3 seat = EntryTestData.ToUnity(EntryTestData.Car(clip.car).GetSeat(clip.seat).anchors.seat), hips = stage.At(HumanBodyBones.Hips);
            Assert.Less(Vector3.Distance(hips, seat), within, $"{take} t={t:0.000}: hips {hips:F4} vs seat anchor {seat:F4}");
        }

        /// <summary>At the enter's first frame the body stands at the driver door (Unity +X) facing into the car (Unity -X) on
        /// two feet: catches a left/right mirror or a yaw sign flip between the bake and the CarFrame conversion.</summary>
        [Test]
        public void EnterStartsAtTheDriverDoorFacingTheCar([ValueSource(nameof(Cars))] string car)
        {
            var clip = Clip($"veh_{car}_enter_d");
            using var stage = new Stage();
            stage.Sample(clip, 0f);
            Assert.Greater(stage.At(HumanBodyBones.Hips).x, 0.6f, "starts on the driver side (Unity +X)");
            Vector3 facing = Vector3.Cross(stage.At(HumanBodyBones.RightUpperArm) - stage.At(HumanBodyBones.LeftUpperArm), Vector3.up);
            facing.y = 0f;
            Assert.Greater(Vector3.Dot(facing.normalized, Vector3.left), 0.7f, $"faces the car (Unity -X), facing {facing.normalized:F3}");
            float root = stage.Player.transform.position.y;
            foreach (var foot in new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot })
                Assert.That(stage.At(foot).y - root, Is.InRange(0.04f, 0.16f), $"{foot} stands on the ground");
        }

        /// <summary>Weight 0 leaves the bones alone, half weight lands between, and the mix of two takes ends on the second.</summary>
        [Test]
        public void PoseBlends()
        {
            var enter = Clip("veh_mote_enter_d");
            var idle = Clip("veh_mote_idle");
            using var stage = new Stage();
            Vector3 hand() => stage.At(HumanBodyBones.RightHand);
            stage.Sample(idle, 0f);
            Vector3 seated = hand();
            stage.Pose.Apply(enter, 0f, null, 0f, 1f, 0f);
            Assert.Less(Vector3.Distance(hand(), seated), 1e-5f, "weight 0");
            stage.Pose.Apply(idle, 0f, enter, enter.duration, 1f, 1f);
            Assert.Less(Vector3.Distance(hand(), seated), 1e-5f, "mix 1");
            stage.Pose.Apply(idle, 0f, enter, 0f, 0.5f, 1f);
            Vector3 mid = stage.At(HumanBodyBones.Hips);
            stage.Pose.Apply(enter, 0f, null, 0f, 1f, 1f);
            Vector3 a = stage.At(HumanBodyBones.Hips);
            stage.Sample(idle, 0f);
            Assert.Less(Vector3.Distance(mid, Vector3.Lerp(a, stage.At(HumanBodyBones.Hips), 0.5f)), 1e-4f, "mix 0.5");
        }

        [Test]
        public void PrefabArmsTakeHandIkWithoutARig()
        {
            // CarEntry solves the arms on the humanoid bones (LimbIK): the prefab carries only our own components
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerAssetBuilder.PrefabPath);
            foreach (var b in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                Assert.IsNotNull(b, "a component whose script is missing");
                StringAssert.StartsWith("OpenCity", b.GetType().Namespace, b.GetType().FullName);
            }
            using var stage = new Stage();
            foreach (var arm in new[] { LimbIK.LeftArm(stage.Anim), LimbIK.RightArm(stage.Anim) })
            {
                Assert.IsNotNull(arm, "an arm's humanoid bones");
                float length = Vector3.Distance(arm.Upper.position, arm.Lower.position) + Vector3.Distance(arm.Lower.position, arm.End.position);
                Vector3 target = arm.Upper.position + stage.Anim.transform.forward * (length * 0.7f) - stage.Anim.transform.up * 0.1f;
                arm.Solve(target, 1f);
                Assert.Less(Vector3.Distance(arm.End.position, target), 0.001f, arm.End.name);
            }
        }
    }
}
