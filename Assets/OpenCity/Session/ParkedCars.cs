// ParkedCars: the cars parked along the kerbs, on the drives and in the lots round the player (lane parked-cars, BACKLOG 30 and 18).
//  - Where: Resources/OpenCityParking/parking-slots.json (tools/parking-slots.mjs, from the city export): kerb slots every 5.9 m clear
//    of junctions, crossings, bus stops, hydrants and drives; one car a house drive; perpendicular stalls on the shops' lots.
//  - Who: GameSystems.Parking.ParkedStream with ParkingFill: a slot's car (model, paint, locked, alarmed) is fixed per seed, the
//    share of full slots follows the district (downtown packed, suburbs half empty), the hour (offices by day, homes by night) and
//    the tier, and always leaves some free. Nothing pops in view: a slot's car is drawn once it comes in range, and only drawn
//    afresh after it has been out of range. The model (BACKLOG 24): the kit's one uniform draw over CarCatalog.ParkingBuckets,
//    mapped through the slot district's table (catalog.js parkingWeights, the truck left out as vehicles/index.js does).
//  - Cheap: a car is a static view, one renderer with the traffic's car mesh and material (the GPU Resident Drawer batches it
//    with the traffic), the lamps dark (CarCatalog.LampsOff), and a box collider only within ColliderRadius. Pooled, at most the
//    tier's MaxViews (HIGH 160 ... MINIMAL 36, which also draws the far mesh only and fewer cars).
//  - Real when near: within the tier's RealRadius of a player on foot (HIGH 11 m, at most 4; MINIMAL 8 m, 2) the view becomes a
//    real PlayerCar, held parked, engine off, registered with CarEntry: an unlocked one opens with F as any car, a locked one
//    (PlayerCar.Locked) is CarBreakIn's. Untouched, it goes back to a view when he walks away.
//  - Taken: a real car he gets into, breaks into, or that is pushed off its slot leaves the slot for good (empty until it is out
//    of range) and is an ordinary car from then on; one he gets into joins the session's cars (Taken), so the ownership and the
//    last car work as for a stolen traffic car.
//  - Pulling out (BACKLOG 82): now and then (the traffic's GameSystems hook, HIGH and MEDIUM, at most every 80 s) the nearest kerb car
//    25 to 90 m off leaves its slot and joins the traffic beside it, its indicator on, waiting a moment before it pulls out.
//  - Kept clear: Reserved circles (the session's own cars, bikes and start) and any slot a car, bike or the player stands on when it comes in range.

using System;
using System.Collections.Generic;
using GameSystems.Parking;
using OpenCity.City;
using OpenCity.Look;
using OpenCity.Tiers;
using OpenCity.Traffic;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.Rendering;
using CarCatalog = OpenCity.Traffic.CarCatalog;

namespace OpenCity.Session
{
    /// <summary>The parked cars round the player (see the note at the top of this file).</summary>
    public sealed class ParkedCars : MonoBehaviour
    {
        public const string Resource = "OpenCityParking/parking-slots";
        public const uint Seed = 20261219;
        /// <summary>How often the stream is stepped (s).</summary>
        public const float UpdateEvery = 0.2f;
        /// <summary>Views this close to the player have a collider.</summary>
        public const float ColliderRadius = 30f;
        /// <summary>A real car this far off its slot has been moved: it is taken (the browser's MOVED_LIMIT).</summary>
        public const float MovedLimit = 2.5f;
        /// <summary>The paint shade the views use (0-15): the middle, so the real car's catalogue paint matches.</summary>
        public const int ViewShade = 8;
        /// <summary>The kit's unlocked share scaled down: most parked cars are locked (about 64% in the suburbs to 73% downtown).</summary>
        public const double UnlockedScale = 0.6;
        /// <summary>A slot coming into range stays empty when a car's centre is this close (m), a bike's or the player's this close.</summary>
        public const float CarClear = 4.5f, BikeClear = 3f, PlayerClear = 3f;
        /// <summary>Half a parked car (m, the slot file's 4.8 m) and the gap left to a longer vehicle's end.</summary>
        public const float SlotHalf = 2.4f, EndGap = 0.6f;

        /// <summary>
        /// How far (m) a slot's centre keeps from the centre of a vehicle <paramref name="length"/> m long: <see cref="CarClear"/>, or its
        /// half length and a parked car's for a longer one. The 7.6 m Tolvan stood nose up on the bonnet of a Halden parked
        /// 6 m from its middle (lane night-manifest's look).
        /// </summary>
        public static float ClearOf(float length) => Mathf.Max(CarClear, length * 0.5f + SlotHalf + EndGap);
        /// <summary>
        /// How far a kerb car may reach toward the lane from its slot, the strip's centreline (m). Every kerb strip has the kerb on the
        /// right of the traffic, and is 2.1 or 2.4 m wide, so its lane edge is 1.05 m out at the least. A car wider than the browser's
        /// 1.9 m (the SUV is 2.3 over its mirrors) on the centreline, its scatter to the lane side, stood over the edge line, and a
        /// rider who kept to the right of his lane hit it (the play-session ride, lane polish-3): such a car is set over to the kerb
        /// instead, its mirror over the kerb as a real one parks.
        /// </summary>
        public const double KerbReach = 0.95;

        [Serializable]
        public sealed class Zone { public string id; public float[] poly; }

        [Serializable]
        public sealed class SlotFile
        {
            public string schema, exportSha256;
            public float[] car;
            public string[] kinds, districts;
            public int kerb, driveway, lot;
            public float[] slots;
            public Zone[] junctions, crossings;
        }

        /// <summary>The slot file in the build, or null.</summary>
        public static SlotFile Load()
        {
            var asset = Resources.Load<TextAsset>(Resource);
            if (asset == null) return null;
            var file = JsonUtility.FromJson<SlotFile>(asset.text);
            Resources.UnloadAsset(asset);
            return file != null && file.slots != null && file.slots.Length % 5 == 0 ? file : null;
        }

        /// <summary>The slots of a slot file (ids "p0", "p1"... in file order).</summary>
        public static List<Slot> SlotsOf(SlotFile file)
        {
            var list = new List<Slot>(file.slots.Length / 5);
            for (int i = 0, n = 0; i < file.slots.Length; i += 5, n++)
            {
                int kind = (int)file.slots[i + 3], district = (int)file.slots[i + 4];
                list.Add(new Slot("p" + n, file.slots[i], file.slots[i + 1], file.slots[i + 2], (SlotKind)kind,
                    district >= 0 && district < file.districts.Length ? file.districts[district] : "downtown"));
            }
            return list;
        }

        sealed class View
        {
            public GameObject Go;
            public Transform Tf;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public BoxCollider Box;
            public int Slot = -1, Model = -1, Lod = -1;
            public double X, Z, Yaw;
        }

        sealed class Real
        {
            public PlayerCar Car;
            public Vector3 At;
            public bool Locked;
        }

        // ---- set by the host before Begin ----
        public FloatingOrigin Origin;
        public Transform Player;
        /// <summary>The player is on foot (only then do cars become real).</summary>
        public Func<bool> OnFoot;
        /// <summary>The hour of day (0-24) for the fill.</summary>
        public Func<double> Hour;
        /// <summary>The player's car entry: a real car it holds (walking in, seated) is taken.</summary>
        public CarEntry Entry;
        /// <summary>Circles (JS x, z, radius) kept free of parked cars.</summary>
        public readonly List<Vector3> Reserved = new List<Vector3>();

        /// <summary>A real parked car the player got into: it is his now.</summary>
        public event Action<PlayerCar> Taken;

        public ParkedStream Stream { get; private set; }
        public SlotFile File { get; private set; }
        public int ViewCount => views.Count;
        public int PooledViews => pool.Count;
        public int RealCount => reals.Count;
        /// <summary>The most cars drawn at once (a real car keeps its slot's hidden view, so it counts once).</summary>
        public int PeakViews { get; private set; }
        public int PeakReal { get; private set; }
        /// <summary>The most view objects ever made (shown + pooled): the pool keeps it at the tier's cap.</summary>
        public int PeakObjects { get; private set; }
        public int Promotions { get; private set; }
        public int TakenCount { get; private set; }
        public bool Ready => Stream != null;

        readonly Dictionary<int, View> views = new Dictionary<int, View>();
        readonly Stack<View> pool = new Stack<View>();
        readonly Dictionary<int, Real> reals = new Dictionary<int, Real>();
        readonly StreamChanges changes = new StreamChanges();
        readonly List<int> scratch = new List<int>();
        Transform root;
        float nextStep;
        string tier;

        /// <summary>Loads the slots and starts the stream on <paramref name="tierName"/>; false (logged) when the slot file is missing.</summary>
        public bool Begin(string tierName, SlotFile file = null)
        {
            File = file ?? Load();
            if (File == null) { Debug.LogWarning($"[parked] no {Resource}.json in the build (node tools/parking-slots.mjs)"); return false; }
            var grid = new SlotGrid(SlotsOf(File), 32);
            Stream = new ParkedStream(grid, Seed, CarCatalog.ParkingBuckets, CarCatalog.Paints) { Accept = Accept, UnlockedScale = UnlockedScale };
            root = new GameObject("Parked cars").transform;
            root.SetParent(transform, false);
            SetTier(tierName);
            if (Origin != null) Origin.Shifted += OnShifted;
            Debug.Log($"[parked] {grid.Slots.Count} slots ({File.kerb} kerb, {File.driveway} driveway, {File.lot} lot), tier {Stream.Tier.Name}");
            return true;
        }

        public void SetTier(string tierName)
        {
            tier = tierName ?? QualityTiers.Current;
            if (Stream != null) Stream.Tier = ParkingTier.For(tier);
            foreach (var v in views.Values) v.Lod = -1; // the mesh again on the next step
        }

        void OnDestroy()
        {
            if (Origin != null) Origin.Shifted -= OnShifted;
            foreach (var r in reals.Values) Drop(r.Car);
            reals.Clear();
        }

        void OnShifted(Vector3 delta)
        {
            foreach (var v in views.Values) v.Tf.position += delta;
            foreach (var r in reals.Values) r.At += delta;
        }

        /// <summary>Steps the stream now (tests; the session steps it every <see cref="UpdateEvery"/> s).</summary>
        public void Step()
        {
            if (Stream == null || Player == null) return;
            Vector2 me = Js(Player.position);
            CheckReals();
            Stream.Hour = Hour != null ? Hour() : 12;
            bool onFoot = OnFoot == null || OnFoot();
            Stream.Update(me.x, me.y, onFoot, changes);
            foreach (int s in changes.Demote) Demote(s);
            foreach (int s in changes.Hide) HideView(s);
            foreach (int s in changes.Show) ShowView(s);
            foreach (int s in changes.Promote) Promote(s);
            UpdateViews();
            PeakViews = Math.Max(PeakViews, views.Count); // a real car's slot keeps its (hidden) view
            PeakObjects = Math.Max(PeakObjects, views.Count + pool.Count);
            PeakReal = Math.Max(PeakReal, reals.Count);
        }

        void Update()
        {
            if (Stream == null || Time.time < nextStep) return;
            nextStep = Time.time + UpdateEvery;
            Step();
        }

        // ---- the slots' say -----------------------------------------------------------------------------------------------------

        bool Accept(int slot)
        {
            var s = Stream.Grid.Slots[slot];
            foreach (var r in Reserved)
                if (Sq(s.X - r.x) + Sq(s.Z - r.y) < r.z * r.z) return false;
            foreach (var car in CarEntry.Cars)
            {
                if (car == null || car.Model == null || IsOurs(car)) continue;
                Vector2 p = Js(car.Model.position);
                float clear = ClearOf(car.Data != null ? car.Data.DimensionsM.z : 0f);
                if (Sq(s.X - p.x) + Sq(s.Z - p.y) < clear * clear) return false;
            }
            foreach (var bike in PlayerBike.All)
            {
                if (bike == null) continue;
                Vector2 p = Js(bike.transform.position);
                if (Sq(s.X - p.x) + Sq(s.Z - p.y) < BikeClear * BikeClear) return false;
            }
            if (Player != null)
            {
                Vector2 p = Js(Player.position);
                if (Sq(s.X - p.x) + Sq(s.Z - p.y) < PlayerClear * PlayerClear) return false;
            }
            return true;
        }

        bool IsOurs(PlayerCar car)
        {
            foreach (var r in reals.Values) if (r.Car == car) return true;
            return false;
        }

        /// <summary>BACKLOG 82: how far from the player (m) a kerb car may pull out into the traffic.</summary>
        public const float PullOutFrom = 25f, PullOutTo = 90f;
        /// <summary>The parked cars that pulled out into the traffic.</summary>
        public int PulledOut { get; private set; }

        /// <summary>
        /// BACKLOG 82: the nearest car parked at a kerb <see cref="PullOutFrom"/> to <see cref="PullOutTo"/> m from the player drives off:
        /// it joins <paramref name="runner"/>'s traffic where it stands (<see cref="TrafficRunner.Join"/>: blinking at the kerb a moment,
        /// then pulling out), and its slot stays empty until it is out of range. False when none could.
        /// </summary>
        public bool PullOut(TrafficRunner runner)
        {
            if (Stream == null || Player == null || runner == null) return false;
            Vector3 me = Player.position;
            int pick = -1;
            float best = float.MaxValue;
            foreach (var kv in views)
            {
                if (reals.ContainsKey(kv.Key) || Stream.Grid.Slots[kv.Key].Kind != SlotKind.Kerb) continue;
                var at = kv.Value.Tf.position;
                float d = Vector2.Distance(new Vector2(at.x, at.z), new Vector2(me.x, me.z));
                if (d < PullOutFrom || d > PullOutTo || d >= best) continue;
                best = d;
                pick = kv.Key;
            }
            if (pick < 0 || !(Stream.OccupantAt(pick) is Occupant occ)) return false;
            var view = views[pick];
            if (runner.Join(view.Tf.position, view.Tf.rotation, view.Model, occ.Paint) == null) return false;
            HideView(pick);
            Stream.Take(pick);
            PulledOut++;
            return true;
        }

        // ---- the views ----------------------------------------------------------------------------------------------------------

        void ShowView(int slot)
        {
            if (views.ContainsKey(slot)) return;
            var o = Stream.OccupantAt(slot);
            if (!(o is Occupant occ)) return;
            var v = pool.Count > 0 ? pool.Pop() : NewView();
            var s = Stream.Grid.Slots[slot];
            // the scatter: a little yaw and a little sideways ((cos yaw, -sin yaw) in the JS frame is the car's left: at a kerb slot,
            // toward the lane)
            double yaw = s.Yaw + occ.YawJitter, lateral = occ.LateralJitter;
            int model = CarCatalog.ParkedModel(s.District, occ.Model);
            if (s.Kind == SlotKind.Kerb) lateral = Math.Min(lateral, KerbReach - HalfWidth(model));
            v.X = s.X + Math.Cos(s.Yaw) * lateral;
            v.Z = s.Z - Math.Sin(s.Yaw) * lateral;
            v.Yaw = yaw;
            v.Slot = slot;
            v.Model = model;
            v.Lod = -1;
            v.Renderer.SetShaderUserValue(CarCatalog.Pack(occ.Paint, ViewShade, false) | CarCatalog.LampsOff);
            v.Tf.SetPositionAndRotation(Ground(v.X, v.Z, s.Kind), CitySetup.UnityYaw(yaw));
            v.Go.SetActive(true);
            views[slot] = v;
        }

        /// <summary>The catalogue model (<see cref="CarCatalog.Models"/>) of the car in <paramref name="slot"/>, -1 for none: the kit's
        /// Occupant.Model is a bucket (<see cref="CarCatalog.ParkingBuckets"/>), mapped by the slot's district.</summary>
        public int ModelAt(int slot) => Stream != null && Stream.OccupantAt(slot) is Occupant occ
            ? CarCatalog.ParkedModel(Stream.Grid.Slots[slot].District, occ.Model) : -1;

        static readonly float[] halfWidths = new float[CarCatalog.Models.Length];

        /// <summary>Half the drawn car's width over its mirrors (m): the SUV's is 1.16, over the 0.95 of the browser's CAR_SIZE.</summary>
        public static float HalfWidth(int model)
        {
            if (model < 0 || model >= halfWidths.Length) return 0.95f;
            if (halfWidths[model] <= 0f)
            {
                var mesh = TrafficMeshes.Car(model, 0);
                halfWidths[model] = mesh == null ? 0.95f : Mathf.Max(Mathf.Abs(mesh.bounds.min.x), Mathf.Abs(mesh.bounds.max.x));
            }
            return halfWidths[model];
        }

        void HideView(int slot)
        {
            if (reals.ContainsKey(slot)) Demote(slot);
            if (!views.TryGetValue(slot, out var v)) return;
            views.Remove(slot);
            v.Go.SetActive(false);
            v.Slot = -1;
            pool.Push(v);
        }

        View NewView()
        {
            var go = new GameObject("Parked car");
            go.layer = PhysicsLayers.Vehicle;
            go.transform.SetParent(root, false);
            var v = new View { Go = go, Tf = go.transform, Filter = go.AddComponent<MeshFilter>(), Renderer = go.AddComponent<MeshRenderer>() };
            v.Renderer.sharedMaterial = TrafficMeshes.CarMaterial;
            v.Renderer.shadowCastingMode = ShadowCastingMode.On;
            v.Renderer.receiveShadows = true;
            v.Renderer.lightProbeUsage = LightProbeUsage.Off;
            v.Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            v.Box = go.AddComponent<BoxCollider>();
            v.Box.enabled = false;
            return v;
        }

        void UpdateViews()
        {
            if (Player == null) return;
            Vector3 me = Player.position;
            bool cheap = Stream.Tier.Cheap;
            foreach (var v in views.Values)
            {
                float d = Vector2.Distance(new Vector2(v.Tf.position.x, v.Tf.position.z), new Vector2(me.x, me.z));
                double near = TrafficRunner.NearMeshMetres, band = TrafficRunner.NearMeshHysteresis;
                int lod = cheap ? 1 : d > (v.Lod == 0 ? near + band : near - band) ? 1 : 0;
                if (lod != v.Lod)
                {
                    var mesh = TrafficMeshes.Car(v.Model, lod);
                    if (mesh != null)
                    {
                        v.Filter.sharedMesh = mesh;
                        v.Lod = lod;
                        var b = mesh.bounds;
                        v.Box.center = b.center;
                        v.Box.size = b.size;
                    }
                }
                bool solid = d < ColliderRadius;
                if (v.Box.enabled != solid) v.Box.enabled = solid;
            }
        }

        Vector3 Ground(double x, double z, SlotKind kind)
        {
            Vector3 p = Engine(x, z);
            int mask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~PhysicsLayers.StreetSolidMask;
            p.y = Physics.Raycast(p + Vector3.up * 4f, Vector3.down, out RaycastHit hit, 10f, mask, QueryTriggerInteraction.Ignore)
                ? hit.point.y : kind == SlotKind.Kerb ? 0f : 0.16f;
            return p;
        }

        // ---- the real cars ------------------------------------------------------------------------------------------------------

        void Promote(int slot)
        {
            if (reals.ContainsKey(slot) || !views.TryGetValue(slot, out var v)) return;
            var o = Stream.OccupantAt(slot);
            if (!(o is Occupant occ)) return;
            PlayerCar car;
            try
            {
                car = PlayerCar.Spawn(CarCatalog.Models[v.Model], v.Tf.position + Vector3.up * 0.1f, v.Tf.rotation, QualityTiers.Current, CarCatalog.PaintHex[occ.Paint]);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[parked] slot {slot}: no car ({e.Message})");
                return;
            }
            car.name = "Parked " + car.name;
            car.AcceptInput = false;
            car.Parked = true;
            car.Running = false;
            car.Lights = false;
            car.Locked = occ.Locked;
            car.Alarmed = occ.Alarmed;
            CarEntry.Register(car);
            reals[slot] = new Real { Car = car, At = v.Tf.position, Locked = occ.Locked };
            v.Go.SetActive(false);
            Promotions++;
        }

        void Demote(int slot)
        {
            if (!reals.TryGetValue(slot, out var r)) return;
            reals.Remove(slot);
            Drop(r.Car);
            if (views.TryGetValue(slot, out var v)) v.Go.SetActive(true);
        }

        static void Drop(PlayerCar car)
        {
            if (car == null) return;
            CarEntry.Unregister(car);
            Destroy(car.gameObject); // its model goes with it (PlayerCar.OnDestroy)
        }

        /// <summary>A real car he holds, broke into or pushed off its slot is his: the slot keeps empty, the car stays where it is.</summary>
        void CheckReals()
        {
            scratch.Clear();
            foreach (var kv in reals)
            {
                var r = kv.Value;
                if (r.Car == null || r.Car.Model == null) { scratch.Add(kv.Key); continue; }
                bool held = Entry != null && Entry.Car == r.Car && Entry.State != CarEntry.Phase.OnFoot;
                bool broken = r.Locked && !r.Car.Locked;
                bool moved = (r.Car.Model.position - r.At).sqrMagnitude > MovedLimit * MovedLimit;
                bool alarm = r.Car.GetComponent<CarAlarmSiren>() != null;
                bool wrecked = r.Car.Charred; // a burnt-out car stays a wreck, not a fresh view again (lane car-damage)
                if (held || broken || moved || alarm || wrecked) scratch.Add(kv.Key);
            }
            foreach (int slot in scratch) TakeSlot(slot);
        }

        void TakeSlot(int slot)
        {
            var r = reals[slot];
            reals.Remove(slot);
            Stream.Take(slot);
            if (views.TryGetValue(slot, out var v))
            {
                views.Remove(slot);
                v.Go.SetActive(false);
                v.Slot = -1;
                pool.Push(v);
            }
            TakenCount++;
            if (r.Car != null && Entry != null && Entry.Car == r.Car && Entry.State != CarEntry.Phase.OnFoot) Taken?.Invoke(r.Car);
            else if (r.Car != null) pending.Add(r.Car);
        }

        // a car broken into or pushed is his once he gets in
        readonly List<PlayerCar> pending = new List<PlayerCar>();

        void LateUpdate()
        {
            if (pending.Count == 0 || Entry == null) return;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var car = pending[i];
                if (car == null) { pending.RemoveAt(i); continue; }
                if (Entry.Car == car && Entry.State != CarEntry.Phase.OnFoot) { pending.RemoveAt(i); Taken?.Invoke(car); }
            }
        }

        /// <summary>The real parked car on <paramref name="slot"/>, or null.</summary>
        public PlayerCar RealAt(int slot) => reals.TryGetValue(slot, out var r) ? r.Car : null;

        /// <summary>Every real parked car (not yet taken).</summary>
        public IEnumerable<PlayerCar> RealCars { get { foreach (var r in reals.Values) yield return r.Car; } }

        /// <summary>The drawn cars as (slot, engine position, JS yaw).</summary>
        public IEnumerable<(int slot, Vector3 at, double yaw)> Views { get { foreach (var v in views.Values) yield return (v.Slot, v.Tf.position, v.Yaw); } }

        /// <summary>The drawn views' footprints in the JS frame (a real car's hidden view left out): centre, yaw, width over the mirrors,
        /// length (the model's, CarCatalog.ProxyBoxes: the Linden saloon is 5.4 m).</summary>
        public void Footprints(List<(double x, double z, double yaw, double width, double length)> into)
        {
            into.Clear();
            foreach (var v in views.Values)
                if (v.Go.activeSelf)
                    into.Add((v.X, v.Z, v.Yaw, HalfWidth(v.Model) * 2, v.Model >= 0 && v.Model < CarCatalog.ProxyBoxes.Length ? CarCatalog.ProxyBoxes[v.Model][2] : TrafficRunner.CarLengthM));
        }

        /// <summary>Whether <paramref name="car"/> is a real parked car still on its slot.</summary>
        public bool IsParked(PlayerCar car) => IsOurs(car);

        // ---- frames -----------------------------------------------------------------------------------------------------------------

        Vector2 Js(Vector3 engine)
        {
            if (Origin == null) return new Vector2(-engine.x, engine.z);
            Origin.ToWorld(engine, out double x, out _, out double z);
            return new Vector2((float)-x, (float)z);
        }

        Vector3 Engine(double jsX, double jsZ) => Origin != null ? Origin.ToEngine(-jsX, 0, jsZ) : new Vector3((float)-jsX, 0f, (float)jsZ);

        static double Sq(double v) => v * v;
    }
}
