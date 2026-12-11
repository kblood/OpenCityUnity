using System;
using System.Collections.Generic;
using System.Linq;
using OpenCity.City;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// Marks an imported tile root that <see cref="CityLook"/> has dressed (or left as imported). A tile the city importer
    /// dressed at import (<see cref="baked"/>) carries its look in the scene, switched on, with what CityLook needs to take it
    /// over without building anything: the tier switches (markings, trees), the lamp lights and the kit report's counts.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LookTile : MonoBehaviour
    {
        public bool dressed;
        public bool context;

        [Header("Baked at import (empty on a tile dressed at runtime)")]
        public bool baked;
        public GameObject holder;
        public GameObject[] looks;
        public GameObject markingsDecals, markingsMesh;
        public LODGroup[] trees;
        public float[] treeSizes;
        public Renderer[] treeRenderers;
        public Light[] lamps;
        public int renderers, decals;
        public string[] vertexKinds;
        public int[] vertexCounts;
        public string[] archetypes;
        public int[] archetypeCounts;

        /// <summary>Set once <see cref="CityLook"/> has taken a baked tile over (not saved).</summary>
        [NonSerialized] public bool adopted;

        void Awake()
        {
            // A baked tile streams in with its look on; with the look off (U1's city-* routes, --no-look) it shows the
            // importer's flat mesh instead, as an undressed tile does.
            if (baked && !CityDressing.Enabled) ShowLook(false);
        }

        /// <summary>The baked look on and the importer's flat mesh off, or the other way round.</summary>
        public void ShowLook(bool on)
        {
            if (holder != null) holder.SetActive(on);
            if (looks != null) foreach (var look in looks) if (look != null) look.SetActive(on);
            var visual = transform.Find("Visual");
            if (visual != null && visual.TryGetComponent(out MeshRenderer flat)) flat.enabled = !on;
        }

        /// <summary>Records a finished dressing on the tag (the importer's bake), for the tile scene.</summary>
        public void Record(TileDress dress, KitReport report)
        {
            holder = dress.Holder != null ? dress.Holder.gameObject : null;
            looks = dress.Looks.Where(l => l != null).ToArray();
            markingsDecals = dress.Markings?.Decals;
            markingsMesh = dress.Markings?.Mesh;
            trees = dress.Trees != null ? dress.Trees.Groups.ToArray() : Array.Empty<LODGroup>();
            treeSizes = dress.Trees != null ? dress.Trees.Sizes.ToArray() : Array.Empty<float>();
            treeRenderers = dress.Trees != null ? dress.Trees.Renderers.ToArray() : Array.Empty<Renderer>();
            lamps = dress.Lamps.ToArray();
            renderers = report.Renderers;
            decals = report.Decals;
            vertexKinds = report.VerticesByKind.Keys.ToArray();
            vertexCounts = vertexKinds.Select(k => report.VerticesByKind[k]).ToArray();
            archetypes = report.SitesByArchetype.Keys.ToArray();
            archetypeCounts = archetypes.Select(k => report.SitesByArchetype[k]).ToArray();
        }

        /// <summary>The baked look as a dressing (for CityLook to take over) and its counts folded into <paramref name="report"/>.</summary>
        public TileDress Restore(KitReport report)
        {
            var dress = new TileDress
            {
                Holder = holder != null ? holder.transform : null,
                Markings = new StreetKit.Markings { Decals = markingsDecals, Mesh = markingsMesh },
                Lamps = new List<Light>(lamps ?? Array.Empty<Light>()),
                Complete = true,
            };
            if (looks != null) dress.Looks.AddRange(looks);
            if (trees != null && trees.Length > 0)
            {
                var forest = new TreeKit.Forest();
                forest.Groups.AddRange(trees);
                forest.Sizes.AddRange(treeSizes);
                forest.Renderers.AddRange(treeRenderers);
                dress.Trees = forest;
            }
            report.Renderers += renderers;
            report.Decals += decals;
            for (int i = 0; vertexKinds != null && i < vertexKinds.Length; i++) report.Add(vertexKinds[i], vertexCounts[i]);
            for (int i = 0; archetypes != null && i < archetypes.Length; i++)
            {
                report.SitesByArchetype.TryGetValue(archetypes[i], out int n);
                report.SitesByArchetype[archetypes[i]] = n + archetypeCounts[i];
            }
            return dress;
        }
    }
}
