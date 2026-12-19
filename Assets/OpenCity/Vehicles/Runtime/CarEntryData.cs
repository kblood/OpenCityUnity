using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Vehicles
{
    // ---- Resources/CarEntry/<id>.json (tools/vehicles/export-entry.mjs, schema opencity-unity.car-entry.v1), JS car frame ----

    [Serializable]
    public sealed class CarEntrySource
    {
        public string repo, commit, licence;
        public string[] files;
    }

    /// <summary>One door part of vehicle.json: node, hinge pivot and axis, signed open angle (rad) and opening time.</summary>
    [Serializable]
    public sealed class CarEntryDoor
    {
        public string id, node;
        public float[] pivot, axis;
        public float openAngle, openSeconds;
    }

    /// <summary>A hinged part a person on foot opens and shuts (vehicle.json parts, lane doors-passengers): a door, the bonnet, the
    /// rear opening (hatch, trunk, tailgate) or the fuel flap; side front, rear, left (JS -X) or right; signed open angle (rad).</summary>
    [Serializable]
    public sealed class CarEntryPanel
    {
        public string id, node, kind, side;
        public bool lockable;
        public float[] pivot, axis;
        public float openAngle, openSeconds;
    }

    [Serializable]
    public sealed class CarEntryWheel
    {
        public float[] center;
        public float radius, tilt;
    }

    /// <summary>A seat's anchors (anchors.json): points in the JS car frame, approachYaw relative to the car (rad, JS sign).</summary>
    [Serializable]
    public sealed class CarEntryAnchors
    {
        public float[] handle, innerHandle, sill, floor, seat, roofEdge, approach, exitPoint, hinge, hingeAxis, pedals;
        public float approachYaw, openAngle;
        public CarEntryWheel wheel;
    }

    /// <summary>A seat of seats.json with its anchors; side -1 is the driver-door side (JS -X, Unity +X).</summary>
    [Serializable]
    public sealed class CarEntrySeat
    {
        public string id, role, door, node;
        public int side;
        public float[] position, quaternion, entry, exit;
        public CarEntryAnchors anchors;

        public bool HasAnchors => anchors != null && anchors.approach != null && anchors.approach.Length == 3 && anchors.seat != null;
    }

    [Serializable]
    public sealed class CarEntryCar
    {
        public string schema, id, frame;
        public CarEntrySource source;
        public float entryRange = 2.45f;
        public string[] doorMounted;
        public CarEntryDoor[] doors;
        /// <summary>Width, height, length (m), and the panels (lane doors-passengers).</summary>
        public float[] dimensionsM;
        public CarEntryPanel[] panels;
        public CarEntrySeat[] seats;

        public CarEntrySeat Seat(string seatId)
        {
            if (seats != null) foreach (var s in seats) if (s.id == seatId) return s;
            return null;
        }

        public CarEntryDoor Door(string doorId)
        {
            if (doors != null) foreach (var d in doors) if (d.id == doorId) return d;
            return null;
        }

        public CarEntryDoor DoorByNode(string node)
        {
            if (doors != null) foreach (var d in doors) if (d.node == node) return d;
            return null;
        }

        public CarEntrySeat Driver => Seat("driver");
        public CarEntrySeat Passenger => Seat("front-passenger");
    }

    // ---- Resources/player-vehicles.json (tools/character/bake-vehicle-clips.mjs, schema opencity-unity.player-vehicles.v1) ----

    [Serializable]
    public sealed class VehicleClipEvent
    {
        public string name;
        public float t;
    }

    /// <summary>The hand ("L", "R") on the outer handle ("handle") or the lever inside ("inner-handle"), or flat on the door it
    /// pushes shut ("door-push"), from and to in clip seconds.</summary>
    [Serializable]
    public sealed class VehicleClipHold
    {
        public string hand, what;
        public float from, to;
    }

    /// <summary>A car as a walker and a hand meet it (JS car frame, the driver's side; the passenger's is the mirror image): how far
    /// out its side stands at sideZ0 + k * sideStep (mirrors too), and the boxes of the handle and the lever on the closed door.</summary>
    [Serializable]
    public sealed class VehicleCarShape
    {
        public string id;
        public float sideZ0, sideStep = 0.1f;
        public float[] side;
        public float[] handle, handleHalf, lever, leverHalf;

        /// <summary>How far out (|x|, m) the car stands at any z within <paramref name="reach"/> of <paramref name="z"/>; 0 past its ends.</summary>
        public float Side(float z, float reach)
        {
            if (side == null || side.Length == 0) return 0f;
            int a = Mathf.Max(0, Mathf.FloorToInt((z - reach - sideZ0) / sideStep)), b = Mathf.Min(side.Length - 1, Mathf.FloorToInt((z + reach - sideZ0) / sideStep));
            float m = 0f;
            for (int i = a; i <= b; i++) m = Mathf.Max(m, side[i]);
            return m;
        }
    }

    /// <summary>
    /// One baked vehicle take (its bones: <see cref="VehiclePoseData"/>). Tracks are per frame at <see cref="VehicleClipSet.fps"/>: sample i
    /// at clip time min(i/fps, duration) for non-loop takes (the last frame at t = duration); a loop take has
    /// <see cref="frames"/> samples over one cycle and wraps. All points are in the JS car frame.
    /// </summary>
    [Serializable]
    public sealed class VehicleClip
    {
        public string name, car, kind;
        /// <summary>The seat whose door the take uses. The passenger side's takes climb over the console: enter_p goes on to
        /// <see cref="endSeat"/> "driver", exit_p comes from <see cref="startSeat"/> "driver".</summary>
        public string seat, startSeat, endSeat;
        /// <summary>The door this take opens (vehicle.json part id, "" for the idle) and its node and signed open angle.
        /// (The contract's string "door" is written as doorId: "door" is the door-fraction track.)</summary>
        public string doorId, doorNode;
        public float openAngle;
        public string source;
        public bool mirrored, loop;
        public float duration, speed = 1f;
        public int frames;
        public float[] contactsLeft, contactsRight;
        public VehicleClipEvent[] events;
        /// <summary>frames*4: x, y, z, yaw (rad, JS sign, unwrapped).</summary>
        public float[] root;
        public float[] door, handL, handR, handLW, handRW, handLDoor, handRDoor, hips;
        public float[] startRoot;
        /// <summary>When the fingertips are on what the hand holds (tools/character/vehicle-clearance/finish.py).</summary>
        public VehicleClipHold[] holds;

        [NonSerialized] public float Fps = 60f;

        public bool IsEnter => kind == "enter";
        public bool IsExit => kind == "exit";
        public bool IsIdle => kind == "idle";

        /// <summary>The frame pair and weight for clip time <paramref name="t"/> (seconds).</summary>
        public void Frame(float t, out int i0, out int i1, out float w)
        {
            int n = Mathf.Max(1, frames);
            if (loop)
            {
                float d = Mathf.Max(1e-4f, duration);
                float u = Mathf.Repeat(t, d) * Fps;
                i0 = Mathf.Clamp(Mathf.FloorToInt(u), 0, n - 1);
                i1 = (i0 + 1) % n;
                w = Mathf.Clamp01(u - i0);
                return;
            }
            float tc = Mathf.Clamp(t, 0f, duration);
            i0 = Mathf.Clamp(Mathf.FloorToInt(tc * Fps), 0, n - 1);
            i1 = Mathf.Min(i0 + 1, n - 1);
            float t0 = Mathf.Min(duration, i0 / Fps), t1 = Mathf.Min(duration, i1 / Fps);
            w = t1 > t0 ? Mathf.Clamp01((tc - t0) / (t1 - t0)) : 0f;
        }

        public float Float(float[] track, float t)
        {
            if (track == null || track.Length == 0) return 0f;
            Frame(t, out int a, out int b, out float w);
            a = Mathf.Min(a, track.Length - 1);
            b = Mathf.Min(b, track.Length - 1);
            return Mathf.Lerp(track[a], track[b], w);
        }

        /// <summary>A flat x, y, z track at <paramref name="t"/>, in the JS frame (x not negated).</summary>
        public Vector3 Vec3(float[] track, float t)
        {
            if (track == null || track.Length < 3) return Vector3.zero;
            Frame(t, out int a, out int b, out float w);
            int last = track.Length / 3 - 1;
            a = Mathf.Min(a, last) * 3;
            b = Mathf.Min(b, last) * 3;
            return Vector3.Lerp(new Vector3(track[a], track[a + 1], track[a + 2]), new Vector3(track[b], track[b + 1], track[b + 2]), w);
        }

        /// <summary>The root at <paramref name="t"/>: JS-frame position and yaw (rad, JS sign).</summary>
        public void Root(float t, out Vector3 position, out float yaw)
        {
            position = Vector3.zero;
            yaw = 0f;
            if (root == null || root.Length < 4) return;
            Frame(t, out int a, out int b, out float w);
            int last = root.Length / 4 - 1;
            a = Mathf.Min(a, last) * 4;
            b = Mathf.Min(b, last) * 4;
            position = Vector3.Lerp(new Vector3(root[a], root[a + 1], root[a + 2]), new Vector3(root[b], root[b + 1], root[b + 2]), w);
            float ya = root[a + 3], yb = root[b + 3];
            yaw = ya + w * Mathf.DeltaAngle(ya * Mathf.Rad2Deg, yb * Mathf.Rad2Deg) * Mathf.Deg2Rad; // shortest way (the loop wrap)
        }

        /// <summary>A 0/1 track (handLDoor/handRDoor) at <paramref name="t"/>: the nearer frame's value.</summary>
        public float Step(float[] track, float t)
        {
            if (track == null || track.Length == 0) return 0f;
            Frame(t, out int a, out int b, out float w);
            int i = w < 0.5f ? a : b;
            return track[Mathf.Min(i, track.Length - 1)];
        }

        public float EventTime(string eventName, float fallback = -1f)
        {
            if (events != null) foreach (var e in events) if (e.name == eventName) return e.t;
            return fallback;
        }
    }

    [Serializable]
    public sealed class VehicleClipSet
    {
        public string schema, frame;
        public float fps = 60f;
        public VehicleClip[] clips;
        public VehicleCarShape[] cars;

        public VehicleCarShape Car(string id)
        {
            if (cars != null) foreach (var c in cars) if (c.id == id) return c;
            return null;
        }
    }

    /// <summary>
    /// Loaders for the car entry data (lane U5e): <see cref="Car"/> reads Resources/CarEntry/&lt;id&gt;.json, cached.
    /// Parsed with JsonUtility, so the files keep flat arrays and no dictionaries.
    /// </summary>
    public static class CarEntryData
    {
        public const string Schema = "opencity-unity.car-entry.v1";
        static readonly Dictionary<string, CarEntryCar> cars = new Dictionary<string, CarEntryCar>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => cars.Clear();

        /// <summary>The car's entry data, or null (with a warning) when the build has none for <paramref name="id"/>.</summary>
        public static CarEntryCar Car(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (cars.TryGetValue(id, out var car)) return car;
            var text = Resources.Load<TextAsset>("CarEntry/" + id);
            if (text == null) { Debug.LogWarning($"CarEntryData: no Resources/CarEntry/{id}.json (tools/vehicles/export-entry.mjs)"); return null; }
            car = Parse(text.text);
            cars[id] = car;
            return car;
        }

        public static CarEntryCar Parse(string json)
        {
            var car = JsonUtility.FromJson<CarEntryCar>(json);
            if (car == null || car.schema != Schema) throw new ArgumentException($"car entry json: schema {car?.schema ?? "missing"} (want {Schema})");
            return car;
        }
    }

    /// <summary>
    /// The player's vehicle takes (lane U5e): Resources/player-vehicles.json (or, when the bake split it per car,
    /// Resources/PlayerVehicles/&lt;car id&gt;.json with the same shape), loaded once, by take name.
    /// </summary>
    public static class VehicleClips
    {
        public const string Schema = "opencity-unity.player-vehicles.v1";
        public const string Resource = "player-vehicles", SplitFolder = "PlayerVehicles";
        static Dictionary<string, VehicleClip> byName;
        static VehicleClipSet set;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { byName = null; set = null; }

        public static VehicleClipSet Set { get { Load(); return set; } }
        public static int Count { get { Load(); return byName.Count; } }
        public static IEnumerable<VehicleClip> All { get { Load(); return byName.Values; } }

        /// <summary>The take <paramref name="take"/> (e.g. veh_mote_enter_d), or null.</summary>
        public static VehicleClip Get(string take)
        {
            Load();
            return take != null && byName.TryGetValue(take, out var clip) ? clip : null;
        }

        /// <summary>The short car name of the take names: mote_hatch -> mote.</summary>
        public static string Short(string carId)
        {
            if (string.IsNullOrEmpty(carId)) return carId;
            int u = carId.IndexOf('_');
            return u > 0 ? carId.Substring(0, u) : carId;
        }

        /// <summary>veh_&lt;short&gt;_&lt;suffix&gt;: suffix enter_d, enter_p, idle, exit_d, exit_p.</summary>
        public static string Take(string carId, string suffix) => $"veh_{Short(carId)}_{suffix}";

        static void Load()
        {
            if (byName != null) return;
            byName = new Dictionary<string, VehicleClip>();
            var text = Resources.Load<TextAsset>(Resource);
            if (text != null) Add(text.text);
            foreach (var part in Resources.LoadAll<TextAsset>(SplitFolder)) Add(part.text);
            if (byName.Count == 0) Debug.LogWarning("VehicleClips: no Resources/player-vehicles.json (tools/character/bake-vehicle-clips.mjs)");
        }

        static void Add(string json)
        {
            var s = JsonUtility.FromJson<VehicleClipSet>(json);
            if (s == null || s.schema != Schema) { Debug.LogWarning($"VehicleClips: schema {s?.schema ?? "missing"} (want {Schema})"); return; }
            set ??= s;
            if (s.clips == null) return;
            foreach (var c in s.clips)
            {
                c.Fps = s.fps > 0f ? s.fps : 60f;
                if (c.speed <= 0f) c.speed = 1f;
                byName[c.name] = c;
            }
        }
    }
}
