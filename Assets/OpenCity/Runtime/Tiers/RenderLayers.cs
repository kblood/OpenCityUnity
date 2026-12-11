using UnityEngine;

namespace OpenCity.Tiers
{
    /// <summary>
    /// The game's rendering layers (Renderer.renderingLayerMask, DecalProjector.renderingLayerMask; URP's decal layers are on
    /// in the LOW, MEDIUM and HIGH renderers). A decal paints a pixel only when its mask shares a bit with the mask of the
    /// renderer drawn there, so surfaces opt in to the paint meant for them and everything else is left alone.
    /// <list type="bullet">
    /// <item><see cref="Default"/>: every renderer has it unless it is set otherwise (lights and shadows use it too).</item>
    /// <item><see cref="StreetPaint"/>: the street ground (asphalt, paving) that road-marking decals paint. The marking
    /// projectors are 0.3 m deep, so without it a foot or a tyre within 15 cm of a stripe took the stripe's paint.</item>
    /// <item><see cref="Characters"/>: people (the player, later the crowd). Never in a street decal's mask.</item>
    /// </list>
    /// Bits only, no names in ProjectSettings (the tag manager is the platform lane's): the masks are set from code.
    /// </summary>
    public static class RenderLayers
    {
        public const uint Default = 1u << 0;
        public const uint StreetPaint = 1u << 1;
        public const uint Characters = 1u << 2;

        /// <summary>Puts every renderer under <paramref name="root"/> on <paramref name="layers"/> as well as what it has.</summary>
        public static void Add(GameObject root, uint layers)
        {
            if (root == null) return;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.renderingLayerMask |= layers;
        }
    }
}
