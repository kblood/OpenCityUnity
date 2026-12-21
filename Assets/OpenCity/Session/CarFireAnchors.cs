using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane car-damage-polish: where a car's fire sits, in its model frame (x right, y up from the ground, z forward), measured once per
    /// model from the imported mesh: the engine bay just under the bonnet (the rig's "Hood" node, its middle a hand below its top) and
    /// the fuel tank low in the back. The session cars and the traffic share the slice models and their frame, so a fire sits
    /// on the bonnet of any of them instead of a guess from the car's outer box, which put the flames in the air before the bumper.
    /// BACKLOG 24: a model whose engine or tank is elsewhere (the mid-engine Skarv GT, the Tolvan box truck) takes the browser's point.
    /// </summary>
    public static class CarFireAnchors
    {
        public readonly struct Anchors
        {
            /// <summary>The engine bay (flames rise from here through the bonnet's seams), its width across (m), the bonnet's top.</summary>
            public readonly Vector3 Engine;
            public readonly float EngineWidth, HoodTop;
            /// <summary>The fuel tank: low in the back, under the floor.</summary>
            public readonly Vector3 Tank;
            /// <summary>The whole model's box (model frame).</summary>
            public readonly Bounds Box;
            /// <summary>The bonnet was measured from its own node (false: from the model's box).</summary>
            public readonly bool FromHood;

            public Anchors(Vector3 engine, float width, float hoodTop, Vector3 tank, Bounds box, bool fromHood)
            {
                Engine = engine; EngineWidth = width; HoodTop = hoodTop; Tank = tank; Box = box; FromHood = fromHood;
            }
        }

        /// <summary>How far under the bonnet's top the flames start (m): their roots hide under it, the tongues lick out.</summary>
        public const float UnderHood = 0.14f;

        static readonly Dictionary<string, Anchors> cache = new Dictionary<string, Anchors>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => cache.Clear();

        /// <summary>The anchors of slice model <paramref name="id"/>, measured from its imported model once (a box guess without it).</summary>
        public static Anchors Of(string id)
        {
            if (id != null && cache.TryGetValue(id, out var a)) return a;
            GameObject prefab = null;
            Vector3 dims = new Vector3(1.8f, 1.45f, 4.3f);
            try
            {
                prefab = OpenCity.Vehicles.CarCatalog.Model(id);
                dims = OpenCity.Vehicles.CarCatalog.Load(id).DimensionsM;
            }
            catch (System.ArgumentException) { }
            a = prefab != null ? Measure(prefab.transform, dims) : Guess(dims);
            if (id != null) a = Override(id, a);
            if (id != null) cache[id] = a;
            return a;
        }

        // Engine points that are not under the bonnet, model frame (the browser's src/game/vehicles/catalog.js, JS x mirrored): the
        // Skarv GT's V8 sits behind the cabin under its glass cover (ENGINES skarv_gt [0, 0.72, -0.96]); the cab-over truck's Hood node
        // is the cab's front panel, so the bonnet rule would root its fire in the grille: it takes the browser's default point
        // instead (catalog.js engine: hood pivot y - 0.08 = 1.72, length 7.62 x 0.31 = 2.36), under the cab between the front wheels.
        // The browser has no width: the measured one stays (the Hood node's width x 0.62: 0.80 m on the Skarv, as its 1.30 m engine
        // cover Glass_Rear would give, 0.89 m on the Tolvan).
        static readonly Dictionary<string, Vector3> Engines = new Dictionary<string, Vector3>
        {
            ["skarv_gt"] = new Vector3(0f, 0.72f, -0.96f),
            ["tolvan_box"] = new Vector3(0f, 1.72f, 2.36f),
        };

        // Fuel tanks away from the low back (catalog.js LEAKS, JS x mirrored): the truck's hangs on the right frame rail, mid-length.
        static readonly Dictionary<string, Vector3> Tanks = new Dictionary<string, Vector3>
        {
            ["tolvan_box"] = new Vector3(-0.8f, 0.42f, 0.55f),
        };

        /// <summary><paramref name="measured"/> with the browser's per-model engine and tank points where it has them. An engine point
        /// sits <see cref="UnderHood"/> under the top it burns through, as the measured ones do.</summary>
        static Anchors Override(string id, Anchors measured)
        {
            Vector3 engine = measured.Engine, tank = measured.Tank;
            float top = measured.HoodTop;
            if (Engines.TryGetValue(id, out var e)) { engine = e; top = e.y + UnderHood; }
            if (Tanks.TryGetValue(id, out var t)) tank = t;
            return new Anchors(engine, measured.EngineWidth, top, tank, measured.Box, measured.FromHood);
        }

        /// <summary>The anchors of a model under <paramref name="root"/> (an instance or the prefab itself).</summary>
        public static Anchors Measure(Transform root, Vector3 dims)
        {
            bool any = false, hoodAny = false;
            Bounds box = default, hood = default;
            Matrix4x4 toRoot = root.worldToLocalMatrix;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || IsWheel(mf.transform, root)) continue;
                Bounds b = Transform(mf.sharedMesh.bounds, toRoot * mf.transform.localToWorldMatrix);
                if (!any) { box = b; any = true; } else box.Encapsulate(b);
                if (Under(mf.transform, root, "Hood"))
                {
                    if (!hoodAny) { hood = b; hoodAny = true; } else hood.Encapsulate(b);
                }
            }
            if (!any) return Guess(dims);
            float front = Mathf.Sign(hoodAny ? hood.center.z - box.center.z : 1f);
            if (front == 0f) front = 1f;
            Vector3 engine;
            float width, top;
            if (hoodAny)
            {
                top = hood.max.y;
                // the middle of the bonnet, a little toward the windscreen where the engine sits highest, a hand under its top
                engine = new Vector3(hood.center.x, Mathf.Max(hood.center.y, top - 0.12f) - UnderHood, hood.center.z - front * hood.size.z * 0.08f);
                width = hood.size.x * 0.62f;
            }
            else
            {
                top = box.min.y + box.size.y * 0.6f;
                engine = new Vector3(box.center.x, top - UnderHood, box.center.z + front * box.size.z * 0.3f);
                width = box.size.x * 0.55f;
            }
            var tank = new Vector3(box.center.x, box.min.y + box.size.y * TankHeight, box.center.z - front * box.size.z * 0.32f);
            return new Anchors(engine, width, top, tank, box, hoodAny);
        }

        /// <summary>The tank's height in the body box: under the floor, so a fuel fire burns beneath the car and licks up its sides, not in the cabin.</summary>
        const float TankHeight = 0.1f;

        static Anchors Guess(Vector3 dims)
        {
            var box = new Bounds(new Vector3(0f, dims.y * 0.5f, 0f), dims);
            float top = dims.y * 0.6f;
            return new Anchors(new Vector3(0f, top - UnderHood, dims.z * 0.3f), dims.x * 0.55f, top, new Vector3(0f, dims.y * TankHeight, -dims.z * 0.32f), box, false);
        }

        static bool IsWheel(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent) if (t.name.StartsWith("Wheel_", System.StringComparison.Ordinal)) return true;
            return false;
        }

        static bool Under(Transform t, Transform root, string node)
        {
            for (; t != null && t != root; t = t.parent) if (t.name == node) return true;
            return false;
        }

        static Bounds Transform(Bounds b, Matrix4x4 m)
        {
            Vector3 c = b.center, e = b.extents;
            var r = new Bounds(m.MultiplyPoint3x4(c), Vector3.zero);
            for (int i = 0; i < 8; i++)
                r.Encapsulate(m.MultiplyPoint3x4(c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z)));
            return r;
        }
    }
}
