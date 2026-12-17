using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.Crowd;
using GameSystems.PlayerState;
using GameSystems.Police;
using GameSystems.Wanted;
using OpenCity.City;
using OpenCity.Crowd;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;
using TrafficCar = GameSystems.Traffic.TrafficCar;
using CarCatalog = OpenCity.Traffic.CarCatalog;

namespace OpenCity.Session
{
    /// <summary>
    /// The police (BACKLOG 19-21) on the session's traffic: <see cref="PoliceForce"/> (GameSystems.Police) runs the cars, this draws
    /// what it decides. Patrol cars drive in the traffic (the Halden SUV in the city police's navy, light bar dark); at one star and up a
    /// unit drives to where the player was last seen with the bar flashing and the siren on, runs red lights, and the civilians pull
    /// over; once there an officer gets out and runs at the player (4.3 m/s) and arrests him on foot, or at the door of a car stopped
    /// (under 1.2 m/s). A unit closing in drives the roads to the player (any lane, either way, round what is in the way) and pulls up
    /// 10-20 m short; its officer finds his way on foot (<see cref="OfficerNav"/>: never through a building or a car). Busted: pulled out
    /// of the car (the car exit), $150 bail from the cash (what there is), 1.9 s of "BUSTED", a short fade to black, then the pavement
    /// outside the police station (<see cref="PoliceStation"/>, from the city export) facing the street, the stars gone and every unit
    /// back on patrol. The units are the wanted level's eyes
    /// (<see cref="CrimeReporter.Units"/>): out of their sight long enough, the stars cool and the units go back on patrol. Siren and
    /// scanner chirps are synthesised (no files) and come from the unit (3D, gone by 120 m); automated runs are muted as a whole.
    /// Officers shooting back is BACKLOG 22. Lane police-perception: the police know only what they see and hear (PoliceHost.Search.cs).
    /// </summary>
    public sealed partial class PoliceHost : MonoBehaviour
    {
        /// <summary>Where the busted player stands again: outside the police station's door, facing the street (JS frame).</summary>
        public static PoliceStation Station => PoliceStation.Current;
        /// <summary>The busted fade: to black (s), held black (s), and back (s).</summary>
        public const float FadeOut = 0.35f, FadeHold = 0.2f, FadeIn = 0.55f;
        /// <summary>The banner stays up this long after the respawn (s).</summary>
        public const float BannerAfter = 1.4f;
        /// <summary>An officer this far from the player gives up and goes (his car may drive again).</summary>
        public const float OfficerGiveUp = 150f;
        /// <summary>The officer stops this short of the player on foot, and of a seated player (at the car door).</summary>
        public const float StopShort = 1.05f, StopShortOfCar = 1.7f;
        /// <summary>The mean gap of the scanner's chatter while a unit responds (s).</summary>
        public const float ScannerEvery = 6f;

        public TrafficRunner Runner;
        public CrimeReporter Crime;
        public PlayerMotor Motor;
        public CarEntry Entry;
        public Wallet Wallet;
        /// <summary>The crowd lends officer bodies in police uniform; without it (tests) an officer is a capsule.</summary>
        public Func<CrowdDirector> Crowd;
        /// <summary>The ground under a JS point (engine position); null: the officer's own ray down.</summary>
        public Func<double, double, Vector3> Ground;
        /// <summary>The controls off and on (the session's Hold) while the player is busted.</summary>
        public Action<bool> Hold;
        public string Tier = "HIGH";

        public PoliceForce Force { get; private set; }
        public bool SirenPlaying => siren != null && siren.isPlaying;
        public AudioSource Siren => siren;
        public int Busts { get; private set; }
        public int LastBail { get; private set; }
        public bool Busting { get; private set; }
        /// <summary>The busted screen's line ("BUSTED · Bail $150"), empty when none.</summary>
        public string Banner { get; private set; } = "";
        public int Dispatches { get; private set; }
        public int Deployed { get; private set; }
        public int Chirps { get; private set; }
        /// <summary>The busted fade, 0 (none) to 1 (black): the session's overlay shows it.</summary>
        public float Fade { get; private set; }
        public event Action<int> Busted;

        public sealed partial class Officer
        {
            public int Id;
            public PoliceUnit Unit;
            public GameObject Body;
            public Animator Anim;
            public Vector3 At;
            public float Yaw;
            public OfficerNav Nav;
        }

        public readonly List<Officer> Officers = new List<Officer>();

        static readonly int SpeedId = Animator.StringToHash("Speed");
        readonly List<Officer> chasing = new List<Officer>();
        AudioSource siren, scanner;
        AudioClip sirenClip, chirpClip;
        int officers;
        float nextChirp, bannerUntil;
        Vector3 lastSirenAt;
        bool sirenHad;

        /// <summary>Starts the force on the runner's traffic (call once the traffic runs).</summary>
        public void Begin()
        {
            Force = new PoliceForce(Runner.Traffic, DispatchWindow.RealCity, 11) { ModelId = CarCatalog.Models[CarCatalog.PoliceModel], Avoid = InView };
            Force.Sees = (ax, az, bx, bz) => Crime == null || Crime.LineOfSight(Engine(ax, az) + Vector3.up * 1.4f, Engine(bx, bz) + Vector3.up * 1.2f);
            Force.Dispatched += u => { Dispatches++; Chirp(u, 3); Debug.Log(FormattableString.Invariant($"[police] {u.Id} dispatched ({Crime?.Stars} star(s), {Force.Responding} responding)")); };
            Force.Arrived += u => { Chirp(u, 2); Debug.Log($"[police] {u.Id} arrived"); };
            Force.Deploy += OnDeploy;
            Force.Released += u => Dismiss(u);
            Force.Lost += u => Dismiss(u);
            BeginSearch();
            siren = Source("Siren", 1.1f);
            sirenClip = SirenClip();
            siren.clip = sirenClip;
            siren.loop = true;
            scanner = Source("Scanner", 0.35f);
            chirpClip = ChirpClip();
        }

        AudioSource Source(string name, float volume)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var a = go.AddComponent<AudioSource>();
            a.playOnAwake = false;
            a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Linear;
            a.minDistance = 6f;
            a.maxDistance = (float)PoliceRules.SirenRange;
            a.dopplerLevel = 0f; // the doppler is the browser's, in the pitch
            a.volume = volume;
            return a;
        }

        // ---- every frame -----------------------------------------------------------------------------------------------------------

        void Update()
        {
            if (Force == null || Runner == null || Runner.Traffic == null || Motor == null || Crime == null) return;
            var player = CrimeReporter.Js(Motor.transform.position);
            var q = WantedQuality.Of(Tier);
            int stars = Busting ? 0 : Crime.Stars;
            var car = Entry != null && Entry.State == CarEntry.Phase.Seated ? Entry.Car : null;
            double speed = car != null && car.Rig != null ? car.Rig.Body.linearVelocity.magnitude : Motor.PlanarSpeed;
            var s = new PoliceSituation
            {
                Stars = stars, Cooling = Crime.State == WantedState.Cooling, Pursuit = Crime.State == WantedState.Pursuit,
                PlayerX = player.X, PlayerZ = player.Z, PlayerY = player.Y, Driving = car != null, PlayerSpeed = speed,
                ObserverX = player.X, ObserverZ = player.Z,
                MaxUnits = WantedQuality.PlayerDemand(stars, q.Units), MaxOfficers = Math.Max(1, q.Officers), Patrols = Math.Max(1, q.Units / 2),
                Despawn = Runner.Config.Outer + 30,
            };
            if (stars > 0 && Crime.Level.TryLastSeen(out var seen))
            {
                s.HasTarget = true;
                s.TargetX = seen.X; s.TargetZ = seen.Z; s.TargetY = seen.Y;
                double? heading = Crime.Level.Heading;
                if (heading.HasValue) { s.HeadingX = Math.Sin(heading.Value); s.HeadingZ = Math.Cos(heading.Value); }
            }
            Know(ref s, stars);
            Force.Update(s);
            Eyes();
            Chase(stars, car != null, speed);
            Sound();
            if (!Busting && bannerUntil > 0f && Time.time >= bannerUntil) { Banner = ""; bannerUntil = 0f; }
        }

        /// <summary>The units and the officers on foot are the wanted level's eyes.</summary>
        void Eyes()
        {
            Crime.Units.Clear();
            foreach (var u in Force.Units)
            {
                var c = Force.Car(u);
                if (c == null) continue;
                Crime.Units.Add(new WantedUnit(u.Id, new WantedPoint(c.Pose.X, c.Pose.HasY ? c.Pose.Y : 0, c.Pose.Z), tag: u));
            }
            foreach (var o in Officers) Crime.Units.Add(new WantedUnit("officer-" + o.Id, CrimeReporter.Js(o.At), tag: o));
        }

        // ---- officers --------------------------------------------------------------------------------------------------------------

        void OnDeploy(PoliceUnit unit, double x, double z, double yaw)
        {
            var c = Force.Car(unit);
            Vector3 at = Engine(x, z, c != null && c.Pose.HasY ? c.Pose.Y : (double?)null);
            var o = PutOut(unit, at, OpenCity.CityData.CityPlacement.YawDegrees(yaw));
            Debug.Log(FormattableString.Invariant($"[police] officer {o.Id} out of {unit?.Id} at JS ({x:0.0}, {z:0.0})"));
        }

        /// <summary>An officer on foot at <paramref name="at"/> (engine; out of any wall he would stand in), for <paramref name="unit"/>.</summary>
        public Officer PutOut(PoliceUnit unit, Vector3 at, float yawDegrees)
        {
            at = Clear(Grounded(at));
            int n = ++officers;
            var o = new Officer
            {
                Id = n, Unit = unit, At = at, Yaw = yawDegrees,
                Nav = new OfficerNav(() => Force?.Paths, () => Runner != null && Runner.Traffic != null ? Runner.Traffic.Cars : null),
            };
            o.Body = Body(n, out o.Anim);
            o.Body.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, o.Yaw, 0f));
            Officers.Add(o);
            Deployed++;
            return o;
        }

        /// <summary>The nearest spot within 4 m where an officer's capsule fits (the door side of a car parked against a wall).</summary>
        Vector3 Clear(Vector3 at)
        {
            if (OfficerNav.Free(at)) return at;
            for (float r = 0.5f; r <= 4f; r += 0.5f)
                for (int k = 0; k < 12; k++)
                {
                    float a = k * Mathf.PI / 6f;
                    Vector3 p = Grounded(at + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r);
                    if (OfficerNav.Free(p)) return p;
                }
            return at;
        }

        GameObject Body(int n, out Animator anim)
        {
            anim = null;
            var crowd = Crowd?.Invoke();
            if (crowd != null && crowd.Rigs != null && crowd.Rigs.Ready)
            {
                int cast = (int)((uint)(n * 2246822519u) % CrowdRigs.Casts);
                var look = Looks.LookFor("officer-" + n, 0, Looks.PedestrianCast[cast], crowd.seed, "police");
                var body = crowd.Extra("Officer " + n, cast, look);
                if (body != null)
                {
                    // never under his own ray to the ground, nor in a line of sight
                    foreach (var c in body.GetComponentsInChildren<Collider>(true)) c.gameObject.layer = 2;
                    anim = body.Animator;
                    if (anim != null && !HasFloat(anim, SpeedId)) anim = null;
                    return body.gameObject;
                }
            }
            var stand = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            stand.name = "Officer " + n;
            Destroy(stand.GetComponent<Collider>());
            var shape = new GameObject("Officer " + n + " (stand-in)");
            stand.transform.SetParent(shape.transform, false);
            stand.transform.localPosition = Vector3.up * 0.9f;
            stand.transform.localScale = new Vector3(0.5f, 0.9f, 0.5f);
            return shape;
        }

        static bool HasFloat(Animator a, int id)
        {
            foreach (var p in a.parameters) if (p.nameHash == id && p.type == AnimatorControllerParameterType.Float) return true;
            return false;
        }

        void Chase(int stars, bool driving, double speed)
        {
            float dt = Time.deltaTime;
            Vector3 me = Motor.transform.position;
            // a snapshot: a dismissal (or a bust's first frame) may change the list while it is gone through
            chasing.Clear();
            chasing.AddRange(Officers);
            foreach (var o in chasing)
            {
                if (!Officers.Contains(o)) continue;
                if (o.Body == null) { Officers.Remove(o); continue; }
                Vector3 to = me - o.At;
                to.y = 0f;
                float d = to.magnitude;
                if (d > OfficerGiveUp) { Dismiss(o); continue; }
                if (Searching(o, dt)) continue;
                float stop = driving ? StopShortOfCar : StopShort, moved = 0f;
                Vector3 heading = Vector3.zero;
                if (!Busting && d > stop && dt > 0f)
                {
                    float step = Mathf.Min((float)PoliceRules.OfficerSpeed * dt, d - stop);
                    Vector3 next = o.Nav != null ? o.Nav.Step(o.At, me, stop, step, Time.time, out heading) : o.At + to / d * step;
                    Vector3 flat = next - o.At;
                    flat.y = 0f;
                    moved = flat.magnitude;
                    if (moved > 0f) o.At = Grounded(next);
                }
                if (heading.sqrMagnitude > 0.01f && d > 3f) o.Yaw = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
                else if (d > 0.05f) o.Yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                o.Body.transform.SetPositionAndRotation(o.At, Quaternion.Euler(0f, o.Yaw, 0f));
                if (o.Anim != null) o.Anim.SetFloat(SpeedId, dt > 0f ? moved / dt : 0f);
                if (!Busting && PoliceRules.ArrestEligible(stars, d, driving, speed)) StartCoroutine(Bust(o));
            }
        }

        void Dismiss(PoliceUnit unit)
        {
            for (int i = Officers.Count - 1; i >= 0; i--) if (Officers[i].Unit == unit) Dismiss(Officers[i]);
        }

        void Dismiss(Officer o)
        {
            Officers.Remove(o);
            if (o.Body != null) Destroy(o.Body);
            if (Force != null && o.Unit != null && Force.Unit(o.Unit.Id) == o.Unit) Force.Recall(o.Unit);
        }

        // ---- busted ----------------------------------------------------------------------------------------------------------------

        IEnumerator Bust(Officer by)
        {
            Busting = true;
            Busts++;
            Debug.Log(FormattableString.Invariant($"[police] busted by officer {by.Id} at {Crime.Stars} star(s), {(Entry != null ? Entry.State.ToString() : "on foot")}"));
            Hold?.Invoke(true);
            if (Entry != null && Entry.State != CarEntry.Phase.OnFoot)
            {
                // pulled out: the car exit, once the car is still
                for (float until = Time.time + 6f; Entry.State != CarEntry.Phase.OnFoot && Time.time < until; )
                {
                    if (Entry.State == CarEntry.Phase.Seated) Entry.Press();
                    yield return null;
                }
                if (Entry.State != CarEntry.Phase.OnFoot) Entry.Cancel();
            }
            int bail = Wallet != null ? Wallet.Spend(PoliceRules.Bail, partial: true) : 0;
            LastBail = bail;
            Banner = "BUSTED · Bail $" + bail;
            Busted?.Invoke(bail);
            for (float t = 0f; t < PoliceRules.BustedSeconds - FadeOut; t += Time.deltaTime) yield return null;
            for (float t = 0f; t < FadeOut; t += Time.deltaTime) { Fade = Mathf.Clamp01(t / FadeOut); yield return null; }
            Fade = 1f;
            Crime.Level.Clear();
            Force.ReleaseAll();
            for (int i = Officers.Count - 1; i >= 0; i--) if (i < Officers.Count) Dismiss(Officers[i]);
            var st = Station;
            Vector3 station = Grounded(Engine(st.X, st.Z, st.Y));
            Motor.Teleport(station + Vector3.up * 0.05f, OpenCity.CityData.CityPlacement.YawDegrees(st.Yaw));
            Debug.Log(FormattableString.Invariant($"[police] bail ${bail}, back at the police station {st}"));
            bannerUntil = Time.time + BannerAfter + FadeHold + FadeIn;
            for (float t = 0f; t < FadeHold; t += Time.deltaTime) yield return null;
            for (float t = 0f; t < FadeIn; t += Time.deltaTime) { Fade = 1f - Mathf.Clamp01(t / FadeIn); yield return null; }
            Fade = 0f;
            Busting = false;
            Hold?.Invoke(false);
        }

        // ---- sound -----------------------------------------------------------------------------------------------------------------

        void Sound()
        {
            var unit = Force.SirenUnit;
            var c = unit != null ? Force.Car(unit) : null;
            if (c == null)
            {
                if (siren.isPlaying) siren.Stop();
                sirenHad = false;
                return;
            }
            Runner.EnginePose(c, out Vector3 p, out _);
            p += Vector3.up * 1.6f;
            float dt = Time.deltaTime;
            double radial = 0;
            if (sirenHad && dt > 0f)
            {
                Vector3 listener = Motor.transform.position;
                radial = ((p - listener).magnitude - (lastSirenAt - listener).magnitude) / dt;
            }
            siren.transform.position = p;
            siren.pitch = (float)(SirenSound.Sweep(Time.time) / 1.18 * SirenSound.Doppler(radial));
            if (!siren.isPlaying) siren.Play();
            lastSirenAt = p;
            sirenHad = true;
            if (Time.time >= nextChirp && Force.Responding > 0)
            {
                Chirp(unit, 1);
                nextChirp = Time.time + ScannerEvery * (0.6f + 0.8f * UnityEngine.Random.value);
            }
        }

        /// <summary>The scanner's short beeps from the unit's car (synthesised; the browser's spoken clips are not ported).</summary>
        void Chirp(PoliceUnit unit, int beeps)
        {
            var c = unit != null ? Force.Car(unit) : null;
            if (c == null || scanner == null) return;
            Runner.EnginePose(c, out Vector3 p, out _);
            scanner.transform.position = p + Vector3.up * 1.2f;
            for (int i = 0; i < beeps; i++) scanner.PlayOneShot(chirpClip);
            Chirps++;
            if (Time.time >= nextChirp) nextChirp = Time.time + ScannerEvery;
        }

        static AudioClip SirenClip()
        {
            const int rate = 24000;
            // one second of the tone: 640 and 1280 Hz are whole cycles in it, so it loops without a click
            var data = new float[rate];
            for (int i = 0; i < data.Length; i++) data[i] = (float)(SirenSound.Sample(i / (double)rate) * 0.42);
            var clip = AudioClip.Create("police-siren", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static AudioClip ChirpClip()
        {
            const int rate = 24000;
            // two short squelch beeps (1.9 and 1.45 kHz) with a little hiss between: a radio scanner
            int n = (int)(rate * 0.22);
            var data = new float[n];
            var noise = new System.Random(5);
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double tone = t < 0.07 ? Math.Sin(2 * Math.PI * 1900 * t) : t > 0.11 && t < 0.18 ? Math.Sin(2 * Math.PI * 1450 * t) : 0;
                double hiss = (noise.NextDouble() * 2 - 1) * 0.08;
                double env = Math.Min(1, Math.Min(t / 0.005, (0.22 - t) / 0.01));
                data[i] = (float)((tone * 0.5 + hiss) * Math.Max(0, env));
            }
            var clip = AudioClip.Create("police-scanner", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ---- frames ----------------------------------------------------------------------------------------------------------------

        static Vector3 Engine(double x, double z, double? y = null) => CrimeReporter.Engine(new WantedPoint(x, y ?? 0, z));

        Vector3 Grounded(Vector3 at)
        {
            const int mask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~(1 << 2);
            if (Physics.Raycast(at + Vector3.up * 2.5f, Vector3.down, out RaycastHit hit, 8f, mask, QueryTriggerInteraction.Ignore)) return hit.point;
            if (Ground != null)
            {
                var js = CrimeReporter.Js(at);
                return Ground(js.X, js.Z);
            }
            return at;
        }

        /// <summary>A police car does not appear in view: within 90 m and inside the camera's frame.</summary>
        bool InView(double x, double z)
        {
            var cam = Camera.main;
            if (cam == null) return false;
            Vector3 p = Engine(x, z) + Vector3.up;
            if ((p - cam.transform.position).sqrMagnitude > 90f * 90f) return false;
            Vector3 v = cam.WorldToViewportPoint(p);
            return v.z > 0f && v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f;
        }

        /// <summary>
        /// Every unit and officer gone and the wanted level cleared: before the host is switched off for a while (a smoke leg), so that no
        /// unit is left standing in the street, nor a patrol car driving on with nobody managing it (one went NaN on MINIMAL). The force
        /// notices its cars gone at its next Update and patrols again from there.
        /// </summary>
        public void StandDown()
        {
            Crime?.Level.Clear();
            Force?.ReleaseAll();
            for (int i = Officers.Count - 1; i >= 0; i--) Dismiss(Officers[i]);
            var traffic = Runner != null ? Runner.Traffic : null;
            if (Force != null && traffic != null)
                foreach (var unit in Force.Units) traffic.Remove(unit.Id, "stand-down");
        }

        /// <summary>Switched off (a smoke leg, a cutscene): the siren stops with it and starts again from the next Update.</summary>
        void OnDisable()
        {
            if (siren != null && siren.isPlaying) siren.Stop();
            sirenHad = false;
            // deactivated mid-bust: the coroutine is gone, so do not leave the screen black or the bust latched
            if (Busting && !gameObject.activeInHierarchy) { Fade = 0f; Busting = false; }
        }

        void OnDestroy()
        {
            Fade = 0f;
            foreach (var o in Officers) if (o.Body != null) Destroy(o.Body);
            Officers.Clear();
        }
    }
}
