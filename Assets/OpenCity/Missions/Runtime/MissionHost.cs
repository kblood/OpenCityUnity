using System;
using System.Collections.Generic;
using System.Globalization;
using OpenCity.City;
using OpenCity.Hud;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Missions
{
    /// <summary>
    /// The mission layer of a play session, on one GameObject: the <see cref="MissionDirector"/>, the world markers, the HUD
    /// (UI Toolkit, <see cref="HudPanel"/>) and the J key (or the gamepad's right on the d-pad). Each frame it steps the director by the frame time, then fills the
    /// <see cref="HudModel"/> from the player, the director and the clock and hands it to the view.
    /// </summary>
    public sealed class MissionHost : MonoBehaviour
    {
        public MissionContent Content { get; private set; }
        public MissionDirector Director { get; private set; }
        public HudPanel Panel { get; private set; }
        public MissionMarkers Markers { get; private set; }
        public PlayerMotor Motor;
        public FloatingOrigin Origin;
        /// <summary>The HUD's last model, for the smoke's record and tests.</summary>
        public readonly HudModel Model = new HudModel();
        /// <summary>The district label now showing; it changes 450 ms after the player is in another one (the browser's hud.js debounce).</summary>
        public string District = "Ledger Heights";
        public int Redraws { get; private set; }
        /// <summary>Called with the model after each frame's fill and before it is applied: the smoke stages HUD states with it.</summary>
        public Action<HudModel> ModelHook;
        /// <summary>Off while a menu is up: J does nothing.</summary>
        public bool ReadKeys = true;
        /// <summary>True while the gamepad's d-pad right belongs to something else (the car radio's dial): J still interacts.</summary>
        public Func<bool> PadBusy;

        string districtCandidate;
        float districtSince;
        bool districtSet;
        float fpsSince, fpsValue;
        int fpsFrames;
        Texture2D minimap;

        public static MissionHost Create(PlayerMotor motor, FloatingOrigin origin, MissionContent content = null, IMissionVehicleLeg vehicles = null, RenderTexture hudTarget = null, bool hideRefused = false)
        {
            var go = new GameObject("OpenCity Missions");
            var host = go.AddComponent<MissionHost>();
            host.Motor = motor;
            host.Origin = origin;
            host.Content = content ?? MissionContent.Load();
            host.Director = new MissionDirector(host.Content, host.PlayerJs, vehicles) { HideRefused = hideRefused };
            host.Panel = HudPanel.Create(hudTarget);
            host.minimap = host.Content.MinimapTexture();
            host.Panel.View.Minimap.SetBase(host.minimap, host.Content.MinimapMinX, host.Content.MinimapMinZ, host.Content.MinimapPpm);
            host.Markers = go.AddComponent<MissionMarkers>();
            host.Markers.origin = origin;
            var starts = new List<JsPoint>();
            foreach (var m in host.Director.Offered()) starts.Add(host.Content.Place(m.Start));
            host.Markers.Build(starts);
            host.fpsSince = Time.realtimeSinceStartup;
            return host;
        }

        /// <summary>The player in the JS frame (Unity x is -x).</summary>
        public JsPoint PlayerJs()
        {
            if (Origin == null) { var p = Motor.transform.position; return new JsPoint(-p.x, p.y, p.z); }
            Origin.ToWorld(Motor.transform.position, out double x, out double y, out double z);
            return new JsPoint(-x, y, z);
        }

        void Update()
        {
            if (Director == null) return;
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            if (ReadKeys && (kb != null && kb.jKey.wasPressedThisFrame || pad != null && pad.dpad.right.wasPressedThisFrame && !(PadBusy?.Invoke() ?? false))) Director.Interact();
            Director.Tick(Time.deltaTime);

            fpsFrames++;
            float now = Time.realtimeSinceStartup;
            if (now - fpsSince >= 0.5f) { fpsValue = fpsFrames / (now - fpsSince); fpsFrames = 0; fpsSince = now; }

            var me = PlayerJs();
            var m = Model;
            m.Fps = Mathf.RoundToInt(fpsValue);
            m.Quality = QualityTiers.Current;
            m.Position = string.Format(CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} / {2:0.0}", me.X, me.Y, me.Z);
            var driving = Director.Vehicles.Driving();
            m.Driving = driving != null;
            m.SpeedKmh = driving != null ? Mathf.RoundToInt((float)Math.Abs(driving.Speed) * 3.6f) : 0;
            var car = Director.Vehicles.Hud();
            m.VehiclePrompt = car.Prompt ?? "";
            m.Gear = car.Gear ?? "N";
            Director.Fill(m);
            UpdateDistrict(me);
            m.District = District;
            m.MapX = me.X; m.MapZ = me.Z;
            m.Heading = car.Heading ?? -Motor.cameraYaw * Math.PI / 180.0;
            m.MapSpeed = driving != null ? Math.Abs(driving.Speed) : 0;
            m.Blips.Clear();
            Director.Blips(m.Blips);
            Markers.Apply(Director.Mission == null, Director.Goal());
            ModelHook?.Invoke(m);
            Panel.View.Apply(m);
            Redraws++;
        }

        void UpdateDistrict(JsPoint me)
        {
            string here = Content.Districts.NameAt(me.X, me.Z);
            float now = Time.realtimeSinceStartup;
            if (!districtSet) { District = here; districtCandidate = here; districtSince = now; districtSet = true; return; }
            if (here != districtCandidate) { districtCandidate = here; districtSince = now; }
            if (here != District && now - districtSince > 0.45f) District = here;
        }

        void OnDestroy()
        {
            Director?.Dispose();
            if (minimap != null) Destroy(minimap);
            if (Panel != null) Destroy(Panel.gameObject);
        }
    }
}
