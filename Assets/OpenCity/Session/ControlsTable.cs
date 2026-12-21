using System;
using System.Collections.Generic;
using GameSystems.Saves;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// BACKLOG 65: the game's controls, one table (Resources/OpenCityControls.json) that the F1 sheet and the pause menu's Controls
    /// page draw and that <c>tools/controls-sheet.mjs</c> writes into the README. Sections in order, rows of the keyboard and mouse
    /// keys, the gamepad's (Xbox names; empty: none) and what they do. Built from the input code, not from memory: a lane that adds
    /// or moves a key changes the JSON and reruns the tool.
    /// <para>BACKLOG 76 (v2): the cells are templates, {id} the keys bound to an action and {pad:id} its pad button
    /// (<see cref="KeyBindings.Text"/>), so the sheet shows the player's own bindings; the file's actions are
    /// <see cref="KeyBindings"/>' catalog.</para>
    /// </summary>
    public sealed class ControlsTable
    {
        public const string Resource = "OpenCityControls";
        public const string Schema = "opencity.controls.v2";

        /// <summary>A row's cells as templates ("{ride}", "{pad:ride}, {pad:enter} (hold)").</summary>
        public sealed class Row
        {
            public string Keys, Pad, What;

            /// <summary>The cells with the current bindings in ("Shift+F", "LB + X, X (hold)").</summary>
            public string KeysText => KeyBindings.Text(Keys);
            public string PadText => KeyBindings.Text(Pad);
            public string WhatText => KeyBindings.Text(What);
        }

        public sealed class Section
        {
            public string Id, Title, Note;
            public readonly List<Row> Rows = new List<Row>();

            public string NoteText => string.IsNullOrEmpty(Note) ? "" : KeyBindings.Text(Note);
        }

        public readonly List<Section> Sections = new List<Section>();

        public int RowCount
        {
            get { int n = 0; foreach (var s in Sections) n += s.Rows.Count; return n; }
        }

        public Section Find(string id) => Sections.Find(s => s.Id == id);

        static ControlsTable loaded;

        /// <summary>The table shipped with the game (read once).</summary>
        public static ControlsTable Load()
        {
            if (loaded != null) return loaded;
            var asset = Resources.Load<TextAsset>(Resource);
            if (asset == null) throw new InvalidOperationException($"Resources/{Resource}.json is missing");
            loaded = Parse(asset.text);
            Resources.UnloadAsset(asset);
            return loaded;
        }

        /// <summary>Reads the JSON (the saves kit's reflection-free reader, so IL2CPP strips nothing it needs).</summary>
        public static ControlsTable Parse(string json)
        {
            if (!(SaveJson.Parse(json) is Dictionary<string, object> root)) throw new FormatException("the controls table is not a JSON object");
            if (!(root.TryGetValue("schema", out object schema) && schema as string == Schema)) throw new FormatException($"the controls table is not {Schema}");
            if (!(root.TryGetValue("sections", out object list) && list is List<object> sections)) throw new FormatException("the controls table has no sections");
            var table = new ControlsTable();
            foreach (object item in sections)
            {
                if (!(item is Dictionary<string, object> s)) throw new FormatException("a section is not an object");
                var section = new Section { Id = Str(s, "id"), Title = Str(s, "title"), Note = Str(s, "note") };
                if (string.IsNullOrEmpty(section.Id) || string.IsNullOrEmpty(section.Title)) throw new FormatException("a section lacks its id or title");
                if (!(s.TryGetValue("rows", out object r) && r is List<object> rows)) throw new FormatException($"section {section.Id} has no rows");
                foreach (object row in rows)
                {
                    if (!(row is List<object> cells) || cells.Count != 3) throw new FormatException($"a row of {section.Id} is not [keys, pad, what]");
                    section.Rows.Add(new Row { Keys = cells[0] as string ?? "", Pad = cells[1] as string ?? "", What = cells[2] as string ?? "" });
                }
                table.Sections.Add(section);
            }
            return table;
        }

        static string Str(Dictionary<string, object> map, string key) => map.TryGetValue(key, out object v) ? v as string : null;

        /// <summary>
        /// The sections split into <paramref name="columns"/> runs in their order, as even as can be by <paramref name="weight"/> (a
        /// section's height), the tallest column as short as possible. Returns the index of each column's first section.
        /// </summary>
        public static int[] Split(IReadOnlyList<float> weight, int columns)
        {
            int n = weight.Count;
            columns = Math.Max(1, Math.Min(columns, Math.Max(1, n)));
            // best[k][i]: the least tallest column putting sections i.. into k columns
            var best = new float[columns + 1, n + 1];
            var cut = new int[columns + 1, n + 1];
            var sum = new float[n + 1];
            for (int i = n - 1; i >= 0; i--) sum[i] = sum[i + 1] + weight[i];
            for (int i = 0; i <= n; i++) { best[1, i] = sum[i]; cut[1, i] = n; }
            for (int k = 2; k <= columns; k++)
                for (int i = 0; i <= n; i++)
                {
                    best[k, i] = float.MaxValue;
                    for (int j = Math.Min(i + 1, n); j <= n; j++) // a column takes one section at least while there are any
                    {
                        float tall = Math.Max(sum[i] - sum[j], best[k - 1, j]);
                        if (tall < best[k, i]) { best[k, i] = tall; cut[k, i] = j; }
                    }
                }
            var starts = new int[columns];
            for (int k = columns, i = 0, c = 0; c < columns; k--, c++)
            {
                starts[c] = i;
                i = cut[k, i];
            }
            return starts;
        }
    }
}
