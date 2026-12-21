using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane U5e: the player's real skin (baked every second frame) against the car's real sheets, from where a player stands when he
    /// presses F (<see cref="CarEntryRoute.Starts"/>): the walk, the turn, the take with its fades, and out again. The capsules of
    /// <see cref="CarOverlapProbe"/> are a stand-in; this is the check on them, and of the fingers on the handle. Every skin point is
    /// looked at from its own limb's middle line: a sheet of the car's outside in between is as deep in as the point lies beyond it.
    /// </summary>
    public class CarEntrySkinTests
    {
        /// <summary>The hand's skin from the handle's bar while it holds it (m).</summary>
        const float FingerLimitM = 0.01f;
        /// <summary>No skin is this far from every bone (m): a body further than that from the car cannot be in it.</summary>
        const float BodyReachM = 0.5f;

        sealed class Skin
        {
            public SkinnedMeshRenderer Renderer;
            public readonly Mesh Baked = new Mesh();
            public readonly List<Vector3> At = new List<Vector3>();
            public int[] Pick;
            public string[] Bone;
            public Transform[] Bones;
            public Matrix4x4[] Pose;
            public int[] From, To; // into Bones; To -1: a bone without a child
            public float[] Along;
            public Vector3[] Offset;
        }

        [DefaultExecutionOrder(500)]
        sealed class Watch : MonoBehaviour
        {
            public CarEntry entry;
            public PlayerCar car;
            readonly List<Skin> skins = new List<Skin>();
            readonly List<(Transform node, Matrix4x4 closed)> groups = new List<(Transform, Matrix4x4)>();
            readonly Dictionary<Collider, string> names = new Dictionary<Collider, string>();
            public readonly Dictionary<string, (float m, string at)> Worst = new Dictionary<string, (float, string)>();
            public readonly Dictionary<string, int> Over = new Dictionary<string, int>(), Frames = new Dictionary<string, int>();
            public float FingerMax = -1f, FingerSum;
            public string FingerAt = "";
            public int FingerFrames;
            // per group: where its sheets are (a point's line that passes no marked cell needs no ray) and their box
            SheetGrid[] sheets;
            Bounds[] boxes;
            Scene scene;
            PhysicsScene physics;
            int n;
            public float began;

            static void Readable(Mesh m)
            {
#if UNITY_EDITOR
                if (m.isReadable) return;
                var so = new UnityEditor.SerializedObject(m);
                so.FindProperty("m_IsReadable").boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
#endif
            }

            public void Build()
            {
                foreach (var r in entry.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (!r.enabled || r.sharedMesh == null || new[] { "Teeth", "Tongue", "Eye", "Hair" }.Any(r.name.StartsWith)) continue;
                    Readable(r.sharedMesh);
                    var mesh = r.sharedMesh;
                    var v = mesh.vertices;
                    var weights = mesh.boneWeights;
                    var bind = mesh.bindposes;
                    var bones = r.bones;
                    var rest = bind.Select(x => (Vector3)x.inverse.GetColumn(3)).ToArray();
                    var kids = bones.Select((b, i) => Enumerable.Range(0, bones.Length).Where(j => bones[j] != null && bones[j].parent == bones[i]).ToArray()).ToArray();
                    var middle = weights.Select((w, i) => (w.boneIndex0, v[i])).GroupBy(x => x.boneIndex0)
                        .ToDictionary(g => g.Key, g => g.Aggregate(Vector3.zero, (a, x) => a + x.Item2) / g.Count());
                    int step = v.Length > 5000 ? 3 : 2;
                    bool Hand(string b) => new[] { "hand", "index", "middle", "ring", "pinky", "thumb" }.Any(b.StartsWith);
                    var pick = Enumerable.Range(0, v.Length).Where(i => i % step == 0 || Hand(bones[weights[i].boneIndex0].name)).ToArray();
                    var s = new Skin
                    {
                        Renderer = r, Pick = pick, Bone = new string[pick.Length], Bones = bones, Pose = new Matrix4x4[bones.Length], From = new int[pick.Length], To = new int[pick.Length],
                        Along = new float[pick.Length], Offset = new Vector3[pick.Length],
                    };
                    for (int k = 0; k < pick.Length; k++)
                    {
                        int b = weights[pick[k]].boneIndex0;
                        Vector3 p = v[pick[k]];
                        s.Bone[k] = bones[b].name;
                        s.From[k] = b;
                        s.To[k] = -1;
                        float best = float.MaxValue;
                        foreach (int c in kids[b])
                        {
                            Vector3 d = rest[c] - rest[b];
                            if (d.sqrMagnitude < 1e-5f) continue;
                            float t = Mathf.Clamp01(Vector3.Dot(p - rest[b], d) / d.sqrMagnitude), dist = Vector3.Distance(p, rest[b] + d * t);
                            if (dist < best) { best = dist; s.To[k] = c; s.Along[k] = t; }
                        }
                        if (s.To[k] < 0) s.Offset[k] = bind[b].MultiplyPoint3x4(middle[b]);
                    }
                    skins.Add(s);
                }

                scene = CarOverlapProbe.CreateScene("CarEntrySkin " + Random.Range(0, 1 << 30));
                physics = scene.GetPhysicsScene();
                var model = car.Model;
                groups.Add((model, Matrix4x4.identity));
                foreach (var d in model.GetComponentsInChildren<Transform>(true))
                    if (d.name.Length == 7 && d.name.StartsWith("Door_")) groups.Add((d, model.worldToLocalMatrix * d.localToWorldMatrix));
                var points = groups.Select(_ => new List<Vector3>()).ToArray();
                var corners = groups.Select(_ => new List<int>()).ToArray();
                foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
                {
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (renderer == null || !renderer.enabled || filter.sharedMesh == null) continue;
                    Readable(filter.sharedMesh);
                    int g = Mathf.Max(0, groups.FindLastIndex(x => x.node != model && filter.transform.IsChildOf(x.node)));
                    var to = groups[g].node.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                    var vertices = filter.sharedMesh.vertices.Select(x => to.MultiplyPoint3x4(x)).ToArray();
                    int first = points[g].Count;
                    points[g].AddRange(vertices);
                    for (int s = 0; s < filter.sharedMesh.subMeshCount; s++)
                    {
                        string material = renderer.sharedMaterials[Mathf.Min(s, renderer.sharedMaterials.Length - 1)].name;
                        var triangles = filter.sharedMesh.GetTriangles(s);
                        if (!CarOverlapProbe.Exterior(material) || triangles.Length < 3) continue;
                        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                        mesh.SetVertices(vertices);
                        mesh.SetTriangles(triangles, 0);
                        var go = new GameObject { layer = 8 + g };
                        SceneManager.MoveGameObjectToScene(go, scene);
                        var collider = go.AddComponent<MeshCollider>();
                        collider.sharedMesh = mesh;
                        names[collider] = filter.name + "/" + material;
                        foreach (int i in triangles) corners[g].Add(first + i);
                    }
                }
                sheets = groups.Select((_, g) => new SheetGrid(points[g].ToArray(), corners[g].ToArray())).ToArray();
                boxes = groups.Select((_, g) =>
                {
                    if (corners[g].Count == 0) return new Bounds(Vector3.one * 1e6f, Vector3.zero);
                    var box = new Bounds(points[g][corners[g][0]], Vector3.zero);
                    foreach (int i in corners[g]) box.Encapsulate(points[g][i]);
                    box.Expand(0.01f);
                    return box;
                }).ToArray();
                Assert.Greater(names.Count, 10, "car sheets");
                Assert.Greater(skins.Sum(s => s.Pick.Length), 3000, "skin points");
            }

            void OnDestroy() { if (scene.IsValid()) SceneManager.UnloadSceneAsync(scene); }

            void LateUpdate()
            {
                string phase = entry.State == CarEntry.Phase.Approach ? "walk" : entry.ClipKind;
                if (skins.Count == 0 || phase == null || ++n % (phase == "idle" ? 20 : 2) != 0) return;
                bool back = Physics.queriesHitBackfaces;
                Physics.queriesHitBackfaces = true;
                var into = groups.Select(g => g.node.worldToLocalMatrix).ToArray();
                float deepest = 0f;
                bool near = skins.Any(s => s.Bones.Any(b => b != null && Enumerable.Range(0, groups.Count).Any(g => boxes[g].SqrDistance(into[g].MultiplyPoint3x4(b.position)) < BodyReachM * BodyReachM)));
                if (near) foreach (var s in skins)
                {
                    s.Renderer.BakeMesh(s.Baked, true);
                    s.Baked.GetVertices(s.At);
                    var world = s.Renderer.transform.localToWorldMatrix;
                    for (int i = 0; i < s.At.Count; i++) s.At[i] = world.MultiplyPoint3x4(s.At[i]);
                    for (int i = 0; i < s.Bones.Length; i++) if (s.Bones[i] != null) s.Pose[i] = s.Bones[i].localToWorldMatrix;
                    for (int g = 0; g < groups.Count; g++)
                    {
                        var m = into[g];
                        for (int k = 0; k < s.Pick.Length; k++)
                        {
                            ref var from = ref s.Pose[s.From[k]];
                            Vector3 v = s.At[s.Pick[k]], a = s.To[k] >= 0 ? Vector3.Lerp(from.GetColumn(3), s.Pose[s.To[k]].GetColumn(3), s.Along[k]) : from.MultiplyPoint3x4(s.Offset[k]);
                            Vector3 la = m.MultiplyPoint3x4(a), lv = m.MultiplyPoint3x4(v);
                            if (!sheets[g].MayTouch(la, lv, 0f)) continue;
                            Vector3 d = lv - la;
                            float length = d.magnitude;
                            if (length < 1e-4f || !physics.Raycast(la, d / length, out var hit, length, 1 << (8 + g))) continue;
                            float deep = (length - hit.distance) * Mathf.Abs(Vector3.Dot(hit.normal, d / length));
                            deepest = Mathf.Max(deepest, deep);
                            string key = phase + " " + s.Bone[k];
                            if (!Worst.TryGetValue(key, out var w) || deep > w.m) Worst[key] = (deep, $"{names[hit.collider]} at {(phase == "walk" ? Time.time - began : entry.ClipT):0.00} s");
                        }
                    }
                }
                Physics.queriesHitBackfaces = back;
                Frames[phase] = Frames.TryGetValue(phase, out int f) ? f + 1 : 1;
                if (deepest > CarEntryRoute.OverlapLimitM) Over[phase] = Over.TryGetValue(phase, out int o) ? o + 1 : 1;
                Fingers();
            }

            /// <summary>The nearest skin of the hand to the handle's bar, while the take holds it.</summary>
            void Fingers()
            {
                var clip = entry.ClipTake != null ? VehicleClips.Get(entry.ClipTake) : null;
                var hold = clip?.holds?.FirstOrDefault(h => h.what == CarEntry.HandHandle && entry.ClipT >= h.from && entry.ClipT <= h.to);
                if (hold == null) return;
                var shape = VehicleClips.Set.Car(clip.car);
                var (node, closed) = groups.First(g => g.node.name == clip.doorNode);
                var toCar = closed * node.worldToLocalMatrix;
                string side = hold.hand == "L" ? "_l" : "_r";
                Vector3 centre = CarFrame.Point(shape.handle), half = new Vector3(shape.handleHalf[0], shape.handleHalf[1], shape.handleHalf[2]);
                if (hold.hand == "L") centre.x = -centre.x;
                float near = float.MaxValue;
                foreach (var s in skins)
                    for (int k = 0; k < s.Pick.Length; k++)
                    {
                        if (!s.Bone[k].EndsWith(side) || !new[] { "index", "middle", "ring", "pinky" }.Any(s.Bone[k].StartsWith)) continue;
                        Vector3 p = toCar.MultiplyPoint3x4(s.At[s.Pick[k]]) - centre;
                        near = Mathf.Min(near, (p - Vector3.Max(-half, Vector3.Min(half, p))).magnitude);
                    }
                FingerFrames++;
                FingerSum += near;
                if (near > FingerMax) { FingerMax = near; FingerAt = $"{entry.ClipT:0.00} s"; }
            }
        }

        GameObject floor, player, wall;
        PlayerCar car;

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureDeltaTime = 0f;
            if (car != null) { CarEntry.Unregister(car); if (car.Model != null) Object.Destroy(car.Model.gameObject); Object.Destroy(car.gameObject); }
            foreach (var o in new[] { player, floor, wall }) if (o != null) Object.Destroy(o);
            yield return null;
        }

        static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        static readonly string[] Cars = { "mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box" };
        static readonly string[] From = { "ahead", "behind", "beside", "lane" };

        /// <summary>Every car and seat once, in and out, the four starts in turn over them.</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator TheSkinStaysOutOfTheCarAndOnTheHandle([ValueSource(nameof(Cars))] string id, [Values(CarEntry.Driver, CarEntry.Passenger)] string seat) =>
            Entry(id, seat, From[(System.Array.IndexOf(Cars, id) + (seat == CarEntry.Driver ? 0 : 2)) % 4], true);

        /// <summary>Full, because 48 entries are minutes: the start changes the walk alone, and each start is among the twelve above.</summary>
        [UnityTest, Timeout(900000), Category("Full")]
        public IEnumerator TheSkinStaysOutOfTheCarFromEveryStart([ValueSource(nameof(Cars))] string id, [Values(CarEntry.Driver, CarEntry.Passenger)] string seat, [ValueSource(nameof(From))] string from) =>
            Entry(id, seat, from, from == "ahead"); // the way out is the same from every start

        IEnumerator Entry(string id, string seat, string from, bool andOut)
        {
            var start = CarEntryRoute.Starts.First(s => s.name == from);
            float side = seat == CarEntry.Driver ? 1f : -1f;
            Time.captureDeltaTime = 1f / 60f;
            floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(60f, 1f, 60f);
            car = PlayerCar.Spawn(id, Vector3.up * 0.1f, Quaternion.identity);
            car.AcceptInput = false;
            car.Parked = true;
            CarEntry.Register(car);
            yield return Wait(1.2f);
            Vector2 local = CarEntryRoute.StartAt(start, CarFrame.Point(CarEntryData.Car(id).Seat(seat).entry), car.Data.DimensionsM.x);
            Vector3 at = car.Model.TransformPoint(new Vector3(side * local.x, 0f, local.y));
            at.y = 0.02f;
            float yaw = -side * start.yaw;
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), at, Quaternion.Euler(0f, yaw, 0f));
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            var motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            motor.Teleport(at, yaw);
            var entry = player.AddComponent<CarEntry>();
            entry.readKeys = false;
            entry.measureOverlap = true;
            yield return Wait(0.5f);
            var watch = player.AddComponent<Watch>();
            watch.entry = entry;
            watch.car = car;
            watch.Build();

            entry.Press();
            watch.began = Time.time;
            yield return null;
            float end = Time.time + 20f;
            while (entry.State != CarEntry.Phase.Seated && entry.State != CarEntry.Phase.OnFoot && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            Assert.AreEqual(seat, entry.Log.EnterSeat);
            if (andOut)
            {
                yield return Wait(1f);
                if (seat == CarEntry.Passenger)
                {
                    var d = car.Model.TransformPoint(CarFrame.Point(CarEntryData.Car(id).Seat(CarEntry.Driver).exit));
                    wall = GameObject.CreatePrimitive(PrimitiveType.Cube); // something stands against the driver's door
                    wall.transform.position = new Vector3(d.x, 1f, d.z);
                    wall.transform.localScale = new Vector3(0.6f, 2f, 2f);
                    Physics.SyncTransforms();
                    yield return null;
                }
                entry.Press();
                yield return null;
                yield return null;
                Assert.AreEqual(CarEntry.Phase.Exiting, entry.State, entry.Message);
                Assert.AreEqual(seat, entry.Log.ExitSeat);
                end = Time.time + 12f;
                while (entry.State == CarEntry.Phase.Exiting && Time.time < end) yield return null;
                Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State);
            }

            var log = entry.Log;
            string name = $"{id} {seat} from {from}";
            var worst = watch.Worst.OrderByDescending(x => x.Value.m).ToArray();
            string frames = string.Join(", ", watch.Frames.Select(f => $"{f.Key} {f.Value} ({(watch.Over.TryGetValue(f.Key, out int o) ? o : 0)} over)"));
            TestContext.WriteLine($"[skin] {name}: deepest {(worst.Length > 0 ? worst[0].Value.m * 100f : 0f):0.0} cm; frames {frames}; fingers on the handle mean {watch.FingerSum / Mathf.Max(1, watch.FingerFrames) * 100f:0.0} max {watch.FingerMax * 100f:0.0} cm ({watch.FingerAt}); fingertip mean, worst hold {log.TipMaxM * 100f:0.0} cm; " +
                $"walk {log.ApproachSeconds:0.00} s, turn {log.ApproachTurnDeg:0} deg in {log.ApproachTurnSeconds:0.00} s, take starts {log.ApproachEndErrM * 100f:0.0} cm and {log.ApproachEndYawErrDeg:0.0} deg off; capsules on the walk {log.Walk.MaxM * 100f:0.0} cm {log.Walk.Bone} in {log.Walk.Part} at {log.Walk.T:0.00} s, enter {log.Enter.Overlap.MaxM * 100f:0.0}, exit {(log.Exit?.Overlap.MaxM ?? 0f) * 100f:0.0} cm");
            foreach (var w in worst.Take(6)) TestContext.WriteLine($"[skin]   {w.Key}: {w.Value.m * 100f:0.0} cm, {w.Value.at}");
            foreach (var h in log.Hands.Where(h => h.TipFrames > 0)) TestContext.WriteLine($"[skin]   {h.Clip} {h.Hand} {h.Contact}: fingertips mean {h.SumTipM / h.TipFrames * 100f:0.00} worst {h.MaxTipM * 100f:0.00} cm at {h.MaxTipT:0.00} s, {h.TipFrames} frames");
            Assert.IsFalse(log.ApproachTimedOut, name + ": the walk timed out");
            Assert.LessOrEqual(Mathf.Abs(log.ApproachEndYawErrDeg), CarEntryRoute.FacingLimitDeg, name + ": not facing the car when the take starts");
            if (worst.Length > 0) Assert.LessOrEqual(worst[0].Value.m, CarEntryRoute.OverlapLimitM, $"{name}: {worst[0].Key} in {worst[0].Value.at}");
            Assert.LessOrEqual(log.Walk.MaxM, CarEntryRoute.OverlapLimitM, $"{name}: {log.Walk.Bone} in {log.Walk.Part} on the walk");
            Assert.Greater(watch.FingerFrames, 5, name + ": frames on the handle");
            Assert.LessOrEqual(watch.FingerMax, FingerLimitM, $"{name}: fingers off the handle at {watch.FingerAt}");
            Assert.GreaterOrEqual(log.TipMaxM, 0f, name + ": fingertips not measured");
            Assert.LessOrEqual(log.TipMaxM, CarEntryRoute.TipLimitM, name + ": fingertips");
        }
    }
}
