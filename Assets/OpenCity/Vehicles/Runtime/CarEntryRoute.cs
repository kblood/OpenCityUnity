using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenCity.City;
using OpenCity.Look;
using OpenCity.Player;
using OpenCity.Smoke;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Smoke route car-entry (lane U5e): the player gets into and out of the slice cars (CarCatalog.Slice, or --cars) on U1's imported
    /// city with U2's look, with real Input System keyboard events only. The cars stand in the lane at the driving smoke's lap start (the
    /// browser reference's spot), 11 m apart; each in turn is the one under test. Per car:
    ///  - "driver": walk up with W, F at the driver door, the clip, drive off with W, F while moving (refused: "Stop the vehicle to
    ///    exit."), stop with S and Space, F, out at the driver door, walk away;
    ///  - "passenger": F at the passenger door (claims the driver seat), the driver door blocked by the second car and the
    ///    passenger's by the third: F is refused ("Both exits are blocked.") and the player stays seated; the third car taken
    ///    away, F goes out at the passenger door;
    ///  - "starts": F from ahead of the door, behind it, at it and out in the lane (car-local x 1.35/1.35/1.4/2.5, z 2.0/-1.7/0.6/1.8
    ///    m) on the driver's side, and from ahead and behind on the passenger's; in, and out again (a door far from the one these
    ///    are drawn round, the Tolvan's cab door, takes them moved with it: <see cref="StartAt"/>);
    ///  - "live": the driver entry and exit again at the machine's own frame rate, with nothing captured.
    /// All but the last run at a fixed 1/60 s of game time a frame. A side camera where the browser reference
    /// (tools/vehicles/browser-entry-frames.mjs) has its own records stills at the same clip times (cmp-CAR-enter-K.jpg) and 45
    /// frames over each clip and over the walk to the door (seq-CAR-TAKE-NN.jpg); the player's own camera is shot along the way.
    /// Fails (exit 10): an entry or exit that does not finish or uses the wrong door, a refusal that does not come, the body more
    /// than 2 cm into the car's outside (on the walk to the door too), the fingertips more than 1 cm from the handle or lever they
    /// hold, the take starting more than 5 degrees off the car, a foot sliding more than 5 cm on the walk to the door, a held hand more than 2 cm off its
    /// target, the hips more than 3 cm off the seat, a camera hand-over that jumps. The numbers go to results.json ("route") and
    /// car-entry.json.
    /// Options after "--": --cars ID,ID,... (default every CarCatalog.Slice car: mote_hatch, vireo_coupe, halden_suv, linden_saloon,
    /// skarv_gt, tolvan_box; the passenger pass needs at least three), --passes driver,passenger,starts,live, --no-seq (stills only),
    /// --night 0..1, --interactive (no script: walk with W/A/S/D and the mouse, F gets in and out, Esc ends).
    /// </summary>
    public static class CarEntryRoute
    {
        public const string Name = "car-entry";
        public const int FailCode = 10;
        public const float OverlapLimitM = CarOverlapProbe.LimitM, SlideLimitM = 0.05f, HandLimitM = 0.02f, SeatLimitM = 0.03f, HandBackLimitM = 0.05f;
        /// <summary>The four fingertips' skin from the handle's bar or the lever, their mean in the worst frame.</summary>
        public const float TipLimitM = 0.01f;
        /// <summary>The player faces the car this nearly when the take starts (degrees).</summary>
        public const float FacingLimitDeg = 5f;
        /// <summary>Where the "starts" pass presses F: car-local x out from the middle and z (m), facing (degrees from the car's
        /// heading, towards the car).</summary>
        public static readonly (string name, float x, float z, float yaw)[] Starts =
        {
            ("ahead", 1.35f, 2.0f, 180f), ("behind", 1.35f, -1.7f, 0f), ("beside", 1.4f, 0.6f, 90f), ("lane", 2.5f, 1.8f, 135f),
        };
        /// <summary>The front door <see cref="Starts"/> are drawn round: car-local |x| and z (m) of its entry point (the Mote's
        /// seats.json entry; the Vireo's, Halden's, Linden's and Skarv's lie within 0.6 m of it), how far off a door may lie and
        /// still take them as they are, and how far out from the car's outer width a moved start stands.</summary>
        public const float StartDoorX = 1.4f, StartDoorZ = 0.3f, StartDoorSlackM = 1f, StartClearM = 0.45f;

        /// <summary>
        /// Car-local x (out from the middle, on the door's side) and z (m) of <paramref name="start"/> for a car whose front door's
        /// entry point is <paramref name="door"/> (car-local, either side) and whose outer width is <paramref name="widthM"/>. A door
        /// within <see cref="StartDoorSlackM"/> of the one the starts are drawn round takes them as they are. Another takes them
        /// moved with it, at least <see cref="StartClearM"/> out from the outer width: the Tolvan's cab door (entry (1.55, 2.52),
        /// box 2.5 m wide, mirrors 3.1 m) would leave "behind" 4.2 m from the door (out of the 2.45 m reach) and stand "ahead" and
        /// "beside" inside the cab.
        /// </summary>
        public static Vector2 StartAt((string name, float x, float z, float yaw) start, Vector3 door, float widthM)
        {
            float dx = Mathf.Abs(door.x) - StartDoorX, dz = door.z - StartDoorZ;
            if (Mathf.Abs(dx) <= StartDoorSlackM && Mathf.Abs(dz) <= StartDoorSlackM) return new Vector2(start.x, start.z);
            return new Vector2(Mathf.Max(start.x + dx, widthM * 0.5f + StartClearM), start.z + dz);
        }
        /// <summary>The camera in a hand-over: at most this fast (a cut moves metres in one frame: hundreds of m/s).</summary>
        public const float CameraMpsLimit = 25f, CameraDegPerSLimit = 400f;
        public const int SequenceFrames = 45;
        const double StartX = 302.773, StartZ = 268.429; // CarLaps/downtown.json start, the browser reference's car
        static readonly float[] EnterTimes = { 0.45f, 1.1f, 1.55f, 1.9f, 2.15f, 2.4f, 2.75f, 3.05f, 4.15f };
        static readonly float[] ExitTimes = { 0.6f, 1f, 1.3f, 1.6f, 1.95f, 2.2f, 2.5f, 3f, 3.8f };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => new Run(ctx).Steps());

        /// <summary>How fast the main camera moves in a hand-over, read after every rig and blend wrote it.</summary>
        [DefaultExecutionOrder(1200)]
        public sealed class CameraWatch : MonoBehaviour
        {
            public CameraBlend blend;
            public float MaxMps, MaxDegPerS, MaxStepM, MaxStepDeg;
            Vector3 position;
            Quaternion rotation;
            bool has, was;

            public void ResetMax() { MaxMps = MaxDegPerS = MaxStepM = MaxStepDeg = 0f; has = false; }
            public void Skip() => has = false;

            void LateUpdate()
            {
                float dt = Time.deltaTime;
                bool now = blend != null && blend.Active;
                // the frames a hand-over eases, and the one after it ends (a blend that ends off its rig's pose would jump there)
                if (has && (now || was) && dt > 0f)
                {
                    float m = Vector3.Distance(position, transform.position), deg = Quaternion.Angle(rotation, transform.rotation);
                    MaxStepM = Mathf.Max(MaxStepM, m);
                    MaxStepDeg = Mathf.Max(MaxStepDeg, deg);
                    MaxMps = Mathf.Max(MaxMps, m / dt);
                    MaxDegPerS = Mathf.Max(MaxDegPerS, deg / dt);
                }
                position = transform.position;
                rotation = transform.rotation;
                has = true;
                was = now;
            }
        }

        sealed class Run
        {
            readonly SmokeRouteContext ctx;
            readonly CultureInfo inv = CultureInfo.InvariantCulture;
            FloatingOrigin origin;
            CityStreamer streamer;
            CityLook look;
            Camera cam;
            PlayerMotor motor;
            FootIK feet;
            PlayerCamera follow;
            CarEntry entry;
            CameraWatch watch;
            Keyboard keyboard;
            readonly List<PlayerCar> cars = new List<PlayerCar>();
            readonly List<string> records = new List<string>();
            readonly List<string> problems = new List<string>();
            Camera side;
            RenderTexture still, small;
            Texture2D stillTex, smallTex;
            bool sequences;
            int shifts;
            float night;

            public Run(SmokeRouteContext ctx) => this.ctx = ctx;

            void Fail(string problem)
            {
                problems.Add(problem);
                Debug.LogWarning("[car-entry] FAIL " + problem);
                ctx.Fail(FailCode, problem);
            }

            void Check(bool ok, string problem) { if (!ok) Fail(problem); }

            static Quaternion UnityYaw(double jsYaw) => Quaternion.Euler(0f, (float)(-jsYaw * Mathf.Rad2Deg), 0f);

            Vector3 Ground(double jsX, double jsZ)
            {
                Vector3 p = origin.ToEngine(-jsX, 0, jsZ);
                return Floor(p, p.y);
            }

            static Vector3 Floor(Vector3 p, float fallback)
            {
                p.y = Physics.Raycast(new Vector3(p.x, fallback + 30f, p.z), Vector3.down, out RaycastHit hit, 80f,
                    Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore) ? hit.point.y : fallback;
                return p;
            }

            public IEnumerator Steps()
            {
                bool interactive = ctx.Flag("interactive");
                sequences = !ctx.Flag("no-seq");
                night = float.TryParse(ctx.Option("night"), NumberStyles.Float, inv, out float n) ? n : 0f;
                var ids = (ctx.Option("cars") ?? string.Join(",", CarCatalog.Slice)).Split(',');
                var passes = (ctx.Option("passes") ?? "driver,passenger,starts,live").Split(',');

                var city = new CitySetup();
                yield return city.Load(night);
                if (!city.Ok) { ctx.Fail(city.Code, city.Problem); yield break; }
                streamer = city.Streamer;
                origin = city.Origin;
                look = city.Look;
                cam = city.Cam;

                if (!interactive)
                {
                    Application.runInBackground = true;
                    InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                    keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
                    Keys();
                }

                // ---- the player and the cars ----
                try
                {
                    foreach (var id in ids)
                    {
                        var car = PlayerCar.Spawn(id.Trim(), Ground(StartX, StartZ - 11.0 * cars.Count) + Vector3.up * 0.1f, UnityYaw(0));
                        car.AcceptInput = false;
                        car.Parked = true;
                        car.Running = false;
                        car.Lights = false;
                        CarEntry.Register(car);
                        cars.Add(car);
                    }
                }
                catch (Exception e) { ctx.Fail(9, e.Message); yield break; }
                if (!PlayerSpawn.At(Ground(StartX - 4, StartZ - 4), 0f, out motor, out feet, out string problem)) { ctx.Fail(9, problem); yield break; }
                origin.focus = motor.transform;
                streamer.focus = motor.transform;
                follow = PlayerSpawn.Follow(cam, motor);
                entry = motor.gameObject.AddComponent<CarEntry>();
                entry.follow = follow;
                entry.origin = origin;
                entry.measureOverlap = !interactive;
                origin.Shifted += OnShifted;
                yield return Wait(1.5f);
                if (interactive) { yield return Interactive(); yield break; }
                watch = cam.gameObject.AddComponent<CameraWatch>();
                watch.blend = entry.blend;
                entry.PhaseChanged += p => Debug.Log($"[car-entry] {Time.time:0.00} {(entry.Car != null ? entry.Car.Data.Id : "-")} {p}");
                BuildSideCamera();

                foreach (var car in cars.ToList())
                {
                    if (passes.Contains("driver")) yield return DriverPass(car, false);
                    if (passes.Contains("passenger")) yield return PassengerPass(car);
                    if (passes.Contains("starts")) yield return StartsPass(car);
                    if (passes.Contains("live")) yield return DriverPass(car, true);
                }
                Time.captureDeltaTime = 0f;
                string json = Json(ids);
                ctx.Json = json;
                try { File.WriteAllText(Path.Combine(ctx.OutDir, "car-entry.json"), json + "\n"); } catch (Exception e) { Debug.LogWarning($"car-entry: {e.Message}"); }
                ctx.Note("cars", string.Join(",", ids));
                ctx.Note("problems", problems.Count.ToString(inv));
            }

            void OnShifted(Vector3 delta)
            {
                shifts++;
                if (watch != null) watch.Skip();
            }

            // ---------------------------------------------------------------- passes

            /// <summary>The tested car at the reference spot, the others parked behind it in the lane.</summary>
            IEnumerator Line(PlayerCar car)
            {
                car.Place(Ground(StartX, StartZ) + Vector3.up * 0.1f, UnityYaw(0));
                int k = 0;
                foreach (var other in cars)
                    if (other != car) other.Place(Ground(StartX, StartZ - 11.0 * ++k) + Vector3.up * 0.1f, UnityYaw(0));
                yield return Wait(1.2f);
            }

            IEnumerator DriverPass(PlayerCar car, bool live)
            {
                string pass = live ? "live" : "driver", tag = VehicleClips.Short(car.Data.Id);
                Time.captureDeltaTime = live ? 0f : 1f / 60f;
                yield return Line(car);
                int stances = feet.ContactDrift.Stances.Count;
                watch.ResetMax();
                yield return GetIn(car, CarEntry.Driver, tag, pass, !live, "enter");
                if (entry.State != CarEntry.Phase.Seated) { Fail($"{tag} {pass}: not seated after the driver door"); yield return Recover(); yield break; }
                Check(entry.Log.EnterSeat == CarEntry.Driver, $"{tag} {pass}: got in at {entry.Log.EnterSeat}, not the driver door");
                if (!live) yield return Shot($"{tag}-seated");

                // ---- drive ----
                Vector3 from = car.Model.position;
                Keys(Key.W);
                // under the dive speed (15 km/h, lane car-dive): F there still says to stop, faster it dives out
                for (float until = Time.time + 1.6f; Time.time < until && car.Rig.SignedSpeed < 3.2; ) yield return null;
                float speed = (float)car.Rig.SignedSpeed;
                yield return TapF();
                Check(entry.State == CarEntry.Phase.Seated && entry.Message == CarEntry.StopMessage, FormattableString.Invariant($"{tag} {pass}: F at {speed:0.0} m/s did not say '{CarEntry.StopMessage}' ({entry.State}, {entry.Message})"));
                if (!live) yield return Shot($"{tag}-driving");
                yield return Stop(car);
                float driven = Vector3.Distance(from, car.Model.position);
                Check(driven > 1f, FormattableString.Invariant($"{tag} {pass}: W drove the car {driven:0.0} m"));

                yield return GetOut(car, CarEntry.Driver, tag, pass, !live, "exit");
                yield return WalkOff(tag, pass);
                Record(car, pass, stances, driven, speed);
            }

            /// <summary>F from the places a player really stands: the walk round the mirror and along the side, the turn, in and out.</summary>
            IEnumerator StartsPass(PlayerCar car)
            {
                string tag = VehicleClips.Short(car.Data.Id);
                Time.captureDeltaTime = 1f / 60f;
                foreach (var seat in new[] { CarEntry.Driver, CarEntry.Passenger })
                    for (int i = 0; i < (seat == CarEntry.Driver ? Starts.Length : 2); i++)
                    {
                        var start = Starts[i];
                        string pass = (seat == CarEntry.Driver ? "from-" : "p-from-") + start.name;
                        yield return Line(car);
                        int stances = feet.ContactDrift.Stances.Count;
                        watch.ResetMax();
                        float out_ = seat == CarEntry.Driver ? 1f : -1f;
                        Vector2 local = StartAt(start, CarFrame.Point(CarEntryData.Car(car.Data.Id).Seat(seat).entry), car.Data.DimensionsM.x);
                        Vector3 at = Floor(car.Model.TransformPoint(new Vector3(out_ * local.x, 0f, local.y)), car.Model.position.y);
                        motor.Teleport(at + Vector3.up * 0.02f, car.Model.eulerAngles.y - out_ * start.yaw);
                        feet.ResetFeet();
                        follow.Snap();
                        watch.Skip();
                        yield return Wait(0.5f);
                        if (string.IsNullOrEmpty(entry.Prompt)) { Fail($"{tag} {pass}: no '{CarEntry.EnterPrompt}'"); continue; }
                        bool picture = i == 0;
                        PlaceSide(car, out_);
                        if (picture) yield return Shot($"{tag}-{pass}-0-prompt");
                        yield return TapF();
                        float end = Time.time + 20f;
                        int frame = 0;
                        while (entry.State != CarEntry.Phase.Seated && entry.State != CarEntry.Phase.OnFoot && Time.time < end)
                        {
                            // the walk, the turn and the reach for the handle, through the player's own camera
                            if (picture && frame % 30 == 15 && frame < 240) yield return Shot($"{tag}-{pass}-{1 + frame / 30}");
                            frame++;
                            yield return null;
                        }
                        if (entry.State != CarEntry.Phase.Seated) { Fail($"{tag} {pass}: not seated"); yield return Recover(); continue; }
                        Check(entry.Log.EnterSeat == seat, $"{tag} {pass}: got in at {entry.Log.EnterSeat}");
                        yield return Wait(0.9f);
                        yield return GetOut(car, CarEntry.Driver, tag, pass, false, "exit");
                        yield return WalkOff(tag, pass);
                        Record(car, pass, stances, 0f, 0f);
                    }
            }

            IEnumerator PassengerPass(PlayerCar car)
            {
                const string pass = "passenger";
                string tag = VehicleClips.Short(car.Data.Id);
                Time.captureDeltaTime = 1f / 60f;
                yield return Line(car);
                int stances = feet.ContactDrift.Stances.Count;
                watch.ResetMax();
                yield return GetIn(car, CarEntry.Passenger, tag, pass, true, "enter-p");
                if (entry.State != CarEntry.Phase.Seated) { Fail($"{tag} {pass}: not seated after the passenger door"); yield return Recover(); yield break; }
                Check(entry.Log.EnterSeat == CarEntry.Passenger && entry.Log.ClaimSeat == CarEntry.Driver, $"{tag} {pass}: got in at {entry.Log.EnterSeat}, claimed {entry.Log.ClaimSeat}");

                // ---- both doors blocked, then the driver's only ----
                var others = cars.Where(c => c != car).ToList();
                if (others.Count >= 2)
                {
                    Beside(car, others[0], +1f); // Unity +X: the driver side
                    Beside(car, others[1], -1f);
                    yield return Wait(1f);
                    yield return TapF();
                    yield return Wait(0.3f);
                    Check(entry.State == CarEntry.Phase.Seated && entry.Message == CarEntry.BlockedMessage, $"{tag} {pass}: both doors blocked, F gave {entry.State} '{entry.Message}'");
                    yield return Shot($"{tag}-both-blocked");
                    others[1].Place(Ground(StartX, StartZ - 22) + Vector3.up * 0.1f, UnityYaw(0));
                    yield return Wait(1f);
                }
                else
                {
                    Fail($"{tag} {pass}: the blocked-door checks need three cars");
                }
                yield return GetOut(car, others.Count >= 2 ? CarEntry.Passenger : CarEntry.Driver, tag, pass, true, "exit-p");
                yield return WalkOff(tag, pass);
                Record(car, pass, stances, 0f, 0f);
            }

            /// <summary><paramref name="other"/> parked against <paramref name="car"/>'s side (Unity +1: the driver's), 0.4 m off.</summary>
            void Beside(PlayerCar car, PlayerCar other, float sign)
            {
                float gap = (car.Data.DimensionsM.x + other.Data.DimensionsM.x) * 0.5f + 0.4f;
                Vector3 at = car.Model.TransformPoint(new Vector3(sign * gap, 0f, 0f));
                other.Place(Floor(at, car.Model.position.y) + Vector3.up * 0.1f, Quaternion.Euler(0f, car.Model.eulerAngles.y, 0f));
            }

            /// <summary>Walks up with W until the prompt shows, taps F, and records the walk and the clip until seated.</summary>
            IEnumerator GetIn(PlayerCar car, string seatId, string tag, string pass, bool capture, string label)
            {
                var seat = CarEntryData.Car(car.Data.Id).Seat(seatId);
                float out_ = seatId == CarEntry.Driver ? 1f : -1f;
                Vector3 door = CarFrame.Point(seat.entry);
                Vector3 local = new Vector3(out_ * (car.Data.DimensionsM.x * 0.5f + 1.9f), 0f, door.z - 3f);
                Vector3 at = Floor(car.Model.TransformPoint(local), car.Model.position.y);
                Vector3 way = car.Model.TransformPoint(door) - at;
                float yaw = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
                motor.Teleport(at + Vector3.up * 0.02f, yaw);
                feet.ResetFeet();
                motor.cameraYaw = yaw;
                follow.Snap();
                watch.Skip();
                yield return Wait(0.5f);
                Keys(Key.W);
                float end = Time.time + 5f;
                while (string.IsNullOrEmpty(entry.Prompt) && Time.time < end) yield return null;
                Keys();
                if (string.IsNullOrEmpty(entry.Prompt)) { Fail($"{tag} {pass}: no '{CarEntry.EnterPrompt}' at the {seatId} door"); yield break; }
                yield return Wait(0.35f); // stands still before the press
                if (capture) yield return Shot($"{tag}-{label}-prompt");
                PlaceSide(car, out_);
                yield return TapF();
                Check(entry.State != CarEntry.Phase.OnFoot, $"{tag} {pass}: F did nothing at the {seatId} door ({entry.Message})");
                end = Time.time + 20f;
                float walkFrom = Time.time;
                int walkFrames = 0;
                while (entry.State == CarEntry.Phase.Approach && Time.time < end)
                {
                    if (capture && sequences && walkFrames < SequenceFrames && Time.time - walkFrom >= walkFrames / 15f)
                    {
                        yield return new WaitForEndOfFrame();
                        Grab(small, smallTex, $"seq-{tag}-{label}-walk-{walkFrames++:00}.jpg");
                    }
                    yield return null;
                }
                if (capture) yield return Clip(tag, label, "enter", EnterTimes, new[] { 1.1f, 2.4f, 3.05f });
                while (entry.State != CarEntry.Phase.Seated && entry.State != CarEntry.Phase.OnFoot && Time.time < end) yield return null;
                yield return Wait(0.9f); // the idle blend and the camera hand-over run out
            }

            IEnumerator GetOut(PlayerCar car, string seatId, string tag, string pass, bool capture, string label)
            {
                PlaceSide(car, seatId == CarEntry.Driver ? 1f : -1f);
                yield return TapF();
                if (entry.State != CarEntry.Phase.Exiting) { Fail($"{tag} {pass}: F did not start the exit ({entry.State}, {entry.Message})"); yield return Recover(); yield break; }
                Check(entry.Log.ExitSeat == seatId, $"{tag} {pass}: exit at {entry.Log.ExitSeat}, not {seatId}");
                float end = Time.time + 12f;
                if (capture) yield return Clip(tag, label, "exit", ExitTimes, new[] { 1.3f, 2.5f, 3.8f });
                while (entry.State == CarEntry.Phase.Exiting && Time.time < end) yield return null;
                Check(entry.State == CarEntry.Phase.OnFoot, $"{tag} {pass}: the exit did not finish");
                yield return Wait(1f);
                if (capture) yield return Shot($"{tag}-{label}-out");
            }

            IEnumerator Recover()
            {
                if (entry.State != CarEntry.Phase.OnFoot) entry.Cancel();
                Keys();
                yield return Wait(0.5f);
            }

            /// <summary>After the exit the player walks on with W as before.</summary>
            IEnumerator WalkOff(string tag, string pass)
            {
                Vector3 from = motor.transform.position;
                Keys(Key.W);
                yield return Wait(1f);
                Keys();
                float moved = Vector3.Distance(from, motor.transform.position);
                Check(moved > 0.5f && motor.enabled && motor.readDevices, FormattableString.Invariant($"{tag} {pass}: after the exit W moved the player {moved:0.00} m"));
                yield return Wait(0.5f);
            }

            /// <summary>
            /// Records the running take: 45 side frames spread over it, stills at the browser's clip times, the main camera at
            /// <paramref name="shots"/> (clip seconds).
            /// </summary>
            IEnumerator Clip(string tag, string label, string kind, float[] times, float[] shots)
            {
                float duration = -1f;
                int seq = 0, key = 0, shot = 0, hold = 0;
                while (entry.ClipKind == kind)
                {
                    if (duration < 0f) duration = VehicleClips.Get(entry.ClipTake)?.duration ?? 5f;
                    yield return new WaitForEndOfFrame();
                    if (entry.ClipKind != kind) break;
                    float t = entry.ClipT;
                    if (key < times.Length && t >= times[key]) Grab(still, stillTex, $"cmp-{tag}-{label}-{++key}.jpg");
                    if (sequences && seq < SequenceFrames && t >= duration * seq / SequenceFrames) Grab(small, smallTex, $"seq-{tag}-{label}-{seq++:00}.jpg");
                    var holds = VehicleClips.Get(entry.ClipTake)?.holds;
                    if (holds != null && hold < holds.Length && t >= (holds[hold].from + holds[hold].to) * 0.5f) CloseUp(tag, label, holds[hold++]);
                    if (shot < shots.Length && t >= shots[shot]) ctx.Shot($"{tag}-{label}-{++shot}");
                    yield return null;
                }
            }

            // ---------------------------------------------------------------- input

            void Keys(params Key[] keys)
            {
                if (keyboard != null) InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            }

            IEnumerator TapF(params Key[] held)
            {
                Keys(held.Append(Key.F).ToArray());
                for (int i = 0; i < 3; i++) yield return null;
                Keys(held);
                yield return null;
                yield return null;
            }

            IEnumerator Stop(PlayerCar car)
            {
                Keys(Key.S, Key.Space);
                float end = Time.time + 5f;
                while (Time.time < end && car.Rig.Body.linearVelocity.magnitude >= 0.43f) yield return null;
                Keys();
                yield return Wait(0.5f);
            }

            static IEnumerator Wait(float seconds)
            {
                float end = Time.time + seconds;
                while (Time.time < end) yield return null;
            }

            static IEnumerator Interactive()
            {
                Debug.Log("car-entry: interactive. Walk with W/A/S/D and the mouse, F gets in and out, Esc ends.");
                while (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) yield return null;
            }

            // ---------------------------------------------------------------- pictures

            IEnumerator Shot(string name)
            {
                yield return new WaitForEndOfFrame();
                ctx.Shot(name);
                yield return null;
            }

            void BuildSideCamera()
            {
                side = new GameObject("EntrySideCamera").AddComponent<Camera>();
                side.enabled = false;
                side.fieldOfView = 42f;
                side.nearClipPlane = 0.05f;
                side.farClipPlane = 400f;
                side.clearFlags = cam.clearFlags;
                side.backgroundColor = cam.backgroundColor;
                var main = cam.GetComponent<UniversalAdditionalCameraData>();
                if (main != null)
                {
                    var data = side.GetUniversalAdditionalCameraData();
                    data.renderPostProcessing = main.renderPostProcessing;
                    data.antialiasing = main.antialiasing;
                    data.renderShadows = true;
                    data.volumeLayerMask = main.volumeLayerMask;
                }
                // a close-up of an outstretched hand sees nothing of the bounds the skin has at rest, and it was culled
                foreach (var skin in motor.GetComponentsInChildren<SkinnedMeshRenderer>()) skin.updateWhenOffscreen = true;
                still = new RenderTexture(960, 1200, 24, RenderTextureFormat.ARGB32) { name = "EntryStill" };
                small = new RenderTexture(480, 600, 24, RenderTextureFormat.ARGB32) { name = "EntrySequence" };
                stillTex = new Texture2D(960, 1200, TextureFormat.RGB24, false);
                smallTex = new Texture2D(480, 600, TextureFormat.RGB24, false);
            }

            /// <summary>The browser reference's camera (browser-entry-frames.mjs), in the car's frame, on the door's side.</summary>
            void PlaceSide(PlayerCar car, float out_)
            {
                Vector3 eye = car.Model.TransformPoint(new Vector3(out_ * (car.Data.DimensionsM.x * 0.5f + 3.6f), 1f, 1.2f));
                Vector3 at = car.Model.TransformPoint(new Vector3(out_ * 0.75f, 0.85f, -0.1f));
                side.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, Vector3.up));
            }

            /// <summary>The hand on what it holds, from half a metre (hand-CAR-TAKE-WHAT.jpg): from outside, on the lever from the cabin.</summary>
            void CloseUp(string tag, string label, VehicleClipHold hold)
            {
                var hand = motor.GetComponentInChildren<Animator>().GetBoneTransform(hold.hand == "L" ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                if (hand == null || entry.Car == null) return;
                Transform model = entry.Car.Model, rig = side.transform;
                Vector3 at = model.InverseTransformPoint(hand.position), position = rig.position;
                Quaternion rotation = rig.rotation;
                float out_ = Mathf.Sign(at.x) * (hold.what == CarEntry.HandInner ? -1f : 1f);
                Vector3 eye = model.TransformPoint(at + new Vector3(out_ * 0.42f, 0.22f, 0.34f));
                rig.SetPositionAndRotation(eye, Quaternion.LookRotation(hand.position - eye, Vector3.up));
                // inside, the seat and the wheel stand before the hand: cut them away
                float near = side.nearClipPlane;
                if (hold.what == CarEntry.HandInner) side.nearClipPlane = 0.68f * Vector3.Distance(eye, hand.position);
                Grab(small, smallTex, $"hand-{tag}-{label}-{hold.what}.jpg");
                side.nearClipPlane = near;
                rig.SetPositionAndRotation(position, rotation);
            }

            void Grab(RenderTexture rt, Texture2D tex, string file)
            {
                side.targetTexture = rt;
                var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = rt };
                if (UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(side, request)) UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(side, request);
                else side.Render();
                var active = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                tex.Apply(false);
                RenderTexture.active = active;
                File.WriteAllBytes(Path.Combine(ctx.OutDir, file), tex.EncodeToJPG(88));
            }

            // ---------------------------------------------------------------- record and checks

            void Record(PlayerCar car, string pass, int stancesFrom, float driven, float speed)
            {
                string id = car.Data.Id, where = VehicleClips.Short(id) + " " + pass;
                var log = entry.Log;
                var walk = feet.ContactDrift.Stances.Skip(stancesFrom).Where(s => s.Segment == CarEntry.ApproachSegment).ToList();
                float slide = walk.Count == 0 ? -1f : walk.Max(s => s.FinalM), raw = walk.Count == 0 ? -1f : walk.Max(s => s.RawM);
                if (slide > SlideLimitM) Fail(FormattableString.Invariant($"{where}: a foot slid {slide * 100:0.0} cm on the walk to the door (at most {SlideLimitM * 100:0} cm)"));
                if (log.ApproachTimedOut) Fail($"{where}: the walk to the door timed out");
                if (Mathf.Abs(log.ApproachEndYawErrDeg) > FacingLimitDeg) Fail(FormattableString.Invariant($"{where}: the take starts {log.ApproachEndYawErrDeg:0} degrees off the car (at most {FacingLimitDeg:0})"));
                if (log.Walk.Frames == 0) Fail($"{where}: the overlap was not measured on the walk");
                if (log.Walk.MaxM > OverlapLimitM)
                    Fail(FormattableString.Invariant($"{where}: the {log.Walk.Bone} goes {log.Walk.MaxM * 100:0.0} cm into {log.Walk.Part} {log.Walk.T:0.00} s into the walk (at most {OverlapLimitM * 100:0} cm)"));
                if (!log.Hands.Any(h => h.Contact == CarEntry.HandHandle && h.TipFrames > 0)) Fail($"{where}: the fingers on the door handle were not measured");
                foreach (var h in log.Hands)
                    if (h.MaxTipM > TipLimitM) Fail(FormattableString.Invariant($"{where}: {h.Clip} {h.Hand} fingertips {h.MaxTipM * 100:0.0} cm off the {h.Contact} at {h.MaxTipT:0.00} s (at most {TipLimitM * 100:0} cm)"));
                foreach (var clip in new[] { log.Enter, log.Exit })
                {
                    if (clip == null) { Fail($"{where}: a take was not logged"); continue; }
                    if (!clip.Done) Fail($"{where}: {clip.Take} did not finish");
                    if (clip.Overlap.Frames == 0) Fail($"{where}: {clip.Take}: the overlap was not measured");
                    if (clip.Overlap.MaxM > OverlapLimitM)
                        Fail(FormattableString.Invariant($"{where}: {clip.Take}: the {clip.Overlap.Bone} goes {clip.Overlap.MaxM * 100:0.0} cm into {clip.Overlap.Part} at {clip.Overlap.T:0.00} s (at most {OverlapLimitM * 100:0} cm)"));
                }
                if (log.Enter != null && (log.Enter.SeatErrM < 0f || log.Enter.SeatErrM > SeatLimitM))
                    Fail(FormattableString.Invariant($"{where}: seated {log.Enter.SeatErrM * 100:0.0} cm off the seat (at most {SeatLimitM * 100:0} cm)"));
                if (log.Exit != null && log.Exit.Done && log.Exit.HandBackErrM > HandBackLimitM)
                    Fail(FormattableString.Invariant($"{where}: {log.Exit.Take} ends {log.Exit.HandBackErrM * 100:0.0} cm from where the player is stood (at most {HandBackLimitM * 100:0} cm)"));
                if (log.Hands.Count == 0) Fail($"{where}: no hand contact was measured");
                foreach (var h in log.Hands)
                    if (h.MaxErrM > HandLimitM) Fail(FormattableString.Invariant($"{where}: {h.Clip} {h.Hand} hand {h.MaxErrM * 100:0.0} cm off the {h.Contact} at {h.MaxErrT:0.00} s (at most {HandLimitM * 100:0} cm)"));
                if (watch.MaxMps > CameraMpsLimit || watch.MaxDegPerS > CameraDegPerSLimit)
                    Fail(FormattableString.Invariant($"{where}: the camera jumps in a hand-over ({watch.MaxMps:0.0} m/s, {watch.MaxDegPerS:0} deg/s; at most {CameraMpsLimit:0} and {CameraDegPerSLimit:0})"));

                var sb = new StringBuilder();
                sb.AppendFormat(inv, "{{\"car\":\"{0}\",\"pass\":\"{1}\",\"enterSeat\":\"{2}\",\"claimSeat\":\"{3}\",\"enterDoor\":\"{4}\",\"exitSeat\":\"{5}\",\"exitDoor\":\"{6}\"", id, pass, log.EnterSeat, log.ClaimSeat, log.EnterDoor, log.ExitSeat, log.ExitDoor);
                sb.AppendFormat(inv, ",\"approach\":{{\"seconds\":{0:0.000},\"endErrM\":{1:0.0000},\"endYawErrDeg\":{2:0.00},\"timedOut\":{3},\"skipped\":{4},\"stances\":{5},\"footSlideMaxM\":{6:0.0000},\"animationOnlySlideM\":{7:0.0000},\"limitM\":{8}",
                    log.ApproachSeconds, log.ApproachEndErrM, log.ApproachEndYawErrDeg, B(log.ApproachTimedOut), B(log.ApproachSkipped), walk.Count, slide, raw, SlideLimitM);
                sb.AppendFormat(inv, ",\"turnDeg\":{0:0.0},\"turnS\":{1:0.00},\"overlap\":{{\"maxM\":{2:0.0000},\"bone\":\"{3}\",\"part\":\"{4}\",\"atS\":{5:0.00},\"frames\":{6},\"limitM\":{7}}}}}",
                    log.ApproachTurnDeg, log.ApproachTurnSeconds, log.Walk.MaxM, log.Walk.Bone, log.Walk.Part, log.Walk.T, log.Walk.Frames, OverlapLimitM);
                ClipJson(sb, "enter", log.Enter);
                ClipJson(sb, "exit", log.Exit);
                sb.AppendFormat(inv, ",\"hands\":{{\"limitM\":{0},\"worstM\":{1:0.0000},\"ikMeanMs\":{2:0.0000},\"ikMaxMs\":{3:0.0000},\"ikFrames\":{4},\"holds\":[{5}]}}", HandLimitM, log.HandMaxErrM,
                    log.HandIkFrames > 0 ? log.HandIkMs / log.HandIkFrames : 0, log.HandIkMaxMs, log.HandIkFrames, string.Join(",", log.Hands.Select(h => string.Format(inv,
                        "{{\"clip\":\"{0}\",\"hand\":\"{1}\",\"holds\":\"{2}\",\"frames\":{3},\"wristMeanM\":{4:0.0000},\"wristMaxM\":{5:0.0000},\"atS\":{6:0.00},\"outOfReach\":{7},\"palmMaxM\":{8:0.000},\"tipFrames\":{9},\"tipMeanM\":{10:0.0000},\"tipMaxM\":{11:0.0000},\"tipMaxAtS\":{12:0.00},\"nearestTipMaxM\":{13:0.0000}}}",
                        h.Clip, h.Hand, h.Contact, h.Frames, h.SumErrM / Mathf.Max(1, h.Frames), h.MaxErrM, h.MaxErrT, h.OutOfReach, h.MaxPalmM,
                        h.TipFrames, h.TipFrames > 0 ? h.SumTipM / h.TipFrames : -1f, h.MaxTipM, h.MaxTipT, h.MaxNearestM))));
                sb.AppendFormat(inv, ",\"camera\":{{\"enterBlendS\":{0:0.00},\"exitBlendS\":{1:0.00},\"handBackBlendS\":{2:0.00},\"maxStepM\":{3:0.000},\"maxStepDeg\":{4:0.00},\"maxMps\":{5:0.00},\"maxDegPerS\":{6:0.0}}}",
                    log.EnterBlendS, log.ExitBlendS, log.HandBackBlendS, watch.MaxStepM, watch.MaxStepDeg, watch.MaxMps, watch.MaxDegPerS);
                sb.AppendFormat(inv, ",\"drivenM\":{0:0.0},\"speedAtRefusedExitMps\":{1:0.0},\"messages\":[{2}],\"probeFit\":\"{3}\"}}", driven, speed,
                    string.Join(",", log.Messages.Select(m => "\"" + m + "\"")), log.ProbeFit);
                records.Add(sb.ToString());
            }

            static string B(bool b) => b ? "true" : "false";

            void ClipJson(StringBuilder sb, string name, CarEntryLog.ClipLog c)
            {
                if (c == null) { sb.Append(",\"" + name + "\":null"); return; }
                sb.AppendFormat(inv, ",\"{0}\":{{\"take\":\"{1}\",\"done\":{2},\"seconds\":{3:0.000},\"doorMaxDeg\":{4:0.0},\"startErrM\":{5:0.000},\"startErrYawDeg\":{6:0.0}",
                    name, c.Take, B(c.Done), c.RealSeconds, c.DoorMaxDeg, new Vector2(c.StartErr.x, c.StartErr.z).magnitude, c.StartErrYawDeg);
                if (name == "enter") sb.AppendFormat(inv, ",\"seatErrM\":{0:0.0000}", c.SeatErrM); else sb.AppendFormat(inv, ",\"handBackErrM\":{0:0.0000}", c.HandBackErrM);
                sb.AppendFormat(inv, ",\"overlap\":{{\"maxM\":{0:0.0000},\"bone\":\"{1}\",\"part\":\"{2}\",\"atS\":{3:0.00},\"frames\":{4},\"limitM\":{5}}},\"events\":[{6}]}}",
                    c.Overlap.MaxM, c.Overlap.Bone, c.Overlap.Part, c.Overlap.T, c.Overlap.Frames, OverlapLimitM,
                    string.Join(",", c.Events.Select(e => string.Format(inv, "{{\"name\":\"{0}\",\"t\":{1:0.00},\"realS\":{2:0.00}}}", e.Name, e.T, e.Real))));
            }

            string Json(string[] ids) => string.Format(inv,
                "{{\"tier\":\"{0}\",\"cars\":[{1}],\"input\":\"InputSystem.QueueStateEvent\",\"look\":{2},\"night\":{3:0.00},\"originShifts\":{4},\"pose\":\"VehiclePose\",\"handIk\":\"LimbIK\",\"records\":[{5}],\"problems\":[{6}]}}",
                QualityTiers.Current, string.Join(",", ids.Select(i => "\"" + i + "\"")), B(look != null && look.Ready), night, shifts, string.Join(",", records),
                string.Join(",", problems.Select(p => "\"" + p.Replace("\\", "/").Replace("\"", "'") + "\"")));
        }
    }
}
