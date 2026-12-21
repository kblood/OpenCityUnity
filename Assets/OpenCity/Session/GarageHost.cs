using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.Garages;
using GameSystems.PlayerState;
using GameSystems.Saves;
using GameSystems.Shops;
using OpenCity.Hud;
using OpenCity.MissionCars;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>One of the player's garages: where its door is (JS frame: x east, z south, m), the way a car drives in (JS yaw) and its bays.</summary>
    public readonly struct GarageSpot
    {
        public readonly string Id, Name;
        public readonly double X, Z, Yaw;
        public readonly int Bays;
        public GarageSpot(string id, string name, double x, double z, double yaw, int bays) { Id = id; Name = name; X = x; Z = z; Yaw = yaw; Bays = bays; }
    }

    /// <summary>
    /// Lane garages (BACKLOG 28, 69): the player's cars, GTA style. Three small lock-ups by the start (<see cref="Spots"/>): drive a
    /// car in and stop, the screen dips, he stands outside, the roll-up door comes down and the car is his (<see cref="OwnedCars"/>:
    /// model, paint, damage, which garage and bay), and the game autosaves. A stolen police car is turned away ("They'd find it
    /// here"), as are a wreck and a car with the police after it. His cars are on the minimap and the pause map. One he drives out
    /// and leaves in the street is remembered where it stands: past <see cref="OwnedCars.DespawnRadius"/> it is put away and comes back
    /// there once he is near again, unless it blew up (gone) or was left in a traffic lane or during a chase (towed: fetched at the
    /// police station's impound counter for <see cref="OwnedCars.ImpoundFee"/>: the counter's dialog has it delivered into a free garage
    /// bay or left waiting on the station's own lot beside the building, lane car-dealer). A car bought at the used-car lot joins
    /// his cars where it stands (<see cref="Adopt"/>); one of his sold there is gone (<see cref="Sell"/>).
    /// Everything it needs from the session comes in as delegates, so the PlayMode tests run it without a city.
    /// </summary>
    public sealed class GarageHost : MonoBehaviour
    {
        // ---- the places ----------------------------------------------------------------------------------------------------------

        /// <summary>The lock-ups on the forecourt south of the E-W street by the start (block b1_2, between its street trees) and one on
        /// the open half of block b1_1 north of it. Door centres on the block face; yaw 0 drives south, π north.</summary>
        public static readonly GarageSpot[] Spots =
        {
            new GarageSpot("seagrape-1", "Seagrape Lock-ups", 266.2, 262.4, 0.0, 2),
            new GarageSpot("seagrape-2", "Seagrape End", 247.2, 262.4, 0.0, 1),
            new GarageSpot("cinder-row", "Cinder Row Garage", 279.0, 243.2, Math.PI, 1),
        };

        /// <summary>The kerb in front of each door is kept free of parked cars (JS x, z, radius), so a car can always pull in.</summary>
        public static IEnumerable<Vector3> ParkingReserved()
        {
            foreach (var g in Spots)
            {
                double fx = Math.Sin(g.Yaw), fz = Math.Cos(g.Yaw);
                yield return new Vector3((float)(g.X - fx * 5.2), (float)(g.Z - fz * 5.2), 6.5f);
            }
        }

        public static GarageSpot? SpotOf(string id)
        {
            foreach (var g in Spots) if (g.Id == id) return g;
            return null;
        }

        /// <summary>The car counts as stopped inside under this speed (m/s) for this long (s); its middle must be this far in (m).</summary>
        public const float StopSpeed = 1.2f, StopSeconds = 0.5f, InsideFrom = 2.0f;
        public const float FadeOut = 0.35f, FadeHold = 0.5f, FadeIn = 0.45f, DoorClose = 1.6f, DoorOpenSpeed = 0.8f;
        /// <summary>The door rolls up when the player is this near its front (m) and comes down past <see cref="CloseFrom"/>.</summary>
        public const float OpenNear = 9f, CloseFrom = 13f;
        /// <summary>A door just shut on a stored car opens again only when he steps this near it (m), or once he has been away.</summary>
        public const float DoorStep = 2.5f;
        /// <summary>He stands this far in front of the door after a car is stored (m).</summary>
        public const float StandOff = 4.6f;
        /// <summary>The impound counter: within this of the police station's door spot (m, flat).</summary>
        public const float CounterReach = 2.4f;
        public const float TickSeconds = 0.5f;
        /// <summary>A save's "made" for the autosave after a car is stored.</summary>
        public const string ByGarage = "garage";
        public const string ImpoundWords = "Impound · fetch car $150";
        public const string ImpoundTitle = "IMPOUND";
        /// <summary>The impound dialog's rows: delivered into a garage bay, or waiting on the station's lot.</summary>
        public const string DeliverId = "deliver", LotId = "lot";
        public const string NoBayRefusal = "No free garage bay", NoLotRefusal = "The lot is closed", LotTakenRefusal = "A car stands on the lot";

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
        /// <summary>A police car he stole (the session marks them; a car with a light bar counts too).</summary>
        public Func<PlayerCar, bool> Police;
        /// <summary>A car the garages do not take (a mission's car).</summary>
        public Func<PlayerCar, bool> NotACar;
        public Func<bool> Interrupted, OtherPrompt, Paused, Held;
        public Action<bool> Hold;
        /// <summary>Out of the car and standing at an engine point facing a yaw (degrees): the session's car entry and camera.</summary>
        public Action<Vector3, float> PutPlayer;
        /// <summary>A car of his made (registered with the car entry already) or put away: the session's lists.</summary>
        public Action<PlayerCar> Added, Removed;
        /// <summary>The line at the top of the HUD (text, bad).</summary>
        public Action<string, bool> Notice;
        /// <summary>The autosave after a store (the note, the line to show); false when refused (a mission running).</summary>
        public Func<string, string, bool> Autosave;
        /// <summary>Whether a JS point is in a traffic lane (a car left there is towed).</summary>
        public Func<double, double, bool> InLane;
        /// <summary>The impound counter's spot (JS x, z): the police station's door.</summary>
        /// <summary>Lane world-signs: the session's lettering (null: the name boards stay blank).</summary>
        public WorldSigns Signs;
        public Func<Vector2> Counter;
        /// <summary>The station's own lot (JS place: where a fetched car waits, facing the street); null: delivered into a garage only.</summary>
        public Func<SavedPlace?> StationLot;
        /// <summary>JS frame to engine and back (the floating origin); null: engine = (-x, y, z).</summary>
        public Func<double, double, double, Vector3> Engine;
        public Func<Vector3, Vector2> Js;
        /// <summary>A new building made: the session makes it a root of the city's scene (the floating origin moves those).</summary>
        public Action<GameObject> Rooted;
        /// <summary>The key pressed this frame (null: the use binding).</summary>
        public Func<bool> Pressed;

        // ---- state ---------------------------------------------------------------------------------------------------------------------

        public OwnedCars Owned { get; } = new OwnedCars(SpecsOf(Spots));
        public bool Working { get; private set; }
        public float Fade { get; private set; }
        /// <summary>The impound counter's dialog (lane car-dealer: deliver to a garage, or pick it up on the station's lot).</summary>
        public ShopScreen Screen { get; private set; }
        /// <summary>The store's fade and the door coming down, or the impound dialog up (or shut this frame): the pause menu and the
        /// other prompts leave the keys alone.</summary>
        public bool Busy => Working || Screen != null && (Screen.Open || Screen.ClosedFrame == Time.frameCount);
        public int Adopted { get; private set; }
        public int Sold { get; private set; }
        /// <summary>Where the last fetched car went: a garage's id, or <see cref="LotId"/>.</summary>
        public string LastFetchTo { get; private set; } = "";
        public int Stores { get; private set; }
        public int Refusals { get; private set; }
        public int Spawned { get; private set; }
        public int Despawned { get; private set; }
        public int Tows { get; private set; }
        public int Fetches { get; private set; }
        public string LastRefusal { get; private set; } = "";
        public OwnedCar LastStored { get; private set; }
        /// <summary>The garage the store is about while it runs (and after: the last one).</summary>
        public string LastGarage { get; private set; }

        readonly Dictionary<string, GarageBuilding> buildings = new Dictionary<string, GarageBuilding>();
        readonly HashSet<string> grounded = new HashSet<string>();
        readonly Dictionary<string, PlayerCar> live = new Dictionary<string, PlayerCar>();
        readonly HashSet<string> leftWanted = new HashSet<string>();
        readonly HashSet<GarageBuilding> shutTillAway = new HashSet<GarageBuilding>();
        PlayerCar armed, still, driven;
        float stillFor, tickIn;
        bool latched;

        static IEnumerable<GarageSpec> SpecsOf(IEnumerable<GarageSpot> spots)
        {
            foreach (var g in spots) yield return new GarageSpec(g.Id, g.Name, g.Bays);
        }

        public static GarageHost Create(Transform parent)
        {
            var go = new GameObject("Garages");
            if (parent != null) go.transform.SetParent(parent, false);
            var host = go.AddComponent<GarageHost>();
            host.Screen = ShopScreen.Create(go.transform);
            host.Screen.Hold = on => host.Hold?.Invoke(on);
            host.Screen.Held = () => host.Held == null || host.Held();
            host.Screen.Paused = () => host.Paused != null && host.Paused();
            host.Screen.Acted += host.OnImpoundActed;
            return host;
        }

        // ---- where ---------------------------------------------------------------------------------------------------------------------

        Vector3 Here(double x, double y, double z) => Engine != null ? Engine(x, y, z) : new Vector3((float)-x, (float)y, (float)z);
        Vector2 JsOf(Vector3 engine) => Js != null ? Js(engine) : new Vector2(-engine.x, engine.z);
        static Quaternion UnityYaw(double jsYaw) => Quaternion.Euler(0f, (float)(-jsYaw * 180.0 / Math.PI), 0f);

        public GarageBuilding Building(string id) => id != null && buildings.TryGetValue(id, out var b) ? b : null;

        /// <summary>The garages built on the street (the roll-up doors shut), each a root the floating origin moves.</summary>
        public void Build()
        {
            if (buildings.Count > 0) return;
            foreach (var g in Spots)
            {
                var b = GarageBuilding.Create("Garage " + g.Name, g.Bays, Here(g.X, 0.16, g.Z), UnityYaw(g.Yaw));
                b.SetOpen(0f);
                Rooted?.Invoke(b.gameObject);
                buildings[g.Id] = b;
                // lane world-signs: the garage's name over the door, dark on the orange
                Signs?.Letter(b.NameBoard, Vector3.back, g.Name, darkInk: true, id: "garage:" + g.Id);
            }
        }

        /// <summary>Sits each garage on the street once its tile is in (the export's slab height until then).</summary>
        void Ground()
        {
            if (grounded.Count >= buildings.Count || Player == null) return;
            Vector3 me = Player();
            foreach (var kv in buildings)
            {
                if (grounded.Contains(kv.Key) || kv.Value == null) continue;
                var t = kv.Value.transform;
                if ((t.position - me).sqrMagnitude > 120f * 120f) continue;
                Vector3 probe = t.TransformPoint(new Vector3(0f, 0f, -0.8f));
                if (!Physics.Raycast(probe + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 8f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore)) continue;
                if (hit.collider.transform.IsChildOf(t)) continue;
                t.position = new Vector3(t.position.x, hit.point.y, t.position.z);
                grounded.Add(kv.Key);
            }
        }

        /// <summary>The middle of bay <paramref name="bay"/> (1-based) of a garage, on its floor (engine).</summary>
        public Vector3 BayPoint(string garage, int bay)
        {
            var b = Building(garage);
            if (b == null) return Vector3.zero;
            float inner = b.Bays * GarageBuilding.BayWidth;
            return b.transform.TransformPoint(new Vector3(-inner / 2f + (Mathf.Clamp(bay, 1, b.Bays) - 0.5f) * GarageBuilding.BayWidth + GarageBuilding.DriverRoom, 0.05f, GarageBuilding.Depth * 0.5f + 0.15f));
        }

        /// <summary>The garage <paramref name="car"/>'s middle is inside (its doorway passed by <see cref="InsideFrom"/>), else null.</summary>
        public string Inside(PlayerCar car)
        {
            if (car == null || car.Model == null) return null;
            Vector3 p = car.Rig != null && car.Rig.Body != null ? car.Rig.Body.worldCenterOfMass : car.Model.position;
            foreach (var kv in buildings)
            {
                if (kv.Value == null) continue;
                Vector3 local = kv.Value.transform.InverseTransformPoint(p);
                float half = kv.Value.Bays * GarageBuilding.BayWidth / 2f;
                if (Mathf.Abs(local.x) <= half && local.z >= InsideFrom && local.z <= GarageBuilding.Depth && local.y > -1.5f && local.y < GarageBuilding.Height) return kv.Key;
            }
            return null;
        }

        /// <summary>A save's place of an engine point and a forward.</summary>
        public SavedPlace PlaceOf(Vector3 engine, Vector3 forward)
        {
            Vector2 js = JsOf(engine);
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            forward.Normalize();
            return new SavedPlace(js.x, engine.y, js.y, Math.Atan2(-forward.x, forward.z));
        }

        SavedPlace BayPlace(string garage, int bay)
        {
            var b = Building(garage);
            return PlaceOf(BayPoint(garage, bay), b != null ? b.transform.forward : Vector3.forward);
        }

        Vector3 PlayerNow => Player != null ? Player() : Vector3.zero;

        /// <summary>Flat distance (m) from the player to a saved place.</summary>
        double Away(SavedPlace p)
        {
            Vector2 me = JsOf(PlayerNow);
            double dx = me.x - p.X, dz = me.y - p.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        // ---- whose cars ----------------------------------------------------------------------------------------------------------------

        /// <summary>Whether <paramref name="car"/> is one of his (a body of an owned car).</summary>
        public bool Owns(PlayerCar car) => car != null && IdOf(car) != null;

        public string IdOf(PlayerCar car)
        {
            if (car == null) return null;
            foreach (var kv in live) if (kv.Value == car) return kv.Key;
            return null;
        }

        /// <summary>The body of owned car <paramref name="id"/> in the world now (null: put away or none).</summary>
        public PlayerCar Live(string id) => id != null && live.TryGetValue(id, out var c) && c != null && c.Model != null ? c : null;

        public bool IsPolice(PlayerCar car) => car != null && (Police != null && Police(car) || car.Model != null && car.Model.Find("LightBar") != null);

        // ---- time ----------------------------------------------------------------------------------------------------------------------

        void Update()
        {
            Ground();
            if (!Working)
            {
                Doors(Time.deltaTime);
                if (Screen != null && Screen.Open) WatchCounter();
                else if (Paused == null || !Paused())
                {
                    if (Interrupted != null && Interrupted()) { still = null; stillFor = 0f; }
                    else { Watch(Time.deltaTime); Impound(); }
                }
            }
            Track();
            tickIn -= Time.deltaTime;
            if (tickIn <= 0f)
            {
                tickIn = TickSeconds;
                Tick();
            }
        }

        /// <summary>The doors roll up as he comes near (on foot or driving) and come down once he is away and the doorway is clear.</summary>
        void Doors(float dt)
        {
            Vector3 me = PlayerNow;
            foreach (var b in buildings.Values)
            {
                if (b == null) continue;
                Vector3 local = b.transform.InverseTransformPoint(me);
                float half = b.Width / 2f + 3f;
                bool near = Mathf.Abs(local.x) <= half && local.z > -OpenNear && local.z < GarageBuilding.Depth;
                bool far = Mathf.Abs(local.x) > half + 4f || local.z < -CloseFrom || local.z > GarageBuilding.Depth + 4f;
                // just shut on a stored car: it stays down until he walks off, or right up to it
                if (shutTillAway.Contains(b))
                {
                    if (far) shutTillAway.Remove(b);
                    else if (local.z < -DoorStep || Mathf.Abs(local.x) > b.Width / 2f) near = false;
                    else shutTillAway.Remove(b);
                }
                if (near && b.Open < 1f) b.SetOpen(b.Open + DoorOpenSpeed * dt);
                else if (far && b.Open > 0f && !b.DoorwayBlocked()) b.SetOpen(b.Open - DoorOpenSpeed * dt);
            }
        }

        /// <summary>The car he drives: stopped inside a garage, it is stored (once a visit; it must have come in from outside).</summary>
        void Watch(float dt)
        {
            var car = Car?.Invoke();
            if (car == null) { armed = null; still = null; stillFor = 0f; latched = false; return; }
            string garage = Inside(car);
            if (garage == null) { armed = car; latched = false; still = null; stillFor = 0f; return; }
            if (armed != car || latched) return;
            float speed = car.Rig != null && car.Rig.Body != null ? car.Rig.Body.linearVelocity.magnitude : 0f;
            if (still != car) { still = car; stillFor = 0f; }
            stillFor = speed < StopSpeed ? stillFor + dt : 0f;
            if (stillFor < StopSeconds) return;
            latched = true;
            TryStore(car, garage);
        }

        /// <summary>Stores <paramref name="car"/> in <paramref name="garage"/>, or says why not; true when the store began.</summary>
        public bool TryStore(PlayerCar car, string garage)
        {
            if (car == null || Working) return false;
            string id = IdOf(car);
            var facts = new StoreFacts
            {
                Police = IsPolice(car),
                Wrecked = car.Wrecked || car.Charred || car.Burn != null && car.Burn.Burning,
                Wanted = Wanted != null && Wanted(),
                NotACar = car.Data == null || NotACar != null && NotACar(car),
            };
            string why = Owned.StoreRefusal(garage, id, facts);
            int bay = why == null ? BayFor(garage, id) : 0;
            if (why == null && bay == 0) why = OwnedCars.FullRefusal;
            if (why == null && BayTaken(garage, bay, car)) why = "Another car is in the way";
            if (why != null)
            {
                Refusals++;
                LastRefusal = why;
                Notice?.Invoke(why, true);
                Debug.Log($"[garages] {garage}: refused {car.Data?.Id} ({id ?? "not his"}): {why}");
                return false;
            }
            StartCoroutine(Store(car, garage, id));
            return true;
        }

        int BayFor(string garage, string id)
        {
            var mine = Owned.Find(id);
            return mine != null && mine.InGarage && mine.Garage == garage ? mine.Bay : Owned.FreeBay(garage);
        }

        readonly Collider[] touching = new Collider[16];

        /// <summary>Another car's body stands in the bay (one not stored, driven in and left there).</summary>
        bool BayTaken(string garage, int bay, PlayerCar mine)
        {
            var b = Building(garage);
            if (b == null) return false;
            Vector3 at = BayPoint(garage, bay) + Vector3.up * 0.9f;
            int n = Physics.OverlapBoxNonAlloc(at, new Vector3(GarageBuilding.BayWidth * 0.4f, 0.6f, GarageBuilding.Depth * 0.4f), touching, b.transform.rotation, PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (mine == null || !touching[i].transform.IsChildOf(mine.transform)) return true;
            return false;
        }

        /// <summary>One of his cars is remembered on the street within <paramref name="r"/> m of JS (x, z) and is not out now (put
        /// away far off; it comes back there as he comes near). The dealer keeps a stand empty for it.</summary>
        public bool ParkedAt(double x, double z, double r)
        {
            foreach (var c in Owned.Cars)
            {
                if (!c.OnStreet || Live(c.Id) != null) continue;
                double dx = c.Place.X - x, dz = c.Place.Z - z;
                if (dx * dx + dz * dz <= r * r) return true;
            }
            return false;
        }

        /// <summary>A car stands on the station lot (a body there now, or one of his remembered there).</summary>
        bool LotTaken(SavedPlace lot)
        {
            if (ParkedAt(lot.X, lot.Z, 3.0)) return true;
            Vector3 at = Here(lot.X, lot.Y, lot.Z) + Vector3.up * 0.9f;
            return Physics.OverlapBoxNonAlloc(at, new Vector3(1.3f, 0.6f, 2.4f), touching, UnityYaw(lot.Yaw), PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore) > 0;
        }

        string LotRefusal()
        {
            var lot = StationLot?.Invoke();
            return !lot.HasValue ? NoLotRefusal : LotTaken(lot.Value) ? LotTakenRefusal : null;
        }

        /// <summary>Behind the fade: he gets out and stands at the door, the car goes into its bay and is his; the door comes down.</summary>
        IEnumerator Store(PlayerCar car, string garage, string id)
        {
            Working = true;
            LastGarage = garage;
            Hold?.Invoke(true);
            for (float t = 0f; t < FadeOut; t += Time.deltaTime) { Fade = Mathf.Clamp01(t / FadeOut); KeepHeld(); yield return null; }
            Fade = 1f;
            var b = Building(garage);
            var spot = SpotOf(garage).Value;
            int bay = BayFor(garage, id);
            OwnedCar owned = null;
            if (car != null && car.Model != null && b != null && bay > 0)
            {
                var damage = CarDamageRecord.Capture(car);
                Vector3 inBay = BayPoint(garage, bay);
                b.SetOpen(1f);
                Vector3 outside = b.transform.TransformPoint(new Vector3(0f, 0f, -StandOff));
                PutPlayer?.Invoke(Down(outside, b.transform), b.transform.eulerAngles.y);
                Wake(car);
                car.Place(inBay + Vector3.up * 0.1f, b.transform.rotation);
                CarVehicleLeg.Park(car);
                car.Lights = false;
                owned = Owned.Store(garage, id, car.Data.Id, car.Paint, damage, PlaceOf(inBay, b.transform.forward));
                if (owned != null)
                {
                    live[owned.Id] = car;
                    leftWanted.Remove(owned.Id);
                    Added?.Invoke(car);
                    LastStored = owned;
                    Stores++;
                    Debug.Log(FormattableString.Invariant($"[garages] stored {owned.Id} ({owned.Model}, {owned.Paint}, {owned.Damage.Count} damage marks) in {garage} bay {owned.Bay}: {Owned.Cars.Count} owned"));
                }
            }
            armed = null;
            for (float t = 0f; t < FadeHold; t += Time.deltaTime) { KeepHeld(); yield return null; }
            for (float t = 0f; t < FadeIn; t += Time.deltaTime) { Fade = 1f - Mathf.Clamp01(t / FadeIn); KeepHeld(); yield return null; }
            Fade = 0f;
            // the door comes down in front of him (the doorway is clear: the car is in its bay)
            if (b != null)
                for (float t = 0f; t < DoorClose; t += Time.deltaTime) { b.SetOpen(1f - Mathf.Clamp01(t / DoorClose)); KeepHeld(); yield return null; }
            if (b != null) { b.SetOpen(0f); shutTillAway.Add(b); }
            Working = false;
            if (Interrupted == null || !Interrupted()) Hold?.Invoke(false);
            if (owned != null)
            {
                string said = "Car stored · " + spot.Name;
                if (Autosave == null || !Autosave("Car stored: " + spot.Name, said)) Notice?.Invoke(said, false);
            }
        }

        void KeepHeld()
        {
            if (Held != null && !Held() && (Paused == null || !Paused())) Hold?.Invoke(true);
        }

        /// <summary>The ground under an engine point (from 1.5 m over it), not a part of the garage.</summary>
        static Vector3 Down(Vector3 at, Transform except)
        {
            int n = Physics.RaycastNonAlloc(at + Vector3.up * 1.5f, Vector3.down, hits, 4f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            Vector3 found = at;
            for (int i = 0; i < n; i++)
            {
                if (except != null && hits[i].collider.transform.IsChildOf(except)) continue;
                if (hits[i].distance < best) { best = hits[i].distance; found = hits[i].point; }
            }
            return found;
        }

        static readonly RaycastHit[] hits = new RaycastHit[8];

        static bool Grounded(Vector3 at) =>
            Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, 4f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);

        static void Wake(PlayerCar car)
        {
            if (car != null && !car.enabled && car.Rig != null && car.Rig.Body != null) { car.Rig.Body.isKinematic = false; car.enabled = true; }
        }

        // ---- the cars in the world ---------------------------------------------------------------------------------------------------

        /// <summary>Each frame: who he drives (a car he gets out of while wanted is towed once out of range).</summary>
        void Track()
        {
            var now = Car?.Invoke();
            if (now == driven) return;
            if (driven != null && now == null)
            {
                string left = IdOf(driven);
                if (left != null)
                {
                    if (Wanted != null && Wanted()) leftWanted.Add(left); else leftWanted.Remove(left);
                }
            }
            driven = now;
        }

        /// <summary>Twice a second: the owned cars' places kept, the wrecked ones gone, those far away put away (towed when left in a
        /// lane or in a chase), those near again brought back.</summary>
        public void Tick()
        {
            var seated = Car?.Invoke();
            foreach (var c in new List<OwnedCar>(Owned.Cars))
            {
                bool had = live.TryGetValue(c.Id, out var body);
                if (had && (body == null || body.Model == null))
                {
                    // gone without us: a blast's wreck cleared, or a tow truck took it
                    live.Remove(c.Id);
                    if (c.OnStreet) Tow(c, "it was taken off the street");
                    continue;
                }
                if (had && (body.Wrecked || body.Charred))
                {
                    live.Remove(c.Id);
                    Owned.Destroyed(c.Id);
                    Debug.Log($"[garages] {c.Id} ({c.Model}) destroyed");
                    continue;
                }
                if (had)
                {
                    bool driving = body == seated;
                    string inside = Inside(body);
                    var place = PlaceOf(body.Model.position, body.Model.forward);
                    if (c.InGarage && inside != c.Garage) Owned.Leave(c.Id, place, CarDamageRecord.Capture(body));
                    else if (c.OnStreet) { c.Place = place; c.SetDamage(CarDamageRecord.Capture(body)); }
                    if (OwnedCars.ShouldDespawn(c, Away(c.Place), true, driving))
                    {
                        if (c.OnStreet && OwnedCars.TowOnDespawn(InLane != null && InLane(c.Place.X, c.Place.Z), leftWanted.Contains(c.Id))) Tow(c, leftWanted.Contains(c.Id) ? "left in a chase" : "left in a traffic lane");
                        PutAway(c.Id, body);
                    }
                }
                else if (OwnedCars.ShouldSpawn(c, Away(c.Place), false)) Bring(c);
            }
        }

        void Tow(OwnedCar c, string why)
        {
            var at = Counter != null ? Counter() : Vector2.zero;
            if (!Owned.Towed(c.Id, new SavedPlace(at.x, 0.16, at.y, 0))) return;
            Tows++;
            leftWanted.Remove(c.Id);
            Debug.Log($"[garages] {c.Id} ({c.Model}) towed to the impound: {why}");
        }

        void PutAway(string id, PlayerCar body)
        {
            live.Remove(id);
            if (body == null) return;
            CarEntry.Unregister(body);
            Removed?.Invoke(body);
            Destroy(body.gameObject);
            Despawned++;
        }

        /// <summary>Brings owned car <paramref name="c"/> back where it stands (its bay, or the street), once the ground there is in.</summary>
        bool Bring(OwnedCar c)
        {
            Vector3 at;
            Quaternion rotation;
            if (c.InGarage)
            {
                var b = Building(c.Garage);
                if (b == null) return false;
                at = BayPoint(c.Garage, c.Bay);
                rotation = b.transform.rotation;
                if (BayTaken(c.Garage, c.Bay, null)) return false;
            }
            else
            {
                at = Here(c.Place.X, c.Place.Y, c.Place.Z);
                rotation = UnityYaw(c.Place.Yaw);
            }
            if (!Grounded(at)) return false;
            at = Down(at, c.InGarage ? Building(c.Garage)?.transform : null);
            PlayerCar car;
            try { car = PlayerCar.Spawn(c.Model, at + Vector3.up * 0.1f, rotation, null, string.IsNullOrEmpty(c.Paint) ? PlayerCar.DefaultPaint : c.Paint); }
            catch (Exception e)
            {
                Debug.LogWarning($"[garages] {c.Id}: the {c.Model} cannot be made ({e.Message}); it is forgotten");
                Owned.Destroyed(c.Id);
                return false;
            }
            CarVehicleLeg.Park(car);
            CarEntry.Register(car);
            CarDamageRecord.Apply(car, c.Damage);
            live[c.Id] = car;
            Added?.Invoke(car);
            Spawned++;
            Debug.Log(FormattableString.Invariant($"[garages] {c.Id} ({c.Model}, {c.Paint}) back {(c.InGarage ? c.Garage + " bay " + c.Bay : "in the street")} at JS ({c.Place.X:0.0}, {c.Place.Z:0.0})"));
            return true;
        }

        // ---- saves ---------------------------------------------------------------------------------------------------------------------

        /// <summary>The owned cars as a save keeps them (their places and damage taken now).</summary>
        public List<SavedCar> Saved()
        {
            Tick();
            return Owned.ToSaved();
        }

        /// <summary>A save loaded: its owned cars replace his (their bodies here put away) and those near the player come back now.</summary>
        public void Restore(IEnumerable<SavedCar> saved)
        {
            foreach (var kv in new List<KeyValuePair<string, PlayerCar>>(live)) PutAway(kv.Key, kv.Value);
            live.Clear();
            leftWanted.Clear();
            shutTillAway.Clear();
            Owned.FromSaved(saved);
            foreach (var c in Owned.Cars) if (c.InGarage) c.Place = BayPlace(c.Garage, c.Bay);
            foreach (var b in buildings.Values) if (b != null) b.SetOpen(0f);
            armed = still = driven = null;
            latched = false;
            Debug.Log($"[garages] restored {Owned.Cars.Count} owned car(s)");
        }

        /// <summary>Brings the owned cars near the player back at once (a load, after he stands at the saved place).</summary>
        public void Settle()
        {
            Physics.SyncTransforms();
            Tick();
        }

        // ---- the impound counter -----------------------------------------------------------------------------------------------------

        bool AtCounter()
        {
            if (Counter == null || Player == null) return false;
            Vector2 me = JsOf(Player()), at = Counter();
            return (me - at).magnitude <= CounterReach;
        }

        OwnedCar FirstImpounded()
        {
            foreach (var c in Owned.Impounded()) return c;
            return null;
        }

        /// <summary>The HUD's E line at the station's door while a car of his is impounded.</summary>
        public string PromptNow
        {
            get
            {
                if (Busy || OnFoot != null && !OnFoot() || FirstImpounded() == null || !AtCounter()) return "";
                if (Screen != null && Screen.ClosedFrame >= Time.frameCount - 1) return "";
                return KeyBindings.Prompt(Act.Use, ImpoundWords);
            }
        }

        bool KeyPressed() => Pressed != null ? Pressed() : KeyBindings.Pressed(Act.Use, Ctx.Foot);

        void Impound()
        {
            if (OnFoot != null && !OnFoot() || OtherPrompt != null && OtherPrompt()) return;
            if (Screen != null && Screen.ClosedFrame >= Time.frameCount - 1) return; // the B that shut it
            if (FirstImpounded() == null || !AtCounter() || !KeyPressed()) return;
            if (!OpenImpound()) Fetch();
        }

        /// <summary>Opens the counter's dialog about the first impounded car: delivered into a garage bay, or left on the station's lot
        /// (lane car-dealer); false when there is nothing to fetch or no dialog.</summary>
        public bool OpenImpound()
        {
            if (Screen == null || Working || Screen.Open || FirstImpounded() == null) return false;
            Screen.Rows = ImpoundRows;
            Screen.Cash = () => Wallet != null ? Wallet.Cash : 0;
            Screen.Note = () => { var c = FirstImpounded(); return c != null ? "Your " + ModelName(c.Model) + " · towed" : "Nothing of yours here"; };
            Screen.Accept = "Pay";
            Screen.Show(new ShopDialog(ImpoundTitle, ImpoundRows(), () => Wallet != null ? Wallet.Cash : int.MaxValue, ImpoundPurchase));
            Debug.Log($"[garages] impound counter: open, {FirstImpounded()?.Id}, cash {Wallet?.Cash}");
            return true;
        }

        static string ModelName(string model)
        {
            try { var d = CarCatalog.Load(model); if (d != null && !string.IsNullOrEmpty(d.Name)) return d.Name; }
            catch (Exception) { }
            return model ?? "car";
        }

        /// <summary>The free garage bay nearest the station (its garage), null when every bay is full.</summary>
        string NearestFreeGarage()
        {
            Vector2 at = Counter != null ? Counter() : Vector2.zero;
            double best = double.PositiveInfinity;
            string garage = null;
            foreach (var g in Spots)
            {
                if (Owned.FreeBay(g.Id) == 0) continue;
                double d = (g.X - at.x) * (g.X - at.x) + (g.Z - at.y) * (g.Z - at.y);
                if (d < best) { best = d; garage = g.Id; }
            }
            return garage;
        }

        public IEnumerable<ShopItem> ImpoundRows()
        {
            string garage = NearestFreeGarage();
            yield return new ShopItem(DeliverId, garage != null ? "Deliver to " + SpotOf(garage).Value.Name : "Deliver to a garage", OwnedCars.ImpoundFee,
                "Parked in a free bay", garage == null ? NoBayRefusal : null);
            yield return new ShopItem(LotId, "Pick it up here", OwnedCars.ImpoundFee, "Waits on the station lot", LotRefusal());
        }

        string ImpoundPurchase(ShopItem item)
        {
            if (item.Id != DeliverId && item.Id != LotId) return "Not offered";
            string why = FetchTo(item.Id == LotId);
            return why;
        }

        void OnImpoundActed(ShopResult result)
        {
            if (result == ShopResult.Refused) { Refusals++; LastRefusal = Screen.Dialog?.Message ?? ""; }
            if (result == ShopResult.Bought) Screen.Hide();
        }

        /// <summary>While the counter's dialog is up: shut it when he is taken or walks off.</summary>
        void WatchCounter()
        {
            if (Interrupted != null && Interrupted()) { Screen.Hide(release: false); return; }
            if (Counter == null || Player == null) return;
            Vector2 me = JsOf(Player()), at = Counter();
            if ((me - at).magnitude > CounterReach + 1.5f || FirstImpounded() == null) Screen.Hide();
        }

        /// <summary>Pays the fee and has the first impounded car delivered into the free garage bay nearest the station; false (and why
        /// on the HUD) when he cannot pay or every bay is full.</summary>
        public bool Fetch() => FetchTo(false) == null;

        /// <summary>Pays the fee and has the first impounded car delivered into the free garage bay nearest the station, or (when
        /// <paramref name="lot"/>) left waiting on the station's lot; null when done, else why not (on the HUD too).</summary>
        public string FetchTo(bool lot)
        {
            var c = FirstImpounded();
            string why = OwnedCars.FetchRefusal(c, Wallet != null ? Wallet.Cash : int.MaxValue);
            string garage = null;
            SavedPlace? waiting = null;
            if (why == null)
            {
                if (lot)
                {
                    why = LotRefusal();
                    if (why == null) waiting = StationLot?.Invoke();
                }
                else
                {
                    garage = NearestFreeGarage();
                    if (garage == null) why = NoBayRefusal;
                }
            }
            if (why == null && Wallet != null && Wallet.Spend(OwnedCars.ImpoundFee) == 0) why = "$" + OwnedCars.ImpoundFee + " to get it back";
            if (why != null)
            {
                Refusals++;
                LastRefusal = why;
                Notice?.Invoke(why, true);
                return why;
            }
            Fetches++;
            if (lot)
            {
                Owned.Fetched(c.Id, waiting.Value);
                leftWanted.Remove(c.Id);
                LastFetchTo = LotId;
                Notice?.Invoke("Car waiting · station lot", false);
                Debug.Log(FormattableString.Invariant($"[garages] {c.Id} ({c.Model}) fetched from the impound for ${OwnedCars.ImpoundFee}: on the station lot at JS ({waiting.Value.X:0.0}, {waiting.Value.Z:0.0})"));
                Tick(); // it stands there now (he is at the counter, well within range)
                return null;
            }
            int bay = Owned.FreeBay(garage);
            var place = BayPlace(garage, bay);
            Owned.Fetched(c.Id, place);
            Owned.Store(garage, c.Id, c.Model, c.Paint, new Dictionary<string, double>(c.Damage), place);
            LastFetchTo = garage;
            Notice?.Invoke("Car delivered · " + SpotOf(garage).Value.Name, false);
            Debug.Log($"[garages] {c.Id} ({c.Model}) fetched from the impound for ${OwnedCars.ImpoundFee}: in {garage} bay {bay}");
            return null;
        }

        // ---- the used-car lot (lane car-dealer) ------------------------------------------------------------------------------------------

        /// <summary>A car bought at the lot: his where it stands (registered with the car entry, on his list, saved like the others).</summary>
        public OwnedCar Adopt(PlayerCar car)
        {
            if (car == null || car.Model == null || car.Data == null) return null;
            string had = IdOf(car);
            if (had != null) return Owned.Find(had);
            var owned = Owned.Add(car.Data.Id, car.Paint, CarDamageRecord.Capture(car), PlaceOf(car.Model.position, car.Model.forward));
            CarEntry.Register(car);
            live[owned.Id] = car;
            leftWanted.Remove(owned.Id);
            Added?.Invoke(car);
            Adopted++;
            Debug.Log(FormattableString.Invariant($"[garages] {owned.Id} ({owned.Model}, {owned.Paint}) bought: on the street at JS ({owned.Place.X:0.0}, {owned.Place.Z:0.0}), {Owned.Cars.Count} owned"));
            return owned;
        }

        /// <summary>One of his cars sold at the lot: off his list and out of the world; false when it is not his.</summary>
        public bool Sell(PlayerCar car)
        {
            string id = IdOf(car);
            if (id == null) return false;
            Owned.Sold(id);
            live.Remove(id);
            leftWanted.Remove(id);
            if (car != null)
            {
                CarEntry.Unregister(car);
                Removed?.Invoke(car);
                Destroy(car.gameObject);
            }
            if (driven == car) driven = null;
            if (armed == car) armed = null;
            if (still == car) still = null;
            Sold++;
            Debug.Log($"[garages] {id} sold: {Owned.Cars.Count} owned");
            return true;
        }

        // ---- the HUD -------------------------------------------------------------------------------------------------------------------

        /// <summary>The garages (the nearest shown from afar, the others in the minimap's circle) and his cars: on the street wherever
        /// they are, impounded ones blinking at the station.</summary>
        public void Fill(HudModel m)
        {
            Vector2 me = JsOf(PlayerNow);
            string nearest = null;
            double best = double.PositiveInfinity;
            foreach (var g in Spots)
            {
                double d = (g.X - me.x) * (g.X - me.x) + (g.Z - me.y) * (g.Z - me.y);
                if (d < best) { best = d; nearest = g.Id; }
            }
            foreach (var g in Spots) m.Blips.Add(new MapBlip { X = g.X, Z = g.Z, Kind = BlipKind.Garage, Local = g.Id != nearest });
            var seated = Car?.Invoke();
            foreach (var c in Owned.Cars)
            {
                if (c.InGarage) continue;
                var body = Live(c.Id);
                if (body != null && body == seated) continue;
                if (c.Impounded)
                {
                    m.Blips.Add(new MapBlip { X = c.Place.X, Z = c.Place.Z, Kind = BlipKind.OwnedCar, Pulse = Mathf.PingPong(Time.unscaledTime, 1f) });
                    continue;
                }
                double x = c.Place.X, z = c.Place.Z;
                if (body != null) { Vector2 p = JsOf(body.transform.position); x = p.x; z = p.y; }
                m.Blips.Add(new MapBlip { X = x, Z = z, Kind = BlipKind.OwnedCar });
            }
        }

        void OnDisable()
        {
            if (Working) { Working = false; Fade = 0f; if (Interrupted == null || !Interrupted()) Hold?.Invoke(false); }
        }

        void OnDestroy()
        {
            foreach (var b in buildings.Values) if (b != null) Destroy(b.gameObject);
            buildings.Clear();
        }
    }
}
