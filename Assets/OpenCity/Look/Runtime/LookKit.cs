using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using OpenCity.Tiers;

namespace OpenCity.Look
{
    /// <summary>The look kit's materials (Resources/OpenCityLook/Materials, every one a look Shader Graph).</summary>
    public sealed class KitMaterials
    {
        public Material Wall, Glass, ClearGlass, Ground, Painted, Sign, Pool, MarkingWhite, MarkingYellow, TreeBark, TreeLeaves, Clouds, Rain;
        public Material FarMass, FarLand, Water, FarLights;
        public string Problem;

        public static KitMaterials Load()
        {
            var m = new KitMaterials();
            Material Get(string name)
            {
                var mat = Resources.Load<Material>("OpenCityLook/Materials/" + name);
                if (mat == null) m.Problem = (m.Problem == null ? "" : m.Problem + "; ") + $"material {name} missing";
                return mat;
            }
            m.Wall = Get("Wall"); m.Glass = Get("Glass"); m.ClearGlass = Get("ClearGlass"); m.Ground = Get("Ground"); m.Painted = Get("Painted"); m.Sign = Get("Sign"); m.Pool = Get("Pool");
            m.MarkingWhite = Get("MarkingWhite"); m.MarkingYellow = Get("MarkingYellow");
            m.TreeBark = Get("TreeBark"); m.TreeLeaves = Get("TreeLeaves");
            m.Clouds = Get("Clouds"); m.Rain = Get("Rain");
            m.FarMass = Get("FarMass"); m.FarLand = Get("FarLand"); m.Water = Get("Water"); m.FarLights = Get("FarLights");
            return m;
        }
    }

    /// <summary>What the kit built: per archetype, per mesh kind, and the totals the coverage test and the smoke report.</summary>
    public sealed class KitReport
    {
        public readonly Dictionary<string, int> SitesByArchetype = new Dictionary<string, int>();
        public readonly Dictionary<string, int> VerticesByKind = new Dictionary<string, int>();
        public int Renderers, Decals, Vertices;

        public void Add(string kind, int vertices)
        {
            VerticesByKind.TryGetValue(kind, out int v);
            VerticesByKind[kind] = v + vertices;
            Vertices += vertices;
        }
    }

    /// <summary>
    /// The building kit: real-size site meshes from the browser's descriptors (boxes with their facade spec, glass panes with
    /// their room spec, details, lit panels, sign faces, doors and light pools), one mesh per site and material. Every
    /// archetype is built by the same descriptor path, so a new archetype needs no new kit pieces, only descriptors. Lit
    /// parts carry their light group (<see cref="LightGroups"/>) in UV2.x as index + 1, so business hours and darkness light
    /// them in the shader.
    /// </summary>
    public static class BuildingKit
    {
        // Face kinds for SG_FacadeWall's Info.x.
        const float Side = 0f, Top = 1f, Bottom = 2f;
        // The browser's site glass (game/buildings/view.js): opacity 0.42, metalness 0.35; glass doors 0.38 and 0.3.
        public const float GlassOpacity = 0.42f, GlassMetal = 0.35f, DoorGlassOpacity = 0.38f, DoorGlassMetal = 0.3f;
        // The indoor fill a detail in a lit room takes after dark (view.js indoorMaterial fill) and the lit panels' gain.
        public const float IndoorFill = 0.42f, PanelGain = 2.4f, SignGain = 1.7f;

        // A pane's glass is the face pair across its thinnest side (0 x, 1 y, 2 z); the other faces are frame.
        static readonly KitMesh.FaceHook[] PaneHooks =
        {
            (ref KitMesh.Face face) => face.Color.a = face.Index / 2 == 0 ? 1f : 0f,
            (ref KitMesh.Face face) => face.Color.a = face.Index / 2 == 1 ? 1f : 0f,
            (ref KitMesh.Face face) => face.Color.a = face.Index / 2 == 2 ? 1f : 0f,
        };

        public static Color Linear(float hex)
        {
            int c = (int)hex;
            return new Color(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f, 1f).linear;
        }

        /// <summary>Facade boxes (sites' boxes and the free-standing structures share the row layout) into a wall mesh.</summary>
        public static void Boxes(KitMesh wall, Rows rows) => Boxes(wall, rows, 0, rows.Count);

        /// <summary>Rows <paramref name="from"/> to <paramref name="to"/> (exclusive) of <see cref="Boxes(KitMesh, Rows)"/>.</summary>
        public static void Boxes(KitMesh wall, Rows rows, int from, int to)
        {
            int x = rows.Field("x"), w = rows.Field("width"), yaw = rows.Field("yaw"), pitch = rows.Field("pitch"), colour = rows.Field("colour");
            int flags = rows.Field("flags"), layer = rows.Field("layer"), roof = rows.Field("roof"), seed = rows.Field("seed"), wear = rows.Field("wear");
            for (int i = from; i < Mathf.Min(to, rows.Count); i++)
            {
                if (((int)rows[i, flags] & 2) != 0) continue; // hidden: a collider only
                var centre = new Vector3(rows[i, x], rows[i, x + 1], rows[i, x + 2]);
                var size = new Vector3(rows[i, w], rows[i, w + 1], rows[i, w + 2]);
                var uv1 = new Vector4(rows[i, layer] + 1f, rows[i, roof] + 1f, rows[i, seed], rows[i, wear]);
                wall.Box(centre, size, rows[i, yaw], rows[i, pitch], uv1, Vector4.zero, Linear(rows[i, colour]),
                    (ref KitMesh.Face f) => f.Uv2.x = f.Top ? Top : f.Bottom ? Bottom : Side);
            }
        }

        /// <summary>Rows of a site's boxes and panes built in one dressing step (a city tile dresses over frames).</summary>
        public const int StepRows = 320;

        public static void Site(LookStub stub, LookStub.Site site, KitMaterials mats, Transform parent, KitReport report)
        {
            foreach (var _ in SiteSteps(stub, site, mats, parent, report)) { }
        }

        /// <summary>
        /// <see cref="Site"/> in steps short enough to run between frames: it yields (the part done) after every
        /// <see cref="StepRows"/> boxes or panes, every <see cref="KitMesh.StepVertices"/> vertices of a mesh it packs, and
        /// each mesh it adds. The site's object exists from the first step and gains its renderers as they are built, so the
        /// caller keeps <paramref name="parent"/> inactive until the last.
        /// </summary>
        /// <summary>
        /// A lit panel's class for SG_Painted (Light.z) from its light group's kind: 1 a water panel (a pool's group: the
        /// browser reads a house pool through its screen cage, a dim grey-cyan, not a cyan lamp), 2 a fuel forecourt's canopy
        /// downlights (the canopy kind on a gas station; the browser's canopy reads far dimmer than its 2.4 panel gain), 0 the rest.
        /// </summary>
        public static float PanelClass(LookStub stub, string archetype, float light)
        {
            int g = (int)light - 1;
            var fields = stub.fields?.groups;
            if (g < 0 || fields == null || stub.groups == null || stub.lightKinds == null) return 0f;
            int width = fields.Length, k = System.Array.IndexOf(fields, "kind");
            if (k < 0 || (g + 1) * width > stub.groups.Length) return 0f;
            int kind = (int)stub.groups[g * width + k];
            if (kind < 0 || kind >= stub.lightKinds.Length) return 0f;
            string name = stub.lightKinds[kind].name;
            if (name == "pool") return 1f;
            if (name == "canopy" && archetype == "gas-station-real") return 2f;
            return 0f;
        }

        public static IEnumerable<string> SiteSteps(LookStub stub, LookStub.Site site, KitMaterials mats, Transform parent, KitReport report)
        {
            var f = stub.fields;
            var root = new GameObject($"site {site.id} ({site.archetype})").transform;
            root.SetParent(parent, false);

            var wall = new KitMesh();
            var boxes = new Rows(site.boxes, f.boxes);
            for (int from = 0; from < boxes.Count; from += StepRows)
            {
                Boxes(wall, boxes, from, from + StepRows);
                yield return "walls";
            }
            foreach (var _ in AddSteps(root, "walls", wall, mats.Wall, ShadowCastingMode.On, report, "wall", new KitMesh.Built())) yield return "walls mesh";
            yield return "walls mesh";

            var glass = new KitMesh();
            var clear = new KitMesh();
            var g = new Rows(site.glass, f.glass);
            int gx = g.Field("x"), gw = g.Field("width"), gyaw = g.Field("yaw"), gcol = g.Field("colour"), kind = g.Field("kind"), roomW = g.Field("roomWidth");
            int roomH = g.Field("roomHeight"), sill = g.Field("sill"), depth = g.Field("depthRoom"), lit = g.Field("lit"), gseed = g.Field("seed"), gflags = g.Field("flags"), level = g.Field("level");
            int glight = g.Field("light");
            for (int i = 0; i < g.Count; i++)
            {
                if (i > 0 && i % StepRows == 0) yield return "glass";
                var centre = new Vector3(g[i, gx], g[i, gx + 1], g[i, gx + 2]);
                var size = new Vector3(g[i, gw], g[i, gw + 1], g[i, gw + 2]);
                if (g[i, kind] < 0f)
                {
                    // See-through glass: the browser's tint and opacity, a metallic sheen, and the warm glow of its light group.
                    var tint = Linear(g[i, gcol]);
                    tint.a = GlassOpacity;
                    clear.Box(centre, size, g[i, gyaw], 0f, Vector4.zero, new Vector4(g[i, glight], g[i, level], GlassMetal, 0f), tint, null, true);
                    continue;
                }
                // The face across the pane's thinnest side is glass, the edges are frame (SG_FacadeGlass reads colour.a).
                int thin = size.x < size.y && size.x < size.z ? 0 : size.y < size.z ? 1 : 2;
                var pane = new Vector4(g[i, kind] + 1f, g[i, gseed], g[i, gflags], g[i, lit]);
                var room = new Vector4(Mathf.Max(g[i, roomW], 0.5f), Mathf.Max(g[i, roomH], 0.5f), g[i, sill], Mathf.Max(g[i, depth], 1f));
                glass.Box(centre, size, g[i, gyaw], 0f, pane, room, new Color(0f, 0f, 0f, 0f), PaneHooks[thin], true);
            }
            if (g.Count > 0) yield return "glass";
            foreach (var _ in AddSteps(root, "glass", glass, mats.Glass, ShadowCastingMode.On, report, "glass", new KitMesh.Built())) yield return "glass mesh";
            if (glass.VertexCount > 0) yield return "glass mesh";

            var painted = new KitMesh();
            var d = new Rows(site.details, f.details);
            int dx = d.Field("x"), dw = d.Field("width"), dyaw = d.Field("yaw"), dpitch = d.Field("pitch"), dcol = d.Field("colour"), dlight = d.Field("light");
            for (int i = 0; i < d.Count; i++)
            {
                if (i > 0 && i % StepRows == 0) yield return "details";
                painted.Box(new Vector3(d[i, dx], d[i, dx + 1], d[i, dx + 2]), new Vector3(d[i, dw], d[i, dw + 1], d[i, dw + 2]), d[i, dyaw], d[i, dpitch],
                    new Vector4(0.7f, 0f, 0f, 0f), new Vector4(d[i, dlight], d[i, dlight] > 0.5f ? IndoorFill : 0f, 0f, 0f), Linear(d[i, dcol]));
            }
            var l = new Rows(site.lit, f.lit);
            int lx = l.Field("x"), lw = l.Field("width"), lyaw = l.Field("yaw"), lcol = l.Field("colour"), llevel = l.Field("level"), llight = l.Field("light");
            // A lit panel glows by its group (level x share x 2.4); one with no group never lights, as in the browser. Its class
            // (Light.z, PanelClass) picks the water panels and the fuel canopies' downlights out for their own calibration.
            for (int i = 0; i < l.Count; i++)
                painted.Box(new Vector3(l[i, lx], l[i, lx + 1], l[i, lx + 2]), new Vector3(l[i, lw], l[i, lw + 1], l[i, lw + 2]), l[i, lyaw], 0f,
                    new Vector4(0.6f, 0f, l[i, llight] > 0.5f ? l[i, llevel] : 0f, PanelGain),
                    new Vector4(l[i, llight], 0f, PanelClass(stub, site.archetype, l[i, llight]), 0f), Linear(l[i, lcol]));
            // Signs: as the browser draws them, a face on the sign's street side 6 mm proud of its box carrying the lettering
            // from the sign atlas (SG_Sign), glowing by the sign's light group. Single-sided, so from inside a shop a sign is
            // never a dark board; a sign with no atlas rectangle keeps a plain panel in its background colour.
            var signFaces = new KitMesh();
            var s = new Rows(site.signs, f.signs);
            int sx = s.Field("x"), sw = s.Field("width"), syaw = s.Field("yaw"), sbg = s.Field("background"), slight = s.Field("light"), su = s.Field("u0");
            for (int i = 0; i < s.Count; i++)
            {
                var centre = new Vector3(s[i, sx], s[i, sx + 1], s[i, sx + 2]);
                var size = new Vector3(s[i, sw], s[i, sw + 1], s[i, sw + 2]);
                float yaw = s[i, syaw];
                var rect = new Vector4(s[i, su], s[i, su + 1], s[i, su + 2], s[i, su + 3]);
                if (rect.z <= rect.x)
                {
                    painted.Box(centre, size, yaw, 0f, new Vector4(0.45f, 0f, 0f, 0f), Vector4.zero, Linear(s[i, sbg]));
                    continue;
                }
                float out_ = size.z * 0.5f + 0.006f;
                var face = centre + new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw)) * out_;
                signFaces.Box(face, new Vector3(size.x, size.y, 0f), yaw, 0f, rect, new Vector4(s[i, slight], SignGain, 0f, 0f), Color.white,
                    (ref KitMesh.Face fc) => fc.Skip = fc.Index != 4);
            }
            var o = new Rows(site.doors, f.doors);
            int ox = o.Field("x"), ow = o.Field("width"), oyaw = o.Field("yaw"), okind = o.Field("kind"), ocol = o.Field("colour"), oglass = o.Field("glass");
            var leaves = new List<DoorLeaf>();
            for (int i = 0; i < o.Count; i++)
            {
                var c = new Vector3(o[i, ox], o[i, ox + 1], o[i, ox + 2]);
                var sz = new Vector3(o[i, ow], o[i, ow + 1], o[i, ow + 2]);
                // Glass doors (the browser's glassDoor batch): the door's colour as glass, no glow; hinged and sliding ones
                // are leaves of their own that open as the viewer nears (LookDoor). Solid doors and rollers stay shut.
                if (o[i, oglass] > 0.5f)
                {
                    var t = Linear(o[i, ocol]);
                    t.a = DoorGlassOpacity;
                    if (o[i, okind] < 1.5f) leaves.AddRange(DoorLeaves(c, sz, o[i, oyaw], o[i, okind] > 0.5f ? LookDoor.Slide : LookDoor.Hinge, t));
                    else clear.Box(c, sz, o[i, oyaw], 0f, Vector4.zero, new Vector4(0f, 0f, DoorGlassMetal, 0f), t);
                }
                else painted.Box(c, sz, o[i, oyaw], 0f, new Vector4(o[i, okind] > 1.5f ? 0.55f : 0.5f, o[i, okind] > 1.5f ? 0.6f : 0.2f, 0f, 0f), Vector4.zero, Linear(o[i, ocol]));
            }

            var pools = new KitMesh();
            Pools(pools, new Rows(site.pools, f.pools), light => PanelClass(stub, site.archetype, light));

            yield return "details";
            foreach (var _ in AddSteps(root, "clear glass", clear, mats.ClearGlass, ShadowCastingMode.Off, report, "clear", new KitMesh.Built())) yield return "clear glass mesh";
            if (clear.VertexCount > 0) yield return "clear glass mesh";
            var details = new KitMesh.Built();
            foreach (var _ in AddSteps(root, "details", painted, mats.Painted, ShadowCastingMode.On, report, "painted", details)) yield return "details mesh";
            var detailRenderer = details.Renderer;
            if (detailRenderer != null) yield return "details mesh";
            AddDoors(root, leaves, mats.ClearGlass, report);
            Add(root, "signs", signFaces, mats.Sign, ShadowCastingMode.Off, report, "signs");
            Add(root, "light pools", pools, mats.Pool, ShadowCastingMode.Off, report, "pools");
            // Details drop out only far away (a site's fittings under 0.6 % of the screen height). The group's bounds come
            // from the mesh (not RecalculateBounds, which needs active renderers: a city tile builds its sites inactive).
            if (detailRenderer != null)
            {
                var lod = root.gameObject.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.006f, new[] { detailRenderer }) });
                var b = detailRenderer.GetComponent<MeshFilter>().sharedMesh.bounds;
                lod.localReferencePoint = b.center;
                lod.size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            }
            report.SitesByArchetype.TryGetValue(site.archetype, out int n);
            report.SitesByArchetype[site.archetype] = n + (wall.VertexCount > 0 ? 1 : 0);
        }

        /// <summary>A door leaf to build: its glass box about the leaf's own origin, where it sits, and how it opens.</summary>
        public struct DoorLeaf
        {
            public KitMesh Mesh;
            public int Kind;
            public float Width, Side;
            /// <summary>Browser frame: the door's centre, the leaf's closed origin (hinge pivot or sliding leaf's centre), the door's x axis.</summary>
            public Vector3 Centre, Origin, Along;
        }

        /// <summary>
        /// A glass door's leaves (view.js placeLeaf): a hinged door is one leaf turning about its left edge (hinge -1, the
        /// grammar's default); a sliding door two leaves of half the width (door.leaves defaults to 2), each sliding outward.
        /// Browser frame; <see cref="AddDoors"/> builds them.
        /// </summary>
        public static IEnumerable<DoorLeaf> DoorLeaves(Vector3 c, Vector3 size, float yaw, int kind, Color tint)
        {
            var along = new Vector3(Mathf.Cos(yaw), 0f, -Mathf.Sin(yaw));
            var light = new Vector4(0f, 0f, DoorGlassMetal, 0f);
            if (kind == LookDoor.Slide)
            {
                float leaf = size.x / 2f;
                for (int k = 0; k < 2; k++)
                {
                    float side = k == 0 ? -1f : 1f;
                    var mesh = new KitMesh();
                    mesh.Box(Vector3.zero, new Vector3(leaf, size.y, size.z), yaw, 0f, Vector4.zero, light, tint);
                    yield return new DoorLeaf { Mesh = mesh, Kind = kind, Width = leaf, Side = side, Centre = c, Origin = c + along * (side * leaf / 2f), Along = along };
                }
                yield break;
            }
            const float hinge = -1f;
            var pivot = c + along * (hinge * size.x / 2f);
            var m = new KitMesh();
            m.Box(c - pivot, size, yaw, 0f, Vector4.zero, light, tint);
            yield return new DoorLeaf { Mesh = m, Kind = kind, Width = size.x, Side = hinge, Centre = c, Origin = pivot, Along = along };
        }

        /// <summary>The door leaves as objects of their own under <paramref name="root"/>, each with its <see cref="LookDoor"/>, shut.</summary>
        public static void AddDoors(Transform root, List<DoorLeaf> leaves, Material material, KitReport report)
        {
            for (int i = 0; i < leaves.Count; i++)
            {
                var l = leaves[i];
                var r = Add(root, "door leaf " + i, l.Mesh, material, ShadowCastingMode.Off, report, "doors");
                if (r == null) continue;
                var go = r.gameObject;
                go.isStatic = false;
                var door = go.AddComponent<LookDoor>();
                door.kind = l.Kind;
                door.width = l.Width;
                door.side = l.Side;
                door.centre = KitMesh.Mirror(l.Centre);
                door.closed = KitMesh.Mirror(l.Origin);
                door.along = KitMesh.Mirror(l.Along);
                door.radius = l.Kind == LookDoor.Slide ? LookDoor.SlideRadius : LookDoor.HingeRadius;
                door.Place(0f);
            }
        }

        /// <summary>
        /// Light pools (view.js pools): the soft disc each downlight throws, a quad laid on the floor facing up, under a ceiling
        /// facing down, or upright on a wall facing the pool's yaw (its depth running up the wall); 5 mm off the surface.
        /// </summary>
        /// <summary>
        /// A site's light pools (forecourts, decks, porches) as decal-like quads glowing by their group; <paramref name="panelClass"/>
        /// gives a pool its group's class in Light.w (2: a fuel canopy's pools, which SG_Pool scales on their own).
        /// </summary>
        public static void Pools(KitMesh pools, Rows p, System.Func<float, float> panelClass = null)
        {
            if (p.Count == 0) return;
            int px = p.Field("x"), pw = p.Field("width"), pd = p.Field("depth"), pyaw = p.Field("yaw"), psurf = p.Field("surface");
            int pcol = p.Field("colour"), plight = p.Field("light"), plevel = p.Field("level");
            for (int i = 0; i < p.Count; i++)
            {
                if (p[i, plight] < 0.5f) continue; // no group: never lit
                var centre = new Vector3(p[i, px], p[i, px + 1], p[i, px + 2]);
                float yaw = p[i, pyaw], w = p[i, pw], dep = p[i, pd];
                var light = new Vector4(p[i, plight], p[i, plevel], 0f, panelClass != null ? panelClass(p[i, plight]) : 0f);
                var colour = Linear(p[i, pcol]);
                switch ((int)(p[i, psurf] + 0.5f))
                {
                    case 1: // ceiling
                        pools.Box(centre - Vector3.up * 0.005f, new Vector3(w, 0f, dep), yaw, 0f, Vector4.zero, light, colour, (ref KitMesh.Face fc) => fc.Skip = !fc.Bottom, true);
                        break;
                    case 2: // wall
                        pools.Box(centre + new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw)) * 0.005f, new Vector3(w, dep, 0f), yaw, 0f, Vector4.zero, light, colour,
                            (ref KitMesh.Face fc) => fc.Skip = fc.Index != 4);
                        break;
                    default: // floor
                        pools.Box(centre + Vector3.up * 0.005f, new Vector3(w, 0f, dep), yaw, 0f, Vector4.zero, light, colour, (ref KitMesh.Face fc) => fc.Skip = !fc.Top);
                        break;
                }
            }
        }

        public static Renderer Add(Transform parent, string name, KitMesh kit, Material material, ShadowCastingMode shadows, KitReport report, string kind)
        {
            var built = new KitMesh.Built();
            foreach (var _ in AddSteps(parent, name, kit, material, shadows, report, kind, built)) { }
            return built.Renderer;
        }

        /// <summary>
        /// <see cref="Add"/> in steps (<see cref="KitMesh.BuildSteps"/>); the renderer is in <paramref name="built"/> after the
        /// last (null when the mesh is empty).
        /// </summary>
        public static IEnumerable<int> AddSteps(Transform parent, string name, KitMesh kit, Material material, ShadowCastingMode shadows, KitReport report, string kind,
            KitMesh.Built built)
        {
            foreach (int step in kit.BuildSteps(name, built)) yield return step;
            var mesh = built.Mesh;
            if (mesh == null) yield break;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = shadows;
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.BlendProbes;
            r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            go.isStatic = true;
            report.Renderers++;
            report.Add(kind, kit.VertexCount);
            built.Renderer = r;
        }
    }

    /// <summary>
    /// The street kit: road and sidewalk surfaces, kerbs, verges and tree pits, road markings (URP decals on tiers with a
    /// decal renderer feature, a painted mesh on MINIMAL), trees, street lamps, signal poles and furniture.
    /// </summary>
    public static class StreetKit
    {
        // Ground layers (textures.json ground order) for SG_Ground's Mat.x.
        const float Asphalt = 0f, Sidewalk = 1f, Grass = 2f, Soil = 3f;
        // How far the ground follows the browser's flat colours (SG_Ground's Mat.y): the browser's asphalt (view.js ASPHALT)
        // and the district pavement; the rest is the texture's own colour variation.
        const float AsphaltShare = 0.75f, PavementShare = 0.85f;
        static readonly Color AsphaltColour = new Color(0x36 / 255f, 0x3e / 255f, 0x44 / 255f).linear;
        /// <summary>The browser's ground plane (city/view.js 'Ground', #858b7b): what shows where no road or block lies.</summary>
        static readonly Color GroundColour = new Color(0x85 / 255f, 0x8b / 255f, 0x7b / 255f).linear;

        static List<Vector4> water;
        /// <summary>
        /// The water the ground stops at (view.js cuts its ground plane by the city's water holes): rectangles x0, z0, x1, z1
        /// (browser frame), the far field's bay (<see cref="FarData.WaterCells"/>). Loaded once from the shipped far-field stub
        /// unless <see cref="SetWater"/> gave it; empty without one.
        /// </summary>
        public static List<Vector4> Water
        {
            get
            {
                if (water != null) return water;
                FarData far = null;
                try { far = FarData.LoadDefault(); }
                catch (System.Exception e) { Debug.LogWarning($"[look] far-field stub unreadable, the ground runs under the bay: {e.Message}"); }
                return water = FarData.WaterCells(far);
            }
        }

        /// <summary>Takes the water from a far field already loaded (saves reading its stub twice).</summary>
        public static void SetWater(FarData far) => water = FarData.WaterCells(far);

        /// <summary>Rectangle <paramref name="area"/> less <paramref name="holes"/> (x0, z0, x1, z1 each), as rectangles (water/layout.js subtractRects).</summary>
        public static List<Vector4> Cut(Vector4 area, List<Vector4> holes)
        {
            var rects = new List<Vector4> { area };
            foreach (var h in holes)
            {
                var next = new List<Vector4>();
                foreach (var r in rects)
                {
                    if (h.x >= r.z || h.z <= r.x || h.y >= r.w || h.w <= r.y) { next.Add(r); continue; }
                    if (h.x > r.x) next.Add(new Vector4(r.x, r.y, h.x, r.w));
                    if (h.z < r.z) next.Add(new Vector4(h.z, r.y, r.z, r.w));
                    float cx0 = Mathf.Max(r.x, h.x), cx1 = Mathf.Min(r.z, h.z);
                    if (h.y > r.y) next.Add(new Vector4(cx0, r.y, cx1, h.y));
                    if (h.w < r.w) next.Add(new Vector4(cx0, h.w, cx1, r.w));
                }
                rects = next;
            }
            return rects;
        }

        public sealed class Markings
        {
            public GameObject Decals, Mesh;
            public void Use(bool decals)
            {
                if (Decals != null) Decals.SetActive(decals);
                if (Mesh != null) Mesh.SetActive(!decals || Decals == null);
            }
        }

        /// <param name="kitTrees">The kit trees (trees.kit = 1) are drawn by <see cref="TreeKit"/>: leave them out here.</param>
        /// <param name="horizon">Also lay the soil out to the horizon (once per scene: off for a city tile).</param>
        public static Markings Build(LookStub stub, KitMaterials mats, Transform parent, KitReport report, bool kitTrees = false, bool horizon = true)
        {
            var markings = new Markings();
            foreach (var _ in BuildSteps(stub, mats, parent, report, markings, kitTrees, horizon)) { }
            return markings;
        }

        /// <summary>Ground markings laid in one dressing step (each lane marking is a decal projector).</summary>
        public const int StepFlats = 64;

        /// <summary>
        /// <see cref="Build"/> in steps (a city tile dresses over frames): the ground, the markings, the furniture, the
        /// panes; <paramref name="markings"/> is filled in on the way.
        /// </summary>
        public static IEnumerable<string> BuildSteps(LookStub stub, KitMaterials mats, Transform parent, KitReport report, Markings markings,
            bool kitTrees = false, bool horizon = true)
        {
            var f = stub.fields;
            var root = new GameObject("streets").transform;
            root.SetParent(parent, false);
            float curb = stub.curb;
            float x0 = stub.area[0], z0 = stub.area[1], x1 = stub.area[2], z1 = stub.area[3];

            var ground = new KitMesh();
            // The surroundings out to the horizon (the stub covers the downtown area only), then the area's base asphalt.
            if (horizon) Horizon(ground, (x0 + x1) / 2, (z0 + z1) / 2);
            // The browser's ground plane under the roads and blocks, stopping at the bay's quay.
            foreach (var r in Cut(new Vector4(x0, z0, x1, z1), Water))
                ground.Flat(new Vector3((r.x + r.z) / 2, -0.02f, (r.y + r.w) / 2), r.z - r.x, r.w - r.y, new Vector4(Sidewalk, PavementShare, 0.7f, 1f), Vector4.zero,
                    GroundColour);
            var roads = new Rows(stub.roads, f.roads);
            int rx0 = roads.Field("x0"), rcls = roads.Field("class");
            for (int i = 0; i < roads.Count; i++)
            {
                float a = roads[i, rx0], b = roads[i, rx0 + 1], c = roads[i, rx0 + 2], d = roads[i, rx0 + 3];
                bool alley = roads[i, rcls] > 3.5f;
                ground.Flat(new Vector3((a + c) / 2, 0f, (b + d) / 2), c - a, d - b, new Vector4(Asphalt, alley ? 0.35f : AsphaltShare, i * 0.37f, 1f), Vector4.zero,
                    alley ? new Color(0.05f, 0.05f, 0.048f) : AsphaltColour);
            }
            var slabs = new Rows(stub.slabs, f.slabs);
            int sx0 = slabs.Field("x0"), scol = slabs.Has("colour") ? slabs.Field("colour") : -1;
            for (int i = 0; i < slabs.Count; i++)
            {
                float a = slabs[i, sx0], b = slabs[i, sx0 + 1], c = slabs[i, sx0 + 2], d = slabs[i, sx0 + 3];
                // The block's pavement colour (tile-build.js draws every island piece in it), most of the way: the paving
                // texture keeps its joints and wear, the colour follows the browser's district.
                var pave = scol >= 0 ? BuildingKit.Linear(slabs[i, scol]) : Color.white;
                ground.Box(new Vector3((a + c) / 2, curb / 2, (b + d) / 2), new Vector3(c - a, curb, d - b), 0f, 0f, new Vector4(Sidewalk, scol >= 0 ? PavementShare : 0f, i * 0.53f, 1f), Vector4.zero, pave,
                    (ref KitMesh.Face face) => { if (face.Vertical) { face.Uv1.w = 0f; face.Uv1.y = 0.6f; face.Color = new Color(0.42f, 0.42f, 0.4f); } });
            }
            yield return "ground";

            var paint = new KitMesh();
            var decals = new GameObject("markings (decals)");
            decals.transform.SetParent(root, false);
            var flats = new Rows(stub.flats, f.flats);
            int fx = flats.Field("x"), fw = flats.Field("width"), fd = flats.Field("depth"), fcol = flats.Field("colour"), fkind = flats.Field("kind");
            for (int i = 0; i < flats.Count; i++)
            {
                if (i > 0 && i % StepFlats == 0) yield return "markings";
                var centre = new Vector3(flats[i, fx], flats[i, fx + 1], flats[i, fx + 2]);
                float w = flats[i, fw], dep = flats[i, fd];
                int colour = (int)flats[i, fcol];
                var tint = BuildingKit.Linear(colour);
                switch ((int)flats[i, fkind])
                {
                    case 0:
                    {
                        paint.Flat(centre + Vector3.up * 0.006f, w, dep, new Vector4(0.55f, 0f, 0f, 0f), Vector4.zero, tint * 0.9f);
                        var go = new GameObject("marking");
                        go.transform.SetParent(decals.transform, false);
                        go.transform.SetLocalPositionAndRotation(KitMesh.Mirror(centre), Quaternion.Euler(90f, 0f, 0f));
                        var projector = go.AddComponent<DecalProjector>();
                        bool yellow = ((colour >> 16) & 255) - (colour & 255) > 40;
                        projector.material = yellow ? mats.MarkingYellow : mats.MarkingWhite;
                        projector.size = new Vector3(w, dep, 0.3f);
                        projector.pivot = Vector3.zero;
                        projector.drawDistance = 400f;
                        projector.fadeScale = 0.9f;
                        // Only the street ground takes the paint (decal layers): a foot or a tyre within the projector's
                        // 15 cm half depth used to take the stripe's paint too.
                        projector.renderingLayerMask = RenderLayers.StreetPaint;
                        report.Decals++;
                        break;
                    }
                    case 1:
                    {
                        bool green = ((colour >> 8) & 255) > ((colour >> 16) & 255) + 10;
                        ground.Flat(centre + Vector3.up * 0.004f, w, dep, new Vector4(green ? Grass : Soil, green ? 0.5f : 0.7f, i * 0.29f, 1f), Vector4.zero, tint);
                        break;
                    }
                    default:
                        ground.Flat(centre + Vector3.up * 0.003f, w, dep, new Vector4(Sidewalk, 0.45f, i * 0.31f, 1f), Vector4.zero, tint);
                        break;
                }
            }
            yield return "markings";
            var groundRenderer = BuildingKit.Add(root, "ground", ground, mats.Ground, ShadowCastingMode.Off, report, "ground");
            if (groundRenderer != null) groundRenderer.renderingLayerMask |= RenderLayers.StreetPaint;
            var paintRenderer = BuildingKit.Add(root, "markings (mesh)", paint, mats.Painted, ShadowCastingMode.Off, report, "markings");
            markings.Decals = decals;
            markings.Mesh = paintRenderer != null ? paintRenderer.gameObject : null;
            yield return "street meshes";

            Furniture(stub, mats, root, report, kitTrees);
            yield return "furniture";
            Panes(stub, mats, root, report);
            yield return "panes";
        }

        /// <summary>
        /// The bus stop panes (transit/shelter.js, drawn as transit/shelter-view.js draws them): the shelter glass with its frit
        /// band (SG_ClearGlass), and the network map, adverts, stop flags and timetable from the pane atlas (SG_Sign), the map
        /// and adverts back-lit and the timetable lit by the pole's lamp through their light groups. Each pane is a quad facing
        /// its yaw; a shelter's two faces are two quads back to back.
        /// </summary>
        public static void Panes(LookStub stub, KitMaterials mats, Transform parent, KitReport report)
        {
            if (stub.panes == null || stub.panes.Length == 0 || stub.fields.panes == null) return;
            var rows = new Rows(stub.panes, stub.fields.panes);
            int x = rows.Field("x"), w = rows.Field("width"), h = rows.Field("height"), yaw = rows.Field("yaw"), kind = rows.Field("kind");
            int cell = rows.Field("cell"), light = rows.Field("light");
            int columns = Mathf.Max(1, stub.paneAtlas?.columns ?? 8), atlasRows = Mathf.Max(1, stub.paneAtlas?.rows ?? 1);
            var glass = new KitMesh();
            var art = new KitMesh();
            var shelterGlass = new Vector4(0f, 0f, 0f, 1f);
            for (int i = 0; i < rows.Count; i++)
            {
                var centre = new Vector3(rows[i, x], rows[i, x + 1], rows[i, x + 2]);
                var size = new Vector3(rows[i, w], rows[i, h], 0f);
                if (rows[i, kind] < 0.5f)
                {
                    glass.Box(centre, size, rows[i, yaw], 0f, Vector4.zero, shelterGlass, Color.white, (ref KitMesh.Face fc) => fc.Skip = fc.Index != 4);
                    continue;
                }
                int c = (int)(rows[i, cell] + 0.5f);
                if (c < 0) continue;
                int col = c % columns, row = c / columns;
                var rect = new Vector4((float)col / columns, 1f - (float)(row + 1) / atlasRows, (float)(col + 1) / columns, 1f - (float)row / atlasRows);
                art.Box(centre, size, rows[i, yaw], 0f, rect, new Vector4(rows[i, light], 1f, 1f, 0f), Color.white, (ref KitMesh.Face fc) => fc.Skip = fc.Index != 4);
            }
            BuildingKit.Add(parent, "shelter glass", glass, mats.ClearGlass, ShadowCastingMode.Off, report, "panes");
            BuildingKit.Add(parent, "shelter panels", art, mats.Sign, ShadowCastingMode.Off, report, "panes");
        }

        /// <summary>The soil out to the horizon round (x, z), just under the street layer.</summary>
        public static void Horizon(KitMesh ground, float x, float z) =>
            ground.Flat(new Vector3(x, -0.06f, z), 6000f, 6000f, new Vector4(Soil, 0.55f, 3.1f, 1f), Vector4.zero, new Color(0.09f, 0.1f, 0.07f));

        static void Furniture(LookStub stub, KitMaterials mats, Transform root, KitReport report, bool kitTrees)
        {
            var f = stub.fields;
            float curb = stub.curb;
            var bark = new KitMesh();
            var crowns = new KitMesh();
            var trees = new Rows(stub.trees, f.trees);
            int tx = trees.Field("x"), tz = trees.Field("z"), ts = trees.Field("scale"), tsp = trees.Field("species"), tcr = trees.Field("crown");
            int twide = trees.Field("wide"), ttrunk = trees.Field("trunk"), tth = trees.Field("trunkHeight");
            int tkit = trees.Has("kit") ? trees.Field("kit") : -1;
            var barkUv = new Vector4(0.9f, 0f, 0f, 0f);
            var leafUv = new Vector4(0.85f, 0f, 0f, 0f);
            for (int i = 0; i < trees.Count; i++)
            {
                if (kitTrees && tkit >= 0 && trees[i, tkit] > 0.5f) continue;
                var foot = new Vector3(trees[i, tx], curb, trees[i, tz]);
                float s = trees[i, ts], trunkH = trees[i, tth], trunkR = trees[i, ttrunk] * 0.5f, wide = trees[i, twide];
                var crown = BuildingKit.Linear(trees[i, tcr]);
                bark.Cylinder(foot, trunkR, trunkR * 0.7f, trunkH + s * 1.2f, 7, barkUv, Vector4.zero, new Color(0.075f, 0.06f, 0.048f));
                var rng = new System.Random(i * 7919 + 17);
                if (trees[i, tsp] > 0.5f)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        float r = s * (1.5f - k * 0.3f);
                        crowns.Blob(foot + Vector3.up * (trunkH * 0.6f + k * s * 1.1f + r * 0.6f), new Vector3(r, r * 0.8f, r), 0.18f, rng.Next(), leafUv, Vector4.zero, crown * (0.9f + 0.1f * k));
                    }
                }
                else
                {
                    float r = s * 1.55f * wide;
                    var top = foot + Vector3.up * (trunkH + r * 0.75f);
                    crowns.Blob(top, new Vector3(r, r * 0.85f, r), 0.22f, rng.Next(), leafUv, Vector4.zero, crown);
                    for (int k = 0; k < 4; k++)
                    {
                        float a = (float)rng.NextDouble() * Mathf.PI * 2f, rr = r * (0.45f + 0.2f * (float)rng.NextDouble());
                        var off = new Vector3(Mathf.Sin(a) * r * 0.55f, (float)(rng.NextDouble() - 0.3) * r * 0.5f, Mathf.Cos(a) * r * 0.55f);
                        crowns.Blob(top + off, Vector3.one * rr, 0.25f, rng.Next(), leafUv, Vector4.zero, crown * (0.8f + 0.35f * (float)rng.NextDouble()));
                    }
                }
            }

            var metal = new KitMesh();
            var pools = new KitMesh();
            StreetFurniture(stub, metal, pools);
            BuildingKit.Add(root, "tree trunks", bark, mats.Painted, ShadowCastingMode.On, report, "trees");
            BuildingKit.Add(root, "tree crowns", crowns, mats.Painted, ShadowCastingMode.On, report, "trees");
            BuildingKit.Add(root, "street furniture", metal, mats.Painted, ShadowCastingMode.On, report, "furniture");
            BuildingKit.Add(root, "lamp pools", pools, mats.Pool, ShadowCastingMode.Off, report, "lamp pools");
        }

        /// <summary>
        /// The street lamps, signal poles and props of <paramref name="stub"/> into <paramref name="metal"/> (the "street furniture"
        /// mesh) and the lamps' pools into <paramref name="pools"/>, leaving out the lamp and prop rows the skips name: a tile's
        /// furniture again without the props a car knocked down (lane smash-props, StreetSmash), built as the dressing built it.
        /// </summary>
        public static void StreetFurniture(LookStub stub, KitMesh metal, KitMesh pools, System.Func<int, bool> skipLamp = null, System.Func<int, bool> skipProp = null)
        {
            var f = stub.fields;
            float curb = stub.curb;
            var steel = new Vector4(0.45f, 0.8f, 0f, 0f);
            var steelCol = new Color(0.16f, 0.17f, 0.18f);
            var lamps = new Rows(stub.lamps, f.lamps);
            int lx = lamps.Field("x"), lz = lamps.Field("z"), lb = lamps.Field("bulbX");
            for (int i = 0; i < lamps.Count; i++)
            {
                if (skipLamp != null && skipLamp(i)) continue;
                var foot = new Vector3(lamps[i, lx], curb, lamps[i, lz]);
                var bulb = new Vector3(lamps[i, lb], lamps[i, lb + 1], lamps[i, lb + 2]);
                metal.Cylinder(foot, 0.09f, 0.06f, bulb.y - curb + 0.15f, 8, steel, Vector4.zero, steelCol);
                var arm = new Vector3(bulb.x - foot.x, 0f, bulb.z - foot.z);
                float yaw = Mathf.Atan2(arm.x, arm.z);
                metal.Box(new Vector3((foot.x + bulb.x) / 2, bulb.y + 0.12f, (foot.z + bulb.z) / 2), new Vector3(0.07f, 0.07f, arm.magnitude), yaw, 0f, steel, Vector4.zero, steelCol);
                metal.Box(bulb + Vector3.up * 0.05f, new Vector3(0.3f, 0.12f, 0.6f), yaw, 0f, steel, Vector4.zero, steelCol);
                metal.Box(bulb - Vector3.up * 0.02f, new Vector3(0.24f, 0.02f, 0.5f), yaw, 0f, new Vector4(0.3f, 0f, 1f, 6f), Vector4.zero, new Color(1f, 0.82f, 0.6f));
                LampPools(pools, foot.x, foot.z, bulb.x, bulb.z, curb);
            }
            var poles = new Rows(stub.poles, f.poles);
            int px = poles.Field("x"), pz = poles.Field("z"), pdx = poles.Field("dx"), pdz = poles.Field("dz");
            for (int i = 0; i < poles.Count; i++)
            {
                var foot = new Vector3(poles[i, px], curb, poles[i, pz]);
                var dir = new Vector3(poles[i, pdx], 0f, poles[i, pdz]).normalized;
                metal.Cylinder(foot, 0.13f, 0.1f, 6.2f, 8, steel, Vector4.zero, steelCol);
                float yaw = Mathf.Atan2(dir.x, dir.z);
                metal.Box(foot + dir * 3.2f + Vector3.up * 5.9f, new Vector3(0.12f, 0.14f, 6.4f), yaw, 0f, steel, Vector4.zero, steelCol);
                var housing = new Color(0.02f, 0.02f, 0.02f);
                metal.Box(foot + dir * 5.6f + Vector3.up * 5.35f, new Vector3(0.36f, 1.05f, 0.3f), yaw, 0f, new Vector4(0.5f, 0.2f, 0f, 0f), Vector4.zero, housing);
                metal.Box(foot + Vector3.up * 2.9f + dir * 0.18f, new Vector3(0.36f, 1.05f, 0.3f), yaw, 0f, new Vector4(0.5f, 0.2f, 0f, 0f), Vector4.zero, housing);
            }
            var props = new Rows(stub.props, f.props);
            int pk = props.Field("kind"), ppx = props.Field("x"), ppz = props.Field("z"), pyaw = props.Field("yaw");
            var paint = new Vector4(0.6f, 0f, 0f, 0f);
            for (int i = 0; i < props.Count; i++)
            {
                if (skipProp != null && skipProp(i)) continue;
                var foot = new Vector3(props[i, ppx], curb, props[i, ppz]);
                float yaw = props[i, pyaw];
                switch ((int)props[i, pk])
                {
                    case 1: // hydrant
                        metal.Cylinder(foot, 0.14f, 0.12f, 0.62f, 8, paint, Vector4.zero, new Color(0.45f, 0.03f, 0.02f));
                        metal.Box(foot + Vector3.up * 0.42f, new Vector3(0.42f, 0.1f, 0.1f), yaw, 0f, paint, Vector4.zero, new Color(0.45f, 0.03f, 0.02f));
                        break;
                    case 2: // bin
                        metal.Box(foot + Vector3.up * 0.48f, new Vector3(0.55f, 0.96f, 0.55f), yaw, 0f, paint, Vector4.zero, new Color(0.03f, 0.06f, 0.04f));
                        break;
                    case 3: // bench
                        metal.Box(foot + Vector3.up * 0.44f, new Vector3(1.8f, 0.06f, 0.46f), yaw, 0f, paint, Vector4.zero, new Color(0.2f, 0.11f, 0.05f));
                        metal.Box(foot + KitMesh.Rotate(new Vector3(0f, 0.7f, -0.22f), yaw, 0f), new Vector3(1.8f, 0.4f, 0.05f), yaw, 0f, paint, Vector4.zero, new Color(0.2f, 0.11f, 0.05f));
                        metal.Box(foot + KitMesh.Rotate(new Vector3(-0.8f, 0.21f, 0f), yaw, 0f), new Vector3(0.06f, 0.42f, 0.44f), yaw, 0f, steel, Vector4.zero, steelCol);
                        metal.Box(foot + KitMesh.Rotate(new Vector3(0.8f, 0.21f, 0f), yaw, 0f), new Vector3(0.06f, 0.42f, 0.44f), yaw, 0f, steel, Vector4.zero, steelCol);
                        break;
                    case 0: break; // lamps come from the lamp rows (with their bulbs)
                    default: Debug.LogError(System.FormattableString.Invariant($"[look] unknown prop code {props[i, pk]} at ({foot.x:0.0}, {foot.z:0.0}): it is not drawn; add it here and to WorldObjects.All")); break;
                }
            }
        }

        static readonly Color PoolColour = BuildingKit.Linear(0xffce80);
        static readonly Vector4 StreetPool = new Vector4(0f, 1f, 1f, 0f);

        /// <summary>
        /// A street lamp's two light pools (game/city/view.js, R7-7b): the lamp stands on the sidewalk with its arm over the
        /// road (f: 1 when the arm reaches toward -x / -z, -1 on the far kerb); one 15 x 17 m pool lies on the asphalt 3 m out
        /// under the arm, a 9 x 26 m strip along the sidewalk at kerb height, so the pools of poles 30 m apart meet. Browser frame.
        /// </summary>
        public static void LampPools(KitMesh pools, float x, float z, float bulbX, float bulbZ, float curb)
        {
            float dx = bulbX - x, dz = bulbZ - z;
            if (Mathf.Abs(dx) >= Mathf.Abs(dz))
            {
                // axis 'x': the bulb at x - f
                float f = dx > 0f ? -1f : 1f;
                pools.Flat(new Vector3(x - 3f * f, 0.011f, z), 15f, 17f, Vector4.zero, StreetPool, PoolColour);
                pools.Flat(new Vector3(x - 0.6f * f, curb + 0.012f, z), 9f, 26f, Vector4.zero, StreetPool, PoolColour);
            }
            else
            {
                float f = dz > 0f ? -1f : 1f;
                pools.Flat(new Vector3(x, 0.011f, z - 3f * f), 17f, 15f, Vector4.zero, StreetPool, PoolColour);
                pools.Flat(new Vector3(x, curb + 0.012f, z - 0.6f * f), 26f, 9f, Vector4.zero, StreetPool, PoolColour);
            }
        }
    }
}
