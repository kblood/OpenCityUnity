using System;
using System.Linq;
using NUnit.Framework;
using OpenCity.EditorTools.Characters;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane U5e: the vehicle takes keep their pose through the FBX and Humanoid path. A take is sampled on an instance of the
    /// player prefab whose root is placed from the sidecar's root track (JS car frame -> Unity: x negated, yaw negated, car
    /// at the origin), and the Unity Hips bone must land on the sidecar's hips sample (within 2 cm) and on the seat anchor of
    /// the CarEntry data (within 3 cm): at seat contact of the driver enter (t = 3.05 s) and at the start of the seated idle.
    /// </summary>
    public class VehicleClipTests
    {
        const float SeatContact = 3.05f;
        static string[] Cars() => PlayerAssetBuilder.VehicleCars;

        [Test]
        public void EnterReachesTheSeatAtSeatContact([ValueSource(nameof(Cars))] string car) => CheckHipsOnSeat($"veh_{car}_enter_d", SeatContact);

        [Test]
        public void SeatedIdleStartsOnTheSeat([ValueSource(nameof(Cars))] string car) => CheckHipsOnSeat($"veh_{car}_idle", 0f);

        /// <summary>At the enter's first frame the body stands at the driver door (Unity +X) facing into the car (Unity -X):
        /// catches a left/right mirror or a yaw sign flip between the bake, the FBX and the CarFrame conversion.</summary>
        [Test]
        public void EnterStartsAtTheDriverDoorFacingTheCar([ValueSource(nameof(Cars))] string car)
        {
            var (info, clip) = LoadTake($"veh_{car}_enter_d");
            var pose = Sample(info, clip, 0);
            Assert.Greater(pose.Hips.x, 0.6f, $"{info.name}: starts on the driver side (Unity +X), hips {pose.Hips:F3}");
            Vector3 right = pose.RightShoulder - pose.LeftShoulder;
            Vector3 facing = Vector3.Cross(right, Vector3.up);
            facing.y = 0f;
            Assert.Greater(Vector3.Dot(facing.normalized, Vector3.left), 0.7f, $"{info.name}: faces the car (Unity -X), facing {facing.normalized:F3} ({pose.Sampler})");
        }

        static void CheckHipsOnSeat(string take, float t)
        {
            var (info, clip) = LoadTake(take);
            int k = Mathf.Clamp(Mathf.RoundToInt(t * 60f), 0, info.frames - 1);
            var pose = Sample(info, clip, k);
            var expected = EntryTestData.ToUnity(info.hips, k * 3);
            var seat = EntryTestData.ToUnity(EntryTestData.Car(info.car).GetSeat(info.seat).anchors.seat);
            Assert.Less(Vector3.Distance(pose.Hips, expected), 0.02f,
                $"{take} t={k / 60f:0.000}: Unity hips {pose.Hips:F4} vs sidecar hips {expected:F4} ({pose.Sampler})");
            Assert.Less(Vector3.Distance(pose.Hips, seat), 0.03f,
                $"{take} t={k / 60f:0.000}: Unity hips {pose.Hips:F4} vs seat anchor {seat:F4} ({pose.Sampler})");
        }

        static (EntryTestData.SidecarClip info, AnimationClip clip) LoadTake(string take)
        {
            var info = EntryTestData.Clip(take);
            Assert.IsTrue(PlayerAssetBuilder.LoadClips().TryGetValue(take, out var clip),
                $"{take} imported from {info.fbx} (Player@Vehicle_*.fbx, tools/character/bake-vehicle-clips.mjs, then Ci.BuildPlayerAssets)");
            Assert.IsTrue(clip.humanMotion, $"{take} is a Humanoid clip");
            return (info, clip);
        }

        struct SampledPose
        {
            public Vector3 Hips, LeftShoulder, RightShoulder;
            public string Sampler;
        }

        /// <summary>
        /// The pose of sidecar frame <paramref name="k"/> (clip time k/60) on a fresh player prefab instance whose root sits on
        /// the root track sample (car frame = world, the car at the origin). Sampled with a manual PlayableGraph
        /// (AnimationClipPlayable, Evaluate); if that leaves the bones where they were, with AnimationMode, then with
        /// AnimationClip.SampleAnimation.
        /// </summary>
        static SampledPose Sample(EntryTestData.SidecarClip info, AnimationClip clip, int k)
        {
            float t = Mathf.Min(k / 60f, clip.length);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerAssetBuilder.PrefabPath);
            Assert.IsNotNull(prefab, PlayerAssetBuilder.PrefabPath);
            var player = Object.Instantiate(prefab);
            try
            {
                player.transform.SetPositionAndRotation(EntryTestData.ToUnity(info.root, k * 4),
                    Quaternion.Euler(0f, EntryTestData.UnityYaw(info.root[k * 4 + 3]), 0f));
                var anim = player.GetComponentInChildren<Animator>();
                Assert.IsNotNull(anim, "the prefab's Animator");
                anim.runtimeAnimatorController = null; // only the sampled clip drives the bones
                anim.applyRootMotion = false;
                Transform hips = Bone(anim, HumanBodyBones.Hips), left = Bone(anim, HumanBodyBones.LeftUpperArm), right = Bone(anim, HumanBodyBones.RightUpperArm);
                Vector3 before = hips.position;
                SampledPose Read(string sampler) => new SampledPose { Hips = hips.position, LeftShoulder = left.position, RightShoulder = right.position, Sampler = sampler };
                bool Moved() => (hips.position - before).sqrMagnitude > 1e-8f;

                var graph = PlayableGraph.Create("VehicleClipTests");
                try
                {
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var output = AnimationPlayableOutput.Create(graph, "pose", anim);
                    var playable = AnimationClipPlayable.Create(graph, clip);
                    playable.SetApplyFootIK(false);
                    playable.SetTime(t);
                    output.SetSourcePlayable(playable);
                    graph.Evaluate(0f);
                    graph.Evaluate(0f);
                    if (Moved()) return Read("PlayableGraph");
                }
                finally { graph.Destroy(); }

                bool started = !AnimationMode.InAnimationMode();
                if (started) AnimationMode.StartAnimationMode();
                try
                {
                    AnimationMode.BeginSampling();
                    AnimationMode.SampleAnimationClip(anim.gameObject, clip, t);
                    AnimationMode.EndSampling();
                    if (Moved()) return Read("AnimationMode");
                }
                finally { if (started) AnimationMode.StopAnimationMode(); }

                clip.SampleAnimation(anim.gameObject, t);
                Assert.IsTrue(Moved(), $"{clip.name}: no sampler moved the hips (PlayableGraph, AnimationMode, SampleAnimation)");
                return Read("SampleAnimation");
            }
            finally { Object.DestroyImmediate(player); }
        }

        /// <summary>A humanoid bone of the instance, through the Animator or else by the bone name Player.fbx's avatar maps.</summary>
        static Transform Bone(Animator anim, HumanBodyBones bone)
        {
            Transform t = null;
            try { t = anim.isHuman ? anim.GetBoneTransform(bone) : null; }
            catch (Exception) { t = null; }
            if (t != null) return t;
            string humanName = HumanTrait.BoneName[(int)bone];
            string boneName = ((ModelImporter)AssetImporter.GetAtPath(PlayerImport.ModelPath)).humanDescription.human
                .FirstOrDefault(h => h.humanName == humanName).boneName;
            t = anim.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == boneName);
            Assert.IsNotNull(t, $"bone {humanName} ({boneName})");
            return t;
        }
    }
}
