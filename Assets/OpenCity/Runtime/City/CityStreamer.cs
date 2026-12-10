using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.City
{
    /// <summary>
    /// Streams the imported tile scenes additively around a focus: a tile loads when the focus comes within
    /// <see cref="loadRadius"/> of its bounds and unloads beyond <see cref="unloadRadius"/>. Each loaded tile's root is placed
    /// for the current floating origin. Scenes load by path (Build Settings scenes in a player; in the editor's play mode the
    /// generated scenes load straight from the project). Load times are kept for the Build Settings vs Addressables call (plan 3).
    /// </summary>
    public sealed class CityStreamer : MonoBehaviour
    {
        public CityManifest manifest;
        public FloatingOrigin origin;
        public Transform focus;
        public float loadRadius = 420f;
        public float unloadRadius = 560f;
        [Tooltip("Tiles requested at once.")]
        public int maxConcurrent = 2;
        public bool streamInUpdate = true;

        public sealed class TileState
        {
            public CityManifest.Tile Tile;
            public AsyncOperation Op;
            public Scene Scene;
            public TileRoot Root;
            public bool Loaded, Unloading;
            public double RequestedMs, ActivatedMs, LoadMs;
        }

        readonly Dictionary<string, TileState> states = new Dictionary<string, TileState>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly List<GameObject> rootBuffer = new List<GameObject>();

        public IReadOnlyDictionary<string, TileState> States => states;
        public readonly List<(string key, double ms)> LoadTimes = new List<(string, double)>();

        void Awake()
        {
            if (manifest == null) manifest = CityManifest.Load();
        }

        void OnEnable()
        {
            if (origin == null) origin = FloatingOrigin.Active;
            if (origin != null) origin.Shifted += OnShifted;
        }

        void OnDisable()
        {
            if (origin != null) origin.Shifted -= OnShifted;
        }

        void OnShifted(Vector3 _)
        {
            // Loaded roots were moved with every other scene root; a tile still loading is placed when it activates.
        }

        void Update()
        {
            if (!streamInUpdate || manifest == null || focus == null) return;
            JsFocus(out double fx, out double fz);
            int inFlight = 0;
            foreach (var s in states.Values) if (s.Op != null && !s.Loaded && !s.Unloading) inFlight++;
            foreach (var t in manifest.tiles)
            {
                double d = CityManifest.Distance(t, fx, fz);
                states.TryGetValue(t.key, out var state);
                if (d <= loadRadius && (state == null || (!state.Loaded && state.Op == null)) && inFlight < maxConcurrent) { Request(t); inFlight++; }
                else if (d > unloadRadius && state != null && state.Loaded && !state.Unloading) Unload(state);
            }
            Poll();
        }

        /// <summary>The focus as a JS-frame ground point (Unity x mirrored back, origin added).</summary>
        public void JsFocus(out double jsX, out double jsZ)
        {
            var p = focus.position;
            double ox = origin != null ? origin.OriginX : 0, oz = origin != null ? origin.OriginZ : 0;
            jsX = -(p.x + ox);
            jsZ = p.z + oz;
        }

        public TileState Request(CityManifest.Tile t)
        {
            if (states.TryGetValue(t.key, out var existing) && (existing.Op != null || existing.Loaded)) return existing;
            var state = new TileState { Tile = t, RequestedMs = clock.Elapsed.TotalMilliseconds };
            states[t.key] = state;
#if UNITY_EDITOR
            if (!Application.isPlaying) throw new InvalidOperationException("CityStreamer loads scenes in play mode only");
            state.Op = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(t.scenePath, new LoadSceneParameters(LoadSceneMode.Additive));
#else
            state.Op = SceneManager.LoadSceneAsync(t.scenePath, LoadSceneMode.Additive);
#endif
            if (state.Op == null) throw new InvalidOperationException($"cannot load tile scene {t.scenePath} (is it in the build?)");
            return state;
        }

        void Poll()
        {
            foreach (var s in states.Values)
            {
                if (s.Loaded || s.Op == null || !s.Op.isDone) continue;
                s.Scene = SceneManager.GetSceneByPath(s.Tile.scenePath);
                s.Scene.GetRootGameObjects(rootBuffer);
                foreach (var go in rootBuffer) if (go.TryGetComponent(out TileRoot root)) s.Root = root;
                if (s.Root != null) s.Root.Place(origin != null ? origin.OriginX : 0, origin != null ? origin.OriginZ : 0);
                s.Loaded = true;
                s.ActivatedMs = clock.Elapsed.TotalMilliseconds;
                s.LoadMs = s.ActivatedMs - s.RequestedMs;
                LoadTimes.Add((s.Tile.key, s.LoadMs));
            }
        }

        void Unload(TileState s)
        {
            s.Unloading = true;
            var op = SceneManager.UnloadSceneAsync(s.Scene);
            if (op == null) { s.Unloading = false; return; }
            op.completed += _ => states.Remove(s.Tile.key);
        }

        /// <summary>Loads the named tiles (all of them when null) and waits until each root is placed.</summary>
        public IEnumerator LoadAll(IEnumerable<string> keys = null)
        {
            if (manifest == null) manifest = CityManifest.Load();
            var wanted = new List<TileState>();
            if (keys == null) foreach (var t in manifest.tiles) wanted.Add(Request(t));
            else foreach (string k in keys) { var t = manifest.Find(k); if (t != null) wanted.Add(Request(t)); }
            for (;;)
            {
                Poll();
                if (wanted.TrueForAll(w => w.Loaded)) yield break;
                yield return null;
            }
        }

        public bool AllLoaded(IEnumerable<string> keys)
        {
            foreach (string k in keys) if (!states.TryGetValue(k, out var s) || !s.Loaded) return false;
            return true;
        }
    }
}
