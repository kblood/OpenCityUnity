using System;
using System.Collections.Generic;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// The car's engine from real CC0 recordings (tools/vehicles/engine-recordings.py, Resources/CarAudio/car-engine.json): an idle
    /// loop and three on-load and three off-load loops, each cut at a known engine speed. They are crossfaded by rpm (equal power in
    /// log rpm between neighbouring loops), each played within <see cref="Table.PitchMin"/>..<see cref="Table.PitchMax"/> of the speed
    /// it was recorded at, and blended on/off load by the throttle. The starter plays when the engine is switched on, the shutdown
    /// when an audible engine is switched off. Per car: the idle loop and a pitch scale (the three models sound apart). Sources are
    /// made on first use (a parked car never makes any) and only layers that carry weight play.
    /// </summary>
    public sealed class CarEngineAudio
    {
        public sealed class Layer { public string Clip; public float NativeRpm; }
        /// <summary>
        /// A car's voice: its idle loop, the scale from its engine speed to the recordings' (where its rpm range falls in the
        /// chain), and a transposition after the clamp of the loops it borrows (<see cref="Pitch"/>: 1 as recorded): the Tolvan box
        /// truck idles on a truck diesel recording of its own (truck_idle) and plays the car loops' on and off load layers, the
        /// starter and the shutdown lower; its own idle stays at its recorded pitch.
        /// </summary>
        public sealed class Profile { public string Idle; public float PitchScale = 1f; public float Pitch = 1f; }

        public sealed class Table
        {
            public float PitchMin, PitchMax, StarterCatchS;
            public Layer[] Idle, On, Off;
            public string Starter, Shutdown;
            public readonly Dictionary<string, Profile> Cars = new Dictionary<string, Profile>();
            public Profile For(string car) => car != null && Cars.TryGetValue(car, out var p) ? p : new Profile { Idle = Idle[0].Clip };
            public Layer IdleLayer(string clip) => Array.Find(Idle, l => l.Clip == clip) ?? Idle[0];
        }

        static Table table;
        static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { table = null; clips.Clear(); }

        /// <summary>Resources/CarAudio/car-engine.json, or null when the build has none.</summary>
        public static Table Load()
        {
            if (table != null) return table;
            var text = Resources.Load<TextAsset>("CarAudio/car-engine");
            return text == null ? null : table = Parse(text.text);
        }

        public static Table Parse(string json)
        {
            var root = Jn.Obj(MiniJson.Parse(json), "car engine");
            Layer[] Chain(string key) => Jn.Arr(root, key).ConvertAll(o => { var d = Jn.Obj(o, key); return new Layer { Clip = Jn.Str(d, "clip"), NativeRpm = (float)Jn.Num(d, "nativeRpm") }; }).ToArray();
            var clamp = Jn.Nums(Jn.Get(root, "pitchClamp"), "pitchClamp");
            var t = new Table
            {
                PitchMin = (float)clamp[0], PitchMax = (float)clamp[1], StarterCatchS = (float)Jn.Num(root, "starterCatchS", 0.5),
                Idle = Chain("idle"), On = Chain("on"), Off = Chain("off"),
                Starter = Jn.OptStr(root, "starter"), Shutdown = Jn.OptStr(root, "shutdown"),
            };
            foreach (var kv in Jn.Obj(root, "cars"))
            {
                var d = Jn.Obj(kv.Value, kv.Key);
                t.Cars[kv.Key] = new Profile { Idle = Jn.Str(d, "idle"), PitchScale = (float)Jn.Num(d, "pitchScale", 1), Pitch = (float)Jn.Num(d, "pitch", 1) };
            }
            return t;
        }

        static AudioClip Clip(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (!clips.TryGetValue(name, out var clip)) clips[name] = clip = Resources.Load<AudioClip>("CarAudio/" + name);
            return clip;
        }

        /// <summary>
        /// Equal-power weights of a chain of loops (natives rising) at <paramref name="rpm"/>: the two loops either side share it by
        /// where rpm lies between them in log rpm; below the first or above the last, that one alone. Sum of squares is 1.
        /// </summary>
        public static void ChainWeights(float rpm, float[] natives, float[] weights)
        {
            Array.Clear(weights, 0, natives.Length);
            if (rpm <= natives[0]) { weights[0] = 1f; return; }
            int last = natives.Length - 1;
            if (rpm >= natives[last]) { weights[last] = 1f; return; }
            int i = 0;
            while (rpm > natives[i + 1]) i++;
            float x = Mathf.Log(rpm / natives[i]) / Mathf.Log(natives[i + 1] / natives[i]);
            weights[i] = Mathf.Cos(x * Mathf.PI * 0.5f);
            weights[i + 1] = Mathf.Sin(x * Mathf.PI * 0.5f);
        }

        // ---- one car ----
        readonly GameObject host;
        readonly Table data;
        readonly Profile profile;
        /// <summary>The layers: 0 the car's idle, 1..n on load (rising), n+1..2n off load (rising).</summary>
        readonly Layer[] layers;
        readonly float[] onNatives, offNatives, onW, offW, weights;
        AudioSource[] sources;
        AudioSource oneShot;
        float load, startedAt = -100f;
        bool wasRunning, wasAudible, seen;

        public CarEngineAudio(GameObject host, Table data, string carId)
        {
            this.host = host;
            this.data = data;
            profile = data.For(carId);
            int n = data.On.Length;
            layers = new Layer[1 + 2 * n];
            layers[0] = data.IdleLayer(profile.Idle);
            for (int i = 0; i < n; i++) { layers[1 + i] = data.On[i]; layers[1 + n + i] = data.Off[Math.Min(i, data.Off.Length - 1)]; }
            onNatives = new float[1 + n];
            offNatives = new float[1 + n];
            onNatives[0] = offNatives[0] = layers[0].NativeRpm;
            for (int i = 0; i < n; i++) { onNatives[1 + i] = layers[1 + i].NativeRpm; offNatives[1 + i] = layers[1 + n + i].NativeRpm; }
            onW = new float[1 + n];
            offW = new float[1 + n];
            weights = new float[layers.Length];
        }

        public float PitchScale => profile.PitchScale;
        /// <summary>The car's transposition (<see cref="Profile.Pitch"/>), applied to the on and off load loops and the one-shots after the clamp.</summary>
        public float PitchShift => profile.Pitch;
        public string IdleClip => layers[0].Clip;
        /// <summary>The loudest layer's clip, its rank by rpm (0 idle, 1 low, 2 mid, 3 high) and its pitch.</summary>
        public string LayerClip { get; private set; }
        public int LayerRank { get; private set; }
        public float Pitch { get; private set; }
        /// <summary>The smoothed throttle the on/off-load blend follows (0 off load, 1 on load).</summary>
        public float LoadLevel => load;
        public bool Audible
        {
            get
            {
                if (sources == null) return false;
                foreach (var s in sources) if (s != null && s.isPlaying && s.volume > 0f) return true;
                return false;
            }
        }
        public IReadOnlyList<AudioSource> Sources => sources ?? Array.Empty<AudioSource>();
        /// <summary>Loops this engine has playing (its own bookkeeping, whatever the audio device does) and the last one-shot.</summary>
        public int Voices { get; private set; }
        public string LastOneShot { get; private set; }
        public int OneShots { get; private set; }
        public AudioSource OneShot => oneShot;

        AudioSource Source(AudioClip clip, bool loop)
        {
            var s = OpenCity.Audio.AudioMix.Route(host.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Vehicles);
            s.clip = clip;
            s.loop = loop;
            s.spatialBlend = 0f;
            s.playOnAwake = false;
            s.volume = 0f;
            s.dopplerLevel = 0f;
            return s;
        }

        void Build()
        {
            sources = new AudioSource[layers.Length];
            for (int i = 0; i < layers.Length; i++) sources[i] = Source(Clip(layers[i].Clip), true);
            oneShot = Source(null, false);
            oneShot.pitch = profile.Pitch; // the starter and the shutdown in the car's own key
        }

        /// <summary>Layer <paramref name="i"/>'s pitch at chain rpm <paramref name="r"/>: clamped, and the borrowed loops (every
        /// layer but the car's own idle, 0) transposed by <see cref="Profile.Pitch"/>.</summary>
        float LayerPitch(int i, float r) => Mathf.Clamp(r / layers[i].NativeRpm, data.PitchMin, data.PitchMax) * (i == 0 ? 1f : profile.Pitch);

        /// <summary>
        /// One frame: <paramref name="gain"/> is the engine's gain (0 = silent, every loop stopped), rpm the chassis' engine speed,
        /// throttle 0..1, running whether the engine is switched on. Time in seconds (Time.time).
        /// </summary>
        public void Update(float gain, float rpm, float throttle, bool running, float dt, float time)
        {
            if (!seen) { seen = true; wasRunning = running; }
            if (running != wasRunning)
            {
                if (running) { startedAt = time; Play(data.Starter, 0.8f); }
                else if (wasAudible) Play(data.Shutdown, 0.7f);
                wasRunning = running;
            }
            float r = Mathf.Max(1f, rpm * profile.PitchScale);
            load += (Mathf.Clamp01(throttle) - load) * (1f - Mathf.Exp(-dt / 0.12f));
            ChainWeights(r, onNatives, onW);
            ChainWeights(r, offNatives, offW);
            float a = Mathf.Sqrt(load), b = Mathf.Sqrt(1f - load);
            int n = onW.Length - 1;
            weights[0] = a * onW[0] + b * offW[0];
            for (int i = 0; i < n; i++) { weights[1 + i] = a * onW[1 + i]; weights[1 + n + i] = b * offW[1 + i]; }
            float power = 0f;
            foreach (var w in weights) power += w * w;
            float norm = 1f / Mathf.Sqrt(Mathf.Max(power, 1e-6f));
            int top = 0;
            for (int i = 0; i < weights.Length; i++) { weights[i] *= norm; if (weights[i] > weights[top]) top = i; }
            LayerRank = top == 0 ? 0 : 1 + (top - 1) % n;
            LayerClip = layers[top].Clip;
            Pitch = LayerPitch(top, r);

            // under the starter the loops come in once the engine has caught
            float catchUp = Mathf.Clamp01((time - startedAt - data.StarterCatchS) / 0.6f);
            float master = gain * Mathf.Lerp(0.2f, 1f, catchUp * catchUp * (3f - 2f * catchUp));
            wasAudible = gain > 0f;
            if (gain <= 0f)
            {
                if (sources != null) foreach (var s in sources) if (s != null) { s.volume = 0f; if (s.isPlaying) s.Stop(); }
                Voices = 0;
                return;
            }
            if (sources == null) Build();
            Voices = 0;
            for (int i = 0; i < sources.Length; i++)
            {
                var s = sources[i];
                float v = master * weights[i];
                s.volume = v;
                s.pitch = LayerPitch(i, r);
                if (v > 0.002f && !s.isPlaying && s.clip != null)
                {
                    s.timeSamples = UnityEngine.Random.Range(0, Math.Max(1, s.clip.samples - 1)); // loops of one car never start in phase
                    s.Play();
                }
                else if (v <= 0.002f && s.isPlaying) s.Stop();
                if (v > 0.002f && s.clip != null) Voices++;
            }
        }

        void Play(string clipName, float volume)
        {
            var clip = Clip(clipName);
            if (clip == null) return;
            if (sources == null) Build();
            oneShot.PlayOneShot(clip, volume);
            LastOneShot = clipName;
            OneShots++;
        }

        /// <summary>Everything silent at once (the car is disabled).</summary>
        public void Silence()
        {
            wasAudible = false;
            seen = false; // resync wasRunning on the next frame: no starter for a switch made while disabled
            Voices = 0;
            if (sources != null) foreach (var s in sources) if (s != null) { s.volume = 0f; s.Stop(); }
            if (oneShot != null) oneShot.Stop(); // Unity null: destroyed on quit
        }
    }
}
