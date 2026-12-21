using System;
using System.Collections;
using System.Linq;
using OpenCity.City;
using OpenCity.CityData;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.Look
{
    /// <summary>
    /// The imported city, ready to play in: CityBoot loaded, its streamer, floating origin, look and camera found, the look's light set,
    /// the tiles there and dressed. The game's start (OpenCity.Session.PlaySession) and the smoke routes load it through here, so what a
    /// route measures is what the player gets. <see cref="Code"/> and <see cref="Problem"/> say why it failed (the smoke's exit codes:
    /// 9 the city is not in the build, 1 the look did not start).
    /// </summary>
    public sealed class CitySetup
    {
        public const int Missing = 9;

        public CityManifest Manifest { get; private set; }
        public CityStreamer Streamer { get; private set; }
        public FloatingOrigin Origin { get; private set; }
        /// <summary>Null when CityBoot has none; not <see cref="CityLook.Ready"/> with --no-look.</summary>
        public CityLook Look { get; private set; }
        public Camera Cam { get; private set; }
        public int Code { get; private set; }
        public string Problem { get; private set; }
        public bool Ok => Code == 0;
        public float LoadSeconds { get; private set; }

        bool Fail(int code, string problem)
        {
            Code = code;
            Problem = problem;
            return false;
        }

        /// <summary>
        /// Loads the city. <paramref name="night"/> 0 to 1; <paramref name="hour"/> negative: noon by day, midnight by night. With
        /// <paramref name="streamRound"/> (JS x, z) only the tiles within the streamer's load radius of that point load here and the streamer goes on
        /// round its focus; without it every tile loads and streaming stays off (most smoke routes). <paramref name="progress"/> gets 0 to 1.
        /// </summary>
        public IEnumerator Load(float night = 0f, float hour = -1f, Vector2? streamRound = null, Action<float> progress = null, Action<CityStreamer> tune = null)
        {
            double started = Time.realtimeSinceStartupAsDouble;
            Manifest = CityManifest.Load();
            if (Manifest == null) { Fail(Missing, "no CityManifest in the build (a --no-city build has no city)"); yield break; }
            var load = SceneManager.LoadSceneAsync(CityRoute.BootScene, LoadSceneMode.Single);
            if (load == null) { Fail(Missing, $"scene {CityRoute.BootScene} is not in the build"); yield break; }
            while (!load.isDone) { progress?.Invoke(load.progress * 0.1f); yield return null; }
            Streamer = UnityEngine.Object.FindAnyObjectByType<CityStreamer>();
            Origin = UnityEngine.Object.FindAnyObjectByType<FloatingOrigin>();
            Look = UnityEngine.Object.FindAnyObjectByType<CityLook>();
            Cam = Camera.main;
            if (Streamer == null || Origin == null || Cam == null) { Fail(Missing, "CityBoot lacks its CityStreamer, FloatingOrigin or main camera"); yield break; }
            if (Look != null && CityDressing.Enabled)
            {
                Look.Night = night;
                Look.ClockHour = hour >= 0f ? hour : night >= 0.5f ? 0f : 12f;
                if (!Look.Init()) { Fail(1, "look init failed: " + Look.Problem); yield break; }
            }
            Streamer.streamInUpdate = false;
            tune?.Invoke(Streamer);
            string[] wanted = streamRound is Vector2 at
                ? Manifest.tiles.Where(t => CityManifest.Distance(t, at.x, at.y) <= Streamer.loadRadius).Select(t => t.key).ToArray()
                : Manifest.tiles.Select(t => t.key).ToArray();
            var loading = Streamer.LoadAll(wanted);
            while (loading.MoveNext())
            {
                progress?.Invoke(0.1f + 0.8f * Streamer.States.Values.Count(s => s.Loaded) / Mathf.Max(1, wanted.Length));
                yield return loading.Current;
            }
            if (Look != null && Look.Ready) { Look.DressPending(); Look.Apply(); }
            Physics.SyncTransforms();
            Streamer.streamInUpdate = streamRound.HasValue;
            LoadSeconds = (float)(Time.realtimeSinceStartupAsDouble - started);
            progress?.Invoke(1f);
        }

        // ---- the JS frame (the browser's and the export's: x east, z south, yaw 0 along +z) and engine space ----

        public Vector3 Engine(double jsX, double y, double jsZ) => Origin.ToEngine(-jsX, y, jsZ);

        public Vector2 Js(Vector3 engine)
        {
            Origin.ToWorld(engine, out double x, out _, out double z);
            return new Vector2((float)-x, (float)z);
        }

        public static float JsYaw(Transform t) => Mathf.Atan2(-t.forward.x, t.forward.z);

        public static Quaternion UnityYaw(double jsYaw) => Quaternion.Euler(0f, CityPlacement.YawDegrees(jsYaw), 0f);

        /// <summary>The ground under a JS point in engine space (the height 0 where there is none); vehicles are not ground.</summary>
        public Vector3 Ground(double jsX, double jsZ, int mask = Physics.DefaultRaycastLayers & ~Tiers.PhysicsLayers.VehicleMask & ~Tiers.PhysicsLayers.StreetSolidMask)
        {
            Vector3 p = Engine(jsX, 0, jsZ);
            if (Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 80f, mask, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
            return p;
        }
    }
}
