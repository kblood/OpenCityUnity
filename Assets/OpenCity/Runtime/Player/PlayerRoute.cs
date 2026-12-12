using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OpenCity.Player
{
    /// <summary>
    /// Smoke route player-walk (SmokeHarness --smoke player-walk): the player character on the locomotion stub
    /// (<see cref="LocomotionStub"/>), driven only by real Input System device events (keyboard state events, mouse deltas):
    /// idle with a mouse look, walk (W), jog (Caps Lock toggles it), sprint (Shift), stop, a 180 degree and a 90 degree turn in
    /// place (S, D from standing), then a walk over the 15 degree ramp up, the 25 degree ramp down and the stairs up and down.
    /// Chase-camera shots at each stage go to SHOT-NAME.png (the camera is pitched down with the mouse on the landing so the
    /// way down shows). Side-view frame sequences (SHOT-seq-NAME-NN.png, 24 frames at a fixed 30 fps of game time) record
    /// the turn in place, the ramp up and the stairs up and down. FootIK logs planted-foot drift per stance and segment,
    /// the straightest stance leg, every planned stair landing and how deep heel and toe went below the ground; the
    /// route fails (exit 10) when any stance drifts more than 5 cm, a stance leg on the stairs is longer than the leg, the
    /// player does not get over the course, or a gait or a turn in place did not happen. Writes player.json and
    /// player-trace.csv; the harness puts the summary into results.json under "player".
    /// </summary>
    public sealed partial class PlayerRoute : MonoBehaviour
    {
        public const int FailCode = 10;
        public const float DriftLimit = 0.05f;
        /// <summary>Hip to ankle over the leg length, at most, for a stance leg on the stairs.</summary>
        public const float StairLegLimit = 1.0f;
        public const int SequenceFrames = 24, SequenceFps = 30;
        /// <summary>A stair sequence covers a whole stride (two steps) at the stair gait's 0.55 m/s, not 1.5 steps.</summary>
        public const int StairSequenceFrames = 36;
        public const string PrefabResource = "OpenCityPlayer";

        public int Code;
        public string Problem;
        public bool Done { get; private set; }
        public string ResultJson { get; private set; }

        string route, outDir, shotBase;
        PlayerMotor motor;
        FootIK feet;
        Camera cam;
        PlayerCamera follow;
        bool City => route == "player-city" || route == "player-crowd";
        Keyboard keyboard;
        Mouse mouse;
        readonly HashSet<Key> held = new HashSet<Key>();
        readonly List<string> shots = new List<string>();
        readonly List<string> sequences = new List<string>();
        readonly StringBuilder trace = new StringBuilder("t,segment,x,y,z,yaw,speed,rate,footL,footR,grounded,turning,pelvis,stairWeight,stairMode,animSpeed\n");
        readonly Dictionary<string, (float t0, float t1, float z0, float z1, float maxSpeed, float maxY)> segments = new Dictionary<string, (float, float, float, float, float, float)>();
        readonly List<string> segmentOrder = new List<string>();
        string segment = "";
        float startTime, maxSpeed, maxZ, maxY;
        int unfocusedFrames, measuredFrames;
        bool sawTurnInPlace, measuring;

        public static bool Handles(string route) => route != null && route.StartsWith("player-", StringComparison.Ordinal);

        public IEnumerator Prepare(string routeName, string outDirectory, string shot)
        {
            route = routeName;
            outDir = outDirectory;
            shotBase = shot;
            if (route != "player-walk" && route != "player-city" && route != "player-crowd") { Fail(2, $"unknown player route {route} (player-walk, player-city, player-crowd)"); yield break; }
            var prefab = Resources.Load<GameObject>(PrefabResource);
            if (prefab == null) { Fail(9, $"no Resources/{PrefabResource} prefab in the build (Ci.BuildPlayerAssets)"); yield break; }
            if (City)
            {
                yield return PrepareCity(prefab);
                if (CrowdRoute && Code == 0) PrepareCrowd();
                yield break;
            }

            var previous = SceneManager.GetActiveScene();
            var scene = SceneManager.CreateScene("PlayerStub");
            SceneManager.SetActiveScene(scene);
            if (previous.IsValid() && previous.isLoaded)
            {
                var unload = SceneManager.UnloadSceneAsync(previous);
                while (unload != null && !unload.isDone) yield return null;
            }
            LocomotionStub.Build();

            if (!Spawn(prefab, new Vector3(0f, 0.02f, 2f), 0f)) yield break;

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.55f, 0.66f, 0.8f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 600f;
            camGo.AddComponent<AudioListener>();
            follow = camGo.AddComponent<PlayerCamera>();
            follow.target = motor;
            LiveInput();
        }

        /// <summary>The player prefab at <paramref name="position"/>, on the Ignore Raycast layer, FootIK at the tier's quality.</summary>
        bool Spawn(GameObject prefab, Vector3 position, float yawDegrees)
        {
            var player = Instantiate(prefab, position, Quaternion.Euler(0f, yawDegrees, 0f));
            player.name = "Player";
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2; // Ignore Raycast
            motor = player.GetComponent<PlayerMotor>();
            feet = player.GetComponentInChildren<FootIK>();
            if (motor == null || feet == null) { Fail(9, "the player prefab lacks PlayerMotor or FootIK"); return false; }
            feet.quality = FootIK.QualityForTier(QualityTiers.Current);
            feet.measureClearance = true;
            motor.Teleport(position, yawDegrees);
            return true;
        }

        void LiveInput()
        {
            // Other jobs' windows can take the focus on a shared GPU machine. By default the Input System then disables the
            // keyboard and mouse and drops the events this route queues (a MINIMAL run once never moved). The smoke keeps
            // the devices live without focus; the events still go through the whole Input System path.
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
            mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();
            Release();
            Physics.SyncTransforms();
        }

        void Fail(int code, string problem)
        {
            if (Code != 0) return;
            Code = code;
            Problem = problem;
        }

        /// <summary>Called by the harness when measuring starts: the input script runs from here.</summary>
        public void BeginMeasure()
        {
            if (Code != 0 || motor == null) { Done = true; return; }
            startTime = Time.time;
            measuring = true;
            StartCoroutine(CrowdRoute ? CrowdScript() : City ? CityScript() : Script());
        }

        // ---- input: real device state events ---------------------------------------------------------------------------
        void Keys(params Key[] keys)
        {
            held.Clear();
            foreach (var k in keys) held.Add(k);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(held.ToArray()));
        }

        void Release() => Keys();

        IEnumerator Tap(Key key, params Key[] alsoHeld)
        {
            var with = new List<Key>(alsoHeld) { key };
            Keys(with.ToArray());
            for (int i = 0; i < 3; i++) yield return null;
            Keys(alsoHeld);
            yield return null;
        }

        IEnumerator MouseLook(float pixels, float seconds, float pixelsY = 0f)
        {
            float t = 0f, sent = 0f, sentY = 0f;
            while (t < seconds)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / seconds);
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(pixels * k - sent, pixelsY * k - sentY) });
                sent = pixels * k;
                sentY = pixelsY * k;
                yield return null;
            }
            InputSystem.QueueStateEvent(mouse, new MouseState());
        }

        /// <summary>
        /// A side view of the player for <paramref name="frames"/> consecutive frames at a fixed 1/30 s of game time each
        /// (Time.captureDeltaTime), from a camera that stays where it was put at the start (<paramref name="distance"/> m to
        /// the player's right, or left with <paramref name="left"/>, at hip height, looking at where the hips will be halfway
        /// through, or at <paramref name="focusAt"/>: a step's edge), so a sliding or shuffling foot shows against the ground.
        /// Each frame is rendered into its own texture and saved as SHOT-seq-NAME-NN.png.
        /// </summary>
        IEnumerator Sequence(string name, int frames = SequenceFrames, bool left = false, Vector3? focusAt = null, float distance = 3.4f)
        {
            var rt = new RenderTexture(480, 600, 24, RenderTextureFormat.ARGB32) { name = "SequenceView", antiAliasing = 1 };
            rt.Create();
            var go = new GameObject("SequenceCamera");
            var side = go.AddComponent<Camera>();
            side.enabled = false;
            side.targetTexture = rt;
            side.clearFlags = cam != null ? cam.clearFlags : CameraClearFlags.SolidColor;
            side.backgroundColor = cam != null ? cam.backgroundColor : Color.gray;
            // The main camera's post (exposure, tonemapping) too, so the side view reads like the chase shots.
            var mainData = cam != null ? cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>() : null;
            if (mainData != null) side.GetUniversalAdditionalCameraData().renderPostProcessing = mainData.renderPostProcessing;
            side.fieldOfView = SequenceFov;
            side.nearClipPlane = 0.05f;
            side.farClipPlane = 200f;
            Transform t = motor.transform;
            Vector3 way = new Vector3(motor.Velocity.x, 0f, motor.Velocity.z) * (frames / (float)SequenceFps * 0.5f);
            Vector3 focus = focusAt ?? t.position + way + Vector3.up * 0.85f;
            if (!focusAt.HasValue)
            {
                // The whole way in view, feet to head: the ground where the player starts and where it will be at the end
                // (a flight or a ramp down drops 0.4 to 0.7 m over a sequence; at hip height the feet left the frame for
                // the last third of the stairs-down sheet), the camera backed off if the climb or drop needs it.
                float g0 = GroundY(t.position), g1 = GroundY(t.position + 2f * way);
                float low = Mathf.Min(g0, g1) - 0.08f, high = Mathf.Max(g0, g1) + FigureHeight;
                focus.y = (low + high) * 0.5f;
                distance = Mathf.Max(distance, ((high - low) * 0.5f + 0.12f) / Mathf.Tan(SequenceFov * 0.5f * Mathf.Deg2Rad));
            }
            go.transform.position = focus + t.right * (left ? -distance : distance) + Vector3.up * 0.15f;
            go.transform.LookAt(focus);
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            float before = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / SequenceFps;
            float t0 = Time.time;
            var start = t.position;
            try
            {
                for (int i = 0; i < frames; i++)
                {
                    yield return new WaitForEndOfFrame();
                    var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = rt };
                    if (UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(side, request)) UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(side, request);
                    else side.Render();
                    var active = RenderTexture.active;
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                    tex.Apply(false);
                    RenderTexture.active = active;
                    File.WriteAllBytes(Path.Combine(outDir, $"{shotBase}-seq-{name}-{i:00}.png"), tex.EncodeToPNG());
                    yield return null;
                }
            }
            finally
            {
                Time.captureDeltaTime = before;
                Destroy(tex);
                Destroy(go);
                rt.Release();
                Destroy(rt);
            }
            var end = t.position;
            sequences.Add(string.Format(CultureInfo.InvariantCulture,
                "{{\"name\":\"{0}\",\"files\":\"{1}-seq-{0}-NN.png\",\"frames\":{2},\"fps\":{3},\"segment\":\"{4}\",\"t\":{5:0.00},\"from\":[{6:0.000},{7:0.000},{8:0.000}],\"to\":[{9:0.000},{10:0.000},{11:0.000}],\"camera\":\"fixed, {13:0.0} m to the {12} at hip height{14}\"}}",
                name, shotBase, frames, SequenceFps, segment, t0 - startTime, start.x, start.y, start.z, end.x, end.y, end.z, left ? "left" : "right", distance, focusAt.HasValue ? ", on the step edge" : ""));
        }

        const float SequenceFov = 42f, FigureHeight = 1.85f;

        /// <summary>The ground under <paramref name="p"/> (the player is on Ignore Raycast), or p.y when there is none.</summary>
        static float GroundY(Vector3 p) =>
            Physics.Raycast(p + Vector3.up * 2.5f, Vector3.down, out var hit, 6f, ~(1 << 2), QueryTriggerInteraction.Ignore) ? hit.point.y : p.y;

        IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        IEnumerator Shot(string name)
        {
            BeginInstrument();
            try { yield return ShotFrames(name); }
            finally { EndInstrument(); }
        }

        IEnumerator ShotFrames(string name)
        {
            yield return new WaitForEndOfFrame();
            // Reading the frame back and the PNG encode take a few hundred ms. Without this the next frame would advance the
            // game by all of it: the player 0.65 m on at a walk with a foot still pinned, which the IK can only reach by
            // dropping the hips, so the next shot (0.13 s later, the first frame after) caught the player in a 40 cm crouch.
            // The frame after a shot advances by a normal frame's time instead, as a sequence frame does.
            float before = Time.captureDeltaTime;
            if (before <= 0f) Time.captureDeltaTime = Mathf.Clamp(Time.smoothDeltaTime, 1f / 240f, 1f / 30f);
            try
            {
                var tex = Smoke.SmokeHarness.CaptureFrame(out string method);
                if (tex == null) { Debug.LogWarning($"[player] shot {name}: no capture ({method})"); Time.captureDeltaTime = before; yield break; }
                string file = $"{shotBase}-{name}.png";
                File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToPNG());
                Destroy(tex);
                var p = motor.transform.position;
                shots.Add(string.Format(CultureInfo.InvariantCulture, "{{\"name\":\"{0}\",\"file\":\"{1}\",\"t\":{2:0.00},\"segment\":\"{3}\",\"pos\":[{4:0.000},{5:0.000},{6:0.000}],\"speed\":{7:0.000}}}",
                    name, file, Time.time - startTime, segment, p.x, p.y, p.z, motor.PlanarSpeed));
            }
            catch (Exception e) { Debug.LogWarning($"[player] shot {name} failed: {e.Message}"); }
            yield return null;
            Time.captureDeltaTime = before;
        }

        void Segment(string name)
        {
            feet.FlushStances(contactWindows: false);
            segment = name;
            feet.Segment = name;
            if (!segments.ContainsKey(name)) segmentOrder.Add(name);
        }

        IEnumerator Script()
        {
            // Idle, a mouse look to the right and back (the camera orbits, the player stays).
            Segment("idle");
            yield return Wait(0.6f);
            yield return MouseLook(160f, 0.4f);
            yield return Shot("look");
            yield return MouseLook(-160f, 0.4f);
            yield return Wait(0.4f);
            yield return Shot("idle");

            Segment("walk");
            Keys(Key.W);
            yield return Wait(2.6f);
            yield return Shot("walk");
            yield return Wait(0.6f);

            Segment("jog");
            yield return Tap(Key.CapsLock, Key.W);
            yield return Wait(2.2f);
            yield return Shot("jog");
            yield return Wait(0.6f);

            Segment("sprint");
            Keys(Key.W, Key.LeftShift);
            yield return Wait(2.0f);
            yield return Shot("sprint");
            yield return Wait(0.5f);

            Segment("stop");
            Release();
            yield return Wait(0.12f);
            yield return Shot("stop");
            yield return Tap(Key.CapsLock); // jog off again
            yield return Wait(1.6f);
            yield return Shot("stop-settled");

            Segment("turn");
            Keys(Key.S);                     // 180 degrees: turn in place, then walk toward the camera
            yield return Sequence("turn-in-place");
            yield return Shot("turn-180");
            yield return Wait(0.15f);
            Release();
            yield return Wait(1.0f);
            Keys(Key.W);                     // and back
            yield return Wait(0.95f);
            Release();
            yield return Wait(1.0f);
            Keys(Key.D);                     // 90 degrees right
            yield return Wait(0.25f);
            yield return Shot("turn-90");
            yield return Wait(0.35f);
            Release();
            yield return Wait(1.0f);
            yield return Shot("turn-settled");

            // The course: walk (W) up the ramp, down the steeper ramp, up and down the stairs.
            Segment("course-flat");
            Keys(Key.W);
            // Marks: a frame sequence (seq), a chase-camera shot, or a mouse pitch (the camera looks down the stairs from
            // the landing: at its usual pitch the line of sight is flatter than the flight and the feet hide behind the
            // nosings; it looks up again at the bottom).
            const float PitchDownPixels = 232f; // 0.58 rad at LookGain 0.0025
            var marks = new (float z, string kind, string name)[]
            {
                (LocomotionStub.SlopeUpStart + 3.0f, "seq", "ramp-up"),
                (LocomotionStub.SlopeUpStart + 4.5f, "shot", "slope-up"),
                (LocomotionStub.PlateauEnd + 0.6f, "seq", "ramp-down"), (LocomotionStub.PlateauEnd + 2.3f, "shot", "slope-down"),
                (LocomotionStub.StairsStart + 0.5f, "seq", "stairs-up"),
                (LocomotionStub.StairsStart + 1.3f, "shot", "stairs-up"),
                (LocomotionStub.StairsTopStart + 0.8f, "pitch", "down"),
                (LocomotionStub.StairsDownStart + 0.2f, "seq", "stairs-down"),
                (LocomotionStub.StairsDownStart + 1.0f, "shot", "stairs-down"),
                (LocomotionStub.StairsEnd + 0.8f, "pitch", "up"),
            };
            int next = 0;
            float giveUp = Time.time + 50f;
            while (motor.transform.position.z < LocomotionStub.StairsEnd + 3f && Time.time < giveUp)
            {
                string seg = LocomotionStub.SegmentAt(motor.transform.position.z);
                if (seg != segment) Segment(seg);
                if (next < marks.Length && motor.transform.position.z >= marks[next].z)
                {
                    var m = marks[next++];
                    if (m.kind == "seq") yield return Sequence(m.name, m.name.StartsWith("stairs") ? StairSequenceFrames : SequenceFrames);
                    else if (m.kind == "shot") yield return Shot(m.name);
                    else StartCoroutine(MouseLook(0f, 0.5f, m.name == "down" ? -PitchDownPixels : PitchDownPixels));
                }
                else yield return null;
            }
            Segment("end");
            Release();
            yield return Wait(1.5f);
            feet.FlushStances();
            measuring = false;
            Done = true;
        }

        void LateUpdate()
        {
            if (!measuring || motor == null) return;
            float t = Time.time - startTime;
            var p = motor.transform.position;
            float speed = motor.PlanarSpeed;
            maxSpeed = Mathf.Max(maxSpeed, speed);
            measuredFrames++;
            if (!Application.isFocused) unfocusedFrames++;
            maxZ = Mathf.Max(maxZ, p.z);
            maxY = Mathf.Max(maxY, p.y);
            if (City) TrackCity(p);
            if (CrowdRoute) { TrackCrowd(); TrackGate(); }
            sawTurnInPlace |= motor.TurningInPlace;
            var anim = motor.Animator;
            float fl = anim != null ? anim.GetFloat("FootL") : 0f, fr = anim != null ? anim.GetFloat("FootR") : 0f;
            if (!segments.TryGetValue(segment, out var s)) s = (t, t, p.z, p.z, 0f, p.y);
            segments[segment] = (s.t0, t, s.z0, p.z, Mathf.Max(s.maxSpeed, speed), Mathf.Max(s.maxY, p.y));
            trace.Append(string.Format(CultureInfo.InvariantCulture, "{0:0.0000},{1},{2:0.0000},{3:0.0000},{4:0.0000},{5:0.00},{6:0.000},{7:0.000},{8:0.00},{9:0.00},{10},{11},{12:0.0000},{13:0.000},{14},{15:0.000}\n",
                t, segment, p.x, p.y, p.z, motor.Yaw, speed, motor.LocoRate, fl, fr, motor.Grounded ? 1 : 0, motor.TurningInPlace ? 1 : 0, feet.PelvisOffset,
                motor.StairWeight, feet.StairMode ? 1 : 0, motor.AnimSpeed));
        }

        void AppendDrift(StringBuilder sb, string key, List<DriftLog.Stance> all, string metric)
        {
            var inv = CultureInfo.InvariantCulture;
            var final = DriftLog.Summarize(all.Select(x => x.FinalM));
            var raw = DriftLog.Summarize(all.Select(x => x.RawM));
            sb.Append(string.Format(inv, ",\"{0}\":{{\"limitM\":{1},\"metric\":\"{2}\",\"stances\":{3},\"letGo\":{4},\"finalM\":{{\"p50\":{5:0.0000},\"p95\":{6:0.0000},\"max\":{7:0.0000}}},\"animationOnlyM\":{{\"p50\":{8:0.0000},\"p95\":{9:0.0000},\"max\":{10:0.0000}}},\"bySegment\":{{",
                key, DriftLimit, metric, final.Count, all.Count(x => x.LetGo), final.P50, final.P95, final.Max, raw.P50, raw.P95, raw.Max));
            bool first = true;
            foreach (var name in segmentOrder)
            {
                var list = all.Where(x => x.Segment == name).ToList();
                if (list.Count == 0) continue;
                var f = DriftLog.Summarize(list.Select(x => x.FinalM));
                var r = DriftLog.Summarize(list.Select(x => x.RawM));
                if (!first) sb.Append(',');
                first = false;
                sb.Append(string.Format(inv, "\"{0}\":{{\"stances\":{1},\"letGo\":{2},\"finalP50\":{3:0.0000},\"finalP95\":{4:0.0000},\"finalMax\":{5:0.0000},\"animP95\":{6:0.0000},\"animMax\":{7:0.0000},\"straightestLeg\":{8:0.000}}}",
                    name, f.Count, list.Count(x => x.LetGo), f.P50, f.P95, f.Max, r.P95, r.Max, list.Max(x => x.Stretch)));
            }
            sb.Append("}}");
        }

        /// <summary>
        /// "letGoLead": for the contact windows whose pin let go, how long before the clip's own lift the pin let go (s), per
        /// segment. Tens of milliseconds is an early toe-off the swing takes over; a lead near the stance length is a re-step.
        /// </summary>
        void AppendLetGoLead(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            sb.Append(string.Format(inv, ",\"letGoLead\":{{\"metric\":\"per contact window whose pin let go: seconds from the let-go to the clip's own lift (contact curve under 0.5), capped at {0:0.0} s\",\"bySegment\":{{", FootIK.LetGoLeadCap));
            sb.Append(string.Join(",", segmentOrder.Select(n => (n, list: feet.LetGoLead.Where(x => x.Key == n).Select(x => x.Value).OrderBy(v => v).ToList()))
                .Where(x => x.list.Count > 0)
                .Select(x => string.Format(inv, "\"{0}\":{{\"n\":{1},\"min\":{2:0.000},\"p50\":{3:0.000},\"max\":{4:0.000}}}", x.n, x.list.Count, x.list[0], x.list[x.list.Count / 2], x.list[x.list.Count - 1]))));
            sb.Append("}}");
        }

        static readonly string[] StairSegments = { "stairs-up", "landing", "stairs-down" };

        /// <summary>
        /// "stairs": the straightest stance leg on the flights (hip to ankle over the leg length, every contact window and
        /// pinned stance; the check is at most <see cref="StairLegLimit"/>), every planned landing by segment (rise and run per
        /// step, treads per step, where on its tread the ball landed) and "clearance": per segment, how deep the toe tip
        /// and heel of the sole went below the ground under them, in stance and in the air.
        /// </summary>
        void AppendStairs(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            float legMax = 0f;
            string legWhere = "";
            foreach (var x in feet.ContactDrift.Stances.Concat(feet.Drift.Stances))
                if (StairSegments.Contains(x.Segment) && x.Stretch > legMax) { legMax = x.Stretch; legWhere = $"{x.Foot} foot, {x.Segment}"; }
            sb.Append(string.Format(inv, ",\"stairs\":{{\"legLimit\":{0},\"straightestLeg\":{1:0.000},\"straightestLegAt\":\"{2}\",\"plannedSteps\":{3},\"landings\":{{", StairLegLimit, legMax, legWhere, feet.PlannedSteps));
            bool first = true;
            foreach (var name in segmentOrder)
            {
                var list = feet.Landings.Where(l => l.Segment == name && !l.Standing).ToList();
                if (list.Count == 0) continue;
                var treads = list.Select(l => Mathf.RoundToInt(Mathf.Abs(l.Rise) / LocomotionStub.Rise)).ToList();
                var offsets = list.Where(l => !float.IsNaN(l.Offset)).Select(l => l.Offset).ToList();
                if (!first) sb.Append(',');
                first = false;
                sb.Append(string.Format(inv, "\"{0}\":{{\"count\":{1},\"riseMeanM\":{2:0.000},\"riseMaxM\":{3:0.000},\"runMeanM\":{4:0.000},\"runMaxM\":{5:0.000},\"treadsPerFootStep\":[{6}],\"ballOnTreadM\":{{\"n\":{7},\"min\":{8:0.000},\"max\":{9:0.000}}}}}",
                    name, list.Count, list.Average(l => l.Rise), list.Max(l => Mathf.Abs(l.Rise)), list.Average(l => l.Run), list.Max(l => l.Run),
                    string.Join(",", treads), offsets.Count, offsets.Count > 0 ? offsets.Min() : 0f, offsets.Count > 0 ? offsets.Max() : 0f));
            }
            sb.Append("}}");
            sb.Append(",\"clearance\":{\"metric\":\"deepest the sole's toe tip / heel went below the ground under it (m), stance and in the air; the sole is a line through the ball at its idle height, along the foot\",\"bySegment\":{");
            sb.Append(string.Join(",", segmentOrder.Where(feet.Clearance.ContainsKey).Select(n =>
            {
                var c = feet.Clearance[n];
                return string.Format(inv, "\"{0}\":{{\"stanceToeM\":{1:0.000},\"stanceHeelM\":{2:0.000},\"airToeM\":{3:0.000},\"airHeelM\":{4:0.000}}}", n, c[0], c[1], c[2], c[3]);
            })));
            sb.Append("}}");
            if (legMax > StairLegLimit) Fail(FailCode, string.Format(inv, "a stance leg on the stairs reached {0:0.000} of the leg length (limit {1:0.0}): {2}", legMax, StairLegLimit, legWhere));
        }

        /// <summary>After the harness's own screenshot: checks and records.</summary>

        public IEnumerator Finish(string shot)
        {
            Release();
            yield return null;
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder("{");
            sb.Append("\"schema\":\"opencity-unity-player-route/2\"");
            sb.Append($",\"route\":\"{route}\",\"tier\":\"{QualityTiers.Current}\",\"footIkQuality\":\"{feet?.quality}\"");
            sb.Append(",\"input\":{\"keyboard\":").Append(keyboard != null ? "true" : "false").Append(",\"mouse\":").Append(mouse != null ? "true" : "false").Append(",\"via\":\"InputSystem.QueueStateEvent\"")
            .Append(string.Format(inv, ",\"backgroundBehavior\":\"{0}\",\"unfocusedFrames\":{1},\"frames\":{2}}}", InputSystem.settings.backgroundBehavior, unfocusedFrames, measuredFrames));
            if (feet != null)
            {
                // contactDrift (the acceptance measure): every contact window of the clips, pinned or not. drift: the pinned
                // frames only (how well the pin itself holds).
                AppendDrift(sb, "contactDrift", feet.ContactDrift.Stances, "per contact window (the clip's contact curve says planted, or the foot is pinned while standing), pinned or not: largest horizontal move of the ball-of-foot bone from where the window began, world space");
                AppendDrift(sb, "drift", feet.Drift.Stances, "per pinned stance (pin to let-go): largest horizontal move of the ball-of-foot bone from where it planted, world space");
                sb.Append(string.Format(inv, ",\"releases\":{0},\"straightLegReleases\":{1},\"steps\":{2}", feet.Releases, feet.ReachReleases, feet.Steps));
                AppendLetGoLead(sb);
                AppendStairs(sb);
                foreach (var (label, list) in new[] { ("contact window", feet.ContactDrift.Stances), ("pinned stance", feet.Drift.Stances) })
                {
                    if (list.Count == 0) { Fail(FailCode, $"no {label} was measured"); continue; }
                    var worst = list.OrderByDescending(x => x.FinalM).First();
                    if (worst.FinalM > DriftLimit)
                        Fail(FailCode, string.Format(inv, "planted foot drifted {0:0.0} cm in a {1} (limit {2:0} cm): {3} foot, segment {4}", worst.FinalM * 100, label, DriftLimit * 100, worst.Foot, worst.Segment));
                }
            }
            sb.Append(",\"segments\":{");
            sb.Append(string.Join(",", segmentOrder.Where(segments.ContainsKey).Select(n =>
            {
                var s = segments[n];
                return string.Format(inv, "\"{0}\":{{\"t0\":{1:0.00},\"t1\":{2:0.00},\"z0\":{3:0.00},\"z1\":{4:0.00},\"maxSpeed\":{5:0.000},\"maxY\":{6:0.000}}}", n, s.t0, s.t1, s.z0, s.z1, s.maxSpeed, s.maxY);
            })));
            sb.Append('}');
            sb.Append(string.Format(inv, ",\"maxSpeed\":{0:0.000},\"maxZ\":{1:0.000},\"maxY\":{2:0.000},\"turnInPlace\":{3}", maxSpeed, maxZ, maxY, sawTurnInPlace ? "true" : "false"));
            sb.Append(",\"shots\":[").Append(string.Join(",", shots)).Append(']');
            sb.Append(",\"sequences\":[").Append(string.Join(",", sequences)).Append(']');
            if (CrowdRoute) AppendCrowd(sb);
            else if (City) AppendCity(sb);
            else
            {
                if (maxZ < LocomotionStub.StairsEnd + 1f) Fail(FailCode, $"the player did not get over the course (max z {maxZ:0.0}, stairs end at {LocomotionStub.StairsEnd:0.0})");
                if (maxY < LocomotionStub.SlopeTop - 0.1f) Fail(FailCode, $"the player did not climb the ramp (max y {maxY:0.00})");
            }
            // The crowd route walks only (its checks are the crowd's, AppendCrowd).
            if (!CrowdRoute)
            {
                if (maxSpeed < PlayerInputReader.SprintSpeed * 0.95f) Fail(FailCode, $"no sprint (max speed {maxSpeed:0.00} m/s)");
                if (segments.TryGetValue("jog", out var jog) && jog.maxSpeed < PlayerInputReader.JogSpeed * 0.95f) Fail(FailCode, $"no jog (max {jog.maxSpeed:0.00} m/s)");
                if (!sawTurnInPlace) Fail(FailCode, "no turn in place happened");
            }
            sb.Append(",\"ok\":").Append(Code == 0 ? "true" : "false");
            sb.Append(",\"problem\":").Append(Problem == null ? "null" : "\"" + Problem.Replace("\"", "'") + "\"");
            sb.Append('}');
            ResultJson = sb.ToString();
            File.WriteAllText(Path.Combine(outDir, "player.json"), ResultJson + "\n");
            File.WriteAllText(Path.Combine(outDir, "player-trace.csv"), trace.ToString());
        }
    }
}
