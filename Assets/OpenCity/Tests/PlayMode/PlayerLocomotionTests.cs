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
            TestContext.WriteLine($"[drift] {feet.quality} {Time.captureFramerate} fps {segment}: {s.Count} stances, worst {worst * 100:0.00} cm (animation alone {s.Max(x => x.RawM) * 100:0.00} cm), straightest leg {s.Max(x => x.Stretch):0.000}, speed {motor.PlanarSpeed:0.000} m/s");
            foreach (var x in s.Where(x => x.FinalM > 0.02f))
                TestContext.WriteLine($"[drift]   {x.Foot} {x.FinalM * 100:0.00} cm over {x.Frames} frames, leg {x.Stretch:0.000}");
            Assert.LessOrEqual(worst, PlayerRoute.DriftLimit, $"{segment}: worst planted-foot drift {worst * 100:0.0} cm");
            // The acceptance measure: whole contact windows, pinned or not (a pin that lets go and slides counts here).
            var c = feet.ContactDrift.Stances.Where(x => x.Segment == segment).ToList();
            Assert.GreaterOrEqual(c.Count, 1, $"{segment}: contact windows");
            float cworst = c.Max(x => x.FinalM);
            TestContext.WriteLine($"[contact] {feet.quality} {Time.captureFramerate} fps {segment}: {c.Count} windows ({c.Count(x => x.LetGo)} let go), worst {cworst * 100:0.00} cm (animation alone {c.Max(x => x.RawM) * 100:0.00} cm)");
            foreach (var x in c.Where(x => x.FinalM > 0.02f))
                TestContext.WriteLine($"[contact]   {x.Foot} {x.FinalM * 100:0.00} cm over {x.Frames} frames, let go {x.LetGo}, leg {x.Stretch:0.000}");
            Assert.LessOrEqual(cworst, PlayerRoute.DriftLimit, $"{segment}: worst contact-window drift {cworst * 100:0.0} cm");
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
        public IEnumerator TurnInPlaceSteps([ValueSource(nameof(Qualities))] FootIK.Quality quality, [Values(60, 15, 3)] int fps)
        {
            // 15 and 3 fps too: a loaded farm machine once ran the LOW and MINIMAL smokes at 3 fps for seconds (1/3 s frames).
            Time.captureFramerate = fps;
            int F(float seconds) => Mathf.RoundToInt(seconds * fps);
            feet.quality = quality;
            feet.Segment = "turn";
            feet.ReachTrace = new System.Collections.Generic.List<string>();
            int before = feet.Steps + feet.Releases;
            motor.Intent = new PlayerIntent { Move = Vector2.down, Speed = PlayerInputReader.WalkSpeed };
            bool turned = false;
            for (int i = 0; i < F(40 / 60f); i++) { yield return null; turned |= motor.TurningInPlace; }
            motor.Intent = default;
            for (int i = 0; i < F(1.5f); i++) yield return null;
            Assert.IsTrue(turned, "turned in place");
            Assert.Greater(feet.Steps + feet.Releases, before, "the stepper moved a foot (or, at 3 fps, a pin let go)");
            Assert.AreEqual(180f, Mathf.Abs(Mathf.DeltaAngle(0f, motor.Yaw)), 15f, "yaw after the first turn");
            // As the smoke route does: walk toward the camera, stop, back (W, another 180), stop, then 90 degrees right (D).
            foreach (var (move, seconds) in new[] { (Vector2.down, 0.95f), (Vector2.zero, 1f), (Vector2.up, 0.95f), (Vector2.zero, 1f), (Vector2.right, 0.6f), (Vector2.zero, 1f) })
            {
                motor.Intent = new PlayerIntent { Move = move, Speed = move == Vector2.zero ? 0f : PlayerInputReader.WalkSpeed };
                for (int i = 0; i < F(seconds); i++) yield return null;
            }
            Assert.AreEqual(90f, Mathf.DeltaAngle(0f, motor.Yaw), 15f);
            foreach (var line in feet.ReachTrace) TestContext.WriteLine("[reach] " + line);
            AssertDrift("turn", 1);
        }

        /// <summary>
        /// A 0.35 s tap of S from standing (the browser capture's turn): the turn in place goes on after the key is let go and
        /// ends facing the way asked, with the feet stepping round, not sliding.
        /// </summary>
        [UnityTest]
        public IEnumerator TapTurnsRound([ValueSource(nameof(Qualities))] FootIK.Quality quality)
        {
            feet.quality = quality;
            feet.Segment = "tap";
            motor.Intent = new PlayerIntent { Move = Vector2.down, Speed = PlayerInputReader.WalkSpeed };
            for (int i = 0; i < 21; i++) yield return null;
            Assert.IsTrue(motor.TurningInPlace, "turning in place during the tap");
            motor.Intent = default;
            for (int i = 0; i < 90; i++) yield return null;
            Assert.IsFalse(motor.TurningInPlace, "the turn ended");
            Assert.AreEqual(180f, Mathf.Abs(Mathf.DeltaAngle(0f, motor.Yaw)), 1f, "yaw after a tap of S");
            Assert.Less(motor.PlanarSpeed, 0.01f, "stood still");
            AssertDrift("tap", 1);
        }

        /// <summary>A 1/3 s frame (a hitch, as in the LOW and MINIMAL smokes) just as the player walks out of a turn in place.</summary>
        [UnityTest]
        public IEnumerator LongFrameWalkingOutOfATurn([ValueSource(nameof(Qualities))] FootIK.Quality quality)
        {
            feet.quality = quality;
            feet.Segment = "hitch";
            feet.ReachTrace = new System.Collections.Generic.List<string>();
            motor.Intent = new PlayerIntent { Move = Vector2.down, Speed = PlayerInputReader.WalkSpeed };
            bool turned = false, hitched = false;
            for (int i = 0; i < 120; i++)
            {
                turned |= motor.TurningInPlace;
                if (turned && !hitched && !motor.TurningInPlace && motor.PlanarSpeed > 0.9f)
                {
                    hitched = true;
                    Time.captureDeltaTime = 1f / 3f;
                    yield return null;
                    Time.captureDeltaTime = 1f / 60f;
                }
                yield return null;
            }
            motor.Intent = default;
            for (int i = 0; i < 90; i++) yield return null;
            Assert.IsTrue(hitched, "walked out of the turn");
            foreach (var line in feet.ReachTrace) TestContext.WriteLine("[reach] " + line);
            AssertDrift("hitch", 1);
        }

        [UnityTest]
        public IEnumerator RampsAndStairs([ValueSource(nameof(Qualities))] FootIK.Quality quality, [Values(60, 30)] int fps)
        {
            yield return Course(quality, fps, 0, 0f);
        }

        /// <summary>The course with a long frame about every 0.38 s (a screenshot's PNG encode is 0.17 to 0.21 s in the player
        /// smokes, which run uncapped at 200 to 350 fps; the stairs-up shot once let a straight-leg step start short of its pin).
        /// The interval does not divide the stride, so the long frames land on every phase of it.</summary>
        [UnityTest]
        public IEnumerator LongFramesOverTheCourse([ValueSource(nameof(Qualities))] FootIK.Quality quality, [Values(60, 240)] int fps, [Values(0.19f, 1f / 3f)] float hitch)
        {
            yield return Course(quality, fps, (int)(fps * 0.38f) + 1, hitch);
        }

        /// <summary>
        /// Up the flight with a 1/3 s frame about every 0.38 s (a loaded farm machine, a screenshot's encode), at 60 and 240 fps:
        /// after each long frame the body has walked on while a planned step starts from its old pin, and the swing foot used
        /// to be 1.02 to 1.04 of the leg from its hip for 50 to 80 ms. No leg (pinned or in the air), measured from the bones
        /// after IK every frame, is longer than the leg; the pinned feet hold.
        /// </summary>
        [UnityTest]
        public IEnumerator StairsUpHitch([ValueSource(nameof(Qualities))] FootIK.Quality quality, [Values(60, 240)] int fps)
        {
            Time.captureFramerate = fps;
            feet.quality = quality;
            motor.Teleport(new Vector3(0f, 0.02f, LocomotionStub.StairsStart - 2.5f), 0f);
            feet.ResetFeet();
            for (int i = 0; i < 10; i++) yield return null;
            feet.FlushStances();
            feet.Segment = "approach";
            motor.Intent = new PlayerIntent { Move = Vector2.up, Speed = PlayerInputReader.WalkSpeed };
            int hitchEvery = (int)(fps * 0.38f) + 1, hitches = 0, over = 0;
            float worst = 0f, afterHitch = 0f, worstAt = 0f;
            for (int i = 0; i < fps * 12 && motor.transform.position.z < LocomotionStub.StairsTopStart + 0.6f; i++)
            {
                string seg = motor.transform.position.z < LocomotionStub.StairsStart ? "approach" : "stairs-up";
                if (seg != feet.Segment) { feet.FlushStances(); feet.Segment = seg; }
                bool longFrame = seg == "stairs-up" && i % hitchEvery == 0;
                if (longFrame) { Time.captureDeltaTime = 1f / 3f; hitches++; afterHitch = 0f; }
                yield return null;
                if (longFrame) Time.captureFramerate = fps;
                else afterHitch += 1f / fps;
                if (seg != "stairs-up") continue;
                float leg = LegReach();
                if (leg > worst) { worst = leg; worstAt = afterHitch; }
                if (leg > PlayerRoute.StairLegLimit) over++;
            }
            Assert.Greater(motor.transform.position.z, LocomotionStub.StairsTopStart, "walked up the flight");
            Assert.Greater(hitches, 5, "long frames on the flight");
            TestContext.WriteLine($"[hitch] {quality} {fps} fps stairs-up: {hitches} long frames, longest leg {worst:0.000} ({worstAt * 1000:0} ms after a long frame), {over} frames over {PlayerRoute.StairLegLimit:0.00}");
            Assert.LessOrEqual(worst, PlayerRoute.StairLegLimit, $"stairs-up after a long frame: a leg reached {worst:0.000} of its length");
            AssertDrift("stairs-up", 3);
        }

        /// <summary>Degrees a pinned rear heel may stand over downhillToeOffRise (HeelUp may still raise a straight leg's).</summary>
        const float DownhillHeelSlack = 5f;
        /// <summary>
        /// The most folded pinned rear leg down the 25 degree ramp, at least. It folds most as the front foot reaches 20 cm down
        /// the ramp, with the rear foot already flat-ish (0.64 with the heel 47 degrees up and the foot 3 cm in the ramp before
        /// DownhillHeel and the downhill settle; 0.61 on MINIMAL).
        /// </summary>
        const float DownhillFold = 0.64f;

        /// <summary>Hip to ankle over the leg (thigh plus shin), from the bones after IK.</summary>
        float LegOf(bool leftFoot)
        {
            var an = feet.GetComponent<Animator>();
            Vector3 a = an.GetBoneTransform(leftFoot ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg).position;
            Vector3 b = an.GetBoneTransform(leftFoot ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg).position;
            Vector3 c = an.GetBoneTransform(leftFoot ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot).position;
            return Vector3.Distance(a, c) / (Vector3.Distance(a, b) + Vector3.Distance(b, c));
        }

        /// <summary>Whether this foot's ankle is behind the hips along the walk (the rear foot).</summary>
        bool Behind(bool leftFoot)
        {
            var an = feet.GetComponent<Animator>();
            Vector3 hips = an.GetBoneTransform(HumanBodyBones.Hips).position;
            Vector3 ankle = an.GetBoneTransform(leftFoot ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot).position;
            return Vector3.Dot(ankle - hips, motor.transform.forward) < 0f;
        }

        /// <summary>Hip to ankle over the leg (thigh plus shin) from the bones as posed (after IK), the longer of the two legs.</summary>
        float LegReach()
        {
            var an = feet.GetComponent<Animator>();
            float Leg(HumanBodyBones up, HumanBodyBones low, HumanBodyBones foot)
            {
                Vector3 a = an.GetBoneTransform(up).position, b = an.GetBoneTransform(low).position, c = an.GetBoneTransform(foot).position;
                return Vector3.Distance(a, c) / (Vector3.Distance(a, b) + Vector3.Distance(b, c));
            }
            return Mathf.Max(Leg(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
                Leg(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot));
        }

        /// <summary>Down the flight step-to (each foot one tread, both feet on every tread) instead of foot over foot: kept to
        /// measure the two gaits against each other (pose trace pose-trace-High-60-stepto.csv). Held to the drift and tread
        /// checks; its stance legs are logged, not held to the foot-over-foot bar.</summary>
        [UnityTest]
        public IEnumerator StairsDownStepTo()
        {
            motor.stairDownStepTo = true;
            yield return Course(FootIK.Quality.High, 60, 0, 0f, "-stepto");
        }

        /// <summary>Turning round halfway down the flight and walking back up it, along the flight and at 40 degrees to it (the
        /// camera swung round on the stairs; a MEDIUM player smoke once did this when a focus change jumped the mouse): the
        /// pinned feet hold, no stance leg is longer than the leg, and a foot left behind does not pull the hips down to the
        /// drop limit.</summary>
        [UnityTest]
        public IEnumerator StairsTurnBack([ValueSource(nameof(Qualities))] FootIK.Quality quality, [Values(0f, 40f)] float angle)
        {
            Time.captureFramerate = 30;
            feet.quality = quality;
            motor.Teleport(new Vector3(0f, LocomotionStub.Steps * LocomotionStub.Rise + 0.02f, LocomotionStub.StairsDownStart - 1.5f), 0f);
            feet.ResetFeet();
            for (int i = 0; i < 10; i++) yield return null;
            feet.FlushStances();
            feet.Segment = "down";
            motor.Intent = new PlayerIntent { Move = Vector2.up, Speed = PlayerInputReader.WalkSpeed };
            float turnAt = LocomotionStub.StairsDownStart + 4.5f * LocomotionStub.Run;
            for (int i = 0; i < 30 * 8 && motor.transform.position.z < turnAt; i++) yield return null;
            Assert.GreaterOrEqual(motor.transform.position.z, turnAt, "walked down to the middle of the flight");
            feet.FlushStances();
            feet.Segment = "turn-back";
            float a = angle * Mathf.Deg2Rad, lowest = 0f;
            feet.StairTrace = new System.Collections.Generic.List<string>();
            motor.Intent = new PlayerIntent { Move = new Vector2(-Mathf.Sin(a), -Mathf.Cos(a)), Speed = PlayerInputReader.WalkSpeed };
            for (int i = 0; i < 30 * 8 && motor.transform.position.z > LocomotionStub.StairsDownStart - 0.5f; i++)
            {
                yield return null;
                lowest = Mathf.Min(lowest, feet.PelvisOffset);
            }
            string traceFile = System.IO.Path.Combine(Application.dataPath, "..", "test-results", $"stair-trace-turnback-{quality}-{angle:0}.csv");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(traceFile));
            System.IO.File.WriteAllText(traceFile, FootIK.StairTraceHeader + "\n" + string.Join("\n", feet.StairTrace) + "\n");
            if (lowest <= -feet.pelvisMaxDrop + 0.05f)
            {
                // Which feet held the hips down: the trace rows from just before the hips first went that low.
                int first = feet.StairTrace.FindIndex(r => float.Parse(r.Split(',')[10], System.Globalization.CultureInfo.InvariantCulture) <= -feet.pelvisMaxDrop + 0.05f);
                for (int k = Mathf.Max(0, first - 4); k < Mathf.Min(feet.StairTrace.Count, first + 8); k++) TestContext.WriteLine("[turn-back] trace " + feet.StairTrace[k]);
            }
            feet.StairTrace = null;
            Assert.Less(motor.transform.position.z, LocomotionStub.StairsDownStart - 0.4f, "walked back up the flight");
            motor.Intent = default;
            for (int i = 0; i < 30; i++) yield return null;
            feet.FlushStances();
            foreach (var seg in new[] { "down", "turn-back" })
            {
                var s = feet.Drift.Stances.Where(x => x.Segment == seg).ToList();
                var c = feet.ContactDrift.Stances.Where(x => x.Segment == seg).ToList();
                float worst = s.Count > 0 ? s.Max(x => x.FinalM) : 0f, cworst = c.Count > 0 ? c.Max(x => x.FinalM) : 0f;
                float leg = s.Concat(c).Select(x => x.Stretch).DefaultIfEmpty(0f).Max();
                TestContext.WriteLine($"[turn-back] {quality} {angle:0} deg {seg}: {s.Count} stances, worst drift {worst * 100:0.00} cm, contact {cworst * 100:0.00} cm ({c.Count(x => x.LetGo)} let go), straightest leg {leg:0.000}; lowest hips turning back {lowest * 100:0.0} cm");
                Assert.LessOrEqual(worst, PlayerRoute.DriftLimit, $"{seg}: planted-foot drift");
                Assert.LessOrEqual(cworst, PlayerRoute.DriftLimit, $"{seg}: contact-window drift");
                Assert.LessOrEqual(leg, PlayerRoute.StairLegLimit, $"{seg}: a stance leg reached {leg:0.000} of the leg");
            }
            Assert.Greater(lowest, -feet.pelvisMaxDrop + 0.05f, "turning back: a foot left behind pulled the hips down to the drop limit");
        }

        IEnumerator Course(FootIK.Quality quality, int fps, int hitchEvery, float hitch, string tag = "")
        {
            Time.captureFramerate = fps;
            feet.quality = quality;
            feet.ReachTrace = new System.Collections.Generic.List<string>();
            if (quality == FootIK.Quality.High) feet.StairTrace = new System.Collections.Generic.List<string>();
            feet.PoseTrace = new System.Collections.Generic.List<string>();
            motor.Teleport(new Vector3(0f, 0.02f, LocomotionStub.SlopeUpStart - 3f), 0f);
            feet.ResetFeet();
            for (int i = 0; i < 10; i++) yield return null;
            motor.Intent = new PlayerIntent { Move = Vector2.up, Speed = PlayerInputReader.WalkSpeed };
            float maxY = 0f;
            var pelvis = new System.Collections.Generic.Dictionary<string, (float sum, float min, int n)>();
            var hips = new System.Collections.Generic.Dictionary<string, (float sum, float min, int n)>();
            var reach = new System.Collections.Generic.Dictionary<string, (float max, int over, int n)>();
            // Down the ramp, once on it: how far the hips climbed in the world from the lowest they had been. HipsAboveGround
            // comes from the last IK pass, which ran a frame ago with the body where it stood then, so it is added to that height:
            // added to this frame's (the motor has already moved), a long frame read as an 8 cm dip and the next frame as a climb.
            float downSince = -1f, downLowest = float.PositiveInfinity, downClimb = 0f, lastLong = -9f, climbAfterLong = -1f;
            float ikBodyY = motor.transform.position.y;
            // Down the ramp, pinned feet behind the hips: the highest heel over the flat sole (degrees), the highest ankle over
            // the ramp (m) and the most folded leg (from the bones); and the highest heel of a pinned foot ahead (a landing foot
            // reaching down may land on its forefoot).
            float downHeel = 0f, downAnkle = 0f, downFold = 9f, downFrontHeel = 0f;
            for (int i = 0; i < fps * 34 && motor.transform.position.z < LocomotionStub.StairsEnd + 2f; i++)
            {
                string seg = LocomotionStub.SegmentAt(motor.transform.position.z);
                if (seg != feet.Segment) { feet.FlushStances(); feet.Segment = seg; }
                maxY = Mathf.Max(maxY, motor.transform.position.y);
                bool longFrame = hitchEvery > 0 && i > 0 && i % hitchEvery == 0;
                if (longFrame) Time.captureDeltaTime = hitch;
                yield return null;
                if (longFrame) { Time.captureFramerate = fps; lastLong = Time.time; }
                pelvis.TryGetValue(seg, out var p);
                pelvis[seg] = (p.sum + feet.PelvisOffset, Mathf.Min(p.min, feet.PelvisOffset), p.n + 1);
                hips.TryGetValue(seg, out var h);
                hips[seg] = (h.sum + feet.HipsAboveGround, Mathf.Min(h.min == 0f ? 9f : h.min, feet.HipsAboveGround), h.n + 1);
                float leg = LegReach();
                reach.TryGetValue(seg, out var r);
                reach[seg] = (Mathf.Max(r.max, leg), r.over + (leg > PlayerRoute.StairLegLimit ? 1 : 0), r.n + 1);
                if (seg == "slope-down")
                {
                    if (downSince < 0f) downSince = Time.time;
                    float hip = ikBodyY + feet.HipsAboveGround;
                    if (Time.time - downSince > 0.6f)
                    {
                        downLowest = Mathf.Min(downLowest, hip);
                        if (hip - downLowest > downClimb) { downClimb = hip - downLowest; climbAfterLong = Time.time - lastLong; }
                        foreach (bool l in new[] { true, false })
                            if (!feet.Pinned(l)) continue;
                            else if (Behind(l))
                            {
                                downHeel = Mathf.Max(downHeel, feet.HeelOverGround(l));
                                downAnkle = Mathf.Max(downAnkle, feet.AnkleOverGround(l));
                                downFold = Mathf.Min(downFold, LegOf(l));
                            }
                            else downFrontHeel = Mathf.Max(downFrontHeel, feet.HeelOverGround(l));
                    }
                }
                ikBodyY = motor.transform.position.y;
            }
            foreach (var kv in reach) TestContext.WriteLine($"[reach] {quality} {fps} fps {kv.Key}: longest leg (either foot, every frame) {kv.Value.max:0.000}, {kv.Value.over} of {kv.Value.n} frames over {PlayerRoute.StairLegLimit:0.00}");
            foreach (var kv in pelvis) TestContext.WriteLine($"[pelvis] {quality} {kv.Key}: mean {kv.Value.sum / kv.Value.n * 100:0.0} cm, lowest {kv.Value.min * 100:0.0} cm; hips over the ground mean {hips[kv.Key].sum / hips[kv.Key].n * 100:0.0} cm, lowest {hips[kv.Key].min * 100:0.0} cm");
            TestContext.WriteLine($"[pelvis] {quality} releases {feet.Releases} (straight leg {feet.ReachReleases}), steps {feet.Steps}");
            Assert.Greater(motor.transform.position.z, LocomotionStub.StairsEnd + 1.5f, "got over the course");
            Assert.Greater(maxY, LocomotionStub.SlopeTop - 0.05f, "climbed the ramp");
            foreach (var line in feet.ReachTrace) TestContext.WriteLine("[reach] " + line);
            if (feet.StairTrace != null)
            {
                string file = System.IO.Path.Combine(Application.dataPath, "..", "test-results", $"stair-trace-{quality}-{fps}-{hitchEvery}.csv");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                System.IO.File.WriteAllText(file, FootIK.StairTraceHeader + "\n" + string.Join("\n", feet.StairTrace) + "\n");
                TestContext.WriteLine($"[stairs] trace {file}");
            }
            if (feet.PoseTrace != null)
            {
                string file = System.IO.Path.Combine(Application.dataPath, "..", "test-results", $"pose-trace-{quality}-{fps}{tag}{(hitchEvery > 0 ? $"-hitch{hitch * 1000f:0}" : "")}.csv");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                System.IO.File.WriteAllText(file, FootIK.PoseTraceHeader + "\n" + string.Join("\n", feet.PoseTrace) + "\n");
                TestContext.WriteLine($"[pose] trace {file}");
            }
            foreach (var seg in new[] { "slope-up", "slope-down", "stairs-up", "stairs-down" }) AssertDrift(seg, 1);
            // Down the 25 degree ramp the steps are short and the knees soft: the hips do not climb between footfalls (they
            // rose 6 cm and then fell onto the next foot) and drop no more than 22 cm under the walk's height (26 cm, with the
            // rear knee folded past a right angle, at the slowest gait's full step).
            TestContext.WriteLine($"[downhill] {quality} {fps} fps: the hips climbed at most {downClimb * 100f:0.0} cm in the world{(hitchEvery > 0 ? $" ({climbAfterLong * 1000f:0} ms after a long frame)" : "")}, pelvis lowest {pelvis["slope-down"].min * 100f:0.0} cm");
            TestContext.WriteLine($"[downhill] {quality} {fps} fps: pinned rear foot: heel at most {downHeel:0.0} degrees over the flat sole, ankle at most {downAnkle * 100f:0.0} cm over the ramp, most folded leg {downFold:0.000}; pinned front foot: heel at most {downFrontHeel:0.0} degrees");
            Assert.LessOrEqual(downClimb, 0.01f, "down the ramp the hips climbed between footfalls");
            // The rear foot stays flat-ish and planted (it stood on its toes, the heel 47 degrees up and the leg at 0.64).
            Assert.LessOrEqual(downHeel, feet.downhillToeOffRise + DownhillHeelSlack, "down the ramp the pinned rear foot stood on its toes");
            if (hitchEvery == 0) Assert.GreaterOrEqual(downFold, DownhillFold, "down the ramp the rear knee folded");
            if (hitchEvery == 0) Assert.Greater(pelvis["slope-down"].min, -0.22f, "down the ramp the hips dropped into a lunge");
            // Up the ramp and on the flights no leg, pinned or in the air, is longer than the leg (up the ramp the rear leg
            // lifting off was 1.01; on the flights a swing after a long frame was 1.04).
            foreach (var seg in new[] { "slope-up", "stairs-up", "stairs-down" })
                if (reach.TryGetValue(seg, out var r)) Assert.LessOrEqual(r.max, PlayerRoute.StairLegLimit, $"{seg}: a leg reached {r.max:0.000} of its length");
            AssertStairSteps(quality, fps);
            AssertStairsDownStraightens(quality, fps, tag.Length == 0);
            AssertStairsUpStraightens(quality, fps, tag.Length == 0);
        }

        /// <summary>
        /// Walking up a flight the leading leg straightens as it lifts the body onto its tread (10 to 15 degrees of knee at the
        /// end of its stance), not a crouch all the way up: the straightest pinned stance leg is at least
        /// <see cref="StairUpStraightest"/> of the leg.
        /// </summary>
        void AssertStairsUpStraightens(FootIK.Quality quality, int fps, bool check)
        {
            var legs = feet.Drift.Stances.Where(x => x.Segment == "stairs-up").Select(x => x.Stretch).OrderBy(x => x).ToList();
            Assert.GreaterOrEqual(legs.Count, 3, "stairs-up: stances");
            float median = legs[legs.Count / 2], top = legs[legs.Count - 1];
            TestContext.WriteLine($"[stairs-up] {quality} {fps} fps: {legs.Count} stances, straightest leg per stance {string.Join(" ", legs.Select(x => x.ToString("0.000")))}; median {median:0.000}, straightest {top:0.000}");
            if (check) Assert.GreaterOrEqual(top, StairUpStraightest, "stairs-up: the stance leg never straightens");
        }

        const float StairUpStraightest = 0.95f;

        /// <summary>
        /// Walking down a flight the stance leg straightens as the weight comes on (people land on a nearly straight leg, knee
        /// 10 to 20 degrees, and bend it only to lower the body onto the next tread), not a crouch all the way down: the
        /// straightest stance leg is at least <see cref="StairDownStraightest"/> of the leg, and the median stance's
        /// straightest at least <see cref="StairDownMedianStance"/>.
        /// </summary>
        void AssertStairsDownStraightens(FootIK.Quality quality, int fps, bool check)
        {
            var legs = feet.Drift.Stances.Where(x => x.Segment == "stairs-down").Select(x => x.Stretch).OrderBy(x => x).ToList(); // pinned stances
            Assert.GreaterOrEqual(legs.Count, 3, "stairs-down: stances");
            float median = legs[legs.Count / 2], top = legs[legs.Count - 1];
            TestContext.WriteLine($"[stairs-down] {quality} {fps} fps{(motor.stairDownStepTo ? " step-to" : "")}: {legs.Count} stances, straightest leg per stance {string.Join(" ", legs.Select(x => x.ToString("0.000")))}; median {median:0.000}, straightest {top:0.000}");
            if (!check) return; // step-to is measured against foot over foot, not held to it
            Assert.GreaterOrEqual(top, StairDownStraightest, "stairs-down: the stance leg never straightens");
            Assert.GreaterOrEqual(median, StairDownMedianStance, "stairs-down: most stances stay crouched");
        }

        const float StairDownStraightest = 0.95f, StairDownMedianStance = 0.93f;

        /// <summary>Tread by tread: every step on a flight planned onto a tread, no foot step over more than two treads (one per
        /// step, the feet passing each other), no stance leg longer than the leg.</summary>
        void AssertStairSteps(FootIK.Quality quality, int fps)
        {
            foreach (var seg in new[] { "stairs-up", "stairs-down" })
            {
                var legs = feet.ContactDrift.Stances.Concat(feet.Drift.Stances).Where(x => x.Segment == seg).ToList();
                var land = feet.Landings.Where(l => l.Segment == seg && !l.Standing).ToList();
                float leg = legs.Count > 0 ? legs.Max(x => x.Stretch) : 0f;
                string rises = string.Join(" ", land.Select(l => (l.Rise * 100).ToString("0")));
                TestContext.WriteLine($"[stairs] {quality} {fps} fps {seg}: straightest stance leg {leg:0.000}, {land.Count} planned steps, rise per foot step (cm) {rises}, ball on tread {string.Join(" ", land.Where(l => !float.IsNaN(l.Offset)).Select(l => (l.Offset * 100).ToString("0")))}");
                Assert.LessOrEqual(leg, PlayerRoute.StairLegLimit, $"{seg}: a stance leg reached {leg:0.000} of the leg length");
                Assert.GreaterOrEqual(land.Count, 5, $"{seg}: planned steps");
                foreach (var l in land) Assert.LessOrEqual(Mathf.Abs(l.Rise), 2 * LocomotionStub.Rise + 0.03f, $"{seg}: a foot step over more than two treads ({l.Rise * 100:0} cm)");
            }
        }

    }
}
