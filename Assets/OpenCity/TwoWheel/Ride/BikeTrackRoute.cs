using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenCity.City;
using OpenCity.Player;
using OpenCity.Smoke;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// Smoke route bike-track: each bike with the production rider on a flat 4 km proving ground under a real FloatingOrigin, driven by
    /// Input System device events (throttle trigger, stick, brake key):
    ///  1. flat out until the speed holds (top speed), then the brakes to a stop;
    ///  2. steady circles left and right at a held stick: the speed held by the trigger for over a turn and a half; a circle fitted to
    ///     the body's positions gives the radius and the speed the path length over the time, and the mean lean is compared with
    ///     atan(v^2 / (g r));
    ///  3. a wall at speed: crash, the rider thrown, up again and back on.
    /// Checks (exit 10): top speed 26..28 km/h (bicycle) and 165..185 km/h (motorcycle); lean error at most 5 % in every circle; hands and
    /// feet within 2 cm, no NaN, no pop; nothing more than 2 cm past the wall's face; the rider recovers and mounts again.
    /// Options: --bikes ID,ID; --no-crash; --wall-mps V (default the bike's top speed). Numbers: results.json "route", OUT/bike-track.json.
    /// </summary>
    public static class BikeTrackRoute
    {
        public const string Name = "bike-track";
        public const float LeanErrorLimit = 0.05f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => new Track(ctx).Run());

        public struct Circle
        {
            public float RadiusM, SpeedMps, LeanRad, ExpectedRad, TurnRad, FitErrorM;
            public float Error => Mathf.Abs(LeanRad - ExpectedRad) / Mathf.Max(1e-4f, ExpectedRad);

            /// <summary>
            /// The circle through the bike's path: samples of position, time and |lean| taken at physics-frame intervals. Least squares
            /// (Kasa) for the centre; speed = polyline length over time (the chord shortfall at 60 Hz is under 0.01 %).
            /// </summary>
            public static Circle Fit(IReadOnlyList<(Vector2 p, double t, float lean)> samples)
            {
                var c = new Circle();
                int n = samples.Count;
                if (n < 10) return c;
                double mx = samples.Average(s => (double)s.p.x), my = samples.Average(s => (double)s.p.y);
                double suu = 0, svv = 0, suv = 0, suuu = 0, svvv = 0, suvv = 0, svuu = 0, length = 0, lean = 0, turn = 0;
                for (int i = 0; i < n; i++)
                {
                    double u = samples[i].p.x - mx, v = samples[i].p.y - my;
                    suu += u * u; svv += v * v; suv += u * v;
                    suuu += u * u * u; svvv += v * v * v; suvv += u * v * v; svuu += v * u * u;
                    lean += Math.Abs(samples[i].lean);
                    if (i > 0) length += (samples[i].p - samples[i - 1].p).magnitude;
                }
                double det = suu * svv - suv * suv;
                if (Math.Abs(det) < 1e-9) return c;
                double a = 0.5 * (suuu + suvv), b = 0.5 * (svvv + svuu);
                double cu = (a * svv - b * suv) / det, cv = (b * suu - a * suv) / det;
                double r = Math.Sqrt(cu * cu + cv * cv + (suu + svv) / n), worst = 0;
                var centre = new Vector2((float)(mx + cu), (float)(my + cv));
                for (int i = 0; i < n; i++)
                {
                    worst = Math.Max(worst, Math.Abs((samples[i].p - centre).magnitude - r));
                    if (i > 0) turn += Vector2.SignedAngle(samples[i - 1].p - centre, samples[i].p - centre) * Mathf.Deg2Rad;
                }
                double seconds = samples[n - 1].t - samples[0].t;
                c.RadiusM = (float)r;
                c.SpeedMps = (float)(length / seconds);
                c.LeanRad = (float)(lean / n);
                c.ExpectedRad = (float)Math.Atan(c.SpeedMps * c.SpeedMps / (9.81 * r));
                c.TurnRad = Mathf.Abs((float)turn);
                c.FitErrorM = (float)worst;
                return c;
            }
        }

        sealed class Track
        {
            readonly SmokeRouteContext ctx;
            readonly BikeRouteRig rig;
            FloatingOrigin origin;
            GameObject ground;
            int shifts;
            string prefix;
            readonly List<string> results = new List<string>();

            public Track(SmokeRouteContext ctx)
            {
                this.ctx = ctx;
                rig = new BikeRouteRig(ctx);
            }

            public IEnumerator Run()
            {
                var previous = SceneManager.GetActiveScene();
                var scene = SceneManager.CreateScene("BikeTrack");
                SceneManager.SetActiveScene(scene);
                if (previous.IsValid() && previous.isLoaded)
                {
                    var unload = SceneManager.UnloadSceneAsync(previous);
                    while (unload != null && !unload.isDone) yield return null;
                }
                Build();
                rig.LiveInput();
                if (!rig.SpawnPlayer(new Vector3(0f, 0.02f, -6f), 0f)) yield break;
                origin.focus = rig.Motor.transform;
                origin.Shifted += delta => { shifts++; rig.Feet.Shift(delta); };
                var follow = rig.Cam.gameObject.AddComponent<PlayerCamera>();
                follow.target = rig.Motor;
                rig.Entry = BikeCity.AddEntry(rig.Motor, rig.Cam);
                yield return rig.Seconds(0.3f);
                foreach (string id in (ctx.Option("bikes") ?? string.Join(",", BikeCatalog.Ids)).Split(','))
                {
                    yield return One(id.Trim());
                    if (ctx.Problem != null) break;
                }
                ctx.Json = "{\"bikes\":[" + string.Join(",", results) + "],\"originShifts\":" + shifts + ",\"steps\":[" + string.Join(",", rig.Steps.Select(BikeRouteRig.Quote)) + "]}";
                try { File.WriteAllText(Path.Combine(ctx.OutDir, "bike-track.json"), ctx.Json + "\n"); } catch (Exception e) { Debug.LogWarning("bike-track: " + e.Message); }
            }

            void Build()
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                var sun = new GameObject("Sun").AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.intensity = 1.4f;
                sun.shadows = LightShadows.Soft;
                sun.transform.rotation = Quaternion.Euler(48f, 35f, 0f);
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.42f, 0.46f, 0.52f);

                // asphalt with a line every 10 m, so the speed can be seen
                var tex = new Texture2D(64, 64, TextureFormat.RGBA32, true);
                var px = new Color[64 * 64];
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                    {
                        float n = 0.2f + 0.03f * Mathf.PerlinNoise(x * 0.7f, y * 0.7f);
                        px[y * 64 + x] = x == 0 || y == 0 ? new Color(0.75f, 0.75f, 0.72f) : new Color(n, n, n * 1.03f);
                    }
                tex.SetPixels(px);
                tex.Apply(true);
                tex.anisoLevel = 8;
                var material = new Material(shader) { name = "Track" };
                material.SetTexture("_BaseMap", tex);
                material.SetTextureScale("_BaseMap", new Vector2(400f, 400f));
                material.SetFloat("_Smoothness", 0.1f);
                ground = new GameObject("Ground");
                var box = ground.AddComponent<BoxCollider>();
                box.size = new Vector3(4000f, 2f, 4000f);
                box.center = new Vector3(0f, -1f, 0f);
                var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
                UnityEngine.Object.DestroyImmediate(plane.GetComponent<Collider>());
                plane.transform.SetParent(ground.transform, false);
                plane.transform.localScale = new Vector3(400f, 1f, 400f);
                plane.GetComponent<Renderer>().sharedMaterial = material;

                origin = new GameObject("FloatingOrigin").AddComponent<FloatingOrigin>();
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                rig.Cam = camGo.AddComponent<Camera>();
                rig.Cam.clearFlags = CameraClearFlags.SolidColor;
                rig.Cam.backgroundColor = new Color(0.55f, 0.66f, 0.8f);
                rig.Cam.nearClipPlane = 0.05f;
                rig.Cam.farClipPlane = 1500f;
                camGo.AddComponent<AudioListener>();
            }

            void World(Vector3 p, out double x, out double z) => origin.ToWorld(p, out x, out _, out z);

            IEnumerator One(string id)
            {
                prefix = id == BikeCatalog.Bicycle ? "tallow" : "basalt";
                bool bicycle = id == BikeCatalog.Bicycle;
                // start at the south end, riding north
                var bike = PlayerBike.Spawn(id, origin.ToEngine(0, 0, -1800), Quaternion.identity);
                if (rig.Probe != null) UnityEngine.Object.DestroyImmediate(rig.Probe);
                rig.Motor.Teleport(bike.EntryWorld(), 0f);
                origin.Check(rig.Motor.transform.position);
                yield return rig.Seconds(0.5f);
                rig.Bike = bike;
                rig.Probe = rig.Motor.gameObject.AddComponent<BikeProbe>();
                rig.Probe.entry = rig.Entry;
                rig.Probe.bike = bike;
                if (!rig.Entry.MountNow(bike)) { rig.Fail($"{id}: {rig.Entry.Problem}"); yield break; }
                bike.Measure = true;
                yield return rig.Seconds(0.4f);
                int shiftsBefore = shifts;

                // 1. top speed
                float start = Time.time, mark = 0f, markTime = Time.time, to100 = -1f, top = 0f;
                rig.Pad(0f, 1f);
                bool fast = false;
                while (Time.time - start < 70f && !bike.Crashed)
                {
                    yield return null;
                    top = Mathf.Max(top, rig.Speed);
                    if (to100 < 0f && rig.Speed * 3.6f >= 100f) to100 = Time.time - start;
                    if (!fast && Time.time - start > (bicycle ? 6f : 14f)) { fast = true; yield return rig.Shot($"{prefix}-track-fast"); }
                    World(bike.transform.position, out _, out double z);
                    if (z > 1500) break;
                    if (Time.time - markTime > 2f)
                    {
                        if (rig.Speed - mark < 0.02f && fast) break;
                        mark = rig.Speed;
                        markTime = Time.time;
                    }
                }
                if (bike.Crashed) { rig.Fail($"{id} crashed flat out ({bike.CrashCause})"); yield break; }
                float topKmh = top * 3.6f, runSeconds = Time.time - start;
                double brakeFrom = bike.DistanceM;
                float brakeSpeed = rig.Speed, brakeStart = Time.time;
                rig.Pad(0f);
                rig.Keys(Key.S);
                yield return rig.Until(() => rig.Speed < 0.15f || bike.Crashed, 20f, "stop from top speed");
                rig.Keys();
                double brakeMetres = bike.DistanceM - brakeFrom;
                float brakeSeconds = Time.time - brakeStart;
                if (bike.Crashed) { rig.Fail($"{id} crashed braking ({bike.CrashCause})"); yield break; }
                if (topKmh < (bicycle ? 26f : 165f) || topKmh > (bicycle ? 28f : 185f)) rig.Fail(FormattableString.Invariant($"{id}: top speed {topKmh:0.0} km/h"));

                // 2. steady circles, in the middle of the ground
                Place(bike, 0, 0, 0f);
                var circles = new List<string>();
                foreach (var (stick, speed) in bicycle ? new[] { (-0.5f, 4.5f), (0.5f, 4.5f), (-0.75f, 5.5f) } : new[] { (-0.45f, 9f), (0.45f, 9f), (-0.7f, 14f) })
                {
                    Circle c = default;
                    yield return Steady(bike, stick, speed, circles.Count == 0 ? $"{prefix}-circle" : circles.Count == 2 ? $"{prefix}-circle-steep" : null, r => c = r);
                    circles.Add(string.Format(BikeRouteRig.Inv, "{{\"stick\":{0},\"speedMps\":{1:0.000},\"radiusM\":{2:0.00},\"leanRad\":{3:0.0000},\"expectedRad\":{4:0.0000},\"errorPct\":{5:0.00},\"turns\":{6:0.00},\"fitErrorM\":{7:0.00}}}",
                        stick, c.SpeedMps, c.RadiusM, c.LeanRad, c.ExpectedRad, c.Error * 100f, c.TurnRad / (2f * Mathf.PI), c.FitErrorM));
                    if (bike.Crashed) { rig.Fail($"{id} crashed in the circle (stick {stick}, {bike.CrashCause})"); break; }
                    if (c.TurnRad < 2f * Mathf.PI) rig.Fail(FormattableString.Invariant($"{id}: only {c.TurnRad:0.0} rad of the circle"));
                    if (!(c.Error <= LeanErrorLimit)) rig.Fail(FormattableString.Invariant($"{id}: steady lean {c.LeanRad:0.000} rad, {c.ExpectedRad:0.000} expected at {c.SpeedMps:0.0} m/s on {c.RadiusM:0.0} m ({c.Error * 100:0.0} %)"));
                }
                yield return rig.Stop(12f);
                yield return rig.Shot($"{prefix}-track-stopped");

                // 3. the wall
                float pastFace = float.NegativeInfinity, recover = -1f;
                if (!ctx.Flag("no-crash") && ctx.Problem == null)
                {
                    float runUp = bicycle ? 60f : 900f;
                    Place(bike, 0, -1800, 0f);
                    var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wall.name = "Wall";
                    var paint = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Track wall" };
                    paint.SetColor("_BaseColor", new Color(0.62f, 0.6f, 0.56f));
                    paint.SetFloat("_Smoothness", 0.15f);
                    wall.GetComponent<Renderer>().sharedMaterial = paint;
                    wall.transform.localScale = new Vector3(14f, 3f, 0.4f);
                    wall.transform.position = origin.ToEngine(0, 1.5, -1800 + runUp);
                    Physics.SyncTransforms();
                    yield return rig.Seconds(0.6f);
                    float limit = rig.Float("wall-mps", 100f), until = Time.time + 60f;
                    while (!bike.Crashed && Time.time < until)
                    {
                        yield return null;
                        World(bike.transform.position, out double x, out _);
                        float yaw = Mathf.DeltaAngle(0f, bike.transform.eulerAngles.y) * Mathf.Deg2Rad;
                        float error = Mathf.Atan2(-(float)x, 25f) - yaw; // to the right
                        rig.Pad(rig.StickFor(-error, 25f, rig.Speed), rig.Speed < limit ? 1f : 0f);
                        pastFace = Mathf.Max(pastFace, Past(bike, wall));
                    }
                    rig.Pad(0f);
                    if (!bike.Crashed) { rig.Fail($"{id}: no crash at the wall"); yield break; }
                    float at = Time.time;
                    yield return rig.Seconds(0.15f);
                    yield return rig.Shot($"{prefix}-track-crash");
                    while (rig.Entry.State != BikeEntry.Phase.OnFoot && Time.time < at + 14f)
                    {
                        pastFace = Mathf.Max(pastFace, Past(bike, wall));
                        if (rig.Entry.Rider.Skeleton.Hips.position.z > wall.transform.position.z) { rig.Fail($"{id}: the rider went through the wall"); break; }
                        yield return null;
                    }
                    recover = Time.time - at;
                    if (rig.Entry.State != BikeEntry.Phase.OnFoot) rig.Fail($"{id}: the rider did not get up");
                    if (pastFace > BikeRouteRig.ContactLimitM) rig.Fail(FormattableString.Invariant($"{id}: {pastFace * 100:0.0} cm past the wall's face"));
                    yield return rig.Seconds(0.4f);
                    yield return rig.Shot($"{prefix}-track-up");
                    if (bike.Model.up.y > BikeRouteRig.LyingUpLimit) rig.Fail(FormattableString.Invariant($"{id}: the crashed bike still stands (up.y {bike.Model.up.y:0.00})"));
                    rig.Probe.Forget();
                    yield return rig.WalkTo(() => bike.transform.position, 1.6f, 14f);
                    yield return rig.GetOn();
                    yield return rig.Shot($"{prefix}-track-remounted");
                    if (ctx.Problem == null)
                    {
                        yield return rig.Tap(Key.F);
                        yield return rig.Until(() => rig.Entry.State == BikeEntry.Phase.OnFoot, 6f, "get off");
                    }
                    UnityEngine.Object.Destroy(wall);
                }
                else
                {
                    yield return rig.Tap(Key.F);
                    yield return rig.Until(() => rig.Entry.State == BikeEntry.Phase.OnFoot, 6f, "get off");
                }
                rig.CheckRider(kerbs: false);
                if (bike.WorstContactM > BikeRouteRig.ContactLimitM) rig.Fail(FormattableString.Invariant($"{id}: a contact went {bike.WorstContactM * 100:0.0} cm deep ({bike.WorstContactWith})"));
                results.Add(string.Format(BikeRouteRig.Inv,
                    "{{\"id\":{0},\"topKmh\":{1:0.00},\"to100S\":{2},\"runSeconds\":{3:0.0},\"brakeFromMps\":{4:0.00},\"brakeMetres\":{5:0.0},\"brakeSeconds\":{6:0.00},\"circles\":[{7}],\"crashMps\":{8:0.00},\"pastFaceM\":{9},\"recoverSeconds\":{10},\"originShifts\":{11},\"rider\":{12},\"phases\":{13},\"bike\":{14}}}",
                    BikeRouteRig.Quote(id), topKmh, BikeRouteRig.F(to100), runSeconds, brakeSpeed, brakeMetres, brakeSeconds, string.Join(",", circles), bike.CrashSpeedMps,
                    BikeRouteRig.F(pastFace), BikeRouteRig.F(recover), shifts - shiftsBefore, rig.Probe.Json(), rig.RiderJson(), rig.BikeJson()));
                ctx.Note(prefix + ".topKmh", topKmh.ToString("0.0", BikeRouteRig.Inv));
                UnityEngine.Object.Destroy(bike.gameObject);
                yield return null;
            }

            static float Past(PlayerBike bike, GameObject wall) =>
                BikeRouteRig.PastFace(bike, wall.transform.position - Vector3.forward * 0.2f, Vector3.back);

            void Place(PlayerBike bike, double x, double z, float speed)
            {
                Vector3 at = origin.ToEngine(x, 0, z);
                rig.Motor.transform.position = at; // the rider's root; BikeRider keeps it on the bike
                bike.Place(at, Quaternion.identity, speed);
                rig.Entry.RideCamera.Snap();
                rig.Probe.Forget();
            }

            IEnumerator Steady(PlayerBike bike, float stick, float speed, string shot, Action<Circle> done)
            {
                // up to speed straight, then the held stick; the trigger holds the speed
                float integral = 0f;
                void Trigger(float x)
                {
                    float e = speed - rig.Speed;
                    integral = Mathf.Clamp(integral + e * Time.deltaTime * 0.5f, 0f, 0.8f);
                    float t = Mathf.Clamp01(0.9f * e + integral);
                    rig.Pad(x, t <= 0.005f ? 0f : 0.13f + 0.87f * t);
                }
                float until = Time.time + 12f;
                while (rig.Speed < speed - 0.15f && Time.time < until && !bike.Crashed) { Trigger(0f); yield return null; }
                until = Time.time + 5f;
                while (Time.time < until && !bike.Crashed) { Trigger(stick); yield return null; }
                var samples = new List<(Vector2, double, float)>();
                long last = -1;
                bool taken = shot == null;
                until = Time.time + 30f;
                double turned = 0;
                float yaw = bike.transform.eulerAngles.y;
                while (Time.time < until && !bike.Crashed && turned < 3.2 * Math.PI)
                {
                    Trigger(stick);
                    yield return null;
                    if (bike.Ticks != last)
                    {
                        World(bike.Body.position, out double x, out double z);
                        samples.Add((new Vector2((float)x, (float)z), bike.Ticks * PlayerBike.Step, (float)bike.Output.LeanRad));
                        last = bike.Ticks;
                        float now = bike.transform.eulerAngles.y;
                        turned += Mathf.Abs(Mathf.DeltaAngle(yaw, now)) * Mathf.Deg2Rad;
                        yaw = now;
                    }
                    if (!taken && turned > 2.0) { taken = true; yield return rig.Shot(shot); }
                }
                done(Circle.Fit(samples));
            }
        }
    }
}
