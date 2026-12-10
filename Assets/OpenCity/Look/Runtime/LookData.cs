using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// The street-scene stub the look kit builds from until U1's importer lands (tools/look/look-stub.mjs writes it from the
    /// browser build's own generator, schema opencity-unity.look-stub.v1). Rows are flat float arrays, one number per field in
    /// <see cref="Fields"/> order, in the browser's right-handed frame (the kit mirrors x). Kept JsonUtility-shaped: no nested
    /// arrays, no dictionaries.
    /// </summary>
    [Serializable]
    public sealed class LookStub
    {
        public const string Schema = "opencity-unity.look-stub.v1";
        public const string ResourcePath = "OpenCityLook/Stub/ledger-heights.stub";

        public Source source;
        public string schema;
        public float[] area;
        public float curb;
        public string[] archetypes;
        public string[] layers;
        public string[] roomKinds;
        public string[] propKinds;
        public string[] roadClasses;
        public string[] texts;
        public Fields fields;
        public Anchor[] anchors;
        public Site[] sites;
        public float[] roads, slabs, flats, trees, props, lamps, poles, structures;

        [Serializable] public sealed class Source { public string repo, commit, tool; public bool dirty; }

        [Serializable]
        public sealed class Fields
        {
            public string[] boxes, glass, details, lit, signs, doors, roads, slabs, flats, trees, props, lamps, poles, structures;
        }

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
            public float[] boxes, glass, details, lit, signs, doors;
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
