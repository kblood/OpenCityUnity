using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Hud
{
    /// <summary>
    /// The wanted level under the health and armour (BACKLOG 17): five stars, the lit ones white, the rest faint. While a witness is on
    /// the phone the stars the call will add (at least the next one) blink; while the player is out of sight and the heat cools, the lit
    /// stars turn grey. Lane police-perception: while the police search (nobody sees him) the lit stars are hollow, outlines only.
    /// Drawn with painter2D (no texture, no font).
    /// </summary>
    public sealed class WantedStars : VisualElement
    {
        public const int Count = 5;
        public const float Size = 20f, Gap = 4f;
        /// <summary>Blinks per second of the stars a call will add.</summary>
        public const float BlinkHz = 3f;

        static readonly Color Lit = (Color)new Color32(0xf7, 0xf5, 0xef, 255);
        static readonly Color Incoming = (Color)new Color32(0xf0, 0xc7, 0x7e, 255);
        static readonly Color Cooling = (Color)new Color32(0x9a, 0xa0, 0x9e, 255);
        static readonly Color Empty = new Color(1f, 1f, 1f, 0.14f);
        static readonly Color Edge = new Color(0f, 0f, 0f, 0.75f);

        int lit, coming;
        bool reporting, cooling, blinkOn, hollow;

        /// <summary>Stars lit, stars up to which the calls being made blink, and whether those blink on now.</summary>
        public int Stars => lit;
        public int Coming => coming;
        public bool BlinkOn => blinkOn;
        public bool Grey => cooling && !reporting && lit > 0;
        /// <summary>The lit stars are outlines (the police search).</summary>
        public bool Hollow => hollow && lit > 0;

        public WantedStars()
        {
            name = "wanted-stars";
            pickingMode = PickingMode.Ignore;
            style.width = Count * Size + (Count - 1) * Gap;
            style.height = Size;
            style.flexShrink = 0;
            generateVisualContent += Draw;
        }

        /// <summary>Takes the model's wanted values; <paramref name="time"/> drives the blink (unscaled seconds). False when nothing is shown.</summary>
        public bool Apply(int stars, int pending, bool calling, bool cools, float time, bool searching = false)
        {
            stars = Mathf.Clamp(stars, 0, Count);
            int to = calling ? Mathf.Clamp(Mathf.Max(pending, stars + 1), 0, Count) : stars;
            bool blink = calling && Mathf.Repeat(time * BlinkHz, 1f) < 0.5f;
            if (stars != lit || to != coming || calling != reporting || cools != cooling || blink != blinkOn || searching != hollow)
            {
                lit = stars; coming = to; reporting = calling; cooling = cools; blinkOn = blink; hollow = searching;
                MarkDirtyRepaint();
            }
            return lit > 0 || reporting;
        }

        void Draw(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            for (int i = 0; i < Count; i++)
            {
                Color fill = i < lit ? (cooling && !reporting ? Cooling : Lit) : i < coming && blinkOn ? Incoming : Empty;
                Vector2 c = new Vector2(i * (Size + Gap) + Size * 0.5f, Size * 0.52f);
                p.BeginPath();
                for (int k = 0; k < 10; k++)
                {
                    float r = (k & 1) == 0 ? Size * 0.5f : Size * 0.21f;
                    float a = Mathf.PI * (-0.5f + k * 0.2f);
                    var v = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                    if (k == 0) p.MoveTo(v); else p.LineTo(v);
                }
                p.ClosePath();
                if (hollow && i < lit && !(reporting && blinkOn))
                {
                    // searching: the outline in the star's colour over a faint fill
                    p.fillColor = new Color(fill.r, fill.g, fill.b, 0.16f);
                    p.Fill();
                    p.strokeColor = fill;
                    p.lineWidth = 1.8f;
                    p.Stroke();
                    continue;
                }
                p.fillColor = fill;
                p.Fill();
                p.strokeColor = Edge;
                p.lineWidth = 1.2f;
                p.Stroke();
            }
        }
    }
}
