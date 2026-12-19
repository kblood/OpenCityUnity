using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using GameSystems.TwoWheel;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    using RiderState = GameSystems.TwoWheel.RiderState;

    /// <summary>One clip of Resources/TwoWheelAudio/two-wheel-audio.json ("opencity-unity.two-wheel-audio.v1").</summary>
    public sealed class TwoWheelAudioClip
    {
        public string File, ResourcePath, Kind, Bike;
        public bool Loop;
        /// <summary>Every number of the clip and of its pitch/gain blocks by name (baseRpm, baseSpeedMps, ...): formula constants.</summary>
        public readonly Dictionary<string, double> Numbers = new Dictionary<string, double>();
        public AudioFormula Pitch, Gain, LoadGain;
        /// <summary>Extra variables the pitch block defines as formulas (cy_freewheel: wheelRpm).</summary>
        public readonly List<(string name, AudioFormula formula)> Derived = new List<(string, AudioFormula)>();
        public double[] PitchClamp, RpmRange, CrossfadeRpm;
        public string GainNote, PitchNote, LoadNote;

        public bool For(bool bicycle) => Bike == "both" || Bike == (bicycle ? "bicycle" : "motorcycle");

        /// <summary>A number in one of the clip's notes, e.g. "fade in 0.15 s" with the pattern "fade in ([0-9.]+) s".</summary>
        public double NoteNumber(string pattern, double fallback)
        {
            foreach (string note in new[] { GainNote, PitchNote, LoadNote })
            {
                if (note == null) continue;
                var m = Regex.Match(note, pattern);
                if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return v;
            }
            return fallback;
        }
    }

    /// <summary>The two-wheel audio table: clips, their formulas, the engine's pitch range.</summary>
    public sealed class TwoWheelAudioConfig
    {
        public const string Schema = "opencity-unity.two-wheel-audio.v1", Resource = "TwoWheelAudio/two-wheel-audio";
        public double[] PitchRange = { 0.25, 3 };
        public readonly List<TwoWheelAudioClip> Clips = new List<TwoWheelAudioClip>();

        public TwoWheelAudioClip Clip(string file) => Clips.Find(c => c.File == file || c.ResourcePath.EndsWith("/" + file, StringComparison.Ordinal));

        public static TwoWheelAudioConfig Load()
        {
            var text = Resources.Load<TextAsset>(Resource);
            if (text == null) throw new InvalidOperationException($"no Resources/{Resource}.json in the build");
            return Parse(text.text);
        }

        public static TwoWheelAudioConfig Parse(string json)
        {
            var root = Jn.Obj(MiniJson.Parse(json), "two-wheel audio");
            if (Jn.OptStr(root, "schema") != Schema) throw new FormatException($"two-wheel audio schema is not {Schema}");
            var config = new TwoWheelAudioConfig();
            if (Jn.Opt(root, "pitchRange") != null) config.PitchRange = Jn.Nums(Jn.Get(root, "pitchRange"));
            foreach (object o in Jn.Arr(root, "clips"))
            {
                var c = Jn.Obj(o, "clip");
                var clip = new TwoWheelAudioClip
                {
                    File = Jn.Str(c, "file"), ResourcePath = Jn.Str(c, "resourcePath"), Kind = Jn.OptStr(c, "kind"),
                    Bike = Jn.OptStr(c, "bike") ?? "both", Loop = Jn.Opt(c, "loop") is bool loop && loop,
                };
                Numbers(c, clip.Numbers);
                if (Jn.Opt(c, "pitch") is Dictionary<string, object> pitch)
                {
                    clip.Pitch = Formula(pitch);
                    clip.PitchNote = Jn.OptStr(pitch, "note");
                    Numbers(pitch, clip.Numbers);
                    if (Jn.Opt(pitch, "pitchClamp") != null) clip.PitchClamp = Jn.Nums(Jn.Get(pitch, "pitchClamp"));
                    if (Jn.Opt(pitch, "rpmRange") != null) clip.RpmRange = Jn.Nums(Jn.Get(pitch, "rpmRange"));
                    foreach (var kv in pitch)
                        if (kv.Value is string f && kv.Key != "formula" && kv.Key != "note") clip.Derived.Add((kv.Key, new AudioFormula(f)));
                }
                if (Jn.Opt(c, "gain") is Dictionary<string, object> gain)
                {
                    clip.Gain = Formula(gain);
                    clip.GainNote = Jn.OptStr(gain, "note");
                    if (Jn.Opt(gain, "crossfadeRpm") != null) clip.CrossfadeRpm = Jn.Nums(Jn.Get(gain, "crossfadeRpm"));
                }
                if (Jn.Opt(c, "loadGain") is Dictionary<string, object> load)
                {
                    clip.LoadGain = Formula(load);
                    clip.LoadNote = Jn.OptStr(load, "note");
                }
                config.Clips.Add(clip);
            }
            return config;
        }

        static AudioFormula Formula(Dictionary<string, object> block) => Jn.OptStr(block, "formula") is string f ? new AudioFormula(f) : null;

        static void Numbers(Dictionary<string, object> block, Dictionary<string, double> into)
        {
            foreach (var kv in block)
                if (kv.Value is double d) into[kv.Key] = d;
        }
    }

    /// <summary>
    /// The bike's sound, every number from two-wheel-audio.json (formulas evaluated as written, <see cref="AudioFormula"/>):
    /// Basalt: the recorded mc_engine_idle/low/high loops cross-faded by rpm (each stopped below its rpmRange) times the
    /// loadGain, plus the overrun loop on a closed throttle ("throttle below 0.15 counts as closed"); Tallow: cy_freewheel while
    /// coasting (fade from the note) and cy_chain by cadence (smoothing from the note); both: tyre_roll by speed while a wheel
    /// is down, brake_rub by lever (the motorcycle only above the note's 0.8 lever) and the crash_impact one-shot. Pitch is
    /// clamped to the clip's pitchClamp and the table's pitchRange (Unity's AudioSource.pitch range). 2D sources on the model.
    /// </summary>
    public sealed class BikeAudio
    {
        sealed class Voice
        {
            public TwoWheelAudioClip Clip;
            public AudioSource Source;
            public float Gain, Pitch, Smoothed;
            public double SmoothSeconds;
        }

        readonly TwoWheelAudioConfig config;
        readonly BikeData data;
        readonly Dictionary<string, Voice> voices = new Dictionary<string, Voice>();
        readonly Dictionary<string, double> vars = new Dictionary<string, double>();
        AudioSource oneShot;
        TwoWheelAudioClip crash;
        readonly System.Random random = new System.Random(6151);
        double closedThrottle = 0.15, brakeGate = 0.8;
        public float Master = 1f;
        public int Missing { get; private set; }
        public string Problem { get; private set; }
        public float LastCrashGain { get; private set; }
        public int Crashes { get; private set; }

        public BikeAudio(GameObject host, BikeData data, TwoWheelAudioConfig config)
        {
            this.data = data;
            this.config = config;
            foreach (var clip in config.Clips)
            {
                if (!clip.For(data.IsBicycle)) continue;
                var audio = Resources.Load<AudioClip>(clip.ResourcePath);
                if (audio == null) { Missing++; Problem = $"no Resources/{clip.ResourcePath}"; continue; }
                if (!clip.Loop) { crash = clip; oneShot = Source(host, audio, false); continue; }
                var v = new Voice { Clip = clip, Source = Source(host, audio, true) };
                if (clip.File.StartsWith("cy_freewheel", StringComparison.Ordinal)) v.SmoothSeconds = clip.NoteNumber(@"fade in ([0-9.]+) s", 0.15);
                else if (clip.File.StartsWith("cy_chain", StringComparison.Ordinal)) v.SmoothSeconds = clip.NoteNumber(@"([0-9.]+) s smoothing", 0.2);
                voices[clip.File] = v;
            }
            var overrun = config.Clip("mc_engine_overrun.ogg") ?? config.Clip("mc_engine_overrun.wav");
            if (overrun != null) closedThrottle = overrun.NoteNumber(@"below ([0-9.]+) counts as closed", closedThrottle);
            var brake = config.Clip("brake_rub.wav");
            if (brake != null) brakeGate = brake.NoteNumber(@"above ([0-9.]+) lever", brakeGate);
        }

        static AudioSource Source(GameObject host, AudioClip clip, bool loop)
        {
            var s = OpenCity.Audio.AudioMix.Route(host.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Vehicles);
            s.clip = clip;
            s.loop = loop;
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.volume = 0f;
            return s;
        }

        public float GainOf(string file) => voices.TryGetValue(file, out Voice v) ? v.Gain : 0f;
        public float PitchOf(string file) => voices.TryGetValue(file, out Voice v) ? v.Pitch : 0f;
        public bool Playing(string file) => voices.TryGetValue(file, out Voice v) && v.Source != null && v.Source.isPlaying;
        public IEnumerable<string> Files => voices.Keys;

        /// <summary>One frame: the core's output and what the rider holds (throttle, brake levers 0..1).</summary>
        public void Update(in TwoWheelOutput o, double throttle, double brakeLever, bool active, float dt)
        {
            double speed = o.SpeedMps;
            vars["rpm"] = o.Rpm;
            vars["throttle"] = throttle;
            vars["speedMps"] = speed;
            vars["cadenceRpm"] = o.CadenceRpm;
            vars["pedalLoad"] = Math.Clamp(throttle, 0, 1);
            vars["coasting"] = throttle > 0.02 ? 0 : 1;
            vars["groundContact"] = o.Front.Grounded || o.Rear.Grounded ? 1 : 0;
            vars["wheelRadiusM"] = data.Spec.RearRadiusM;
            double lever = Math.Clamp(brakeLever, 0, 1);
            if (!data.IsBicycle) lever = lever > brakeGate ? lever : 0;
            vars["brakeLever"] = lever;
            bool crashed = o.State == RiderState.Crashed;
            foreach (var v in voices.Values)
            {
                var c = v.Clip;
                Scope(c);
                double gain = 0, pitch = 1;
                if (active && !crashed)
                {
                    bool on = true;
                    if (c.Kind == "engineLoop")
                    {
                        if (c.RpmRange != null && o.Rpm < c.RpmRange[0]) on = false;
                        double t = vars["throttle"];
                        if (c.File.StartsWith("mc_engine_overrun", StringComparison.Ordinal)) vars["throttle"] = t < closedThrottle ? 0 : t;
                    }
                    if (on)
                    {
                        gain = c.Gain != null ? c.Gain.Evaluate(vars) : 1;
                        if (c.LoadGain != null) gain *= c.LoadGain.Evaluate(vars);
                        pitch = c.Pitch != null ? c.Pitch.Evaluate(vars) : 1;
                    }
                    vars["throttle"] = throttle;
                }
                if (c.PitchClamp != null) pitch = Math.Clamp(pitch, c.PitchClamp[0], c.PitchClamp[1]);
                pitch = Math.Clamp(pitch, config.PitchRange[0], config.PitchRange[1]);
                gain = Math.Clamp(double.IsFinite(gain) ? gain : 0, 0, 1);
                v.Smoothed = v.SmoothSeconds > 0 ? Mathf.Lerp(v.Smoothed, (float)gain, 1f - Mathf.Exp(-dt / (float)v.SmoothSeconds)) : (float)gain;
                v.Gain = v.Smoothed * Master;
                v.Pitch = (float)pitch;
                if (v.Source == null) continue;
                v.Source.volume = v.Gain;
                v.Source.pitch = v.Pitch;
                if (v.Gain > 0.001f && !v.Source.isPlaying) v.Source.Play();
                else if (v.Gain <= 0.001f && v.Source.isPlaying) v.Source.Stop();
            }
        }

        void Scope(TwoWheelAudioClip c)
        {
            foreach (var kv in c.Numbers) vars[kv.Key] = kv.Value;
            foreach (var (name, formula) in c.Derived) vars[name] = formula.Evaluate(vars);
        }

        /// <summary>The crash_impact one-shot at an impact speed (m/s).</summary>
        public void Crash(double impactSpeedMps)
        {
            Crashes++;
            if (crash == null || oneShot == null) return;
            vars["impactSpeedMps"] = impactSpeedMps;
            vars["random01"] = random.NextDouble();
            Scope(crash);
            double gain = crash.Gain != null ? crash.Gain.Evaluate(vars) : 1;
            double pitch = crash.Pitch != null ? crash.Pitch.Evaluate(vars) : 1;
            LastCrashGain = (float)Math.Clamp(gain, 0, 1) * Master;
            oneShot.pitch = (float)Math.Clamp(pitch, config.PitchRange[0], config.PitchRange[1]);
            oneShot.PlayOneShot(oneShot.clip, LastCrashGain);
        }

        public void Silence()
        {
            foreach (var v in voices.Values)
            {
                v.Smoothed = v.Gain = 0f;
                if (v.Source != null) { v.Source.volume = 0f; v.Source.Stop(); }
            }
        }
    }
}
