using System;
using System.Collections.Generic;
using GameSystems.Signage;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane world-signs: lettering on the city's signs. The boards in the city export (the storefront fascias, the police stations'
    /// bands and entrance boards) are lettered from Resources/OpenCitySigns/signs.json (tools/signs.mjs writes it); the hosts letter
    /// their own boards in code through <see cref="Letter"/> (Wren Flat Motors' lot sign and booth band, the garages' name boards).
    ///
    /// One mesh per sign, built once: a quad per glyph from a signed-distance atlas of Fira Sans Bold (SIL OFL-1.1, baked by
    /// tools/signs/sign_atlas.py into SignAtlas.bytes and SignFont.json), drawn with one of two shared URP Lit materials (light or
    /// dark ink, alpha-clipped at the outline), no shadows, no probes. GameSystems.Signage places the lettering on the board's
    /// street face, fits it and gives each sign a draw range per tier (a fascia 40 m on MINIMAL, 160 m on HIGH); five times a second
    /// the signs past their range are deactivated. Signs are kept out of the GPU Resident Drawer (<see cref="KeepOffGrd"/>). Nothing per frame otherwise.
    /// </summary>
    public sealed class WorldSigns : MonoBehaviour
    {
        public const string Folder = "OpenCitySigns/";
        public const string Schema = "opencity-unity.signs.v1";
        /// <summary>Seconds between two culling passes.</summary>
        public const float Period = 0.2f;

        /// <summary>One lettered face.</summary>
        public sealed class Sign
        {
            public string Id, Text, Kind;
            public MeshRenderer Renderer;
            public Transform Transform;
            /// <summary>Cap height of the lettering (m), for its draw range.</summary>
            public float Cap;
            public bool Dark;
            /// <summary>Lines the text was laid out on.</summary>
            public int Lines;
            /// <summary>
            /// Whether the lettering is drawn: culling deactivates the sign's object rather than its renderer. With the GPU Resident
            /// Drawer a renderer switched off after it had been drawn kept drawing in the MINIMAL far shot (lane world-signs, shops
            /// smoke 2026-12-21: 0 of 28 enabled, four plaza fascias lettered 45 m away); an inactive object is never drawn.
            /// </summary>
            public bool Drawn => Transform != null && Transform.gameObject.activeSelf;
            internal void Draw(bool on) { if (Transform != null && Transform.gameObject.activeSelf != on) Transform.gameObject.SetActive(on); }
        }

        /// <summary>JS frame to engine (the session's City.Engine).</summary>
        public Func<double, double, double, Vector3> Engine;
        /// <summary>Makes an object a root of the city's scene, so the floating origin moves it.</summary>
        public Action<GameObject> Rooted;
        /// <summary>Where the camera is (engine); null or unset: Camera.main.</summary>
        public Func<Vector3?> Eye;

        public readonly List<Sign> Signs = new List<Sign>();
        /// <summary>Signs drawn after the last culling pass.</summary>
        public int Shown { get; private set; }
        /// <summary>The tier index (SignCulling.Tiers) of the last culling pass.</summary>
        public int TierIndex { get; private set; } = -1;
        /// <summary>Signs kept out of the GPU Resident Drawer (all of them when the engine's switch is there; see <see cref="KeepOffGrd"/>).</summary>
        public int OffGrd { get; private set; }

        static System.Reflection.PropertyInfo grdSwitch;
        static bool grdLooked;

        /// <summary>
        /// Keeps a sign out of the GPU Resident Drawer, as URP's own DisallowGPUDrivenRendering does (MeshRenderer.allowGPUDrivenRendering
        /// is internal, so by reflection; link.xml beside this file keeps it in IL2CPP builds). With the drawer the MINIMAL far shot showed
        /// the four plaza fascias lettered 45 m away with every sign's object inactive (lane world-signs, shops smoke 2026-12-21): the
        /// drawer kept drawing lettering culled after it had been drawn. Signs are few and share two materials: the SRP Batcher draws
        /// them as cheaply. False when the switch is not there.
        /// </summary>
        public static bool KeepOffGrd(MeshRenderer r)
        {
            if (!grdLooked)
            {
                grdLooked = true;
                try { grdSwitch = typeof(MeshRenderer).GetProperty("allowGPUDrivenRendering", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic); }
                catch (Exception) { grdSwitch = null; }
                if (grdSwitch == null || !grdSwitch.CanWrite) { grdSwitch = null; Debug.LogWarning("[signs] MeshRenderer.allowGPUDrivenRendering is not there: signs stay with the GPU Resident Drawer"); }
            }
            if (grdSwitch == null || r == null) return false;
            try { grdSwitch.SetValue(r, false); return !(bool)grdSwitch.GetValue(r); }
            catch (Exception) { return false; }
        }

        readonly List<GameObject> roots = new List<GameObject>();
        readonly List<Mesh> meshes = new List<Mesh>();
        float next;
        bool cullingOff;

        static SignFont font;
        static Texture2D atlas;
        static Material light, dark;
        static string[] tierNames;
        static int[] tierIndex;

        static readonly SignStyle Fascia = new SignStyle();
        static readonly SignStyle Capitals = new SignStyle { Upper = true, Tracking = 0.06 };

        public static WorldSigns Create(Transform parent)
        {
            var go = new GameObject("World signs");
            go.transform.SetParent(parent, false);
            return go.AddComponent<WorldSigns>();
        }

        /// <summary>The shared font, atlas and materials (loaded once). False when a resource is missing.</summary>
        public static bool Ready()
        {
            if (font != null && atlas != null && light != null && dark != null) return true;
            var metrics = Resources.Load<TextAsset>(Folder + "SignFont");
            var png = Resources.Load<TextAsset>(Folder + "SignAtlas");
            var inkLight = Resources.Load<Material>(Folder + "SignInkLight");
            var inkDark = Resources.Load<Material>(Folder + "SignInkDark");
            if (metrics == null || png == null || inkLight == null || inkDark == null)
            {
                Debug.LogWarning($"[signs] missing Resources/{Folder}SignFont, SignAtlas, SignInkLight or SignInkDark (python tools/signs/sign_atlas.py): no lettering");
                return false;
            }
            font = SignFont.Parse(metrics.text);
            // the alpha is the distance field (linear data); RGB is white, tinted by the material
            atlas = new Texture2D(2, 2, TextureFormat.RGBA32, true, true) { name = "Sign atlas" };
            if (!atlas.LoadImage(png.bytes, false)) throw new FormatException("SignAtlas.bytes is not a PNG");
            atlas.wrapMode = TextureWrapMode.Clamp;
            atlas.filterMode = FilterMode.Trilinear;
            atlas.anisoLevel = 4;
            atlas.Apply(true, true);
            light = new Material(inkLight) { name = "Sign ink light" };
            dark = new Material(inkDark) { name = "Sign ink dark" };
            light.SetTexture("_BaseMap", atlas);
            dark.SetTexture("_BaseMap", atlas);
            return true;
        }

        public static SignFont Font => Ready() ? font : null;

        /// <summary>The signs file's boards (JS frame), or an empty list when it is missing.</summary>
        public static List<SignEntry> Data()
        {
            var json = Resources.Load<TextAsset>(Folder + "signs");
            if (json == null)
            {
                Debug.LogWarning($"[signs] no Resources/{Folder}signs.json (node tools/signs.mjs): no shop or station lettering");
                return new List<SignEntry>();
            }
            return SignSet.Parse(json.text, Schema);
        }

        /// <summary>Letters every board of the signs file (scene roots of the city: the floating origin moves them).</summary>
        public void Build()
        {
            if (!Ready() || Engine == null) return;
            foreach (var e in Data())
            {
                var face = e.Face();
                bool ink = e.Colour != null && SignInk.Dark(SignInk.Rgb(e.Colour));
                var style = e.Kind == "fascia" ? Fascia : Capitals;
                var text = SignLayout.Fit(font, e.Text, face.Width, face.Height, style);
                var go = new GameObject("Sign " + e.Id);
                go.transform.SetPositionAndRotation(Engine(face.X, face.Y, face.Z), Quaternion.Euler(0f, (float)(-face.Yaw * 180.0 / Math.PI), 0f));
                Rooted?.Invoke(go);
                roots.Add(go);
                Add(go, e.Id, e.Kind, e.Text, text, ink);
            }
            Refresh(force: true);
        }

        /// <summary>
        /// Letters a face of <paramref name="box"/> (a unit cube scaled to a board, as StreetMarks and GarageBuilding make them): the side
        /// along <paramref name="localNormal"/> (one of the box's ±x or ±z), the lettering a child of the box's parent so it moves
        /// with it. Capitals, dark or light ink.
        /// </summary>
        public Sign Letter(Transform box, Vector3 localNormal, string words, bool darkInk, string id = null, SignStyle style = null)
        {
            if (box == null || string.IsNullOrWhiteSpace(words) || !Ready()) return null;
            Vector3 n = localNormal.normalized, s = box.localScale;
            bool alongZ = Mathf.Abs(n.z) >= Mathf.Abs(n.x);
            float half = alongZ ? s.z / 2f : s.x / 2f, width = alongZ ? s.x : s.z, height = s.y;
            var text = SignLayout.Fit(font, words, width, height, style ?? Capitals);
            var go = new GameObject("Sign " + (id ?? words));
            go.transform.SetParent(box.parent, false);
            Quaternion r = box.localRotation;
            go.transform.localPosition = box.localPosition + r * (n * (half + (float)SignPlacement.Lift));
            go.transform.localRotation = r * Quaternion.LookRotation(n, Vector3.up);
            var sign = Add(go, id ?? words, "board", words, text, darkInk);
            Refresh(force: true);
            return sign;
        }

        /// <summary>
        /// The mesh of <paramref name="text"/> on <paramref name="go"/>: local +z is the outward normal, +y up; a reader in front
        /// reads along local -x (Unity is left-handed), so the face's u maps to -x. Quads wind clockwise seen from +z (front faces).
        /// </summary>
        Sign Add(GameObject go, string id, string kind, string words, SignText text, bool darkInk)
        {
            int n = text.Quads.Count;
            var v = new Vector3[n * 4];
            var uv = new Vector2[n * 4];
            var nm = new Vector3[n * 4];
            var t = new int[n * 6];
            for (int i = 0; i < n; i++)
            {
                var q = text.Quads[i];
                int k = i * 4;
                v[k] = new Vector3(-(float)q.X0, (float)q.Y0, 0f); uv[k] = new Vector2((float)q.U0, (float)q.V0);
                v[k + 1] = new Vector3(-(float)q.X0, (float)q.Y1, 0f); uv[k + 1] = new Vector2((float)q.U0, (float)q.V1);
                v[k + 2] = new Vector3(-(float)q.X1, (float)q.Y1, 0f); uv[k + 2] = new Vector2((float)q.U1, (float)q.V1);
                v[k + 3] = new Vector3(-(float)q.X1, (float)q.Y0, 0f); uv[k + 3] = new Vector2((float)q.U1, (float)q.V0);
                nm[k] = nm[k + 1] = nm[k + 2] = nm[k + 3] = Vector3.forward;
                // seen from +z the reader's left (u = X0) is at x = -X0: k bottom left, k+1 top left, k+2 top right, k+3 bottom
                // right, clockwise to the reader (Unity's front faces)
                int j = i * 6;
                t[j] = k; t[j + 1] = k + 1; t[j + 2] = k + 2;
                t[j + 3] = k; t[j + 4] = k + 2; t[j + 5] = k + 3;
            }
            var mesh = new Mesh { name = "Sign " + id };
            mesh.SetVertices(v);
            mesh.SetNormals(nm);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            meshes.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            if (KeepOffGrd(r)) OffGrd++;
            r.sharedMaterial = darkInk ? dark : light;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            r.allowOcclusionWhenDynamic = true;
            var sign = new Sign { Id = id, Kind = kind, Text = words, Renderer = r, Transform = go.transform, Cap = (float)text.Cap, Dark = darkInk, Lines = text.Lines.Count };
            sign.Draw(false); // the first culling pass shows it when in range
            Signs.Add(sign);
            return sign;
        }

        /// <summary>The sign with this id, or null.</summary>
        public Sign Find(string id)
        {
            foreach (var s in Signs) if (s.Id == id) return s;
            return null;
        }

        /// <summary>Lettering off or back on for all signs (the costs leg's A/B); while off, culling leaves them off.</summary>
        public void SetAll(bool on)
        {
            cullingOff = !on;
            if (!on) { foreach (var s in Signs) s.Draw(false); Shown = 0; }
            else Refresh(force: true);
        }

        void Update()
        {
            if (Time.unscaledTime < next) return;
            Refresh();
        }

        /// <summary>A culling pass now: each sign drawn while the eye is within its range for the current tier.</summary>
        public void Refresh(bool force = false)
        {
            next = Time.unscaledTime + Period;
            if (cullingOff) return;
            Vector3? eye = Eye != null ? Eye() : null;
            if (eye == null)
            {
                var cam = Camera.main;
                if (cam == null) return;
                eye = cam.transform.position;
            }
            Cull(eye.Value, CurrentTier(), force);
        }

        /// <summary>A culling pass from <paramref name="eye"/> (engine) on the tier at <paramref name="tier"/> (SignCulling.Tiers).</summary>
        public void Cull(Vector3 eye, int tier, bool force = false)
        {
            bool changed = tier != TierIndex;
            TierIndex = tier;
            int shown = 0;
            for (int i = Signs.Count - 1; i >= 0; i--)
            {
                var s = Signs[i];
                if (s.Renderer == null) { Signs.RemoveAt(i); continue; }
                double range = SignCulling.Range(tier, s.Cap);
                float d = Vector3.Distance(eye, s.Transform.position);
                // the hysteresis keeps a drawn sign until 8 % past its range; a new tier or a forced pass judges afresh
                bool on = SignCulling.Visible(s.Drawn && !changed && !force, d, range);
                s.Draw(on);
                if (on) shown++;
            }
            Shown = shown;
        }

        /// <summary>The index in SignCulling.Tiers of the quality level in use (QualitySettings' names cached: reading them allocates).</summary>
        public static int CurrentTier()
        {
            if (tierNames == null)
            {
                tierNames = QualitySettings.names;
                tierIndex = new int[tierNames.Length];
                for (int i = 0; i < tierNames.Length; i++) tierIndex[i] = SignCulling.TierIndex(tierNames[i]);
            }
            int level = QualitySettings.GetQualityLevel();
            return level >= 0 && level < tierIndex.Length ? tierIndex[level] : SignCulling.Tiers.Length - 1;
        }

        void OnDestroy()
        {
            foreach (var go in roots) if (go != null) Destroy(go);
            foreach (var s in Signs) if (s.Renderer != null && s.Transform != null && !roots.Contains(s.Transform.gameObject)) Destroy(s.Transform.gameObject);
            foreach (var m in meshes) if (m != null) Destroy(m);
            roots.Clear();
            meshes.Clear();
            Signs.Clear();
        }
    }
}
