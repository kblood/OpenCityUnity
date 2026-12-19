using System.Collections.Generic;
using GameSystems.Wanted;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Wanted
{
    /// <summary>
    /// A marker over every witness calling the police about the player (lane witness-stop): while they react a yellow "!" disc, once the
    /// phone is out a red disc with a white phone that pulses faster as the call nears its end. It sits just above the caller's head,
    /// following the head bone (lane polish-1; <see cref="Height"/> over the feet where the caller is not drawn as a rig). Camera-facing quads that keep at
    /// least <see cref="MinPixels"/> high on screen (readable at 40 m) and at most <see cref="MaxPixels"/> (a witness beside the
    /// camera), fading out as the camera comes very close, drawn over nothing else (no depth write), from two shared materials and
    /// textures made here: a handful of quads at most, the same on every quality tier.
    /// </summary>
    [DefaultExecutionOrder(450)]
    public sealed class CallMarkers : MonoBehaviour
    {
        /// <summary>The marker's centre above the caller's feet without a head bone (m), its smallest world size (m) and its smallest height on screen (px at 1080p).</summary>
        public const float Height = 2.25f, MinSize = 0.42f, MinPixels = 34f;
        /// <summary>Lane car-damage-polish: the marker's largest height on screen (px at 1080p; a witness beside the camera drew a
        /// "!" a quarter of the screen high), and the distances (m) over which it fades out as the camera comes very close.</summary>
        public const float MaxPixels = 64f, FadeFrom = 3.2f, FadeTo = 1.4f;

        /// <summary>The marker's world size at <paramref name="distance"/> m, <paramref name="metresPerPixel"/> m per reference pixel
        /// at 1 m: at least <see cref="MinSize"/> and <see cref="MinPixels"/> high, never more than <see cref="MaxPixels"/>.</summary>
        public static float SizeAt(float distance, float metresPerPixel)
        {
            float px = distance * metresPerPixel;
            return Mathf.Min(Mathf.Max(MinSize, px * MinPixels), px * MaxPixels);
        }

        /// <summary>The marker's opacity at <paramref name="distance"/> m: whole beyond <see cref="FadeFrom"/>, gone at <see cref="FadeTo"/>.</summary>
        public static float AlphaAt(float distance) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FadeTo, FadeFrom, distance));

        /// <summary>The marker's lower edge above the head bone (m): the crown is about 0.2 m above it.</summary>
        public const float HeadClear = 0.28f;
        public const int Pool = 6;

        public CrimeReporter Crime;
        /// <summary>The camera they face (null: the main camera).</summary>
        public Camera View;

        readonly List<(Transform t, MeshRenderer r)> quads = new List<(Transform, MeshRenderer)>();
        Material phoneMat, alertMat;
        static Mesh quad;
        /// <summary>Markers shown this frame (tests, the smoke's notes).</summary>
        public int Shown { get; private set; }
        /// <summary>The first shown marker's centre and world size this frame.</summary>
        public Vector3 FirstAt { get; private set; }
        public float FirstSize { get; private set; }
        /// <summary>The first marker was drawn by a camera last frame (the smoke's notes).</summary>
        public bool FirstVisible => quads.Count > 0 && quads[0].t.gameObject.activeSelf && quads[0].r.isVisible;
        /// <summary>The first shown marker followed a head bone this frame (not the feet's fixed height).</summary>
        public bool FirstOnHead { get; private set; }

        void LateUpdate()
        {
            Shown = 0;
            var crime = Crime != null ? Crime : CrimeReporter.Active;
            var cam = View != null ? View : Camera.main;
            if (crime != null && cam != null && crime.Calls.Count > 0)
            {
                Vector3 eye = cam.transform.position;
                float k = 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / 1080f; // metres per reference pixel at 1 m
                float now = Time.time;
                foreach (var c in crime.Calls)
                {
                    if (!c.Located || c.Official || Shown >= Pool) continue;
                    var (t, r) = Quad(Shown);
                    bool onHead = crime.CallerHead(c, out var head);
                    Vector3 at = onHead ? head + Vector3.up * HeadClear : c.Feet + Vector3.up * Height;
                    float distance = Vector3.Distance(eye, at);
                    float alpha = AlphaAt(distance);
                    if (alpha <= 0.01f) continue; // beside the camera: no marker (the witness is in plain view)
                    float size = SizeAt(distance, k);
                    if (onHead) at += Vector3.up * (size * 0.5f); // its lower edge just above the head, however big it is drawn
                    bool phone = c.Stage != CallStage.Reacting;
                    // a pulse that quickens toward the end of the call
                    float hz = phone ? Mathf.Lerp(1.2f, 3.5f, c.Progress) : 2f;
                    float pulse = 1f + 0.12f * Mathf.Sin(now * hz * Mathf.PI * 2f);
                    t.position = at;
                    t.rotation = Quaternion.LookRotation(at - eye, cam.transform.up);
                    t.localScale = Vector3.one * size * pulse;
                    r.sharedMaterial = phone ? phoneMat : alertMat;
                    Fade(r, alpha);
                    t.gameObject.SetActive(true);
                    if (Shown == 0) { FirstAt = at; FirstSize = size; FirstOnHead = onHead; }
                    Shown++;
                }
            }
            for (int i = Shown; i < quads.Count; i++) if (quads[i].t.gameObject.activeSelf) quads[i].t.gameObject.SetActive(false);
        }

        /// <summary>The first shown marker's opacity this frame (tests).</summary>
        public float FirstAlpha { get; private set; } = 1f;
        MaterialPropertyBlock block;

        void Fade(MeshRenderer r, float alpha)
        {
            if (Shown == 0) FirstAlpha = alpha;
            if (alpha >= 0.999f) { if (r.HasPropertyBlock()) r.SetPropertyBlock(null); return; }
            block ??= new MaterialPropertyBlock();
            block.SetColor(BaseColor, new Color(1f, 1f, 1f, alpha));
            r.SetPropertyBlock(block);
        }

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        (Transform, MeshRenderer) Quad(int i)
        {
            while (quads.Count <= i)
            {
                if (phoneMat == null)
                {
                    phoneMat = Material("Call marker phone", Icon(true));
                    alertMat = Material("Call marker alert", Icon(false));
                }
                if (quad == null) quad = MakeQuad();
                var go = new GameObject("Call marker " + quads.Count);
                go.layer = 2;
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = quad;
                var r = go.AddComponent<MeshRenderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                quads.Add((go.transform, r));
            }
            return quads[i];
        }

        static Mesh MakeQuad()
        {
            var m = new Mesh { name = "call-marker" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            // the camera looks along +z at it: u runs to the camera's right
            m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A URP Unlit alpha-blended material over <paramref name="tex"/> (from the mission marker material, so its variant is in the build).</summary>
        static Material Material(string name, Texture2D tex)
        {
            var src = Resources.Load<Material>("OpenCityMissions/Materials/MarkerCorona");
            Material m;
            if (src != null) m = new Material(src);
            else
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                m.SetFloat("_Surface", 1f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
            }
            m.name = name;
            m.SetFloat("_Cull", 0f);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) { m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha); }
            m.SetColor("_BaseColor", Color.white);
            m.SetTexture("_BaseMap", tex);
            m.mainTexture = tex;
            m.renderQueue = (int)RenderQueue.Transparent + 50;
            return m;
        }

        /// <summary>
        /// The icon, 64 px: a disc with a dark rim, red with a white mobile phone (<paramref name="phone"/>), or amber with a white "!".
        /// Anti-aliased by coverage; made once.
        /// </summary>
        public static Texture2D Icon(bool phone)
        {
            const int n = 64;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = phone ? "call-phone" : "call-alert" };
            var px = new Color32[n * n];
            Color disc = phone ? new Color(0.86f, 0.16f, 0.14f) : new Color(0.98f, 0.72f, 0.18f);
            Color rim = new Color(0.08f, 0.06f, 0.06f);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Clamp01((1f - r) * n * 0.5f);
                    Color c = r > 0.86f ? rim : disc;
                    float glyph = phone ? Phone(u, v, n) : Alert(u, v, n);
                    c = Color.Lerp(c, Color.white, glyph);
                    c.a = a;
                    px[y * n + x] = c;
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        /// <summary>A portrait phone: a white rounded body, a dark screen, a speaker slit (coverage 0..1 at disc point u, v).</summary>
        static float Phone(float u, float v, int n)
        {
            float body = Box(u, v, 0f, 0f, 0.27f, 0.5f, 0.1f, n);
            float screen = Box(u, v, 0f, 0.02f, 0.19f, 0.34f, 0.02f, n);
            float button = Box(u, v, 0f, -0.42f, 0.05f, 0.035f, 0.03f, n);
            return Mathf.Clamp01(body - screen * 0.85f - button * 0.6f);
        }

        /// <summary>An exclamation mark: a bar and a dot.</summary>
        static float Alert(float u, float v, int n)
        {
            float bar = Box(u, v, 0f, 0.14f, 0.09f, 0.36f, 0.08f, n);
            float dot = Box(u, v, 0f, -0.42f, 0.1f, 0.1f, 0.1f, n);
            return Mathf.Clamp01(bar + dot);
        }

        /// <summary>Coverage of a rounded box centred (cx, cy) with half sizes (hx, hy) and corner radius rc, in disc units.</summary>
        static float Box(float u, float v, float cx, float cy, float hx, float hy, float rc, int n)
        {
            float qx = Mathf.Abs(u - cx) - (hx - rc), qy = Mathf.Abs(v - cy) - (hy - rc);
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - rc;
            return Mathf.Clamp01(0.5f - outside * n * 0.5f);
        }
    }
}
