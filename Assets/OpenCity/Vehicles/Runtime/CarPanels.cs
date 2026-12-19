// CarPanels: a car's doors, bonnet, rear opening and fuel flap as a person on foot opens and shuts them (lane doors-passengers,
// BACKLOG 44; the browser's src/game/vehicles/index.js partTarget/setPanel/togglePart on the vehicle core's parts).
//  - The rules are GameSystems.Vehicles.CarPanelSet (engine-free): a panel moves only while the car stands, a lockable one not while
//    the car is locked, it swings at 1 / openSeconds per second, and faster than 4 m/s every open panel swings shut.
//  - Here: one component per car that has been worked (Of adds it; a car nobody touched has none and every panel shut). Each
//    LateUpdate it steps the set with the car's speed and turns each node on its hinge: the node's own origin (the GLB pivots),
//    closed base * AngleAxis(openAngle * f, axis mirrored to Unity (x, -y, -z)), as DamagePartsBinding turns a damage-open part.
//  - A node turned by something else (the damage binding popping the bonnet, a blast blowing a door ajar) is kept as the damage
//    pose: the node shows the more open of the two, and goes back to that pose when the panel shuts.
//  - A door a seat's take drives (CarEntry) is claimed: the take starts it where the panel left it and turns it alone; the panel
//    is shut in the set (the takes end with the door pulled shut) until the take lets it go.

using System.Collections.Generic;
using GameSystems.Vehicles;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>The panels of one car (see the note at the top of this file). Get one with <see cref="Of"/>.</summary>
    [DisallowMultipleComponent]
    public sealed class CarPanels : MonoBehaviour
    {
        sealed class Bound
        {
            public CarPanel Panel;
            public Transform T;
            public Quaternion ClosedBase, DamageRot, LastWrite;
            public Vector3 Axis;
            public float DamageF;
            public bool Claimed, Written;
        }

        public PlayerCar Car { get; private set; }
        public CarPanelSet Set { get; private set; }
        readonly List<Bound> bound = new List<Bound>();

        static readonly Dictionary<string, CarPanelSet> layouts = new Dictionary<string, CarPanelSet>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => layouts.Clear();

        /// <summary>The car's panels, added on first use; null when the car has no panel data.</summary>
        public static CarPanels Of(PlayerCar car)
        {
            if (car == null || car.Data == null || car.Model == null) return null;
            var panels = car.GetComponent<CarPanels>();
            if (panels != null) return panels;
            var set = Build(car.Data.Id);
            if (set == null) return null;
            panels = car.gameObject.AddComponent<CarPanels>();
            panels.Bind(car, set);
            return panels;
        }

        /// <summary>The car's panels if anyone has worked them, else null (all shut).</summary>
        public static CarPanels Find(PlayerCar car) => car != null ? car.GetComponent<CarPanels>() : null;

        /// <summary>The shared layout of a car model's panels (anchors in the JS car frame, all shut): what a candidate search reads
        /// without adding anything to the car. Null when the model has no panel data.</summary>
        public static CarPanelSet Layout(string carId)
        {
            if (string.IsNullOrEmpty(carId)) return null;
            if (layouts.TryGetValue(carId, out var set)) return set;
            set = Build(carId);
            layouts[carId] = set;
            return set;
        }

        /// <summary>A fresh set of the model's panels, from Resources/CarEntry/&lt;id&gt;.json (tools/vehicles/export-entry.mjs).</summary>
        public static CarPanelSet Build(string carId)
        {
            var data = CarEntryData.Car(carId);
            if (data?.panels == null || data.panels.Length == 0) return null;
            var dims = data.dimensionsM != null && data.dimensionsM.Length == 3 ? V(data.dimensionsM) : new Vec3(1.8, 1.5, 4.2);
            var set = new CarPanelSet();
            foreach (var p in data.panels)
            {
                if (string.IsNullOrEmpty(p.node) || p.pivot == null || p.pivot.Length < 3) continue;
                Vec3? entry = null;
                if (p.kind == "door" && data.seats != null)
                    foreach (var s in data.seats)
                        if (s.door == p.id && s.entry != null && s.entry.Length >= 3) { entry = V(s.entry); break; }
                set.Add(new CarPanel
                {
                    Id = p.id, Node = p.node, Kind = p.kind, Side = p.side ?? "", Lockable = p.lockable,
                    OpenSeconds = p.openSeconds > 0f ? p.openSeconds : 1f, OpenAngle = p.openAngle,
                    Pivot = V(p.pivot), Axis = p.axis != null && p.axis.Length >= 3 ? V(p.axis) : Vec3.Up,
                    Anchor = CarPanelSet.AnchorFor(p.side, V(p.pivot), dims, entry),
                });
            }
            return set.Panels.Count > 0 ? set : null;
        }

        static Vec3 V(float[] a) => new Vec3(a[0], a[1], a[2]);

        void Bind(PlayerCar car, CarPanelSet set)
        {
            Car = car;
            Set = set;
            var prefab = CarCatalog.Model(car.Data.Id);
            foreach (var p in set.Panels)
            {
                var t = CarEntry.FindDeep(car.Model, p.Node);
                if (t == null) continue;
                var closed = prefab != null ? CarEntry.FindDeep(prefab.transform, p.Node) : null;
                var b = new Bound
                {
                    Panel = p, T = t,
                    ClosedBase = closed != null ? closed.localRotation : t.localRotation,
                    Axis = new Vector3((float)p.Axis.X, -(float)p.Axis.Y, -(float)p.Axis.Z).normalized,
                    DamageRot = t.localRotation, LastWrite = t.localRotation,
                };
                if (b.Axis.sqrMagnitude < 1e-6f) b.Axis = Vector3.down;
                b.DamageF = FractionOf(b, t.localRotation);
                bound.Add(b);
            }
        }

        /// <summary>The car's ground speed (m/s).</summary>
        public float Speed => Car != null && Car.Rig != null && Car.Rig.Body != null ? Car.Rig.Body.linearVelocity.magnitude : 0f;

        /// <summary>Opens or shuts <paramref name="panel"/> (one of <see cref="Set"/>'s); the refusal, or None.</summary>
        public PanelRefusal Toggle(CarPanel panel) => Set.Toggle(panel, Speed, Car != null && Car.Locked);

        /// <summary>Opens a panel whatever the car's state (a tipped car's door its occupant climbs out of).</summary>
        public void ForceOpen(string id)
        {
            var p = Set.Find(id);
            if (p != null) p.Target = 1;
        }

        /// <summary>The open fraction a panel shows now (0..1, the damage pose included).</summary>
        public float Shown(string id)
        {
            foreach (var b in bound) if (b.Panel.Id == id) return Mathf.Max((float)b.Panel.Fraction, b.DamageF);
            return 0f;
        }

        /// <summary>A seat's take drives <paramref name="node"/> from now: returns where the panel stood (0..1); the panel is shut in
        /// the set and not written until <see cref="Unclaim"/>.</summary>
        public float Claim(string node)
        {
            foreach (var b in bound)
            {
                if (b.T == null || b.Panel.Node != node) continue;
                float f = (float)b.Panel.Fraction;
                // the node back in its damage pose: the take's drive reads that as its own damage pose and starts from f
                if (b.Written && b.T.gameObject.activeInHierarchy) b.T.localRotation = b.LastWrite = b.DamageRot;
                b.Claimed = true;
                b.Written = false;
                CarPanelSet.Hold(b.Panel, 0);
                return f;
            }
            return 0f;
        }

        /// <summary>The take is done with <paramref name="node"/>: the node's rotation now is its damage pose again.</summary>
        public void Unclaim(string node)
        {
            foreach (var b in bound)
            {
                if (b.Panel.Node != node || !b.Claimed) continue;
                b.Claimed = false;
                if (b.T == null) continue;
                b.DamageRot = b.LastWrite = b.T.localRotation;
                b.DamageF = FractionOf(b, b.T.localRotation);
            }
        }

        void LateUpdate()
        {
            if (Car == null || Car.Model == null) { Destroy(this); return; }
            float dt = Time.deltaTime;
            Set.Step(dt, Speed);
            foreach (var b in bound) Write(b);
        }

        void Write(Bound b)
        {
            if (b.Claimed || b.T == null || !b.T.gameObject.activeInHierarchy) return;
            Quaternion now = b.T.localRotation;
            if (Quaternion.Angle(now, b.LastWrite) > 0.01f)
            {
                // something else turned it (the damage binding, a blast): that is the damage pose now
                b.DamageRot = now;
                b.DamageF = FractionOf(b, now);
                b.LastWrite = now;
            }
            float f = (float)b.Panel.Fraction;
            if (f <= 0f && b.Panel.Target <= 0)
            {
                if (!b.Written) return;
                b.T.localRotation = b.DamageRot;
                b.LastWrite = b.DamageRot;
                b.Written = false;
                return;
            }
            Quaternion q = f >= b.DamageF ? Open(b, f) : b.DamageRot;
            b.T.localRotation = q;
            b.LastWrite = q;
            b.Written = true;
        }

        static Quaternion Open(Bound b, float f) => b.ClosedBase * Quaternion.AngleAxis((float)b.Panel.OpenAngle * f * Mathf.Rad2Deg, b.Axis);

        /// <summary>How open a rotation shows the panel: its angle about the hinge from the closed base over the open angle, at least 0.</summary>
        static float FractionOf(Bound b, Quaternion rotation)
        {
            float open = (float)b.Panel.OpenAngle;
            if (Mathf.Abs(open) < 1e-4f) return 0f;
            Quaternion rel = Quaternion.Inverse(b.ClosedBase) * rotation;
            float along = rel.x * b.Axis.x + rel.y * b.Axis.y + rel.z * b.Axis.z;
            float angle = 2f * Mathf.Atan2(along, rel.w);
            if (angle > Mathf.PI) angle -= 2f * Mathf.PI;
            if (angle < -Mathf.PI) angle += 2f * Mathf.PI;
            return Mathf.Clamp01(angle / open);
        }

        /// <summary>The JS car-frame point of a world point (the frame the set's anchors are in).</summary>
        public static Vec3 Local(PlayerCar car, Vector3 world)
        {
            Vector3 u = car.Model.InverseTransformPoint(world);
            return new Vec3(-u.x, u.y, u.z);
        }

        /// <summary>A JS car-frame point in the world.</summary>
        public static Vector3 World(PlayerCar car, Vec3 js) => car.Model.TransformPoint(new Vector3(-(float)js.X, (float)js.Y, (float)js.Z));
    }
}
