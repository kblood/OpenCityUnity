using System.Collections.Generic;
using GameSystems.Soundscape;
using UnityEngine;
using UnityEngine.Audio;

namespace OpenCity.Audio
{
    /// <summary>
    /// The game's mix (BACKLOG 31): one AudioMixer (Resources/OpenCityAudio/OpenCityMix.mixer) with the buses Master, Music
    /// (the radio), SFX, Vehicles, Ambience and Voice (GameSystems Soundscape <see cref="MixBus"/>), each a group with an
    /// exposed volume ("MusicVolume", ..). Every AudioSource the game makes is routed to its bus with <see cref="Route"/>
    /// (an EditMode test fails on an AddComponent&lt;AudioSource&gt; that is not).
    ///
    /// The player's master level and the mute switch go to the listener through <see cref="AutomationMute.SetMasterVolume"/>,
    /// as before, so an automated run stays at AudioListener.volume 0 whatever the settings say. The mixer cannot bypass that
    /// (it feeds the listener), and as a second guard its own master group is held at -80 dB in an automated run.
    ///
    /// Levels persist in PlayerPrefs ("opencity.mix.&lt;bus&gt;", "opencity.mix.muted") when <see cref="Begin"/> is told so; an
    /// unattended session (tests, smokes) starts from the defaults and writes nothing.
    /// </summary>
    public static class AudioMix
    {
        public const string MixerResource = "OpenCityAudio/OpenCityMix", PrefsPrefix = "opencity.mix";

        static AudioMixer mixer;
        static bool loaded;
        static readonly Dictionary<string, AudioMixerGroup> groups = new Dictionary<string, AudioMixerGroup>();
        static MixLevels levels;

        /// <summary>Write level changes to PlayerPrefs (false in an unattended session).</summary>
        public static bool Persist { get; private set; }

        /// <summary>Domain reload is off: a new Play Mode session starts from the defaults and writes nothing until <see cref="Begin"/> says so.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Persist = false;
            levels?.Reset();
            loaded = false;
            mixer = null;
            groups.Clear();
        }

        /// <summary>The player's levels (defaults until <see cref="Begin"/> loads the saved ones).</summary>
        public static MixLevels Levels
        {
            get
            {
                if (levels == null)
                {
                    levels = new MixLevels();
                    levels.Changed += _ => { Apply(); Save(); };
                }
                return levels;
            }
        }

        /// <summary>The mixer, loaded once (null if it is missing: sources then play straight to the listener).</summary>
        public static AudioMixer Mixer
        {
            get
            {
                if (!loaded)
                {
                    loaded = true;
                    mixer = Resources.Load<AudioMixer>(MixerResource);
                    if (mixer == null) Debug.LogError("[AudioMix] no mixer at Resources/" + MixerResource);
                    else foreach (string bus in MixBus.All)
                        {
                            var found = mixer.FindMatchingGroups(bus);
                            foreach (var g in found) if (g.name == bus) { groups[bus] = g; break; }
                            if (!groups.ContainsKey(bus)) Debug.LogError("[AudioMix] the mixer has no group " + bus);
                        }
                }
                return mixer;
            }
        }

        /// <summary>A bus's mixer group (null without a mixer).</summary>
        public static AudioMixerGroup Group(string bus)
        {
            _ = Mixer;
            return groups.TryGetValue(bus, out var g) ? g : null;
        }

        /// <summary>The exposed volume parameter of a bus ("SFXVolume").</summary>
        public static string Parameter(string bus) => bus + "Volume";

        /// <summary>Sends a source to its bus; returns it.</summary>
        public static AudioSource Route(AudioSource source, string bus)
        {
            if (source != null) source.outputAudioMixerGroup = Group(bus);
            return source;
        }

        /// <summary>
        /// Starts a session's mix: the saved levels when <paramref name="persist"/> (a person's session), else the defaults; then
        /// applies them, and keeps applying them from <paramref name="owner"/> (a mixer ignores values set before its first frame).
        /// </summary>
        public static void Begin(GameObject owner, bool persist)
        {
            Persist = false; // loading must not write back
            Levels.Reset();
            if (persist)
                Levels.Load(PrefsPrefix, key => PlayerPrefs.HasKey(key) ? PlayerPrefs.GetFloat(key) : (double?)null);
            Persist = persist;
            Apply();
            if (owner != null && owner.GetComponent<AudioMixKeeper>() == null) owner.AddComponent<AudioMixKeeper>();
        }

        /// <summary>Sets one bus (0..1, rounded to 5 %), applies and saves it.</summary>
        public static void Set(string bus, float level) => Levels.Set(bus, level);

        /// <summary>Puts the levels on the listener (master, mute) and the mixer (the groups; its master at -80 dB in an automated run).</summary>
        public static void Apply()
        {
            AutomationMute.SetMasterVolume((float)Levels.Effective(MixBus.Master));
            var m = Mixer;
            if (m == null) return;
            m.SetFloat(Parameter(MixBus.Master), AutomationMute.Active ? (float)MixBus.SilentDb : 0f);
            foreach (string bus in MixBus.Groups) m.SetFloat(Parameter(bus), (float)Levels.Decibels(bus));
        }

        /// <summary>The mixer's value of an exposed parameter (dB), NaN if it has none.</summary>
        public static float Read(string bus)
        {
            var m = Mixer;
            return m != null && m.GetFloat(Parameter(bus), out float v) ? v : float.NaN;
        }

        static void Save()
        {
            if (!Persist || AutomationMute.Active) return; // a test or smoke never writes a person's settings
            Levels.Save(PrefsPrefix, (key, v) => PlayerPrefs.SetFloat(key, (float)v));
            PlayerPrefs.Save();
        }
    }

    /// <summary>Re-applies the mix on its first frames (a mixer drops values set before it runs) and keeps an automated run's mixer master silent.</summary>
    public sealed class AudioMixKeeper : MonoBehaviour
    {
        int frames;
        float next;

        void Update()
        {
            if (frames < 3) { frames++; AudioMix.Apply(); return; }
            if (!AutomationMute.Active || Time.unscaledTime < next) return;
            next = Time.unscaledTime + 1f;
            AutomationMute.Apply();
            if (AudioMix.Read(MixBus.Master) > MixBus.SilentDb + 0.5f) AudioMix.Apply();
        }
    }
}
