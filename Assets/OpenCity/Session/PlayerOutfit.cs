using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.PlayerState;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane police-perception, the minimal outfitter (BACKLOG 108, a first cut): the player's jacket and trousers in a few colourways,
    /// changed at a wardrobe point (the outfitter's door, the home desk, the fixture yard by the start) for $40 behind a short fade.
    /// What he wears is part of the police's description (<see cref="Id"/>, <see cref="OpenCity.Wanted.CrimeReporter.Look"/>): changed
    /// out of sight it no longer matches; seen changing, the police take the new clothes. The colours go on the player's own renderers
    /// as a MaterialPropertyBlock tint of the jacket and the jeans (_BaseColor over their textures), so the crowd sharing the material
    /// is untouched. Saves nothing (saves are minimal).
    /// </summary>
    public sealed class PlayerOutfit : MonoBehaviour
    {
        public const int Price = 40;
        /// <summary>The prompt shows within this of a wardrobe point (m, flat).</summary>
        public const float Reach = 2.6f;
        public const float FadeOut = 0.3f, FadeHold = 0.35f, FadeIn = 0.35f;
        public const string Prompt = "E  Change clothes  $40";
        public const string NoCash = "Not enough cash";

        /// <summary>One look: its id (the description's), its name, the jacket's and the trousers' tint.</summary>
        public readonly struct Variant
        {
            public readonly string Id, Name;
            public readonly Color Jacket, Trousers;
            public Variant(string id, string name, Color jacket, Color trousers) { Id = id; Name = name; Jacket = jacket; Trousers = trousers; }
        }

        /// <summary>The colourways; the first is the material's own (the tan jacket and blue jeans).</summary>
        public static readonly Variant[] Variants =
        {
            new Variant("tan-jacket", "tan jacket, blue jeans", new Color(0.955f, 0.620f, 0.343f), new Color(0.270f, 0.327f, 0.390f)),
            new Variant("navy-jacket", "navy jacket, grey trousers", new Color(0.20f, 0.27f, 0.48f), new Color(0.42f, 0.42f, 0.44f)),
            new Variant("red-jacket", "red jacket, black jeans", new Color(0.72f, 0.16f, 0.14f), new Color(0.11f, 0.11f, 0.13f)),
            new Variant("olive-jacket", "olive jacket, sand chinos", new Color(0.40f, 0.44f, 0.22f), new Color(0.78f, 0.68f, 0.50f)),
        };

        /// <summary>A wardrobe point: its name and place (JS frame).</summary>
        public readonly struct Point
        {
            public readonly string Name;
            public readonly double X, Z;
            public Point(string name, double x, double z) { Name = name; X = x; Z = z; }
        }

        /// <summary>From the city export's anchors: the outfitter's door, the home desk (the safehouse) and the fixture yard by the start.</summary>
        public static readonly Point[] Points =
        {
            new Point("shop-outfitter-door", 53.47, 99.791),
            new Point("home-desk", 234.419, 13.85),
            new Point("fixture-yard", 227.719, 260.279),
        };

        public Wallet Wallet;
        /// <summary>The player may use the wardrobe now (on foot, in play); null: always.</summary>
        public Func<bool> CanUse;
        /// <summary>The key pressed this frame (null: E or the pad's B).</summary>
        public Func<bool> Pressed;
        /// <summary>Another prompt has E now (stopping a call): the wardrobe waits.</summary>
        public Func<bool> Busy;
        /// <summary>The controls off and on (the session's Hold) for the fade.</summary>
        public Action<bool> Hold;
        /// <summary>Where a JS point is in the engine (the floating origin).</summary>
        public Func<double, double, Vector3> Engine;

        public int Current { get; private set; }
        public string Id => Variants[Current].Id;
        public string Name => Variants[Current].Name;
        public float Fade { get; private set; }
        public bool Changing { get; private set; }
        public int Changes { get; private set; }
        /// <summary>Fired with the new outfit's id once the change is done.</summary>
        public event Action<string> Changed;

        readonly List<(Renderer renderer, int index, bool jacket)> parts = new List<(Renderer, int, bool)>();
        MaterialPropertyBlock block;
        float refusedUntil;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        /// <summary>"E  Change clothes  $40" by a wardrobe while it may be used, else "" (a moment of "Not enough cash" after a refusal).</summary>
        public string PromptNow
        {
            get
            {
                if (Changing || !Near(out _) || CanUse != null && !CanUse()) return "";
                return Time.time < refusedUntil ? NoCash : Prompt;
            }
        }

        void Start() => Find();

        /// <summary>The jacket and trousers sub-meshes of the player's body.</summary>
        void Find()
        {
            parts.Clear();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    string n = mats[i].name;
                    if (n.StartsWith("Cloth_jacket", StringComparison.Ordinal)) parts.Add((r, i, true));
                    else if (n.StartsWith("Cloth_jeans", StringComparison.Ordinal)) parts.Add((r, i, false));
                }
            }
        }

        /// <summary>Whether the player stands by a wardrobe point.</summary>
        public bool Near(out Point point)
        {
            point = default;
            Vector3 me = transform.position;
            foreach (var p in Points)
            {
                Vector3 at = Engine != null ? Engine(p.X, p.Z) : new Vector3((float)-p.X, 0f, (float)p.Z);
                if (new Vector2(at.x - me.x, at.z - me.z).magnitude <= Reach) { point = p; return true; }
            }
            return false;
        }

        void Update()
        {
            if (Changing || PromptNow.Length == 0 || Busy != null && Busy()) return;
            bool pressed = Pressed != null ? Pressed() : KeyPressed();
            if (!pressed) return;
            if (Wallet != null && Wallet.Spend(Price) == 0) { refusedUntil = Time.time + 1.6f; return; }
            StartCoroutine(Change((Current + 1) % Variants.Length));
        }

        static bool KeyPressed()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            return kb != null && kb.eKey.wasPressedThisFrame || pad != null && pad.buttonEast.wasPressedThisFrame;
        }

        /// <summary>Behind a short fade, the next outfit (paid already).</summary>
        IEnumerator Change(int to)
        {
            Changing = true;
            Hold?.Invoke(true);
            for (float t = 0f; t < FadeOut; t += Time.deltaTime) { Fade = Mathf.Clamp01(t / FadeOut); yield return null; }
            Fade = 1f;
            Wear(to);
            for (float t = 0f; t < FadeHold; t += Time.deltaTime) yield return null;
            for (float t = 0f; t < FadeIn; t += Time.deltaTime) { Fade = 1f - Mathf.Clamp01(t / FadeIn); yield return null; }
            Fade = 0f;
            Hold?.Invoke(false);
            Changing = false;
        }

        /// <summary>Puts on <paramref name="index"/> now (no fade, no cost: tests, a loaded game).</summary>
        public void Wear(int index)
        {
            Current = ((index % Variants.Length) + Variants.Length) % Variants.Length;
            if (parts.Count == 0) Find();
            if (block == null) block = new MaterialPropertyBlock();
            var v = Variants[Current];
            foreach (var (r, i, jacket) in parts)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block, i);
                if (Current == 0) block.Clear();
                else block.SetColor(BaseColor, jacket ? v.Jacket : v.Trousers);
                r.SetPropertyBlock(block, i);
            }
            Changes++;
            Debug.Log($"[outfit] now wears the {v.Name} ({v.Id})");
            Changed?.Invoke(v.Id);
        }

        /// <summary>The tint on the jacket now (tests: the change is visible).</summary>
        public bool JacketTint(out Color c)
        {
            c = default;
            foreach (var (r, i, jacket) in parts)
            {
                if (!jacket || r == null) continue;
                if (block == null) block = new MaterialPropertyBlock();
                r.GetPropertyBlock(block, i);
                c = block.isEmpty ? r.sharedMaterials[i].GetColor(BaseColor) : block.GetColor(BaseColor);
                return true;
            }
            return false;
        }

        void OnDisable()
        {
            if (Changing) { Fade = 0f; Changing = false; Hold?.Invoke(false); }
        }
    }
}
