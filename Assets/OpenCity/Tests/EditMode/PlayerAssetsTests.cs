using System.Linq;
using NUnit.Framework;
using OpenCity.EditorTools.Characters;
using OpenCity.Player;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace OpenCity.Tests
{
    /// <summary>The player character's import (lane U7a): avatar, clips, contact curves, controller, prefab, gait math. Lane
    /// U5e: the vehicle takes (Player@Vehicle_*.fbx, player-vehicles.json) as layer-0 states and the prefab's hand rig.</summary>
    public class PlayerAssetsTests
    {
        static PlayerLocomotionMeta Meta() => PlayerLocomotionMeta.Load() ?? throw new AssertionException("player-locomotion.json missing");
        static PlayerVehiclesMeta Vehicles() => PlayerVehiclesMeta.Load() ?? throw new AssertionException($"{PlayerImport.VehiclesJson} missing or wrong schema (tools/character/bake-vehicle-clips.mjs)");

        /// <summary>Every Player@ clip file; fails when no Player@Vehicle_*.fbx is there (lane U5e bake not run).</summary>
        static string[] ClipFiles()
        {
            Assert.IsNotEmpty(PlayerAssetBuilder.VehicleClipFiles(), "Player@Vehicle_*.fbx (tools/character/bake-vehicle-clips.mjs)");
            return PlayerAssetBuilder.ClipFiles();
        }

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
            // the loop flag defaults to the periodic curve the locomotion clips always had
            foreach (float t in new[] { 0f, 0.05f, 0.3f, 0.59f, 0.6f, 0.75f, 0.999f, 1f })
                Assert.AreEqual(PlayerImport.ContactCurve(walk.contactsRight, walk.frames, true).Evaluate(t), r.Evaluate(t), 1e-6, $"periodic at {t}");
        }

        [Test]
        public void OneShotContactCurveHoldsToTheClipEnds()
        {
            // a vehicle take: planted from the start to 0.2, lifted, planted again from 0.6 to the end; nothing wraps
            var c = PlayerImport.ContactCurve(new[] { 0f, 0.2f, 0.6f, 1f }, 300, false);
            Assert.AreEqual(1f, c.Evaluate(0f), 1e-4, "planted at the first frame (no ramp before the clip)");
            Assert.AreEqual(1f, c.Evaluate(0.1f), 1e-4);
            Assert.AreEqual(0.5f, c.Evaluate(0.2f), 1e-3, "the edge sits on the window end");
            Assert.AreEqual(0f, c.Evaluate(0.4f), 1e-4);
            Assert.AreEqual(0.5f, c.Evaluate(0.6f), 1e-3, "the edge sits on the window start");
            Assert.AreEqual(1f, c.Evaluate(1f), 1e-4, "planted at the last frame (no ramp past the clip)");
            var late = PlayerImport.ContactCurve(new[] { 0.5f, 0.9f }, 300, false);
            Assert.AreEqual(0f, late.Evaluate(0f), 1e-4, "a one-shot window does not wrap to the clip start");
            Assert.AreEqual(0f, late.Evaluate(1f), 1e-4);
            var none = PlayerImport.ContactCurve(new float[0], 300, false);
            Assert.AreEqual(0f, none.Evaluate(0.5f), 1e-4, "no plant windows: never planted");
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
            foreach (var path in new[] { PlayerImport.ModelPath }.Concat(ClipFiles()))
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
            var vehicles = Vehicles();
            Assert.That(vehicles.clips.Select(c => c.name), Is.EquivalentTo(PlayerAssetBuilder.VehicleTakes), "player-vehicles.json takes");
            foreach (var take in PlayerAssetBuilder.VehicleTakes)
            {
                var c = vehicles.Find(take);
                Assert.IsTrue(clips.TryGetValue(take, out var clip), $"vehicle take {take} imported (from {c.fbx})");
                bool idle = take.EndsWith("_idle", System.StringComparison.Ordinal);
                Assert.AreEqual(idle, c.loop, $"{take}: only the seated idle loops (sidecar)");
                Assert.AreEqual(idle, clip.isLooping, $"{take}: only the seated idle loops (import)");
                Assert.AreEqual(c.duration, clip.length, 0.02f, take);
                Assert.IsTrue(clip.humanMotion, take);
            }
            var takes = new System.Collections.Generic.List<string>();
            foreach (var path in ClipFiles())
                foreach (var info in ((ModelImporter)AssetImporter.GetAtPath(path)).clipAnimations)
                {
                    Assert.IsTrue(info.curves.Any(x => x.name == PlayerImport.ContactLeft), $"{info.name} FootL");
                    Assert.IsTrue(info.curves.Any(x => x.name == PlayerImport.ContactRight), $"{info.name} FootR");
                    Assert.IsTrue(info.lockRootPositionXZ && info.keepOriginalPositionXZ && info.lockRootRotation, $"{info.name} in place");
                    Assert.IsTrue(info.lockRootHeightY && info.keepOriginalPositionY && info.keepOriginalOrientation, $"{info.name} in place (height, orientation)");
                    if (PlayerImport.IsVehicleClipFile(path))
                    {
                        takes.Add(info.name);
                        Assert.AreEqual(info.name.EndsWith("_idle", System.StringComparison.Ordinal), info.loopTime, $"{info.name} loop flag ({path})");
                    }
                }
            Assert.That(takes, Is.EquivalentTo(PlayerAssetBuilder.VehicleTakes), "the Player@Vehicle_*.fbx takes, each once");
        }

        [Test]
        public void ControllerBlendsTheGaitsAtTheirSpeeds()
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerAssetBuilder.ControllerPath);
            Assert.IsNotNull(ac);
            Assert.IsTrue(ac.layers[0].iKPass, "IK pass for FootIK");
            var states = ac.layers[0].stateMachine.states.Select(s => s.state).ToDictionary(s => s.name);
            Assert.That(states.Keys, Is.EquivalentTo(new[] { "Idle", "Locomotion", "Fall" }.Concat(PlayerAssetBuilder.VehicleTakes)));
            var tree = (BlendTree)states["Locomotion"].motion;
            var meta = Meta();
            CollectionAssert.AreEqual(PlayerAssetBuilder.BlendClips, tree.children.Select(c => c.motion.name).ToArray());
            foreach (var child in tree.children) Assert.AreEqual(meta.Find(child.motion.name).speed, child.threshold, 1e-4);
            Assert.IsTrue(states["Locomotion"].speedParameterActive);
            Assert.AreEqual("LocoRate", states["Locomotion"].speedParameter);
        }

        [Test]
        public void ControllerHasTheVehicleTakesAsCodeDrivenStates()
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerAssetBuilder.ControllerPath);
            Assert.IsNotNull(ac);
            var sm = ac.layers[0].stateMachine;
            var states = sm.states.Select(s => s.state).ToDictionary(s => s.name);
            var vehicles = Vehicles();
            foreach (var take in PlayerAssetBuilder.VehicleTakes)
            {
                Assert.IsTrue(states.TryGetValue(take, out var state), $"layer-0 state {take}");
                Assert.IsNotNull(state.motion, take);
                Assert.AreEqual(take, state.motion.name, $"{take} plays its own take");
                Assert.AreEqual(vehicles.Find(take).speed, state.speed, 1e-4, $"{take} speed from player-vehicles.json");
                Assert.IsFalse(state.speedParameterActive, take);
                Assert.IsTrue(state.iKOnFeet, $"{take} foot IK");
                Assert.IsTrue(state.writeDefaultValues, $"{take} write defaults");
                Assert.IsEmpty(state.transitions, $"{take}: no transitions, CarEntry cross-fades from code");
            }
            // only the Fall transition leaves AnyState, and only on !Grounded (the runtime keeps Grounded true in a vehicle take)
            var any = sm.anyStateTransitions;
            Assert.AreEqual(1, any.Length, "AnyState transitions");
            Assert.AreEqual("Fall", any[0].destinationState.name);
            Assert.AreEqual(1, any[0].conditions.Length);
            Assert.AreEqual((AnimatorConditionMode.IfNot, "Grounded"), (any[0].conditions[0].mode, any[0].conditions[0].parameter));
            Assert.IsFalse(sm.states.Any(s => s.state.transitions.Any(t => PlayerAssetBuilder.VehicleTakes.Contains(t.destinationState?.name))),
                "no state transitions into a vehicle take");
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
        public void PrefabHasTheVehicleHandRig()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerAssetBuilder.PrefabPath);
            Assert.IsNotNull(prefab, PlayerAssetBuilder.PrefabPath);
            var anim = prefab.GetComponentInChildren<Animator>();
            var builder = anim.GetComponent<RigBuilder>();
            Assert.IsNotNull(builder, "RigBuilder on the Animator's GameObject");
            var rigT = anim.transform.Find(PlayerAssetBuilder.VehicleRigName);
            Assert.IsNotNull(rigT, $"child {PlayerAssetBuilder.VehicleRigName}");
            var rig = rigT.GetComponent<Rig>();
            Assert.IsNotNull(rig, "Rig");
            Assert.AreEqual(0f, rig.weight, "the rig is off outside the vehicle takes");
            Assert.AreEqual(1, builder.layers.Count, "one rig layer");
            Assert.AreSame(rig, builder.layers[0].rig, "the layer is VehicleRig");
            Assert.IsTrue(builder.layers[0].active);
            var human = ((ModelImporter)AssetImporter.GetAtPath(PlayerImport.ModelPath)).humanDescription.human;
            string BoneName(HumanBodyBones b) => human.FirstOrDefault(h => h.humanName == HumanTrait.BoneName[(int)b]).boneName;
            foreach (var (name, upper, lower, hand) in new[]
                     {
                         (PlayerAssetBuilder.HandLName, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
                         (PlayerAssetBuilder.HandRName, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
                     })
            {
                var t = rigT.Find(name);
                Assert.IsNotNull(t, $"{PlayerAssetBuilder.VehicleRigName}/{name}");
                var c = t.GetComponent<TwoBoneIKConstraint>();
                Assert.IsNotNull(c, $"{name} TwoBoneIKConstraint");
                Assert.AreEqual(0f, c.weight, $"{name} constraint weight");
                var d = c.data;
                Assert.AreEqual((BoneName(upper), BoneName(lower), BoneName(hand)), (d.root?.name, d.mid?.name, d.tip?.name), $"{name} bones");
                Assert.AreSame(t.Find(PlayerAssetBuilder.TargetName), d.target, $"{name} target = child {PlayerAssetBuilder.TargetName}");
                Assert.AreSame(t.Find(PlayerAssetBuilder.HintName), d.hint, $"{name} hint = child {PlayerAssetBuilder.HintName}");
                Assert.IsNotNull(d.target, $"{name} target");
                Assert.IsNotNull(d.hint, $"{name} hint");
                Assert.AreEqual((1f, 0f, 1f), (d.targetPositionWeight, d.targetRotationWeight, d.hintWeight), $"{name} weights");
                Assert.IsFalse(d.maintainTargetPositionOffset || d.maintainTargetRotationOffset, $"{name} no maintained offsets");
            }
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
