using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.PlayerState;
using GameSystems.Shops;
using GameSystems.Vehicles;
using OpenCity.Hud;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane respray-shop: the city's two service counters, both on the <see cref="ShopScreen"/> dialog kit (BACKLOG 62).
    /// <para>BACKLOG 55, Slant Motor Works on Wren Service Row (Ledger Heights): drive into the painted bay in front of the unit and stop,
    /// and the garage's dialog opens: Repair $90 (the engine's damage stages and smoke, the dents, the glass and lamps, the panels and
    /// four new tyres) or Respray $120 in one of six colours (with the repair). A respray done with nobody from the police looking breaks
    /// their description of the car (the paint is in it) and the stars go; with an officer watching the garage turns him away ("Not
    /// with the cops watching"). The work happens behind a short fade. Leaving the dialog, the bay does not open it again until the car
    /// has left it (E in the bay does).</para>
    /// <para>BACKLOG 67, Wren Corner Market's counter: E at its door sells a first aid kit ($25, +50 health) and a vest ($60, full armour);
    /// the counter is shut while the player is wanted.</para>
    /// Everything it needs from the session comes in as delegates, so the PlayMode tests run it without a city.
    /// </summary>
    public sealed class ShopHost : MonoBehaviour
    {
        // ---- the places (JS frame, metres: x east, z south) -------------------------------------------------------------------------

        /// <summary>The middle of the garage's bay: the pavement in front of the Slant unit of Wren Service Row (the city export's
        /// respray anchor at 220.72, 119.39 under the canopy; the street's kerb at z 124.0).</summary>
        public const double BayX = 220.719, BayZ = 122.6;
        /// <summary>The bay's half size along the street (x) and across it (z): a car parked in it either way round fits.</summary>
        public const float BayHalfX = 3.6f, BayHalfZ = 2.4f;
        /// <summary>The market's door (the export's shop-market-door anchor) and how near it the prompt shows (m, flat).</summary>
        public const double DoorX = 72.97, DoorZ = 98.291;
        public const float DoorReach = 1.8f;
        /// <summary>The street's height at both (the export's anchors).</summary>
        public const float StreetY = 0.16f;
        /// <summary>The car counts as stopped in the bay under this speed (m/s) for this long (s).</summary>
        public const float StopSpeed = 1.2f, StopSeconds = 0.5f;
        public const float FadeOut = 0.35f, FadeHold = 1.1f, FadeIn = 0.45f;
        public const float BannerSeconds = 3.5f;

        public const string GarageName = "Slant Motor Works", CounterName = "Wren Corner Market";
        public const string GaragePrompt = "E  Slant Motor Works", CounterPrompt = "E  Shop · Wren Corner Market";
        public const string CounterShut = "Wren Corner Market · " + CounterRules.Closed;
        public const string RepairedBanner = "REPAIRED · Slant Motor Works", ResprayedBanner = "RESPRAYED · Slant Motor Works", LostBanner = "RESPRAYED · Police lost you";

        public enum Kind { None, Garage, Counter }

        // ---- the session's side ----------------------------------------------------------------------------------------------------

        public Wallet Wallet;
        public Vitals Vitals;
        /// <summary>The car the player sits in at the wheel (null on foot, getting in or out, on a bike).</summary>
        public Func<PlayerCar> Car;
        /// <summary>The player walks the street in play (on foot, no screen up).</summary>
        public Func<bool> OnFoot;
        /// <summary>The player's position (engine).</summary>
        public Func<Vector3> Player;
        /// <summary>The wanted stars now, and whether an officer or a unit sees the player now.</summary>
        public Func<int> Stars;
        public Func<bool> Seen;
        /// <summary>Whether the police's description matches this car now (the respray's proof that it broke it).</summary>
        public Func<PlayerCar, bool> Matches;
        /// <summary>The police lose him: the stars cleared, the units back on patrol.</summary>
        public Action LoseTrail;
        /// <summary>The player was put down, busted or is being cuffed: the dialog shuts and leaves the controls to that.</summary>
        public Func<bool> Interrupted;
        /// <summary>Another prompt has E now (stopping a witness's call).</summary>
        public Func<bool> OtherPrompt;
        /// <summary>A game screen pauses the game (the menu, the map).</summary>
        public Func<bool> Paused;
        /// <summary>The player's controls off and on (the session's Hold), and whether they are off.</summary>
        public Action<bool> Hold;
        public Func<bool> Held;
        /// <summary>The car was repaired (the wrecks forget its fire effects).</summary>
        public Action<PlayerCar> Repaired;
        /// <summary>JS frame to engine and back (the floating origin); null: engine = (-x, y, z).</summary>
        public Func<double, double, double, Vector3> Engine;
        public Func<Vector3, Vector2> Js;
        /// <summary>The key pressed this frame (null: E or the pad's B).</summary>
        public Func<bool> Pressed;

        // ---- state ---------------------------------------------------------------------------------------------------------------------

        public ShopScreen Screen { get; private set; }
        public Kind Showing { get; private set; }
        /// <summary>The garage is at work behind the fade.</summary>
        public bool Working { get; private set; }
        public float Fade { get; private set; }
        /// <summary>The dialog is up, shut this frame or the garage works: the pause menu and the other prompts leave the keys alone.</summary>
        public bool Busy => Working || Screen != null && (Screen.Open || Screen.ClosedFrame == Time.frameCount);
        public int Repairs { get; private set; }
        public int Resprays { get; private set; }
        public int CounterSales { get; private set; }
        public int Refusals { get; private set; }
        /// <summary>The last respray cleared the stars, and the police's description no longer matched the car after it.</summary>
        public bool LastLostPolice { get; private set; }
        public bool LastBrokeDescription { get; private set; }
        public string LastRefusal { get; private set; } = "";
        public string Banner => Time.time < bannerUntil ? banner : "";
        /// <summary>The garage's car in the bay, while the dialog is about it.</summary>
        public PlayerCar GarageCar { get; private set; }
        /// <summary>The car has stopped in the bay and the dialog opened (or was left) for it; it opens again once it has left the bay.</summary>
        public bool Latched { get; private set; }

        ShopItem pending;
        string banner = "";
        float bannerUntil, still;
        PlayerCar bayCar;
        readonly List<GameObject> props = new List<GameObject>();
        readonly List<Material> materials = new List<Material>();
        readonly HashSet<GameObject> grounded = new HashSet<GameObject>();

        public static ShopHost Create(Transform parent)
        {
            var go = new GameObject("Shops");
            if (parent != null) go.transform.SetParent(parent, false);
            var host = go.AddComponent<ShopHost>();
            host.Screen = ShopScreen.Create(go.transform);
            host.Screen.Hold = on => host.Hold?.Invoke(on);
            host.Screen.Held = () => host.Held == null || host.Held();
            host.Screen.Paused = () => host.Paused != null && host.Paused();
            host.Screen.Acted += host.OnActed;
            return host;
        }

        // ---- where ---------------------------------------------------------------------------------------------------------------------

        Vector3 Here(double x, double y, double z) => Engine != null ? Engine(x, y, z) : new Vector3((float)-x, (float)y, (float)z);

        Vector2 JsOf(Vector3 engine) => Js != null ? Js(engine) : new Vector2(-engine.x, engine.z);

        /// <summary>Whether <paramref name="car"/>'s middle is in the bay.</summary>
        public bool InBay(PlayerCar car)
        {
            if (car == null || car.Model == null) return false;
            Vector2 p = JsOf(car.Rig != null && car.Rig.Body != null ? car.Rig.Body.worldCenterOfMass : car.Model.position);
            return Math.Abs(p.x - BayX) <= BayHalfX && Math.Abs(p.y - BayZ) <= BayHalfZ;
        }

        /// <summary>Whether the player stands within <paramref name="reach"/> of the market's door.</summary>
        public bool AtDoor(float reach = DoorReach)
        {
            if (Player == null) return false;
            Vector2 p = JsOf(Player());
            return new Vector2(p.x - (float)DoorX, p.y - (float)DoorZ).magnitude <= reach;
        }

        int StarsNow => Stars != null ? Stars() : 0;
        bool SeenNow => StarsNow > 0 && Seen != null && Seen();

        // ---- the prompt ------------------------------------------------------------------------------------------------------------

        /// <summary>The HUD's E line: "E  Shop · Wren Corner Market" at the door (shut while wanted), "E  Slant Motor Works" in the bay
        /// after leaving its dialog; else "".</summary>
        public string PromptNow
        {
            get
            {
                if (Busy) return "";
                var car = Car?.Invoke();
                if (car != null) return Latched && car == bayCar && InBay(car) ? GaragePrompt : "";
                if (OnFoot != null && !OnFoot() || !AtDoor()) return "";
                return CounterRules.Shut(StarsNow) ? CounterShut : CounterPrompt;
            }
        }

        bool KeyPressed()
        {
            if (Pressed != null) return Pressed();
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            return kb != null && kb.eKey.wasPressedThisFrame || pad != null && pad.buttonEast.wasPressedThisFrame;
        }

        // ---- time ----------------------------------------------------------------------------------------------------------------------

        void Update()
        {
            Ground();
            if (Working) return;
            if (Screen.Open) { Watch(); return; }
            if (Paused != null && Paused() || Interrupted != null && Interrupted()) { still = 0f; return; }
            if (Garage(Time.deltaTime)) return;
            Counter();
        }

        /// <summary>The car in the bay: stopped there, the dialog opens (once a visit); E opens it again.</summary>
        bool Garage(float dt)
        {
            var car = Car?.Invoke();
            if (car == null || !InBay(car)) { bayCar = null; Latched = false; still = 0f; return false; }
            if (car != bayCar) { bayCar = car; Latched = false; still = 0f; }
            if (Latched)
            {
                if (Screen.ClosedFrame < Time.frameCount - 1 && (OtherPrompt == null || !OtherPrompt()) && KeyPressed()) OpenGarage(car);
                return true;
            }
            float speed = car.Rig != null && car.Rig.Body != null ? car.Rig.Body.linearVelocity.magnitude : 0f;
            still = speed < StopSpeed ? still + dt : 0f;
            if (still >= StopSeconds) OpenGarage(car);
            return true;
        }

        void Counter()
        {
            if (OnFoot != null && !OnFoot() || !AtDoor()) return;
            if (CounterRules.Shut(StarsNow) || OtherPrompt != null && OtherPrompt()) return;
            if (Screen.ClosedFrame >= Time.frameCount - 1) return; // the B that shut it
            if (KeyPressed()) OpenCounter();
        }

        /// <summary>While the dialog is up: shut it when the player is taken (down, busted), the car leaves the bay or he the door.</summary>
        void Watch()
        {
            if (Interrupted != null && Interrupted()) { Debug.Log("[shop] interrupted"); Screen.Hide(release: false); Showing = Kind.None; return; }
            bool gone = Showing == Kind.Garage ? GarageCar == null || Car?.Invoke() != GarageCar || !InBay(GarageCar)
                : Showing == Kind.Counter && !AtDoor(DoorReach + 1.5f);
            if (gone) { Screen.Hide(); Showing = Kind.None; }
        }

        // ---- the garage ----------------------------------------------------------------------------------------------------------------

        /// <summary>Opens the garage's dialog about <paramref name="car"/> (it must be in the bay).</summary>
        public bool OpenGarage(PlayerCar car)
        {
            if (car == null || Working || Screen.Open) return false;
            GarageCar = car;
            bayCar = car;
            Latched = true;
            Showing = Kind.Garage;
            Screen.Rows = GarageRows;
            Screen.Cash = () => Wallet != null ? Wallet.Cash : 0;
            Screen.Note = GarageNote;
            Screen.Show(new ShopDialog(GarageName.ToUpperInvariant(), GarageRows(), () => Wallet != null ? Wallet.Cash : int.MaxValue, GaragePurchase));
            Debug.Log(FormattableString.Invariant($"[shop] garage: {car.Data?.Id} in the bay, paint {car.Paint}, damaged {Damaged(car)}, {StarsNow} star(s), seen {SeenNow}"));
            return true;
        }

        IEnumerable<ShopItem> GarageRows()
        {
            var car = GarageCar;
            bool here = car != null && (Car == null || Car() == car);
            return GarageRules.Rows(here, car != null && car.Wrecked, car != null && Damaged(car), car != null ? car.Paint : null, StarsNow, SeenNow);
        }

        string GarageNote()
        {
            int stars = StarsNow;
            if (stars == 0) return "Repair, or a new colour with the repair";
            return SeenNow ? "The police are watching the bay" : "Out of sight: a new colour loses the police";
        }

        string GaragePurchase(ShopItem item)
        {
            ShopItem now = null;
            foreach (var row in GarageRows()) if (row.Id == item.Id) { now = row; break; }
            if (now == null) return Refuse("Not offered");
            if (now.Refusal != null) return Refuse(now.Refusal);
            if (Wallet != null && now.Price > 0 && Wallet.Spend(now.Price) == 0) return Refuse(ShopDialog.NoCash);
            pending = now;
            return null;
        }

        string Refuse(string why)
        {
            Debug.Log($"[shop] {Showing}: refused, {why}");
            return why;
        }

        void OnActed(ShopResult result)
        {
            if (result == ShopResult.Refused) { Refusals++; LastRefusal = Screen.Dialog?.Message ?? ""; }
            if (result == ShopResult.Closed) Showing = Kind.None;
            if (result != ShopResult.Bought || Showing != Kind.Garage || pending == null) return;
            var item = pending;
            pending = null;
            Screen.Hide(release: false);
            Showing = Kind.None;
            StartCoroutine(Work(item, GarageCar));
        }

        /// <summary>Behind the fade: the repair (and the new paint); a respray out of the police's sight loses them.</summary>
        IEnumerator Work(ShopItem item, PlayerCar car)
        {
            Working = true;
            Hold?.Invoke(true);
            var paint = GarageRules.PaintOf(item.Id);
            int stars = StarsNow;
            bool lose = paint.HasValue && GarageRules.ResprayClearsWanted(stars, SeenNow);
            for (float t = 0f; t < FadeOut; t += Time.deltaTime) { Fade = Mathf.Clamp01(t / FadeOut); KeepHeld(); yield return null; }
            Fade = 1f;
            Apply(car, paint, lose, stars);
            for (float t = 0f; t < FadeHold; t += Time.deltaTime) { KeepHeld(); yield return null; }
            for (float t = 0f; t < FadeIn; t += Time.deltaTime) { Fade = 1f - Mathf.Clamp01(t / FadeIn); KeepHeld(); yield return null; }
            Fade = 0f;
            Working = false;
            if (Interrupted == null || !Interrupted()) Hold?.Invoke(false);
        }

        void KeepHeld()
        {
            if (Held != null && !Held() && (Paused == null || !Paused())) Hold?.Invoke(true);
        }

        /// <summary>The work itself, at once (the fade's black; tests).</summary>
        public void Apply(PlayerCar car, PaintChoice? paint, bool lose, int stars)
        {
            if (car == null || car.Wrecked) return;
            bool matched = lose && Matches != null && Matches(car);
            string was = car.Paint;
            if (paint.HasValue) car.SetPaint(paint.Value.Hex);
            Fix(car);
            Repaired?.Invoke(car);
            LastLostPolice = false;
            LastBrokeDescription = false;
            if (paint.HasValue)
            {
                Resprays++;
                if (lose)
                {
                    LastBrokeDescription = matched && (Matches == null || !Matches(car));
                    LoseTrail?.Invoke();
                    LastLostPolice = StarsNow == 0;
                }
                Say(lose && LastLostPolice ? LostBanner : ResprayedBanner);
                Debug.Log($"[shop] resprayed {car.Data?.Id}: {was} -> {car.Paint} ({paint.Value.Name}), {stars} star(s) -> {StarsNow}, description broken {LastBrokeDescription}");
            }
            else
            {
                Repairs++;
                Say(RepairedBanner);
                Debug.Log($"[shop] repaired {car.Data?.Id}");
            }
        }

        void Say(string what)
        {
            banner = what;
            bannerUntil = Time.time + BannerSeconds + FadeHold + FadeIn;
        }

        /// <summary>Whether the garage has something to fix on <paramref name="car"/>: engine damage, smoke or fire, a holed tank, a tyre,
        /// a dent, glass or a lamp, a panel open or off.</summary>
        public static bool Damaged(PlayerCar car)
        {
            if (car == null) return false;
            var b = car.Burn;
            if (b != null && (b.State.Health < 0.995 || b.State.Engine > 0.005 || b.Stage != EngineStage.Clean || b.Leaking || b.Burning)) return true;
            if (car.Tyres != null && car.Tyres.Damaged > 0) return true;
            var d = car.Dents;
            if (d != null && (d.MaxDisplacementM > 0.003 || d.CrackedPanes > 0 || d.BrokenLamps > 0)) return true;
            var p = car.Parts;
            return p != null && p.Opened + p.Cracked + p.Detached > 0;
        }

        /// <summary>The repair: the engine (its damage stages, smoke, fire, the holed tank), the body's dents and crash marks, the glass and
        /// the lamps, every panel back on and shut, four new tyres; the paint put back on the blocks the resets cleared.</summary>
        public static void Fix(PlayerCar car)
        {
            if (car == null || car.Wrecked) return;
            car.Burn?.Repair();
            car.Dents?.Reset();
            car.Parts?.Reset();
            car.Tyres?.Repair();
            car.Visual?.RepairLamps();
            car.SetPaint(car.Paint);
            car.Running = true;
        }

        // ---- the counter ---------------------------------------------------------------------------------------------------------------

        /// <summary>Opens the market's counter (shut while wanted: its rows say so).</summary>
        public bool OpenCounter()
        {
            if (Working || Screen.Open) return false;
            Showing = Kind.Counter;
            Screen.Rows = CounterRows;
            Screen.Cash = () => Wallet != null ? Wallet.Cash : 0;
            Screen.Note = () => CounterRules.Shut(StarsNow) ? CounterRules.Closed : "Corner shop counter";
            Screen.Show(new ShopDialog(CounterName.ToUpperInvariant(), CounterRows(), () => Wallet != null ? Wallet.Cash : int.MaxValue, CounterPurchase));
            Debug.Log(FormattableString.Invariant($"[shop] counter: open, health {Vitals?.Health:0}, armour {Vitals?.Armour:0}, cash {Wallet?.Cash}"));
            return true;
        }

        IEnumerable<ShopItem> CounterRows()
        {
            double h = Vitals != null ? Vitals.Health : 0, hm = Vitals != null ? Vitals.MaxHealth : 100;
            double a = Vitals != null ? Vitals.Armour : 0, am = Vitals != null ? Vitals.MaxArmour : 40;
            var rows = CounterRules.Rows(h, hm, a, am);
            if (CounterRules.Shut(StarsNow)) foreach (var r in rows) r.Refusal = CounterRules.Closed;
            return rows;
        }

        string CounterPurchase(ShopItem item)
        {
            if (CounterRules.Shut(StarsNow)) return Refuse(CounterRules.Closed);
            string why = item.Id == CounterRules.FirstAidId ? CounterRules.FirstAidRefusal(Vitals?.Health ?? 0, Vitals?.MaxHealth ?? 100)
                : item.Id == CounterRules.VestId ? CounterRules.VestRefusal(Vitals?.Armour ?? 0, Vitals?.MaxArmour ?? 40) : "Not sold here";
            if (why != null) return Refuse(why);
            if (Wallet != null && item.Price > 0 && Wallet.Spend(item.Price) == 0) return Refuse(ShopDialog.NoCash);
            if (item.Id == CounterRules.FirstAidId) Vitals?.Heal(CounterRules.FirstAidHealth);
            else Vitals?.AddArmour(Vitals.MaxArmour);
            CounterSales++;
            Debug.Log(FormattableString.Invariant($"[shop] counter: sold {item.Id} for ${item.Price}: health {Vitals?.Health:0}, armour {Vitals?.Armour:0}, cash {Wallet?.Cash}"));
            return null;
        }

        // ---- the HUD -------------------------------------------------------------------------------------------------------------------

        /// <summary>The garage's blip (the market's comes with the city map's shops) and the banner after the work.</summary>
        public void Fill(HudModel m)
        {
            m.Blips.Add(new MapBlip { X = BayX, Z = BayZ, Kind = BlipKind.Shop, Local = true });
            string b = Banner;
            if (b.Length > 0 && string.IsNullOrEmpty(m.Report)) { m.Report = b; m.ReportFailed = false; }
            if (Screen.Open) m.VehiclePrompt = "";
        }

        // ---- the marks in the street ---------------------------------------------------------------------------------------------------

        /// <summary>The bay painted on the pavement, the garage's sign over it and a ring at the market's door (scene roots: the floating
        /// origin moves them).</summary>
        public void Build()
        {
            if (props.Count > 0) return;
            var teal = Mat(new Color(0.36f, 0.86f, 0.80f), 0.85f);
            var fill = Mat(new Color(0.36f, 0.86f, 0.80f), 0.16f);
            var board = Mat(new Color(0.07f, 0.10f, 0.11f), 0.9f);
            var bay = Prop("Slant bay", Here(BayX, StreetY + 0.025f, BayZ));
            Strip(bay.transform, "fill", Vector3.zero, new Vector2(BayHalfX * 2f, BayHalfZ * 2f), fill);
            const float w = 0.16f;
            Strip(bay.transform, "front", new Vector3(0f, 0.002f, BayHalfZ - w / 2f), new Vector2(BayHalfX * 2f, w), teal);
            Strip(bay.transform, "back", new Vector3(0f, 0.002f, -BayHalfZ + w / 2f), new Vector2(BayHalfX * 2f, w), teal);
            Strip(bay.transform, "left", new Vector3(BayHalfX - w / 2f, 0.002f, 0f), new Vector2(w, BayHalfZ * 2f), teal);
            Strip(bay.transform, "right", new Vector3(-BayHalfX + w / 2f, 0.002f, 0f), new Vector2(w, BayHalfZ * 2f), teal);
            // the sign: in front of the canopy's edge (z 120.2), facing the street (+z)
            var sign = Prop("Slant sign", Here(BayX, StreetY + 4.3f, 120.45));
            sign.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            var back = Strip(sign.transform, "board", new Vector3(0f, 0f, 0.03f), new Vector2(7.4f, 1.2f), board);
            back.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Label(sign.transform, "SLANT MOTOR WORKS", new Vector3(0f, 0.17f, 0f), 0.11f, new Color(0.95f, 0.78f, 0.49f));
            Label(sign.transform, "REPAIR  ·  RESPRAY", new Vector3(0f, -0.34f, 0f), 0.055f, new Color(0.36f, 0.86f, 0.80f));
            var door = Prop("Market door", Here(DoorX, StreetY + 0.025f, DoorZ - 0.5));
            Ring(door.transform, 0.75f, 0.1f, teal);
            Disc(door.transform, 0.7f, fill);
        }

        GameObject Prop(string name, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.position = at;
            props.Add(go);
            return go;
        }

        /// <summary>Snaps the marks onto the street once its tiles are there (the anchors' height until then).</summary>
        void Ground()
        {
            if (grounded.Count >= props.Count - 1 || Player == null) return;
            Vector3 me = Player();
            foreach (var go in props)
            {
                if (go == null || go.name == "Slant sign" || grounded.Contains(go)) continue;
                Vector3 p = go.transform.position;
                if ((p - me).sqrMagnitude > 90f * 90f) continue;
                if (Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 8f, Physics.DefaultRaycastLayers & ~OpenCity.Tiers.PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore))
                    go.transform.position = new Vector3(p.x, hit.point.y + 0.025f, p.z);
                grounded.Add(go);
            }
        }

        static GameObject Strip(Transform parent, string name, Vector3 at, Vector2 size, Material m)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            var mesh = new Mesh { name = "ShopStrip" };
            float x = size.x / 2f, z = size.y / 2f;
            mesh.SetVertices(new List<Vector3> { new Vector3(-x, 0f, -z), new Vector3(-x, 0f, z), new Vector3(x, 0f, z), new Vector3(x, 0f, -z) });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Draw(go, mesh, m);
            return go;
        }

        static void Ring(Transform parent, float radius, float width, Material m)
        {
            var go = new GameObject("ring");
            go.transform.SetParent(parent, false);
            var v = new List<Vector3>();
            var t = new List<int>();
            const int n = 40;
            for (int i = 0; i <= n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f, c = Mathf.Cos(a), s = Mathf.Sin(a);
                v.Add(new Vector3(c * (radius - width), 0.002f, s * (radius - width)));
                v.Add(new Vector3(c * radius, 0.002f, s * radius));
            }
            for (int i = 0; i < n; i++) { int k = i * 2; t.AddRange(new[] { k, k + 1, k + 3, k, k + 3, k + 2 }); }
            var mesh = new Mesh { name = "ShopRing" };
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Draw(go, mesh, m);
        }

        static void Disc(Transform parent, float radius, Material m)
        {
            var go = new GameObject("disc");
            go.transform.SetParent(parent, false);
            var v = new List<Vector3> { Vector3.zero };
            var t = new List<int>();
            const int n = 40;
            for (int i = 0; i <= n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f;
                v.Add(new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
            for (int i = 1; i <= n; i++) t.AddRange(new[] { 0, i + 1, i });
            var mesh = new Mesh { name = "ShopDisc" };
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Draw(go, mesh, m);
        }

        static void Draw(GameObject go, Mesh mesh, Material m)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        static void Label(Transform parent, string text, Vector3 at, float size, Color color)
        {
            var go = new GameObject("text " + text);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var tm = go.AddComponent<TextMesh>();
            tm.font = font;
            tm.text = text;
            tm.fontSize = 64;
            tm.characterSize = size;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            tm.color = color;
            var r = go.GetComponent<MeshRenderer>();
            if (font != null) r.sharedMaterial = font.material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        /// <summary>A see-through unlit colour: the mission markers' material (built with the project, so its variant is in the build),
        /// tinted.</summary>
        Material Mat(Color color, float alpha)
        {
            var src = Resources.Load<Material>(OpenCity.Missions.MissionMarkers.MaterialFolder + "MarkerTeal");
            Material m;
            if (src != null) m = new Material(src) { name = "Shop mark" };
            else
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "Shop mark (runtime)" };
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_ZWrite", 0f);
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            color.a = alpha;
            m.SetColor("_BaseColor", color);
            materials.Add(m);
            return m;
        }

        void OnDisable()
        {
            if (Working) { Working = false; Fade = 0f; if (Interrupted == null || !Interrupted()) Hold?.Invoke(false); }
        }

        void OnDestroy()
        {
            foreach (var go in props) if (go != null) Destroy(go);
            props.Clear();
            foreach (var m in materials) if (m != null) Destroy(m);
            materials.Clear();
        }
    }
}
