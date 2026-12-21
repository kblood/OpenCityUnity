using System.Collections.Generic;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The pedestrian signal heads of every signalled junction (<see cref="PedestrianHeadLayout"/>: a pole at each end of each
    /// crossing, its head looking across at the people waiting): a red standing figure on DON'T WALK, a green walking figure on WALK,
    /// flashing on the clearance, as the junction's actuated phase shows the walkers along the crossing's axis (SignalState.WalkX /
    /// WalkZ). One renderer per head on the car material (<see cref="TrafficMeshes.PedestrianSignal"/>), written through the Renderer
    /// Shader User Value only when its lamp changes; the flashing is the shader's. Lit lamps glow by day and night on every tier.
    /// </summary>
    public sealed class PedestrianHeads
    {
        public const double ActiveMetres = 300;
        /// <summary>The post's body (m): the drawn pole is 4.5 cm in radius; a little more, so nobody's shoulder goes through it.</summary>
        public const float PostRadius = 0.08f;

        sealed class Junction
        {
            public string Id;
            public double X, Z;
            public readonly List<MeshRenderer>[] Heads = { new List<MeshRenderer>(), new List<MeshRenderer>() };
            public readonly WalkLamp[] Last = { (WalkLamp)(-1), (WalkLamp)(-1) };
        }

        readonly List<Junction> junctions = new List<Junction>();
        readonly Dictionary<string, Junction> byJunction = new Dictionary<string, Junction>();
        public int Heads { get; private set; }
        public int Junctions => junctions.Count;
        public int Changes { get; private set; }
        public Transform Root { get; private set; }

        /// <summary>Where the posts stand (JS frame).</summary>
        public IReadOnlyList<PedestrianHead> Placed { get; private set; } = System.Array.Empty<PedestrianHead>();

        /// <summary>Builds a head for each end of <paramref name="crossings"/> under a new child of <paramref name="parent"/>;
        /// <paramref name="room"/> as <see cref="PedestrianHeadLayout.Heads"/> takes it.</summary>
        public void Build(IEnumerable<SignalCrossing> crossings, Transform parent, System.Func<double, double, double> room = null)
        {
            Root = new GameObject("Pedestrian signals").transform;
            Root.SetParent(parent, false);
            var mesh = TrafficMeshes.PedestrianSignal();
            var material = TrafficMeshes.CarMaterial;
            var centres = new Dictionary<string, (double x, double z)>();
            var list = new List<SignalCrossing>(crossings);
            foreach (var c in list) centres[c.Junction] = (c.JunctionX, c.JunctionZ);
            Placed = PedestrianHeadLayout.Heads(list, room);
            foreach (var h in Placed)
            {
                if (!byJunction.TryGetValue(h.Junction, out var j))
                {
                    var centre = centres[h.Junction];
                    byJunction[h.Junction] = j = new Junction { Id = h.Junction, X = centre.x, Z = centre.z };
                    junctions.Add(j);
                }
                var go = new GameObject("Walk " + h.Junction + " " + h.Axis);
                go.transform.SetParent(Root, false);
                // JS frame to Unity: x mirrored
                go.transform.SetPositionAndRotation(OriginPosition(-h.X, GroundY, h.Z), Quaternion.LookRotation(new Vector3((float)-h.LookX, 0f, (float)h.LookZ), Vector3.up));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = material;
                r.shadowCastingMode = ShadowCastingMode.On;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                r.SetShaderUserValue(CarCatalog.PackWalk(WalkLamp.DontWalk));
                Post(go.transform);
                j.Heads[h.Axis == "x" ? 0 : 1].Add(r);
                Heads++;
            }
        }

        /// <summary>The post stops cars, bikes and the walking player, like the signal poles; on the trunks' layer, which the cameras and the
        /// ground and wheel rays leave out. It reaches 0.3 m below the pavement, so its round foot never reads as a step.</summary>
        static void Post(Transform head)
        {
            var post = new GameObject("Post") { layer = PhysicsLayers.StreetSolid };
            post.transform.SetParent(head, false);
            var c = post.AddComponent<CapsuleCollider>();
            const float below = PostRadius + 0.3f;
            c.radius = PostRadius;
            c.height = TrafficMeshes.PoleHeight + below;
            c.center = new Vector3(0f, (TrafficMeshes.PoleHeight - below) / 2f, 0f);
        }

        /// <summary>The pavement's height under the poles (m): the export's kerb height over the road at y 0.</summary>
        public static float GroundY = 0.15f;

        static Vector3 OriginPosition(double unityX, double y, double unityZ)
        {
            var o = FloatingOrigin.Active;
            return o != null ? o.ToEngine(unityX, y, unityZ) : new Vector3((float)unityX, (float)y, (float)unityZ);
        }

        /// <summary>Heads follow the phase of the junctions near the observer; the rest catch up when the observer comes near.</summary>
        public void Update(TrafficSystem traffic, double observerX, double observerZ)
        {
            double r2 = ActiveMetres * ActiveMetres;
            foreach (var j in junctions)
            {
                double dx = j.X - observerX, dz = j.Z - observerZ;
                if (dx * dx + dz * dz > r2) continue;
                if (traffic.Phase(j.Id) is SignalState phase) Apply(j, phase);
            }
        }

        /// <summary>Shows <paramref name="phase"/> on junction <paramref name="id"/>'s heads now; false for a junction without heads.</summary>
        public bool Apply(string id, SignalState phase)
        {
            if (!byJunction.TryGetValue(id, out var j)) return false;
            Apply(j, phase);
            return true;
        }

        void Apply(Junction j, SignalState phase)
        {
            for (int a = 0; a < 2; a++)
            {
                var lamp = SignalFaces.Walker(phase, a == 0 ? "x" : "z");
                if (lamp == j.Last[a]) continue;
                j.Last[a] = lamp;
                uint value = CarCatalog.PackWalk(lamp);
                foreach (var r in j.Heads[a]) if (r != null) r.SetShaderUserValue(value);
                Changes++;
            }
        }

        /// <summary>The heads' lamps for a note: "x=Walk(4) z=DontWalk(4)" (the axis the crossings are walked along, and how many heads).</summary>
        public string Describe(string id)
        {
            if (!byJunction.TryGetValue(id, out var j)) return "no pedestrian heads";
            return $"x={Shown(j, 0)}({j.Heads[0].Count}) z={Shown(j, 1)}({j.Heads[1].Count})";
        }

        static string Shown(Junction j, int a) => (int)j.Last[a] < 0 ? "-" : j.Last[a].ToString();

        /// <summary>What the heads of a junction walked along <paramref name="axis"/> show now (DontWalk before the first update).</summary>
        public WalkLamp Shown(string id, string axis) =>
            byJunction.TryGetValue(id, out var j) && (int)j.Last[axis == "x" ? 0 : 1] >= 0 ? j.Last[axis == "x" ? 0 : 1] : WalkLamp.DontWalk;

        /// <summary>Every head of a junction with its renderer (for tests and the smoke checks).</summary>
        public List<(string axis, MeshRenderer renderer)> HeadsOf(string id)
        {
            var list = new List<(string, MeshRenderer)>();
            if (!byJunction.TryGetValue(id, out var j)) return list;
            for (int a = 0; a < 2; a++) foreach (var r in j.Heads[a]) list.Add((a == 0 ? "x" : "z", r));
            return list;
        }
    }
}
