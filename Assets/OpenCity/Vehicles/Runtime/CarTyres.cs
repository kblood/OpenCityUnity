using System.Collections.Generic;
using GameSystems.Vehicles;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Lane police-escalation (BACKLOG 40): a car's tyres taking damage. The vehicles kit had the states all along (TireModel: intact,
    /// punctured, flat, rim; the chassis solver already drives each tyre by its profile: less grip, a smaller radius, and rolling drag on
    /// that corner, so a flat pulls the car to its side); this wires the triggers in. A round that ends near a wheel punctures it
    /// (<see cref="Shot"/>): it goes down over the kit's 4 s and runs flat; a spike strip bursts it at once (<see cref="Spiked"/>); a flat
    /// driven on for 12 s wears to the rim. The tyre is drawn squashed to its radius, and a tyre on the rim scrapes (a synthesised grind, CC0,
    /// made here; a flat one flaps more quietly), louder with speed.
    /// </summary>
    public sealed class CarTyres
    {
        /// <summary>A round within this of a tyre's middle (times the tyre radius) hits it.</summary>
        public const double ShotReach = 1.15;
        /// <summary>Damage of one round (punctures) and of a spike strip (0.4 with a burst: flat at once).</summary>
        public const double ShotDamage = 0.3, SpikeDamage = 0.4;
        static readonly string[] Labels = { "FL", "FR", "RL", "RR" };

        readonly PlayerCar car;
        readonly Transform[] steer = new Transform[4];
        readonly Vector3[] rest = new Vector3[4];
        readonly List<TireEvent> events = new List<TireEvent>();
        AudioSource scrape;
        static AudioClip scrapeClip;

        public int Punctures { get; private set; }
        public int Bursts { get; private set; }
        public int Rims { get; private set; }
        /// <summary>The last tyre event ("vehicle:tire-flat" ...), its wheel and cause.</summary>
        public string LastEvent { get; private set; }
        public float ScrapeGain { get; private set; }

        public CarTyres(PlayerCar car)
        {
            this.car = car;
            var all = car.Model.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < 4; i++)
                foreach (var t in all)
                    if (t.name == "Steer_" + Labels[i]) { steer[i] = t; rest[i] = t.localScale; break; }
        }

        VehicleChassis Chassis => car.Rig != null ? car.Rig.Chassis : null;

        public TireCondition Condition(int wheel) => Chassis != null ? Chassis.Tires[wheel].Condition : TireCondition.Intact;
        public double Pressure(int wheel) => Chassis != null ? TireModel.Report(Chassis, wheel).Pressure : 1;
        public double RadiusScale(int wheel) => Chassis != null ? Chassis.TireProfiles[wheel].RadiusScale : 1;
        /// <summary>Tyres not intact.</summary>
        public int Damaged { get { int n = 0; for (int i = 0; i < 4; i++) if (Condition(i) != TireCondition.Intact) n++; return n; } }

        /// <summary>Where a wheel touches the road (engine): under its hub.</summary>
        public Vector3 Contact(int wheel)
        {
            var t = car.Rig.Tuning;
            if (steer[wheel] != null) return steer[wheel].position - car.Model.up * (float)(t.RadiusM * RadiusScale(wheel));
            float x = (float)(t.TrackM / 2) * (wheel % 2 == 0 ? 1f : -1f), z = (float)(t.WheelbaseM / 2) * (wheel < 2 ? 1f : -1f);
            return car.Model.TransformPoint(new Vector3(x, 0f, z));
        }

        /// <summary>A wheel's hub (engine).</summary>
        public Vector3 Hub(int wheel) => steer[wheel] != null ? steer[wheel].position : Contact(wheel) + car.Model.up * (float)car.Rig.Tuning.RadiusM;

        /// <summary>A round ended at <paramref name="point"/> (engine): the tyre there, if any, is punctured. The wheel hit, or -1.</summary>
        public int Shot(Vector3 point)
        {
            var c = Chassis;
            if (c == null) return -1;
            int wheel = -1;
            float best = (float)(c.Tuning.RadiusM * ShotReach);
            for (int i = 0; i < 4; i++)
            {
                if (c.Tires[i].Condition == TireCondition.Detached) continue;
                float d = Vector3.Distance(point, Hub(i));
                if (d <= best) { best = d; wheel = i; }
            }
            if (wheel < 0) return -1;
            Hit(wheel, new TireHit { Amount = ShotDamage, Burst = false, Cause = "shot" });
            return wheel;
        }

        /// <summary>
        /// The first tyre a round from <paramref name="from"/> along <paramref name="dir"/> (unit) passes through before
        /// <paramref name="reach"/> m: its wheel and the distance there, or -1. The car has no wheel colliders (its chassis boxes sit above
        /// the wheels), so a round aimed at a tyre ends on the road behind it; the ray, not the end point, says what it went through.
        /// </summary>
        public int OnRay(Vector3 from, Vector3 dir, float reach, out float at)
        {
            at = reach;
            var c = Chassis;
            if (c == null) return -1;
            int wheel = -1;
            float radius = (float)(c.Tuning.RadiusM * ShotReach);
            for (int i = 0; i < 4; i++)
            {
                if (c.Tires[i].Condition == TireCondition.Detached) continue;
                Vector3 hub = Hub(i);
                float along = Vector3.Dot(hub - from, dir);
                if (along <= 0f || along > at) continue;
                if ((from + dir * along - hub).sqrMagnitude > radius * radius) continue;
                wheel = i;
                at = along;
            }
            return wheel;
        }

        /// <summary>A round along a ray (<see cref="OnRay"/>) punctures the tyre it passes through. The wheel hit, or -1.</summary>
        public int ShotAlong(Vector3 from, Vector3 dir, float reach, string cause = "shot")
        {
            int wheel = OnRay(from, dir, reach, out _);
            if (wheel >= 0) Hit(wheel, new TireHit { Amount = ShotDamage, Burst = false, Cause = cause });
            return wheel;
        }

        /// <summary>A spike strip under <paramref name="wheel"/>: burst, flat at once.</summary>
        public void Spiked(int wheel) => Hit(wheel, new TireHit { Amount = SpikeDamage, Burst = true, Cause = "spikes" });

        public void Hit(int wheel, TireHit hit)
        {
            var c = Chassis;
            if (c == null || wheel < 0 || wheel > 3) return;
            events.Clear();
            TireModel.ApplyDamage(c, wheel, hit, events);
            Note();
        }

        /// <summary>One solver tick: punctured tyres go down, flat ones driven on wear to the rim.</summary>
        public void Tick(double dt)
        {
            var c = Chassis;
            if (c == null || !c.ActiveTires) return;
            events.Clear();
            TireModel.Advance(c, dt, events);
            if (events.Count > 0) Note();
        }

        void Note()
        {
            foreach (var e in events)
            {
                if (e.Name == "vehicle:tire-punctured") Punctures++;
                else if (e.Name == "vehicle:tire-flat" && e.Cause != "deflation") Bursts++;
                else if (e.Name == "vehicle:tire-rim") Rims++;
                LastEvent = e.Name;
                Debug.Log($"[tyres] {car.Data.Id}: {Labels[e.Wheel]} {e.Name.Substring(13)} ({e.Cause})");
            }
            events.Clear();
        }

        /// <summary>After the wheels are posed: each tyre squashed to its radius, and the scrape of the rims and flaps of the flats.</summary>
        public void Frame(float dt)
        {
            var c = Chassis;
            if (c == null) return;
            int rims = 0, flats = 0;
            for (int i = 0; i < 4; i++)
            {
                var state = c.Tires[i].Condition;
                if (state == TireCondition.Rim) rims++;
                else if (state == TireCondition.Flat || state == TireCondition.Punctured) flats++;
                if (steer[i] == null) continue;
                float squash = (float)c.TireProfiles[i].RadiusScale;
                steer[i].localScale = new Vector3(rest[i].x, rest[i].y * squash, rest[i].z);
            }
            float speed = car.Rig.Body != null ? car.Rig.Body.linearVelocity.magnitude : 0f;
            float want = (rims + flats * 0.3f) * Mathf.Clamp01(speed / 9f) * 0.5f;
            ScrapeGain = Mathf.MoveTowards(ScrapeGain, Mathf.Min(1f, want), dt * 3f);
            if (ScrapeGain <= 0.001f)
            {
                if (scrape != null && scrape.isPlaying) scrape.Stop();
                return;
            }
            if (scrape == null) scrape = Source(car.Model.gameObject);
            scrape.volume = ScrapeGain;
            // a rim grinds higher with speed; a flat thumps at the wheel's turn
            scrape.pitch = Mathf.Clamp(0.55f + speed / 22f, 0.5f, 1.8f) * (rims > 0 ? 1f : 0.6f);
            if (!scrape.isPlaying) scrape.Play();
        }

        /// <summary>Four new tyres (a garage, or the smoke after its leg).</summary>
        public void Repair()
        {
            var c = Chassis;
            if (c == null) return;
            TireModel.SetTires(c, TireModel.NewTires());
            c.ResampleTires = true;
            for (int i = 0; i < 4; i++) if (steer[i] != null) steer[i].localScale = rest[i];
            Silence();
        }

        public void Silence()
        {
            if (scrape != null && scrape.isPlaying) scrape.Stop();
            ScrapeGain = 0f;
        }

        static AudioSource Source(GameObject on)
        {
            var go = new GameObject("Tyre scrape");
            go.transform.SetParent(on.transform, false);
            go.transform.localPosition = new Vector3(0f, 0.3f, 0f);
            var a = OpenCity.Audio.AudioMix.Route(go.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Vehicles);
            a.playOnAwake = false;
            a.loop = true;
            a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Linear;
            a.minDistance = 4f;
            a.maxDistance = 60f;
            a.dopplerLevel = 0f;
            if (scrapeClip == null) scrapeClip = ScrapeClip(); // never ??=: a destroyed clip is not null to it
            a.clip = scrapeClip;
            return a;
        }

        /// <summary>A metal rim dragged on asphalt (CC0, made here): rough noise through a few ringing bands, roughened at the wheel's turn.</summary>
        public static AudioClip ScrapeClip()
        {
            const int rate = 22050;
            int n = rate; // one second, looped
            var data = new float[n];
            var rng = new System.Random(40);
            // two-pole resonators at a few metal partials, driven by noise
            double[] freq = { 620, 1430, 2870, 4100 }, gain = { 0.5, 0.35, 0.22, 0.12 };
            var y1 = new double[freq.Length];
            var y2 = new double[freq.Length];
            double low = 0;
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double noise = rng.NextDouble() * 2 - 1;
                low += (noise - low) * 0.08;
                double sum = low * 0.6;
                for (int k = 0; k < freq.Length; k++)
                {
                    double r = 0.995, w = 2 * System.Math.PI * freq[k] / rate;
                    double y = noise * (1 - r) + 2 * r * System.Math.Cos(w) * y1[k] - r * r * y2[k];
                    y2[k] = y1[k]; y1[k] = y;
                    sum += y * gain[k] * 8;
                }
                // the rim's turn: 7 bumps a second (a whole number in the loop, so it joins without a click)
                double bump = 0.65 + 0.35 * System.Math.Pow(0.5 + 0.5 * System.Math.Sin(2 * System.Math.PI * 7 * t), 3);
                double edge = System.Math.Min(1, System.Math.Min(t / 0.01, (1 - t) / 0.01));
                data[i] = (float)System.Math.Max(-1, System.Math.Min(1, sum * bump * 0.45 * (0.85 + 0.15 * edge)));
            }
            var clip = AudioClip.Create("tyre-rim-scrape", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
