using System;
using UnityEngine;

namespace OpenCity.City
{
    /// <summary>
    /// Whether the look kit (OpenCity.Look's CityLook) dresses the imported tiles. Off for U1's own city-* smoke routes, which
    /// measure the importer's flat-colour tiles against the browser's minimap, and for any run started with --no-look.
    /// </summary>
    public static class CityDressing
    {
        /// <summary>Set before CityBoot loads to keep the tiles as imported.</summary>
        public static bool Suppressed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() => Suppressed = false;

        public static bool Enabled => !Suppressed && Array.IndexOf(Environment.GetCommandLineArgs(), "--no-look") < 0;
    }
}
