using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenCity.Player;
using OpenCity.Smoke;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// What the two bike routes (bike-ride in the city, bike-track on the proving ground) share: a keyboard, mouse and gamepad fed
    /// with real Input System state events, the player prefab, waits on the bike's physics ticks, shots and the numbers.
    /// </summary>
    public sealed class BikeRouteRig
    {
        public const int FailCode = 10;
        public const float ContactLimitM = 0.02f, RiderLimitM = 0.02f, PopLimitM = 0.05f;
        /// <summary>A crashed bike lies when its up axis is no higher than this (60 degrees over).</summary>
        public const float LyingUpLimit = 0.5f;
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public readonly SmokeRouteContext Ctx;
        /// <summary>The name in front of its log lines.</summary>
        public string Tag = "two-wheel";
        public PlayerMotor Motor;
        public FootIK Feet;
        public BikeEntry Entry;
        public BikeProbe Probe;
        public PlayerBike Bike;
        public Camera Cam;
        Keyboard keyboard;
        Mouse mouse;
        Gamepad pad;
        readonly HashSet<Key> held = new HashSet<Key>();
        GamepadState stick;
        public readonly List<string> Steps = new List<string>();

        public BikeRouteRig(SmokeRouteContext ctx) => Ctx = ctx;

        public void Fail(string problem)
        {
            Debug.LogWarning($"[{Tag}] {problem}");
            Steps.Add("FAIL " + problem);
            Ctx.Fail(FailCode, problem);
        }

        public float Float(string name, float fallback) =>
            float.TryParse(Ctx.Option(name), NumberStyles.Float, Inv, out float v) ? v : fallback;

        public static string F(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "null" : v.ToString("0.###", Inv);

        // ------------------------------------------------------------------------------------------------ player, input

        public bool SpawnPlayer(Vector3 at, float yaw)
        {
            if (!PlayerSpawn.At(at, yaw, out Motor, out Feet, out string problem)) { Ctx.Fail(9, problem); return false; }
            return true;
        }

        /// <summary>Devices that stay live without the window's focus (PlayerRoute.LiveInput).</summary>
        public void LiveInput()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
            mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();
            pad = InputSystem.AddDevice<Gamepad>();
            Release();
        }

        public void Keys(params Key[] keys)
        {
            held.Clear();
            foreach (var k in keys) held.Add(k);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(held.ToArray()));
        }

        public void Set(Key key, bool down)
        {
            if (held.Contains(key) == down) return;
            if (down) held.Add(key); else held.Remove(key);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(held.ToArray()));
        }

        public void Pad(float x, float throttle = 0f, float brake = 0f)
        {
            stick = new GamepadState { leftStick = new Vector2(x, 0f), rightTrigger = throttle, leftTrigger = brake };
            InputSystem.QueueStateEvent(pad, stick);
        }

        public void Release()
        {
            Keys();
            Pad(0f);
            InputSystem.QueueStateEvent(mouse, new MouseState());
        }

        /// <summary>Takes the pad away again (the interactive mode leaves the player's own devices alone).</summary>
        public void Unplug()
        {
            if (pad != null) InputSystem.RemoveDevice(pad);
            pad = null;
        }

        public IEnumerator Tap(Key key)
        {
            Set(key, true);
            yield return null;
            yield return null;
            Set(key, false);
            yield return null;
        }

        // ------------------------------------------------------------------------------------------------ waits, shots

        public IEnumerator Seconds(float s)
        {
            float end = Time.time + s;
            while (Time.time < end) yield return null;
        }

        public IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.time + seconds;
            while (!done() && Time.time < end) yield return null;
            if (!done()) Fail($"{what}: not within {seconds:0.#} s");
        }

        public IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var shot = Ctx.Shot(name);
            if (shot.Problem != null) Ctx.Fail(1, $"shot {name}: {shot.Problem}");
        }

        /// <summary>One frame from a camera fixed to the bike (or to the player off it), the rig back after it.</summary>
        public IEnumerator SideShot(string name, Vector3 eyeLocal, Vector3 atLocal, float fov = 45f, bool player = false)
        {
            var chase = Entry.RideCamera;
            var foot = Entry.FootCamera;
            bool c = chase != null && chase.enabled, f = foot != null && foot.enabled;
            if (chase != null) chase.enabled = false;
            if (foot != null) foot.enabled = false;
            float was = Cam.fieldOfView;
            var place = Cam.gameObject.AddComponent<SideCamera>();
            place.Target = player ? Motor.transform : Bike.transform;
            place.Eye = eyeLocal;
            place.At = atLocal;
            place.Fov = fov;
            yield return Shot(name);
            UnityEngine.Object.DestroyImmediate(place);
            Cam.fieldOfView = was;
            if (chase != null) chase.enabled = c;
            if (foot != null) foot.enabled = f;
        }

        [DefaultExecutionOrder(1200)]
        sealed class SideCamera : MonoBehaviour
        {
            public Transform Target;
            public Vector3 Eye, At;
            public float Fov;

            void LateUpdate()
            {
                Quaternion yaw = Quaternion.Euler(0f, Target.eulerAngles.y, 0f);
                Vector3 eye = Target.position + yaw * Eye, at = Target.position + yaw * At;
                transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, Vector3.up));
                GetComponent<Camera>().fieldOfView = Fov;
            }
        }

        // ------------------------------------------------------------------------------------------------ the bike

        /// <summary>The stick that makes the bike turn onto a pure-pursuit arc: the lean of that arc at this speed over the
        /// spec's largest, or the bars' angle at walking speed. Positive = the core's left = the stick's negative x.</summary>
        public float StickFor(float error, float lookAhead, float speed)
        {
            float curvature = 2f * Mathf.Sin(Mathf.Clamp(error, -1.5f, 1.5f)) / Mathf.Max(2f, lookAhead);
            float lean = Mathf.Atan(speed * speed * curvature / 9.81f) / Bike.Data.MaxLeanRad;
            float bars = Mathf.Atan(curvature * (Bike.Data.FrontAxle.z - Bike.Data.RearAxle.z)) / 0.6f;
            float left = Mathf.Clamp(Mathf.Lerp(bars, lean, Mathf.InverseLerp(1.6f, 2.6f, speed)), -0.85f, 0.85f);
            // the game's stick deadzone: past it the stick counts whole
            float x = -left;
            return Mathf.Abs(x) < 0.03f ? 0f : Mathf.Sign(x) * Mathf.Max(Mathf.Abs(x), DrivingInput.StickDeadzone + 0.01f);
        }

        public float Speed => Bike != null ? (float)Bike.Output.SignedSpeedMps : 0f;

        public IEnumerator Stop(float seconds = 8f)
        {
            Pad(0f);
            Keys(Key.S);
            // held on at a standstill S walks the bike back, and a long frame can step over the moment it stands
            yield return Until(() => Bike.Crashed || Speed < 0.15f, seconds, "stop");
            Keys(Key.Space);
            yield return Seconds(0.5f);
            if (!Bike.Crashed) yield return Until(() => Mathf.Abs(Speed) < 0.15f, 2f, "stand with the brake on");
            Keys();
        }

        /// <summary>Walks the player with real input: the mouse turns the view toward the point, W walks.</summary>
        public IEnumerator WalkTo(Func<Vector3> point, float within, float seconds) => WalkTo(point, within, seconds, null);

        /// <summary>As above, stopping where he is (still walking, the keys let go) the frame <paramref name="stop"/> holds (lane
        /// playtest-fix: F the moment a prompt shows, as a player does).</summary>
        public IEnumerator WalkTo(Func<Vector3> point, float within, float seconds, Func<bool> stop)
        {
            float end = Time.time + seconds;
            while (Time.time < end)
            {
                if (stop != null && stop())
                {
                    InputSystem.QueueStateEvent(mouse, new MouseState());
                    Keys();
                    yield break;
                }
                Vector3 to = point() - Motor.transform.position;
                to.y = 0f;
                if (to.magnitude <= within) break;
                float off = Mathf.DeltaAngle(Motor.cameraYaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
                float turn = Mathf.Clamp(off, -240f * Time.deltaTime, 240f * Time.deltaTime);
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(turn * Mathf.Deg2Rad / PlayerMotor.LookGain, 0f) });
                Set(Key.W, Mathf.Abs(off) < 50f);
                yield return null;
            }
            InputSystem.QueueStateEvent(mouse, new MouseState());
            Keys();
            yield return Until(() => Motor.PlanarSpeed < 0.05f, 2f, "stand still");
        }

        /// <summary>F, the walk round the bike and the swing on; fails when the player is not riding in time.</summary>
        public IEnumerator GetOn(string shot = null)
        {
            yield return Tap(Key.F);
            if (Entry.State == BikeEntry.Phase.OnFoot) { Fail($"F did nothing on foot: {Entry.Problem ?? "no bike in reach"}"); yield break; }
            yield return Until(() => Entry.State == BikeEntry.Phase.Mounting || Entry.State == BikeEntry.Phase.OnFoot, 12f, "reach the bike");
            Bike = Entry.Bike;
            Probe.bike = Bike;
            Bike.Measure = true;
            if (shot != null) { yield return Seconds(0.45f); yield return Shot(shot); }
            yield return Until(() => Entry.State == BikeEntry.Phase.Riding || Entry.State == BikeEntry.Phase.OnFoot, 6f, "get on");
            if (Entry.State != BikeEntry.Phase.Riding) Fail($"did not get on: {Entry.Problem}");
            yield return Seconds(PlayerBike.StandSeconds + 0.1f);
        }

        // ------------------------------------------------------------------------------------------------ numbers

        public static string Stats(List<float> v) => v.Count == 0 ? "null" : string.Format(Inv,
            "{{\"n\":{0},\"mean\":{1:0.000},\"p50\":{2:0.000},\"p95\":{3:0.000},\"p99\":{4:0.000},\"max\":{5:0.000}}}",
            v.Count, v.Average(), BikeProbe.Percentile(v, 0.5f), BikeProbe.Percentile(v, 0.95f), BikeProbe.Percentile(v, 0.99f), v.Max());

        public static string Quote(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        public string RiderJson() => Entry.Rider == null ? "null"
            : "{" + string.Join(",", Entry.Rider.Jumps.Select(j => Quote(j.Key.ToString()) + ":" + Quote(j.Value.ToString()))) + "}";

        public string BikeJson() => string.Format(Inv,
            "{{\"id\":{0},\"tier\":{1},\"layer\":{2},\"ticks\":{3},\"distanceM\":{4:0.0},\"maxLeanRad\":{5:0.000},\"contactDepthM\":{6:0.0000},\"contactWith\":{7},\"contacts\":{8},\"tyreDepthM\":{9:0.0000},\"tyreDepthAtLeanRad\":{10:0.000},\"tyreHoverM\":{11:0.0000},\"crashed\":{12},\"crashCause\":{13},\"crashMps\":{14:0.00},\"tickMs\":{15},\"simulateMs\":{16},\"frameMs\":{17},\"frameDtMs\":{18},\"tyreEvenDepthM\":{19:0.0000},\"tyreEvenHoverM\":{20:0.0000},\"tyreEvenAt\":{21},\"tyreCrashM\":{22:0.0000}}}",
            Quote(Bike.Data.Id), Quote(QualityTiers.Current), Bike.gameObject.layer, Bike.Ticks, Bike.DistanceM, Bike.MaxAbsLeanRad, Bike.WorstContactM, Quote(Bike.WorstContactWith), Bike.ContactsSeen,
            Bike.WorstTyreM, Bike.WorstTyreLeanRad, Bike.WorstTyreHoverM, Bike.EverCrashed ? "true" : "false", Quote(Bike.CrashCause.ToString()), Bike.CrashSpeedMps,
            Stats(Bike.TickMs), Stats(Bike.SimulateMs), Stats(Bike.FrameMs), Stats(Bike.FrameDtMs), Bike.WorstTyreEvenM, Bike.WorstTyreEvenHoverM, Quote(Bike.WorstTyreEvenAt), Bike.WorstTyreCrashM);

        /// <summary>The acceptance limits every ride is held to.</summary>
        public void CheckRider(bool kerbs = true)
        {
            if (Probe.RidingFrames == 0) Fail("the rider never rode");
            if (Probe.HandM > RiderLimitM) Fail(FormattableString.Invariant($"a hand was {Probe.HandM * 100:0.0} cm off its grip (at most {RiderLimitM * 100:0} cm)"));
            if (Probe.FootM > RiderLimitM) Fail(FormattableString.Invariant($"a foot was {Probe.FootM * 100:0.0} cm off its pedal or peg (at most {RiderLimitM * 100:0} cm)"));
            float tyre = Mathf.Max(Bike.WorstTyreEvenM, Bike.WorstTyreEvenHoverM);
            // off a 16 cm kerb the wheel falls for 0.2 s and lands 3 to 4 cm into its tyre: recorded, judged only where there are none
            if (!kerbs && tyre > RiderLimitM) Fail(FormattableString.Invariant($"a tyre was {Bike.WorstTyreEvenM * 100:0.0} cm into even ground, {Bike.WorstTyreEvenHoverM * 100:0.0} cm over it (at most {RiderLimitM * 100:0} cm): {Bike.WorstTyreEvenAt}"));
            if (Probe.BadNumbers > 0) Fail($"{Probe.BadNumbers} frames with a NaN or infinite position");
            if (Probe.LimbPopM > PopLimitM) Fail(FormattableString.Invariant($"a limb popped {Probe.LimbPopM * 100:0.0} cm against the bike in a frame ({Probe.LimbPopAt}; at most {PopLimitM * 100:0} cm)"));
            if (Probe.BarRate > BikeProbe.BarRateLimit(Bike)) Fail(FormattableString.Invariant($"the bars turned at {Probe.BarRate:0.0} rad/s (at most {BikeProbe.BarRateLimit(Bike):0.0})"));
            if (Probe.CrashPopM > PopLimitM) Fail(FormattableString.Invariant($"the thrown rider popped {Probe.CrashPopM * 100:0.0} cm in a frame ({Probe.CrashPopAt}; at most {PopLimitM * 100:0} cm)"));
            if (Probe.PopM > PopLimitM) Fail(FormattableString.Invariant($"the rider popped {Probe.PopM * 100:0.0} cm in a frame ({Probe.PopAt}; at most {PopLimitM * 100:0} cm)"));
        }

        /// <summary>The deepest a bike box's corner is past a wall's face (m; negative = in front of it).</summary>
        public static float PastFace(PlayerBike bike, Vector3 point, Vector3 normal)
        {
            float worst = float.NegativeInfinity;
            foreach (var box in bike.Colliders)
            {
                if (!box.enabled) continue;
                Vector3 h = box.size * 0.5f;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 local = box.center + new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z);
                    worst = Mathf.Max(worst, -Vector3.Dot(box.transform.TransformPoint(local) - point, normal));
                }
            }
            return worst;
        }
    }
}
