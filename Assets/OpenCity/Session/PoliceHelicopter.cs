using System;
using GameSystems.Police;
using GameSystems.Wanted;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane police-escalation (BACKLOG 58): the police helicopter at five stars. The flight and the light are GameSystems.Police
    /// <see cref="HeliPilot"/>: it comes in from 260 m off, circles where the police believe the player is (the perception's
    /// <see cref="PolicePerception.KnownPosition"/>, never his true place) at 46 m, holds its spotlight on that place while one of them
    /// has him and sweeps round it while not, and leaves 8 s after the stars fall under four. Whoever stands in the beam is lit: the
    /// helicopter (an all-round air eye of the perception, 140 m) and any officer or unit that sees him there identifies him at once
    /// (<see cref="Suspicion.Lit"/>). Drawn here: an original small helicopter of boxes (navy, a white band, no real markings), a four-bladed
    /// main rotor (<see cref="HeliRotor"/>) and a tail rotor that turn, a spot light and a soft cone of light; the spot casts a shadow on HIGH only (MINIMAL: none, and no cone
    /// sides beyond 16). The rotor's beat is synthesised (CC0, made here); automated runs are muted as a whole.
    /// </summary>
    public sealed class PoliceHelicopter : MonoBehaviour
    {
        public PoliceHost Police;
        public CrimeReporter Crime;
        public PolicePerception Perception;
        public PlayerMotor Motor;
        public string Tier = "HIGH";
        /// <summary>The stars that call it (tests and the smoke may lower it).</summary>
        public int FromStars = HeliRules.FromStars;

        public HeliPilot Pilot { get; private set; }
        /// <summary>It is up (arriving, overhead or leaving).</summary>
        public bool Flying => Pilot != null && Pilot.Phase != HeliPhase.Gone;
        /// <summary>The player stands in the beam with a clear line from the helicopter to him.</summary>
        public bool Lit { get; private set; }
        /// <summary>The helicopter (engine), its heading (JS radians), where the beam meets the ground (engine).</summary>
        public Vector3 At { get; private set; }
        public double Yaw => Pilot != null ? Pilot.Yaw : 0;
        public Vector3 BeamPoint { get; private set; }
        public int Calls { get; private set; }
        public float LitSeconds { get; private set; }
        public Transform Model => model != null ? model.transform : null;
        public Light Spot => spot;

        GameObject model;
        Transform rotor, tail, lamp, cone;
        Light spot;
        AudioSource beat;
        static AudioClip beatClip;
        float lineAt = -1f;
        bool line;
        double heightJs = double.NaN, groundJs;

        void Update()
        {
            if (Crime == null || Motor == null) return;
            float dt = Time.deltaTime;
            int stars = Police != null && Police.Busting ? 0 : Crime.Stars;
            Vector3 target;
            bool known = Perception != null ? Perception.KnownPosition(out target) : stars > 0 & Crime.LastSeenEngine(out target);
            var js = CrimeReporter.Js(target);
            if (Pilot == null)
            {
                Lit = false;
                if (stars < FromStars || !known) return;
                Call(js);
            }
            bool seen = Crime.Level.Identified;
            if (known) groundJs = js.Y;
            Pilot.Step(dt, Time.time, stars, known, js.X, js.Z, seen);
            if (Pilot.Phase == HeliPhase.Gone) { Dismiss(); return; }
            Pose(dt);
            Beam();
            var me = CrimeReporter.Js(Motor.transform.position);
            Lit = Pilot.InBeam(me.X, me.Z) && Clear();
            if (Lit) LitSeconds += dt;
        }

        /// <summary>The quality tier: only HIGH gives the searchlight a shadow.</summary>
        public void SetTier(string tier)
        {
            Tier = tier ?? "HIGH";
            if (spot != null) spot.shadows = string.Equals(Tier, "HIGH", StringComparison.OrdinalIgnoreCase) ? LightShadows.Hard : LightShadows.None;
            if (model == null) return;
            // the body's shadows and the cone's sides follow the tier too
            bool shadows = !string.Equals(Tier, "MINIMAL", StringComparison.OrdinalIgnoreCase);
            foreach (var r in body) if (r != null) r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            if (cone != null) cone.GetComponent<MeshFilter>().sharedMesh = Cone(Tier);
        }

        static Mesh coneLow, coneHigh;

        /// <summary>The cone of light: 12 sides on MINIMAL, 20 above (one mesh each, made again after a play session destroyed it).</summary>
        static Mesh Cone(string tier)
        {
            if (string.Equals(tier, "MINIMAL", StringComparison.OrdinalIgnoreCase))
            {
                if (coneLow == null) coneLow = ConeMesh(12);
                return coneLow;
            }
            if (coneHigh == null) coneHigh = ConeMesh(20);
            return coneHigh;
        }

        /// <summary>Called in now (the smoke and the tests): from <paramref name="from"/> m off instead of 260.</summary>
        public void Call(WantedPoint target, double from = HeliRules.ArriveFrom)
        {
            if (Pilot != null) return;
            double bearing = UnityEngine.Random.value * Math.PI * 2;
            Pilot = HeliPilot.Arrive(target.X, target.Z, bearing);
            if (from != HeliRules.ArriveFrom)
            {
                Pilot.X = target.X + Math.Sin(bearing) * from;
                Pilot.Z = target.Z + Math.Cos(bearing) * from;
                Pilot.BeamX = Pilot.X; Pilot.BeamZ = Pilot.Z;
            }
            groundJs = target.Y;
            heightJs = target.Y + HeliRules.Altitude;
            Build();
            Calls++;
            Debug.Log(FormattableString.Invariant($"[police] helicopter called ({Crime?.Stars} star(s)), {from:0} m out, to ({target.X:0.0}, {target.Z:0.0})"));
        }

        /// <summary>Gone at once (stand down, the session's end).</summary>
        public void Dismiss()
        {
            if (Pilot != null) Debug.Log("[police] helicopter gone");
            Pilot = null;
            Lit = false;
            if (model != null) Destroy(model);
            model = null;
        }

        void OnDisable()
        {
            if (beat != null && beat.isPlaying) beat.Stop();
        }

        void OnEnable()
        {
            if (beat != null && Pilot != null) beat.Play();
        }

        void OnDestroy() => Dismiss();

        /// <summary>At its height over the ground where they believe he is (eased, so a kerb does not jolt it), nose into the flight, tilted with its speed.</summary>
        void Pose(float dt)
        {
            double wantJs = groundJs + HeliRules.Altitude;
            heightJs = double.IsNaN(heightJs) ? wantJs : heightJs + Math.Max(-3 * dt, Math.Min(3 * dt, wantJs - heightJs));
            At = CrimeReporter.Engine(new WantedPoint(Pilot.X, heightJs, Pilot.Z));
            float pitch = Mathf.Clamp((float)Pilot.Speed * 0.45f, 0f, 12f);
            model.transform.SetPositionAndRotation(At, Quaternion.Euler(pitch, OpenCity.CityData.CityPlacement.YawDegrees(Pilot.Yaw), 0f));
            rotor.Rotate(0f, 1150f * dt, 0f, Space.Self);
            tail.Rotate(1700f * dt, 0f, 0f, Space.Self);
        }

        /// <summary>The spot light and the cone from the lamp to where the beam meets the ground.</summary>
        void Beam()
        {
            var beamJs = new WantedPoint(Pilot.BeamX, heightJs - HeliRules.Altitude, Pilot.BeamZ);
            Vector3 aim = CrimeReporter.Engine(beamJs);
            Vector3 from = lamp.position;
            if (Physics.Raycast(new Vector3(aim.x, from.y, aim.z), Vector3.down, out var hit, (float)HeliRules.Altitude + 40f, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore))
                aim = hit.point;
            BeamPoint = aim;
            Vector3 d = aim - from;
            float length = d.magnitude;
            if (length < 1f) return;
            var look = Quaternion.LookRotation(d / length);
            float radius = (float)HeliRules.BeamRadius;
            spot.transform.SetPositionAndRotation(from, look);
            spot.spotAngle = Mathf.Clamp(2f * Mathf.Atan(radius * 1.25f / length) * Mathf.Rad2Deg, 4f, 40f);
            spot.innerSpotAngle = spot.spotAngle * 0.6f;
            spot.range = length + 25f;
            bool on = Pilot.Phase != HeliPhase.Leaving;
            spot.enabled = on;
            cone.gameObject.SetActive(on);
            cone.SetPositionAndRotation(from, look);
            cone.localScale = new Vector3(radius, radius, length);
        }

        /// <summary>A clear line from the helicopter to his chest (looked at again every 0.2 s): a roof between hides him.</summary>
        bool Clear()
        {
            if (Time.time < lineAt) return line;
            lineAt = Time.time + 0.2f;
            line = Crime.LineOfSight(lamp.position + Vector3.down * 1.5f, Motor.transform.position + Vector3.up * 1.2f);
            return line;
        }

        // ---- the model -----------------------------------------------------------------------------------------------------------

        void Build()
        {
            if (model != null) Destroy(model);
            body.Clear();
            model = new GameObject("Police helicopter");
            Color navy = new Color(0.10f, 0.15f, 0.26f), white = new Color(0.92f, 0.93f, 0.95f), glass = new Color(0.08f, 0.11f, 0.14f), dark = new Color(0.12f, 0.12f, 0.13f);
            bool shadows = !string.Equals(Tier, "MINIMAL", StringComparison.OrdinalIgnoreCase);
            Part(PrimitiveType.Sphere, new Vector3(0f, 0f, 0.4f), new Vector3(2.3f, 2.2f, 4.4f), navy, 0.5f, shadows, null, true);        // the cabin
            Part(PrimitiveType.Sphere, new Vector3(0f, 0.15f, 1.6f), new Vector3(1.9f, 1.5f, 2.2f), glass, 0.92f, shadows, null, true);   // the canopy
            Part(PrimitiveType.Cube, new Vector3(0f, -0.15f, 0.2f), new Vector3(2.32f, 0.32f, 3.0f), white, 0.4f, shadows, null, true);   // the band
            Part(PrimitiveType.Cube, new Vector3(0f, 0.35f, -3.6f), new Vector3(0.36f, 0.42f, 4.6f), navy, 0.5f, shadows, null, true);    // the boom
            Part(PrimitiveType.Cube, new Vector3(0f, 1.05f, -5.75f), new Vector3(0.14f, 1.5f, 0.9f), navy, 0.5f, shadows, null, true);    // the fin
            Part(PrimitiveType.Cube, new Vector3(0f, 0.45f, -5.5f), new Vector3(1.6f, 0.08f, 0.5f), white, 0.4f, shadows, null, true);    // the tailplane
            Part(PrimitiveType.Cube, new Vector3(0f, 1.18f, 0.2f), new Vector3(0.7f, 0.45f, 1.1f), dark, 0.3f, shadows, null, true);      // the mast
            foreach (float side in new[] { -1f, 1f })
            {
                Part(PrimitiveType.Cube, new Vector3(side * 1.05f, -1.45f, 0.3f), new Vector3(0.1f, 0.1f, 3.6f), dark, 0.3f, shadows, null, true);  // a skid
                Part(PrimitiveType.Cube, new Vector3(side * 0.9f, -1.1f, 1.1f), new Vector3(0.08f, 0.7f, 0.08f), dark, 0.3f, shadows, null, true);  // struts
                Part(PrimitiveType.Cube, new Vector3(side * 0.9f, -1.1f, -0.5f), new Vector3(0.08f, 0.7f, 0.08f), dark, 0.3f, shadows, null, true);
            }
            rotor = new GameObject("Main rotor").transform;
            rotor.SetParent(model.transform, false);
            rotor.localPosition = new Vector3(0f, 1.48f, 0.2f);
            // four blades out from the hub at right angles (four bars through the hub at 45 degrees read as eight), 9.6 m across
            for (int i = 0; i < HeliRotor.Blades; i++)
            {
                HeliRotor.Blade(i, out Vector3 at, out Quaternion turn, out Vector3 size);
                var blade = Part(PrimitiveType.Cube, at, size, dark, 0.2f, false, rotor);
                blade.name = "Blade " + i;
                blade.transform.localRotation = turn;
            }
            // the hub over the blade roots: round, so it stays on the mast and needs no turning
            Part(PrimitiveType.Cylinder, rotor.localPosition, new Vector3(HeliRotor.HubRadius * 2f, 0.07f, HeliRotor.HubRadius * 2f), dark, 0.3f, false).name = "Rotor hub";
            tail = new GameObject("Tail rotor").transform;
            tail.SetParent(model.transform, false);
            tail.localPosition = new Vector3(0.2f, 1.0f, -5.85f);
            for (int i = 0; i < 2; i++)
            {
                var blade = Part(PrimitiveType.Cube, Vector3.zero, new Vector3(0.04f, 1.6f, 0.14f), dark, 0.2f, false, tail);
                blade.transform.localRotation = Quaternion.Euler(i * 90f, 0f, 0f);
            }
            // the searchlight under the nose
            var housing = Part(PrimitiveType.Cylinder, new Vector3(0f, -1.0f, 1.9f), new Vector3(0.45f, 0.18f, 0.45f), dark, 0.6f, false);
            lamp = housing.transform;
            var glow = Part(PrimitiveType.Sphere, new Vector3(0f, -1.12f, 1.9f), new Vector3(0.36f, 0.14f, 0.36f), Color.white, 0.9f, false);
            glow.GetComponent<Renderer>().sharedMaterial = Glow();
            spot = new GameObject("Searchlight").AddComponent<Light>();
            spot.transform.SetParent(model.transform, false);
            spot.type = LightType.Spot;
            spot.color = new Color(1f, 0.97f, 0.88f);
            spot.intensity = 90f;
            spot.range = 90f;
            spot.renderMode = LightRenderMode.ForcePixel;
            // the cost by tier: only HIGH gives the light a shadow
            spot.shadows = string.Equals(Tier, "HIGH", StringComparison.OrdinalIgnoreCase) ? LightShadows.Hard : LightShadows.None;
            var c = new GameObject("Beam cone");
            c.transform.SetParent(model.transform, false);
            c.AddComponent<MeshFilter>().sharedMesh = Cone(Tier);
            var cr = c.AddComponent<MeshRenderer>();
            cr.sharedMaterial = BeamMaterial();
            cr.shadowCastingMode = ShadowCastingMode.Off;
            cr.receiveShadows = false;
            cr.lightProbeUsage = LightProbeUsage.Off;
            cr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            cone = c.transform;
            beat = OpenCity.Audio.AudioMix.Route(model.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Vehicles);
            if (beatClip == null) beatClip = RotorClip(); // never ??=: a destroyed clip is not null to it
            beat.clip = beatClip;
            beat.loop = true;
            beat.spatialBlend = 1f;
            beat.rolloffMode = AudioRolloffMode.Linear;
            beat.minDistance = 20f;
            beat.maxDistance = 320f;
            beat.dopplerLevel = 0f;
            beat.volume = 0.7f;
            beat.Play();
        }

        readonly System.Collections.Generic.List<MeshRenderer> body = new System.Collections.Generic.List<MeshRenderer>();

        GameObject Part(PrimitiveType shape, Vector3 at, Vector3 size, Color color, float smooth, bool shadows, Transform parent = null, bool hull = false)
        {
            var part = GameObject.CreatePrimitive(shape);
            Destroy(part.GetComponent<Collider>());
            part.layer = 2; // never under a ray (sight lines, the ground)
            part.transform.SetParent(parent != null ? parent : model.transform, false);
            part.transform.localPosition = at;
            part.transform.localScale = size;
            var r = part.GetComponent<MeshRenderer>();
            r.sharedMaterial = PoliceHost.Paint(color, smooth);
            r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            if (hull) body.Add(r);
            return part;
        }

        static Material glowMat, beamMat;

        static Material Glow()
        {
            if (glowMat != null) return glowMat;
            glowMat = new Material(PoliceHost.Paint(Color.white, 0.9f)) { name = "Searchlight glow" };
            glowMat.EnableKeyword("_EMISSION");
            if (glowMat.HasProperty("_EmissionColor")) glowMat.SetColor("_EmissionColor", new Color(1f, 0.97f, 0.88f) * 6f);
            return glowMat;
        }

        /// <summary>The cone's material: the marker corona's unlit transparent, untextured, a faint warm white.</summary>
        static Material BeamMaterial()
        {
            if (beamMat != null) return beamMat;
            var src = Resources.Load<Material>("OpenCityMissions/Materials/MarkerCorona");
            Material m;
            if (src != null) m = new Material(src);
            else
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                m.SetFloat("_Surface", 1f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
            }
            m.name = "Searchlight beam";
            m.SetFloat("_Cull", 0f);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.One); // additive: light in the air
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)BlendMode.One);
            m.SetTexture("_BaseMap", null);
            m.mainTexture = null;
            m.SetColor("_BaseColor", new Color(1f, 0.95f, 0.8f, 0.09f));
            m.renderQueue = (int)RenderQueue.Transparent + 40;
            beamMat = m;
            return m;
        }

        /// <summary>An open cone: apex at the origin, a unit circle at z = 1 (scaled to the spot's radius and the beam's length).</summary>
        public static Mesh ConeMesh(int sides)
        {
            var v = new Vector3[sides + 1];
            var t = new int[sides * 3];
            v[0] = Vector3.zero;
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                v[i + 1] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 1f);
                t[i * 3] = 0;
                t[i * 3 + 1] = 1 + (i + 1) % sides;
                t[i * 3 + 2] = 1 + i;
            }
            var mesh = new Mesh { name = "Beam cone", vertices = v, triangles = t };
            mesh.RecalculateNormals();
            mesh.bounds = new Bounds(new Vector3(0f, 0f, 0.5f), new Vector3(2f, 2f, 1f));
            return mesh;
        }

        /// <summary>The rotor's beat (CC0, made here): low thumps 11 times a second over a turbine's whine and wind noise, 2 s looped.</summary>
        public static AudioClip RotorClip()
        {
            const int rate = 22050;
            int n = rate * 2;
            var data = new float[n];
            var rng = new System.Random(58);
            double low = 0, wind = 0;
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double noise = rng.NextDouble() * 2 - 1;
                low += (noise - low) * 0.02;
                wind += (noise - wind) * 0.12;
                double phase = t * 11 % 1.0; // 22 beats in 2 s: the loop joins
                double thump = Math.Exp(-phase * 14) * (Math.Sin(2 * Math.PI * 52 * t) * 0.8 + low * 2.4);
                double whine = Math.Sin(2 * Math.PI * 1320 * t) * 0.025;
                data[i] = (float)Math.Max(-1, Math.Min(1, thump * 0.7 + wind * 0.18 + whine));
            }
            var clip = AudioClip.Create("police-helicopter-rotor", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }

    /// <summary>
    /// The police helicopter's main rotor: four blades from a small hub out to 4.8 m (9.6 m across), at right angles, each turned a
    /// little about its length so it shows an edge and a face as a blade does. Four bars through the hub read as eight blades.
    /// </summary>
    public static class HeliRotor
    {
        public const int Blades = 4;
        /// <summary>The tip and the blade root's distance from the mast (m), the blade's chord and thickness (m), its pitch (degrees).</summary>
        public const float TipRadius = 4.8f, HubRadius = 0.28f, Chord = 0.28f, Thickness = 0.05f, PitchDegrees = 6f;

        /// <summary>Blade <paramref name="i"/> in the rotor's frame: its middle, its turn (its length along z) and its size.</summary>
        public static void Blade(int i, out Vector3 at, out Quaternion turn, out Vector3 size)
        {
            float length = TipRadius - HubRadius;
            var yaw = Quaternion.Euler(0f, i * 360f / Blades, 0f);
            at = yaw * new Vector3(0f, 0f, HubRadius + length / 2f);
            turn = yaw * Quaternion.Euler(0f, 0f, PitchDegrees);
            size = new Vector3(Chord, Thickness, length);
        }
    }
}
