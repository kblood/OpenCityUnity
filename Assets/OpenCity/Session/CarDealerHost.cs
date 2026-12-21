using System;
using GameSystems.Signage;
using System.Collections;
using System.Collections.Generic;
using GameSystems.PlayerState;
using GameSystems.Shops;
using OpenCity.Hud;
using OpenCity.MissionCars;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane car-dealer (BACKLOG 69): Wren Flat Motors, a used-car lot on the open forecourt west of the Seagrape lock-ups by the start.
    /// <para>Buying: one used car of each catalogue model stands on the lot's back row. At the sales booth's door E opens the dialog
    /// (the <see cref="ShopScreen"/> kit): a used Mote $240, the others at their <see cref="Prices"/> (a model missing there at
    /// <see cref="DealerRules.DefaultPrice"/>). The car bought is his where it stands, an owned car of the garages (saved like one), and
    /// the game autosaves. A sold stand is restocked once he is away. Nothing is sold to a man the police want.</para>
    /// <para>Selling: drive a car into the amber bay at the lot's front and stop, and the sell dialog opens: what the dealer pays,
    /// by model and damage (<see cref="DealerRules.SellPrice"/>); a car without papers (stolen) at half. The dealer will not touch a
    /// police car, scrap, or anything while he is wanted. The sale happens behind a short fade: he stands by the bay, the car is gone
    /// and the cash is his.</para>
    /// Everything it needs from the session comes in as delegates, so the PlayMode tests run it without a city.
    /// </summary>
    public sealed class CarDealerHost : MonoBehaviour
    {
        // ---- the places (JS frame, metres: x east, z south) -------------------------------------------------------------------------

        public const string Name = "Wren Flat Motors";
        /// <summary>The lot: block b1_2's open forecourt between the street's kerb trees and the towers (x 196-238, z 263.6-292).</summary>
        public const double LotMinX = 196, LotMaxX = 238, LotMinZ = 263.6, LotMaxZ = 292;
        /// <summary>The sales booth (its middle; door on the east side) and the door spot where E opens the dialog.</summary>
        public const double BoothX = 199.2, BoothZ = 268.5;
        public const float BoothWidth = 3.2f, BoothDepth = 2.6f, BoothHeight = 2.5f;
        public const double DoorX = BoothX + BoothWidth / 2 + 0.9, DoorZ = BoothZ;
        public const float DoorReach = 1.8f;
        /// <summary>The sell bay at the lot's front, straight in from the kerb gap between the street lamps at x 224 and 252.</summary>
        public const double BayX = 228, BayZ = 271.5;
        public const float BayHalfX = 2.4f, BayHalfZ = 3.6f;
        /// <summary>The back row: one used car a stand, nose to the street (JS yaw π drives north).</summary>
        public static readonly double[] StandX = { 204, 210, 216, 222, 228, 234 }; // six models (lane car-models): 6 m apart, inside the lot
        public const double StandZ = 286.4, StandYaw = Math.PI;
        public const float StreetY = 0.16f;

        /// <summary>The used cars' list prices (model id: dollars); a model missing here is listed at <see cref="DealerRules.DefaultPrice"/>.</summary>
        public static readonly IReadOnlyDictionary<string, int> Prices = new Dictionary<string, int>
        {
            { "mote_hatch", 240 },
            { "vireo_coupe", 560 },
            { "halden_suv", 720 },
            // lane car-models: the saloon, the GT and the box truck
            { "linden_saloon", 640 },
            { "skarv_gt", 980 },
            { "tolvan_box", 1150 },
        };
        /// <summary>The used cars' paints, one a stand.</summary>
        public static readonly string[] Paints = { "#8a3b32", "#c9bfa6", "#2f4c6b", "#5b6b3a", "#6b6f74", "#3e5a5e" };

        /// <summary>Display cars come within this of the player (m, flat), go beyond <see cref="HideBeyond"/>; a sold stand fills again
        /// once he is past <see cref="RestockBeyond"/>.</summary>
        public const float ShowWithin = 150f, HideBeyond = 220f, RestockBeyond = 80f;
        /// <summary>A display car settles on its wheels this long before it is frozen.</summary>
        public const float SettleSeconds = 1.2f;
        public const float StopSpeed = 1.2f, StopSeconds = 0.5f;
        public const float FadeOut = 0.35f, FadeHold = 0.9f, FadeIn = 0.45f;
        public const float BannerSeconds = 3.5f, TickSeconds = 0.5f;
        /// <summary>He stands this far west of the bay's edge after a sale (m).</summary>
        public const float StandOff = 1.2f;
        public const string SellId = "sell";

        public static string BuyPrompt => KeyBindings.Prompt(Act.Use, "Buy a car · " + Name);
        public static string SellPrompt => KeyBindings.Prompt(Act.Use, "Sell · " + Name);

        /// <summary>The kerb in front of the sell bay is kept free of parked cars (JS x, z, radius), so a car can always pull in.</summary>
        public static IEnumerable<Vector3> ParkingReserved()
        {
            yield return new Vector3((float)BayX, 257.2f, 6.5f);
            yield return new Vector3((float)BayX - 6f, 257.2f, 4f);
        }

        /// <summary>A model's list price at the lot.</summary>
        public static int ListPrice(string model) => DealerRules.ListPrice(Prices, model);

        public enum Kind { None, Buy, Sell }

        // ---- the session's side ----------------------------------------------------------------------------------------------------

        public Wallet Wallet;
        /// <summary>The car the player sits in at the wheel (null on foot, getting in or out, on a bike).</summary>
        public Func<PlayerCar> Car;
        /// <summary>The player walks the street in play (on foot, no screen up).</summary>
        public Func<bool> OnFoot;
        /// <summary>The player's position (engine).</summary>
        public Func<Vector3> Player;
        /// <summary>Stars, or a call to the police under way.</summary>
        public Func<bool> Wanted;
        /// <summary>A police car he stole (a car with a light bar counts too).</summary>
        public Func<PlayerCar, bool> Police;
        /// <summary>A car the lot does not take (a mission's car).</summary>
        public Func<PlayerCar, bool> NotACar;
        /// <summary>One of his own cars (the garages').</summary>
        public Func<PlayerCar, bool> Owns;
        /// <summary>One of his cars is remembered as parked at a JS point (put away far off, brought back near): its stand stays empty.</summary>
        public Func<double, double, bool> Parked;
        /// <summary>A display car bought: it is his now (registered with the car entry, an owned car where it stands).</summary>
        public Action<PlayerCar> Adopt;
        /// <summary>A car sold: gone from the world (his owned cars, or the session's lists for one without papers).</summary>
        public Action<PlayerCar> Gone;
        public Func<bool> Interrupted, OtherPrompt, Paused, Held;
        public Action<bool> Hold;
        /// <summary>Out of the car and standing at an engine point facing a yaw (degrees): the session's car entry and camera.</summary>
        public Action<Vector3, float> PutPlayer;
        /// <summary>The autosave (the note, the line to show); false when refused (a mission running).</summary>
        public Func<string, string, bool> Autosave;
        /// <summary>JS frame to engine and back (the floating origin); null: engine = (-x, y, z).</summary>
        public Func<double, double, double, Vector3> Engine;
        public Func<Vector3, Vector2> Js;
        /// <summary>A new prop made: the session makes it a root of the city's scene (the floating origin moves those).</summary>
        public Action<GameObject> Rooted;
        /// <summary>Lane world-signs: the session's lettering (null: the boards stay blank).</summary>
        public WorldSigns Signs;
        /// <summary>The key pressed this frame (null: the use binding).</summary>
        public Func<bool> Pressed;

        // ---- state ---------------------------------------------------------------------------------------------------------------------

        public ShopScreen Screen { get; private set; }
        public Kind Showing { get; private set; }
        public bool Working { get; private set; }
        public float Fade { get; private set; }
        /// <summary>The dialog is up, shut this frame or a sale runs: the pause menu and the other prompts leave the keys alone.</summary>
        public bool Busy => Working || Screen != null && (Screen.Open || Screen.ClosedFrame == Time.frameCount);
        public int Bought { get; private set; }
        public int Sales { get; private set; }
        public int Refusals { get; private set; }
        public int Restocks { get; private set; }
        public string LastRefusal { get; private set; } = "";
        /// <summary>The last car bought (its model) and what the last sale paid.</summary>
        public string LastBoughtModel { get; private set; } = "";
        public PlayerCar LastBoughtCar { get; private set; }
        public int LastSalePrice { get; private set; }
        public bool LastSaleOwned { get; private set; }
        public string Banner => Time.time < bannerUntil ? banner : "";
        /// <summary>The car in the sell bay the dialog is about.</summary>
        public PlayerCar SaleCar { get; private set; }
        /// <summary>The car stopped in the bay and the dialog opened (or was left) for it; it opens again once it has left the bay (E does).</summary>
        public bool Latched { get; private set; }

        /// <summary>One stand of the back row: its model, paint and the display car on it (null while away, or sold and not restocked).</summary>
        public sealed class Stand
        {
            public int Index;
            public double X, Z;
            public string Model, Paint;
            public PlayerCar Car;
            public bool Sold, Frozen;
            /// <summary>The model cannot be made in this build: the stand stays empty for good.</summary>
            public bool Broken;
            public float Settle;
            public string Id => "stand-" + Index;
        }

        readonly List<Stand> stands = new List<Stand>();
        public IReadOnlyList<Stand> Stands => stands;

        ShopItem pending;
        string banner = "";
        float bannerUntil, still, tickIn;
        PlayerCar bayCar;
        readonly List<GameObject> props = new List<GameObject>();
        readonly List<Material> materials = new List<Material>();
        readonly HashSet<GameObject> grounded = new HashSet<GameObject>();

        public static CarDealerHost Create(Transform parent, IEnumerable<string> models = null)
        {
            var go = new GameObject("Car dealer");
            if (parent != null) go.transform.SetParent(parent, false);
            var host = go.AddComponent<CarDealerHost>();
            host.Stock(models ?? CarCatalog.Slice);
            host.Screen = ShopScreen.Create(go.transform);
            host.Screen.Hold = on => host.Hold?.Invoke(on);
            host.Screen.Held = () => host.Held == null || host.Held();
            host.Screen.Paused = () => host.Paused != null && host.Paused();
            host.Screen.Acted += host.OnActed;
            return host;
        }

        /// <summary>One stand a model (as many as there are stands), cheapest first.</summary>
        void Stock(IEnumerable<string> models)
        {
            var list = new List<string>();
            foreach (var m in models) if (!string.IsNullOrEmpty(m) && !list.Contains(m)) list.Add(m);
            list.Sort((a, b) => ListPrice(a) != ListPrice(b) ? ListPrice(a).CompareTo(ListPrice(b)) : string.CompareOrdinal(a, b));
            for (int i = 0; i < list.Count && i < StandX.Length; i++)
                stands.Add(new Stand { Index = i, X = StandX[i], Z = StandZ, Model = list[i], Paint = Paints[i % Paints.Length] });
        }

        // ---- where ---------------------------------------------------------------------------------------------------------------------

        Vector3 Here(double x, double y, double z) => Engine != null ? Engine(x, y, z) : new Vector3((float)-x, (float)y, (float)z);
        Vector2 JsOf(Vector3 engine) => Js != null ? Js(engine) : new Vector2(-engine.x, engine.z);
        static Quaternion UnityYaw(double jsYaw) => Quaternion.Euler(0f, (float)(-jsYaw * 180.0 / Math.PI), 0f);
        Vector3 PlayerNow => Player != null ? Player() : Vector3.zero;

        /// <summary>Whether <paramref name="car"/>'s middle is in the sell bay.</summary>
        public bool InBay(PlayerCar car)
        {
            if (car == null || car.Model == null) return false;
            Vector2 p = JsOf(car.Rig != null && car.Rig.Body != null ? car.Rig.Body.worldCenterOfMass : car.Model.position);
            return Math.Abs(p.x - BayX) <= BayHalfX && Math.Abs(p.y - BayZ) <= BayHalfZ;
        }

        /// <summary>Whether the player stands within <paramref name="reach"/> of the booth's door.</summary>
        public bool AtDoor(float reach = DoorReach)
        {
            if (Player == null) return false;
            Vector2 p = JsOf(Player());
            return new Vector2(p.x - (float)DoorX, p.y - (float)DoorZ).magnitude <= reach;
        }

        bool WantedNow => Wanted != null && Wanted();

        double Away(double x, double z)
        {
            Vector2 me = JsOf(PlayerNow);
            double dx = me.x - x, dz = me.y - z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        // ---- the prompt ------------------------------------------------------------------------------------------------------------

        /// <summary>The HUD's E line: "E  Buy a car · Wren Flat Motors" at the booth, "E  Sell · Wren Flat Motors" in the bay after
        /// leaving its dialog; else "".</summary>
        public string PromptNow
        {
            get
            {
                if (Busy) return "";
                var car = Car?.Invoke();
                if (car != null) return Latched && car == bayCar && InBay(car) ? SellPrompt : "";
                if (OnFoot != null && !OnFoot() || !AtDoor()) return "";
                return BuyPrompt;
            }
        }

        bool KeyPressed(string context) => Pressed != null ? Pressed() : KeyBindings.Pressed(Act.Use, context);

        // ---- time ----------------------------------------------------------------------------------------------------------------------

        void Update()
        {
            Ground();
            tickIn -= Time.deltaTime;
            if (tickIn <= 0f) { tickIn = TickSeconds; Tick(); }
            Settle(Time.deltaTime);
            if (Working) return;
            if (Screen.Open) { Watch(); return; }
            if (Paused != null && Paused() || Interrupted != null && Interrupted()) { still = 0f; return; }
            if (SellBay(Time.deltaTime)) return;
            Booth();
        }

        /// <summary>The car in the bay: stopped there, the sell dialog opens (once a visit); E opens it again.</summary>
        bool SellBay(float dt)
        {
            var car = Car?.Invoke();
            if (car == null || !InBay(car)) { bayCar = null; Latched = false; still = 0f; return false; }
            if (car != bayCar) { bayCar = car; Latched = false; still = 0f; }
            if (Latched)
            {
                if (Screen.ClosedFrame < Time.frameCount - 1 && (OtherPrompt == null || !OtherPrompt()) && KeyPressed(Ctx.Car)) OpenSale(car);
                return true;
            }
            float speed = car.Rig != null && car.Rig.Body != null ? car.Rig.Body.linearVelocity.magnitude : 0f;
            still = speed < StopSpeed ? still + dt : 0f;
            if (still >= StopSeconds) OpenSale(car);
            return true;
        }

        void Booth()
        {
            if (OnFoot != null && !OnFoot() || !AtDoor()) return;
            if (OtherPrompt != null && OtherPrompt()) return;
            if (Screen.ClosedFrame >= Time.frameCount - 1) return; // the B that shut it
            if (KeyPressed(Ctx.Foot)) OpenBuy();
        }

        /// <summary>While the dialog is up: shut it when the player is taken (down, busted), the car leaves the bay or he the booth.</summary>
        void Watch()
        {
            if (Interrupted != null && Interrupted()) { Debug.Log("[dealer] interrupted"); Screen.Hide(release: false); Showing = Kind.None; return; }
            bool gone = Showing == Kind.Sell ? SaleCar == null || Car?.Invoke() != SaleCar || !InBay(SaleCar)
                : Showing == Kind.Buy && !AtDoor(DoorReach + 1.5f);
            if (gone) { Screen.Hide(); Showing = Kind.None; }
        }

        // ---- the stock on the lot ------------------------------------------------------------------------------------------------------

        static readonly Collider[] touching = new Collider[16];

        /// <summary>No car stands on the stand now (a car he left there, or one driven onto it).</summary>
        bool StandClear(Stand s)
        {
            if (Parked != null && Parked(s.X, s.Z)) return false;
            Vector3 at = Here(s.X, StreetY + 0.9, s.Z);
            int n = Physics.OverlapBoxNonAlloc(at, new Vector3(1.2f, 0.6f, 2.4f), touching, UnityYaw(StandYaw), PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (s.Car == null || !touching[i].transform.IsChildOf(s.Car.transform)) return false;
            return true;
        }

        static bool Grounded(Vector3 at, out Vector3 ground)
        {
            ground = at;
            if (!Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 8f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore)) return false;
            ground = hit.point;
            return true;
        }

        /// <summary>Twice a second: display cars made as he comes near, put away far off; a sold stand restocked once he is away.</summary>
        public void Tick()
        {
            foreach (var s in stands)
            {
                if (s.Broken) continue;
                double d = Away(s.X, s.Z);
                if (s.Car != null && s.Car.Model == null) { s.Car = null; s.Frozen = false; }
                if (s.Sold)
                {
                    if (d > RestockBeyond && StandClear(s)) { s.Sold = false; Restocks++; Debug.Log($"[dealer] {s.Id}: a used {s.Model} again"); }
                    else continue;
                }
                if (s.Car != null && d > HideBeyond) { Destroy(s.Car.gameObject); s.Car = null; s.Frozen = false; continue; }
                if (s.Car == null && d <= ShowWithin) Show(s);
            }
        }

        void Show(Stand s)
        {
            if (!Grounded(Here(s.X, StreetY, s.Z), out Vector3 ground) || !StandClear(s)) return;
            try { s.Car = PlayerCar.Spawn(s.Model, ground + Vector3.up * 0.1f, UnityYaw(StandYaw), null, s.Paint); }
            catch (Exception e)
            {
                Debug.LogWarning($"[dealer] {s.Id}: the {s.Model} cannot be made ({e.Message}); the stand stays empty");
                s.Broken = true;
                return;
            }
            s.Car.gameObject.name = "Lot car " + s.Model;
            CarVehicleLeg.Park(s.Car);
            s.Frozen = false;
            s.Settle = SettleSeconds;
        }

        /// <summary>A display car settles on its wheels, then stands still out of the physics (nobody pushes it off its stand).</summary>
        void Settle(float dt)
        {
            foreach (var s in stands)
            {
                if (s.Car == null || s.Frozen || s.Car.Rig == null || s.Car.Rig.Body == null) continue;
                s.Settle -= dt;
                if (s.Settle > 0f) continue;
                s.Car.Rig.Body.linearVelocity = Vector3.zero;
                s.Car.Rig.Body.angularVelocity = Vector3.zero;
                s.Car.Rig.Body.isKinematic = true;
                s.Car.enabled = false;
                s.Frozen = true;
            }
        }

        /// <summary>The floating origin moved: the display cars' poses with it (they are not the car entry's, which shifts its own).</summary>
        public void Shift(Vector3 delta)
        {
            foreach (var s in stands)
                if (s.Car != null && s.Car.Rig != null) s.Car.Shift(delta);
        }

        Stand StandOf(string id)
        {
            foreach (var s in stands) if (s.Id == id) return s;
            return null;
        }

        static string NameOf(string model)
        {
            try { var data = CarCatalog.Load(model); if (data != null && !string.IsNullOrEmpty(data.Name)) return data.Name; }
            catch (Exception) { }
            return model;
        }

        // ---- buying --------------------------------------------------------------------------------------------------------------------

        /// <summary>Opens the booth's dialog: the used cars on the lot.</summary>
        public bool OpenBuy()
        {
            if (Working || Screen.Open) return false;
            Showing = Kind.Buy;
            Screen.Rows = BuyRows;
            Screen.Cash = () => Wallet != null ? Wallet.Cash : 0;
            Screen.Note = () => WantedNow ? DealerRules.WantedRefusal : "Used cars · drive yours into the bay to sell";
            Screen.Accept = "Buy";
            Screen.Show(new ShopDialog(Name.ToUpperInvariant(), BuyRows(), () => Wallet != null ? Wallet.Cash : int.MaxValue, BuyPurchase));
            Debug.Log(FormattableString.Invariant($"[dealer] booth: open, {stands.Count} stands, cash {Wallet?.Cash}, wanted {WantedNow}"));
            return true;
        }

        public IEnumerable<ShopItem> BuyRows()
        {
            bool wanted = WantedNow;
            foreach (var s in stands)
            {
                string why = DealerRules.BuyRefusal(!s.Sold && s.Car != null, wanted);
                yield return new ShopItem(s.Id, "Used " + NameOf(s.Model), ListPrice(s.Model), "On the lot · row " + (s.Index + 1), why, s.Paint);
            }
        }

        string BuyPurchase(ShopItem item)
        {
            var s = StandOf(item.Id);
            if (s == null) return Refuse("Not on the lot");
            string why = DealerRules.BuyRefusal(!s.Sold && s.Car != null && s.Car.Model != null, WantedNow);
            if (why != null) return Refuse(why);
            int price = ListPrice(s.Model);
            if (Wallet != null && Wallet.Spend(price) == 0) return Refuse(ShopDialog.NoCash);
            HandOver(s, price);
            return null;
        }

        /// <summary>The display car on <paramref name="s"/> is his: back in the physics, parked, an owned car where it stands.</summary>
        void HandOver(Stand s, int price)
        {
            var car = s.Car;
            s.Car = null;
            s.Sold = true;
            s.Frozen = false;
            if (car.Rig != null && car.Rig.Body != null) car.Rig.Body.isKinematic = false;
            car.enabled = true;
            CarVehicleLeg.Park(car);
            car.gameObject.name = "PlayerCar " + s.Model;
            Adopt?.Invoke(car);
            Bought++;
            LastBoughtModel = s.Model;
            LastBoughtCar = car;
            Debug.Log(FormattableString.Invariant($"[dealer] sold the used {s.Model} on {s.Id} to him for ${price}: cash {Wallet?.Cash}"));
            Say("BOUGHT · Used " + NameOf(s.Model) + " · on the lot");
            if (Autosave != null) Autosave("Car bought: " + NameOf(s.Model), "Game saved"); // the banner says what was bought
        }

        // ---- selling -------------------------------------------------------------------------------------------------------------------

        /// <summary>What the dealer sees of <paramref name="car"/>.</summary>
        public SaleFacts FactsOf(PlayerCar car)
        {
            var facts = new SaleFacts
            {
                Police = car != null && (Police != null && Police(car) || car.Model != null && car.Model.Find("LightBar") != null),
                NotACar = car == null || car.Data == null || NotACar != null && NotACar(car),
                Wrecked = car != null && (car.Wrecked || car.Charred || car.Burn != null && car.Burn.Burning),
                Wanted = WantedNow,
                Owned = car != null && Owns != null && Owns(car),
                Wear = WearOf(car),
            };
            return facts;
        }

        /// <summary>A car's wear from its damage state (body health, engine, the worst crushed side, bad tyres).</summary>
        public static double WearOf(PlayerCar car)
        {
            if (car == null || car.Rig == null || car.Rig.Damage == null) return 0;
            var d = car.Rig.Damage;
            double crush = 0;
            if (d.Zones != null) foreach (var z in d.Zones) crush = Math.Max(crush, z);
            return DealerRules.Wear(d.Health, d.Engine, crush, car.Tyres != null ? car.Tyres.Damaged : 0);
        }

        /// <summary>Opens the sell dialog about <paramref name="car"/> (it must be in the bay).</summary>
        public bool OpenSale(PlayerCar car)
        {
            if (car == null || Working || Screen.Open) return false;
            SaleCar = car;
            bayCar = car;
            Latched = true;
            Showing = Kind.Sell;
            Screen.Rows = SaleRows;
            Screen.Cash = () => Wallet != null ? Wallet.Cash : 0;
            Screen.Note = () => WantedNow ? DealerRules.WantedRefusal : "We buy cars · cash, no questions";
            Screen.Accept = "Sell";
            Screen.Show(new ShopDialog(Name.ToUpperInvariant(), SaleRows(), () => Wallet != null ? Wallet.Cash : int.MaxValue, SalePurchase));
            var f = FactsOf(car);
            Debug.Log(FormattableString.Invariant($"[dealer] bay: {car.Data?.Id} in, owned {f.Owned}, police {f.Police}, wanted {f.Wanted}, wear {f.Wear:0.00}"));
            return true;
        }

        public IEnumerable<ShopItem> SaleRows()
        {
            var car = SaleCar;
            string model = car != null && car.Data != null ? car.Data.Id : null;
            yield return DealerRules.SaleRow(SellId, "Sell the " + (model != null ? NameOf(model) : "car"), ListPrice(model), FactsOf(car));
        }

        string SalePurchase(ShopItem item)
        {
            ShopItem now = null;
            foreach (var row in SaleRows()) if (row.Id == item.Id) { now = row; break; }
            if (now == null) return Refuse("Not offered");
            if (now.Refusal != null) return Refuse(now.Refusal);
            pending = now;
            return null;
        }

        string Refuse(string why)
        {
            Debug.Log($"[dealer] {Showing}: refused, {why}");
            return why;
        }

        void OnActed(ShopResult result)
        {
            if (result == ShopResult.Refused) { Refusals++; LastRefusal = Screen.Dialog?.Message ?? ""; }
            if (result == ShopResult.Closed) Showing = Kind.None;
            if (result != ShopResult.Bought) return;
            if (Showing == Kind.Buy)
            {
                // the car is his: the dialog goes, so he can walk to it
                Screen.Hide();
                Showing = Kind.None;
                return;
            }
            if (Showing != Kind.Sell || pending == null) return;
            var item = pending;
            pending = null;
            Screen.Hide(release: false);
            Showing = Kind.None;
            StartCoroutine(Sell(item, SaleCar));
        }

        /// <summary>Behind the fade: he stands beside the bay, the car is gone and the dealer's cash is his.</summary>
        IEnumerator Sell(ShopItem item, PlayerCar car)
        {
            Working = true;
            Hold?.Invoke(true);
            for (float t = 0f; t < FadeOut; t += Time.deltaTime) { Fade = Mathf.Clamp01(t / FadeOut); KeepHeld(); yield return null; }
            Fade = 1f;
            bool owned = false;
            int paid = 0;
            if (car != null && car.Model != null)
            {
                owned = Owns != null && Owns(car);
                string model = car.Data != null ? car.Data.Id : "car";
                Vector3 beside = Here(BayX - BayHalfX - StandOff, StreetY, BayZ);
                Grounded(beside, out beside);
                PutPlayer?.Invoke(beside, (float)(-Math.PI / 2 * 180.0 / Math.PI)); // facing the bay (east)
                if (SaleCar == car) SaleCar = null;
                bayCar = null;
                Latched = false;
                Gone?.Invoke(car);
                paid = item.Price;
                Wallet?.Credit(paid);
                Sales++;
                LastSalePrice = paid;
                LastSaleOwned = owned;
                Debug.Log(FormattableString.Invariant($"[dealer] bought his {model} ({(owned ? "his own" : "no papers")}) for ${paid}: cash {Wallet?.Cash}"));
                Say("SOLD · +" + ShopDialog.Dollars(paid));
            }
            for (float t = 0f; t < FadeHold; t += Time.deltaTime) { KeepHeld(); yield return null; }
            for (float t = 0f; t < FadeIn; t += Time.deltaTime) { Fade = 1f - Mathf.Clamp01(t / FadeIn); KeepHeld(); yield return null; }
            Fade = 0f;
            Working = false;
            if (Interrupted == null || !Interrupted()) Hold?.Invoke(false);
            if (owned && Autosave != null) Autosave("Car sold", "Game saved");
        }

        void KeepHeld()
        {
            if (Held != null && !Held() && (Paused == null || !Paused())) Hold?.Invoke(true);
        }

        void Say(string text)
        {
            banner = text;
            bannerUntil = Time.time + BannerSeconds;
        }

        // ---- the HUD -------------------------------------------------------------------------------------------------------------------

        /// <summary>The lot's blip (a place: within the minimap's circle) and the banner after a deal.</summary>
        public void Fill(HudModel m)
        {
            m.Blips.Add(new MapBlip { X = (LotMinX + LotMaxX) / 2, Z = (LotMinZ + LotMaxZ) / 2, Kind = BlipKind.Dealer, Local = true });
            string b = Banner;
            if (b.Length > 0 && string.IsNullOrEmpty(m.Report)) { m.Report = b; m.ReportFailed = false; }
            if (Screen.Open) m.VehiclePrompt = "";
        }

        // ---- the lot on the street -----------------------------------------------------------------------------------------------------

        /// <summary>The booth, the flags, the stand lines and the sell bay (scene roots: the floating origin moves them).</summary>
        public void Build()
        {
            if (props.Count > 0) return;
            var white = StreetMarks.Mark(new Color(0.95f, 0.95f, 0.92f), 0.8f, materials);
            var amber = StreetMarks.Mark(new Color(1f, 0.55f, 0.12f), 0.9f, materials);
            var amberFill = StreetMarks.Mark(new Color(1f, 0.55f, 0.12f), 0.18f, materials);

            // the stands: a white line between each, from the back of the lot
            var row = Prop("Lot stands", Here(StandX[0], StreetY + 0.025, StandZ));
            double half = (StandX[1] - StandX[0]) / 2;
            for (int i = 0; i <= StandX.Length; i++)
            {
                double x = i < StandX.Length ? StandX[i] - half : StandX[StandX.Length - 1] + half;
                Vector3 local = Here(x, StreetY + 0.025, StandZ) - row.transform.position;
                StreetMarks.Strip(row.transform, "line " + i, local + new Vector3(0f, 0.002f, 0f), new Vector2(0.14f, 5.4f), white);
            }

            // the sell bay: amber fill and outline
            var bay = Prop("Dealer sell bay", Here(BayX, StreetY + 0.025, BayZ));
            StreetMarks.Strip(bay.transform, "fill", Vector3.zero, new Vector2(BayHalfX * 2f, BayHalfZ * 2f), amberFill);
            StreetMarks.Outline(bay.transform, Vector3.zero, new Vector2(BayHalfX * 2f, BayHalfZ * 2f), 0.18f, amber);

            // the booth: white walls, an orange band and a dark roof, the door ring
            var walls = PoliceHost.Paint(new Color(0.9f, 0.89f, 0.84f), 0.3f);
            var band = PoliceHost.Paint(new Color(1f, 0.48f, 0.1f), 0.5f);
            var roof = PoliceHost.Paint(new Color(0.2f, 0.21f, 0.23f), 0.2f);
            var glass = PoliceHost.Paint(new Color(0.16f, 0.26f, 0.32f), 0.9f);
            var booth = Prop("Dealer booth", Here(BoothX, StreetY, BoothZ));
            StreetMarks.Box(booth.transform, "walls", new Vector3(0f, BoothHeight / 2f, 0f), new Vector3(BoothWidth, BoothHeight, BoothDepth), walls);
            var boothBand = StreetMarks.Box(booth.transform, "band", new Vector3(0f, BoothHeight - 0.25f, 0f), new Vector3(BoothWidth + 0.06f, 0.4f, BoothDepth + 0.06f), band, solid: false);
            StreetMarks.Box(booth.transform, "roof", new Vector3(0f, BoothHeight + 0.08f, 0f), new Vector3(BoothWidth + 0.5f, 0.16f, BoothDepth + 0.5f), roof, solid: false);
            // the window and door face east (engine -x)
            StreetMarks.Box(booth.transform, "window", new Vector3(-BoothWidth / 2f - 0.01f, 1.45f, -0.55f), new Vector3(0.04f, 0.9f, 1.1f), glass, solid: false, shadows: false);
            StreetMarks.Box(booth.transform, "door", new Vector3(-BoothWidth / 2f - 0.01f, 1.0f, 0.75f), new Vector3(0.04f, 2.0f, 0.85f), glass, solid: false, shadows: false);
            var door = Prop("Dealer door", Here(DoorX, StreetY + 0.025, DoorZ));
            StreetMarks.Ring(door.transform, 0.75f, 0.1f, amber);
            StreetMarks.Disc(door.transform, 0.7f, amberFill);

            // flags at the lot's street corners: a pole and an orange pennant
            var pole = PoliceHost.Paint(new Color(0.75f, 0.76f, 0.78f), 0.6f);
            foreach (double fx in new[] { LotMinX + 0.6, LotMaxX - 0.6 })
            {
                var flag = Prop("Dealer flag", Here(fx, StreetY, LotMinZ + 0.6));
                StreetMarks.Box(flag.transform, "pole", new Vector3(0f, 2.5f, 0f), new Vector3(0.1f, 5f, 0.1f), pole);
                StreetMarks.Box(flag.transform, "pennant", new Vector3(0f, 4.4f, 0.55f), new Vector3(0.02f, 0.9f, 1.0f), band, solid: false);
            }
            // the sign over the lot's front, between two posts
            var sign = Prop("Dealer sign", Here((LotMinX + BayX - BayHalfX) / 2 + 2, StreetY, LotMinZ + 0.4));
            // the posts stop at the board's bottom edge (2.5 m): run up through it they sat flush with its face, across the lettering
            StreetMarks.Box(sign.transform, "post W", new Vector3(2.6f, 1.26f, 0f), new Vector3(0.12f, 2.52f, 0.12f), pole);
            StreetMarks.Box(sign.transform, "post E", new Vector3(-2.6f, 1.26f, 0f), new Vector3(0.12f, 2.52f, 0.12f), pole);
            var board = StreetMarks.Box(sign.transform, "board", new Vector3(0f, 3.0f, 0f), new Vector3(5.6f, 1.0f, 0.12f), band, solid: false);
            // lane world-signs: a white rule under the name on the street side (the stripe across the middle made way for the lettering)
            StreetMarks.Box(sign.transform, "stripe", new Vector3(0f, 2.62f, -0.07f), new Vector3(4.6f, 0.07f, 0.02f), walls, solid: false, shadows: false);
            Letter(board.transform, boothBand.transform);
        }

        /// <summary>
        /// Lane world-signs: the lot's name on the sign (both faces: the street's and the lot's) and round the booth's band (the name on
        /// the door's side and the street's, USED CARS on the other two), dark on the orange, through the session's <see cref="Signs"/>.
        /// </summary>
        void Letter(Transform board, Transform boothBand)
        {
            if (Signs == null) return;
            var top = new SignStyle { Upper = true, Tracking = 0.06, CapFraction = 0.5, PadFraction = 0.3 };
            // the board fills 0.96 m of 1.0 above the rule; letter that part
            Signs.Letter(board, Vector3.back, Name, darkInk: true, id: "dealer-sign", style: top);
            Signs.Letter(board, Vector3.forward, Name, darkInk: true, id: "dealer-sign-back", style: top);
            var band = new SignStyle { Upper = true, Tracking = 0.05, CapFraction = 0.55, PadFraction = 0.3, Wrap = false };
            // the door is on the booth's east side (engine -x), the street to the south (engine -z)
            Signs.Letter(boothBand, Vector3.left, Name, darkInk: true, id: "dealer-band-door", style: band);
            Signs.Letter(boothBand, Vector3.back, Name, darkInk: true, id: "dealer-band-street", style: band);
            Signs.Letter(boothBand, Vector3.right, "Used cars", darkInk: true, id: "dealer-band-west", style: band);
            Signs.Letter(boothBand, Vector3.forward, "Used cars", darkInk: true, id: "dealer-band-lot", style: band);
        }

        GameObject Prop(string name, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.position = at;
            props.Add(go);
            Rooted?.Invoke(go);
            return go;
        }

        /// <summary>Snaps the props onto the ground once its tiles are there (the anchors' height until then).</summary>
        void Ground()
        {
            if (grounded.Count >= props.Count || Player == null) return;
            Vector3 me = Player();
            foreach (var go in props)
            {
                if (go == null || grounded.Contains(go)) continue;
                Vector3 p = go.transform.position;
                if ((p - me).sqrMagnitude > 120f * 120f) continue;
                if (!RaycastGround(p, go.transform, out float y)) continue;
                bool mark = go.GetComponentInChildren<BoxCollider>() == null;
                go.transform.position = new Vector3(p.x, y + (mark ? 0.025f : 0f), p.z);
                grounded.Add(go);
            }
        }

        static readonly RaycastHit[] hits = new RaycastHit[8];

        static bool RaycastGround(Vector3 at, Transform except, out float y)
        {
            y = at.y;
            int n = Physics.RaycastNonAlloc(at + Vector3.up * 3f, Vector3.down, hits, 8f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                if (except != null && hits[i].collider.transform.IsChildOf(except)) continue;
                if (hits[i].distance < best) { best = hits[i].distance; y = hits[i].point.y; found = true; }
            }
            return found;
        }

        void OnDisable()
        {
            if (Working) { Working = false; Fade = 0f; if (Interrupted == null || !Interrupted()) Hold?.Invoke(false); }
        }

        void OnDestroy()
        {
            foreach (var s in stands) if (s.Car != null) Destroy(s.Car.gameObject);
            foreach (var go in props) if (go != null) Destroy(go);
            props.Clear();
            foreach (var m in materials) if (m != null) Destroy(m);
            materials.Clear();
        }
    }
}
