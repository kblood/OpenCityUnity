using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using OpenCity.Player;
using OpenCity.Smoke;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.TwoWheel
{
    /// <summary>
    /// Smoke route "bike-rider-poses": the U7a player on the two production bikes (Tallow, Basalt 650) on the locomotion test
    /// ground. For each bike: standing at the entry point, the mount (a frame sequence from the mount side), a pedal turn or
    /// the pegs, a lean sweep from behind, wheelie and stoppie, the foot going down at a stop, the dismount, then a crash
    /// into a wall at speed: the tumble, lying, getting up and the hand-back (a sequence). Shots are OUT/rider-NAME.png
    /// (the main camera), sequences OUT/SHOT-seq-NAME-NN.png (tools/character/sequence-sheet.py); the numbers (hand, foot,
    /// knee, planted foot, the bone-jump log) go to results.json as "route" and to OUT/bike-rider.json.
    /// Options: --bikes tallow_city,basalt_roadster; --no-crash.
    /// </summary>
    public static class BikeRiderRoute
    {
        public const string Name = "bike-rider-poses";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => new Run(ctx).Go());

        sealed class Run
        {
            const float PoseStep = 1f / 60f;
            readonly SmokeRouteContext ctx;
            readonly string shotBase;
            Camera cam;
            GameObject playerGo, wall;
            PlayerMotor motor;
            BikeRider rider;
            RiderPoseBike bike;
            BikeSpec spec;
            float crank;
            readonly StringBuilder json = new StringBuilder();
            readonly List<string> bikeJson = new List<string>();
            static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

            public Run(SmokeRouteContext ctx)
            {
                this.ctx = ctx;
                shotBase = ctx.Option("shot") ?? "rider";
            }

            public IEnumerator Go()
            {
                var previous = SceneManager.GetActiveScene();
                var scene = SceneManager.CreateScene("BikeRiderStub");
                SceneManager.SetActiveScene(scene);
                if (previous.IsValid() && previous.isLoaded)
                {
                    var unload = SceneManager.UnloadSceneAsync(previous);
                    while (unload != null && !unload.isDone) yield return null;
                }
                LocomotionStub.Build();
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.55f, 0.66f, 0.8f);
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 400f;
                cam.fieldOfView = 40f;

                var prefab = Resources.Load<GameObject>(PlayerRoute.PrefabResource);
                if (prefab == null) { ctx.Fail(9, $"no Resources/{PlayerRoute.PrefabResource} in the build"); yield break; }
                playerGo = UnityEngine.Object.Instantiate(prefab, new Vector3(-12f, 0.02f, -6f), Quaternion.identity);
                playerGo.name = "Player";
                foreach (var t in playerGo.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
                motor = playerGo.GetComponent<PlayerMotor>();
                if (motor == null) { ctx.Fail(9, "the player prefab lacks a PlayerMotor"); yield break; }
                motor.readDevices = false;
                motor.Intent = default;
                rider = playerGo.AddComponent<BikeRider>();
                Physics.SyncTransforms();

                float before = Time.captureDeltaTime;
                Time.captureDeltaTime = PoseStep;
                string list = ctx.Option("bikes") ?? "tallow_city,basalt_roadster";
                var ids = list.Split(',');
                for (int b = 0; b < ids.Length; b++)
                {
                    IEnumerator steps;
                    try { steps = OneBike(ids[b].Trim(), new Vector3(-10f + b * -14f, 0f, -4f)); }
                    catch (Exception e) { ctx.Fail(1, $"{ids[b]}: {e.Message}"); break; }
                    while (true)
                    {
                        object cur;
                        try { if (!steps.MoveNext()) break; cur = steps.Current; }
                        catch (Exception e) { ctx.Fail(1, $"{ids[b]}: {e}"); Time.captureDeltaTime = before; yield break; }
                        yield return cur;
                    }
                    if (ctx.Problem != null) break;
                }
                Time.captureDeltaTime = before;

                json.Append("{\"bikes\":[").Append(string.Join(",", bikeJson)).Append("],\"log\":[");
                for (int i = 0; i < rider.Log.Count; i++) json.Append(i > 0 ? "," : "").Append(Quote(rider.Log[i]));
                json.Append("]}");
                ctx.Json = json.ToString();
                try { File.WriteAllText(Path.Combine(ctx.OutDir, "bike-rider.json"), ctx.Json + "\n"); } catch (Exception e) { Debug.LogWarning("bike-rider: " + e.Message); }
                // Leave a riding view for the frame-time measurement.
                if (bike != null) Chase(bike.Root, 4.2f, 30f);
            }

            IEnumerator OneBike(string id, Vector3 at)
            {
                spec = BikeSpec.Load(id);
                if (bike != null) UnityEngine.Object.Destroy(bike.Root.gameObject);
                if (wall != null) UnityEngine.Object.Destroy(wall);
                bike = new RiderPoseBike(spec);
                crank = 0.6f;
                float fdLean = spec.FootDownLeanRad * (spec.FootDownLeft ? 1f : -1f);
                bike.SetPose(at, 0f, fdLean, 0f, 0f, crank);
                Physics.SyncTransforms();
                if (!rider.Setup(bike.Root, spec)) { ctx.Fail(1, $"{id}: {rider.Problem}"); yield break; }
                motor.Teleport(rider.EntryWorld, rider.EntryYawDeg);
                motor.Intent = default;
                for (int i = 0; i < 20; i++) yield return null;
                string p = spec.IsBicycle ? "tallow" : "basalt";
                var nums = new Dictionary<string, string>();

                // Standing at the entry, then the mount seen from the mount side, ending with the foot down.
                Chase(bike.Root, 4.4f, spec.MountLeft ? -38f : 38f);
                yield return Shot(p + "-entry");
                rider.Input = new BikeRiderInput { State = RiderState.FootDown, LeanRad = fdLean };
                float side = spec.MountLeft ? -1f : 1f;
                Vector3 focus = bike.Root.position + Vector3.up * 0.85f + bike.Root.forward * -0.1f;
                Vector3 eye = focus + bike.Root.right * side * 3.35f - bike.Root.forward * 1.65f + Vector3.up * 0.48f;
                bool mounted = false;
                rider.Mounted += _ => mounted = true;
                int mountFrames = 0;
                yield return Sequence(p + "-mount", 40, eye, focus, 480, 600, i =>
                {
                    if (i == 2 && !rider.Mount()) ctx.Fail(1, $"{id} mount: {rider.Problem}");
                    if (i > 2 && !mounted) mountFrames++;
                });
                nums["mountSeconds"] = F(rider.TransitionSeconds);
                nums["mountFramesAt60"] = mountFrames.ToString(Inv);
                nums["mount"] = Jump(BikeRider.Phase.Mounting);
                if (!mounted) { ctx.Fail(1, $"{id}: mount did not finish"); yield break; }
                Chase(bike.Root, 3.6f, spec.MountLeft ? -40f : 40f);
                yield return Shot(p + "-footdown");
                float plant = rider.PlantedError();
                nums["plantedCm"] = F(plant * 100f);
                nums["footDownKnee"] = F(rider.KneeFlexionDeg(spec.FootDownLeft));

                // Riding in place: the foot comes up, a crank turn (or the pegs), the lean sweep, wheelie, stoppie.
                Vector3 sideFocus = bike.Root.position + Vector3.up * 0.8f;
                Vector3 rightEye = sideFocus + bike.Root.right * 3.4f + Vector3.up * 0.2f;
                float hand = 0f, foot = 0f, kneeMin = 999f, kneeMax = 0f;
                void Sample()
                {
                    hand = Mathf.Max(hand, Mathf.Max(rider.HandError(true), rider.HandError(false)));
                    foot = Mathf.Max(foot, Mathf.Max(rider.FootError(true), rider.FootError(false)));
                    kneeMin = Mathf.Min(kneeMin, Mathf.Min(rider.KneeFlexionDeg(true), rider.KneeFlexionDeg(false)));
                    kneeMax = Mathf.Max(kneeMax, Mathf.Max(rider.KneeFlexionDeg(true), rider.KneeFlexionDeg(false)));
                }
                float rate = spec.CadenceRpm / 60f * Mathf.PI * 2f;
                yield return Sequence(p + "-pedal", 34, rightEye, sideFocus, 480, 600, i =>
                {
                    // Foot up over the first frames, then one crank turn at the spec's cadence.
                    float lean = Mathf.Lerp(fdLean, 0f, Mathf.Clamp01(i / 6f));
                    rider.Input = new BikeRiderInput { State = i < 1 ? RiderState.FootDown : RiderState.Riding, SpeedMps = 4f, LeanRad = lean, CadenceRpm = spec.CadenceRpm };
                    if (spec.IsBicycle && i >= 8) crank += rate * PoseStep;
                    bike.SetPose(at, 0f, lean, 0f, 0f, crank);
                    bike.Roll(4f * PoseStep);
                }, sample: i =>
                {
                    if (i >= 9f) Sample();
                });
                yield return Shot(p + "-riding-side", () => Look(rightEye, sideFocus));
                Chase(bike.Root, 4.2f, 18f);
                yield return Shot(p + "-riding-chase");

                Vector3 frontEye = sideFocus + Vector3.right * 2.45f + Vector3.forward * 2.3f + Vector3.up * 0.75f;
                yield return Sequence(p + "-steer", 32, frontEye, sideFocus, 560, 480, i =>
                {
                    float steer = 0.56f * Mathf.Sin(i / 31f * Mathf.PI * 2f);
                    rider.Input = new BikeRiderInput { State = RiderState.Riding, SpeedMps = 2f, SteerRad = steer };
                    bike.SetPose(at, 0f, 0f, 0f, steer, crank);
                }, sample: _ => Sample());
                yield return Shot(p + "-riding-front", () => Look(frontEye, sideFocus));

                Vector3 rearFocus = bike.Root.position + Vector3.up * 0.9f;
                Vector3 rearEye = rearFocus - bike.Root.forward * 4.2f + Vector3.up * 0.35f;
                yield return Sequence(p + "-lean", 40, rearEye, rearFocus, 600, 480, i =>
                {
                    float x = Mathf.Sin(i / 39f * Mathf.PI * 2f);
                    float lean = x * spec.MaxLeanRad * 0.9f;
                    rider.Input = new BikeRiderInput { State = RiderState.Riding, SpeedMps = 9f, LeanRad = lean, SteerRad = -lean * 0.06f };
                    if (spec.IsBicycle) crank += rate * PoseStep;
                    bike.SetPose(at, 0f, lean, 0f, -lean * 0.06f, crank);
                    bike.Roll(9f * PoseStep);
                }, sample: _ => Sample());
                foreach (var (name, lean) in new[] { ("lean-left", 0.85f), ("lean-right", -0.85f) })
                {
                    float l = lean * spec.MaxLeanRad;
                    rider.Input = new BikeRiderInput { State = RiderState.Riding, SpeedMps = 9f, LeanRad = l, SteerRad = -l * 0.06f };
                    bike.SetPose(at, 0f, l, 0f, -l * 0.06f, crank);
                    yield return null;
                    Sample();
                    yield return Shot(p + "-" + name, () => Look(rearEye + bike.Root.right * 1.2f, rearFocus));
                }
                rider.Input = new BikeRiderInput { State = RiderState.Wheelie, SpeedMps = 6f, PitchRad = 0.38f, Throttle = 1f };
                bike.SetPose(at, 0f, 0f, 0.38f, 0f, crank);
                yield return null;
                Sample();
                yield return Shot(p + "-wheelie", () => Look(rightEye, sideFocus + Vector3.up * 0.2f));
                rider.Input = new BikeRiderInput { State = RiderState.Stoppie, SpeedMps = 6f, PitchRad = -0.22f, Brake = 1f };
                bike.SetPose(at, 0f, 0f, -0.22f, 0f, crank);
                yield return null;
                Sample();
                yield return Shot(p + "-stoppie", () => Look(rightEye, sideFocus + Vector3.up * 0.2f));
                nums["handCm"] = F(hand * 100f);
                nums["footCm"] = F(foot * 100f);
                nums["kneeMinDeg"] = F(kneeMin);
                nums["kneeMaxDeg"] = F(kneeMax);

                // Stop, foot down (a sequence from behind on the foot's side), then the dismount.
                Vector3 fdEye = rearFocus - bike.Root.forward * 3.4f + bike.Root.right * (spec.FootDownLeft ? -1.6f : 1.6f);
                yield return Sequence(p + "-footdown", 16, fdEye, rearFocus - Vector3.up * 0.3f, 600, 480, i =>
                {
                    float lean = Mathf.Lerp(0f, fdLean, Mathf.Clamp01(i / 8f));
                    rider.Input = new BikeRiderInput { State = i >= 2 ? RiderState.FootDown : RiderState.Riding, SpeedMps = 0f, LeanRad = lean };
                    bike.SetPose(at, 0f, lean, 0f, 0f, crank);
                });
                bool back = false;
                rider.Recovered += _ => back = true;
                yield return Sequence(p + "-dismount", 42, eye, focus, 480, 600, i =>
                {
                    if (i == 2 && !rider.Dismount()) ctx.Fail(1, $"{id} dismount: {rider.Problem}");
                });
                for (int i = 0; i < 30 && !back; i++) yield return null;
                nums["dismount"] = Jump(BikeRider.Phase.Dismounting);
                nums["handBack"] = Jump(BikeRider.Phase.HandingBack);
                if (!back || hand > 0.01f || foot > 0.015f || !(plant <= 0.02f) || kneeMin <= 1f || kneeMax >= 150f
                    || rider.Jumps[BikeRider.Phase.Mounting].MaxStepM > 0.05f
                    || rider.Jumps[BikeRider.Phase.Dismounting].MaxStepM > 0.05f)
                    ctx.Fail(1, $"{id}: riding contact, joint range or dismount outside tolerance");
                Chase(bike.Root, 4.4f, spec.MountLeft ? -38f : 38f);
                yield return Shot(p + "-dismounted");

                if (!ctx.Flag("no-crash"))
                {
                    // Crash: on the bike at once, ride at speed at a wall, thrown off 6 m short of it.
                    float speed = spec.IsBicycle ? 8f : 14f;
                    Vector3 start = at + Vector3.back * 6f;
                    float wallZ = at.z + 9f;
                    wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wall.name = "CrashWall";
                    if (!spec.IsBicycle) wall.layer = OpenCity.Tiers.PhysicsLayers.Vehicle;
                    wall.transform.position = new Vector3(at.x, 1.1f, wallZ + 0.3f);
                    wall.transform.localScale = new Vector3(7f, 2.2f, 0.6f);
                    wall.GetComponent<Renderer>().sharedMaterial = WallMaterial();
                    bike.SetPose(start, 0f, 0f, 0f, 0f, crank);
                    Physics.SyncTransforms();
                    rider.Input = new BikeRiderInput { State = RiderState.Riding, SpeedMps = speed };
                    if (!rider.Mount(instant: true)) { ctx.Fail(1, $"{id} instant mount: {rider.Problem}"); yield break; }
                    float z = start.z;
                    bool crashed = false, recovered = false;
                    rider.Recovered += _ => recovered = true;
                    Vector3 crashFocus = start + Vector3.up * 1.2f;
                    Vector3 crashEye = crashFocus + Vector3.right * 4.8f + Vector3.up * 0.85f - Vector3.forward * 0.7f;
                    float lowest = 9f, furthest = -9f;
                    var bones = new List<Transform>(rider.Skeleton.Bones);
                    yield return Sequence(p + "-crash", 84, crashEye, crashFocus, 800, 450, _ =>
                    {
                        if (!crashed)
                        {
                            z += speed * PoseStep;
                            if (spec.IsBicycle) crank += rate * 1.6f * PoseStep;
                            bike.SetPose(new Vector3(at.x, 0f, z), 0f, 0f, 0f, 0f, crank);
                            bike.Roll(speed * PoseStep);
                            if (z >= wallZ - 6f)
                            {
                                crashed = true;
                                if (!rider.Crash(Vector3.forward * speed)) ctx.Fail(1, $"{id} crash: {rider.Problem}");
                                bike.SetPose(new Vector3(at.x, 0f, z + 0.4f), 0f, spec.FootDownLeft ? 1.42f : -1.42f, 0f, 0f, crank);
                            }
                        }
                    }, every: 2, sample: _ =>
                    {
                        foreach (var bone in bones) { lowest = Mathf.Min(lowest, bone.position.y); furthest = Mathf.Max(furthest, bone.position.z); }
                    }, trackingFocus: () => rider.Skeleton.Hips.position + Vector3.up * 0.25f);
                    for (int i = 0; i < 150 && !recovered; i++) yield return null;
                    nums["crash"] = Jump(BikeRider.Phase.Crashing);
                    nums["lying"] = Jump(BikeRider.Phase.Lying);
                    nums["getUp"] = Jump(BikeRider.Phase.GettingUp);
                    nums["crashHandBack"] = Jump(BikeRider.Phase.HandingBack);
                    nums["crashLowestBoneCm"] = F(lowest * 100f);
                    nums["crashFurthestBoneToWallM"] = F(furthest - wallZ);
                    nums["recovered"] = recovered ? "true" : "false";
                    nums["motorOn"] = motor.enabled ? "true" : "false";
                    nums["grounded"] = motor.Grounded ? "true" : "false";
                    if (!recovered || !motor.Grounded || !motor.enabled || furthest > wallZ + 0.02f)
                        ctx.Fail(1, $"{id}: crash recovery or wall clearance outside tolerance ({rider.Current})");
                    Chase(playerGo.transform, 4f, 35f);
                    yield return Shot(p + "-recovered");
                }

                var sb = new StringBuilder();
                sb.Append("{\"id\":").Append(Quote(id));
                foreach (var kv in nums) sb.Append(",\"").Append(kv.Key).Append("\":").Append(kv.Value);
                sb.Append('}');
                bikeJson.Add(sb.ToString());
                ctx.Note(p, sb.ToString());
            }

            string Jump(BikeRider.Phase phase) => rider.Jumps.TryGetValue(phase, out var j) ? Quote(j.ToString()) : "null";

            static Material wallMat;
            static Material WallMaterial()
            {
                if (wallMat != null) return wallMat;
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                wallMat = new Material(shader) { name = "CrashWall" };
                wallMat.SetColor("_BaseColor", new Color(0.7f, 0.45f, 0.35f));
                return wallMat;
            }

            static string F(float v) => float.IsNaN(v) || float.IsInfinity(v) ? "null" : v.ToString("0.###", Inv);

            static string Quote(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

            void Look(Vector3 eye, Vector3 at) => cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, Vector3.up));

            /// <summary>The main camera behind the bike (or a transform), <paramref name="yawDeg"/> round from straight behind.</summary>
            void Chase(Component target, float distance, float yawDeg)
            {
                var t = target.transform;
                Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
                Vector3 focus = t.position + Vector3.up * 0.95f;
                Vector3 back = Quaternion.AngleAxis(yawDeg, Vector3.up) * -f;
                Look(focus + back * distance + Vector3.up * 1.0f, focus);
            }

            IEnumerator Shot(string name, Action setCamera = null)
            {
                setCamera?.Invoke();
                yield return new WaitForEndOfFrame();
                var r = ctx.Shot(shotBase + "-" + name);
                if (r.Problem != null) Debug.LogWarning($"[bike-rider] shot {name}: {r.Problem}");
                yield return null;
            }

            /// <summary>Captures at 30 fps (15 for every = 2) from the 60 Hz simulation. Callback time is in 30 fps frames.</summary>
            IEnumerator Sequence(string name, int frames, Vector3 eye, Vector3 at, int w, int h, Action<float> perFrame,
                int every = 1, Action<float> sample = null, Func<Vector3> trackingFocus = null)
            {
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "SequenceView", antiAliasing = 1 };
                rt.Create();
                var go = new GameObject("SequenceCamera");
                var side = go.AddComponent<Camera>();
                side.enabled = false;
                side.targetTexture = rt;
                side.clearFlags = cam.clearFlags;
                side.backgroundColor = cam.backgroundColor;
                side.fieldOfView = 42f;
                side.nearClipPlane = 0.05f;
                side.farClipPlane = 200f;
                go.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, Vector3.up));
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                try
                {
                    int stride = every * 2;
                    for (int i = 0; i < frames * stride; i++)
                    {
                        float time = i * 0.5f;
                        perFrame(time);
                        yield return new WaitForEndOfFrame();
                        sample?.Invoke(time);
                        if (i % stride == 0)
                        {
                            if (trackingFocus != null) go.transform.position = trackingFocus() + eye - at;
                            var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = rt };
                            if (UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(side, request)) UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(side, request);
                            else side.Render();
                            var active = RenderTexture.active;
                            RenderTexture.active = rt;
                            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                            tex.Apply(false);
                            RenderTexture.active = active;
                            File.WriteAllBytes(Path.Combine(ctx.OutDir, $"{shotBase}-seq-{name}-{i / stride:00}.png"), tex.EncodeToPNG());
                        }
                        yield return null;
                    }
                }
                finally
                {
                    UnityEngine.Object.Destroy(tex);
                    UnityEngine.Object.Destroy(go);
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }
            }
        }
    }
}
