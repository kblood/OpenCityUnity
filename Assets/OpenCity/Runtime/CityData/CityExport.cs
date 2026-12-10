using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OpenCity.CityData
{
    /// <summary>
    /// Reader for OpenCity's city export (schema opencity.city-export.v1, written by OpenCity tools/city-export.mjs).
    /// Everything stays in the export's JS frame (right-handed, y up, metres, yaw = atan2(x, z)); CityPlacement converts.
    /// Engine-free: the editor importer, the runtime and the dotnet tests share it.
    /// </summary>
    public sealed class CityExport
    {
        public const string Schema = "opencity.city-export.v1";

        public string Root { get; }
        public CityLock Lock { get; }
        public CityLayout Layout { get; }
        public IReadOnlyList<CityAnchor> Anchors { get; }

        CityExport(string root, CityLock cityLock, CityLayout layout, List<CityAnchor> anchors)
        {
            Root = root;
            Lock = cityLock;
            Layout = layout;
            Anchors = anchors;
        }

        /// <summary>
        /// Opens the export in <paramref name="root"/>. With <paramref name="verify"/> every file listed by city.lock.json is
        /// hashed and exportSha256 recomputed; <paramref name="expectedExportSha256"/> (from opencity.lock.json) is then required too.
        /// </summary>
        public static CityExport Open(string root, bool verify = true, string expectedExportSha256 = null)
        {
            var cityLock = CityLock.Read(Path.Combine(root, "city.lock.json"));
            if (verify) cityLock.Verify(root);
            if (expectedExportSha256 != null && !string.Equals(expectedExportSha256, cityLock.ExportSha256, StringComparison.Ordinal))
                throw new InvalidDataException($"city export {cityLock.ExportSha256} is not the pinned {expectedExportSha256}");
            var layoutJson = Jn.Obj(MiniJson.Parse(File.ReadAllText(Path.Combine(root, "layout.json"))), "layout.json");
            if (Jn.Str(layoutJson, "schema") != Schema) throw new InvalidDataException($"layout.json schema is not {Schema}");
            var layout = CityLayout.From(layoutJson);
            var anchorsJson = Jn.Obj(MiniJson.Parse(File.ReadAllText(Path.Combine(root, "anchors.json"))), "anchors.json");
            var anchors = Jn.Arr(anchorsJson, "anchors").Select(a => CityAnchor.From(Jn.Obj(a, "anchor"))).ToList();
            return new CityExport(root, cityLock, layout, anchors);
        }

        public CityTile LoadTile(string key)
        {
            string json = Path.Combine(Root, "tiles", key + ".json");
            var index = Jn.Obj(MiniJson.Parse(File.ReadAllText(json)), json);
            var binary = Jn.Obj(index, "binary");
            byte[] bytes = File.ReadAllBytes(Path.Combine(Root, "tiles", Jn.Str(binary, "file")));
            return CityTile.From(index, bytes);
        }

        public CityCellMassing LoadCell(string key)
        {
            string json = Path.Combine(Root, "cells", key + ".json");
            return CityCellMassing.From(Jn.Obj(MiniJson.Parse(File.ReadAllText(json)), json));
        }

        public static string Sha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(bytes);
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    /// <summary>city.lock.json: generator commit, seed, per-file sha256, exportSha256 over the sorted "hash  path\n" lines.</summary>
    public sealed class CityLock
    {
        public string Commit { get; private set; }
        public double Seed { get; private set; }
        public string ExportSha256 { get; private set; }
        public SortedDictionary<string, string> Files { get; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

        public static CityLock Read(string path)
        {
            var o = Jn.Obj(MiniJson.Parse(File.ReadAllText(path)), path);
            if (Jn.Str(o, "schema") != CityExport.Schema) throw new InvalidDataException($"{path} schema is not {CityExport.Schema}");
            var l = new CityLock { Commit = Jn.Str(Jn.Obj(o, "generator"), "commit"), Seed = Jn.Num(o, "seed"), ExportSha256 = Jn.Str(o, "exportSha256") };
            foreach (var kv in Jn.Obj(o, "files")) l.Files[kv.Key] = kv.Value as string ?? throw new InvalidDataException($"files[{kv.Key}] is not a string");
            return l;
        }

        /// <summary>The export hash recomputed from the per-file hashes (what city-export.mjs writes).</summary>
        public string ComputeExportSha256()
        {
            var sb = new StringBuilder();
            foreach (var kv in Files) sb.Append(kv.Value).Append("  ").Append(kv.Key).Append('\n');
            return CityExport.Sha256Hex(Encoding.UTF8.GetBytes(sb.ToString()));
        }

        /// <summary>Hashes every listed file under <paramref name="root"/>; throws on the first missing or different one.</summary>
        public void Verify(string root)
        {
            if (ComputeExportSha256() != ExportSha256) throw new InvalidDataException("city.lock.json: exportSha256 does not match its file list");
            foreach (var kv in Files)
            {
                string file = Path.Combine(root, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(file)) throw new InvalidDataException($"city export file {kv.Key} is missing");
                string got = CityExport.Sha256Hex(File.ReadAllBytes(file));
                if (got != kv.Value) throw new InvalidDataException($"city export file {kv.Key} has sha256 {got}, the lock says {kv.Value}");
            }
        }
    }

    public readonly struct Rect2
    {
        public readonly double MinX, MinZ, MaxX, MaxZ;
        public Rect2(double minX, double minZ, double maxX, double maxZ) { MinX = minX; MinZ = minZ; MaxX = maxX; MaxZ = maxZ; }
        public double Width => MaxX - MinX;
        public double Depth => MaxZ - MinZ;
        public double CentreX => (MinX + MaxX) / 2;
        public double CentreZ => (MinZ + MaxZ) / 2;
        public bool Contains(double x, double z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
        public bool Overlaps(Rect2 o) => MinX < o.MaxX && o.MinX < MaxX && MinZ < o.MaxZ && o.MinZ < MaxZ;
        public static Rect2 FromBounds(Dictionary<string, object> b) => new Rect2(Jn.Num(b, "minX"), Jn.Num(b, "minZ"), Jn.Num(b, "maxX"), Jn.Num(b, "maxZ"));
        public static Rect2 FromArray(object a, string what)
        {
            var n = Jn.Nums(a, what);
            if (n.Length != 4) throw new FormatException($"{what} is not [x0, z0, x1, z1]");
            return new Rect2(n[0], n[1], n[2], n[3]);
        }
        public override string ToString() => $"[{MinX}, {MinZ}, {MaxX}, {MaxZ}]";
    }

    public sealed class CityGrid
    {
        public double Tile = 192, Cell = 768, TileAnchor = -48, CellAnchor = -432;

        public int TileOf(double v) => (int)Math.Floor((v - TileAnchor) / Tile);
        public int CellOf(double v) => (int)Math.Floor((v - CellAnchor) / Cell);
        public Rect2 TileBounds(int i, int j) => new Rect2(TileAnchor + i * Tile, TileAnchor + j * Tile, TileAnchor + (i + 1) * Tile, TileAnchor + (j + 1) * Tile);
        public Rect2 CellBounds(int ci, int cj) => new Rect2(CellAnchor + ci * Cell, CellAnchor + cj * Cell, CellAnchor + (ci + 1) * Cell, CellAnchor + (cj + 1) * Cell);
        public static string Key(int i, int j) => $"{i}_{j}";

        public static bool TryParseKey(string key, out int i, out int j)
        {
            i = j = 0;
            int at = key?.IndexOf('_', 1) ?? -1;
            return at > 0 && int.TryParse(key.Substring(0, at), out i) && int.TryParse(key.Substring(at + 1), out j);
        }
    }

    public sealed class StreetProfile
    {
        public string Class;
        public double KerbToKerb, RightOfWay, LanesPerDirection, Speed;
        /// <summary>Width of the median strip inside the kerb-to-kerb section (0 when the class has none).</summary>
        public double Median;
    }

    public sealed class CityStreet
    {
        public string Id, Class;
        public double X0, Z0, X1, Z1;
        public bool AlongX => Math.Abs(X1 - X0) >= Math.Abs(Z1 - Z0);
    }

    public sealed class CityDistrict
    {
        public string Id, Profile, Street;
        public double[][] Polygon;

        public Rect2 Bounds
        {
            get
            {
                double minX = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxZ = double.MinValue;
                foreach (var p in Polygon) { minX = Math.Min(minX, p[0]); maxX = Math.Max(maxX, p[0]); minZ = Math.Min(minZ, p[1]); maxZ = Math.Max(maxZ, p[1]); }
                return new Rect2(minX, minZ, maxX, maxZ);
            }
        }
    }

    public sealed class CityTileRef
    {
        public string Key, Cell;
        public int I, J;
        public Rect2 Bounds;
    }

    public sealed class CityCellRef
    {
        public string Key;
        public int I, J;
        public Rect2 Bounds;
        public string[] Tiles;
    }

    public sealed class CityLayout
    {
        public string World;
        public double Seed, Curb;
        public CityGrid Grid = new CityGrid();
        public readonly Dictionary<string, double> Storey = new Dictionary<string, double>(StringComparer.Ordinal);
        public readonly Dictionary<string, double> Lane = new Dictionary<string, double>(StringComparer.Ordinal);
        public string[] Classes;
        public readonly Dictionary<string, StreetProfile> Profiles = new Dictionary<string, StreetProfile>(StringComparer.Ordinal);
        public readonly List<CityStreet> Streets = new List<CityStreet>();
        public readonly List<CityDistrict> Districts = new List<CityDistrict>();
        public readonly List<CityTileRef> Tiles = new List<CityTileRef>();
        public readonly List<CityCellRef> Cells = new List<CityCellRef>();
        public double[] PlayerSpawn;
        public double PlayerSpawnYaw;

        public CityDistrict District(string id) => Districts.FirstOrDefault(d => d.Id == id);
        public CityTileRef Tile(string key) => Tiles.FirstOrDefault(t => t.Key == key);

        public static CityLayout From(Dictionary<string, object> o)
        {
            var l = new CityLayout { World = Jn.Str(o, "world"), Seed = Jn.Num(o, "seed"), Curb = Jn.Num(o, "curb") };
            var g = Jn.Obj(o, "grid");
            l.Grid = new CityGrid { Tile = Jn.Num(g, "tile"), Cell = Jn.Num(g, "cell"), TileAnchor = Jn.Num(g, "tileAnchor"), CellAnchor = Jn.Num(g, "cellAnchor") };
            foreach (var kv in Jn.Obj(o, "storey")) if (kv.Value is double d) l.Storey[kv.Key] = d;
            foreach (var kv in Jn.Obj(o, "lane")) if (kv.Value is double d) l.Lane[kv.Key] = d;
            l.Classes = Jn.Arr(o, "classes").Select(c => c as string ?? throw new FormatException("classes[] is not a string")).ToArray();
            foreach (var kv in Jn.Obj(o, "profiles"))
            {
                var p = Jn.Obj(kv.Value, kv.Key);
                double median = 0;
                foreach (var s in Jn.Arr(p, "strips")) { var strip = Jn.Obj(s, "strip"); if (Jn.Str(strip, "kind") == "median") median += Jn.Num(strip, "width"); }
                l.Profiles[kv.Key] = new StreetProfile
                {
                    Class = kv.Key, KerbToKerb = Jn.Num(p, "kerbToKerb"), RightOfWay = Jn.Num(p, "rightOfWay"),
                    LanesPerDirection = Jn.Num(p, "lanesPerDirection", 0), Speed = Jn.Num(p, "speed", 0), Median = median,
                };
            }
            foreach (var s in Jn.Arr(o, "streets"))
            {
                var so = Jn.Obj(s, "street");
                var line = Jn.Arr(so, "line");
                var a = Jn.Nums(line[0], "line[0]");
                var b = Jn.Nums(line[line.Count - 1], "line[-1]");
                l.Streets.Add(new CityStreet { Id = Jn.Str(so, "id"), Class = Jn.Str(so, "class"), X0 = a[0], Z0 = a[1], X1 = b[0], Z1 = b[1] });
            }
            foreach (var d in Jn.Arr(o, "districts"))
            {
                var dobj = Jn.Obj(d, "district");
                l.Districts.Add(new CityDistrict
                {
                    Id = Jn.Str(dobj, "id"), Profile = Jn.OptStr(dobj, "profile"), Street = Jn.OptStr(dobj, "street"),
                    Polygon = Jn.Arr(dobj, "polygon").Select(p => Jn.Nums(p, "polygon[]")).ToArray(),
                });
            }
            foreach (var t in Jn.Arr(o, "tiles"))
            {
                var to = Jn.Obj(t, "tile");
                l.Tiles.Add(new CityTileRef { Key = Jn.Str(to, "key"), I = (int)Jn.Num(to, "i"), J = (int)Jn.Num(to, "j"), Cell = Jn.Str(to, "cell"), Bounds = Rect2.FromBounds(Jn.Obj(to, "bounds")) });
            }
            foreach (var c in Jn.Arr(o, "cells"))
            {
                var co = Jn.Obj(c, "cell");
                l.Cells.Add(new CityCellRef
                {
                    Key = Jn.Str(co, "key"), I = (int)Jn.Num(co, "i"), J = (int)Jn.Num(co, "j"), Bounds = Rect2.FromBounds(Jn.Obj(co, "bounds")),
                    Tiles = Jn.Arr(co, "tiles").Select(x => x as string).ToArray(),
                });
            }
            if (Jn.Opt(o, "spawns") is Dictionary<string, object> spawns && Jn.Opt(spawns, "player") is Dictionary<string, object> player)
            {
                l.PlayerSpawn = Jn.Nums(Jn.Get(player, "position"), "spawns.player.position");
                l.PlayerSpawnYaw = Jn.Num(player, "yaw", 0);
            }
            return l;
        }
    }

    public sealed class CityAnchor
    {
        public string Name, Kind, Tile;
        public double X, Y, Z, Yaw;
        public double AheadX, AheadY, AheadZ;

        public static CityAnchor From(Dictionary<string, object> o)
        {
            var p = Jn.Nums(Jn.Get(o, "position"), "anchor.position");
            var a = Jn.Nums(Jn.Get(o, "ahead"), "anchor.ahead");
            return new CityAnchor
            {
                Name = Jn.Str(o, "name"), Kind = Jn.OptStr(o, "kind"), Tile = Jn.Str(o, "tile"),
                X = p[0], Y = p[1], Z = p[2], Yaw = Jn.Num(o, "yaw"), AheadX = a[0], AheadY = a[1], AheadZ = a[2],
            };
        }
    }

    // ---- tile binary rows (float64 little-endian, one struct per row; field order as the tile index lists) ------------------

    /// <summary>A road surface clipped to the tile, kerb to kerb, at y 0. Class indexes layout classes; Street layout streets (-1 alley).</summary>
    public struct RoadRow { public double X0, Z0, X1, Z1; public int Class, Street; }

    /// <summary>A raised island (block, edge band, median) with a kerb on every side, top at layout curb.</summary>
    public struct SlabRow { public double X0, Z0, X1, Z1; public int Kind, Block; public const int Block0 = 0, Edge = 1, Median = 2; }

    /// <summary>A flat painted or planted rectangle: centre, size, colour (0xRRGGBB, -1 none), kind (0 paint, 1 verge/pit, 2 apron).</summary>
    public struct FlatRow { public double X, Y, Z, Width, Depth; public int Colour, Kind; }

    /// <summary>A box: centre, size, yaw and pitch in radians (three.js order YXZ), colour, flags, facade (strings index, -1 none).</summary>
    public struct BoxRow
    {
        public double X, Y, Z, Width, Height, Depth, Yaw, Pitch;
        public int Colour, Flags, Facade;
        public const int Solid = 1, Hidden = 2, B9 = 4;
        public bool IsSolid => (Flags & Solid) != 0;
        public bool IsHidden => (Flags & Hidden) != 0;
    }

    /// <summary>A street tree: base point, scale (4.5 m of height per unit), yaw, species (0 oak, 1 conifer), crown colour.</summary>
    public struct TreeRow { public double X, Z, S, Yaw; public int Species, Crown; }

    public sealed class CitySite
    {
        public string Id, Archetype, Name, District, Block, Role;
        public double LotX, LotY, LotZ, LotYaw, Height;
        public Rect2 Bounds;
        /// <summary>Storey heights bottom to top (empty when the site has no storey list).</summary>
        public double[] Storeys = Array.Empty<double>();
        public string[] StoreyUses = Array.Empty<string>();
        /// <summary>Window sill height of the facade spec (0 when none).</summary>
        public double Sill;
    }

    public sealed class CityLamp
    {
        public string Id, Axis;
        public double X, Z, Yaw, Flip, BulbX, BulbY, BulbZ;
    }

    public sealed class CityPoint
    {
        public string Id, Kind;
        public double X, Y, Z, Yaw;
    }

    public sealed class CityBlock
    {
        public string Id, District;
        public Rect2 Extent;
    }

    public sealed class CityTile
    {
        public string Key, Cell;
        public int I, J;
        public Rect2 Bounds;
        public RoadRow[] Roads;
        public SlabRow[] Slabs;
        public FlatRow[] Flats;
        public BoxRow[] Boxes;
        public TreeRow[] Trees;
        public readonly List<CityBlock> Blocks = new List<CityBlock>();
        public readonly List<CitySite> Sites = new List<CitySite>();
        public readonly List<CityLamp> Lamps = new List<CityLamp>();
        public readonly List<CityPoint> Props = new List<CityPoint>();
        public readonly List<CityPoint> SignalPoles = new List<CityPoint>();
        public string[] AnchorNames = Array.Empty<string>();
        public int FacadeCount;

        static readonly Dictionary<string, string[]> Fields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["roads"] = new[] { "x0", "z0", "x1", "z1", "class", "street" },
            ["slabs"] = new[] { "x0", "z0", "x1", "z1", "kind", "block" },
            ["flats"] = new[] { "x", "y", "z", "width", "depth", "colour", "kind" },
            ["boxes"] = new[] { "x", "y", "z", "width", "height", "depth", "yaw", "pitch", "colour", "flags", "facade" },
            ["trees"] = new[] { "x", "z", "s", "yaw", "species", "crown" },
        };

        public static CityTile From(Dictionary<string, object> index, byte[] bin)
        {
            if (Jn.Str(index, "schema") != CityExport.Schema) throw new InvalidDataException($"tile schema is not {CityExport.Schema}");
            var binary = Jn.Obj(index, "binary");
            if ((int)Jn.Num(binary, "bytes") != bin.Length) throw new InvalidDataException($"tile {Jn.Str(index, "key")} binary is {bin.Length} bytes, the index says {Jn.Num(binary, "bytes")}");
            string sha = CityExport.Sha256Hex(bin);
            if (sha != Jn.Str(binary, "sha256")) throw new InvalidDataException($"tile {Jn.Str(index, "key")} binary sha256 differs from its index");
            var sections = Jn.Obj(binary, "sections");
            var t = new CityTile
            {
                Key = Jn.Str(index, "key"), I = (int)Jn.Num(index, "i"), J = (int)Jn.Num(index, "j"), Cell = Jn.Str(index, "cell"),
                Bounds = Rect2.FromBounds(Jn.Obj(index, "bounds")),
            };
            t.Roads = Rows(sections, "roads", bin, r => new RoadRow { X0 = r[0], Z0 = r[1], X1 = r[2], Z1 = r[3], Class = (int)r[4], Street = (int)r[5] });
            t.Slabs = Rows(sections, "slabs", bin, r => new SlabRow { X0 = r[0], Z0 = r[1], X1 = r[2], Z1 = r[3], Kind = (int)r[4], Block = (int)r[5] });
            t.Flats = Rows(sections, "flats", bin, r => new FlatRow { X = r[0], Y = r[1], Z = r[2], Width = r[3], Depth = r[4], Colour = (int)r[5], Kind = (int)r[6] });
            t.Boxes = Rows(sections, "boxes", bin, r => new BoxRow
            {
                X = r[0], Y = r[1], Z = r[2], Width = r[3], Height = r[4], Depth = r[5], Yaw = r[6], Pitch = r[7],
                Colour = (int)r[8], Flags = (int)r[9], Facade = (int)r[10],
            });
            t.Trees = Rows(sections, "trees", bin, r => new TreeRow { X = r[0], Z = r[1], S = r[2], Yaw = r[3], Species = (int)r[4], Crown = (int)r[5] });

            foreach (var b in Jn.Arr(index, "blocks"))
            {
                var bo = Jn.Obj(b, "block");
                t.Blocks.Add(new CityBlock { Id = Jn.Str(bo, "id"), District = Jn.OptStr(bo, "district"), Extent = Rect2.FromArray(Jn.Get(bo, "extent"), "block.extent") });
            }
            foreach (var s in Jn.Arr(index, "sites")) t.Sites.Add(Site(Jn.Obj(s, "site")));
            foreach (var l in Jn.Arr(index, "lamps"))
            {
                var lo = Jn.Obj(l, "lamp");
                var bulb = Jn.Nums(Jn.Get(lo, "bulb"), "lamp.bulb");
                t.Lamps.Add(new CityLamp
                {
                    Id = Jn.Str(lo, "id"), Axis = Jn.OptStr(lo, "axis"), X = Jn.Num(lo, "x"), Z = Jn.Num(lo, "z"), Yaw = Jn.Num(lo, "yaw", 0),
                    Flip = Jn.Num(lo, "flip", 1), BulbX = bulb[0], BulbY = bulb[1], BulbZ = bulb[2],
                });
            }
            foreach (var p in Jn.Arr(index, "props"))
            {
                var po = Jn.Obj(p, "prop");
                t.Props.Add(new CityPoint { Id = Jn.Str(po, "id"), Kind = Jn.OptStr(po, "kind"), X = Jn.Num(po, "x"), Y = Jn.Num(po, "y", 0), Z = Jn.Num(po, "z"), Yaw = Jn.Num(po, "yaw", 0) });
            }
            foreach (var p in Jn.Arr(index, "signalPoles"))
            {
                var po = Jn.Obj(p, "signal pole");
                t.SignalPoles.Add(new CityPoint { Id = Jn.Str(po, "id"), Kind = "signal", X = Jn.Num(po, "x"), Z = Jn.Num(po, "z"), Yaw = Jn.Num(po, "yaw", 0) });
            }
            t.AnchorNames = Jn.Arr(index, "anchors").Select(a => a as string).ToArray();
            t.FacadeCount = Jn.Arr(index, "strings").Count;
            return t;
        }

        static CitySite Site(Dictionary<string, object> o)
        {
            var lot = Jn.Obj(o, "lot");
            var bounds = Jn.Obj(o, "bounds");
            var min = Jn.Nums(Jn.Get(bounds, "min"), "site.bounds.min");
            var max = Jn.Nums(Jn.Get(bounds, "max"), "site.bounds.max");
            var site = new CitySite
            {
                Id = Jn.Str(o, "id"), Archetype = Jn.Str(o, "archetype"), Name = Jn.OptStr(o, "name"), District = Jn.OptStr(o, "district"),
                Block = Jn.OptStr(o, "block"), Role = Jn.OptStr(o, "role"),
                LotX = Jn.Num(lot, "x"), LotY = Jn.Num(lot, "y", 0), LotZ = Jn.Num(lot, "z"), LotYaw = Jn.Num(lot, "yaw", 0),
                Height = Jn.Num(o, "height", 0), Bounds = new Rect2(min[0], min[1], max[0], max[1]),
            };
            if (Jn.Opt(o, "storeys") is List<object> storeys)
            {
                site.Storeys = storeys.Select(s => Jn.Num(Jn.Obj(s, "storey"), "height")).ToArray();
                site.StoreyUses = storeys.Select(s => Jn.OptStr(Jn.Obj(s, "storey"), "use")).ToArray();
            }
            if (Jn.Opt(o, "facade") is Dictionary<string, object> facade && Jn.Opt(facade, "faces") is List<object> faces)
                site.Sill = FirstSill(faces);
            return site;
        }

        static double FirstSill(List<object> faces)
        {
            foreach (var f in faces)
                if (f is Dictionary<string, object> face && Jn.Opt(face, "rows") is List<object> rows)
                    foreach (var r in rows)
                        if (r is Dictionary<string, object> row && Jn.Opt(row, "bays") is List<object> bays)
                            foreach (var b in bays)
                                if (b is Dictionary<string, object> bay && Jn.Opt(bay, "glazing") is Dictionary<string, object> glazing && Jn.Opt(glazing, "sill") is double sill)
                                    return sill;
            return 0;
        }

        static T[] Rows<T>(Dictionary<string, object> sections, string name, byte[] bin, Func<double[], T> make)
        {
            var s = Jn.Obj(sections, name);
            var fields = Jn.Arr(s, "fields").Select(f => f as string).ToArray();
            if (!fields.SequenceEqual(Fields[name])) throw new InvalidDataException($"tile section {name} has fields [{string.Join(", ", fields)}], expected [{string.Join(", ", Fields[name])}]");
            int offset = (int)Jn.Num(s, "offset"), count = (int)Jn.Num(s, "count"), stride = (int)Jn.Num(s, "stride");
            if (stride != fields.Length * 8) throw new InvalidDataException($"tile section {name} stride {stride} is not {fields.Length} float64");
            if (offset < 0 || offset + count * stride > bin.Length) throw new InvalidDataException($"tile section {name} runs past the binary");
            var rows = new T[count];
            var r = new double[fields.Length];
            for (int i = 0; i < count; i++)
            {
                int at = offset + i * stride;
                for (int k = 0; k < r.Length; k++) r[k] = ReadDouble(bin, at + k * 8);
                rows[i] = make(r);
            }
            return rows;
        }

        static double ReadDouble(byte[] b, int at)
        {
            long bits = (long)b[at] | ((long)b[at + 1] << 8) | ((long)b[at + 2] << 16) | ((long)b[at + 3] << 24)
                | ((long)b[at + 4] << 32) | ((long)b[at + 5] << 40) | ((long)b[at + 6] << 48) | ((long)b[at + 7] << 56);
            return BitConverter.Int64BitsToDouble(bits);
        }
    }

    /// <summary>cells/&lt;key&gt;.json: the far-field massing (one prism per site) of a 768 m cell.</summary>
    public sealed class CityCellMassing
    {
        public string Cell;
        public readonly List<(string Site, string Archetype, Rect2 Rect, double Base, double Height)> Massing = new List<(string, string, Rect2, double, double)>();

        public static CityCellMassing From(Dictionary<string, object> o)
        {
            var c = new CityCellMassing { Cell = Jn.Str(o, "cell") };
            foreach (var m in Jn.Arr(o, "massing"))
            {
                var mo = Jn.Obj(m, "massing");
                c.Massing.Add((Jn.Str(mo, "site"), Jn.OptStr(mo, "archetype"), Rect2.FromArray(Jn.Get(mo, "rect"), "massing.rect"), Jn.Num(mo, "base"), Jn.Num(mo, "height")));
            }
            return c;
        }
    }
}
