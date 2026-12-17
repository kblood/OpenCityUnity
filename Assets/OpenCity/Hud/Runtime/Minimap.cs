using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Hud
{
    /// <summary>
    /// The browser's minimap (OpenCity src/game/navigation/hud.js and map.js) in UI Toolkit: a 154 px round panel on #172328 with a
    /// 1 px #92b3bb88 rim, the base raster (the game's own drawRealBase, tools/city-minimap.mjs) turning player-up: the map
    /// is rotated by heading minus 180 degrees about the player, at 52 m radius plus 1.65 m per m/s of speed up to 94 m. Mission
    /// blips are 8 px squares in the browser's colours, clamped to the rim when off the map; the player is the white arrow.
    /// The map is one element moved with transform styles, so a frame costs a few style writes and no texture upload.
    /// </summary>
    public sealed class Minimap : VisualElement
    {
        public const float Diameter = 154f, RimWidth = 1f;
        public const double BaseRadius = 52, MaxExtra = 42, ExtraPerSpeed = 1.65;
        const float BlipHalf = 4f;

        readonly VisualElement map = new VisualElement { name = "minimap-map", pickingMode = PickingMode.Ignore };
        readonly VisualElement blipLayer = new VisualElement { name = "minimap-blips", pickingMode = PickingMode.Ignore };
        readonly List<VisualElement> blips = new List<VisualElement>();
        readonly VisualElement arrow = new VisualElement { name = "minimap-player", pickingMode = PickingMode.Ignore };
        /// <summary>Lane police-perception: the wanted area, a circle under the blips.</summary>
        readonly VisualElement area = new VisualElement { name = "minimap-wanted-area", pickingMode = PickingMode.Ignore };
        Vector2 areaAt;
        float areaRadius;
        Color areaColour;
        /// <summary>The wanted area as drawn: shown, its centre offset from the panel centre (px), radius (px) and colour.</summary>
        public bool AreaShown => area.resolvedStyle.display != DisplayStyle.None && areaRadius > 0f;
        public Vector2 AreaOffset => areaAt;
        public float AreaRadiusPx => areaRadius;
        public Color AreaColour => areaColour;
        static readonly Color AreaRed = new Color(1f, 0.23f, 0.19f, 1f), AreaGrey = new Color(0.62f, 0.66f, 0.68f, 1f), AreaBlue = new Color(0.33f, 0.56f, 1f, 1f);
        /// <summary>Flashes per second of the searched area.</summary>
        public const float AreaFlashHz = 1.4f;
        Texture2D raster;
        double x0, z0, ppm = 1;
        /// <summary>The map element's layout size in px (the raster's), and the part of the panel the map covers.</summary>
        public Vector2 RasterSize { get; private set; }

        public Minimap()
        {
            name = "minimap";
            pickingMode = PickingMode.Ignore;
            style.width = Diameter; style.height = Diameter;
            style.borderTopLeftRadius = style.borderTopRightRadius = style.borderBottomLeftRadius = style.borderBottomRightRadius = Diameter / 2f;
            style.backgroundColor = (Color)new Color32(0x17, 0x23, 0x28, 255);
            Rim((Color)new Color32(0x92, 0xb3, 0xbb, 0x88));
            style.overflow = Overflow.Hidden;
            style.flexShrink = 0;

            map.style.position = Position.Absolute;
            Add(map);
            area.style.position = Position.Absolute;
            area.style.left = 0; area.style.top = 0; area.style.right = 0; area.style.bottom = 0;
            area.style.display = DisplayStyle.None;
            area.generateVisualContent += DrawArea;
            Add(area);
            blipLayer.style.position = Position.Absolute;
            blipLayer.style.left = 0; blipLayer.style.top = 0; blipLayer.style.right = 0; blipLayer.style.bottom = 0;
            Add(blipLayer);

            arrow.style.position = Position.Absolute;
            arrow.style.width = 16; arrow.style.height = 16;
            arrow.style.left = Diameter / 2f - 8f - RimWidth; arrow.style.top = Diameter / 2f - 8f - RimWidth;
            arrow.generateVisualContent += DrawArrow;
            Add(arrow);
        }

        void Rim(Color c)
        {
            style.borderTopWidth = style.borderRightWidth = style.borderBottomWidth = style.borderLeftWidth = RimWidth;
            style.borderTopColor = style.borderRightColor = style.borderBottomColor = style.borderLeftColor = c;
        }

        /// <summary>Sets the base raster: its pixels cover JS-frame x from <paramref name="minX"/>, z from <paramref name="minZ"/>, at <paramref name="pixelsPerMetre"/>.</summary>
        public void SetBase(Texture2D texture, double minX, double minZ, double pixelsPerMetre)
        {
            raster = texture; x0 = minX; z0 = minZ; ppm = pixelsPerMetre;
            if (texture == null) { map.style.backgroundImage = StyleKeyword.None; RasterSize = Vector2.zero; return; }
            map.style.backgroundImage = Background.FromTexture2D(texture);
            map.style.width = texture.width; map.style.height = texture.height;
            RasterSize = new Vector2(texture.width, texture.height);
        }

        /// <summary>The browser's radius: 52 m, plus 1.65 m per m/s of speed up to 42 m more.</summary>
        public static double RadiusFor(double speed) => BaseRadius + Math.Min(MaxExtra, speed * ExtraPerSpeed);

        /// <summary>Lane police-perception: while there is a wanted area the map zooms out (up to this radius, m) so its circle shows.</summary>
        public const double MaxWantedRadius = 240;

        /// <summary>The radius the map shows: <see cref="RadiusFor"/>, or wider so the wanted area (<paramref name="areaRadius"/> m round a
        /// centre <paramref name="areaDistance"/> m off) fits with a margin, up to <see cref="MaxWantedRadius"/>.</summary>
        public static double ViewRadius(double speed, double areaRadius, double areaDistance)
        {
            double r = RadiusFor(speed);
            if (areaRadius <= 0) return r;
            double fit = Math.Max(areaRadius * 1.2, areaDistance + areaRadius * 0.35);
            return Math.Max(r, Math.Min(MaxWantedRadius, fit));
        }

        double shownRadius;
        /// <summary>The radius drawn now (m): eases towards <see cref="ViewRadius"/> so the zoom does not jump.</summary>
        public double ShownRadius => shownRadius;

        /// <summary>Screen offset in px from the panel centre of the world point <paramref name="dx"/>, <paramref name="dz"/> metres from the player, for the map rotation.</summary>
        public static Vector2 Offset(double dx, double dz, double heading, double pixelsPerMetre)
        {
            double r = heading - Math.PI, c = Math.Cos(r), s = Math.Sin(r);
            return new Vector2((float)((dx * c - dz * s) * pixelsPerMetre), (float)((dx * s + dz * c) * pixelsPerMetre));
        }

        public void Apply(HudModel m)
        {
            bool wantedArea = m.WantedArea && m.WantedAreaRadius > 0;
            double areaDistance = wantedArea ? Math.Sqrt((m.WantedAreaX - m.MapX) * (m.WantedAreaX - m.MapX) + (m.WantedAreaZ - m.MapZ) * (m.WantedAreaZ - m.MapZ)) : 0;
            double target = ViewRadius(m.MapSpeed, wantedArea ? m.WantedAreaRadius : 0, areaDistance);
            // ease the zoom (about a second) when it changes by more than the speed's own few metres; the first frame snaps
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            shownRadius = shownRadius <= 0 || Math.Abs(target - shownRadius) < 3 ? target : shownRadius + (target - shownRadius) * (1 - Math.Exp(-3.0 * dt));
            double radius = shownRadius;
            double screenPpm = (Diameter / 2.0 - RimWidth) / radius;
            float half = Diameter / 2f - RimWidth;
            if (raster != null)
            {
                // The map pixel under the player pivots; left/top put it at the panel centre, rotate and scale turn about it.
                double ox = (m.MapX - x0) * ppm, oy = (m.MapZ - z0) * ppm;
                map.style.left = (float)(half - ox); map.style.top = (float)(half - oy);
                map.style.transformOrigin = new TransformOrigin((float)ox, (float)oy);
                map.style.rotate = new Rotate(new Angle((float)((m.Heading - Math.PI) * 180.0 / Math.PI), AngleUnit.Degree));
                float s = (float)(screenPpm / ppm);
                map.style.scale = new Scale(new Vector3(s, s, 1f));
            }
            ApplyArea(m, screenPpm, half);
            int count = 0;
            foreach (var b in m.Blips)
            {
                var v = Offset(b.X - m.MapX, b.Z - m.MapZ, m.Heading, screenPpm);
                float limit = half - BlipHalf - 1f, len = v.magnitude;
                if (len > limit) v *= limit / len;
                var e = Blip(count++);
                e.style.display = DisplayStyle.Flex;
                e.style.left = half + v.x - BlipHalf; e.style.top = half + v.y - BlipHalf;
                e.style.backgroundColor = Colour(b.Kind);
                float pulse = Mathf.Clamp01(b.Pulse);
                e.style.scale = new Scale(Vector3.one * (1f + 1.6f * pulse));
                e.style.opacity = 1f - 0.55f * pulse;
                float round = b.Kind == BlipKind.Witness ? BlipHalf : 0f;
                e.style.borderTopLeftRadius = e.style.borderTopRightRadius = e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = round;
            }
            for (int i = count; i < blips.Count; i++) blips[i].style.display = DisplayStyle.None;
        }

        void ApplyArea(HudModel m, double screenPpm, float half)
        {
            bool on = m.WantedArea && m.WantedAreaRadius > 0;
            area.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (!on) { areaRadius = 0f; return; }
            areaAt = Offset(m.WantedAreaX - m.MapX, m.WantedAreaZ - m.MapZ, m.Heading, screenPpm);
            areaRadius = (float)(m.WantedAreaRadius * screenPpm);
            // red while they have him; searching, it flashes grey and blue
            areaColour = m.WantedAreaPursuit ? AreaRed : Mathf.Repeat(Time.unscaledTime * AreaFlashHz, 1f) < 0.5f ? AreaGrey : AreaBlue;
            area.MarkDirtyRepaint();
        }

        void DrawArea(MeshGenerationContext ctx)
        {
            if (areaRadius <= 0f) return;
            var p = ctx.painter2D;
            float half = Diameter / 2f - RimWidth;
            Vector2 c = new Vector2(half, half) + areaAt;
            p.BeginPath();
            p.Arc(c, areaRadius, 0f, 360f);
            p.ClosePath();
            p.fillColor = new Color(areaColour.r, areaColour.g, areaColour.b, 0.22f);
            p.Fill();
            p.strokeColor = new Color(areaColour.r, areaColour.g, areaColour.b, 0.9f);
            p.lineWidth = 2f;
            p.Stroke();
        }

        /// <summary>The blip elements in use, for the layout test.</summary>
        public IEnumerable<VisualElement> VisibleBlips()
        {
            foreach (var e in blips) if (e.resolvedStyle.display != DisplayStyle.None) yield return e;
        }

        VisualElement Blip(int i)
        {
            while (blips.Count <= i)
            {
                var e = new VisualElement { name = "minimap-blip", pickingMode = PickingMode.Ignore };
                e.style.position = Position.Absolute;
                e.style.width = BlipHalf * 2f; e.style.height = BlipHalf * 2f;
                blips.Add(e);
                blipLayer.Add(e);
            }
            return blips[i];
        }

        static Color Colour(BlipKind kind) => kind switch
        {
            BlipKind.MissionObjective => (Color)new Color32(0x65, 0xe6, 0xd2, 255),
            BlipKind.MissionTarget => (Color)new Color32(0xfa, 0xe0, 0x8a, 255),
            BlipKind.MissionEnemy => (Color)new Color32(0xfc, 0x69, 0x72, 255),
            BlipKind.MissionStart => (Color)new Color32(0xef, 0xbc, 0x65, 255),
            BlipKind.Safehouse => (Color)new Color32(0x9f, 0xe5, 0xfa, 255),
            // a police car (the browser's map.js: #fc6972, blinking #fff4dc while the player is wanted)
            BlipKind.Police => (Color)new Color32(0xfc, 0x69, 0x72, 255),
            BlipKind.PoliceAlert => (Color)new Color32(0xff, 0xf4, 0xdc, 255),
            // a witness calling the police (lane witness-stop): red, pulsing
            BlipKind.Witness => (Color)new Color32(0xff, 0x3b, 0x30, 255),
            _ => (Color)new Color32(0xd4, 0xa9, 0xff, 255),
        };

        static void DrawArrow(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            p.fillColor = Color.white;
            p.BeginPath();
            p.MoveTo(new Vector2(8, 0));
            p.LineTo(new Vector2(13, 13));
            p.LineTo(new Vector2(8, 11));
            p.LineTo(new Vector2(3, 13));
            p.ClosePath();
            p.Fill();
        }
    }
}
