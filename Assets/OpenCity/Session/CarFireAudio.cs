using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane car-damage: the sound of burning and exploding cars, synthesised here at start-up from seeded noise (no recording, no
    /// sample: CC0, asset-ledger.json records it). The explosion is a low thump under a noise burst with a long rumbling tail; the
    /// fire is a loop of low roar and random crackles. 3D sources that fall off with distance: a pool for the fires (the nearest
    /// burning cars) and one-shot sources for the blasts. Automated runs are silent anyway (AutomationMute).
    /// </summary>
    public sealed class CarFireAudio : MonoBehaviour
    {
        public const int Rate = 22050;
        public const float BlastSeconds = 2.6f, FireSeconds = 2f;
        static CarFireAudio active;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => active = null;

        public static CarFireAudio Get()
        {
            if (active != null) return active;
            active = new GameObject("Car fire audio").AddComponent<CarFireAudio>();
            active.Build();
            return active;
        }

        AudioClip blast, fire;
        readonly List<AudioSource> fires = new List<AudioSource>();
        readonly List<AudioSource> blasts = new List<AudioSource>();
        int nextBlast, firesUsed;
        public int BlastsPlayed { get; private set; }
        public int FiresHeard { get; private set; }

        void Build()
        {
            blast = AudioClip.Create("car-blast", (int)(Rate * BlastSeconds), 1, Rate, false);
            blast.SetData(Blast(new System.Random(41)), 0);
            fire = AudioClip.Create("car-fire", (int)(Rate * FireSeconds), 1, Rate, false);
            fire.SetData(Fire(new System.Random(42)), 0);
            for (int i = 0; i < 2; i++) fires.Add(Source("Fire " + i, fire, true, 3f, 45f, 0.55f));
            for (int i = 0; i < 2; i++) blasts.Add(Source("Blast " + i, blast, false, 8f, 400f, 1f));
        }

        AudioSource Source(string name, AudioClip clip, bool loop, float min, float max, float volume)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            // the explosion and the fire are effects: the SFX bus of the mix (lane audio-mix)
            var s = OpenCity.Audio.AudioMix.Route(go.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Sfx);
            s.clip = clip;
            s.loop = loop;
            s.playOnAwake = false;
            s.spatialBlend = 1f;
            s.dopplerLevel = 0f;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.minDistance = min;
            s.maxDistance = max;
            s.volume = volume;
            return s;
        }

        /// <summary>An explosion at <paramref name="at"/>.</summary>
        public void Explode(Vector3 at)
        {
            var s = blasts[nextBlast];
            nextBlast = (nextBlast + 1) % blasts.Count;
            s.transform.position = at;
            s.pitch = 0.92f + 0.16f * Random.value;
            s.Play();
            BlastsPlayed++;
        }

        /// <summary>A fire burning at <paramref name="at"/> this frame (call nearest first: only the pool's few are heard).</summary>
        public void Burning(Vector3 at)
        {
            if (firesUsed >= fires.Count) return;
            var s = fires[firesUsed++];
            s.transform.position = at;
            if (!s.isPlaying) { s.time = Random.value * (FireSeconds - 0.1f); s.Play(); FiresHeard++; }
        }

        void LateUpdate()
        {
            for (int i = firesUsed; i < fires.Count; i++) if (fires[i].isPlaying) fires[i].Stop();
            firesUsed = 0;
        }

        // ---- synthesis (seeded; CC0) ----

        static float[] Blast(System.Random rng)
        {
            int n = (int)(Rate * BlastSeconds);
            var d = new float[n];
            float low = 0f, mid = 0f, rumble = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                low += (white - low) * 0.02f;    // rumble band
                mid += (white - mid) * 0.25f;    // the crack
                rumble += (low - rumble) * 0.08f;
                float thumpF = 38f + 50f * Mathf.Exp(-t * 9f);
                float thump = Mathf.Sin(2f * Mathf.PI * thumpF * t) * Mathf.Exp(-t * 5f);
                float crack = mid * Mathf.Exp(-t * 14f) * Mathf.Min(1f, t * 900f);
                float tail = rumble * 9f * Mathf.Exp(-t * 1.6f) * Mathf.Min(1f, t * 30f);
                float s = thump * 0.9f + crack * 0.8f + tail * 0.7f;
                d[i] = Mathf.Clamp(s, -1f, 1f);
            }
            // a short fade-in and out, no clicks
            for (int i = 0; i < 64; i++) { d[i] *= i / 64f; d[n - 1 - i] *= i / 64f; }
            return d;
        }

        static float[] Fire(System.Random rng)
        {
            int fade = Rate / 10;
            int n = (int)(Rate * FireSeconds) + fade;
            var d = new float[n];
            float low = 0f, roar = 0f;
            for (int i = 0; i < n; i++)
            {
                float white = (float)rng.NextDouble() * 2f - 1f;
                low += (white - low) * 0.03f;
                roar += (low - roar) * 0.2f;
                d[i] = roar * 2.6f;
            }
            // crackles: short bright ticks at random
            int crackles = 70;
            for (int c = 0; c < crackles; c++)
            {
                int at = rng.Next(n);
                int len = 40 + rng.Next(160);
                float amp = 0.15f + 0.45f * (float)rng.NextDouble();
                for (int k = 0; k < len && at + k < n; k++)
                    d[at + k] += ((float)rng.NextDouble() * 2f - 1f) * amp * Mathf.Exp(-k / (len * 0.25f));
            }
            // loop seam: the extra 0.1 s at the end crossfades into the start, so the end runs on into the first sample
            for (int i = 0; i < fade; i++)
            {
                float w = (float)i / fade;
                d[i] = d[i] * w + d[n - fade + i] * (1f - w);
            }
            n -= fade;
            System.Array.Resize(ref d, n);
            for (int i = 0; i < n; i++) d[i] = Mathf.Clamp(d[i] * 0.8f, -1f, 1f);
            return d;
        }
    }
}
