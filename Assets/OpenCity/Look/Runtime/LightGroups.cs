using System;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// The look's light groups: every lit part of a site (shop ceiling panels and window glass, signs, fascias, OPEN placards,
    /// walkway and deck lights, residents' windows, light pools, the room fill behind shop glass) names one group in the look
    /// stub, and the group's level follows the browser's building runtime (GameSystems extensions/buildings runtime.js):
    /// its kind sets a day and a night level, mixed by darkness, and a business's group drops to its kind's closed level
    /// outside the business's hours (an owned property's light counts as shut: nobody owns one in the look). The levels live
    /// in one small texture (_OC_Groups, group i at (i &amp; 255, i &gt;&gt; 8)) the look shaders read, so a switch uploads one
    /// row and never touches a mesh or a material. Re-evaluated when darkness or the clock moves; a level that moved less
    /// than 0.02 keeps its old value, as the browser's runtime does.
    /// </summary>
    public sealed class LightGroups
    {
        public const int Width = 256;
        const float Step = 0.02f;

        readonly int[] kind, mode;
        readonly float[] open, close, levels;
        readonly LookStub.LightKind[] kinds;
        readonly Color[] pixels;
        float appliedDark = -1f, appliedHour = -1f;

        public int Count => kind.Length;
        public Texture2D Texture { get; }
        /// <summary>How often the levels were uploaded (a switch of any group).</summary>
        public int Uploads { get; private set; }

        public LightGroups(LookStub stub)
        {
            kinds = stub.lightKinds ?? Array.Empty<LookStub.LightKind>();
            var rows = new Rows(stub.groups, stub.fields.groups ?? Array.Empty<string>());
            int k = rows.Count > 0 ? rows.Field("kind") : 0, o = rows.Count > 0 ? rows.Field("open") : 0;
            int c = rows.Count > 0 ? rows.Field("close") : 0, m = rows.Count > 0 ? rows.Field("mode") : 0;
            kind = new int[rows.Count]; mode = new int[rows.Count]; open = new float[rows.Count]; close = new float[rows.Count];
            levels = new float[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                kind[i] = (int)rows[i, k]; open[i] = rows[i, o]; close[i] = rows[i, c]; mode[i] = (int)rows[i, m];
                if (kind[i] < 0 || kind[i] >= kinds.Length) throw new InvalidOperationException($"light group {i}: kind {kind[i]} is not in the stub's {kinds.Length} light kinds");
                levels[i] = -1f;
            }
            int height = Mathf.Max(1, (rows.Count + Width - 1) / Width);
            var format = SystemInfo.SupportsTextureFormat(TextureFormat.RFloat) ? TextureFormat.RFloat : TextureFormat.RHalf;
            Texture = new Texture2D(Width, height, format, false, true)
            {
                name = "OpenCity light groups", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontUnloadUnusedAsset | HideFlags.DontSave,
            };
            pixels = new Color[Width * height];
        }

        /// <summary>Is a business with these hours (0-24, close below open crosses midnight; open == close: always) trading at <paramref name="hour"/>? (runtime.js openAt)</summary>
        public static bool OpenAt(float open, float close, float hour)
        {
            float Wrap(float h) => ((h % 24f) + 24f) % 24f;
            float h = Wrap(hour), o = Wrap(open), c = close == 24f ? 24f : Wrap(close);
            if (Mathf.Approximately(o, c)) return true;
            return o < c ? h >= o && h < c : h >= o || h < c;
        }

        /// <summary>A group's level from its kind, darkness (0 day .. 1 night) and whether its business trades. (runtime.js lightLevel)</summary>
        public static float Level(LookStub.LightKind rule, float dark, bool trading)
        {
            float d = Mathf.Clamp01(dark);
            float level = rule.day + (rule.night - rule.day) * d;
            if (trading || rule.closed >= 1f) return level;
            return Mathf.Min(level, rule.closed * d); // a shut business keeps only a faint night glow
        }

        /// <summary>Is group <paramref name="i"/> trading at <paramref name="hour"/> (mode 0 always, 1 by its hours, 2 an owned property: never here)?</summary>
        public bool Trading(int i, float hour) => mode[i] switch { 0 => true, 1 => OpenAt(open[i], close[i], hour), _ => false };

        /// <summary>The current level of group <paramref name="i"/> (index from 0; -1 before the first update).</summary>
        public float LevelOf(int i) => levels[i];

        /// <summary>Re-evaluates every group for darkness and the clock; uploads when a level moved. True when it uploaded.</summary>
        public bool Update(float dark, float hour, bool force = false)
        {
            if (!force && Mathf.Approximately(dark, appliedDark) && Mathf.Approximately(hour, appliedHour)) return false;
            appliedDark = dark;
            appliedHour = hour;
            bool changed = force;
            for (int i = 0; i < levels.Length; i++)
            {
                float level = Level(kinds[kind[i]], dark, Trading(i, hour));
                if (levels[i] >= 0f && Mathf.Abs(level - levels[i]) <= Step && !force) continue;
                levels[i] = level;
                pixels[i] = new Color(level, 0f, 0f, 0f);
                changed = true;
            }
            if (!changed) return false;
            Texture.SetPixels(pixels);
            Texture.Apply(false, false);
            Uploads++;
            return true;
        }
    }
}
