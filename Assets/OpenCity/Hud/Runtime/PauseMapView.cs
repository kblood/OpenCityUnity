using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Hud
{
    /// <summary>
    /// The pause map (BACKLOG 60): the whole city north-up (<see cref="CityMapRaster"/>), panned and zoomed by its host, with the district
    /// names, the wanted area, the GPS route, every blip of the HUD model, the waypoint and the player's arrow; a legend beside it and the
    /// controls under it. Positions are JS frame (x right, z down). The host (OpenCity.Session.MapScreen) reads the devices and calls
    /// <see cref="Pan"/>, <see cref="ZoomAt"/> and <see cref="ViewportToWorld"/>; the view only draws.
    /// </summary>
    public sealed class PauseMapView : VisualElement
    {
        public const float MaxZoom = 7f, HeaderHeight = 76f, FooterHeight = 64f, LegendWidth = 300f, Margin = 40f;
        static readonly Color Ink = (Color)new Color32(0xf7, 0xf5, 0xef, 255), Caption = (Color)new Color32(0xbd, 0xc9, 0xc5, 255), Accent = (Color)new Color32(0xf0, 0xc7, 0x7e, 255);
        static readonly Color Rule = new Color(230f / 255f, 235f / 255f, 220f / 255f, 0.22f);

        readonly VisualElement viewport = new VisualElement { name = "map-viewport", pickingMode = PickingMode.Ignore };
        readonly VisualElement image = new VisualElement { name = "map-image", pickingMode = PickingMode.Ignore };
        readonly VisualElement labels = new VisualElement { name = "map-labels", pickingMode = PickingMode.Ignore };
        readonly VisualElement overlay = new VisualElement { name = "map-overlay", pickingMode = PickingMode.Ignore };
        readonly Label status, hints;
        readonly List<(Label label, double x, double z)> districtLabels = new List<(Label, double, double)>();
        CityMapData city;
        double ppm = 1;
        HudModel model;
        float minZoom = 0.5f;
        /// <summary>The legend's search-area swatch: it flashes grey and blue with the circle on the map.</summary>
        VisualElement searchSwatch;

        /// <summary>The map's centre (JS frame) and scale (panel px per metre).</summary>
        public double CenterX { get; private set; }
        public double CenterZ { get; private set; }
        public float Zoom { get; private set; } = 1.2f;
        public float MinZoom => minZoom;
        /// <summary>The crosshair in the middle of the map (keyboard and gamepad set the waypoint there).</summary>
        public bool Crosshair = true;
        public VisualElement Viewport => viewport;
        public Vector2 ViewSize => new Vector2(viewport.resolvedStyle.width, viewport.resolvedStyle.height);
        public CityMapData City => city;

        public PauseMapView()
        {
            name = "pause-map";
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = style.right = style.top = style.bottom = 0;
            style.backgroundColor = new Color(0.04f, 0.06f, 0.07f, 1f); // opaque: the paused game and its HUD do not show through

            var header = new VisualElement { name = "map-header", pickingMode = PickingMode.Ignore };
            header.style.position = Position.Absolute;
            header.style.left = Margin; header.style.right = Margin; header.style.top = 0; header.style.height = HeaderHeight;
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.justifyContent = Justify.SpaceBetween;
            Add(header);
            Text(header, "map-title", "MAP", 30, Ink, true, 5);
            status = Text(header, "map-status", "", 19, Accent, true);

            viewport.style.position = Position.Absolute;
            viewport.style.left = Margin; viewport.style.top = HeaderHeight; viewport.style.right = Margin * 2 + LegendWidth; viewport.style.bottom = FooterHeight;
            viewport.style.overflow = Overflow.Hidden;
            viewport.style.backgroundColor = (Color)CityMapRaster.Sea;
            Frame(viewport, Rule);
            Add(viewport);
            image.style.position = Position.Absolute;
            image.style.transformOrigin = new TransformOrigin(0, 0);
            viewport.Add(image);
            labels.style.position = Position.Absolute;
            labels.style.left = labels.style.top = labels.style.right = labels.style.bottom = 0;
            viewport.Add(labels);
            overlay.style.position = Position.Absolute;
            overlay.style.left = overlay.style.top = overlay.style.right = overlay.style.bottom = 0;
            overlay.generateVisualContent += Draw;
            viewport.Add(overlay);

            var legend = new VisualElement { name = "map-legend", pickingMode = PickingMode.Ignore };
            legend.style.position = Position.Absolute;
            legend.style.right = Margin; legend.style.top = HeaderHeight; legend.style.width = LegendWidth;
            legend.style.paddingLeft = legend.style.paddingRight = 18;
            legend.style.paddingTop = legend.style.paddingBottom = 16;
            legend.style.backgroundColor = new Color(20f / 255f, 30f / 255f, 33f / 255f, 1f);
            Frame(legend, Rule);
            Add(legend);
            Text(legend, "map-legend-title", "LEGEND", 17, Caption, true, 3).style.marginBottom = 10;
            LegendRow(legend, "You", Color.white, Shape.Arrow);
            LegendRow(legend, MapStyle.Name(BlipKind.Waypoint), MapStyle.Colour(BlipKind.Waypoint), Shape.Diamond);
            LegendRow(legend, "GPS route", MapStyle.WaypointRoute, Shape.Line);
            LegendRow(legend, "Mission route", MapStyle.ObjectiveRoute, Shape.Line);
            foreach (var k in new[] { BlipKind.MissionStart, BlipKind.MissionObjective, BlipKind.MissionTarget, BlipKind.MissionEnemy, BlipKind.Shop, BlipKind.Hospital, BlipKind.PoliceStation, BlipKind.Police, BlipKind.Car, BlipKind.LastCar, BlipKind.Garage, BlipKind.OwnedCar, BlipKind.Dealer, BlipKind.Cash, BlipKind.Crime })
                LegendRow(legend, MapStyle.Name(k), MapStyle.Colour(k), MapStyle.Round(k) ? Shape.Circle : MapStyle.Diamond(k) ? Shape.Diamond : Shape.Square);
            // the wanted area as the map draws it (MapStyle): red in pursuit, flashing grey and blue while the police search
            LegendRow(legend, WantedAreaName, MapStyle.WantedArea, Shape.Ring);
            searchSwatch = LegendRow(legend, SearchAreaName, MapStyle.SearchGrey, Shape.SearchRing);
            // a mission's ring: stay inside the target's (yellow), get out of the rival's (red)
            LegendRow(legend, MapStyle.FollowRingName, MapStyle.RingColour(false), Shape.Ring);
            LegendRow(legend, MapStyle.EscapeRingName, MapStyle.RingColour(true), Shape.Ring);
            var rule = new VisualElement { pickingMode = PickingMode.Ignore };
            rule.style.height = 1; rule.style.marginTop = 10; rule.style.marginBottom = 10; rule.style.backgroundColor = Rule;
            legend.Add(rule);
            LegendRow(legend, "Arterial", (Color)CityMapRaster.Road("arterial"), Shape.Bar);
            LegendRow(legend, "Street", (Color)CityMapRaster.Road("local"), Shape.Bar);
            LegendRow(legend, "Out of reach", new Color(0.11f, 0.15f, 0.17f), Shape.Bar);

            hints = Text(this, "map-hints", "", 15, Caption);
            hints.style.position = Position.Absolute;
            hints.style.left = Margin; hints.style.right = Margin; hints.style.bottom = 20;
        }

        /// <summary>The legend's names for the wanted area in pursuit and while searched.</summary>
        public const string WantedAreaName = "Wanted area", SearchAreaName = "Search area";

        enum Shape { Square, Circle, Diamond, Arrow, Line, Ring, SearchRing, Bar }

        VisualElement LegendRow(VisualElement legend, string text, Color c, Shape shape)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 7;
            legend.Add(row);
            var swatch = new VisualElement { pickingMode = PickingMode.Ignore };
            swatch.style.width = 22; swatch.style.height = 16; swatch.style.marginRight = 12;
            swatch.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D;
                var mid = new Vector2(11, 8);
                switch (shape)
                {
                    case Shape.Arrow: Arrow(p, mid, 0, 1.0f); break;
                    case Shape.Line: p.strokeColor = c; p.lineWidth = 4; p.lineCap = LineCap.Round; p.BeginPath(); p.MoveTo(new Vector2(2, 8)); p.LineTo(new Vector2(20, 8)); p.Stroke(); break;
                    case Shape.Ring: Ring(p, mid, 7f, c); break;
                    case Shape.SearchRing: Ring(p, mid, 7f, MapStyle.AreaColour(false, Time.unscaledTime)); break;
                    case Shape.Bar: p.fillColor = c; p.BeginPath(); p.MoveTo(new Vector2(0, 4)); p.LineTo(new Vector2(22, 4)); p.LineTo(new Vector2(22, 12)); p.LineTo(new Vector2(0, 12)); p.ClosePath(); p.Fill(); p.strokeColor = Rule; p.lineWidth = 1; p.Stroke(); break; // outlined: the dimmed land is near the legend's own colour
                    default: Blip(p, mid, c, shape == Shape.Circle, shape == Shape.Diamond, 6f); break;
                }
            };
            row.Add(swatch);
            Text(row, "", text, 16, Ink);
            return swatch;
        }

        /// <summary>The wanted area's look, on the map and in the legend: a faint fill and a 2 px rim of <paramref name="c"/>.</summary>
        static void Ring(Painter2D p, Vector2 at, float radius, Color c)
        {
            p.BeginPath();
            p.Arc(at, radius, 0f, 360f);
            p.ClosePath();
            p.fillColor = new Color(c.r, c.g, c.b, 0.2f);
            p.Fill();
            p.strokeColor = new Color(c.r, c.g, c.b, 0.9f);
            p.lineWidth = 2f;
            p.Stroke();
        }

        static Label Text(VisualElement parent, string name, string text, float size, Color color, bool bold = false, float spacing = 0f)
        {
            var l = new Label(text) { name = name, pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.letterSpacing = spacing;
            l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0;
            l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            parent.Add(l);
            return l;
        }

        static void Frame(VisualElement e, Color c)
        {
            e.style.borderTopWidth = e.style.borderRightWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = 1;
            e.style.borderTopColor = e.style.borderRightColor = e.style.borderBottomColor = e.style.borderLeftColor = c;
        }

        /// <summary>The city and its raster (<paramref name="pixelsPerMetre"/>); the district names are placed at their polygons' centres.</summary>
        public void SetCity(CityMapData data, Texture2D raster, double pixelsPerMetre)
        {
            city = data;
            ppm = pixelsPerMetre;
            if (raster != null) image.style.backgroundImage = new StyleBackground(Background.FromTexture2D(raster));
            else image.style.backgroundImage = new StyleBackground(StyleKeyword.None);
            if (raster != null) { image.style.width = raster.width; image.style.height = raster.height; }
            labels.Clear();
            districtLabels.Clear();
            if (data == null) return;
            foreach (var d in data.Districts)
            {
                double minX = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxZ = double.MinValue;
                foreach (var q in d.Polygon) { minX = Math.Min(minX, q[0]); maxX = Math.Max(maxX, q[0]); minZ = Math.Min(minZ, q[1]); maxZ = Math.Max(maxZ, q[1]); }
                var l = Text(labels, "map-district", d.Name.ToUpperInvariant(), 22, new Color(0.93f, 0.95f, 0.9f, 0.5f), true, 6);
                l.style.position = Position.Absolute;
                l.style.unityTextAlign = TextAnchor.MiddleCenter;
                l.style.width = 400;
                l.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.6f);
                l.style.unityTextOutlineWidth = 1f;
                districtLabels.Add((l, (minX + maxX) / 2, (minZ + maxZ) / 2));
            }
        }

        public void SetStatus(string text) => status.text = text ?? "";
        public void SetHints(string text) => hints.text = text ?? "";
        public string Status => status.text;

        /// <summary>The smallest zoom shows the whole map in the viewport.</summary>
        void FitLimits()
        {
            var size = ViewSize;
            if (city == null || float.IsNaN(size.x) || size.x <= 1f) return;
            double w = city.Rect.MaxX - city.Rect.MinX, h = city.Rect.MaxZ - city.Rect.MinZ;
            minZoom = Mathf.Min(1.5f, (float)Math.Min(size.x / w, size.y / h));
        }

        /// <summary>Centres the map on a point at a zoom (clamped to the limits).</summary>
        public void Show(double x, double z, float zoom)
        {
            FitLimits();
            CenterX = x; CenterZ = z;
            Zoom = Mathf.Clamp(zoom, minZoom, MaxZoom);
            Clamp();
        }

        /// <summary>Moves the map by a drag of <paramref name="pixels"/> (the map follows the pointer).</summary>
        public void Pan(Vector2 pixels)
        {
            CenterX -= pixels.x / Zoom;
            CenterZ -= pixels.y / Zoom;
            Clamp();
        }

        /// <summary>Zooms by <paramref name="factor"/> keeping the point under <paramref name="local"/> (viewport px) where it is.</summary>
        public void ZoomAt(Vector2 local, float factor)
        {
            FitLimits();
            ViewportToWorld(local, out double x, out double z);
            Zoom = Mathf.Clamp(Zoom * factor, minZoom, MaxZoom);
            var size = ViewSize;
            CenterX = x - (local.x - size.x / 2f) / Zoom;
            CenterZ = z - (local.y - size.y / 2f) / Zoom;
            Clamp();
        }

        void Clamp()
        {
            if (city == null) return;
            CenterX = Math.Max(city.Rect.MinX, Math.Min(city.Rect.MaxX, CenterX));
            CenterZ = Math.Max(city.Rect.MinZ, Math.Min(city.Rect.MaxZ, CenterZ));
        }

        public Vector2 WorldToViewport(double x, double z)
        {
            var size = ViewSize;
            return new Vector2((float)(size.x / 2f + (x - CenterX) * Zoom), (float)(size.y / 2f + (z - CenterZ) * Zoom));
        }

        public void ViewportToWorld(Vector2 local, out double x, out double z)
        {
            var size = ViewSize;
            x = CenterX + (local.x - size.x / 2f) / Zoom;
            z = CenterZ + (local.y - size.y / 2f) / Zoom;
        }

        /// <summary>The model's player, blips, wanted area, mission ring, route and waypoint, drawn over the map as it now stands.</summary>
        public void Apply(HudModel m)
        {
            model = m;
            var size = ViewSize;
            if (city != null && !float.IsNaN(size.x))
            {
                float s = (float)(Zoom / ppm);
                image.style.left = (float)(size.x / 2f - (CenterX - city.Rect.MinX) * Zoom);
                image.style.top = (float)(size.y / 2f - (CenterZ - city.Rect.MinZ) * Zoom);
                image.style.scale = new Scale(new Vector3(s, s, 1f));
                foreach (var (label, x, z) in districtLabels)
                {
                    var v = WorldToViewport(x, z);
                    label.style.left = v.x - 200f;
                    label.style.top = v.y - 14f;
                }
            }
            overlay.MarkDirtyRepaint();
            if (MapStyle.AreaShown(m) && !m.WantedAreaPursuit) searchSwatch?.MarkDirtyRepaint(); // flashes with the circle
        }

        void Draw(MeshGenerationContext ctx)
        {
            var m = model;
            if (m == null) return;
            var p = ctx.painter2D;
            // only while the player is wanted, in the legend's colours (lane polish-3: a blue circle showed at 0 stars)
            if (MapStyle.AreaShown(m))
                Ring(p, WorldToViewport(m.WantedAreaX, m.WantedAreaZ), (float)(m.WantedAreaRadius * Zoom), MapStyle.AreaColour(m.WantedAreaPursuit, Time.unscaledTime));
            // a mission's ring over it: the target's to stay in, or the rival's reach to leave
            if (MapStyle.RingShown(m))
                Ring(p, WorldToViewport(m.MissionRingX, m.MissionRingZ), (float)(m.MissionRingRadius * Zoom), MapStyle.RingColour(m.MissionRingEnemy));
            if (m.Route.Count > 1)
            {
                p.lineJoin = LineJoin.Round;
                p.lineCap = LineCap.Round;
                for (int pass = 0; pass < 2; pass++)
                {
                    p.strokeColor = pass == 0 ? new Color(0f, 0f, 0f, 0.5f) : m.RouteToObjective ? MapStyle.ObjectiveRoute : MapStyle.WaypointRoute;
                    p.lineWidth = pass == 0 ? 7f : 4f;
                    p.BeginPath();
                    p.MoveTo(WorldToViewport(m.Route[0].X, m.Route[0].Z));
                    for (int i = 1; i < m.Route.Count; i++) p.LineTo(WorldToViewport(m.Route[i].X, m.Route[i].Z));
                    p.Stroke();
                }
            }
            // places under people and missions, the waypoint on top
            for (int pass = 0; pass < 3; pass++)
                foreach (var b in m.Blips)
                {
                    int layer = b.Kind == BlipKind.Waypoint ? 2 : b.Local ? 0 : 1;
                    if (layer != pass) continue;
                    float pulse = Mathf.Clamp01(b.Pulse);
                    var at = WorldToViewport(b.X, b.Z);
                    var c = MapStyle.Colour(b.Kind);
                    if (b.Kind == BlipKind.Waypoint) Pin(p, at, c);
                    else Blip(p, at, new Color(c.r, c.g, c.b, 1f - 0.5f * pulse), MapStyle.Round(b.Kind), MapStyle.Diamond(b.Kind), (b.Local ? 5f : 6f) * MapStyle.Scale(b.Kind) * (1f + pulse));
                }
            Arrow(p, WorldToViewport(m.MapX, m.MapZ), (float)m.Heading, 1.4f);
            if (Crosshair)
            {
                var size = ViewSize;
                var mid = new Vector2(size.x / 2f, size.y / 2f);
                p.strokeColor = new Color(1f, 1f, 1f, 0.55f);
                p.lineWidth = 1.5f;
                p.BeginPath(); p.MoveTo(mid + new Vector2(-14, 0)); p.LineTo(mid + new Vector2(-5, 0)); p.Stroke();
                p.BeginPath(); p.MoveTo(mid + new Vector2(5, 0)); p.LineTo(mid + new Vector2(14, 0)); p.Stroke();
                p.BeginPath(); p.MoveTo(mid + new Vector2(0, -14)); p.LineTo(mid + new Vector2(0, -5)); p.Stroke();
                p.BeginPath(); p.MoveTo(mid + new Vector2(0, 5)); p.LineTo(mid + new Vector2(0, 14)); p.Stroke();
            }
        }

        static void Blip(Painter2D p, Vector2 at, Color c, bool round, bool diamond, float half)
        {
            p.fillColor = c;
            p.strokeColor = new Color(0f, 0f, 0f, 0.7f);
            p.lineWidth = 1.5f;
            p.BeginPath();
            if (round) p.Arc(at, half, 0f, 360f);
            else if (diamond) { p.MoveTo(at + new Vector2(0, -half * 1.2f)); p.LineTo(at + new Vector2(half * 1.2f, 0)); p.LineTo(at + new Vector2(0, half * 1.2f)); p.LineTo(at + new Vector2(-half * 1.2f, 0)); }
            else { p.MoveTo(at + new Vector2(-half, -half)); p.LineTo(at + new Vector2(half, -half)); p.LineTo(at + new Vector2(half, half)); p.LineTo(at + new Vector2(-half, half)); }
            p.ClosePath();
            p.Fill();
            p.Stroke();
        }

        /// <summary>The waypoint: a pin whose point is the spot.</summary>
        static void Pin(Painter2D p, Vector2 at, Color c)
        {
            p.fillColor = c;
            p.strokeColor = new Color(0f, 0f, 0f, 0.75f);
            p.lineWidth = 1.5f;
            p.BeginPath();
            p.MoveTo(at);
            p.LineTo(at + new Vector2(-7, -13));
            p.Arc(at + new Vector2(0, -17), 8f, 150f, 390f);
            p.LineTo(at);
            p.ClosePath();
            p.Fill();
            p.Stroke();
            p.fillColor = Color.white;
            p.BeginPath();
            p.Arc(at + new Vector2(0, -17), 3f, 0f, 360f);
            p.ClosePath();
            p.Fill();
        }

        /// <summary>The player's arrow pointing along the JS yaw (forward is (sin, cos) on a north-up map, +z down).</summary>
        static void Arrow(Painter2D p, Vector2 at, float yaw, float scale)
        {
            var f = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
            var r = new Vector2(-f.y, f.x);
            p.fillColor = Color.white;
            p.strokeColor = new Color(0f, 0f, 0f, 0.8f);
            p.lineWidth = 1.5f;
            p.BeginPath();
            p.MoveTo(at + f * 9f * scale);
            p.LineTo(at - f * 7f * scale + r * 6f * scale);
            p.LineTo(at - f * 4f * scale);
            p.LineTo(at - f * 7f * scale - r * 6f * scale);
            p.ClosePath();
            p.Fill();
            p.Stroke();
        }
    }
}
