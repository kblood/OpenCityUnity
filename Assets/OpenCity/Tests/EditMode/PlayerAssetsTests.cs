using System.Linq;
using NUnit.Framework;
using OpenCity.EditorTools.Characters;
using OpenCity.Player;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>The player character's import (lane U7a): avatar, clips, contact curves, controller, prefab, gait math.</summary>
    public class PlayerAssetsTests
    {
        static PlayerLocomotionMeta Meta() => PlayerLocomotionMeta.Load() ?? throw new AssertionException("player-locomotion.json missing");

        [Test]
        public void ContactCurveFollowsTheStanceWindows()
        {
            var walk = Meta().Find("walk");
            var l = PlayerImport.ContactCurve(walk.contactsLeft, walk.frames);
            var r = PlayerImport.ContactCurve(walk.contactsRight, walk.frames);
            // Walk: the left foot plants at phase 0 for ~0.59 of the cycle, the right half a cycle later (wrapping the seam).
            Assert.AreEqual(1f, l.Evaluate(0.3f), 1e-4);
            Assert.AreEqual(0f, l.Evaluate(0.75f), 1e-4);
            Assert.AreEqual(1f, r.Evaluate(0.75f), 1e-4);
            Assert.AreEqual(1f, r.Evaluate(0.05f), 1e-4);
            Assert.AreEqual(0f, r.Evaluate(0.3f), 1e-4);
            Assert.AreEqual(l.Evaluate(0f), l.Evaluate(1f), 1e-4, "continuous across the loop seam");
            Assert.AreEqual(0.5f, l.Evaluate(0f), 1e-3, "the edge sits on the stance start");
            var idle = Meta().Find("idle");
            Assert.AreEqual(1f, PlayerImport.ContactCurve(idle.contactsLeft, idle.frames).Evaluate(0.42f), 1e-4);
        }

        [Test]
        public void GaitRateKeepsPlantedFeetStillAtTheClipSpeeds()
        {
            var meta = Meta();
            var table = new GaitTable
            {
                gaits = PlayerAssetBuilder.BlendClips.Select(n => meta.Find(n)).Select(c => new GaitTable.Gait { clip = c.name, speed = c.speed, duration = c.duration, stride = c.stride }).ToArray(),
            };
            foreach (var g in table.gaits) Assert.AreEqual(1f, table.Rate(g.speed), 1e-3, g.clip);
            Assert.AreEqual(PlayerInputReader.WalkSpeed, meta.Find("walk").speed, 0.02);
            Assert.AreEqual(PlayerInputReader.JogSpeed, meta.Find("jog").speed, 0.03);
            Assert.AreEqual(PlayerInputReader.SprintSpeed, meta.Find("sprint").speed, 0.03);
            // Between thresholds the rate stays close to 1 (stride and duration blend together).
            Assert.AreEqual(1f, table.Rate(2.4f), 0.08);
        }

        [Test]
        public void AvatarsAreValidHumanoids()
        {
            foreach (var path in new[] { PlayerImport.ModelPath, PlayerImport.Folder + "/Player@Locomotion.fbx", PlayerImport.Folder + "/Player@Idle.fbx" })
            {
                var avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
                Assert.IsNotNull(avatar, path);
                Assert.IsTrue(avatar.isValid && avatar.isHuman, path);
                var human = ((ModelImporter)AssetImporter.GetAtPath(path)).humanDescription.human;
                string Bone(string h) => human.FirstOrDefault(x => x.humanName == h).boneName;
                Assert.AreEqual("pelvis", Bone("Hips"), path);
                Assert.AreEqual("foot_l", Bone("LeftFoot"), path);
                Assert.AreEqual("ball_r", Bone("RightToes"), path);
            }
        }

        [Test]
        public void ClipsCarryLoopFlagsAndContactCurves()
        {
            var clips = PlayerAssetBuilder.LoadClips();
            var meta = Meta();
            foreach (var c in meta.clips)
            {
                Assert.IsTrue(clips.TryGetValue(c.name, out var clip), $"clip {c.name} imported");
                Assert.AreEqual(c.loop, clip.isLooping, c.name);
                Assert.AreEqual(c.duration, clip.length, 0.02f, c.name);
                Assert.IsTrue(clip.humanMotion, c.name);
            }
            foreach (var path in new[] { PlayerImport.Folder + "/Player@Locomotion.fbx", PlayerImport.Folder + "/Player@Idle.fbx" })
                foreach (var info in ((ModelImporter)AssetImporter.GetAtPath(path)).clipAnimations)
                {
                    Assert.IsTrue(info.curves.Any(x => x.name == PlayerImport.ContactLeft), $"{info.name} FootL");
                    Assert.IsTrue(info.curves.Any(x => x.name == PlayerImport.ContactRight), $"{info.name} FootR");
                    Assert.IsTrue(info.lockRootPositionXZ && info.keepOriginalPositionXZ && info.lockRootRotation, $"{info.name} in place");
                }
        }

        [Test]
        public void ControllerBlendsTheGaitsAtTheirSpeeds()
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerAssetBuilder.ControllerPath);
            Assert.IsNotNull(ac);
            Assert.IsTrue(ac.layers[0].iKPass, "IK pass for FootIK");
            var states = ac.layers[0].stateMachine.states.Select(s => s.state).ToDictionary(s => s.name);
            Assert.That(states.Keys, Is.EquivalentTo(new[] { "Idle", "Locomotion", "Fall" }));
            var tree = (BlendTree)states["Locomotion"].motion;
            var meta = Meta();
            CollectionAssert.AreEqual(PlayerAssetBuilder.BlendClips, tree.children.Select(c => c.motion.name).ToArray());
            foreach (var child in tree.children) Assert.AreEqual(meta.Find(child.motion.name).speed, child.threshold, 1e-4);
            Assert.IsTrue(states["Locomotion"].speedParameterActive);
            Assert.AreEqual("LocoRate", states["Locomotion"].speedParameter);
        }

        [Test]
        public void PrefabHasTheMotorAndFootIK()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerAssetBuilder.PrefabPath);
            Assert.IsNotNull(prefab, PlayerAssetBuilder.PrefabPath);
            var motor = prefab.GetComponent<PlayerMotor>();
            Assert.IsNotNull(motor);
            Assert.IsNotNull(prefab.GetComponent<CharacterController>());
            Assert.AreEqual(4, motor.gaits.gaits.Length);
            var anim = prefab.GetComponentInChildren<Animator>();
            Assert.IsNotNull(anim.runtimeAnimatorController);
            Assert.IsTrue(anim.avatar != null && anim.avatar.isHuman);
            Assert.IsFalse(anim.applyRootMotion);
            Assert.IsNotNull(anim.GetComponent<FootIK>());
            foreach (var r in prefab.GetComponentsInChildren<Renderer>())
                foreach (var m in r.sharedMaterials)
                    StringAssert.StartsWith(PlayerImport.Folder + "/Materials/", AssetDatabase.GetAssetPath(m), r.name);
        }

        [Test]
        public void StubCourseHeights()
        {
            Assert.AreEqual(0f, LocomotionStub.HeightAt(0f, 10f));
            Assert.AreEqual(LocomotionStub.SlopeTop, LocomotionStub.HeightAt(0f, 46f), 1e-4);
            Assert.AreEqual(2.1436f, LocomotionStub.SlopeTop, 1e-3);
            Assert.AreEqual(0.18f, LocomotionStub.HeightAt(0f, LocomotionStub.StairsStart + 0.1f), 1e-4);
            Assert.AreEqual(1.44f, LocomotionStub.HeightAt(0f, LocomotionStub.StairsTopStart + 1f), 1e-4);
            Assert.AreEqual("stairs-down", LocomotionStub.SegmentAt(LocomotionStub.StairsDownStart + 0.5f));
        }
    }
}
