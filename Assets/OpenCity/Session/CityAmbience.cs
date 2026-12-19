using System.Collections.Generic;
using GameSystems.Soundscape;
using OpenCity.Audio;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// The city's background (BACKLOG 34): four CC0 loops (Resources/OpenCityAudio/ambience, tools/audio/ambience-recordings.py)
    /// mixed by GameSystems Soundscape <see cref="Ambience"/> from where the player is and what the sky does: a distant traffic
    /// hum by district and hour, birds by day, insects at night, a rain loop with the rain; in a closed car all of it is
    /// quieter and muffled. Thunder follows each lightning strike of the cloud layer's weather (<see cref="Thunder"/>: a delay
    /// of the distance at the speed of sound, quieter and duller far off, one of five recordings). Everything plays 2D into
    /// the Ambience bus and stands still with the game behind the pause menu (the listener's pause).
    /// </summary>
    public sealed class CityAmbience : MonoBehaviour
    {
        public const string Folder = "OpenCityAudio/ambience/", ThunderFolder = "OpenCityAudio/thunder/thunder_";
        public const int Traffic = 0, Birds = 1, Insects = 2, Rain = 3, ThunderVariants = 5;
        public static readonly string[] Layers = { "traffic_hum", "birds_day", "insects_night", "rain_loop" };
        /// <summary>Each loop's level at a mix gain of 1 (the recordings are levelled to RMS; these set the balance).</summary>
        static readonly float[] LayerLevel = { 0.75f, 0.6f, 0.45f, 0.8f };
        /// <summary>How fast a layer follows its target (s): a district line or a car door does not cut.</summary>
        public const float Ease = 1.5f, ThunderLevel = 1f;

        PlaySession session;
        readonly AudioSource[] loops = new AudioSource[Layers.Length];
        readonly float[] gains = new float[Layers.Length];
        AudioLowPassFilter trafficLow, rainLow;
        readonly AudioClip[] thunderClips = new AudioClip[ThunderVariants];
        readonly List<AudioSource> thunderSources = new List<AudioSource>();
        readonly List<(float At, ThunderCue Cue)> pending = new List<(float, ThunderCue)>();
        double lastStrikeTime = double.NaN;
        uint strikes;

        /// <summary>For tests and the smoke: fixed inputs in place of the session's (null / negative: the session's).</summary>
        public string DistrictOverride;
        public float HourOverride = -1f, RainOverride = -1f;

        /// <summary>What the mix was evaluated from and what it aims at, this frame.</summary>
        public AmbienceInput Input { get; private set; }
        public AmbienceMix Target { get; private set; }
        /// <summary>Thunder claps played so far, and the last one's cue.</summary>
        public int Thunders { get; private set; }
        public ThunderCue LastThunder { get; private set; }
        public int PendingThunder => pending.Count;

        /// <summary>A layer's current source volume (eased, with its level).</summary>
        public float Gain(int layer) => loops[layer] != null ? loops[layer].volume : 0f;
        public AudioSource Loop(int layer) => loops[layer];

        public static CityAmbience Create(PlaySession session)
        {
            var go = new GameObject("City ambience");
            go.transform.SetParent(session.transform, false);
            var a = go.AddComponent<CityAmbience>();
            a.session = session;
            return a;
        }

        void Start()
        {
            for (int i = 0; i < Layers.Length; i++)
            {
                var clip = Resources.Load<AudioClip>(Folder + Layers[i]);
                if (clip == null) { Debug.LogWarning("[ambience] no Resources/" + Folder + Layers[i]); continue; }
                var go = new GameObject("Ambience " + Layers[i]);
                go.transform.SetParent(transform, false);
                var s = AudioMix.Route(go.AddComponent<AudioSource>(), MixBus.Ambience);
                s.clip = clip;
                s.loop = true;
                s.playOnAwake = false;
                s.spatialBlend = 0f;
                s.volume = 0f;
                s.priority = 200; // the city gives way first when voices run out
                s.time = Random.Range(0f, clip.length * 0.9f); // two sessions do not start on the same bird
                if (i == Traffic) trafficLow = go.AddComponent<AudioLowPassFilter>();
                if (i == Rain) rainLow = go.AddComponent<AudioLowPassFilter>();
                s.Play();
                loops[i] = s;
            }
            for (int i = 0; i < ThunderVariants; i++) thunderClips[i] = Resources.Load<AudioClip>(ThunderFolder + (i + 1));
            var w = Weather();
            if (w?.LastLightning is { } strike) lastStrikeTime = strike.Time; // a strike before we listened is not ours
        }

        GameSystems.Weather.WeatherSystem Weather() => session != null && session.City?.Look?.Clouds != null ? session.City.Look.Clouds.Weather : null;

        AmbienceInput Read()
        {
            string district = DistrictOverride;
            if (string.IsNullOrEmpty(district) && session != null && session.Motor != null && session.Missions?.Content?.Districts != null)
            {
                Vector2 js = session.City.Js(session.Motor.transform.position);
                district = session.Missions.Content.Districts.At(js.x, js.y)?.Id;
            }
            var look = session != null ? session.City?.Look : null;
            float hour = HourOverride >= 0f ? HourOverride : look != null ? look.ClockHour : 12f;
            float rain = RainOverride;
            if (rain < 0f)
            {
                var w = Weather();
                rain = w != null ? (float)w.RainIntensity : look != null && look.WeatherKind == "rain" ? 0.7f : 0f;
            }
            return new AmbienceInput { District = district ?? "downtown", Hour = hour, Rain = rain, Shelter = session != null && session.Car != null ? 1 : 0 };
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            Input = Read();
            Target = Ambience.Evaluate(Input);
            var m = Target;
            float[] want = { (float)m.Traffic, (float)m.Birds, (float)m.Insects, (float)m.Rain };
            for (int i = 0; i < loops.Length; i++)
            {
                if (loops[i] == null) continue;
                gains[i] = (float)Ambience.Approach(gains[i], want[i], dt, Ease);
                loops[i].volume = gains[i] * LayerLevel[i];
            }
            if (trafficLow != null) trafficLow.cutoffFrequency = (float)m.TrafficCutoffHz;
            if (rainLow != null) rainLow.cutoffFrequency = (float)m.RainCutoffHz;
            Listen();
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                if (Time.time < pending[i].At) continue;
                Play(pending[i].Cue);
                pending.RemoveAt(i);
            }
        }

        void Listen()
        {
            var w = Weather();
            if (w?.LastLightning is not { } strike || strike.Time == lastStrikeTime) return;
            lastStrikeTime = strike.Time;
            Strike(strike.DistanceM, strike.Intensity);
        }

        /// <summary>Plans the thunder of a strike <paramref name="distanceM"/> away (the weather calls this; so can a test).</summary>
        public ThunderCue Strike(double distanceM, double intensity)
        {
            var cue = Thunder.Plan(distanceM, intensity, ThunderVariants, ++strikes ^ (uint)GetInstanceID());
            if (pending.Count < 6) pending.Add((Time.time + (float)cue.DelayS, cue));
            return cue;
        }

        void Play(ThunderCue cue)
        {
            var clip = thunderClips[Mathf.Clamp(cue.Variant, 0, ThunderVariants - 1)];
            if (clip == null) return;
            AudioSource s = null;
            foreach (var t in thunderSources) if (!t.isPlaying) { s = t; break; }
            if (s == null)
            {
                if (thunderSources.Count >= 3) s = thunderSources[0];
                else
                {
                    var go = new GameObject("Thunder " + thunderSources.Count);
                    go.transform.SetParent(transform, false);
                    s = AudioMix.Route(go.AddComponent<AudioSource>(), MixBus.Ambience);
                    s.playOnAwake = false;
                    s.spatialBlend = 0f;
                    go.AddComponent<AudioLowPassFilter>();
                    thunderSources.Add(s);
                }
            }
            s.GetComponent<AudioLowPassFilter>().cutoffFrequency = (float)cue.CutoffHz * (session != null && session.Car != null ? 0.5f : 1f);
            s.clip = clip;
            s.pitch = (float)cue.Pitch;
            s.volume = (float)cue.Gain * ThunderLevel * (session != null && session.Car != null ? 0.7f : 1f);
            s.Play();
            Thunders++;
            LastThunder = cue;
        }
    }
}
