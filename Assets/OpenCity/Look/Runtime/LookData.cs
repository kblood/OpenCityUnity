using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// The street-scene stub the look kit builds from (tools/look/look-stub.mjs writes it from the browser build's own
    /// generator, schema opencity-unity.look-stub.v2). Rows are flat float arrays, one number per field in <see cref="Fields"/>
    /// order, in the browser's right-handed frame (the kit mirrors x). Kept JsonUtility-shaped: no nested arrays, no
    /// dictionaries. <see cref="area"/> is U1's core tiles (the look route's anchors); sites, structures, bus stop panes and the
    /// street layer cover <see cref="streetArea"/> (the core and the context ring round it). v2 adds the light groups (each lit part names its group;
    /// <see cref="LightGroups"/> turns kind, business hours, darkness and the clock into levels), the light pools and the
    /// bus stop panes with their drawings (<see cref="paneAtlas"/>).
    /// </summary>
    [Serializable]
    public sealed class LookStub
    {
        public const string Schema = "opencity-unity.look-stub.v2";
        public const string ResourcePath = "OpenCityLook/Stub/ledger-heights.stub";

        public Source source;
        public string schema;
        public float[] area;
        public float[] streetArea;
        public float curb;
        public string[] archetypes;
        public string[] layers;
        public string[] roomKinds;
        public string[] propKinds;
        public string[] roadClasses;
        public string[] texts;
        public string[] paneKinds;
        public string[] poolSurfaces;
        public string[] groupIds;
        public LightKind[] lightKinds;
        public PaneAtlas paneAtlas;
        public Fields fields;
        public Anchor[] anchors;
        public Site[] sites;
        public float[] roads, slabs, flats, trees, props, lamps, poles, structures, groups, panes;

        [Serializable] public sealed class Source { public string repo, commit, tool; public bool dirty; }

        [Serializable]
        public sealed class Fields
        {
            public string[] boxes, glass, details, lit, signs, doors, pools, groups, panes, roads, slabs, flats, trees, props, lamps, poles, structures;
        }

        /// <summary>A light group kind (buildings/catalog.js LIGHT_KINDS and the look's shelter kinds): level by day, by night, and the cap when shut.</summary>
        [Serializable] public sealed class LightKind { public string name; public float day, night, closed; }

        /// <summary>The bus stop pane drawings (transit/shelter-view.js): columns x rows cells of cellWidth x cellHeight px.</summary>
        [Serializable] public sealed class PaneAtlas { public int columns, cellWidth, cellHeight, rows; }

        [Serializable] public sealed class Anchor { public string name, kind; public float[] position; public float yaw; }
        [Serializable] public sealed class Lot { public float x, y, z, yaw; }
        [Serializable] public sealed class Bounds { public float[] min, max; }
        [Serializable] public sealed class Storey { public string use; public float y, height; }
        [Serializable] public sealed class Wall { public int layer = -1; public float seed, wear; }

        [Serializable]
        public sealed class Site
        {
            public string id, archetype, name, block, role, style, palette;
            public Lot lot;
            public Bounds bounds;
            public float height;
            public Storey[] storeys;
            public Wall wall;
            public int roof = -1;
            public float[] boxes, glass, details, lit, signs, doors, pools;
        }

        /// <summary>Field index lookup for a row layout; throws when the stub lacks a field the kit needs.</summary>
        public static int Index(string[] layout, string field)
        {
            int i = Array.IndexOf(layout, field);
            if (i < 0) throw new InvalidDataException($"look stub: field '{field}' missing from [{string.Join(", ", layout)}]");
            return i;
        }

        public static LookStub FromGzip(byte[] gz)
        {
            using var input = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
            using var text = new MemoryStream();
            input.CopyTo(text);
            return FromJson(Encoding.UTF8.GetString(text.ToArray()));
        }

        public static LookStub FromJson(string json)
        {
            var stub = JsonUtility.FromJson<LookStub>(json);
            if (stub == null || stub.schema != Schema) throw new InvalidDataException($"look stub: schema {stub?.schema ?? "(none)"}, expected {Schema}");
            return stub;
        }

        /// <summary>The stub shipped in Resources (null when it is missing).</summary>
        public static LookStub LoadDefault()
        {
            var asset = Resources.Load<TextAsset>(ResourcePath);
            return asset == null ? null : FromGzip(asset.bytes);
        }

        /// <summary>
        /// The street layer of one rectangle [x0, x1) x [z0, z1) (browser frame), for dressing an imported tile: road strips
        /// are cut at its edges; slabs (by their centre), markings, trees, props, lamps, poles and structures belong to the
        /// one rectangle their position falls in, so neighbouring tiles never draw an item twice; the bus stop panes go with
        /// their shelters' structures. No sites (the tile's BuildingSite markers place those) and no anchors; everything else
        /// (the light groups among it) is shared with this stub.
        /// </summary>
        public LookStub Clip(float x0, float z0, float x1, float z1)
        {
            var f = fields;
            bool In(float x, float z) => x >= x0 && x < x1 && z >= z0 && z < z1;
            var clip = (LookStub)MemberwiseClone();
            clip.area = new[] { x0, z0, x1, z1 };
            clip.sites = Array.Empty<Site>();
            clip.anchors = Array.Empty<Anchor>();
            clip.roads = Keep(roads, f.roads, (r, i, row) =>
            {
                int a = r.Field("x0");
                row[a] = Mathf.Max(row[a], x0); row[a + 1] = Mathf.Max(row[a + 1], z0);
                row[a + 2] = Mathf.Min(row[a + 2], x1); row[a + 3] = Mathf.Min(row[a + 3], z1);
                return row[a + 2] - row[a] > 0.001f && row[a + 3] - row[a + 1] > 0.001f;
            });
            clip.slabs = Keep(slabs, f.slabs, (r, i, row) => { int a = r.Field("x0"); return In((row[a] + row[a + 2]) / 2, (row[a + 1] + row[a + 3]) / 2); });
            clip.flats = Keep(flats, f.flats, Point(x => In(x.x, x.z), "x", "z"));
            clip.trees = Keep(trees, f.trees, Point(x => In(x.x, x.z), "x", "z"));
            clip.props = Keep(props, f.props, Point(x => In(x.x, x.z), "x", "z"));
            clip.lamps = Keep(lamps, f.lamps, Point(x => In(x.x, x.z), "x", "z"));
            clip.poles = Keep(poles, f.poles, Point(x => In(x.x, x.z), "x", "z"));
            clip.structures = Keep(structures, f.structures, Point(x => In(x.x, x.z), "x", "z"));
            clip.panes = Keep(panes, f.panes, Point(x => In(x.x, x.z), "x", "z"));
            return clip;
        }

        /// <summary>
        /// Only the street furniture of the rectangle (its lamps, signal poles and props, clipped as <see cref="Clip"/> clips them, so
        /// a lamp's row here is its row in the dressed tile): cheap enough to take for every tile that streams in (lane smash-props).
        /// </summary>
        public LookStub ClipFurniture(float x0, float z0, float x1, float z1)
        {
            var f = fields;
            bool In(float x, float z) => x >= x0 && x < x1 && z >= z0 && z < z1;
            var clip = (LookStub)MemberwiseClone();
            clip.area = new[] { x0, z0, x1, z1 };
            clip.sites = Array.Empty<Site>();
            clip.anchors = Array.Empty<Anchor>();
            clip.roads = clip.slabs = clip.flats = clip.trees = clip.structures = clip.panes = Array.Empty<float>();
            clip.props = Keep(props, f.props, Point(x => In(x.x, x.z), "x", "z"));
            clip.lamps = Keep(lamps, f.lamps, Point(x => In(x.x, x.z), "x", "z"));
            clip.poles = Keep(poles, f.poles, Point(x => In(x.x, x.z), "x", "z"));
            return clip;
        }

        /// <summary>
        /// Only the tree rows of the rectangle (the rows <see cref="Clip"/> keeps, same <c>fields.trees</c> layout): the cheap
        /// take for every adopted tile's trunk colliders (<c>TileTrunks</c>), which leaves <see cref="ClipFurniture"/> blanking
        /// the trees.
        /// </summary>
        public float[] ClipTrees(float x0, float z0, float x1, float z1) =>
            Keep(trees, fields.trees, Point(x => x.x >= x0 && x.x < x1 && x.z >= z0 && x.z < z1, "x", "z"));

        delegate bool RowFilter(Rows rows, int index, float[] row);

        static RowFilter Point(Func<(float x, float z), bool> inside, string xField, string zField) =>
            (r, i, row) => inside((row[r.Field(xField)], row[r.Field(zField)]));

        /// <summary>The rows <paramref name="keep"/> accepts (it may edit the row copy it is handed).</summary>
        static float[] Keep(float[] data, string[] layout, RowFilter keep)
        {
            if (data == null || layout == null || layout.Length == 0) return data;
            var rows = new Rows(data, layout);
            var output = new List<float>();
            var row = new float[layout.Length];
            for (int i = 0; i < rows.Count; i++)
            {
                Array.Copy(data, i * layout.Length, row, 0, layout.Length);
                if (keep(rows, i, row)) output.AddRange(row);
            }
            return output.ToArray();
        }
    }

    /// <summary>A row view over a flat array: <c>rows[i, field]</c>.</summary>
    public readonly struct Rows
    {
        readonly float[] data;
        readonly string[] layout;
        public readonly int Count;
        public int Stride => layout.Length;

        public Rows(float[] data, string[] layout)
        {
            this.data = data ?? Array.Empty<float>();
            this.layout = layout;
            Count = layout.Length == 0 ? 0 : this.data.Length / layout.Length;
            if (layout.Length > 0 && this.data.Length % layout.Length != 0)
                throw new InvalidDataException($"look stub: {this.data.Length} values is not a whole number of {layout.Length}-field rows");
        }

        public int Field(string name) => LookStub.Index(layout, name);
        public bool Has(string name) => Array.IndexOf(layout, name) >= 0;
        public float this[int row, int field] => data[row * layout.Length + field];
    }
}
