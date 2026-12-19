using System.Collections.Generic;
using GameSystems.Weapons;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Weapons
{
    /// <summary>
    /// Lane shooting (BACKLOG 11): layered gunshots. Each shot plays a take of its bank's crack and body, its mechanism (slide,
    /// pump, carrier) and the street tail (GameSystems audio/gunshots, CC0 procedural takes in Resources/WeaponAudio; no take twice
    /// in a row), mixed by GameSystems.Weapons.GunshotMix: the player's own shots at full level, anyone else's by distance from
    /// the listener (the dry layers fall within a few metres, the tail carries; air absorption as a low-pass, a far shot a
    /// band-passed pop; sound arrives late with distance; nothing beyond ten loudness radii). The tier's voice limits hold
    /// (MINIMAL 4 shots and 2 tails ... HIGH 16 and 6): the oldest voice gives way.
    /// </summary>
    public sealed class GunshotAudio : MonoBehaviour
    {
        public const string Folder = "WeaponAudio/";
        public const int Takes = 3;
        /// <summary>The overall level (the layers add up past 1 at the muzzle).</summary>
        public const float Master = 0.55f;

        sealed class Voice
        {
            public AudioSource Source;
            public AudioLowPassFilter Low;
            public AudioHighPassFilter High;
            public float Started;
        }

        static GunshotAudio active;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => active = null;

        public static GunshotAudio Get()
        {
            if (active != null) return active;
            active = new GameObject("Gunshot audio").AddComponent<GunshotAudio>();
            return active;
        }

        readonly List<Voice> dry = new List<Voice>(), tails = new List<Voice>();
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        readonly Dictionary<string, int> lastTake = new Dictionary<string, int>();
        readonly System.Random rng = new System.Random(1704);
        int nextDry, nextTail;
        string tierBuilt;

        /// <summary>Shots played, layers started, shots out of earshot (tests and the smoke read them).</summary>
        public int Played { get; private set; }
        public int Layers { get; private set; }
        public int Unheard { get; private set; }
        /// <summary>The mix of the last shot played (null: none, or out of earshot).</summary>
        public GunshotHeard Last { get; private set; }

        void Build(string tier)
        {
            var limits = GunshotLimits.For(tier);
            Grow(dry, limits.Shots * 3, "dry");
            Grow(tails, limits.Tails, "tail");
            tierBuilt = tier;
        }

        void Grow(List<Voice> list, int want, string name)
        {
            while (list.Count > want)
            {
                Destroy(list[list.Count - 1].Source.gameObject);
                list.RemoveAt(list.Count - 1);
            }
            while (list.Count < want)
            {
                var go = new GameObject($"{name} {list.Count}");
                go.transform.SetParent(transform, false);
                var src = OpenCity.Audio.AudioMix.Route(go.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Sfx);
                src.playOnAwake = false;
                src.dopplerLevel = 0f;
                src.rolloffMode = AudioRolloffMode.Linear; // the mix sets the level; the source only pans
                src.minDistance = 10000f;
                src.maxDistance = 10001f;
                src.spread = 60f;
                var low = go.AddComponent<AudioLowPassFilter>();
                low.enabled = false;
                var high = go.AddComponent<AudioHighPassFilter>();
                high.enabled = false;
                list.Add(new Voice { Source = src, Low = low, High = high });
            }
        }

        AudioClip Clip(string layer, string bank)
        {
            string key = layer + "_" + bank;
            lastTake.TryGetValue(key, out int last);
            if (!lastTake.ContainsKey(key)) last = -1;
            int take = GunshotMix.PickTake(Takes, last, rng.NextDouble());
            lastTake[key] = take;
            string file = GunshotMix.FileName(layer, bank, take);
            if (!clips.TryGetValue(file, out var clip))
            {
                clip = Resources.Load<AudioClip>(Folder + file);
                clips[file] = clip;
                if (clip == null) Debug.LogWarning($"[gunshot] no Resources/{Folder}{file}");
            }
            return clip;
        }

        /// <summary>
        /// A shot of <paramref name="weapon"/> at <paramref name="at"/>. <paramref name="own"/>: the listener's (the player's) own gun.
        /// Returns the mix, or null out of earshot.
        /// </summary>
        public GunshotHeard Shot(WeaponInfo weapon, Vector3 at, bool own)
        {
            string tier = QualityTiers.Current;
            if (tier != tierBuilt) Build(tier);
            var limits = GunshotLimits.For(tier);
            var listener = FindListener();
            float distance = listener != null ? Vector3.Distance(listener.position, at) : 0f;
            var profile = weapon?.SoundMix ?? GunshotProfile.Default;
            string bank = weapon?.SoundBank ?? "pistol";
            var heard = GunshotMix.Shot(distance, weapon != null ? weapon.Loudness : 35, profile, limits, own, false, weapon?.MechanismSound ?? "slide");
            Last = heard;
            if (heard == null) { Unheard++; return null; }
            Played++;
            float delay = (float)heard.Delay;
            Play(dry, ref nextDry, Clip("crack", bank), heard.Crack, profile, heard, at, own, delay, false);
            if (heard.Body > 0) Play(dry, ref nextDry, Clip("body", bank), heard.Body, profile, heard, at, own, delay, false);
            if (heard.Mech > 0 && weapon?.MechanismSound != null) Play(dry, ref nextDry, Clip("mech", weapon.MechanismSound), heard.Mech, profile, heard, at, own, delay + 0.03f, false);
            if (heard.Tail > 0.01) Play(tails, ref nextTail, Clip("tail", "street"), heard.Tail, profile, heard, at, own, delay, true);
            return heard;
        }

        void Play(List<Voice> list, ref int next, AudioClip clip, double gain, GunshotProfile profile, GunshotHeard heard, Vector3 at, bool own, float delay, bool tail)
        {
            if (clip == null || list.Count == 0 || gain <= 0.001) return;
            // the oldest voice gives way when all are busy
            Voice v = null;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[(next + i) % list.Count];
                if (!c.Source.isPlaying) { v = c; next = (next + i + 1) % list.Count; break; }
            }
            if (v == null)
            {
                v = list[0];
                foreach (var c in list) if (c.Started < v.Started) v = c;
            }
            GunshotMix.Jitter(profile, rng.NextDouble(), rng.NextDouble(), out double rate, out double jitterGain);
            var s = v.Source;
            s.Stop();
            s.clip = clip;
            s.transform.position = at;
            s.spatialBlend = own || !heard.Pan ? 0f : 1f;
            s.volume = Mathf.Clamp01((float)(gain * jitterGain) * Master);
            s.pitch = (float)(rate * (tail ? heard.TailRate : 1));
            if (tail)
            {
                v.Low.enabled = heard.TailCutoff < 6900;
                v.Low.cutoffFrequency = (float)heard.TailCutoff;
                v.High.enabled = false;
            }
            else if (heard.Filter == GunshotFilter.LowPass)
            {
                v.Low.enabled = true;
                v.Low.cutoffFrequency = (float)heard.FilterHz;
                v.High.enabled = false;
            }
            else if (heard.Filter == GunshotFilter.BandPass)
            {
                v.Low.enabled = true;
                v.Low.cutoffFrequency = (float)heard.FilterHz * 1.6f;
                v.High.enabled = true;
                v.High.cutoffFrequency = (float)heard.FilterHz * 0.6f;
            }
            else { v.Low.enabled = false; v.High.enabled = false; }
            if (delay > 0.002f) s.PlayDelayed(delay); else s.Play();
            v.Started = Time.time;
            Layers++;
        }

        Transform listenerCache;

        Transform FindListener()
        {
            if (listenerCache != null && listenerCache.gameObject.activeInHierarchy) return listenerCache;
            var l = FindAnyObjectByType<AudioListener>();
            listenerCache = l != null ? l.transform : null;
            return listenerCache;
        }

        void OnDestroy()
        {
            if (active == this) active = null;
        }
    }
}
