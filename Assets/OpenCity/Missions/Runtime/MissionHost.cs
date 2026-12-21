using System;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.Bindings;
using GameSystems.PlayerState;
using OpenCity.City;
using OpenCity.Hud;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Missions
{
    /// <summary>
    /// The mission layer of a play session, on one GameObject: the <see cref="MissionDirector"/>, the world markers, the HUD
    /// (UI Toolkit, <see cref="HudPanel"/>) and the mission key (J, the pad's LB + d-pad right, on foot also d-pad right alone; the
    /// player's bindings, <see cref="KeyBindings"/>). Each frame it steps the director by the frame time, then fills the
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
        /// <summary>True while the gamepad's d-pad right belongs to something else (the car radio's dial): J and the bound pad chord
        /// (LB + d-pad right) still interact, d-pad right alone does not.</summary>
        public Func<bool> PadBusy;
        int padInteractFrame = -1;

        /// <summary>
        /// Whether pad d-pad right is the mission's this frame: a start ring under the player or a failed objective to retry (or it
        /// already started one this frame). The weapons ask before stepping the gun, so one press does one thing (lane pad-indicators).
        /// </summary>
        public bool ClaimsDpadRight() => ClaimsDpadRight(Director, ReadKeys, PadBusy?.Invoke() ?? false, padInteractFrame == Time.frameCount);

        /// <summary>The rule of <see cref="ClaimsDpadRight()"/>: <paramref name="startedNow"/> is a press this frame that started or
        /// retried a mission (after which the ring no longer counts).</summary>
        public static bool ClaimsDpadRight(MissionDirector director, bool readKeys, bool padBusy, bool startedNow)
        {
            if (director == null || !readKeys || padBusy) return false;
            return startedNow || director.Failed || director.NearStart() != null;
        }
        /// <summary>The player's health and armour the HUD shows (the session's; a full one of the host's own otherwise).</summary>
        public Vitals Vitals = new Vitals();
        /// <summary>The player's wanted level, shown as the HUD's stars (null: none shown).</summary>
        public GameSystems.Wanted.WantedLevel Wanted;
        /// <summary>The wallet the HUD shows, the director's purse.</summary>
        public Wallet Wallet => Director?.Purse;
        /// <summary>The HUD's "+$115" popup and flash on a change of cash (the amount itself is the wallet's).</summary>
        public readonly CashTicker Cash = new CashTicker();
        /// <summary>How long the health bar flashes after a hit (s).</summary>
        public const float HurtSeconds = 0.6f;
        /// <summary>How high above its feet a mission target's overhead marker floats (m): a person, a car.</summary>
        public const float TargetPersonHeight = 2.4f, TargetCarHeight = 2.9f;
        float hurtLeft;
        Vitals watched;

        string districtCandidate;
        float districtSince;
        bool districtSet;
        readonly FpsWindow fps = new FpsWindow();
        float fpsAt;
        Texture2D minimap;

        public static MissionHost Create(PlayerMotor motor, FloatingOrigin origin, MissionContent content = null, IMissionVehicleLeg vehicles = null, RenderTexture hudTarget = null, bool hideRefused = false,
            Wallet wallet = null, Vitals vitals = null, IMissionCast cast = null)
        {
            var go = new GameObject("OpenCity Missions");
            var host = go.AddComponent<MissionHost>();
            host.Motor = motor;
            host.Origin = origin;
            host.Content = content ?? MissionContent.Load();
            host.Director = new MissionDirector(host.Content, host.PlayerJs, vehicles, wallet, cast) { HideRefused = hideRefused };
            if (vitals != null) host.Vitals = vitals;
            host.Panel = HudPanel.Create(hudTarget);
            host.minimap = host.Content.MinimapTexture();
            host.Panel.View.Minimap.SetBase(host.minimap, host.Content.MinimapMinX, host.Content.MinimapMinZ, host.Content.MinimapPpm);
            host.Markers = go.AddComponent<MissionMarkers>();
            host.Markers.origin = origin;
            var starts = new List<JsPoint>();
            foreach (var m in host.Director.Offered()) starts.Add(host.Content.Place(m.Start));
            host.Markers.Build(starts);
            host.fpsAt = Time.realtimeSinceStartup;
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
            // the bound chords everywhere (J, LB + d-pad right); the fixed d-pad right alone only on foot, not while the dial has it
            bool padAlone = !(PadBusy?.Invoke() ?? false) && KeyBindings.PressedAlternate(BindingSide.Pad, Act.Mission, Ctx.Foot);
            bool padPress = padAlone || KeyBindings.PressedBound(BindingSide.Pad, Act.Mission);
            if (ReadKeys && padPress && (Director.Failed || Director.NearStart() != null)) padInteractFrame = Time.frameCount;
            OpenCity.Smoke.StallWatch.Main = "missions: keys";
            if (ReadKeys && (KeyBindings.PressedBound(BindingSide.Keys, Act.Mission) || padPress)) Director.Interact();
            OpenCity.Smoke.StallWatch.Main = "missions: tick";
            Director.Tick(Time.deltaTime);

            float now = Time.realtimeSinceStartup;
            fps.Add(now - fpsAt, OpenCity.Smoke.SmokeHarness.ShotFrame != Time.frameCount - 1); // not the frame a smoke wrote a picture in
            fpsAt = now;

            var me = PlayerJs();
            var m = Model;
            m.Fps = Mathf.RoundToInt((float)fps.Value);
            m.Quality = QualityTiers.Current;
            m.Position = string.Format(CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} / {2:0.0}", me.X, me.Y, me.Z);
            var driving = Director.Vehicles.Driving();
            m.Driving = driving != null;
            m.SpeedKmh = driving != null ? Mathf.RoundToInt((float)Math.Abs(driving.Speed) * 3.6f) : 0;
            var car = Director.Vehicles.Hud();
            m.VehiclePrompt = car.Prompt ?? "";
            m.Gear = car.Gear ?? "N";
            m.CarStatus = car.Car;
            if (car.Car) { m.CarHealth = car.Health; m.Engine = car.Engine ?? ""; m.EngineLevel = car.EngineLevel; m.Tyres = car.Tyres; }
            FillVitals(m, Time.unscaledDeltaTime);
            OpenCity.Smoke.StallWatch.Main = "missions: fill";
            Director.Fill(m);
            UpdateDistrict(me);
            m.District = District;
            m.MapX = me.X; m.MapZ = me.Z;
            m.Heading = car.Heading ?? -Motor.cameraYaw * Math.PI / 180.0;
            m.MapSpeed = driving != null ? Math.Abs(driving.Speed) : 0;
            m.Blips.Clear();
            OpenCity.Smoke.StallWatch.Main = "missions: blips";
            Director.Blips(m.Blips);
            OpenCity.Smoke.StallWatch.Main = "missions: markers";
            Markers.Apply(Director.Mission == null, Director.Goal());
            // the contact to follow (yellow), the guard or the rival car (red), marked overhead (lane mission-objectives)
            var target = Director.Target(out bool enemy, out bool targetCar);
            Markers.ApplyTarget(target, enemy, targetCar ? TargetCarHeight : TargetPersonHeight);
            OpenCity.Smoke.StallWatch.Main = "missions: hud";
            ModelHook?.Invoke(m);
            Panel.View.Apply(m);
            Redraws++;
            OpenCity.Smoke.StallWatch.Main = "missions: done";
        }

        /// <summary>Health, armour, the hurt flash and the cash counter into the model (the counter steps by <paramref name="dt"/>).</summary>
        public void FillVitals(HudModel m, float dt)
        {
            if (watched != Vitals)
            {
                if (watched != null) watched.Damaged -= OnHurt;
                watched = Vitals;
                if (watched != null) watched.Damaged += OnHurt;
            }
            if (Vitals != null) { m.Health = Vitals.Health; m.HealthMax = Vitals.MaxHealth; m.Armour = Vitals.Armour; m.ArmourMax = Vitals.MaxArmour; }
            hurtLeft = Mathf.Max(0f, hurtLeft - dt);
            m.Hurt = hurtLeft / HurtSeconds;
            if (Wanted != null)
            {
                m.WantedStars = Wanted.Stars;
                m.WantedPending = Wanted.PendingStars;
                m.WantedReporting = Wanted.PendingCount > 0;
                m.WantedCooling = Wanted.State == GameSystems.Wanted.WantedState.Cooling;
                // lane police-perception: the stars hollow while the police search, the wanted area on the minimap
                m.WantedSearching = Wanted.Knowledge && Wanted.Stars > 0 && Wanted.State != GameSystems.Wanted.WantedState.Pursuit;
                var area = Wanted.Knowledge ? Wanted.AreaCentre : null;
                m.WantedArea = area.HasValue && Wanted.AreaRadius > 0;
                if (area is GameSystems.Wanted.WantedPoint c) { m.WantedAreaX = c.X; m.WantedAreaZ = c.Z; m.WantedAreaRadius = Wanted.AreaRadius; }
                m.WantedAreaPursuit = Wanted.State == GameSystems.Wanted.WantedState.Pursuit;
            }
            else { m.WantedStars = m.WantedPending = 0; m.WantedReporting = m.WantedCooling = m.WantedSearching = m.WantedArea = false; }
            if (Wallet != null)
            {
                Cash.Step(dt, Wallet.Cash);
                // the wallet itself, not the rolling count: a shop's dialog beside it shows the true amount (lane perf-dealer)
                m.Cash = GameSystems.PlayerState.Wallet.Format(Wallet.Cash);
                m.CashDelta = Cash.DeltaText;
                m.CashDeltaAlpha = (float)Cash.DeltaAlpha;
                m.CashFlash = (float)Cash.Flash;
                m.CashGain = Cash.FlashGain;
            }
        }

        void OnHurt(HitResult hit, string cause) => hurtLeft = HurtSeconds;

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
            if (watched != null) watched.Damaged -= OnHurt;
            Director?.Dispose();
            if (minimap != null) Destroy(minimap);
            if (Panel != null) Destroy(Panel.gameObject);
        }
    }
}
