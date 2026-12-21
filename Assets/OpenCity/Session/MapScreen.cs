using System;
using System.Collections.Generic;
using OpenCity.Hud;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// The pause map (BACKLOG 60) and the GPS's host (61). M or the pad's Back/View opens the whole city map (<see cref="PauseMapView"/>)
    /// and pauses the game like the pause menu does: the session is held, time stands still (Time.timeScale 0, so the police's timers
    /// freeze too) and the listener is paused (never its volume). The map pans by a mouse drag, W A S D / the arrows or the left stick,
    /// zooms by the wheel, Q / E, + / - or the triggers. A click (or Enter, Space, the pad's A at the crosshair) sets the waypoint, a
    /// click on it clears it; M, Esc, B or Back shut the map. Every frame (map open or not) it adds the places to the HUD's blips (shops,
    /// hospitals, the police station, the parked cars and the last car driven) and runs the <see cref="SessionGps"/>, whose line the
    /// minimap and the map draw, and on LOW and up the <see cref="GpsGroundLine"/> on the street.
    /// <para>BACKLOG 76: M and Back are the map binding (<see cref="Act.Map"/>, rebindable); the keys inside the map stay its own.</para>
    /// </summary>
    public sealed class MapScreen : MonoBehaviour
    {
        public const float OpenZoom = 1.4f, PanSpeed = 700f, DragSlop = 4f, ClearPixels = 16f;
        /// <summary>Raster pixels per metre (MINIMAL: fewer).</summary>
        public const double Ppm = 1.25, MinimalPpm = 0.9;
        const string HintsTemplate = "Mouse: drag to pan, wheel to zoom, click to set the waypoint (click it again to clear)   ·   W A S D / arrows pan   ·   Q / E zoom   ·   Enter: waypoint at the cross   ·   {map} / Esc: back\n" +
                                     "Pad: left stick pan   ·   triggers zoom   ·   A: waypoint at the cross   ·   B / {pad:map}: back";
        /// <summary>The map's help line, naming the current map binding.</summary>
        static string Hints => KeyBindings.Text(HintsTemplate);

        public bool Open { get; private set; }
        /// <summary>The frame the map last shut (-1: never): the key that shut it does nothing else that frame.</summary>
        public int ClosedFrame { get; private set; } = -1;
        public PauseMapView View { get; private set; }
        public SessionGps Gps { get; private set; }
        public GpsGroundLine Line { get; private set; }
        public CityMapData City { get; private set; }
        /// <summary>Waypoints set and cleared from the map (the smoke reads them).</summary>
        public int WaypointsSet { get; private set; }
        public int WaypointsCleared { get; private set; }

        PlaySession session;
        PanelSettings settings;
        VisualElement root;
        Texture2D raster;
        PlayerCar last;
        bool centre, dragging, pressed;
        Vector2 pressAt, dragFrom;
        readonly List<CityMapData.Box> reachable = new List<CityMapData.Box>();

        public static MapScreen Create(PlaySession session)
        {
            var go = new GameObject("Pause map");
            go.transform.SetParent(session.transform, false);
            var map = go.AddComponent<MapScreen>();
            map.session = session;
            map.Build();
            return map;
        }

        void Build()
        {
            UIDocument document;
            (document, settings) = Page.Panel(gameObject, 88);
            root = document.rootVisualElement;
            View = new PauseMapView();
            View.SetHints(Hints);
            root.Add(View);
            root.style.display = DisplayStyle.None;
            City = CityMapData.Load();
            if (session.City != null && session.City.Manifest != null)
                foreach (var t in session.City.Manifest.tiles)
                    reachable.Add(new CityMapData.Box { MinX = t.minX, MinZ = t.minZ, MaxX = t.maxX, MaxZ = t.maxZ });
            if (session.Roads != null) Gps = new SessionGps(session.Roads);
            if (Gps != null && session.City != null)
            {
                var line = new GameObject("GPS line");
                line.transform.SetParent(transform, false);
                Line = line.AddComponent<GpsGroundLine>();
                Line.Gps = Gps;
                Line.Ground = (x, z) => session.City.Ground(x, z);
                session.City.Origin.Shifted += OnShifted;
            }
            if (session.Missions != null) session.Missions.ModelHook += Fill;
        }

        void OnShifted(Vector3 delta)
        {
            if (Line != null && Line.isActiveAndEnabled) { Line.enabled = false; Line.enabled = true; } // redrawn this frame where the street now is
        }

        /// <summary>Opens (pausing the game) or shuts the map. It does not open over the pause menu, while the session is held (a bust,
        /// the wardrobe) or while the player is down.</summary>
        public void Show(bool on)
        {
            if (Open == on || session == null || !session.Ready) return;
            if (on && (session.Held || session.Menu != null && (session.Menu.Open || session.Menu.ClosedFrame == Time.frameCount)
                       || session.Downed != null && session.Downed.Down || City == null)) return;
            Open = on;
            if (!on) ClosedFrame = Time.frameCount;
            session.Hold(on);
            Time.timeScale = on ? 0f : 1f;
            AudioListener.pause = on;
            root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            pressed = dragging = false;
            if (!on) return;
            View.SetHints(Hints); // the map's key may have been rebound since
            if (raster == null)
            {
                double ppm = QualityTiers.Current == "MINIMAL" ? MinimalPpm : Ppm;
                raster = CityMapRaster.Build(City, ppm, reachable.Count > 0 ? reachable : null);
                View.SetCity(City, raster, ppm);
            }
            centre = true; // once the panel has laid the view out
            Refresh();
        }

        void Update()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            bool Hit(UnityEngine.InputSystem.Controls.ButtonControl a) => a != null && a.wasPressedThisFrame;
            if (!Open)
            {
                if (KeyBindings.Pressed(Act.Map)) Show(true);
                return;
            }
            if (KeyBindings.Pressed(Act.Map) || Hit(kb?.escapeKey) || Hit(pad?.buttonEast) || Hit(pad?.startButton)) { Show(false); return; }
            if (centre) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);

            Vector2 move = Vector2.zero;
            if (kb != null)
            {
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y -= 1;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y += 1;
            }
            if (pad != null)
            {
                var s = pad.leftStick.ReadValue();
                if (s.sqrMagnitude > 0.04f) move += new Vector2(s.x, -s.y);
            }
            if (move != Vector2.zero) View.Pan(-Vector2.ClampMagnitude(move, 1f) * PanSpeed * dt);

            float zoom = 0f;
            if (kb != null)
            {
                if (kb.eKey.isPressed || kb.equalsKey.isPressed || kb.numpadPlusKey.isPressed || kb.pageUpKey.isPressed) zoom += 1;
                if (kb.qKey.isPressed || kb.minusKey.isPressed || kb.numpadMinusKey.isPressed || kb.pageDownKey.isPressed) zoom -= 1;
            }
            if (pad != null) zoom += pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();
            var size = View.ViewSize;
            if (Mathf.Abs(zoom) > 0.05f) View.ZoomAt(size / 2f, Mathf.Exp(zoom * 1.6f * dt));

            if (Hit(kb?.enterKey) || Hit(kb?.numpadEnterKey) || Hit(kb?.spaceKey) || Hit(pad?.buttonSouth)) ToggleAt(size / 2f);
            Pointer();
        }

        /// <summary>The mouse: a drag pans, the wheel zooms at the pointer, a click (no drag) sets or clears the waypoint.</summary>
        void Pointer()
        {
            var mouse = Mouse.current;
            if (mouse == null || root.panel == null) return;
            Vector2 at = mouse.position.ReadValue();
            Vector2 panel = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(at.x, Screen.height - at.y));
            Vector2 local = View.Viewport.WorldToLocal(panel);
            var size = View.ViewSize;
            bool inside = local.x >= 0 && local.y >= 0 && local.x <= size.x && local.y <= size.y;
            float wheel = mouse.scroll.ReadValue().y;
            if (inside && Mathf.Abs(wheel) > 0.01f) View.ZoomAt(local, Mathf.Clamp(Mathf.Pow(1.0018f, wheel), 0.5f, 2f));
            if (mouse.leftButton.wasPressedThisFrame && inside) { pressed = true; dragging = false; pressAt = dragFrom = local; }
            if (!pressed) return;
            if (mouse.leftButton.isPressed)
            {
                if (!dragging && (local - pressAt).magnitude > DragSlop) dragging = true;
                if (dragging) { View.Pan(local - dragFrom); dragFrom = local; }
                return;
            }
            pressed = false;
            if (!dragging) ToggleAt(local);
            dragging = false;
        }

        /// <summary>A waypoint at viewport point <paramref name="local"/>; there already (within a few pixels), it is cleared.</summary>
        public void ToggleAt(Vector2 local)
        {
            if (Gps == null) return;
            if (Gps.HasWaypoint && (View.WorldToViewport(Gps.WaypointX, Gps.WaypointZ) - local).magnitude <= ClearPixels)
            {
                Gps.ClearWaypoint();
                WaypointsCleared++;
            }
            else
            {
                View.ViewportToWorld(local, out double x, out double z);
                Gps.SetWaypoint(x, z);
                WaypointsSet++;
            }
            Refresh();
        }

        /// <summary>The GPS planned at once (the map shows the line without waiting for the next HUD frame) and the view redrawn.</summary>
        void Refresh()
        {
            var host = session.Missions;
            if (host == null) return;
            var m = host.Model;
            if (Gps != null) { TickGps(m); m.Route.Clear(); m.Blips.RemoveAll(b => b.Kind == BlipKind.Waypoint); Gps.Fill(m); }
            View.SetStatus(Status());
        }

        string Status()
        {
            string gps = Gps != null ? Gps.Describe() : "";
            string where = session.Missions != null ? session.Missions.Model.District : "";
            return gps.Length > 0 ? gps : string.IsNullOrEmpty(where) ? "No waypoint" : where + "   ·   no waypoint";
        }

        void LateUpdate()
        {
            if (Line != null) Line.gameObject.SetActive(QualityTiers.Current != "MINIMAL");
            if (!Open || session.Missions == null) return;
            var m = session.Missions.Model;
            if (centre)
            {
                var size = View.ViewSize;
                if (float.IsNaN(size.x) || size.x < 2f) return;
                View.Show(m.MapX, m.MapZ, OpenZoom);
                centre = false;
            }
            View.SetStatus(Status());
            View.Apply(m);
        }

        // ---- the HUD model, each frame after the missions' blips ----

        void Fill(HudModel m)
        {
            Places(m);
            if (Gps == null) return;
            TickGps(m);
            Gps.Fill(m);
        }

        void TickGps(HudModel m)
        {
            var goal = session.Missions?.Director?.Goal();
            Gps.ObjectiveName = SessionGps.Objective;
            // lane phone: with no objective, the way to the start of a job taken by phone
            if (!goal.HasValue && session.Phone != null && session.Phone.Goal() is OpenCity.Missions.JsPoint start) { goal = start; Gps.ObjectiveName = "Job start"; }
            Gps.Tick(m.MapX, m.MapZ, m.Driving ? m.Heading : (double?)null, goal.HasValue ? (goal.Value.X, goal.Value.Z) : ((double, double)?)null, Time.unscaledTime);
        }

        /// <summary>The fixed places (shown on the minimap only when in its circle) and the cars: parked ones, and the last one driven.</summary>
        void Places(HudModel m)
        {
            if (City != null)
                foreach (var s in City.Shops) m.Blips.Add(new MapBlip { X = s.X, Z = s.Z, Kind = BlipKind.Shop, Local = true });
            foreach (var h in Hospitals.All) m.Blips.Add(new MapBlip { X = h.X, Z = h.Z, Kind = BlipKind.Hospital, Local = true });
            var station = PoliceStation.Current;
            m.Blips.Add(new MapBlip { X = station.X, Z = station.Z, Kind = BlipKind.PoliceStation, Local = true });
            if (session.City == null) return;
            var driving = session.Car;
            if (driving != null) last = driving;
            foreach (var car in session.Cars)
            {
                if (car == null || car == driving || car == last) continue;
                if (session.Garages != null && session.Garages.Owns(car)) continue; // his own: the garages' blips (lane garages)
                var p = session.City.Js(car.transform.position);
                m.Blips.Add(new MapBlip { X = p.x, Z = p.y, Kind = BlipKind.Car, Local = true });
            }
            if (last != null && last != driving && (session.Garages == null || !session.Garages.Owns(last)))
            {
                var p = session.City.Js(last.transform.position);
                m.Blips.Add(new MapBlip { X = p.x, Z = p.y, Kind = BlipKind.LastCar });
            }
        }

        void OnDestroy()
        {
            if (Open) { Time.timeScale = 1f; AudioListener.pause = false; }
            if (session != null && session.Missions != null) session.Missions.ModelHook -= Fill;
            if (session != null && session.City != null && session.City.Origin != null) session.City.Origin.Shifted -= OnShifted;
            if (raster != null) Destroy(raster);
            if (settings != null) Destroy(settings);
        }
    }
}
