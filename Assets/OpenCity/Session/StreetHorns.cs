using System;
using GameSystems.Reactions;
using GameSystems.Soundscape;
using OpenCity.Audio;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane street-reactions: the horns of the traffic, each heard from its own car with its class's voice (<see cref="CarHorn.ProfileOf"/>) and
    /// following it. Few at a time and few a minute: the kit's <see cref="HornVoices"/> says which are heard and for how long (a tap
    /// first, longer when the same driver has to ask again).
    /// </summary>
    public sealed class StreetHorns : MonoBehaviour
    {
        /// <summary>The horn's level by the car, and where it is full and gone (m).</summary>
        public const float Level = 0.6f, Near = 5f, Far = 90f;

        public sealed class Voice
        {
            public string Id;
            public AudioSource Source;
            public readonly HornEnvelope Envelope = new HornEnvelope();
            public float Until, Gain;
            public bool Busy => Id != null;
        }

        public readonly HornVoices Rules = new HornVoices();
        /// <summary>The ears: the distance to a car counts from here.</summary>
        public Transform Ears;
        /// <summary>Where car <c>id</c> is now (engine); null when it is gone (the horn stays where it was).</summary>
        public Func<string, Vector3?> At;
        public Voice[] Voices { get; private set; } = Array.Empty<Voice>();
        public int Playing { get; private set; }
        public string LastId { get; private set; }
        public float LastSeconds { get; private set; }

        void Awake()
        {
            Voices = new Voice[HornVoices.Voices];
            for (int i = 0; i < Voices.Length; i++)
            {
                var go = new GameObject("Street horn " + i);
                go.transform.SetParent(transform, false);
                var s = AudioMix.Route(go.AddComponent<AudioSource>(), MixBus.Vehicles);
                s.playOnAwake = false;
                s.loop = true;
                s.spatialBlend = 1f;
                s.rolloffMode = AudioRolloffMode.Linear;
                s.minDistance = Near;
                s.maxDistance = Far;
                s.dopplerLevel = 0f;
                s.volume = 0f;
                Voices[i] = new Voice { Source = s };
            }
        }

        /// <summary>Car <paramref name="id"/> of model <paramref name="model"/> at <paramref name="at"/> honks; false when it is not heard.
        /// <paramref name="answer"/>: it answers the player (always, while a voice is free); <paramref name="idle"/>: it only grumbles in
        /// a queue the player has no part in (only near by, and never over another horn).</summary>
        public bool Honk(string id, string model, Vector3 at, bool answer = false, bool idle = false)
        {
            float d = Ears != null ? Vector3.Distance(Ears.position, at) : 0f;
            if (idle && (Playing > 0 || d > HornVoices.Range * 0.5)) return false;
            foreach (var v in Voices) if (v.Id == id) return false;
            float seconds = (float)Rules.Ask(id, Time.time, d, Playing, answer);
            if (seconds <= 0f) return false;
            foreach (var v in Voices)
            {
                if (v.Busy) continue;
                var profile = CarHorn.ProfileOf(model);
                v.Source.clip = Resources.Load<AudioClip>(CarHorn.ClipFolder + profile.Voice);
                v.Source.pitch = (float)profile.Pitch;
                v.Gain = (float)profile.Gain * Level;
                v.Source.transform.position = at + Vector3.up;
                v.Id = id;
                v.Until = Time.time + seconds;
                Playing++;
                LastId = id;
                LastSeconds = seconds;
                return true;
            }
            return false;
        }

        void Update()
        {
            foreach (var v in Voices)
            {
                if (!v.Busy) continue;
                float level = (float)v.Envelope.Step(Time.time < v.Until, Time.deltaTime);
                v.Source.volume = level * v.Gain;
                var at = At?.Invoke(v.Id);
                if (at.HasValue) v.Source.transform.position = at.Value + Vector3.up;
                if (level > 0f)
                {
                    if (!v.Source.isPlaying && v.Source.clip != null) v.Source.Play();
                }
                else if (Time.time >= v.Until)
                {
                    v.Source.Stop();
                    v.Id = null;
                    Playing--;
                }
            }
        }
    }
}
