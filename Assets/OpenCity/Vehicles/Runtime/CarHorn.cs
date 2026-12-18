using GameSystems.Soundscape;
using OpenCity.Audio;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// The driven car's horn (BACKLOG 33): held on H or the gamepad's left stick press. A horn per car class (GameSystems
    /// Soundscape <see cref="Horns"/>: the hatch a bright beep, the coupe a dual tone, the SUV a deep one), a CC0 recorded
    /// loop (Resources/OpenCityAudio/horns, tools/audio/ambience-recordings.py) that sounds as long as the key is held, with
    /// the <see cref="HornEnvelope"/>'s attack and release (a tap still beeps). Plays into the Vehicles bus; the source is made
    /// on the first press.
    /// </summary>
    public sealed class CarHorn
    {
        public const string ClipFolder = "OpenCityAudio/horns/horn_";
        /// <summary>The horn's level at full envelope, under the profile's gain (the engine plays at 0.2-0.5).</summary>
        public const float Level = 0.85f;

        readonly GameObject host;
        readonly HornEnvelope envelope = new HornEnvelope();
        AudioSource source;

        public HornProfile Profile { get; }
        public AudioSource Source => source;
        public int Blasts => envelope.Blasts;
        public bool Sounding => envelope.Sounding;
        public float Gain => source != null ? source.volume : 0f;

        public CarHorn(GameObject host, string carId)
        {
            this.host = host;
            Profile = Horns.For(carId);
        }

        public void Update(bool pressed, float dt)
        {
            if (pressed && source == null) Build();
            float level = (float)envelope.Step(pressed, dt);
            if (source == null) return;
            source.volume = level * (float)Profile.Gain * Level;
            if (level > 0f && !source.isPlaying && source.clip != null) source.Play();
            else if (level <= 0f && source.isPlaying) source.Stop();
        }

        public void Silence()
        {
            envelope.Stop();
            if (source == null) return;
            source.volume = 0f;
            source.Stop();
        }

        void Build()
        {
            var clip = Resources.Load<AudioClip>(ClipFolder + Profile.Voice);
            if (clip == null) Debug.LogWarning("[horn] no Resources/" + ClipFolder + Profile.Voice);
            source = AudioMix.Route(host.AddComponent<AudioSource>(), MixBus.Vehicles);
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 0f; // the player's own car, like its engine
            source.dopplerLevel = 0f;
            source.pitch = (float)Profile.Pitch;
            source.volume = 0f;
        }
    }
}
