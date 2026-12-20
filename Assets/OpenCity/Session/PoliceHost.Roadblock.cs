using System;
using System.Collections.Generic;
using GameSystems.Police;
using GameSystems.Traffic;
using GameSystems.Vehicles;
using GameSystems.Wanted;
using OpenCity.CityData;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.Rendering;
using CarCatalog = OpenCity.Traffic.CarCatalog;
using TrafficCar = GameSystems.Traffic.TrafficCar;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane police-escalation (BACKLOG 56): from three stars the police close the road ahead of where they believe he is heading. The
    /// planner (GameSystems.Police <see cref="RoadblockPlanner"/>) walks the lane graph from the wanted level's last-seen position along its
    /// believed heading (never his true place) and picks a narrow stretch 95-165 m on; two police SUVs park across it, turned 68 degrees
    /// off the road (three at four stars, the middle one a heavy box van), officers posted behind them, and a spike strip lies 14 m before
    /// them across his lanes. The cars are traffic cars of role "roadblock": they stand, close their lanes to routing (traffic goes round)
    /// and get the traffic's collision proxies. The posted officers hold their post facing the road until he is near or stopped, then
    /// act by the stars like any other officer (aim and fire from cover at three). A wheel on the strip bursts its tyre (<see cref="CarTyres"/>).
    /// The block comes down once he is believed past it, the stars drop under three, or it was never reached in two minutes, each only
    /// out of his sight (80 m off); the next may follow 20 s later.
    /// </summary>
    public sealed partial class PoliceHost
    {
        public sealed partial class Officer
        {
            /// <summary>Posted at a roadblock: holds <see cref="PostAt"/> facing <see cref="PostYaw"/> (never sent back to a car).</summary>
            public bool Post;
            public Vector3 PostAt;
            public float PostYaw;
        }

        /// <summary>A roadblock standing in the street.</summary>
        public sealed class Roadblock
        {
            public int Id;
            public RoadblockPlan Plan;
            public readonly List<string> Cars = new List<string>();
            public string HeavyId;
            public readonly List<Officer> Posts = new List<Officer>();
            public GameObject Spikes, Van;
            /// <summary>The lanes this block closed to routing (every lane across the road that was open), opened again when it comes down.</summary>
            public readonly List<string> Closed = new List<string>();
            public float At;
            /// <summary>He is believed past it, or the stars dropped: it comes down once he is far enough.</summary>
            public bool Done;
            public string Why;
        }

        /// <summary>A posted officer holds his post while the player is farther than this (m), or drives faster than <see cref="PostLeaveSpeed"/>.</summary>
        public const float PostHold = 22f, PostLeaveSpeed = 4f;
        /// <summary>A block comes down only this far from the player (m): he never sees it vanish.</summary>
        public const float BlockGoneAt = 80f;
        /// <summary>A block never goes up within this of the player (m), nor in the camera's frame: he never sees it appear.</summary>
        public const float BlockNotWithin = 45f;
        /// <summary>A posted officer this close to the player when the block comes down stays on as an ordinary officer.</summary>
        public const float PostKeptWithin = 60f;

        public Roadblock Block { get; private set; }
        public int Roadblocks { get; private set; }
        public int SpikeHits { get; private set; }
        int blocks;
        float blockAfter;
        static readonly Dictionary<Color, Material> paints = new Dictionary<Color, Material>();

        /// <summary>The roadblock each frame: set one up from three stars, catch the player's wheels on its strip, take it down once done.</summary>
        void RoadblockStep(int stars, PlayerCar car, Vector3 me)
        {
            if (Runner == null || Runner.Traffic == null) return;
            if (Block == null)
            {
                if (stars < RoadblockRules.FromStars || Busting || Time.time < blockAfter) return;
                if (RaiseRoadblock(stars) == null) blockAfter = Time.time + 3f; // no site ahead (a junction, an alley): look again soon
                return;
            }
            var b = Block;
            SpikeStep();
            Flash(b);
            if (!b.Done)
            {
                if (stars < RoadblockRules.FromStars) { b.Done = true; b.Why = "stars"; }
                else if (Time.time - b.At > RoadblockRules.Lifetime) { b.Done = true; b.Why = "expired"; }
                else if (Crime.Level.TryLastSeen(out var seen) && b.Plan.Past(seen.X, seen.Z) > RoadblockRules.PassedBy) { b.Done = true; b.Why = "passed"; }
            }
            if (!b.Done) return;
            var js = CrimeReporter.Js(me);
            double dx = js.X - b.Plan.X, dz = js.Z - b.Plan.Z;
            if (dx * dx + dz * dz >= BlockGoneAt * BlockGoneAt) ClearRoadblock(b.Why);
        }

        /// <summary>
        /// A roadblock ahead of where the police believe the player is heading (the wanted level's last-seen position and heading; null when
        /// they have neither, or the road ahead has no site within <paramref name="aheadMin"/>-<paramref name="aheadMax"/> m, or the site is in
        /// his sight unless <paramref name="inSight"/>: the tests and the smoke stage one where it can be looked at).
        /// </summary>
        public Roadblock RaiseRoadblock(int stars, double aheadMin = RoadblockRules.AheadMin, double aheadMax = RoadblockRules.AheadMax, bool inSight = false)
        {
            if (Block != null || Runner == null || Runner.Traffic == null || Crime == null) return null;
            if (!Crime.Level.TryLastSeen(out var seen) || !Crime.Level.Heading.HasValue) return null;
            var traffic = Runner.Traffic;
            var plan = RoadblockPlanner.Plan(traffic.Network, seen.X, seen.Z, Crime.Level.Heading.Value, stars, aheadMin, aheadMax);
            if (plan == null) return null;
            // the police chose the site from what they believe; where it may go up is a matter of what he can see: not on top of him, not in
            // frame (the cars, a van collider and officers appearing out of nothing, or a van box spawned through his car)
            if (!inSight && Motor != null && !Unseen(plan))
            {
                Debug.Log(FormattableString.Invariant($"[police] roadblock site at ({plan.X:0.0}, {plan.Z:0.0}) in his sight, not raised"));
                return null;
            }
            var b = new Roadblock { Id = ++blocks, Plan = plan, At = Time.time };
            Runner.Hidden ??= c => Block != null && c.Id == Block.HeavyId;
            // the civilians standing where the cars and the strip go drive on elsewhere
            var clear = new List<string>();
            foreach (var c in traffic.Cars)
            {
                if (c.Role != "civilian") continue;
                bool near = Near(c.Pose.X, c.Pose.Z, plan.X, plan.Z, 14) || plan.HasSpikes && Near(c.Pose.X, c.Pose.Z, plan.Spikes.X, plan.Spikes.Z, 8);
                foreach (var spot in plan.Cars) near |= Near(c.Pose.X, c.Pose.Z, spot.X, spot.Z, 7);
                if (near) clear.Add(c.Id);
            }
            foreach (string id in clear) traffic.Remove(id, "roadblock");
            string model = CarCatalog.Models[CarCatalog.PoliceModel];
            for (int i = 0; i < plan.Cars.Count; i++)
            {
                var spot = plan.Cars[i];
                string id = spot.Heavy ? $"roadblock-heavy-{b.Id}" : $"roadblock-{b.Id}-{i}";
                // the lanes are closed below, once every car stands: a car spawned on a closed lane is refused, and two cars often share one
                var c = traffic.Spawn(spot.Lane, spot.S, new SpawnOptions
                {
                    Role = "roadblock", Id = id, ModelId = model, Lateral = spot.Lateral, YawOffset = spot.YawOffset, CloseLane = false, Speed = 0,
                });
                if (c == null) continue;
                b.Cars.Add(c.Id);
                if (spot.Heavy) { b.HeavyId = c.Id; b.Van = BoxVan(c); }
            }
            // every lane across the road closed to routing, not only those the cars stand on (they cover it all)
            foreach (string lane in plan.Lanes)
                if (!traffic.Network.IsClosed(lane)) { traffic.Network.SetClosed(lane); b.Closed.Add(lane); }
            if (plan.HasSpikes) b.Spikes = SpikeStripObject(plan.Spikes);
            int posts = Math.Min(plan.Posts.Count, WantedQuality.Of(Tier).Officers <= 2 ? 1 : plan.Posts.Count);
            for (int i = 0; i < posts; i++)
            {
                var post = plan.Posts[i];
                var o = PutOut(null, Engine(post.X, post.Z, plan.Y), CityPlacement.YawDegrees(post.Yaw));
                o.Post = true;
                o.PostAt = o.At;
                o.PostYaw = o.Yaw;
                b.Posts.Add(o);
            }
            Block = b;
            Roadblocks++;
            Debug.Log(FormattableString.Invariant($"[police] roadblock {b.Id}: {plan} ({b.Posts.Count} officer(s) posted), believed at ({seen.X:0.0}, {seen.Z:0.0})"));
            return b;
        }

        static bool Near(double ax, double az, double bx, double bz, double r) => (ax - bx) * (ax - bx) + (az - bz) * (az - bz) < r * r;

        /// <summary>None of the block's spots (cars, strip, posts) is within <see cref="BlockNotWithin"/> m of him or in the camera's frame.</summary>
        bool Unseen(RoadblockPlan plan)
        {
            var me = CrimeReporter.Js(Motor.transform.position);
            bool Clear(double x, double z) => !Near(x, z, me.X, me.Z, BlockNotWithin) && !InView(x, z);
            if (!Clear(plan.X, plan.Z)) return false;
            foreach (var c in plan.Cars) if (!Clear(c.X, c.Z)) return false;
            foreach (var o in plan.Posts) if (!Clear(o.X, o.Z)) return false;
            return !plan.HasSpikes || Clear(plan.Spikes.X, plan.Spikes.Z);
        }

        /// <summary>The block taken down at once: its cars, strip, van and posted officers gone, the lanes open again.</summary>
        public void ClearRoadblock(string why = "cleared")
        {
            var b = Block;
            if (b == null) return;
            Block = null;
            blockAfter = Time.time + (float)RoadblockRules.Cooldown;
            var traffic = Runner != null ? Runner.Traffic : null;
            if (traffic != null)
            {
                foreach (string id in b.Cars) traffic.Remove(id, "roadblock-" + why);
                foreach (string lane in b.Closed) traffic.Network.SetClosed(lane, false);
            }
            // a posted officer who left his post after the player stays on as an ordinary officer (he would vanish before his eyes);
            // the rest, back behind the block 80 m off, go with it
            Vector3 me = Motor != null ? Motor.transform.position : Vector3.zero;
            foreach (var o in b.Posts)
            {
                if (!Officers.Contains(o)) continue;
                o.Post = false;
                Vector3 to = o.At - me;
                to.y = 0f;
                Vector3 off = o.At - o.PostAt;
                off.y = 0f;
                bool left = off.magnitude > 3f;
                if (Motor == null || why == "stand-down" || why == "gone" || !left || to.magnitude > PostKeptWithin) Dismiss(o);
            }
            if (b.Spikes != null)
            {
                var filter = b.Spikes.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null) Destroy(filter.sharedMesh);
                Destroy(b.Spikes);
            }
            if (b.Van != null) Destroy(b.Van);
            Debug.Log($"[police] roadblock {b.Id} down ({why})");
        }

        /// <summary>The strip under the player cars (his, or one he left rolling); the smoke calls it while the police are held off.</summary>
        public void SpikeStep()
        {
            if (Block == null || !Block.Plan.HasSpikes) return;
            foreach (var any in PlayerCar.Active) SpikeCheck(any);
        }

        /// <summary>Each wheel of a player car (driven or left rolling) on the strip bursts its tyre.</summary>
        void SpikeCheck(PlayerCar car)
        {
            var tyres = car.Tyres;
            if (tyres == null) return;
            var strip = Block.Plan.Spikes;
            if (car.Model == null) return;
            var middle = CrimeReporter.Js(car.Model.position);
            if (!Near(middle.X, middle.Z, strip.X, strip.Z, strip.Length / 2 + 5)) return;
            // a fast car moves farther than the strip is deep in a frame: half a frame's travel of slack either side
            double margin = Math.Max(0.15, (car.Rig != null && car.Rig.Body != null ? car.Rig.Body.linearVelocity.magnitude : 0f) * Time.deltaTime * 0.6);
            for (int i = 0; i < 4; i++)
            {
                var state = tyres.Condition(i);
                if (state != TireCondition.Intact && state != TireCondition.Punctured) continue;
                var at = CrimeReporter.Js(tyres.Contact(i));
                if (!strip.Covers(at.X, at.Z, margin)) continue;
                tyres.Spiked(i);
                SpikeHits++;
                Debug.Log(FormattableString.Invariant($"[police] spike strip burst the {"FL FR RL RR".Split(' ')[i]} tyre of {car.Data.Id}"));
            }
        }

        /// <summary>A posted officer not yet sure who comes holds his post, facing the road.</summary>
        void HoldPost(Officer o, float dt)
        {
            Vector3 to = o.PostAt - o.At;
            to.y = 0f;
            float moved = 0f;
            o.Pace = Vector3.zero;
            if (to.magnitude > 0.4f && dt > 0f)
            {
                float step = Mathf.Min((float)PoliceRules.OfficerSpeed * 0.6f * dt, to.magnitude);
                Vector3 next = o.At + to.normalized * step;
                moved = step;
                o.At = Grounded(next);
                o.Pace = to.normalized * (step / dt);
            }
            o.Yaw = Mathf.MoveTowardsAngle(o.Yaw, o.PostYaw + Mathf.Sin(Time.time * 0.7f + o.Id) * 20f, 180f * dt);
            o.Body.transform.SetPositionAndRotation(o.At, Quaternion.Euler(0f, o.Yaw, 0f));
            if (o.Anim != null) o.Anim.SetFloat(SpeedId, dt > 0f ? moved / dt : 0f);
        }

        /// <summary>The floating origin moved: the posts with it (the strip and the van are scene roots, which FloatingOrigin moves itself).</summary>
        void ShiftBlock(Vector3 delta)
        {
            if (Block == null) return;
            foreach (var o in Block.Posts) o.PostAt += delta;
        }

        // ---- the strip and the van ------------------------------------------------------------------------------------------------

        /// <summary>The strip: a yellow band with two rows of steel teeth, lying across the lanes (no shadow, one draw per material).</summary>
        GameObject SpikeStripObject(SpikeStrip strip)
        {
            var go = new GameObject("Spike strip");
            Vector3 at = Grounded(Engine(strip.X, strip.Z, strip.Y));
            go.transform.SetPositionAndRotation(at + Vector3.up * 0.005f, Quaternion.Euler(0f, CityPlacement.YawDegrees(strip.Yaw), 0f));
            go.AddComponent<MeshFilter>().sharedMesh = SpikeMesh((float)strip.Length, (float)strip.Depth);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = new[] { Paint(new Color(0.86f, 0.62f, 0.08f)), Paint(new Color(0.72f, 0.74f, 0.76f), 0.8f) };
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return go;
        }

        /// <summary>A strip <paramref name="length"/> m across (local x) and <paramref name="depth"/> m along (local z): band, then teeth.</summary>
        public static Mesh SpikeMesh(float length, float depth)
        {
            var v = new List<Vector3>();
            var band = new List<int>();
            var teeth = new List<int>();
            float hx = length / 2f, hz = depth / 2f, h = 0.035f;
            // the band: a low box (top and four sides)
            Box(v, band, new Vector3(-hx, 0f, -hz), new Vector3(hx, h, hz));
            // two rows of four-sided teeth every 0.16 m
            const float pitch = 0.16f, b = 0.035f, tall = 0.075f;
            for (float x = -hx + pitch / 2f; x < hx; x += pitch)
                for (int row = -1; row <= 1; row += 2)
                {
                    float z = row * hz * 0.45f + (row > 0 ? pitch * 0.25f : 0f);
                    Vector3 tip = new Vector3(x, h + tall, z);
                    Vector3 a0 = new Vector3(x - b, h, z - b), a1 = new Vector3(x + b, h, z - b), a2 = new Vector3(x + b, h, z + b), a3 = new Vector3(x - b, h, z + b);
                    Tri(v, teeth, a0, tip, a1);
                    Tri(v, teeth, a1, tip, a2);
                    Tri(v, teeth, a2, tip, a3);
                    Tri(v, teeth, a3, tip, a0);
                }
            var mesh = new Mesh { name = "Spike strip" };
            mesh.SetVertices(v);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(band, 0);
            mesh.SetTriangles(teeth, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static void Tri(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c)
        {
            int n = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            t.Add(n); t.Add(n + 1); t.Add(n + 2);
        }

        static void Box(List<Vector3> v, List<int> t, Vector3 lo, Vector3 hi)
        {
            Vector3 p000 = lo, p100 = new Vector3(hi.x, lo.y, lo.z), p010 = new Vector3(lo.x, hi.y, lo.z), p110 = new Vector3(hi.x, hi.y, lo.z);
            Vector3 p001 = new Vector3(lo.x, lo.y, hi.z), p101 = new Vector3(hi.x, lo.y, hi.z), p011 = new Vector3(lo.x, hi.y, hi.z), p111 = hi;
            Quad(v, t, p010, p011, p111, p110); // top
            Quad(v, t, p000, p010, p110, p100); // -z
            Quad(v, t, p101, p111, p011, p001); // +z
            Quad(v, t, p001, p011, p010, p000); // -x
            Quad(v, t, p100, p110, p111, p101); // +x
        }

        static void Quad(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Tri(v, t, a, b, c);
            Tri(v, t, a, c, d);
        }

        /// <summary>
        /// The heavy vehicle of a four-star block: no truck model exists, so a box van (5.6 m, navy with a white band and a light bar; generic
        /// markings) stands where its traffic car is, which the runner does not draw. A kinematic box on the vehicle layer stops cars.
        /// </summary>
        GameObject BoxVan(TrafficCar c)
        {
            var root = new GameObject("Roadblock van " + c.Id) { layer = PhysicsLayers.Vehicle };
            var pose = c.Pose;
            Vector3 at = Grounded(Engine(pose.X, pose.Z, pose.HasY ? pose.Y : (double?)null));
            root.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, CityPlacement.YawDegrees(pose.Yaw), 0f));
            var box = root.AddComponent<BoxCollider>();
            box.size = new Vector3(2.2f, 2.7f, 5.7f);
            box.center = new Vector3(0f, 1.35f, 0f);
            var body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            Color navy = new Color(0.10f, 0.15f, 0.25f), white = new Color(0.92f, 0.93f, 0.95f), glass = new Color(0.06f, 0.08f, 0.1f), tyre = new Color(0.05f, 0.05f, 0.05f);
            Part(root, PrimitiveType.Cube, new Vector3(0f, 1.6f, -0.7f), new Vector3(2.16f, 2.2f, 4.1f), navy, 0.35f);      // the box
            Part(root, PrimitiveType.Cube, new Vector3(0f, 1.25f, 2.05f), new Vector3(2.04f, 1.5f, 1.5f), navy, 0.45f);      // the cab
            Part(root, PrimitiveType.Cube, new Vector3(0f, 1.45f, -0.7f), new Vector3(2.18f, 0.32f, 4.12f), white, 0.4f);    // the band
            Part(root, PrimitiveType.Cube, new Vector3(0f, 1.6f, 2.0f), new Vector3(2.06f, 0.18f, 1.42f), white, 0.4f);      // the cab band
            Part(root, PrimitiveType.Cube, new Vector3(0f, 1.72f, 2.79f), new Vector3(1.86f, 0.62f, 0.04f), glass, 0.9f);    // the windscreen
            Part(root, PrimitiveType.Cube, new Vector3(0f, 0.42f, 0.6f), new Vector3(1.9f, 0.3f, 5.4f), glass, 0.2f);        // the chassis
            foreach (var w in new[] { new Vector3(0.93f, 0.42f, 1.85f), new Vector3(-0.93f, 0.42f, 1.85f), new Vector3(0.93f, 0.42f, -1.75f), new Vector3(-0.93f, 0.42f, -1.75f) })
            {
                var wheel = Part(root, PrimitiveType.Cylinder, w, new Vector3(0.84f, 0.14f, 0.84f), tyre, 0.1f);
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
            var red = Part(root, PrimitiveType.Cube, new Vector3(0.36f, 2.06f, 2.0f), new Vector3(0.62f, 0.13f, 0.28f), new Color(0.9f, 0.08f, 0.06f), 0.6f);
            var blue = Part(root, PrimitiveType.Cube, new Vector3(-0.36f, 2.06f, 2.0f), new Vector3(0.62f, 0.13f, 0.28f), new Color(0.08f, 0.22f, 0.95f), 0.6f);
            red.name = "Bar red";
            blue.name = "Bar blue";
            return root;
        }

        static GameObject Part(GameObject root, PrimitiveType shape, Vector3 at, Vector3 size, Color color, float smooth)
        {
            var part = GameObject.CreatePrimitive(shape);
            Destroy(part.GetComponent<Collider>());
            part.layer = PhysicsLayers.Vehicle;
            part.transform.SetParent(root.transform, false);
            part.transform.localPosition = at;
            part.transform.localScale = size;
            var r = part.GetComponent<MeshRenderer>();
            r.sharedMaterial = Paint(color, smooth);
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return part;
        }

        /// <summary>The van's light bar flashes red and blue (the lit half bright, the other dim), as the cars' bars do.</summary>
        void Flash(Roadblock b)
        {
            if (b.Van == null) return;
            bool phase = Mathf.Repeat(Time.time * 2.6f, 1f) < 0.5f;
            var red = b.Van.transform.Find("Bar red");
            var blue = b.Van.transform.Find("Bar blue");
            if (red != null) red.localScale = new Vector3(0.62f, phase ? 0.16f : 0.1f, 0.28f);
            if (blue != null) blue.localScale = new Vector3(0.62f, phase ? 0.1f : 0.16f, 0.28f);
            SetLit(red, phase);
            SetLit(blue, !phase);
        }

        static MaterialPropertyBlock barBlock; // made on first use: Unity objects may not be made in a MonoBehaviour's type initializer
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        static void SetLit(Transform part, bool lit)
        {
            if (part == null) return;
            var r = part.GetComponent<Renderer>();
            var c = r.sharedMaterial.HasProperty("_BaseColor") ? r.sharedMaterial.GetColor("_BaseColor") : Color.white;
            barBlock ??= new MaterialPropertyBlock();
            r.GetPropertyBlock(barBlock);
            barBlock.SetColor(EmissionId, lit ? c * 4f : Color.black);
            r.SetPropertyBlock(barBlock);
        }

        /// <summary>A lit paint (the ammo box's URP Lit material, which every build carries), one per colour.</summary>
        internal static Material Paint(Color color, float smooth = 0.4f)
        {
            if (paints.TryGetValue(color, out var m) && m != null) return m;
            var source = Resources.Load<Material>("OpenCityWeapons/AmmoBox");
            m = source != null ? new Material(source) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.name = "Police paint " + ColorUtility.ToHtmlStringRGB(color);
            m.mainTexture = null;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
            if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", null);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            m.EnableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.black);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            paints[color] = m;
            return m;
        }
    }
}
