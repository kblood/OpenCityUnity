// CarBreakIn: F at a locked parked car breaks its side window (lane parked-cars, BACKLOG 18; the browser's parking layer,
// src/game/parking/index.js, and GameSystems.Parking.BreakIn / CarAlarm).
//  - Candidate: a car of CarEntry.Cars with PlayerCar.Locked, standing still and upright, whose driver's or front passenger's door
//    entry point is within its entryRange of the feet with a clear line to it (lane playtest-fix: a car parked at the kerb shows the
//    pavement its passenger side, so that window is the one to break). It takes F through EntryClaims like CarEntry, CarJack and BikeEntry
//    (CarEntry passes locked cars by); prompt "F  Break window".
//  - At F the player stands still (his controls held) while the elbow goes in: at BreakIn.SmashAt the pane of that door
//    goes (its node hidden, as a detached part), a burst of shards falls from it, a generated glass crash sounds, BrokeIn tells the
//    session (the crime: CrimeReporter's breakIn, seen by witnesses), and an alarmed car starts its alarm (CarAlarmSiren: lamps
//    flash, the horn blares, about 20 s; AlarmTripped, the crime carAlarm). At BreakIn.Done the car is unlocked and
//    CarEntry.EnterTaken walks him in through the open window's door.
//  - Sounds are generated here (no recordings): white-noise crash with falling tinkles, a two-tone square horn. Automation mutes all
//    game audio (AutomationMute), so tests play nothing.

using System;
using System.Collections.Generic;
using GameSystems.Parking;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Vehicles
{
    /// <summary>Breaks into a locked parked car (see the note at the top of this file). Sits on the player root next to <see cref="CarEntry"/>.</summary>
    [DefaultExecutionOrder(-49)]
    [DisallowMultipleComponent]
    public sealed class CarBreakIn : MonoBehaviour
    {
        public const string BreakPrompt = "F  Break window";

        /// <summary>Read F from the devices (off: only <see cref="Press"/>).</summary>
        public bool readKeys = true;
        public string Prompt { get; private set; }
        /// <summary>The car being broken into, or the last one.</summary>
        public PlayerCar Target { get; private set; }
        /// <summary>The seat whose door window goes (<see cref="CarEntry.Driver"/> or <see cref="CarEntry.Passenger"/>).</summary>
        public string Seat { get; private set; } = CarEntry.Driver;
        public bool Busy => breakIn.Running;
        public int BreakIns { get; private set; }
        /// <summary>The window went: the car, where (engine space) and whether its alarm went off.</summary>
        public event Action<PlayerCar, Vector3, bool> BrokeIn;
        /// <summary>A car's alarm went off.</summary>
        public event Action<PlayerCar> AlarmTripped;

        CarEntry entry;
        PlayerMotor motor;
        bool queuedPress, heldInput, motorRead;
        readonly BreakIn breakIn = new BreakIn();

        void Awake()
        {
            entry = GetComponent<CarEntry>();
            motor = GetComponent<PlayerMotor>();
        }

        void OnDisable() => Abort();

        void OnDestroy()
        {
            Abort();
            EntryClaims.Release(this);
        }

        /// <summary>An F tap from code: acted on in the next Update like the key.</summary>
        public void Press() => queuedPress = true;

        void Update()
        {
            bool press = queuedPress;
            queuedPress = false;
            if (breakIn.Running) { Step(Time.deltaTime); return; }
            Prompt = null;
            if (entry == null || entry.State != CarEntry.Phase.OnFoot) return;
            if (EntryClaims.Engaged != null) return;
            if (motor != null && motor.isActiveAndEnabled && !motor.Grounded) return;
            if (!Candidate(out var car, out float metres, out string seat)) return;
            EntryClaims.Offer(this, EntryClaims.Score(metres, transform.position, transform.forward, car.Model.position));
            if (!EntryClaims.Wins(this)) return;
            Prompt = BreakPrompt;
            if (press || (readKeys && FootPressed())) Begin(car, seat);
        }

        static bool FootPressed()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            return (kb != null && kb.fKey.wasPressedThisFrame) || PadRules.FootX(pad); // LT held: X reloads (PadRules)
        }

        /// <summary>The nearest locked car whose driver's or front passenger's door is in reach, and how far that door is from the feet (m).</summary>
        public bool Candidate(out PlayerCar best, out float bestMetres) => Candidate(out best, out bestMetres, out _);

        /// <summary>As above, with the seat of the door in reach.</summary>
        public bool Candidate(out PlayerCar best, out float bestMetres, out string bestSeat)
        {
            best = null;
            bestMetres = float.MaxValue;
            bestSeat = CarEntry.Driver;
            Vector3 feet = transform.position;
            foreach (var car in CarEntry.Cars)
            {
                if (car == null || !car.Locked || !car.isActiveAndEnabled || car.Model == null || car.Data == null) continue;
                if (!CarEntry.Stopped(car) || car.Model.up.y < 0.7f) continue;
                foreach (string seat in Seats)
                {
                    if (!DoorOf(car, seat, out Vector3 door, out float range)) continue;
                    float d = Vector3.Distance(feet, door);
                    if (d > range || d >= bestMetres) continue;
                    if (Blocked(feet + Vector3.up * CarEntry.SightLift, door + Vector3.up * CarEntry.SightLift)) continue;
                    best = car;
                    bestMetres = d;
                    bestSeat = seat;
                }
            }
            return best != null;
        }

        static readonly string[] Seats = { CarEntry.Driver, CarEntry.Passenger };

        /// <summary>The driver's door entry point of <paramref name="car"/> (engine space) and the car's entry range.</summary>
        public static bool DoorOf(PlayerCar car, out Vector3 door, out float range) => DoorOf(car, CarEntry.Driver, out door, out range);

        /// <summary>The entry point of <paramref name="seatId"/>'s door of <paramref name="car"/> (engine space) and the car's entry range.</summary>
        public static bool DoorOf(PlayerCar car, string seatId, out Vector3 door, out float range)
        {
            door = default; range = 0f;
            var data = car != null && car.Data != null ? CarEntryData.Car(car.Data.Id) : null;
            var seat = data?.Seat(seatId);
            if (seat?.entry == null || (seatId != CarEntry.Driver && !seat.HasAnchors)) return false;
            door = car.Model.TransformPoint(CarFrame.Point(seat.entry));
            range = data.entryRange;
            return true;
        }

        static readonly RaycastHit[] Hits = new RaycastHit[16];

        bool Blocked(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length < 1e-4f) return false;
            int n = Physics.RaycastNonAlloc(a, d / length, Hits, length, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Hits[i].collider.transform.IsChildOf(transform)) return true;
            return false;
        }

        /// <summary>Starts the break-in at <paramref name="car"/> (the F press); false when the player cannot start.</summary>
        public bool Begin(PlayerCar car) => Begin(car, CarEntry.Driver);

        /// <summary>As above, through <paramref name="seatId"/>'s door window.</summary>
        public bool Begin(PlayerCar car, string seatId)
        {
            if (car == null || !car.Locked || breakIn.Running || entry == null || entry.State != CarEntry.Phase.OnFoot) return false;
            if (!DoorOf(car, seatId, out _, out _)) seatId = CarEntry.Driver;
            if (!EntryClaims.Engage(this)) return false;
            Target = car;
            Seat = seatId;
            breakIn.Begin();
            Hold(true);
            return true;
        }

        void Step(float dt)
        {
            Prompt = null;
            if (Target == null || Target.Model == null) { Abort(); return; }
            if (motor != null) motor.Intent = default;
            switch (breakIn.Tick(dt))
            {
                case BreakInStep.Smash: Smash(Target, Seat); break;
                case BreakInStep.Done:
                    Hold(false);
                    EntryClaims.Release(this);
                    Target.Locked = false;
                    entry.EnterTaken(Target, null, Seat);
                    break;
            }
        }

        void Abort()
        {
            if (breakIn.Running) breakIn.Cancel();
            Hold(false);
            EntryClaims.Release(this);
        }

        void Hold(bool on)
        {
            if (motor == null || on == heldInput) return;
            heldInput = on;
            if (on) { motorRead = motor.readDevices; motor.readDevices = false; motor.Intent = default; }
            else motor.readDevices = motorRead || readKeys; // the keys back unless the game holds them (as CarEntry)
        }

        void Smash(PlayerCar car, string seatId)
        {
            BreakIns++;
            Vector3 at = BreakWindow(car, seatId);
            ParkedCarSounds.Play(ParkedCarSounds.Glass, at, 0.9f);
            bool alarm = car.Alarmed;
            BrokeIn?.Invoke(car, at, alarm);
            if (alarm)
            {
                CarAlarmSiren.Trip(car);
                AlarmTripped?.Invoke(car);
            }
        }

        /// <summary>The pane of the driver's door goes (hidden, as a part torn off) with a burst of shards; where it was (engine space).</summary>
        public static Vector3 BreakWindow(PlayerCar car) => BreakWindow(car, CarEntry.Driver);

        /// <summary>As above, the pane of <paramref name="seatId"/>'s door.</summary>
        public static Vector3 BreakWindow(PlayerCar car, string seatId)
        {
            if (!DoorOf(car, seatId, out Vector3 door, out _)) DoorOf(car, out door, out _);
            Transform pane = null;
            float best = float.MaxValue;
            foreach (var t in car.Model.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("Glass_Door", StringComparison.Ordinal) || !t.gameObject.activeInHierarchy) continue;
                var r = t.GetComponent<Renderer>();
                Vector3 c = r != null ? r.bounds.center : t.position;
                float d = Vector3.Distance(c, door);
                if (d < best) { best = d; pane = t; }
            }
            Vector3 at = door + Vector3.up * 1.0f;
            Material glass = null;
            if (pane != null)
            {
                var r = pane.GetComponent<Renderer>();
                if (r != null) { at = r.bounds.center; glass = r.sharedMaterial; }
                pane.gameObject.SetActive(false);
            }
            Vector3 outward = door - car.Model.position;
            outward.y = 0f;
            GlassShards.Burst(at, outward.sqrMagnitude > 1e-4f ? outward.normalized : car.Model.right, glass);
            return at;
        }
    }

    /// <summary>A car's alarm going off: <see cref="CarAlarm"/> ticked on the car, its lamps flashing through <see cref="PlayerCar.Flash"/>
    /// and a two-tone horn from the car, until it runs out (20 s) or a few seconds after someone drives off in it.</summary>
    [DisallowMultipleComponent]
    public sealed class CarAlarmSiren : MonoBehaviour
    {
        public static readonly List<CarAlarmSiren> All = new List<CarAlarmSiren>();
        public readonly CarAlarm Alarm = new CarAlarm();
        public PlayerCar Car { get; private set; }
        AudioSource horn;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        /// <summary>Sets <paramref name="car"/>'s alarm off (again from the start if it was going).</summary>
        public static CarAlarmSiren Trip(PlayerCar car)
        {
            var siren = car.GetComponent<CarAlarmSiren>();
            if (siren == null) siren = car.gameObject.AddComponent<CarAlarmSiren>(); // not ??: a missing component is no C# null in the editor
            siren.Car = car;
            siren.Alarm.Trip();
            return siren;
        }

        public bool Active => Alarm.Active;

        void OnEnable() { if (!All.Contains(this)) All.Add(this); }

        void OnDisable()
        {
            All.Remove(this);
            if (Car != null) Car.Flash = false;
            if (horn != null) horn.Stop();
        }

        void Update()
        {
            if (Car == null) { Destroy(this); return; }
            bool driven = !Car.Parked && Car.AcceptInput;
            Alarm.Tick(Time.deltaTime, driven);
            Car.Flash = Alarm.Active && Alarm.LampsOn;
            if (!Alarm.Active) { Destroy(this); return; }
            if (horn == null)
            {
                horn = OpenCity.Audio.AudioMix.Route(gameObject.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Vehicles);
                horn.clip = ParkedCarSounds.Horn;
                horn.loop = true;
                horn.playOnAwake = false;
                horn.spatialBlend = 1f;
                horn.minDistance = 6f;
                horn.maxDistance = 120f;
                horn.rolloffMode = AudioRolloffMode.Linear;
                horn.dopplerLevel = 0f;
                horn.volume = 0.55f;
            }
            if (Alarm.HornOn && !horn.isPlaying) horn.Play();
            else if (!Alarm.HornOn && horn.isPlaying) horn.Stop();
        }

        void OnDestroy()
        {
            if (horn != null) Destroy(horn);
        }
    }

    /// <summary>Shards of a broken pane: a few small glass triangles that tumble down, bounce once on the ground and go after a
    /// couple of seconds. They use the pane's own material.</summary>
    public sealed class GlassShards : MonoBehaviour
    {
        public const int Count = 18;
        public const float Life = 2.2f;
        static Mesh shard;
        readonly Vector3[] velocity = new Vector3[Count], spin = new Vector3[Count];
        readonly Transform[] pieces = new Transform[Count];
        float age, floor;

        public static int Live { get; private set; }

        public static GlassShards Burst(Vector3 at, Vector3 outward, Material material)
        {
            if (material == null) return null; // no pane material: no shards rather than the error pink
            if (shard == null) shard = BuildShard();
            var go = new GameObject("Glass shards");
            go.transform.position = at;
            var g = go.AddComponent<GlassShards>();
            g.floor = Physics.Raycast(at, Vector3.down, out RaycastHit hit, 4f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore) ? hit.point.y + 0.01f : at.y - 1f;
            var rng = new System.Random(unchecked((int)(at.x * 997f) ^ (int)(at.z * 131f)));
            for (int i = 0; i < Count; i++)
            {
                var p = new GameObject("Shard");
                p.transform.SetParent(go.transform, false);
                p.transform.localPosition = new Vector3(R(rng) * 0.35f, R(rng) * 0.2f, R(rng) * 0.35f);
                p.transform.localRotation = Quaternion.Euler(R(rng) * 180f, R(rng) * 180f, R(rng) * 180f);
                p.transform.localScale = Vector3.one * (0.03f + 0.05f * (float)rng.NextDouble());
                p.AddComponent<MeshFilter>().sharedMesh = shard;
                var r = p.AddComponent<MeshRenderer>();
                r.sharedMaterial = material;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                g.pieces[i] = p.transform;
                g.velocity[i] = outward * (1.2f + 1.6f * (float)rng.NextDouble()) + new Vector3(R(rng), 0.6f + R(rng) * 0.6f, R(rng)) * 0.9f;
                g.spin[i] = new Vector3(R(rng), R(rng), R(rng)) * 720f;
            }
            Live++;
            return g;
        }

        static float R(System.Random rng) => (float)rng.NextDouble() * 2f - 1f;

        static Mesh BuildShard()
        {
            var m = new Mesh { name = "glass shard" };
            m.vertices = new[] { new Vector3(-0.5f, 0f, -0.4f), new Vector3(0.5f, 0f, -0.3f), new Vector3(0.1f, 0f, 0.6f) };
            m.triangles = new[] { 0, 2, 1, 0, 1, 2 };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            age += dt;
            if (age > Life) { Destroy(gameObject); return; }
            for (int i = 0; i < Count; i++)
            {
                var t = pieces[i];
                if (t == null) continue;
                velocity[i] += Physics.gravity * dt;
                Vector3 p = t.position + velocity[i] * dt;
                if (p.y < floor)
                {
                    p.y = floor;
                    velocity[i] = new Vector3(velocity[i].x * 0.35f, -velocity[i].y * 0.2f, velocity[i].z * 0.35f);
                    spin[i] *= 0.3f;
                }
                t.SetPositionAndRotation(p, t.rotation * Quaternion.Euler(spin[i] * dt));
            }
        }

        void OnDestroy() => Live--;
    }

    /// <summary>The parked cars' sounds, made here at first use (no recordings, so nothing to licence): a window going and the alarm's horn.</summary>
    public static class ParkedCarSounds
    {
        const int Rate = 44100;
        static AudioClip glass, horn;

        /// <summary>A crack, then the falling tinkle of pieces: decaying high-passed noise with short ringing pings (about 0.9 s).</summary>
        public static AudioClip Glass => glass != null ? glass : glass = MakeGlass();
        /// <summary>One horn blast's tone: two detuned square-ish tones (about 420 and 520 Hz), a loopable 0.5 s.</summary>
        public static AudioClip Horn => horn != null ? horn : horn = MakeHorn();

        public static void Play(AudioClip clip, Vector3 at, float volume)
        {
            if (clip == null) return;
            var go = new GameObject("Sound " + clip.name);
            go.transform.position = at;
            var s = OpenCity.Audio.AudioMix.Route(go.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Sfx);
            s.clip = clip;
            s.spatialBlend = 1f;
            s.minDistance = 4f;
            s.maxDistance = 60f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.dopplerLevel = 0f;
            s.volume = volume;
            s.Play();
            UnityEngine.Object.Destroy(go, clip.length + 0.1f);
        }

        static AudioClip MakeGlass()
        {
            int n = (int)(Rate * 0.9f);
            var data = new float[n];
            var rng = new System.Random(1807);
            float prev = 0f;
            // the crack
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float noise = (float)rng.NextDouble() * 2f - 1f;
                float hp = noise - prev; prev = noise; // a crude high-pass: glass is bright
                data[i] = hp * 0.7f * Mathf.Exp(-t * 18f) + noise * 0.25f * Mathf.Exp(-t * 40f);
            }
            // the pieces: short decaying pings at random high pitches, thinning out
            for (int k = 0; k < 46; k++)
            {
                float start = 0.02f + Mathf.Pow((float)rng.NextDouble(), 1.6f) * 0.75f;
                float f = 2600f + (float)rng.NextDouble() * 4200f;
                float amp = 0.22f * (1f - start) * (0.4f + 0.6f * (float)rng.NextDouble());
                int i0 = (int)(start * Rate), len = (int)(0.06f * Rate);
                for (int i = 0; i < len && i0 + i < n; i++)
                {
                    float t = i / (float)Rate;
                    data[i0 + i] += amp * Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * 70f);
                }
            }
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(data[i], -1f, 1f);
            var clip = AudioClip.Create("glass-break", n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static AudioClip MakeHorn()
        {
            // whole cycles of both tones in 0.5 s so the loop has no click: 420 and 520 Hz
            int n = Rate / 2;
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float a = Mathf.Sin(2f * Mathf.PI * 420f * t), b = Mathf.Sin(2f * Mathf.PI * 520f * t);
                // soft-clipped: a horn's buzz without a square wave's harshness
                data[i] = (float)Math.Tanh(2.2f * (a + b)) * 0.45f;
            }
            var clip = AudioClip.Create("car-alarm-horn", n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
