using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenCity.City;
using OpenCity.CityData;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace OpenCity.Player
{
    /// <summary>
    /// Smoke route player-city: the player-walk player on U1's imported city with U2's look (CityBoot, every tile loaded,
    /// every core tile dressed), on the browser build's own walking spot, driven only by real Input System device events like
    /// player-walk. The browser reference (tools/character/browser-walk-shots.mjs) walks the same route with the same keys:
    /// from the sidewalk spawn nearest the downtown district's centre (the export anchor downtown-street), south (-z, JS
    /// frame) along the sidewalk: walk, down the kerb onto the zebra crossing of street u2, over it and up the far kerb,
    /// sprint, release until the player has really stopped (planar speed under <see cref="StopSpeed"/>), settle, a 180 degree
    /// turn (S); then on the plaza (anchor plaza-centre) a short walk toward the market and a stop. Chase-camera shots at each
    /// stage carry the browser's names; side-view sequences record the kerb down, the crossing and the kerb up. Fails (exit 10) when a
    /// contact window drifts more than 5 cm, when the player does not step down onto the crossing and back up, does not
    /// sprint, does not stop, does not turn in place, or misses a mark within its time.
    /// </summary>
    public sealed partial class PlayerRoute
    {
        // JS frame (the browser's and the export's: Unity x = -JS x, yaw = -JS yaw). The spot, kerbs and plaza are from the
        // export at the pinned commit: tile 1_1 slabs end at z 258.43 and start again at 246.93 (road u2 between, with its
        // zebra at x 295.6..297.3); nothing stands on the line x 295.6 from the spot down to a bench at z 175.5.
        public const double CitySpotX = 295.598, CitySpotY = 0.16, CitySpotZ = 277.679;
        public const double CityKerbNorth = 258.43, CityKerbSouth = 246.93, CityCrossing = 252.68;
        public const double PlazaX = 72.97, PlazaY = 0.16, PlazaZ = 90.791;
        /// <summary>A player slower than this (m/s) has stopped.</summary>
        public const float StopSpeed = 0.05f;

        FloatingOrigin origin;
        CityStreamer streamer;
        double cityLoadSeconds, cityDressSeconds;
        int tilesCore, tilesDressed, originShifts;
        bool lookOn;
        float crossingMinY = float.MaxValue, afterKerbUpY = -1f, stopSeconds = -1f, plazaStopSeconds = -1f;

        Vector3 Engine(double jsX, double y, double jsZ) => origin.ToEngine(-jsX, y, jsZ);

        double JsZ()
        {
            origin.ToWorld(motor.transform.position, out _, out _, out double z);
            return z;
        }

        IEnumerator PrepareCity(GameObject prefab)
        {
            if (CityManifest.Load() == null) { Fail(9, "no CityManifest in the build (a --no-city build has no city)"); yield break; }
            var load = SceneManager.LoadSceneAsync(CityRoute.BootScene, LoadSceneMode.Single);
            if (load == null) { Fail(9, $"scene {CityRoute.BootScene} is not in the build"); yield break; }
            while (!load.isDone) yield return null;
            streamer = FindAnyObjectByType<CityStreamer>();
            origin = FindAnyObjectByType<FloatingOrigin>();
            cam = Camera.main;
            if (streamer == null || origin == null || cam == null) { Fail(9, "CityBoot lacks its CityStreamer, FloatingOrigin or main camera"); yield break; }
            streamer.streamInUpdate = false;
            double started = Time.realtimeSinceStartupAsDouble;
            yield return streamer.LoadAll();
            cityLoadSeconds = Time.realtimeSinceStartupAsDouble - started;

            // U2's look (CityLook, in OpenCity.Look, which this assembly cannot reference) dresses one core tile a frame from
            // its Update and tags it with a LookTile; wait for every core tile.
            started = Time.realtimeSinceStartupAsDouble;
            var roots = FindObjectsByType<TileRoot>(FindObjectsSortMode.None).Where(r => !r.context).ToList();
            tilesCore = roots.Count;
            lookOn = CityDressing.Enabled;
            if (lookOn)
            {
                float until = Time.realtimeSinceStartup + 90f;
                while ((tilesDressed = roots.Count(r => r != null && r.GetComponent("LookTile") != null)) < tilesCore && Time.realtimeSinceStartup < until)
                    yield return null;
                if (tilesDressed < tilesCore) { Fail(9, $"the look dressed {tilesDressed} of {tilesCore} core tiles in 90 s"); yield break; }
            }
            cityDressSeconds = Time.realtimeSinceStartupAsDouble - started;
            Physics.SyncTransforms();

            if (!Spawn(prefab, Engine(CitySpotX, CitySpotY + 0.02, CitySpotZ), CityPlacement.YawDegrees(Math.PI))) yield break;
            origin.focus = motor.transform;
            streamer.focus = motor.transform;
            origin.Shifted += OnOriginShifted;

            // CityBoot's camera (its URP data, the tier Volume, sky and fog stay as the look set them) is the chase camera.
            cam.nearClipPlane = 0.05f;
            follow = cam.gameObject.AddComponent<PlayerCamera>();
            follow.target = motor;
            LiveInput();
        }

        void OnOriginShifted(Vector3 delta)
        {
            originShifts++;
            feet?.Shift(delta);
            follow?.Snap();
        }

        IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.time + seconds;
            while (!done() && Time.time < end) yield return null;
            if (!done()) Fail(FailCode, $"the player did not {what} within {seconds:0.#} s");
        }

        /// <summary>Waits until the player has stopped; returns through <paramref name="took"/> how long that took (-1: never).</summary>
        IEnumerator UntilStopped(Action<float> took)
        {
            float t0 = Time.time;
            yield return Until(() => motor.PlanarSpeed < StopSpeed, 3f, "stop");
            took(motor.PlanarSpeed < StopSpeed ? Time.time - t0 : -1f);
        }

        IEnumerator CityScript()
        {
            Segment("idle");
            yield return Wait(0.8f);
            yield return Shot("idle");

            Segment("walk");
            Keys(Key.W);
            yield return Wait(2.0f);
            for (int k = 1; k <= 3; k++) { yield return Shot($"walk-{k}"); yield return Wait(0.13f); }
            yield return Until(() => JsZ() <= CityKerbNorth + KerbSequenceLead, 15f, "reach the kerb");
            Segment("kerb-down");
            yield return Sequence("kerb-down", 30, left: true, focusAt: KerbFocus(CityKerbNorth - 0.1, CitySpotY), distance: 3.8f);
            yield return Until(() => JsZ() <= CityKerbNorth - 1.0, 4f, "step off the kerb");
            yield return Shot("kerb-down");
            Segment("crossing");
            yield return Until(() => JsZ() <= CityCrossing, 6f, "reach the middle of the crossing");
            yield return Shot("crossing");
            // Side view over the zebra stripes: the swing foot passes low over the paint (the marking decals once painted the
            // shoe and the trouser hem on HIGH; RenderLayers keeps characters out of their mask).
            yield return Sequence("crossing", SequenceFrames, left: true);
            yield return Until(() => JsZ() <= CityKerbSouth + KerbSequenceLead, 6f, "reach the far kerb");
            Segment("kerb-up");
            yield return Sequence("kerb-up", 30, left: true, focusAt: KerbFocus(CityKerbSouth - 0.1, CitySpotY), distance: 3.8f);
            yield return Until(() => JsZ() <= CityKerbSouth - 1.0, 4f, "step up the kerb");
            afterKerbUpY = motor.transform.position.y;
            yield return Shot("kerb-up");

            Segment("sprint");
            Keys(Key.W, Key.LeftShift);
            yield return Wait(1.8f);
            for (int k = 1; k <= 3; k++) { yield return Shot($"sprint-{k}"); yield return Wait(0.09f); }

            Segment("stop");
            Release();
            yield return UntilStopped(s => stopSeconds = s);
            yield return Shot("stop");
            yield return Wait(1.5f);
            yield return Shot("stop-settled");

            Segment("turn");
            Keys(Key.S);                     // 180 degrees from standing: a turn in place, as in the browser's capture
            yield return Wait(0.35f);
            yield return Shot("turn-180");
            Release();
            yield return Wait(1.2f);
            yield return Shot("turn-settled");

            // The plaza: in front of the market, a few steps toward it and a stop.
            feet.FlushStances();
            Segment("plaza");
            motor.Teleport(Engine(PlazaX, PlazaY + 0.02, PlazaZ), CityPlacement.YawDegrees(0));
            feet.ResetFeet();
            follow.Snap();
            Physics.SyncTransforms();
            yield return Wait(1.5f);
            yield return Shot("plaza-idle");
            Keys(Key.W);
            yield return Wait(2.0f);
            yield return Shot("plaza-walk");
            Release();
            yield return UntilStopped(s => plazaStopSeconds = s);
            yield return Shot("plaza-stop");
            yield return Wait(1.2f);
            yield return Shot("plaza-settled");

            Segment("end");
            yield return Wait(0.5f);
            feet.FlushStances();
            measuring = false;
            Done = true;
        }

        /// <summary>A kerb sequence starts this far (m) before the kerb's edge: 30 frames at a walk then end about 0.8 m past it.</summary>
        const double KerbSequenceLead = 1.1;

        /// <summary>
        /// Where a kerb sequence's fixed camera looks: the kerb's edge (JS z <paramref name="jsZ"/>, just past it on the way)
        /// on the player's line, at hip height over the sidewalk, so the step over the edge is in the middle of the frame
        /// (filmed from the player at the start it showed only at the frame's edge).
        /// </summary>
        Vector3 KerbFocus(double jsZ, double sidewalkY)
        {
            origin.ToWorld(motor.transform.position, out double jsX, out _, out _);
            return Engine(-jsX, sidewalkY + 0.78, jsZ);
        }

        /// <summary>Per frame on the city route: the lowest the player stood on the crossing.</summary>
        void TrackCity(Vector3 p)
        {
            if (segment == "crossing" && motor.Grounded) crossingMinY = Mathf.Min(crossingMinY, p.y);
        }

        void AppendCity(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            float lowest = crossingMinY == float.MaxValue ? -1f : crossingMinY;
            sb.Append(string.Format(inv,
                ",\"city\":{{\"spotJs\":[{0},{1},{2}],\"headingJsYaw\":3.14159,\"plazaJs\":[{3},{4},{5}],\"loadAllSeconds\":{6:0.00},\"look\":{7},\"tilesCore\":{8},\"tilesDressed\":{9},\"dressSeconds\":{10:0.00},\"originShifts\":{11}" +
                ",\"kerbs\":{{\"northJsZ\":{12},\"southJsZ\":{13},\"sidewalkY\":{14},\"crossingLowestY\":{15:0.000},\"afterKerbUpY\":{16:0.000}}}" +
                ",\"stop\":{{\"belowMps\":{17},\"secondsToStop\":{18:0.00},\"plazaSecondsToStop\":{19:0.00}}}}}",
                CitySpotX, CitySpotY, CitySpotZ, PlazaX, PlazaY, PlazaZ, cityLoadSeconds, lookOn ? "true" : "false", tilesCore, tilesDressed, cityDressSeconds, originShifts,
                CityKerbNorth, CityKerbSouth, CitySpotY, lowest, afterKerbUpY, StopSpeed, stopSeconds, plazaStopSeconds));
            if (lowest < 0f || lowest > CitySpotY - 0.1f) Fail(FailCode, $"the player did not step down the kerb onto the crossing (lowest y there {lowest:0.000})");
            if (afterKerbUpY < CitySpotY - 0.03f) Fail(FailCode, $"the player did not step back up the far kerb (y {afterKerbUpY:0.000})");
        }
    }
}
