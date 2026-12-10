using System;
using System.Collections.Generic;
using System.IO;
using GameSystems.Crowd;
using OpenCity.CityData;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// Axis-aligned rectangles on a uniform grid: the tiles' carriageways (kerb to kerb) or their raised pavement slabs. Answers
    /// "is this point on a road" for the crowd's own checks and the soak.
    /// </summary>
    public sealed class RectField
    {
        private readonly double cell;
        private readonly List<Rect2> rects = new List<Rect2>();
        private readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();

        public RectField(double cellSize = 16) { cell = cellSize; }

        public int Count => rects.Count;

        public void Add(double x0, double z0, double x1, double z1)
        {
            var r = new Rect2(Math.Min(x0, x1), Math.Min(z0, z1), Math.Max(x0, x1), Math.Max(z0, z1));
            if (r.Width <= 0 || r.Depth <= 0) return;
            int index = rects.Count;
            rects.Add(r);
            for (int cx = CellOf(r.MinX); cx <= CellOf(r.MaxX); cx++)
            {
                for (int cz = CellOf(r.MinZ); cz <= CellOf(r.MaxZ); cz++)
                {
                    long key = Key(cx, cz);
                    if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(2);
                    list.Add(index);
                }
            }
        }

        /// <summary>Whether (x, z) lies inside a rectangle shrunk by <paramref name="margin"/> on every side.</summary>
        public bool Contains(double x, double z, double margin = 0)
        {
            if (!grid.TryGetValue(Key(CellOf(x), CellOf(z)), out var list)) return false;
            foreach (int i in list)
            {
                var r = rects[i];
                if (x > r.MinX + margin && x < r.MaxX - margin && z > r.MinZ + margin && z < r.MaxZ - margin) return true;
            }
            return false;
        }

        private int CellOf(double v) => (int)Math.Floor(v / cell);
        private static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
    }

    /// <summary>One walk edge of the export (graph.json walk.edges) as read, before the walk graph is built from it.</summary>
    public sealed class WalkEdgeRecord
    {
        public string Kind, A, B, Id, Link, Junction;
        public double? Width;
        public bool Controlled, MidBlock;
        /// <summary>Set when this reader turned a sidewalk or corner line that runs over a carriageway into a crossing.</summary>
        public bool Reclassified;
    }

    /// <summary>
    /// The street as the crowd needs it, read engine-free from the pinned city export: the walk graph (graph.json walk), the
    /// districts (layout.json), the solids a walker's knee ray meets (tile props, signal poles, tree trunks and the solid tile boxes
    /// near a walk line: bus shelters, kiosks, bollards, facades), the carriageways and pavements, and the junctions' signals.
    /// The game and the dotnet soak build it the same way, so the soak checks the field the game walks on.
    /// </summary>
    public sealed class CrowdCity
    {
        /// <summary>The knee ray's height above the pavement (pedestrians.js blocked).</summary>
        public const double KneeHeight = 0.65;

        public WalkGraph Graph { get; private set; }
        public DistrictMap Districts { get; private set; }
        public ObstacleField Solids { get; private set; }
        /// <summary>Street carriageways kerb to kerb (tile roads, alleys left out).</summary>
        public RectField Roads { get; private set; }
        /// <summary>Alley carriageways (tile roads of no street): driven, but a sidewalk crosses their mouths at grade.</summary>
        public RectField Alleys { get; private set; }
        /// <summary>Raised block and edge slabs (tile slabs, medians left out).</summary>
        public RectField Pavement { get; private set; }
        public CrossingSignals Signals { get; private set; }
        public IReadOnlyList<WalkEdgeRecord> Edges { get; private set; }
        public double Curb { get; private set; }
        /// <summary>How many solids of each kind the field holds.</summary>
        public readonly SortedDictionary<string, int> SolidCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public int Reclassified { get; private set; }

        /// <summary>A point a walker may stand on without being in traffic: on pavement, or off every carriageway.</summary>
        public bool OnRoad(double x, double z, double margin = 0.05) => Roads.Contains(x, z, margin) && !Pavement.Contains(x, z, -margin);

        /// <summary>Whether a person standing at (x, y, z) has their knee inside a solid (expanded by <paramref name="clearance"/>).</summary>
        public bool InSolid(double x, double y, double z, double clearance = 0) => Solids.Inside(x, y + KneeHeight, z, -clearance, out _);

        public static CrowdCity Load(CityExport export, bool reclassify = true)
        {
            var city = new CrowdCity { Curb = export.Layout.Curb, Roads = new RectField(), Alleys = new RectField(), Pavement = new RectField(), Solids = new ObstacleField() };
            var graphJson = Jn.Obj(MiniJson.Parse(File.ReadAllText(Path.Combine(export.Root, "graph.json"))), "graph.json");
            var walk = Jn.Obj(graphJson, "walk");
            var nodes = new List<WalkNodeData>();
            var nodeAt = new Dictionary<string, (double x, double z)>(StringComparer.Ordinal);
            foreach (var n in Jn.Arr(walk, "nodes"))
            {
                var o = Jn.Obj(n, "walk node");
                var node = new WalkNodeData(Jn.Str(o, "id"), Jn.Num(o, "x"), Jn.Num(o, "z"));
                nodes.Add(node);
                nodeAt[node.Id] = (node.X, node.Z);
            }
            var edges = new List<WalkEdgeRecord>();
            foreach (var e in Jn.Arr(walk, "edges"))
            {
                var o = Jn.Obj(e, "walk edge");
                edges.Add(new WalkEdgeRecord
                {
                    Kind = Jn.Str(o, "kind"), A = Jn.Str(o, "a"), B = Jn.Str(o, "b"), Id = Jn.OptStr(o, "id"), Link = Jn.OptStr(o, "link"),
                    Junction = Jn.OptStr(o, "junction"), Width = Jn.Opt(o, "width") is double w ? w : (double?)null,
                    Controlled = Jn.Opt(o, "controlled") is bool c && c, MidBlock = Jn.Opt(o, "midBlock") is bool m && m,
                });
            }

            var tiles = new List<CityTile>();
            foreach (var reference in export.Layout.Tiles) tiles.Add(export.LoadTile(reference.Key));
            foreach (var tile in tiles)
            {
                // An alley's mouth is a driveway the sidewalk runs straight across (no slab, no crossing); the alley is not a street.
                foreach (var r in tile.Roads) (r.Street < 0 ? city.Alleys : city.Roads).Add(r.X0, r.Z0, r.X1, r.Z1);
                foreach (var s in tile.Slabs) if (s.Kind != SlabRow.Median) city.Pavement.Add(s.X0, s.Z0, s.X1, s.Z1);
            }

            // A sidewalk or corner line that runs over a carriageway (a turnaround's corner, a street mouth at the city's rim) is a
            // crossing in all but name: walkers on it are in the road. It crosses as an unmarked crossing of its junction.
            if (reclassify)
            {
                foreach (var e in edges)
                {
                    if (e.Kind == "crossing") continue;
                    var (ax, az) = nodeAt[e.A];
                    var (bx, bz) = nodeAt[e.B];
                    double length = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                    int steps = Math.Max(1, (int)Math.Ceiling(length / 0.25));
                    for (int i = 0; i <= steps; i++)
                    {
                        double t = (double)i / steps;
                        if (!city.OnRoad(ax + (bx - ax) * t, az + (bz - az) * t, 0.05)) continue;
                        e.Reclassified = true;
                        e.Kind = "crossing";
                        e.Id = e.Junction ?? "street:" + (e.Link ?? e.A + "/" + e.B);
                        city.Reclassified++;
                        break;
                    }
                }
            }
            city.Edges = edges;
            var data = new List<WalkEdgeData>(edges.Count);
            foreach (var e in edges) data.Add(new WalkEdgeData(e.A, e.B, e.Kind, e.Id, e.Width));
            city.Graph = WalkGraph.Build(nodes, data, city.Curb);

            city.Districts = new DistrictMap();
            foreach (var d in export.Layout.Districts)
            {
                var polygon = new List<(double x, double z)>(d.Polygon.Length);
                foreach (var p in d.Polygon) polygon.Add((p[0], p[1]));
                city.Districts.Add(d.Id, polygon);
            }

            city.AddSolids(tiles);
            city.Signals = new CrossingSignals(graphJson);
            return city;
        }

        // Street furniture as the browser's physics city has it (props/kit.js shapes, the smashables' bodies): pole radius, body
        // radius or footprint, height above the pavement.
        private const double LampRadius = 0.11, LampHeight = 5.5, SignalRadius = 0.14, SignalHeight = 5.6;
        private const double BinRadius = 0.3, BinHeight = 0.93, HydrantRadius = 0.23, HydrantHeight = 0.8;
        private const double BenchWidth = 1.8, BenchDepth = 0.6, BenchHeight = 0.85, TreeRadius = 0.2, TreeHeight = 3;

        private void Count(string kind) => SolidCounts[kind] = SolidCounts.TryGetValue(kind, out int n) ? n + 1 : 1;

        private void AddSolids(List<CityTile> tiles)
        {
            // Walk strips widened by 2 m, on a 2 m raster: a tile box is a walker's obstacle only where a walker can reach it.
            const double Raster = 2;
            var reach = new HashSet<long>();
            long Cell(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
            foreach (var edge in Graph.Edges)
            {
                double half = edge.Width + 2;
                double minX = Math.Min(edge.From.X, edge.To.X) - half, maxX = Math.Max(edge.From.X, edge.To.X) + half;
                double minZ = Math.Min(edge.From.Z, edge.To.Z) - half, maxZ = Math.Max(edge.From.Z, edge.To.Z) + half;
                double ux = (edge.To.X - edge.From.X) / edge.Length, uz = (edge.To.Z - edge.From.Z) / edge.Length;
                for (int cx = (int)Math.Floor(minX / Raster); cx <= (int)Math.Floor(maxX / Raster); cx++)
                {
                    for (int cz = (int)Math.Floor(minZ / Raster); cz <= (int)Math.Floor(maxZ / Raster); cz++)
                    {
                        double px = (cx + 0.5) * Raster - edge.From.X, pz = (cz + 0.5) * Raster - edge.From.Z;
                        double along = Math.Max(0, Math.Min(edge.Length, px * ux + pz * uz));
                        double dx = px - along * ux, dz = pz - along * uz;
                        if (dx * dx + dz * dz <= (half + Raster) * (half + Raster)) reach.Add(Cell(cx, cz));
                    }
                }
            }
            bool Near(double x, double z, double radius)
            {
                for (int cx = (int)Math.Floor((x - radius) / Raster); cx <= (int)Math.Floor((x + radius) / Raster); cx++)
                    for (int cz = (int)Math.Floor((z - radius) / Raster); cz <= (int)Math.Floor((z + radius) / Raster); cz++)
                        if (reach.Contains(Cell(cx, cz))) return true;
                return false;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tile in tiles)
            {
                foreach (var p in tile.Props)
                {
                    if (p.Id != null && !seen.Add(p.Id)) continue;
                    switch (p.Kind)
                    {
                        case "lamp": Solids.AddCircle(p.X, p.Z, LampRadius, p.Y, p.Y + LampHeight, "lamp"); break;
                        case "bin": Solids.AddCircle(p.X, p.Z, BinRadius, p.Y, p.Y + BinHeight, "bin"); break;
                        case "hydrant": Solids.AddCircle(p.X, p.Z, HydrantRadius, p.Y, p.Y + HydrantHeight, "hydrant"); break;
                        case "bench": Solids.AddBox(p.X, p.Z, BenchWidth, BenchDepth, p.Yaw, p.Y, p.Y + BenchHeight, "bench"); break;
                        default: continue;
                    }
                    Count(p.Kind);
                }
                foreach (var p in tile.SignalPoles)
                {
                    if (p.Id != null && !seen.Add(p.Id)) continue;
                    Solids.AddCircle(p.X, p.Z, SignalRadius, 0, SignalHeight, "signal");
                    Count("signal");
                }
                if (tile.Trees != null)
                {
                    foreach (var t in tile.Trees)
                    {
                        if (!Near(t.X, t.Z, 1)) continue;
                        Solids.AddCircle(t.X, t.Z, TreeRadius * Math.Max(0.8, Math.Min(1.4, t.S)), 0, TreeHeight, "tree");
                        Count("tree");
                    }
                }
                if (tile.Boxes == null) continue;
                foreach (var b in tile.Boxes)
                {
                    if (!b.IsSolid || b.IsHidden) continue;
                    double minY = b.Y - b.Height / 2, maxY = b.Y + b.Height / 2;
                    if (maxY < Curb + 0.2 || minY > Curb + 1.8) continue; // nothing at a walker's knee
                    double radius = Math.Sqrt(b.Width * b.Width + b.Depth * b.Depth) / 2;
                    if (!Near(b.X, b.Z, radius)) continue;
                    // A pitched box (a ramp, a stair flight) is walked on, not into; its footprint stays a solid only above knee height.
                    if (Math.Abs(b.Pitch) > 0.02) continue;
                    Solids.AddBox(b.X, b.Z, b.Width, b.Depth, b.Yaw, minY, maxY, "box");
                    Count("box");
                }
            }
        }
    }
}
