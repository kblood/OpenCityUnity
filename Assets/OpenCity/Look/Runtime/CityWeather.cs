using GameSystems.Weather;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// Lane weather (BACKLOG 36, 37, 39): what the city's weather means for the rest of the game, set once a frame by
    /// <see cref="CityLook"/> from its weather (com.gamesystems.weather PlayWeather): the road's grip for the tyres (wet road,
    /// GameSystems WetRoad), whether the lamps are switched on (the night, or the gloom of overcast and rain, through a
    /// LampSwitch with hysteresis) and the sky's blend. Without a city look it reads dry, clear and unlit.
    /// </summary>
    public static class CityWeather
    {
        /// <summary>The tyres' grip multiplier on the road (1 dry .. 0.72 in settled rain); the player's cars and bikes drive on it.</summary>
        public static float Grip { get; internal set; } = 1f;
        /// <summary>The lamps are switched on: street lamps, and the head lamps of the cars the player drives (auto lights).</summary>
        public static bool LampsOn { get; internal set; }
        /// <summary>The weather's lamp level 0..1 (it fades in over the switch's FadeS).</summary>
        public static float LampLevel { get; internal set; }
        /// <summary>The sky's gloom 0 (clear) .. 1 (rain), the rain 0..1 of the rain preset and the sun's share.</summary>
        public static SkyBlend Sky { get; internal set; } = new SkyBlend(0, 0, 1);
        /// <summary>The weather kind the sky is going to (clear, overcast, rain, ...); empty without a city look.</summary>
        public static string Kind { get; internal set; } = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            Grip = 1f;
            LampsOn = false;
            LampLevel = 0f;
            Sky = new SkyBlend(0, 0, 1);
            Kind = "";
        }
    }
}
