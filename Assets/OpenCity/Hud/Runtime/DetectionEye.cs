using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Hud
{
    /// <summary>
    /// Lane police-perception (BACKLOG 54): how near the police are to recognising the player, an eye under the wanted stars. The
    /// outline is always drawn; the arc round the iris fills with the highest sighting confidence of any officer or unit, white to amber,
    /// and the whole eye turns red once one has identified him. The same drawing marks each officer or unit on screen
    /// (<see cref="Draw"/>). Drawn with painter2D (no texture, no font).
    /// </summary>
    public sealed class DetectionEye : VisualElement
    {
        public const float Width = 34f, Height = 22f;
        static readonly Color Outline = (Color)new Color32(0xf7, 0xf5, 0xef, 235);
        static readonly Color Amber = (Color)new Color32(0xf0, 0xb4, 0x4c, 255);
        static readonly Color Red = (Color)new Color32(0xff, 0x45, 0x3a, 255);
        static readonly Color Shade = new Color(0f, 0f, 0f, 0.55f);

        float fill;
        bool identified;
        public float Fill => fill;
        public bool Identified => identified;

        public DetectionEye()
        {
            name = "wanted-eye";
            pickingMode = PickingMode.Ignore;
            style.width = Width; style.height = Height;
            style.flexShrink = 0;
            generateVisualContent += ctx => Draw(ctx.painter2D, new Vector2(Width / 2f, Height / 2f), Width, fill, identified);
        }

        /// <summary>Takes the confidence (0..1) and whether he is identified; false when there is nothing to show.</summary>
        public bool Apply(float detection, bool spotted)
        {
            detection = Mathf.Clamp01(detection);
            if (spotted) detection = 1f;
            if (Mathf.Abs(detection - fill) > 0.004f || spotted != identified)
            {
                fill = detection; identified = spotted;
                MarkDirtyRepaint();
            }
            return fill > 0.01f || identified;
        }

        /// <summary>The colour of an eye <paramref name="fill"/> full: white, amber, red once identified.</summary>
        public static Color Colour(float fill, bool spotted) => spotted ? Red : Color.Lerp(Outline, Amber, Mathf.Clamp01(fill * 1.4f));

        /// <summary>An eye <paramref name="width"/> px wide centred on <paramref name="c"/>, its iris arc <paramref name="fill"/> full.</summary>
        public static void Draw(Painter2D p, Vector2 c, float width, float fill, bool spotted)
        {
            float w = width * 0.5f, h = width * 0.3f, iris = width * 0.2f;
            Color ink = Colour(fill, spotted);
            // the almond: two arcs through the corners
            p.BeginPath();
            p.MoveTo(c + new Vector2(-w, 0f));
            p.BezierCurveTo(c + new Vector2(-w * 0.45f, -h * 1.25f), c + new Vector2(w * 0.45f, -h * 1.25f), c + new Vector2(w, 0f));
            p.BezierCurveTo(c + new Vector2(w * 0.45f, h * 1.25f), c + new Vector2(-w * 0.45f, h * 1.25f), c + new Vector2(-w, 0f));
            p.ClosePath();
            p.fillColor = Shade;
            p.Fill();
            p.strokeColor = ink;
            p.lineWidth = Mathf.Max(1.2f, width * 0.06f);
            p.Stroke();
            // the iris: faint ring, the filled part of it, the pupil
            p.BeginPath();
            p.Arc(c, iris, 0f, 360f);
            p.strokeColor = new Color(ink.r, ink.g, ink.b, 0.25f);
            p.lineWidth = Mathf.Max(1.5f, width * 0.08f);
            p.Stroke();
            if (fill > 0.01f)
            {
                p.BeginPath();
                p.Arc(c, iris, -90f, -90f + 360f * Mathf.Clamp01(fill));
                p.strokeColor = ink;
                p.Stroke();
            }
            p.BeginPath();
            p.Arc(c, iris * (0.35f + 0.25f * fill), 0f, 360f);
            p.fillColor = ink;
            p.Fill();
        }
    }
}
