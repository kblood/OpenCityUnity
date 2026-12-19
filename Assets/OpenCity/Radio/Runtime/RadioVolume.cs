using GameSystems.Soundscape;
using OpenCity.Audio;

namespace OpenCity.Radio
{
    /// <summary>
    /// The master and music volumes as the radio and the pause menu knew them, now two buses of the game's mix
    /// (<see cref="AudioMix"/>, lane audio-mix): master goes to the listener (<see cref="AutomationMute.SetMasterVolume"/>, so an
    /// automated run stays at 0), music is the Music bus the radio plays into. Defaults: master 100 %, music 70 % (the old
    /// 0.7 / 0.6 under-drove everything; the mixer's buses now set the balance).
    /// </summary>
    public static class RadioVolume
    {
        public const float Step = (float)MixBus.Step;

        public static float Master
        {
            get => (float)AudioMix.Levels.Level(MixBus.Master);
            set => AudioMix.Set(MixBus.Master, value);
        }

        /// <summary>Puts the mix on the listener and the mixer (at the start of a session and on every change).</summary>
        public static void Apply() => AudioMix.Apply();

        public static float Music
        {
            get => (float)AudioMix.Levels.Level(MixBus.Music);
            set => AudioMix.Set(MixBus.Music, value);
        }

        /// <summary>The radio's own gain: 1 when its sources play into the Music bus (which carries the level), else the level itself.</summary>
        public static float Radio => AudioMix.Group(MixBus.Music) != null ? 1f : (float)AudioMix.Levels.Effective(MixBus.Music);
    }
}
