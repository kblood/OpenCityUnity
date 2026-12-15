using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// The bike's lamp emission, as the car's (GameSystems CarkitVisual.SetLamps): each renderer of every LOD whose material slot is
    /// Lamp_Head, Lamp_Tail or Lamp_Indicator gets _EmissionColor through a per-material-index MaterialPropertyBlock, so the
    /// shared materials stay batched. The TwoWheel materials keep a black emission at rest with the URP emission variant built
    /// (TwoWheelAssetBuilder), so the lamp colour comes from here: the slot's base colour (the lens colour) times an intensity
    /// on the linear colour. Head: lit with the lights. Tail: lit with the lights, brighter while braking (the motorcycle's
    /// brake light also works with the lights off, as a road bike's does). Indicators stay dark (optional, not wired).
    /// </summary>
    public sealed class BikeLamps
    {
        public const float HeadIntensity = 3f, TailIntensity = 1.2f, BrakeIntensity = 4f;
        public const string Head = "Lamp_Head", Tail = "Lamp_Tail", Indicator = "Lamp_Indicator";
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor"), BaseColorId = Shader.PropertyToID("_BaseColor");

        struct Slot { public Renderer Renderer; public int Index; public Color Colour; public int Channel; }

        readonly List<Slot> slots = new List<Slot>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        readonly bool brakeLight;
        int litMask = -1;

        public int HeadSlots { get; }
        public int TailSlots { get; }
        public int IndicatorSlots { get; }
        public bool HeadLit => (litMask & 1) != 0;
        public bool TailLit => (litMask & 2) != 0;
        public bool BrakeLit => (litMask & 4) != 0;

        public BikeLamps(Transform model, bool motorcycle)
        {
            brakeLight = motorcycle;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var m = materials[i];
                    if (m == null) continue;
                    int channel = m.name.StartsWith(Head, System.StringComparison.Ordinal) ? 0
                        : m.name.StartsWith(Tail, System.StringComparison.Ordinal) ? 1
                        : m.name.StartsWith(Indicator, System.StringComparison.Ordinal) ? 2 : -1;
                    if (channel < 0) continue;
                    Color colour = m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : Color.white;
                    slots.Add(new Slot { Renderer = r, Index = i, Colour = colour, Channel = channel });
                    if (channel == 0) HeadSlots++;
                    else if (channel == 1) TailSlots++;
                    else IndicatorSlots++;
                }
            }
        }

        /// <summary>Lights on or off, and the brake (0..1) for the tail lamp.</summary>
        public void Set(bool lights, double brake)
        {
            bool braking = brake > 0.05 && (lights || brakeLight);
            int mask = (lights ? 1 : 0) | (lights ? 2 : 0) | (braking ? 4 : 0);
            if (mask == litMask) return;
            litMask = mask;
            foreach (var s in slots)
            {
                float intensity = s.Channel == 0 ? (lights ? HeadIntensity : 0f)
                    : s.Channel == 1 ? (braking ? BrakeIntensity : lights ? TailIntensity : 0f) : 0f;
                s.Renderer.GetPropertyBlock(block, s.Index);
                // intensity on the linear colour (SetColor takes gamma-space colours)
                block.SetColor(EmissionId, intensity > 0f ? (s.Colour.linear * intensity).gamma : Color.black);
                s.Renderer.SetPropertyBlock(block, s.Index);
            }
        }
    }
}
