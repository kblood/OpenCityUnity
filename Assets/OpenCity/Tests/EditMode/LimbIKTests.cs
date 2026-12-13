using NUnit.Framework;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>The two-bone limb solver (lane U5e): reach, unreachable targets, pole crossing, weight blend, forearm twist.</summary>
    public class LimbIKTests
    {
        GameObject root;
        Transform upper, lower, end;
        const float La = 0.28f, Lb = 0.25f;

        [SetUp]
        public void Make()
        {
            root = new GameObject("limb");
            root.transform.SetPositionAndRotation(new Vector3(412f, 3f, -87f), Quaternion.Euler(0f, 37f, 0f));
            upper = Child(root.transform, "upper", Vector3.zero);
            lower = Child(upper, "lower", new Vector3(0f, -La, 0f));
            end = Child(lower, "end", new Vector3(0f, -Lb, 0f));
            Pose(50f);
        }

        [TearDown]
        public void Drop() => Object.DestroyImmediate(root);

        static Transform Child(Transform parent, string name, Vector3 at)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = at;
            return t;
        }

        /// <summary>The "animated" pose: the arm hangs, the elbow bent by <paramref name="bend"/> degrees, the hand forward.</summary>
        void Pose(float bend)
        {
            upper.localRotation = Quaternion.Euler(10f, 0f, 5f);
            lower.localRotation = Quaternion.Euler(-bend, 0f, 0f);
            end.localRotation = Quaternion.Euler(0f, 12f, 0f);
        }

        Vector3 At(float x, float y, float z) => root.transform.TransformPoint(new Vector3(x, y, z));

        void AssertWhole(string what)
        {
            Assert.AreEqual(La, Vector3.Distance(upper.position, lower.position), 1e-4f, what + ": upper length");
            Assert.AreEqual(Lb, Vector3.Distance(lower.position, end.position), 1e-4f, what + ": lower length");
            foreach (var t in new[] { upper, lower, end })
                Assert.IsFalse(float.IsNaN(t.rotation.x) || float.IsNaN(t.position.x), what + ": NaN in " + t.name);
        }

        [Test]
        public void ReachesTargetsAllRound()
        {
            var ik = new LimbIK(upper, lower, end);
            foreach (float yaw in new[] { -150f, -60f, 0f, 45f, 120f, 180f })
                foreach (float pitch in new[] { -80f, -20f, 30f, 85f })
                    foreach (float distance in new[] { 0.06f, 0.2f, 0.4f, 0.52f })
                    {
                        Pose(50f);
                        ik.Reset();
                        Quaternion hand = end.rotation;
                        Vector3 target = upper.position + root.transform.rotation * Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward * distance;
                        ik.Solve(target, 1f);
                        string what = $"yaw {yaw} pitch {pitch} distance {distance}";
                        Assert.Less(Vector3.Distance(end.position, target), 5e-4f, what);
                        Assert.Less(ik.ErrorM, 5e-4f, what);
                        Assert.IsFalse(ik.OutOfReach, what);
                        Assert.Less(Quaternion.Angle(hand, end.rotation), 0.1f, what + ": the hand keeps its world rotation");
                        AssertWhole(what);
                    }
        }

        [Test]
        public void UnreachableTargetStopsShortOfStraight()
        {
            var ik = new LimbIK(upper, lower, end);
            Vector3 target = At(0.3f, 0.2f, 2f);
            ik.Solve(target, 1f);
            AssertWhole("far");
            Assert.IsTrue(ik.OutOfReach);
            float reach = Vector3.Distance(upper.position, end.position);
            Assert.AreEqual((La + Lb) * LimbIK.ReachLimit, reach, 1e-4f);
            Assert.Less(Vector3.Angle(end.position - upper.position, target - upper.position), 0.1f, "it points at the target");
            Assert.AreEqual(Vector3.Distance(target, upper.position) - reach, ik.ErrorM, 1e-3f, "the error is what is missing");
            Assert.Greater(Vector3.Angle(lower.position - upper.position, end.position - lower.position), 5f, "still bent");

            Pose(50f);
            ik.Solve(upper.position, 1f); // on the shoulder: as close as the bones allow
            AssertWhole("near");
            Assert.AreEqual(La - Lb + 1e-3f, Vector3.Distance(upper.position, end.position), 1e-4f);
        }

        [Test]
        public void ElbowFollowsThePole()
        {
            var ik = new LimbIK(upper, lower, end);
            Vector3 target = At(0f, 0f, 0.4f);
            foreach (var side in new[] { Vector3.right, Vector3.left, Vector3.down, Vector3.up })
            {
                Pose(50f);
                Vector3 world = root.transform.rotation * side;
                ik.Solve(target, 1f, upper.position + world);
                Vector3 bend = Vector3.ProjectOnPlane(lower.position - upper.position, target - upper.position);
                Assert.Less(Vector3.Angle(bend, world), 0.5f, side.ToString());
            }
        }

        [Test]
        public void PoleCrossingTheReachDoesNotFlipTheElbow()
        {
            // the pole slides through the reach line from one side to a hair past it and back: the elbow must not jump to the
            // other side while the pole is nearly on the line
            var ik = new LimbIK(upper, lower, end);
            Vector3 target = At(0f, 0f, 0.4f);
            Vector3 right = root.transform.right, forward = root.transform.forward;
            Vector3 last = Vector3.zero;
            float worst = 0f;
            for (int i = 0; i <= 40; i++)
            {
                float x = Mathf.Lerp(0.2f, -0.004f, i / 40f);
                Pose(50f);
                ik.Solve(target, 1f, upper.position + forward * 0.5f + right * x);
                Assert.Less(Vector3.Distance(end.position, target), 5e-4f, $"step {i}");
                Vector3 bend = Vector3.ProjectOnPlane(lower.position - upper.position, forward).normalized;
                if (i > 0) worst = Mathf.Max(worst, Vector3.Angle(last, bend));
                last = bend;
            }
            Assert.Less(worst, 10f, "largest elbow swing in one step");
            Assert.Greater(Vector3.Dot(last, right), 0.9f, "the elbow stayed on its side");

            // exactly on the line: the last direction
            Pose(50f);
            ik.Solve(target, 1f, upper.position + forward);
            Assert.Greater(Vector3.Dot(Vector3.ProjectOnPlane(lower.position - upper.position, forward).normalized, right), 0.9f);

            // a pole that really changes side turns at the limit, not at once
            ik.MaxTurnDeg = 15f;
            for (int i = 1; i <= 12; i++)
            {
                Vector3 before = Vector3.ProjectOnPlane(lower.position - upper.position, forward);
                Pose(50f);
                ik.Solve(target, 1f, upper.position + forward * 0.5f - right * 0.3f + root.transform.up * 0.01f);
                Vector3 now = Vector3.ProjectOnPlane(lower.position - upper.position, forward);
                Assert.Less(Vector3.Angle(before, now), 15.5f, $"turn {i}");
            }
            Assert.Less(Vector3.Dot(Vector3.ProjectOnPlane(lower.position - upper.position, forward).normalized, right), -0.9f, "it got there");
        }

        [Test]
        public void StraightArmKeepsTheRememberedElbowSide()
        {
            var ik = new LimbIK(upper, lower, end);
            ik.Solve(end.position, 0f); // weight 0 only remembers
            Vector3 side = Vector3.ProjectOnPlane(lower.position - upper.position, end.position - upper.position).normalized;
            Pose(0f); // the animation stretches the arm: it has no bend direction of its own
            ik.Solve(Vector3.Lerp(upper.position, end.position, 0.7f), 1f);
            AssertWhole("straight");
            Vector3 reach = end.position - upper.position;
            Assert.Less(Vector3.Angle(Vector3.ProjectOnPlane(lower.position - upper.position, reach), Vector3.ProjectOnPlane(side, reach)), 1f);
        }

        [Test]
        public void AnEndOnItsTargetLeavesANearlyStraightLimbAlone()
        {
            var ik = new LimbIK(upper, lower, end);
            ik.Solve(end.position, 0f); // remembers the elbow bent one way
            Pose(-18f); // now a nearly straight arm, its elbow a little the other way
            Vector3 elbow = lower.position, hand = end.position;
            ik.Solve(hand, 1f);
            AssertWhole("held");
            Assert.Less(Vector3.Distance(elbow, lower.position), 1e-3f, "the elbow stays with the animation");
            Assert.Less(Vector3.Distance(hand, end.position), 1e-3f);
        }

        [Test]
        public void WeightBlendsFromTheAnimatedPose()
        {
            var ik = new LimbIK(upper, lower, end);
            Vector3 target = At(0.1f, -0.1f, 0.42f);
            Quaternion u0 = upper.rotation, l0 = lower.rotation, e0 = end.rotation;
            Vector3 from = end.position;

            ik.Solve(target, 0f);
            Assert.AreEqual(u0, upper.rotation);
            Assert.AreEqual(l0, lower.rotation);
            Assert.AreEqual(e0, end.rotation);

            ik.Solve(target, 0.0005f);
            Assert.Less(Quaternion.Angle(u0, upper.rotation), 0.5f, "no jump when the weight leaves 0");
            Assert.Less(Quaternion.Angle(l0, lower.rotation), 0.5f);

            float previous = 0f;
            for (int i = 1; i <= 10; i++)
            {
                Pose(50f);
                ik.Solve(target, i / 10f);
                Assert.Less(Vector3.Distance(end.position, Vector3.Lerp(from, target, i / 10f)), 5e-4f, $"weight {i / 10f}");
                float moved = Vector3.Distance(from, end.position);
                Assert.Greater(moved, previous);
                previous = moved;
            }
        }

        [Test]
        public void ForearmTakesHalfTheWristTwist()
        {
            var ik = new LimbIK(upper, lower, end);
            Vector3 target = end.position; // the arm is already there: only the hand's turn is left
            Vector3 axis = (end.position - lower.position).normalized;
            Quaternion lower0 = lower.rotation, wanted = Quaternion.AngleAxis(60f, axis) * end.rotation;
            ik.Solve(target, 1f, null, wanted);
            Assert.Less(Quaternion.Angle(wanted, end.rotation), 0.1f);
            Assert.AreEqual(30f, LimbIK.TwistAngle(lower.rotation * Quaternion.Inverse(lower0), axis), 0.5f);
            Assert.Less(Vector3.Distance(end.position, target), 5e-4f);

            Pose(50f);
            lower0 = lower.rotation;
            ik.Solve(target, 1f);
            Assert.Less(Quaternion.Angle(lower0, lower.rotation), 0.1f, "nothing to do, nothing turned");
        }
    }
}
