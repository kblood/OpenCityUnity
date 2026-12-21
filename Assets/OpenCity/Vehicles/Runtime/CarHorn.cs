using System.Collections.Generic;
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
    /// on the first press. A car whose id's last word is no Horns class gets its class from <see cref="Classes"/>.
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
            Profile = ProfileOf(carId);
        }

        /// <summary>
        /// BACKLOG 24's cars by class, where the id's last word is none of <see cref="Horns.Known"/> (the kit would give each the sedan's):
        /// the luxury saloon is a sedan, the mid-engine GT a coupe, the box truck a truck (the browser's catalog.js names them
        /// Linden Saloon, Skarv GT, Tolvan Box Truck).
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> Classes = new Dictionary<string, string>
        {
            ["linden_saloon"] = "sedan",
            ["skarv_gt"] = "coupe",
            ["tolvan_box"] = "truck",
        };

        /// <summary>The horn of <paramref name="carId"/>: <see cref="Horns.For"/> of its class (a class name is its own id's last word).</summary>
        public static HornProfile ProfileOf(string carId) => Horns.For(carId != null && Classes.TryGetValue(carId, out string c) ? c : carId);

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
